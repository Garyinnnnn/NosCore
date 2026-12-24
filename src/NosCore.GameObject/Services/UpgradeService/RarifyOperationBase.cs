//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.Data.Enumerations.Interaction;
using NosCore.Algorithm.RarityPointService;
using NosCore.GameObject.Services.ItemGenerationService;
using NosCore.Data.Enumerations.Items;
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Options;
using NodaTime;
using NosCore.Core.Configuration;
using System.Threading;
using System.Threading.Tasks;
using NosCore.Core.I18N;
using NosCore.Data.Enumerations;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.GameObject.Services.EquipmentService;
using NosCore.GameObject.Services.InventoryService;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.Networking;
using NosCore.Packets;
using NosCore.Packets.ClientPackets.Player;
using NosCore.Packets.Enumerations;
using NosCore.Packets.Interfaces;
using NosCore.Packets.ServerPackets.Chats;
using NosCore.Packets.ServerPackets.Shop;
using NosCore.Packets.ServerPackets.UI;
using NosCore.Shared.I18N;
using NosCore.GameObject.Services.BattleService;
using NosCore.GameObject.Services.MapInstanceGenerationService;
using NosCore.GameObject.Services.ShellOptionService;

namespace NosCore.GameObject.Services.UpgradeService;

// The reroll picks the first band a uniform [0, 80) roll falls into, walking from the
// highest rare (7) downward. Negative rares (raren1/raren2) and the zero-reroll band
// are disabled in Normal mode, so they never match.
//
// Scroll protection makes any band that would not improve the item skip; if every band
// is skipped, the item is saved at its current rare instead of destroyed. Without scroll
// the same "no band matched" path destroys the item outright.
//
// Materials per attempt: 5 Cella Powder + 500 gold. The protected variant also consumes an
// Equipment Protection Scroll.
//
// A worn Blessing or Protection Amulet saves the item from destruction like the scroll does,
// but leaves the downgrade bands in play; the Blessing Amulet also widens every band by 10%.
// Each gamble spends one of the amulet's uses, and the amulet disappears with its last one.
// Those amulets only take ordinary gear; the champion amulets are their champion gear counterpart,
// which also open the rare 8 band. The Champion Blessing Amulets widen the bands like the Blessing
// Amulet, while Weakened Fernon's Cursed Amulet only protects, like the Protection Amulet. On
// success, the Random Champion Blessing Amulet (4262) also rolls heroic shell options and binds the
// gear to the gambler, while the Fixed Champion Blessing Amulet (4264) preserves existing options.
// An event amulet only takes an item bound to the gambler.
//
// An Amulet for Increasing Rarity carried in the bag replaces the roll: the item gains one rarity
// level, cannot fail, and the amulet is used up. The champion one only works on champion gear,
// which it can raise to rare 8; the ordinary one only on other gear, up to rare 7.
//
// A worn Legendary Awakening Amulet (4261) rolls exactly like the Random Champion Blessing Amulet
// (4262): same bands, same 10% widening, failure saved by the amulet, rare 8 band on champion gear.
// It also takes ordinary gear (acting as a Blessing Amulet without the rare 8 band). On a successful
// champion gear roll it re-rolls shell options from the PvP slot table and binds the gear, like 4262.
// If the gear has RerollTargetSlot set, only that one option is rerolled and the lock stays.
// Rare lock skips that shell reroll and keeps the existing options, shell rarity and single-line lock.
// Each gamble spends one of its uses like the other worn amulets, and AutoRefillAmuletVNums wears a fresh one.
public abstract class RarifyOperationBase(IRandomProvider random, IGameLanguageLocalizer localizer,
        IItemCatalog itemCatalog, IRarityPointService rarityPoints,
        IOptions<WorldConfiguration> worldConfiguration, IItemGenerationService itemGeneration, IClock clock,
        ILegendaryAwakeningService legendaryAwakening, IShellOptionService shellOptionService)
    : UpgradeOperation(random, localizer)
{
    public override NpcService? Service => NpcService.EquipmentRarify;

    public const sbyte MaxRarity = 8;
    public const long BaseGoldCost = 500;
    public const short BaseCellonCost = 5;
    private const double BlessingAmuletChanceFactor = 1.1;
    private const byte IntegerArgument = 4;

    // Cumulative thresholds for Normal mode, roll in [0, 80).
    // The Rare 8 band is only reachable through the heroic-scroll path, so rare 7 is the ceiling here.
    //   rare:   7   6   5   4    3    2    1
    //   cap:    2   3   5   10   15   30   40
    // Rolls in [40, 80) match no band → Failure (destroy unprotected / save protected).
    private static readonly (sbyte Rare, double Threshold)[] NormalBands =
    {
        ((sbyte)7, 2),
        ((sbyte)6, 3),
        ((sbyte)5, 5),
        ((sbyte)4, 10),
        ((sbyte)3, 15),
        ((sbyte)2, 30),
        ((sbyte)1, 40),
    };

    // A Champion Blessing Amulet adds the rare 8 band on top of the normal ones.
    private static readonly (sbyte Rare, double Threshold)[] ChampionBands =
        [((sbyte)8, 1), .. NormalBands];

    protected abstract bool IsProtected { get; }

    // world.yml MaxAutoRarifyRounds, clamped to 1..10000. Missing or non-positive values use 2000.

    // world.yml MinRareOnNpcUpgrade：衝裝下限（目標 rare）。0＝關閉（官服，一擊一輪）。
    // 只有勇者裝搭配可達 R8 的護符（傳奇覺醒 4261、勇者護符、或背包內勇者升稀護符）才可衝到 R8；
    // 其餘情況最高只能到 R7，因此將下限封頂在 7，避免空燒材料直到 200 輪上限。
    private sbyte CeilingRare(WearableInstance wearable, RarifyRollState state)
    {
        var canReachMax = wearable.Item.IsHeroic
            && (state.RisingAmulet is not null
                || (state.Amulet is { } worn && ReachesRareEight(worn)));
        return canReachMax ? MaxRarity : (sbyte)(MaxRarity - 1);
    }

    private sbyte TargetRare(ClientSession session, WearableInstance wearable, RarifyRollState state)
    {
        var requested = session.AutoBet.TargetRareSpecified || session.AutoBet.TargetRare > 0
            ? session.AutoBet.TargetRare
            : (sbyte)worldConfiguration.Value.MinRareOnNpcUpgrade;
        return (sbyte)Math.Min((int)requested, CeilingRare(wearable, state));
    }

    // 玩家按一次就連續衝，直至 rare 達到下限先停；毀裝、買唔起材料／金幣、護符用完且無自動補上、或被護符規則拒絕都會停。
    // 每輪都係完整一輪（扣料、扣金、骰點），只係唔使玩家逐次再按。
    public override Task<IReadOnlyList<IPacket>> ExecuteAsync(ClientSession session, UpgradePacket packet) =>
        // 連衝最多 MaxAutoRarifyRounds 輪。若一直握著地圖執行器，同圖其他玩家的走路與 $NsUi 都會卡住。
        MapExecutor.StepAwayAsync(() => ExecuteChainAsync(session, packet));

    private async Task<IReadOnlyList<IPacket>> ExecuteChainAsync(ClientSession session, UpgradePacket packet)
    {
        var startedWithAmulet = WornBettingAmulet(session) is not null;
        var tracker = new RoundTracker();
        LastRound.Value = tracker;
        if (session.AutoBet.Run.CancelRequested)
        {
            session.AutoBet.Run.StopReason = "Cancelled";
            return [];
        }

        var packets = new List<IPacket>();
        var rounds = 0;
        var maxRounds = worldConfiguration.Value.ClampedMaxAutoRarifyRounds();
        string? stop = null;
        for (var round = 0; round < maxRounds; round++)
        {
            // 每輪自己拿 packet lock，輪與輪之間放開，讓 ESC 的 cancel 進得來。
            using (await session.AcquirePacketLockUnlessHeldAsync())
            {
                stop = await RunOneChainRoundAsync(session, packet, packets, tracker, startedWithAmulet, round);
                if (stop is null)
                {
                    rounds++;
                }
            }

            if (stop is not null)
            {
                break;
            }

            await Task.Yield();
            if (session.AutoBet.Run.CancelRequested)
            {
                stop = "Cancelled";
                break;
            }
        }

        using (await session.AcquirePacketLockUnlessHeldAsync())
        {
            if (stop is null && rounds >= maxRounds
                && ChainStop(session, packet, startedWithAmulet, tracker) is null)
            {
                stop = "MaxAttempts";
            }

            stop ??= ChainStop(session, packet, startedWithAmulet, tracker) ?? InferStop(session, packet, tracker, packets);
            session.AutoBet.Run.StopReason = stop;
        }

        return packets;
    }

    // 回傳停機原因；null 表示還可以再衝下一輪。
    private async Task<string?> RunOneChainRoundAsync(
        ClientSession session,
        UpgradePacket packet,
        List<IPacket> packets,
        RoundTracker tracker,
        bool startedWithAmulet,
        int round)
    {
        if (session.AutoBet.Run.CancelRequested)
        {
            return "Cancelled";
        }

        if (round > 0)
        {
            var mid = ChainStop(session, packet, startedWithAmulet, tracker);
            if (mid is not null)
            {
                return mid;
            }

            packets.RemoveAll(p => p is ShopEndPacket);
        }

        var before = CaptureSpend(session);
        packets.AddRange(await base.ExecuteAsync(session, packet));
        RecordSpend(session, before);
        return ScrollCapStop(session);
    }

    private static bool CompletedRound(RoundTracker tracker) => tracker.Outcome is not null;

    private sealed class RoundTracker
    {
        public UpgradeOutcome? Outcome { get; set; }
    }

    // StoreOutcomeAsync 喺 base.ExecuteAsync 內執行，用 AsyncLocal 帶住可變容器先可將最後一輪結果帶返嚟連衝迴圈。
    private static readonly AsyncLocal<RoundTracker?> LastRound = new();

    // Null means the chain continues. A stop reason is returned only after the current shells are reloaded.
    private string? ChainStop(ClientSession session, UpgradePacket packet, bool startedWithAmulet, RoundTracker tracker)
    {
        var auto = session.AutoBet;
        // 客戶端 ESC 走現有 cancel，停止原因沿用 Cancelled，不改 $NsUi index 0–16。
        if (auto.Run.CancelRequested)
        {
            return "Cancelled";
        }

        var overlayFloor = auto.TargetRareSpecified || auto.TargetRare > 0 || auto.HasAnyCondition || auto.RareLockActive;
        if (worldConfiguration.Value.MinRareOnNpcUpgrade == 0 && !overlayFloor)
        {
            return "RareReached";
        }

        if (TryReject(session, packet) is not null)
        {
            return "Rejected";
        }

        // 若原本靠身上護符防爆（非保護卷且未自動補上），護符用完消失後即停，避免下一輪裸衝毀裝。
        if (startedWithAmulet && !IsProtected && WornBettingAmulet(session) is null)
        {
            return "AmuletGone";
        }

        var ctx = TryPrepareContext(session, packet);
        if (ctx?.Source.ItemInstance is not WearableInstance wearable)
        {
            return tracker.Outcome == UpgradeOutcome.Failure ? "GearDestroyed" : "PrepareFailed";
        }

        var state = ctx.Data<RarifyRollState>();
        var target = TargetRare(session, wearable, state);

        // R8 裝備再衝失敗（護符保底、rare 不變）時 rare 已達下限，但並未擲中 R8 帶，故要繼續衝直至下一次擲中。
        // 稀鎖開啟時不套用這條：稀有度已達目標就停，包括 R8 的保護失敗。
        var failedAtCeiling = target >= MaxRarity
            && wearable.Rare >= MaxRarity
            && tracker.Outcome == UpgradeOutcome.ProtectedSave;
        var rarityOpen = wearable.Rare < target || (!auto.RareLockActive && failedAtCeiling);
        if (!CanAfford(session, ctx, out var rejection))
        {
            return rejection?.Message == Game18NConstString.NotEnoughGold ? "OutOfGold" : "OutOfMaterial";
        }

        // 稀鎖優先於頁一至頁五：盾效凍結後頁條件不再決定續衝，停機原因維持 RareLockReached。
        if (auto.RareLockActive)
        {
            return rarityOpen && target > 0 ? null : "RareLockReached";
        }

        if (auto.HasAnyCondition)
        {
            var options = shellOptionService.Load(wearable.Id) ?? [];
            var page = AutoBetConditionMatcher.FirstMatchedPage(auto, options);
            if (page > 0)
            {
                return $"MatchedPage:{page}";
            }

            return rarityOpen || CanRerollShells(wearable, state) ? null : "RareReached";
        }

        return rarityOpen && target > 0 ? null : "RareReached";
    }

    private string InferStop(ClientSession session, UpgradePacket packet, RoundTracker tracker, IReadOnlyList<IPacket> packets)
    {
        if (tracker.Outcome == UpgradeOutcome.Failure)
        {
            return "GearDestroyed";
        }

        if (TryReject(session, packet) is not null)
        {
            return "Rejected";
        }

        if (packets.Count == 0)
        {
            return "PrepareFailed";
        }

        return "RareReached";
    }

    private static bool CanRerollShells(WearableInstance wearable, RarifyRollState state) =>
        state.Amulet is { ItemInstance.Item.Effect: ItemEffectType.RandomHeroic }
        || (state.Amulet is { } worn && IsLegendaryAmulet(worn) && wearable.Item.IsHeroic);

    // Trace-driven message ids (NosCore.Packets.Game18NConstString):
    //   147 GambleSuccessful               → "Gamble successful! Rarity level: %d"
    //   146 GambleItemDisappeared          → "The item was destroyed as the rarity level change failed!"
    //  1079 RarityUnchangedProtectionScroll → "The rarity level remains unchanged thanks to the protection scroll."
    // Previous implementation used 547 (Amulet-specific success copy) and 1398 (precondition
    // "must be rarity 0"), which made failures look like gate rejections post-gold-deduction.
    protected override Game18NConstString SuccessMessage => Game18NConstString.GambleSuccessful;

    // Unprotected failure: item destroyed. Protected variant routes through ProtectedSave instead
    // of Failure, so FailureMessage only needs the destroy copy.
    protected override Game18NConstString FailureMessage => Game18NConstString.GambleItemDisappeared;

    // Protected failure: scroll absorbs the destroy, item stays at its original rare.
    // `GambleFailedButSurvived` is the say line and `RarityUnchangedProtectionScroll` the dialog.
    protected override Game18NConstString ProtectedSaveMessage =>
        Game18NConstString.RarityUnchangedProtectionScroll;

    protected override Game18NConstString SayMessageFor(UpgradeOutcome outcome) =>
        outcome == UpgradeOutcome.ProtectedSave
            ? Game18NConstString.GambleFailedButSurvived
            : base.SayMessageFor(outcome);

    protected override IReadOnlyList<IPacket>? TryReject(ClientSession session, UpgradePacket packet)
    {
        if (WornBettingAmulet(session) is not { } amulet)
        {
            return null;
        }

        // 4261 對任何武器／防具都可用（唔受裝備類別限制），但跟 4262 一樣唔可以同保護卷並用。
        if (amulet.ItemInstance.Item.Effect == ItemEffectType.LegendaryAwakeningAmulet)
        {
            return IsProtected ? Refusal(Game18NConstString.UnequipTheAmuletFirstThenYou) : null;
        }

        var wearable = LoadRarifySource(session, packet)?.ItemInstance as WearableInstance;
        Game18NConstString? refusal = IsProtected
            ? Game18NConstString.UnequipTheAmuletFirstThenYou
            : wearable is null
                ? null
                : wearable.Item.IsHeroic != IsChampionAmulet(amulet)
                    ? Game18NConstString.YouAreWearingAnIncorrectAmulet
                    : amulet.ItemInstance.Item.OnlyForBoundItems && wearable.BoundCharacterId != session.Character.CharacterId
                        ? Game18NConstString.CanOnlyBeUsedOnBoundItems
                        : null;
        return refusal is { } message ? Refusal(message) : null;
    }

    private static IPacket[] Refusal(Game18NConstString message) =>
    [
        new MsgiPacket { Type = MessageType.Default, Message = message },
        new ShopEndPacket { Type = ShopEndPacketType.CloseSubWindow },
    ];

    // Overlay sessions follow the chosen item id inside the equipment bag, so a moved slot still hits the same item.
    private static InventoryItemInstance? LoadRarifySource(ClientSession session, UpgradePacket packet)
    {
        if (session.OverlayGearId is not { } id)
        {
            return LoadSource(session, packet);
        }

        var found = session.Character.InventoryService.GetAll()
            .FirstOrDefault(item => item.Type == NoscorePocketType.Equipment && item.ItemInstance.Id == id);
        if (found is null)
        {
            return null;
        }

        if (found.Slot < 0 || found.Slot > byte.MaxValue)
        {
            return null;
        }

        packet.Slot = (byte)found.Slot;
        packet.InventoryType = PocketType.Equipment;
        return found;
    }

    protected override UpgradeContext? TryPrepareContext(ClientSession session, UpgradePacket packet)
    {
        var source = LoadRarifySource(session, packet);
        if (source?.ItemInstance is not WearableInstance wearable || !IsWeaponOrArmor(wearable))
        {
            return null;
        }

        var worn = WornBettingAmulet(session);

        // 已達 rare 8 同官服一樣靜默拒絕，唔收費、唔毀裝；但身上穿住 4261（傳奇覺醒）或勇者祝福護符（4262／4264）時仍可再衝，
        // 否則 R8 裝備有符咒都被 NPC 擋死，傳奇重擲亦唔受此限。
        var reachesAboveCeiling = worn is not null
            && (worn.ItemInstance.Item.Effect == ItemEffectType.LegendaryAwakeningAmulet || IsChampionAmulet(worn));
        if (wearable.Rare < 0 || (!reachesAboveCeiling && wearable.Rare >= MaxRarity))
        {
            return null;
        }

        var materials = new List<MaterialCost>
        {
            new(itemCatalog.GetMaterialVNum(MaterialType.CellaPowder), BaseCellonCost),
        };
        if (IsProtected)
        {
            materials.Add(new MaterialCost(itemCatalog.GetMaterialVNum(MaterialType.EquipmentProtectionScroll), 1));
        }

        return new UpgradeContext(
            Source: source,
            Target: null,
            GoldCost: BaseGoldCost,
            MaterialCosts: materials,
            ExtraData: new RarifyRollState((sbyte)wearable.Rare, worn, CarriedRisingAmulet(session, wearable),
                session.AutoBet.RareLockActive));
    }

    // Walk the bands descending from rare 7. First band the roll falls into whose
    // protection guard passes wins. If every band is skipped (scroll) or no band matches,
    // outcome is Failure (unprotected → destroy) or ProtectedSave (scroll absorbs).
    protected override UpgradeOutcome DetermineOutcome(double roll, UpgradeContext ctx)
    {
        var state = ctx.Data<RarifyRollState>();
        if (state.RisingAmulet is not null)
        {
            state.NewRare = (sbyte)(state.OriginalRare + 1);
            return UpgradeOutcome.Success;
        }

        var rnd = roll * 80.0;
        var heroicGear = ((WearableInstance)ctx.Source.ItemInstance).Item.IsHeroic;
        var champion = state.Amulet is { } worn && (IsChampionAmulet(worn) || (IsLegendaryAmulet(worn) && heroicGear));
        var chanceFactor = state.Amulet?.ItemInstance.Item.Effect
            is ItemEffectType.RedAmulet or ItemEffectType.Heroic or ItemEffectType.RandomHeroic
            or ItemEffectType.LegendaryAwakeningAmulet
            ? BlessingAmuletChanceFactor
            : 1;

        foreach (var (rare, threshold) in champion ? ChampionBands : NormalBands)
        {
            if (rnd >= threshold * chanceFactor)
            {
                continue;
            }
            // Scroll protection: skip any band that doesn't improve the current rare.
            if (IsProtected && rare <= state.OriginalRare)
            {
                continue;
            }
            state.NewRare = rare;
            return UpgradeOutcome.Success;
        }

        return IsProtected || state.Amulet is not null ? UpgradeOutcome.ProtectedSave : UpgradeOutcome.Failure;
    }

    protected override async Task StoreOutcomeAsync(UpgradeContext ctx, UpgradeOutcome outcome)
    {
        var state = ctx.Data<RarifyRollState>();
        if (LastRound.Value is { } tracker)
        {
            tracker.Outcome = outcome;
        }

        if (outcome != UpgradeOutcome.Success)
        {
            return;
        }

        // 4261 與 4262 成功時一併重擲殼屬性並綁定裝備（4264 固定護符保留原有殼效不進入此分支）；4261 只對勇者裝重擲。
        // 稀鎖開啟時完全跳過重洗，保留原本整組盾效、盾效等級與單條鎖定。
        var wearable = (WearableInstance)ctx.Source.ItemInstance;
        var shouldRollShells = !state.RareLockActive
            && (state.Amulet is { ItemInstance.Item.Effect: ItemEffectType.RandomHeroic }
                || (state.Amulet is { } worn && IsLegendaryAmulet(worn) && wearable.Item.IsHeroic));
        if (shouldRollShells)
        {
            wearable.BoundCharacterId ??= ctx.Source.CharacterId;
            var honorLock = state.Amulet is { } amulet && IsLegendaryAmulet(amulet);
            await legendaryAwakening.ApplyAsync(wearable, state.NewRare, honorLock);
        }
    }

    protected override bool AnnounceRound(ClientSession session) => !session.AutoBet.Run.MuteRoundMessages;

    protected override void ConsumeFixedSlots(ClientSession session, UpgradeContext ctx)
    {
        var state = ctx.Data<RarifyRollState>();
        if (state.RisingAmulet is { } rising)
        {
            session.Character.InventoryService.RemoveItemAmountFromInventory(1, rising.ItemInstanceId);
        }
        else if (state.Amulet is { } amulet)
        {
            SpendBettingAmulet(session, state, amulet);
        }
    }

    private void SpendBettingAmulet(ClientSession session, RarifyRollState state, InventoryItemInstance amulet)
    {
        var vnum = amulet.ItemInstance.ItemVNum;
        if (amulet.ItemInstance.Item.IsStackableMainAmulet())
        {
            // 主要格可疊加護符（4261／4262）：每件享有 EffectValue（預設 3）次使用機會。
            // 啟用代理的 DurabilityPoint 記錄目前啟封件剩餘次數；歸零時才由主要格扣 1 件展開，總次數歸零才補發或卸除。
            var inventory = session.Character.InventoryService;
            if (amulet.ItemInstance.DurabilityPoint <= 0)
            {
                state.AmuletPocketPackets.AddRange(inventory.RemoveItemAmountByVNum(vnum, 1));
                amulet.ItemInstance.DurabilityPoint = amulet.ItemInstance.Item.StackableAmuletUsesPerItem();
            }

            amulet.ItemInstance.DurabilityPoint--;
            if (inventory.GetStackableAmuletRemainingUses(amulet.ItemInstance) > 0)
            {
                return;
            }

            if (TryRefillStackableAmulet(session, vnum, state.AmuletPocketPackets))
            {
                state.AmuletExpired = true;
                state.AmuletRefilled = true;
                return;
            }

            inventory.DeleteFromTypeAndSlot(NoscorePocketType.Wear, EquipmentType.Amulet);
            state.AmuletExpired = true;
            return;
        }

        state.AmuletExpired = SpendAmuletUse(session, amulet);
        // 用完嘅護符喺 AutoRefillAmuletVNums 內就即刻補一件新嘅並穿上，玩家唔使再 CreateItem。
        state.AmuletRefilled = state.AmuletExpired && TryRefillAmulet(session, vnum);
    }

    private bool TryRefillStackableAmulet(ClientSession session, short vnum, List<IPacket> pocketPackets)
    {
        if (!worldConfiguration.Value.AutoRefillAmuletVNums.Contains(vnum))
        {
            return false;
        }

        // 每件主要格護符本身即含 EffectValue 次使用，自動補發只補 1 件（同裝備格護符補 1 件一致）。
        var fresh = itemGeneration.Create(vnum);
        fresh.Amount = 1;
        var placed = session.Character.InventoryService.AddItemToPocket(
            InventoryItemInstance.Create(fresh, session.Character.CharacterId));
        if (placed is not { Count: > 0 })
        {
            return false;
        }

        foreach (var slot in placed)
        {
            pocketPackets.Add(slot.GeneratePocketChange(slot.Type.ToPocketType(), slot.Slot));
        }

        return true;
    }

    protected override async Task EmitOutcomeEffectsAsync(ClientSession session, UpgradeContext ctx,
        UpgradeOutcome outcome, List<IPacket> playerPackets)
    {
        await base.EmitOutcomeEffectsAsync(session, ctx, outcome, playerPackets);
        var state = ctx.Data<RarifyRollState>();
        if (state.AmuletRefilled)
        {
            await AnnounceRefilledAmuletAsync(session, playerPackets);
        }
        else if (state.AmuletExpired)
        {
            await AnnounceExpiredAmuletAsync(session, playerPackets, announce: !session.AutoBet.Run.MuteRoundMessages);
        }
        else if (state.Amulet is not null)
        {
            // 護符扣減次數後即時更新 Card 62 狀態圖示剩餘次數。
            playerPackets.Add(session.Character.GenerateAmuletBuff(clock));
        }
    }

    private bool TryRefillAmulet(ClientSession session, short vnum)
    {
        if (!worldConfiguration.Value.AutoRefillAmuletVNums.Contains(vnum))
        {
            return false;
        }

        var inventory = session.Character.InventoryService;
        if (inventory.LoadBySlotAndType((short)EquipmentType.Amulet, NoscorePocketType.Wear) is not null)
        {
            return false;
        }

        var fresh = itemGeneration.Create(vnum);
        // 同 WearHandler 穿上時一致：綁定角色，限時護符由此刻起計。
        fresh.BoundCharacterId = session.Character.CharacterId;
        if (fresh.Item.ItemValidTime > 0)
        {
            fresh.ItemDeleteTime = clock.GetCurrentInstant().Plus(Duration.FromSeconds(fresh.Item.ItemValidTime));
        }

        var placed = inventory.AddItemToPocket(InventoryItemInstance.Create(fresh, session.Character.CharacterId),
            NoscorePocketType.Wear, (short)EquipmentType.Amulet);
        return placed is { Count: > 0 };
    }

    private bool SavedByAmulet(UpgradeContext ctx, UpgradeOutcome outcome) =>
        outcome == UpgradeOutcome.ProtectedSave && !IsProtected && ctx.Data<RarifyRollState>().Amulet is not null;

    private static InventoryItemInstance? WornBettingAmulet(ClientSession session)
    {
        var amulet = WornAmulet(session, ItemEffectType.RedAmulet, ItemEffectType.BlueAmulet, ItemEffectType.Heroic,
            ItemEffectType.RandomHeroic, ItemEffectType.HeroicProtectionAmulet, ItemEffectType.LegendaryAwakeningAmulet);
        if (amulet is not null
            && amulet.ItemInstance.Item.IsStackableMainAmulet()
            && session.Character.InventoryService.GetStackableAmuletRemainingUses(amulet.ItemInstance) <= 0)
        {
            return null;
        }

        return amulet;
    }

    private static bool IsChampionAmulet(InventoryItemInstance amulet) =>
        amulet.ItemInstance.Item.Effect
            is ItemEffectType.Heroic or ItemEffectType.RandomHeroic or ItemEffectType.HeroicProtectionAmulet;

    private static bool IsLegendaryAmulet(InventoryItemInstance amulet) =>
        amulet.ItemInstance.Item.Effect == ItemEffectType.LegendaryAwakeningAmulet;

    private static bool ReachesRareEight(InventoryItemInstance amulet) =>
        IsChampionAmulet(amulet) || IsLegendaryAmulet(amulet);

    private InventoryItemInstance? CarriedRisingAmulet(ClientSession session, WearableInstance wearable)
    {
        var (effect, ceiling) = wearable.Item.IsHeroic
            ? (ItemEffectType.HeroicRarityIncreaseAmulet, MaxRarity)
            : (ItemEffectType.RarityIncreaseAmulet, (sbyte)(MaxRarity - 1));
        return wearable.Rare < ceiling
            ? session.Character.InventoryService.GetAll()
                .FirstOrDefault(i => i.Type != NoscorePocketType.Wear && i.ItemInstance.Item.Effect == effect)
            : null;
    }

    protected override void ApplySuccess(UpgradeContext ctx)
    {
        var wearable = (WearableInstance)ctx.Source.ItemInstance;
        wearable.Rare = ctx.Data<RarifyRollState>().NewRare;
        // Re-roll the rarity-driven stat bonuses (defence for armor, damage/concentrate for
        // weapons) to match the new rare tier.
        wearable.SetRarityPoint(rarityPoints, Random);
    }

    protected override void ApplyFailure(ClientSession session, UpgradeContext ctx)
    {
        session.Character.InventoryService.RemoveItemAmountFromInventory(1, ctx.Source.ItemInstanceId);
    }

    protected override IEnumerable<IPacket> BuildPocketRefresh(UpgradeContext ctx, UpgradeOutcome outcome)
    {
        yield return RefreshSource(ctx, destroyed: outcome == UpgradeOutcome.Failure);
        var state = ctx.Data<RarifyRollState>();
        if (state.RisingAmulet is { } rising)
        {
            yield return ((InventoryItemInstance?)null).GeneratePocketChange(rising.Type.ToPocketType(), rising.Slot);
        }

        foreach (var packet in state.AmuletPocketPackets)
        {
            yield return packet;
        }
    }

    protected override int? OutcomeEffect(UpgradeOutcome outcome) => outcome switch
    {
        UpgradeOutcome.Success => 3005,
        UpgradeOutcome.ProtectedSave => 3004,
        _ => null,
    };

    // Success message 147 "Gamble successful! Rarity level: %d" carries the new rare as a
    // long arg so the client renders the actual outcome rather than a generic confirmation.
    protected override SayiPacket? BuildSay(ClientSession session, UpgradeContext ctx, UpgradeOutcome outcome,
        Game18NConstString message)
    {
        if (ctx.Data<RarifyRollState>().RisingAmulet is not null)
        {
            return base.BuildSay(session, ctx, outcome, Game18NConstString.RarityLevelIncreased);
        }

        var say = base.BuildSay(session, ctx, outcome,
            SavedByAmulet(ctx, outcome) ? Game18NConstString.ItemSurvivedWithProtection : message);
        if (say is not null && outcome == UpgradeOutcome.Success)
        {
            say.ArgumentType = IntegerArgument;
            say.Game18NArguments.Add((long)ctx.Data<RarifyRollState>().NewRare);
        }

        return say;
    }

    protected override MsgiPacket BuildMsgi(UpgradeContext ctx, UpgradeOutcome outcome,
        Game18NConstString message)
    {
        if (SavedByAmulet(ctx, outcome))
        {
            return base.BuildMsgi(ctx, outcome, Game18NConstString.ItemSurvivedWithProtection);
        }

        if (ctx.Data<RarifyRollState>().RisingAmulet is not null)
        {
            return base.BuildMsgi(ctx, outcome, Game18NConstString.RarityLevelIncreased);
        }

        if (outcome != UpgradeOutcome.Success)
        {
            return base.BuildMsgi(ctx, outcome, message);
        }
        var newRare = ctx.Data<RarifyRollState>().NewRare;
        return new MsgiPacket
        {
            Type = MessageType.Default,
            Message = message,
            Game18NArguments = new Game18NArguments(1) { (long)newRare },
        };
    }

    private SpendSnapshot CaptureSpend(ClientSession session)
    {
        var worn = session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear);
        return new SpendSnapshot(
            session.Character.Gold,
            Count(session, itemCatalog.GetMaterialVNum(MaterialType.CellaPowder)),
            Count(session, itemCatalog.GetMaterialVNum(MaterialType.EquipmentProtectionScroll)),
            Count(session, OptionLockScrolls.Lock),
            Count(session, OptionLockScrolls.Unlock),
            worn?.ItemInstance.ItemVNum ?? 0,
            worn is null ? 0 : AmuletUses(session, worn),
            RisingCount(session),
            RisingVNum(session),
            Count(session, LegendaryScrollVNum));
    }

    private static string? ScrollCapStop(ClientSession session)
    {
        var cap = session.AutoBet.MaxScrolls;
        return cap > 0 && session.AutoBet.Run.SegmentScrollsUsed >= cap ? "MaxScrolls" : null;
    }

    private void RecordSpend(ClientSession session, SpendSnapshot before)
    {
        var run = session.AutoBet.Run;
        if (!run.Recording)
        {
            return;
        }

        var gold = before.Gold - session.Character.Gold;
        if (gold > 0)
        {
            run.GoldSpent += gold;
            run.SegmentGold += gold;
        }

        AddDelta(run, itemCatalog.GetMaterialVNum(MaterialType.CellaPowder), before.Cellon, Count(session, itemCatalog.GetMaterialVNum(MaterialType.CellaPowder)));
        AddDelta(run, itemCatalog.GetMaterialVNum(MaterialType.EquipmentProtectionScroll), before.Scrolls,
            Count(session, itemCatalog.GetMaterialVNum(MaterialType.EquipmentProtectionScroll)));
        AddDelta(run, OptionLockScrolls.Lock, before.LockScrolls, Count(session, OptionLockScrolls.Lock));
        AddDelta(run, OptionLockScrolls.Unlock, before.UnlockScrolls, Count(session, OptionLockScrolls.Unlock));

        var worn = session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear);
        var usesNow = worn is null || worn.ItemInstance.ItemVNum != before.AmuletVNum ? 0 : AmuletUses(session, worn);
        var used = before.AmuletUses - usesNow;
        if (before.AmuletVNum > 0 && used > 0)
        {
            run.AmuletUses += used;
            run.SegmentAmuletUses += used;
            run.AddConsumed(before.AmuletVNum, used);
        }

        var risingUsed = before.Rising - RisingCount(session);
        if (risingUsed > 0)
        {
            run.AddConsumed(before.RisingVNum, risingUsed);
        }

        // 只在主要格 4261 數量下降時算消耗一粒。啟封後的兩次使用不增加 ScrollsUsed。
        var scrollsUsed = before.LegendaryScrolls - Count(session, LegendaryScrollVNum);
        if (scrollsUsed > 0)
        {
            run.ScrollsUsed += scrollsUsed;
            run.SegmentScrollsUsed += scrollsUsed;
        }

        if (gold > 0 || used > 0 || risingUsed > 0)
        {
            run.Attempts++;
            run.SegmentAttempts++;
        }
    }

    private static void AddDelta(AutoBetRunState run, short vnum, int before, int after) =>
        run.AddConsumed(vnum, before - after);

    private static bool SpendHappened(ClientSession session, SpendSnapshot before) =>
        session.Character.Gold < before.Gold;

    private static int Count(ClientSession session, short vnum) =>
        vnum <= 0 ? 0 : session.Character.InventoryService.CountItem(vnum);

    private static int AmuletUses(ClientSession session, InventoryItemInstance worn) =>
        worn.ItemInstance.Item.IsStackableMainAmulet()
            ? session.Character.InventoryService.GetStackableAmuletRemainingUses(worn.ItemInstance)
            : Math.Max(worn.ItemInstance.DurabilityPoint, 0);

    private static int RisingCount(ClientSession session) =>
        session.Character.InventoryService.GetAll()
            .Where(item => item.Type != NoscorePocketType.Wear
                && item.ItemInstance.Item.Effect is ItemEffectType.RarityIncreaseAmulet or ItemEffectType.HeroicRarityIncreaseAmulet)
            .Sum(item => item.ItemInstance.Amount);

    private static short RisingVNum(ClientSession session) =>
        session.Character.InventoryService.GetAll()
            .Where(item => item.Type != NoscorePocketType.Wear
                && item.ItemInstance.Item.Effect is ItemEffectType.RarityIncreaseAmulet or ItemEffectType.HeroicRarityIncreaseAmulet)
            .Select(item => item.ItemInstance.ItemVNum)
            .FirstOrDefault();

    private const short LegendaryScrollVNum = 4261;

    private static class OptionLockScrolls
    {
        public const short Lock = NosCore.GameObject.Services.OptionLockService.OptionLockService.LockScrollVNum;
        public const short Unlock = NosCore.GameObject.Services.OptionLockService.OptionLockService.UnlockScrollVNum;
    }

    private readonly record struct SpendSnapshot(
        long Gold, int Cellon, int Scrolls, int LockScrolls, int UnlockScrolls,
        short AmuletVNum, int AmuletUses, int Rising, short RisingVNum, int LegendaryScrolls);

    private sealed class RarifyRollState
    {
        public RarifyRollState(sbyte originalRare, InventoryItemInstance? amulet, InventoryItemInstance? risingAmulet,
            bool rareLockActive)
        {
            OriginalRare = originalRare;
            Amulet = amulet;
            RisingAmulet = risingAmulet;
            RareLockActive = rareLockActive;
        }

        public bool RareLockActive { get; }

        public sbyte OriginalRare { get; }

        public InventoryItemInstance? Amulet { get; }

        public InventoryItemInstance? RisingAmulet { get; }

        public bool AmuletExpired { get; set; }

        public bool AmuletRefilled { get; set; }

        public List<IPacket> AmuletPocketPackets { get; } = [];

        public sbyte NewRare { get; set; }
    }
}
