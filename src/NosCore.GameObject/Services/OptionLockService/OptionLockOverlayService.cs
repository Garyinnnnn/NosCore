using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NosCore.Data.Dto;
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

    Task<bool> TryHoldRarifyAsync(ClientSession session, UpgradePacket packet);

    Task HandleAsync(ClientSession session, string action, byte? line);
}

public sealed class OptionLockOverlayService(
    IOptionLockService optionLock,
    IShellOptionService shellOptionService,
    IEnumerable<IUpgradeOperation> operations,
    INpcDialogService npcDialogService,
    INpcServiceCatalog npcServices) : IOptionLockOverlayService
{
    public Task MarkReadyAsync(ClientSession session)
    {
        session.UiOverlayReady = true;
        return Task.CompletedTask;
    }

    public async Task OpenLockAsync(ClientSession session, WearableInstance gear)
    {
        // Opening the shield-lock tab must not drop a rarify that is waiting for 開始強化.
        session.OverlayGearId = gear.Id;
        session.OverlayMode = "shield";
        await SendWindow(session, gear, "shield");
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

        session.PendingRarify = packet;
        session.OverlayGearId = gear.Id;
        session.OverlayMode = "rarify";
        await SendWindow(session, gear, "rarify");
        return true;
    }

    public async Task HandleAsync(ClientSession session, string action, byte? line)
    {
        switch (action)
        {
            case "hello":
                await MarkReadyAsync(session);
                return;
            case "lock" when line is { } slot:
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
                await session.SendPacketAsync(new NsUiWindowPacket { Mode = "close", GearName = "-", Rows = "-" });
                return;
            default:
                await Say(session, "覆蓋視窗指令無效。", SayColorType.Red);
                return;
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
        await session.SendPacketAsync(new NsUiWindowPacket { Mode = "close", GearName = "-", Rows = "-" });
        var packets = await operation.ExecuteAsync(session, packet);
        session.PendingRarify = null;
        session.OverlayGearId = null;
        if (packets.Count > 0)
        {
            await session.SendPacketsAsync(packets);
        }
    }

    private async Task SendWindow(ClientSession session, WearableInstance gear, string mode)
    {
        // Keep Load order so the shield-lock line number matches RerollTargetSlot.
        var options = shellOptionService.Load(gear.Id).ToList();
        var rows = string.Join(';', options.Select(option =>
            $"{option.Level},{option.Value},{OptionLockDialogService.OptionLabel(gear, option)}"));
        var name = gear.Item.Name != null && gear.Item.Name.TryGetValue(session.Character.AccountLanguage, out var text)
            && !string.IsNullOrWhiteSpace(text)
            ? text
            : $"物品{gear.ItemVNum}";
        if (gear.Upgrade > 0)
        {
            name += $"+{gear.Upgrade}";
        }

        await session.SendPacketAsync(new NsUiWindowPacket
        {
            Mode = mode,
            Locked = gear.RerollTargetSlot is byte slot ? slot : (byte)0,
            Count = (byte)options.Count,
            Rare = (sbyte)gear.Rare,
            LockScrolls = (short)Math.Clamp(session.Character.InventoryService.CountItem(OptionLockService.LockScrollVNum), 0, short.MaxValue),
            UnlockScrolls = (short)Math.Clamp(session.Character.InventoryService.CountItem(OptionLockService.UnlockScrollVNum), 0, short.MaxValue),
            GearName = name,
            Rows = string.IsNullOrEmpty(rows) ? "-" : rows,
        });
    }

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
