using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NosCore.Data.CommandPackets;
using NosCore.Data.Enumerations;
using NosCore.Data.Enumerations.Items;
using NosCore.Data.Packets;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.GameObject.Services.InventoryService;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.GameObject.Services.NpcDialogService;
using NosCore.GameObject.Services.ShopService;
using NosCore.GameObject.Services.ShellOptionService;
using NosCore.GameObject.Services.UpgradeService;
using NosCore.Packets.ClientPackets.Player;
using NosCore.Packets.Enumerations;
using NosCore.Shared.Enumerations;

namespace NosCore.GameObject.Services.OptionLockService;

public interface IOptionLockOverlayService
{
    Task MarkReadyAsync(ClientSession session);

    Task OpenLockAsync(ClientSession session, WearableInstance gear);

    Task OpenFromNpcAsync(ClientSession session);

    Task FollowGearAsync(ClientSession session, WearableInstance gear);

    Task<bool> TryHoldRarifyAsync(ClientSession session, UpgradePacket packet);

    Task HandleAsync(ClientSession session, NsUiPacket packet);
}

public sealed class OptionLockOverlayService(
    IOptionLockService optionLock,
    IShellOptionService shellOptionService,
    IEnumerable<IUpgradeOperation> operations,
    INpcDialogService npcDialogService,
    INpcServiceCatalog npcServices) : IOptionLockOverlayService
{
    // Legendary shell rolls currently top out at 1000.
    private const int MaxConditionValue = 1000;

    public Task MarkReadyAsync(ClientSession session)
    {
        session.UiOverlayReady = true;
        return Task.CompletedTask;
    }

    public async Task OpenLockAsync(ClientSession session, WearableInstance gear)
    {
        session.OverlayGearId = gear.Id;
        session.OverlayMode = "shield";
        session.OverlayVisible = true;
        session.OverlayOpenedTick = Environment.TickCount64;
        await SendWindow(session, gear, "shield");
    }

    public async Task OpenFromNpcAsync(ClientSession session)
    {
        if (!session.UiOverlayReady)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (session.OverlayVisible && now - session.OverlayOpenedTick < 800)
        {
            return;
        }

        session.OverlayOpenedTick = now;
        session.OverlayMode = "rarify";
        session.OverlayVisible = true;
        if (FindGear(session) is { } gear)
        {
            await SendWindow(session, gear, "rarify");
            return;
        }

        await SendEmptyWindow(session, "rarify");
    }

    public async Task FollowGearAsync(ClientSession session, WearableInstance gear)
    {
        if (!session.UiOverlayReady || !session.OverlayVisible)
        {
            return;
        }

        session.OverlayGearId = gear.Id;
        await SendWindow(session, gear, "refresh");
    }

    public async Task<bool> TryHoldRarifyAsync(ClientSession session, UpgradePacket packet)
    {
        if (!session.UiOverlayReady
            || packet.UpgradeType is not (UpgradePacketType.RarifyItem or UpgradePacketType.RarifyItemProtected))
        {
            return false;
        }

        if (session.RarifyOverlayConfirmed)
        {
            session.RarifyOverlayConfirmed = false;
            session.PendingRarify = null;
            return false;
        }

        if (WornLegendary(session) is null)
        {
            return false;
        }

        if (session.Character.InventoryService.LoadBySlotAndType(packet.Slot, (NoscorePocketType)packet.InventoryType)?.ItemInstance
            is not WearableInstance gear)
        {
            return false;
        }

        var options = shellOptionService.Load(gear.Id).ToList();
        if (options.Count == 0)
        {
            return false;
        }

        if (!session.AutoBet.TargetRareSpecified && session.AutoBet.TargetRare <= 0)
        {
            session.AutoBet.TargetRare = gear.Item.IsHeroic ? (sbyte)8 : (sbyte)7;
        }

        session.PendingRarify = packet;
        session.OverlayGearId = gear.Id;
        session.OverlayMode = "rarify";
        var mode = session.OverlayVisible ? "refresh" : "rarify";
        session.OverlayVisible = true;
        session.OverlayOpenedTick = Environment.TickCount64;
        await SendWindow(session, gear, mode);
        return true;
    }

    public async Task HandleAsync(ClientSession session, NsUiPacket packet)
    {
        switch (packet.Action)
        {
            case "hello":
                await MarkReadyAsync(session);
                return;
            case "lock" when packet.Line is { } slot:
                await LockAsync(session, slot);
                return;
            case "unlock":
                await UnlockAsync(session);
                return;
            case "start":
                await StartAsync(session);
                return;
            case "cancel":
                session.PendingRarify = null;
                session.OverlayGearId = null;
                session.OverlayMode = null;
                session.OverlayVisible = false;
                session.AutoBet.RareLockActive = false;
                await session.SendPacketAsync(ClosePacket());
                return;
            case "set":
                await SetConditionAsync(session, packet);
                return;
            case "match" when packet.Page is { } page && packet.Line is { } count:
                SetMatch(session, page, count);
                await RefreshAsync(session);
                return;
            case "rarelock" when packet.Line is { } flag:
                session.AutoBet.RareLockActive = flag > 0;
                await RefreshAsync(session);
                return;
            case "target" when packet.Line is { } rare:
                session.AutoBet.TargetRare = (sbyte)Math.Clamp((int)rare, 0, 8);
                session.AutoBet.TargetRareSpecified = true;
                await RefreshAsync(session);
                return;
            case "clear" when packet.Page is { } clearPage:
                ClearPage(session, clearPage);
                await RefreshAsync(session);
                return;
            default:
                await Say(session, "輔助視窗指令無效。", SayColorType.Red);
                return;
        }
    }

    private async Task SetConditionAsync(ClientSession session, NsUiPacket packet)
    {
        if (packet.Page is not { } page || packet.Line is not { } row
            || page >= session.AutoBet.Pages.Length || row >= 10)
        {
            await Fail(session, "條件位置無效。");
            return;
        }

        var condition = session.AutoBet.Pages[page].Rows[row];
        condition.Level = packet.Level ?? 0;
        condition.Type = packet.Type ?? 0;
        condition.MinValue = packet.Value is { } min && min >= 0 ? Math.Min(min, MaxConditionValue) : null;
        ClampMatch(session.AutoBet.Pages[page]);
        await RefreshAsync(session);
    }

    private static void SetMatch(ClientSession session, byte page, byte count)
    {
        if (page >= session.AutoBet.Pages.Length)
        {
            return;
        }

        session.AutoBet.Pages[page].MinMatchCount = count;
        ClampMatch(session.AutoBet.Pages[page]);
    }

    private static void ClampMatch(AutoBetPage page)
    {
        var filled = page.FilledCount;
        if (filled == 0)
        {
            page.MinMatchCount = 0;
            return;
        }

        if (page.MinMatchCount == 0)
        {
            return;
        }

        if (page.MinMatchCount > filled)
        {
            page.MinMatchCount = (byte)filled;
        }
    }

    private static void ClearPage(ClientSession session, byte page)
    {
        if (page >= session.AutoBet.Pages.Length)
        {
            return;
        }

        session.AutoBet.Pages[page].MinMatchCount = 0;
        foreach (var row in session.AutoBet.Pages[page].Rows)
        {
            row.Level = 0;
            row.Type = 0;
            row.MinValue = null;
        }
    }

    private async Task RefreshAsync(ClientSession session)
    {
        if (FindGear(session) is { } gear)
        {
            await SendWindow(session, gear, "refresh");
            return;
        }

        if (session.OverlayVisible)
        {
            await SendEmptyWindow(session, "refresh");
        }
    }

    private async Task LockAsync(ClientSession session, byte line)
    {
        if (FindGear(session) is not { } gear)
        {
            await Fail(session, "請重新打開鎖定視窗。");
            return;
        }

        var result = await optionLock.LockAsync(session.Character, gear, line);
        await Say(session, result.Message, result.Ok ? SayColorType.Green : SayColorType.Red);
        if (result.Ok)
        {
            await SendWindow(session, gear, "shield");
        }
    }

    private async Task UnlockAsync(ClientSession session)
    {
        if (FindGear(session) is not { } gear)
        {
            await Fail(session, "請重新打開鎖定視窗。");
            return;
        }

        var result = await optionLock.UnlockAsync(session.Character, gear);
        await Say(session, result.Message, result.Ok ? SayColorType.Green : SayColorType.Red);
        if (result.Ok)
        {
            await SendWindow(session, gear, "shield");
        }
    }

    private async Task StartAsync(ClientSession session)
    {
        if (session.PendingRarify is not { } packet)
        {
            await Fail(session, "沒有等待開始的沖裝。");
            return;
        }

        var operation = operations.FirstOrDefault(o => o.Kind == packet.UpgradeType);
        if (operation is null || !npcDialogService.IsOpen(session.Character, operation.Window))
        {
            session.PendingRarify = null;
            await Fail(session, "強化視窗已關閉，請重新選擇裝備。");
            return;
        }

        if (operation.Service is { } service
            && (npcDialogService.FindOpenNpc(session.Character, operation.Window) is not { } npc
                || !npcServices.Offers(npc, service)))
        {
            session.PendingRarify = null;
            await Fail(session, "強化視窗已關閉，請重新選擇裝備。");
            return;
        }

        session.RarifyOverlayConfirmed = true;
        session.OverlayVisible = false;
        await session.SendPacketAsync(ClosePacket());
        try
        {
            var packets = await operation.ExecuteAsync(session, packet);
            if (packets.Count > 0)
            {
                await session.SendPacketsAsync(packets);
            }
        }
        finally
        {
            session.PendingRarify = null;
            session.OverlayGearId = null;
            // Rare lock is only for this upgrade attempt.
            session.AutoBet.RareLockActive = false;
        }
    }

    private async Task SendWindow(ClientSession session, WearableInstance gear, string mode)
    {
        var options = shellOptionService.Load(gear.Id).ToList();
        var rows = string.Join(';', options.Select(option =>
            $"{option.Level},{option.Value},{ShellOptionNames.Label(gear, option)}"));
        var name = gear.Item.Name != null && gear.Item.Name.TryGetValue(session.Character.AccountLanguage, out var text)
            && !string.IsNullOrWhiteSpace(text)
            ? text
            : $"物品{gear.ItemVNum}";
        if (gear.Upgrade > 0)
        {
            name += $"+{gear.Upgrade}";
        }

        var conditions = string.Join(';', session.AutoBet.Pages.SelectMany((page, pageIndex) =>
            page.Rows.Select((row, rowIndex) => (page, pageIndex, row, rowIndex))
                .Where(item => item.row.IsSet)
                .Select(item =>
                    $"{item.pageIndex},{item.rowIndex},{item.row.Level},{item.row.Type},{item.row.MinValue ?? -1}")));
        var matches = string.Join(',', session.AutoBet.Pages.Select(page => page.MinMatchCount));
        var pool = string.Join(';', ShellOptionNames.For(gear).OrderBy(pair => pair.Key)
            .Select(pair => $"{pair.Key},{pair.Value}"));

        await session.SendPacketAsync(new NsUiWindowPacket
        {
            Mode = mode,
            Locked = gear.RerollTargetSlot is byte slot ? slot : (byte)0,
            Count = (byte)options.Count,
            Rare = (sbyte)gear.Rare,
            LockScrolls = (short)Math.Clamp(session.Character.InventoryService.CountItem(OptionLockService.LockScrollVNum), 0, short.MaxValue),
            UnlockScrolls = (short)Math.Clamp(session.Character.InventoryService.CountItem(OptionLockService.UnlockScrollVNum), 0, short.MaxValue),
            RareLock = (byte)(session.AutoBet.RareLockActive ? 1 : 0),
            TargetRare = session.AutoBet.TargetRareSpecified || session.AutoBet.TargetRare > 0
                ? session.AutoBet.TargetRare
                : (sbyte)7,
            GearName = name,
            Rows = string.IsNullOrEmpty(rows) ? "-" : rows,
            Conditions = string.IsNullOrEmpty(conditions) ? "-" : conditions,
            PageMatches = matches,
            Pool = string.IsNullOrEmpty(pool) ? "-" : pool,
        });
    }

    private async Task SendEmptyWindow(ClientSession session, string mode)
    {
        var conditions = string.Join(';', session.AutoBet.Pages.SelectMany((page, pageIndex) =>
            page.Rows.Select((row, rowIndex) => (page, pageIndex, row, rowIndex))
                .Where(item => item.row.IsSet)
                .Select(item =>
                    $"{item.pageIndex},{item.rowIndex},{item.row.Level},{item.row.Type},{item.row.MinValue ?? -1}")));
        var matches = string.Join(',', session.AutoBet.Pages.Select(page => page.MinMatchCount));
        var pool = string.Join(';', ShellOptionNames.ForWeapon().OrderBy(pair => pair.Key)
            .Select(pair => $"{pair.Key},{pair.Value}"));

        await session.SendPacketAsync(new NsUiWindowPacket
        {
            Mode = mode,
            Locked = 0,
            Count = 0,
            Rare = 0,
            LockScrolls = (short)Math.Clamp(session.Character.InventoryService.CountItem(OptionLockService.LockScrollVNum), 0, short.MaxValue),
            UnlockScrolls = (short)Math.Clamp(session.Character.InventoryService.CountItem(OptionLockService.UnlockScrollVNum), 0, short.MaxValue),
            RareLock = (byte)(session.AutoBet.RareLockActive ? 1 : 0),
            TargetRare = session.AutoBet.TargetRareSpecified || session.AutoBet.TargetRare > 0
                ? session.AutoBet.TargetRare
                : (sbyte)7,
            GearName = "尚未選擇裝備",
            Rows = "-",
            Conditions = string.IsNullOrEmpty(conditions) ? "-" : conditions,
            PageMatches = matches,
            Pool = pool,
        });
    }

    private static NsUiWindowPacket ClosePacket() => new()
    {
        Mode = "close",
        GearName = "-",
        Rows = "-",
        Conditions = "-",
        PageMatches = "-",
        Pool = "-",
    };

    private WearableInstance? FindGear(ClientSession session) =>
        session.OverlayGearId is { } id
            ? session.Character.InventoryService.GetAll()
                .Select(item => item.ItemInstance)
                .OfType<WearableInstance>()
                .FirstOrDefault(gear => gear.Id == id)
            : null;

    private static InventoryItemInstance? WornLegendary(ClientSession session) =>
        session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear) is { } amulet
        && amulet.ItemInstance.Item.Effect == ItemEffectType.LegendaryAwakeningAmulet
            ? amulet
            : null;

    private static Task Fail(ClientSession session, string message) => Say(session, message, SayColorType.Red);

    private static Task Say(ClientSession session, string message, SayColorType color) =>
        session.SendPacketAsync(session.Character.GenerateSay(message, color));
}
