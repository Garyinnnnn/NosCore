//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NosCore.Data.CommandPackets;
using NosCore.Data.Dto;
using NosCore.Data.Enumerations.Items;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.GameObject.Services.ShellOptionService;
using NosCore.Packets.Enumerations;
using NosCore.Packets.ServerPackets.UI;
using NosCore.Shared.Enumerations;

namespace NosCore.GameObject.Services.OptionLockService;

public interface IOptionLockDialogService
{
    Task OpenAsync(ClientSession session, WearableInstance gear, bool unlockScroll);

    Task AnswerAsync(ClientSession session, bool yes);
}

public sealed class OptionLockDialogService(
    IOptionLockService optionLock,
    IShellOptionService shellOptionService) : IOptionLockDialogService
{
    public async Task OpenAsync(ClientSession session, WearableInstance gear, bool unlockScroll)
    {
        session.OptionLockDialog = null;
        if (gear.Item.ItemType is not (ItemType.Weapon or ItemType.Armor))
        {
            await Fail(session, "只能對武器或防具使用。");
            return;
        }

        var options = shellOptionService.Load(gear.Id).ToList();
        if (options.Count == 0)
        {
            await Fail(session, "這件裝備沒有殼屬性。");
            return;
        }

        await ShowStatus(session, gear, options);

        if (unlockScroll)
        {
            if (optionLock.FindScroll(session.Character, ItemEffectType.OptionUnlockScroll) is null)
            {
                await Fail(session, "背包裡沒有解除鎖定捲軸。");
                return;
            }

            if (gear.RerollTargetSlot is not > 0)
            {
                await Fail(session, "這件裝備沒有鎖定的屬性。");
                return;
            }

            session.OptionLockDialog = new OptionLockDialogState
            {
                GearId = gear.Id,
                Step = OptionLockDialogStep.ConfirmUnlock,
            };
            await Ask(session, "確認解除這件裝備的鎖定？將消耗解除鎖定捲軸 x1。");
            return;
        }

        if (optionLock.FindScroll(session.Character, ItemEffectType.OptionLockScroll) is null)
        {
            await Fail(session, "背包裡沒有單條鎖定捲軸。");
            return;
        }

        if (gear.RerollTargetSlot is > 0)
        {
            await Fail(session, "這件裝備已經鎖定一條屬性，請先用解除鎖定捲軸。");
            return;
        }

        if (options.Count < 2)
        {
            await Fail(session, "只有一條屬性時不能鎖定。");
            return;
        }

        session.OptionLockDialog = new OptionLockDialogState
        {
            GearId = gear.Id,
            Line = 1,
            Step = OptionLockDialogStep.ChooseLine,
        };
        await AskCurrentLine(session, gear, options, 1);
    }

    public async Task AnswerAsync(ClientSession session, bool yes)
    {
        if (session.OptionLockDialog is not { } dialog || FindGear(session, dialog.GearId) is not { } gear)
        {
            session.OptionLockDialog = null;
            await Fail(session, "鎖定操作已失效，請重新對裝備使用捲軸。");
            return;
        }

        var options = shellOptionService.Load(gear.Id).ToList();
        if (dialog.Step != OptionLockDialogStep.ConfirmUnlock
            && (dialog.Line < 1 || dialog.Line > options.Count))
        {
            session.OptionLockDialog = null;
            await Fail(session, "裝備詞條已變更，請重新對裝備使用捲軸。");
            return;
        }

        switch (dialog.Step)
        {
            case OptionLockDialogStep.ChooseLine when yes:
                dialog.Step = OptionLockDialogStep.ConfirmLock;
                await Ask(session,
                    $"確認將「第 {dialog.Line} 條：{OptionLabel(gear, options[dialog.Line - 1])}」設為唯一重洗目標？其他效果將被鎖定，消耗單條鎖定捲軸 x1。");
                return;
            case OptionLockDialogStep.ChooseLine:
                if (dialog.Line >= options.Count)
                {
                    session.OptionLockDialog = null;
                    await Say(session, "已取消鎖定。", SayColorType.Yellow);
                    return;
                }

                dialog.Line++;
                await AskCurrentLine(session, gear, options, dialog.Line);
                return;
            case OptionLockDialogStep.ConfirmLock when yes:
                await Finish(session, await optionLock.LockAsync(session.Character, gear, dialog.Line));
                return;
            case OptionLockDialogStep.ConfirmUnlock when yes:
                await Finish(session, await optionLock.UnlockAsync(session.Character, gear));
                return;
            default:
                session.OptionLockDialog = null;
                await Say(session, "已取消。", SayColorType.Yellow);
                return;
        }
    }

    private async Task Finish(ClientSession session, OptionLockResult result)
    {
        var gearId = session.OptionLockDialog?.GearId;
        session.OptionLockDialog = null;
        if (!result.Ok)
        {
            await Fail(session, result.Message);
            return;
        }

        await Say(session, result.Message, SayColorType.Green);
        if (gearId is { } id && FindGear(session, id) is { } gear)
        {
            await ShowStatus(session, gear, shellOptionService.Load(gear.Id).ToList());
        }
    }

    private Task AskCurrentLine(ClientSession session, WearableInstance gear, List<EquipmentOptionDto> options, byte line)
    {
        var option = options[line - 1];
        return Ask(session, $"鎖定此條（只洗這條）？第 {line} 條：{OptionLabel(gear, option)} 數值 {option.Value}");
    }

    public static string OptionLabel(WearableInstance gear, EquipmentOptionDto option) =>
        ShellOptionNames.Label(gear, option.Type);

    private async Task ShowStatus(ClientSession session, WearableInstance gear, List<EquipmentOptionDto> options)
    {
        var name = gear.Item.Name != null && gear.Item.Name.TryGetValue(session.Character.AccountLanguage, out var text)
            && !string.IsNullOrWhiteSpace(text)
            ? text
            : $"物品 {gear.ItemVNum}";
        var upgrade = gear.Upgrade > 0 ? $" +{gear.Upgrade}" : "";
        await Say(session, $"{name}{upgrade}", SayColorType.Yellow);
        var locked = gear.RerollTargetSlot is byte slot && slot > 0 ? slot : (byte)0;
        for (var i = 0; i < options.Count; i++)
        {
            var mark = locked == 0 ? "" : locked == i + 1 ? "[只洗此條] " : "[已鎖定保護] ";
            var option = options[i];
            await Say(session, $"{mark}第 {i + 1} 條：{OptionLabel(gear, option)} 數值 {option.Value}", SayColorType.Yellow);
        }
    }

    private static WearableInstance? FindGear(ClientSession session, Guid id) =>
        session.Character.InventoryService.GetAll()
            .Select(item => item.ItemInstance)
            .OfType<WearableInstance>()
            .FirstOrDefault(gear => gear.Id == id);

    private static Task Ask(ClientSession session, string question) =>
        session.SendPacketAsync(new DlgPacket
        {
            YesPacket = new LockUiPacket { Answer = "yes" },
            NoPacket = new LockUiPacket { Answer = "no" },
            Question = question,
        });

    private static async Task Fail(ClientSession session, string message)
    {
        await Say(session, message, SayColorType.Red);
    }

    private static Task Say(ClientSession session, string message, SayColorType color) =>
        session.SendPacketAsync(session.Character.GenerateSay(message, color));
}
