using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NosCore.Core.Configuration;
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
    INpcServiceCatalog npcServices,
    IOptions<WorldConfiguration> worldConfiguration) : IOptionLockOverlayService
{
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

    private async Task OpenFromHudAsync(ClientSession session)
    {
        if (!session.UiOverlayReady)
        {
            return;
        }

        if (session.PausedForConfirm)
        {
            session.OverlayVisible = true;
            if (FindGear(session) is { } pausedGear)
            {
                await SendWindow(session, pausedGear, "result");
            }
            else
            {
                await SendEmptyWindow(session, "result");
            }

            return;
        }

        if (session.OverlayVisible && session.OverlayMode == "stopped")
        {
            if (FindGear(session) is { } stoppedGear)
            {
                await SendWindow(session, stoppedGear, "stopped");
            }
            else
            {
                await SendEmptyWindow(session, "stopped");
            }

            return;
        }

        session.OverlayOpenedTick = 0;
        await OpenFromNpcAsync(session);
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

        if (worldConfiguration.Value.AllowRemoteAutoRarify
            && !session.Character.InventoryService.GetAll().Any(item =>
                item.Type == NoscorePocketType.Equipment && item.ItemInstance.Id == gear.Id))
        {
            return;
        }

        session.OverlayGearId = gear.Id;
        var followMode = session.PausedForConfirm ? "result"
            : session.OverlayMode == "stopped" ? "stopped"
            : "refresh";
        await SendWindow(session, gear, followMode);
    }

    public async Task<bool> TryHoldRarifyAsync(ClientSession session, UpgradePacket packet)
    {
        if (!session.UiOverlayReady
            || packet.UpgradeType is not (UpgradePacketType.RarifyItem or UpgradePacketType.RarifyItemProtected))
        {
            return false;
        }

        if (session.PausedForConfirm)
        {
            session.OverlayVisible = true;
            if (FindGear(session) is { } pausedGear)
            {
                await SendWindow(session, pausedGear, "result");
            }

            return true;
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
            case "open":
                await OpenFromHudAsync(session);
                return;
            case "pick" when packet.Value is { } picked:
                await PickAsync(session, picked);
                return;
            case "lock" when packet.Line is { } slot:
                await LockAsync(session, slot);
                return;
            case "unlock":
                await UnlockAsync(session);
                return;
            case "start":
                ApplyMaxScrolls(session, packet);
                await StartAsync(session);
                return;
            case "resume":
                ApplyMaxScrolls(session, packet);
                await ResumeAsync(session);
                return;
            case "stop":
            case "cancel":
                await StopAsync(session);
                return;
            case "set":
                await SetConditionAsync(session, packet);
                return;
            case "match" when packet.Page is { } page && packet.Line is { } count:
                // 暫停確認時仍允許改「要中 N / M」，否則條件 5/7 關不掉。不重骰、不改其他頁。
                SetMatch(session, page, count);
                await RefreshAsync(session);
                return;
            case "rarelock" when packet.Line is { } flag:
                if (await RejectWhilePaused(session))
                {
                    return;
                }

                session.AutoBet.RareLockActive = flag > 0;
                await RefreshAsync(session);
                return;
            case "target" when packet.Line is { } rare:
                if (await RejectWhilePaused(session))
                {
                    return;
                }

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
        // 只改封包指定的那一頁那一列。彈窗盾效列不可走這條，避免把頁一條件覆寫掉。
        if (packet.Page is not { } page || packet.Line is not { } row
            || page >= session.AutoBet.Pages.Length || row >= 10)
        {
            await Fail(session, "條件位置無效。");
            return;
        }

        var condition = session.AutoBet.Pages[page].Rows[row];
        condition.Level = packet.Level ?? 0;
        condition.Type = packet.Type ?? 0;
        condition.MinValue = packet.Value is { } min && min >= 0
            ? ShellConditionRange.Clamp(FindGear(session), condition.Type, condition.Level, min)
            : null;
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
        var mode = session.PausedForConfirm ? "result"
            : session.OverlayMode == "stopped" ? "stopped"
            : "refresh";
        if (FindGear(session) is { } gear)
        {
            await SendWindow(session, gear, mode);
            return;
        }

        if (session.OverlayVisible)
        {
            await SendEmptyWindow(session, mode);
        }
    }

    private async Task<bool> RejectWhilePaused(ClientSession session)
    {
        if (!session.PausedForConfirm)
        {
            return false;
        }

        await Fail(session, "請先確認今次結果。");
        await RefreshAsync(session);
        return true;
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
            // 暫停中鎖定只改鎖定欄，視窗維持 result，避免離開確認態後誤按開始又洗走其他盾效。
            await SendWindow(session, gear, session.PausedForConfirm ? "result" : "shield");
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
            await SendWindow(session, gear, session.PausedForConfirm ? "result" : "shield");
        }
    }

    private async Task PickAsync(ClientSession session, int slot)
    {
        if (!worldConfiguration.Value.AllowRemoteAutoRarify)
        {
            await Fail(session, "遠端沖裝已關閉，請到 NPC 旁選擇裝備。");
            return;
        }

        if (await RejectWhilePaused(session))
        {
            return;
        }

        if (slot < 0 || slot > byte.MaxValue
            || session.Character.InventoryService.LoadBySlotAndType((short)slot, NoscorePocketType.Equipment)?.ItemInstance
                is not WearableInstance gear
            || !IsRarifyGear(gear))
        {
            await Fail(session, "請選擇裝備欄內的武器或防具。");
            await RefreshAsync(session);
            return;
        }

        session.OverlayGearId = gear.Id;
        session.PendingRarify = BuildRemotePacket(session, gear);
        if (!session.AutoBet.TargetRareSpecified && session.AutoBet.TargetRare <= 0)
        {
            session.AutoBet.TargetRare = gear.Item.IsHeroic ? (sbyte)8 : (sbyte)7;
        }

        session.OverlayMode = session.OverlayMode == "stopped" ? "stopped" : "rarify";
        session.OverlayVisible = true;
        await SendWindow(session, gear, session.OverlayMode == "stopped" ? "stopped" : "refresh");
    }

    private async Task StartAsync(ClientSession session)
    {
        if (session.PausedForConfirm)
        {
            await Fail(session, "請先確認今次結果。");
            return;
        }

        if (worldConfiguration.Value.AllowRemoteAutoRarify)
        {
            var block = RemoteBlockReason(session);
            if (block is not null)
            {
                await Fail(session, block);
                await RefreshAsync(session);
                return;
            }

            if (FindGear(session) is not { } selected)
            {
                await Fail(session, "請先選擇裝備欄的裝備。");
                return;
            }

            session.PendingRarify = BuildRemotePacket(session, selected);
        }

        session.AutoBet.Run.BeginSession();
        QueueChain(session);
    }

    private async Task ResumeAsync(ClientSession session)
    {
        var resumeAfterCap = session.OverlayMode == "stopped"
            && session.AutoBet.Run.StopReason is "MaxAttempts" or "MaxScrolls"
            && session.PendingRarify is not null;
        if (!session.PausedForConfirm && !resumeAfterCap)
        {
            await Fail(session, "沒有等待確認的結果。");
            return;
        }

        session.PausedForConfirm = false;
        session.AutoBet.Run.BeginSegment();
        QueueChain(session);
    }

    private async Task StopAsync(ClientSession session)
    {
        session.PendingRarify = null;
        session.OverlayGearId = null;
        session.OverlayMode = null;
        session.OverlayVisible = false;
        session.PausedForConfirm = false;
        session.RarifyOverlayConfirmed = false;
        session.AutoBet.RareLockActive = false;
        if (session.AutoBet.Run.StopReason is "-" or "")
        {
            session.AutoBet.Run.StopReason = "Cancelled";
        }

        session.AutoBet.Run.EndSegment();
        session.AutoBet.Run.CancelRequested = false;
        await session.SendPacketAsync(ClosePacket());
    }

    // start／resume 若在封包處理裡等完整段連衝，同一連線下一幀（含 ESC 的 cancel）讀不到。
    private void QueueChain(ClientSession session)
    {
        var flow = ExecutionContext.SuppressFlow();
        try
        {
            _ = Task.Run(() => RunDetachedChainAsync(session));
        }
        finally
        {
            flow.Undo();
        }
    }

    private async Task RunDetachedChainAsync(ClientSession session)
    {
        try
        {
            // 不可整段連衝握著 packet lock，否則 ESC 的 cancel 要等全部輪次結束才讀得到。
            if (session.IsClosing)
            {
                return;
            }

            await RunChainAsync(session);
        }
        catch (Exception)
        {
            session.AutoBet.Run.CancelRequested = false;
            session.AutoBet.Run.EndSegment();
        }
    }

    private async Task RunChainAsync(ClientSession session)
    {
        UpgradePacket packet;
        IUpgradeOperation operation;
        using (await session.AcquirePacketLockUnlessHeldAsync())
        {
            if (session.AutoBet.Run.CancelRequested)
            {
                session.AutoBet.Run.StopReason = "Cancelled";
                await StopAsync(session);
                return;
            }

            if (session.PendingRarify is not { } pending)
            {
                await Fail(session, "沒有等待開始的沖裝。");
                return;
            }

            packet = pending;
            var found = operations.FirstOrDefault(o => o.Kind == packet.UpgradeType);
            if (found is null)
            {
                session.AutoBet.Run.StopReason = "WindowClosed";
                await StopAsync(session);
                await Fail(session, "強化視窗已關閉，請重新選擇裝備。");
                return;
            }

            operation = found;

            if (!worldConfiguration.Value.AllowRemoteAutoRarify)
            {
                if (!npcDialogService.IsOpen(session.Character, operation.Window))
                {
                    session.AutoBet.Run.StopReason = "WindowClosed";
                    await StopAsync(session);
                    await Fail(session, "強化視窗已關閉，請重新選擇裝備。");
                    return;
                }

                if (operation.Service is { } service
                    && (npcDialogService.FindOpenNpc(session.Character, operation.Window) is not { } npc
                        || !npcServices.Offers(npc, service)))
                {
                    session.AutoBet.Run.StopReason = "WindowClosed";
                    await StopAsync(session);
                    await Fail(session, "強化視窗已關閉，請重新選擇裝備。");
                    return;
                }
            }

            if (!session.AutoBet.Run.Recording)
            {
                session.AutoBet.Run.BeginSession();
            }

            session.RarifyOverlayConfirmed = true;
            session.OverlayVisible = false;
            await session.SendPacketAsync(ClosePacket());
        }

        var keepOpen = false;
        try
        {
            // 連衝期間不握整段 packet lock，讓 ESC cancel 能在兩輪之間進來。
            var packets = await operation.ExecuteAsync(session, packet);
            using (await session.AcquirePacketLockUnlessHeldAsync())
            {
                if (packets.Count > 0)
                {
                    await session.SendPacketsAsync(packets);
                }

                // Re-read the current shells. A page match is reported only when that reload confirms it.
                var gear = FindGear(session);
                var options = gear is null ? [] : shellOptionService.Load(gear.Id).ToList();
                var matchedPage = gear is null ? 0 : AutoBetConditionMatcher.FirstMatchedPage(session.AutoBet, options);
                if (matchedPage > 0)
                {
                    session.AutoBet.Run.StopReason = $"MatchedPage:{matchedPage}";
                }
                else if (session.AutoBet.Run.StopReason.StartsWith("MatchedPage:", StringComparison.Ordinal))
                {
                    session.AutoBet.Run.StopReason = "RareReached";
                }

                session.AutoBet.Run.EndSegment();
                await Say(session, Summary(session), matchedPage > 0 ? SayColorType.Green : SayColorType.Yellow);

                if (matchedPage > 0 && gear is not null)
                {
                    keepOpen = true;
                    session.PausedForConfirm = true;
                    session.RarifyOverlayConfirmed = false;
                    session.OverlayVisible = true;
                    session.OverlayMode = "result";
                    await SendWindow(session, gear, "result");
                }
                else if (gear is not null)
                {
                    keepOpen = true;
                    session.PausedForConfirm = false;
                    session.RarifyOverlayConfirmed = false;
                    session.OverlayVisible = true;
                    session.OverlayMode = "stopped";
                    session.PendingRarify = packet;
                    await SendWindow(session, gear, "stopped");
                }
            }
        }
        finally
        {
            using (await session.AcquirePacketLockUnlessHeldAsync())
            {
                session.AutoBet.Run.EndSegment();
                if (!keepOpen)
                {
                    session.PendingRarify = null;
                    session.OverlayGearId = null;
                    session.PausedForConfirm = false;
                    session.AutoBet.RareLockActive = false;
                }
            }
        }
    }

    private static string Summary(ClientSession session)
    {
        var run = session.AutoBet.Run;
        var reason = string.IsNullOrEmpty(run.StopReason) ? "-" : run.StopReason;
        return $"自動強化完成：本輪沖 {run.SegmentAttempts} 次，消耗符咒 {run.SegmentScrollsUsed} 個。累計沖 {run.Attempts} 次，消耗符咒 {run.ScrollsUsed} 個。原因 {reason}。";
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
        var pageHit = AutoBetConditionMatcher.FirstMatchedPage(session.AutoBet, options) > 0;
        var rareHit = false;

        await session.SendPacketAsync(FillChoices(session, new NsUiWindowPacket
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
            Ranges = EmptyAsDash(ShellConditionRange.Serialize(gear)),
            HitKind = mode == "result" ? HitKind(pageHit, rareHit) : "-",
            HitPages = mode == "result" ? AutoBetConditionMatcher.PageFlags(session.AutoBet, options) : "-",
            HitSlots = mode == "result" ? AutoBetConditionMatcher.MatchedSlots(session.AutoBet, options) : "-",
        }));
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

        await session.SendPacketAsync(FillChoices(session, new NsUiWindowPacket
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
            Ranges = EmptyAsDash(ShellConditionRange.Serialize(null)),
            HitKind = "-",
            HitPages = "-",
            HitSlots = "-",
        }));
    }

    private static NsUiWindowPacket FillStats(ClientSession session, NsUiWindowPacket packet)
    {
        var run = session.AutoBet.Run;
        var show = packet.Mode is "result" or "stopped";
        packet.StopReason = show && !string.IsNullOrEmpty(run.StopReason) ? run.StopReason : "-";
        packet.Attempts = show ? run.SegmentAttempts : 0;
        packet.GoldSpent = show ? (int)Math.Clamp(run.SegmentGold, 0, int.MaxValue) : 0;
        packet.Consumed = show ? run.ConsumedText() : "-";
        packet.TotalAttempts = show ? run.Attempts : 0;
        packet.SegmentScrollsUsed = show ? run.SegmentScrollsUsed : 0;
        packet.ScrollsUsed = show ? run.ScrollsUsed : 0;
        return packet;
    }

    private static void ApplyMaxScrolls(ClientSession session, NsUiPacket packet)
    {
        // 舊客戶端只送 start／resume。沒有 Value 時維持不另限符咒。
        var requested = packet.Value ?? 0;
        session.AutoBet.MaxScrolls = requested > 0 ? requested : 0;
    }

    private NsUiWindowPacket FillChoices(ClientSession session, NsUiWindowPacket packet)
    {
        packet = FillStats(session, packet);
        var remote = worldConfiguration.Value.AllowRemoteAutoRarify;
        packet.GearChoices = remote ? GearChoiceText(session) : "-";
        packet.SelectedSlot = remote ? SelectedEquipmentSlot(session) : (short)-1;
        var block = remote ? RemoteBlockReason(session) : NpcBlockReason(session);
        packet.CanStart = (byte)(block is null ? 1 : 0);
        packet.BlockReason = block ?? "-";
        return packet;
    }

    private string GearChoiceText(ClientSession session)
    {
        var rows = session.Character.InventoryService.GetAll()
            .Where(item => item.Type == NoscorePocketType.Equipment && item.ItemInstance is WearableInstance gear && IsRarifyGear(gear))
            .OrderBy(item => item.Slot)
            .Select(item =>
            {
                var gear = (WearableInstance)item.ItemInstance;
                var name = GearName(session, gear).Replace(',', ' ').Replace(';', ' ');
                var shells = shellOptionService.Load(gear.Id).Count();
                return $"{item.Slot},{gear.Rare},{shells},{name}";
            });
        var text = string.Join(';', rows);
        return string.IsNullOrEmpty(text) ? "-" : text;
    }

    private short SelectedEquipmentSlot(ClientSession session)
    {
        if (session.OverlayGearId is not { } id)
        {
            return -1;
        }

        return session.Character.InventoryService.GetAll()
            .FirstOrDefault(item => item.Type == NoscorePocketType.Equipment && item.ItemInstance.Id == id)
            ?.Slot ?? -1;
    }

    private string? RemoteBlockReason(ClientSession session)
    {
        if (session.PausedForConfirm)
        {
            return "請先確認今次結果。";
        }

        if (!session.Character.IsAlive)
        {
            return "角色已死亡，無法沖裝。";
        }

        if (session.Character.InExchangeOrShop)
        {
            return "交易或商店進行中，無法沖裝。";
        }

        if (FindGear(session) is not { } gear || SelectedEquipmentSlot(session) < 0)
        {
            return "請先選擇裝備欄的裝備。";
        }

        if (shellOptionService.Load(gear.Id).Any() == false)
        {
            return "這件裝備沒有盾效，不能用輔助強化。";
        }

        return null;
    }

    private string? NpcBlockReason(ClientSession session) =>
        session.PendingRarify is null ? "請先在 NPC 強化視窗選擇裝備。" : null;

    private UpgradePacket? BuildRemotePacket(ClientSession session, WearableInstance gear)
    {
        var slot = SelectedEquipmentSlot(session);
        if (slot < 0 || slot > byte.MaxValue || gear.Id != session.OverlayGearId)
        {
            return null;
        }

        return new UpgradePacket
        {
            UpgradeType = session.PendingRarify?.UpgradeType == UpgradePacketType.RarifyItemProtected
                ? UpgradePacketType.RarifyItemProtected
                : UpgradePacketType.RarifyItem,
            InventoryType = PocketType.Equipment,
            Slot = (byte)slot,
        };
    }

    private static bool IsRarifyGear(WearableInstance gear) =>
        gear.Item.EquipmentSlot is EquipmentType.MainWeapon or EquipmentType.SecondaryWeapon or EquipmentType.Armor;

    private static string GearName(ClientSession session, WearableInstance gear)
    {
        var name = gear.Item.Name != null && gear.Item.Name.TryGetValue(session.Character.AccountLanguage, out var text)
            && !string.IsNullOrWhiteSpace(text)
            ? text
            : $"物品{gear.ItemVNum}";
        return gear.Upgrade > 0 ? $"{name}+{gear.Upgrade}" : name;
    }

    private static NsUiWindowPacket ClosePacket() => new()
    {
        Mode = "close",
        GearName = "-",
        Rows = "-",
        Conditions = "-",
        PageMatches = "-",
        Pool = "-",
        Ranges = "-",
        HitKind = "-",
        HitPages = "-",
        HitSlots = "-",
        StopReason = "-",
        Attempts = 0,
        GoldSpent = 0,
        Consumed = "-",
        TotalAttempts = 0,
        GearChoices = "-",
        CanStart = 0,
        BlockReason = "-",
        SelectedSlot = -1,
    };

    private static string HitKind(bool pageHit, bool rareHit) =>
        pageHit && rareHit ? "both" : pageHit ? "page" : rareHit ? "rare" : "-";

    private static string EmptyAsDash(string text) => string.IsNullOrEmpty(text) ? "-" : text;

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
