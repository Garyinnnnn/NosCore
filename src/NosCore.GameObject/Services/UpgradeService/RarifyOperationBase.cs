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
// A worn Legendary Awakening Amulet (4261) takes any weapon or armor. On unbound champion gear or
// champion gear bound to its owner it replaces the roll: the rarity is re-rolled uniformly (1 to
// the rare ceiling, whatever it was before), the gear is bound to the gambler, every shell option
// is re-rolled from the PvP slot table with fixed value ranges, and the gear is never destroyed;
// no protection scroll is needed. On any other gear (including gear bound to another player) it is
// not refused: it just acts as a protection amulet (the failure is saved, no re-roll).
// Each gamble spends one of its uses like the other worn amulets, and AutoRefillAmuletVNums wears a fresh one.
public abstract class RarifyOperationBase(IRandomProvider random, IGameLanguageLocalizer localizer,
        IItemCatalog itemCatalog, IRarityPointService rarityPoints,
        IOptions<WorldConfiguration> worldConfiguration, IItemGenerationService itemGeneration, IClock clock,
        ILegendaryAwakeningService legendaryAwakening)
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

    // 單次請求最多連衝幾輪，避免下限無法達到（例如全靠護符保底）時無限迴圈。
    private const int MaxChainRounds = 200;

    // world.yml MinRareOnNpcUpgrade：衝裝下限（目標 rare）。0＝關閉（官服，一擊一輪）。
    // 只有勇者裝搭配可達 R8 的護符（傳奇覺醒 4261、勇者護符、或背包內勇者升稀護符）才可衝到 R8；
    // 其餘情況最高只能到 R7，因此將下限封頂在 7，避免空燒材料直到 200 輪上限。
    private sbyte TargetRare(WearableInstance wearable, RarifyRollState state)
    {
        var canReachMax = wearable.Item.IsHeroic
            && (state.LegendaryAmulet is not null
                || state.RisingAmulet is not null
                || (state.Amulet is { } worn && IsChampionAmulet(worn)));
        return (sbyte)Math.Min((int)worldConfiguration.Value.MinRareOnNpcUpgrade,
            canReachMax ? MaxRarity : MaxRarity - 1);
    }

    // 玩家按一次就連續衝，直至 rare 達到下限先停；毀裝、買唔起材料／金幣、護符用完且無自動補上、或被護符規則拒絕都會停。
    // 每輪都係完整一輪（扣料、扣金、骰點），只係唔使玩家逐次再按。
    public override async Task<IReadOnlyList<IPacket>> ExecuteAsync(ClientSession session, UpgradePacket packet)
    {
        var startedWithAmulet = WornBettingAmulet(session) is not null;
        var packets = new List<IPacket>(await base.ExecuteAsync(session, packet));
        for (var round = 1; round < MaxChainRounds && ShouldChain(session, packet, startedWithAmulet); round++)
        {
            // 只保留最後一輪嘅關閉視窗封包。
            packets.RemoveAll(p => p is ShopEndPacket);
            packets.AddRange(await base.ExecuteAsync(session, packet));
        }

        return packets;
    }

    private bool ShouldChain(ClientSession session, UpgradePacket packet, bool startedWithAmulet)
    {
        if (worldConfiguration.Value.MinRareOnNpcUpgrade == 0 || TryReject(session, packet) is not null)
        {
            return false;
        }

        // 若原本靠身上護符防爆（非保護卷且未自動補上），護符用完消失後即停，避免下一輪裸衝毀裝。
        if (startedWithAmulet && !IsProtected && WornBettingAmulet(session) is null)
        {
            return false;
        }

        var ctx = TryPrepareContext(session, packet);
        if (ctx?.Source.ItemInstance is not WearableInstance wearable)
        {
            return false;
        }

        var state = ctx.Data<RarifyRollState>();
        return wearable.Rare < TargetRare(wearable, state)
            && CanAfford(session, ctx, out _);
    }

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

        // 傳奇覺醒符咒（4261）對任何武器／防具都可用：勇者綁定裝走重擲，其餘當防爆護符，所以唔受下面嘅限制。
        if (amulet.ItemInstance.Item.Effect == ItemEffectType.LegendaryAwakeningAmulet)
        {
            return null;
        }

        var wearable = LoadSource(session, packet)?.ItemInstance as WearableInstance;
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

    protected override UpgradeContext? TryPrepareContext(ClientSession session, UpgradePacket packet)
    {
        var source = LoadSource(session, packet);
        if (source?.ItemInstance is not WearableInstance wearable || !IsWeaponOrArmor(wearable))
        {
            return null;
        }

        // 讀「身上穿著」嗰件：未綁定或已綁定本人嘅勇者裝走傳奇重擲（重擲後自動綁定）；
        // 綁定其他人或非勇者裝時，4261 只當防爆護符（走 Amulet）。
        var worn = WornBettingAmulet(session);
        var ownedOrUnbound = wearable.BoundCharacterId is null || wearable.BoundCharacterId == session.Character.CharacterId;
        var legendary = worn is { ItemInstance.Item.Effect: ItemEffectType.LegendaryAwakeningAmulet }
            && wearable.Item.IsHeroic && ownedOrUnbound
            ? worn
            : null;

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
        if (IsProtected && legendary is null)
        {
            materials.Add(new MaterialCost(itemCatalog.GetMaterialVNum(MaterialType.EquipmentProtectionScroll), 1));
        }

        return new UpgradeContext(
            Source: source,
            Target: null,
            GoldCost: BaseGoldCost,
            MaterialCosts: materials,
            ExtraData: new RarifyRollState((sbyte)wearable.Rare,
                legendary is null ? worn : null,
                legendary is null ? CarriedRisingAmulet(session, wearable) : null,
                legendary));
    }

    // Walk the bands descending from rare 7. First band the roll falls into whose
    // protection guard passes wins. If every band is skipped (scroll) or no band matches,
    // outcome is Failure (unprotected → destroy) or ProtectedSave (scroll absorbs).
    protected override UpgradeOutcome DetermineOutcome(double roll, UpgradeContext ctx)
    {
        var state = ctx.Data<RarifyRollState>();
        if (state.LegendaryAmulet is not null)
        {
            // 均勻重擲 R1～上限，同原本稀有度無關。
            state.NewRare = (sbyte)(1 + Math.Min((int)(roll * MaxRarity), MaxRarity - 1));
            return UpgradeOutcome.Success;
        }

        if (state.RisingAmulet is not null)
        {
            state.NewRare = (sbyte)(state.OriginalRare + 1);
            return UpgradeOutcome.Success;
        }

        var rnd = roll * 80.0;
        var champion = state.Amulet is { } worn && IsChampionAmulet(worn);
        var chanceFactor = state.Amulet?.ItemInstance.Item.Effect
            is ItemEffectType.RedAmulet or ItemEffectType.Heroic or ItemEffectType.RandomHeroic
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
        if (outcome != UpgradeOutcome.Success)
        {
            return;
        }

        // 4261（傳奇覺醒符咒）及 4262（勇者祝福護符 隨機）成功時一併重擲殼屬性並綁定裝備，
        // 避免未穿戴過的勇者裝或 4262 衝裝後冇殼效（4264 固定護符保留原有殼效不進入此分支）。
        var shouldRollShells = state.LegendaryAmulet is not null
            || state.Amulet is { ItemInstance.Item.Effect: ItemEffectType.RandomHeroic };
        if (shouldRollShells)
        {
            var wearable = (WearableInstance)ctx.Source.ItemInstance;
            wearable.BoundCharacterId ??= ctx.Source.CharacterId;
            await legendaryAwakening.ApplyAsync(wearable, state.NewRare);
        }
    }

    protected override void ConsumeFixedSlots(ClientSession session, UpgradeContext ctx)
    {
        var state = ctx.Data<RarifyRollState>();
        if (state.LegendaryAmulet is { } legendary)
        {
            SpendBettingAmulet(session, state, legendary);
        }
        else if (state.RisingAmulet is { } rising)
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
            // 主要格可疊加護符（4261／4262）：每次衝裝同步扣主要格堆疊 1 個；歸零時依設定補發或自動卸除護符格。
            state.AmuletPocketPackets.AddRange(session.Character.InventoryService.RemoveItemAmountByVNum(vnum, 1));
            if (session.Character.InventoryService.CountItem(vnum) > 0)
            {
                return;
            }

            if (TryRefillStackableAmulet(session, vnum, state.AmuletPocketPackets))
            {
                state.AmuletExpired = true;
                state.AmuletRefilled = true;
                return;
            }

            session.Character.InventoryService.DeleteFromTypeAndSlot(NoscorePocketType.Wear, EquipmentType.Amulet);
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

        var fresh = itemGeneration.Create(vnum);
        fresh.Amount = Math.Max((short)1, (short)fresh.Item.EffectValue);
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
            await AnnounceExpiredAmuletAsync(session, playerPackets);
        }
        else if (state.LegendaryAmulet is not null || state.Amulet is not null)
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
            && session.Character.InventoryService.CountItem(amulet.ItemInstance.ItemVNum) <= 0)
        {
            return null;
        }

        return amulet;
    }

    private static bool IsChampionAmulet(InventoryItemInstance amulet) =>
        amulet.ItemInstance.Item.Effect
            is ItemEffectType.Heroic or ItemEffectType.RandomHeroic or ItemEffectType.HeroicProtectionAmulet;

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

    private sealed class RarifyRollState
    {
        public RarifyRollState(sbyte originalRare, InventoryItemInstance? amulet, InventoryItemInstance? risingAmulet,
            InventoryItemInstance? legendaryAmulet)
        {
            OriginalRare = originalRare;
            Amulet = amulet;
            RisingAmulet = risingAmulet;
            LegendaryAmulet = legendaryAmulet;
        }

        public sbyte OriginalRare { get; }

        public InventoryItemInstance? Amulet { get; }

        public InventoryItemInstance? RisingAmulet { get; }

        public InventoryItemInstance? LegendaryAmulet { get; }

        public bool AmuletExpired { get; set; }

        public bool AmuletRefilled { get; set; }

        public List<IPacket> AmuletPocketPackets { get; } = [];

        public sbyte NewRare { get; set; }
    }
}
