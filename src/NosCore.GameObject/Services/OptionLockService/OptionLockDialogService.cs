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

    public static string OptionLabel(WearableInstance gear, EquipmentOptionDto option) => OptionName(gear, option);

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

    private static string OptionName(WearableInstance gear, EquipmentOptionDto option)
    {
        var armor = gear.Item.EquipmentSlot == EquipmentType.Armor;
        if (armor && ArmorNames.TryGetValue(option.Type, out var armorName))
        {
            return armorName;
        }

        if (!armor && WeaponNames.TryGetValue(option.Type, out var weaponName))
        {
            return weaponName;
        }

        return $"類型 {option.Type}";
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

    private static readonly Dictionary<byte, string> WeaponNames = new()
    {
        [1] = "增加傷害",
        [2] = "提升傷害",
        [3] = "輕微出血",
        [4] = "出血",
        [5] = "嚴重出血",
        [6] = "暈厥",
        [7] = "凍結",
        [8] = "致命暈厥",
        [9] = "對植物傷害增加",
        [10] = "對動物傷害增加",
        [11] = "對怪物傷害增加",
        [12] = "對不死傷害增加",
        [13] = "對小型動物傷害增加",
        [14] = "對地圖頭目傷害增加",
        [15] = "致命一擊機率增加",
        [16] = "致命一擊傷害增加",
        [17] = "詠唱時不受干擾",
        [18] = "火屬性增加",
        [19] = "水屬性增加",
        [20] = "光屬性增加",
        [21] = "暗屬性增加",
        [22] = "所有屬性增加",
        [23] = "MP消耗減少",
        [24] = "擊殺恢復HP",
        [25] = "擊殺恢復MP",
        [26] = "變身傷害增加",
        [27] = "變身防禦增加",
        [28] = "變身屬性增加",
        [29] = "變身能量增加",
        [30] = "變身全部增加",
        [31] = "金幣增加",
        [32] = "戰鬥經驗增加",
        [33] = "職業經驗增加",
        [34] = "PVP傷害增加",
        [35] = "PVP降低敵人防禦",
        [36] = "PVP降低敵人火抗",
        [37] = "PVP降低敵人水抗",
        [38] = "PVP降低敵人光抗",
        [39] = "PVP降低敵人暗抗",
        [40] = "PVP降低敵人全抗",
        [41] = "PVP必定命中",
        [42] = "PVP 15%血量傷害",
        [43] = "PVP吸取MP",
        [44] = "PVP無視火抗",
        [45] = "PVP無視水抗",
        [46] = "PVP無視光抗",
        [47] = "PVP無視暗抗",
        [48] = "擊殺恢復SP",
    };

    private static readonly Dictionary<byte, string> ArmorNames = new()
    {
        [1] = "近距離防禦增加",
        [2] = "遠距離防禦增加",
        [3] = "魔法防禦增加",
        [4] = "整體防禦增加",
        [5] = "輕微出血減少",
        [6] = "出血減少",
        [7] = "所有出血減少",
        [8] = "暈厥減少",
        [9] = "所有暈厥減少",
        [10] = "死亡之手減少",
        [11] = "凍結減少",
        [12] = "致盲減少",
        [13] = "束縛減少",
        [14] = "防禦弱化減少",
        [15] = "休克減少",
        [16] = "麻痺減少",
        [17] = "所有負面效果減少",
        [18] = "休息時HP恢復增加",
        [19] = "自然HP恢復增加",
        [20] = "休息時MP恢復增加",
        [21] = "自然MP恢復增加",
        [22] = "所受傷害轉為HP",
        [23] = "受到致命一擊機率減少",
        [24] = "火抗增加",
        [25] = "水抗增加",
        [26] = "光抗增加",
        [27] = "暗抗增加",
        [28] = "所有抗性增加",
        [29] = "尊嚴損失減少",
        [30] = "生產點消耗減少",
        [31] = "迷你遊戲獎勵增加",
        [32] = "物品恢復增加",
        [33] = "PVP整體防禦增加",
        [34] = "PVP閃避近戰",
        [35] = "PVP閃避遠程",
        [36] = "PVP閃避魔法",
        [37] = "PVP閃避全部",
        [38] = "PVP防護魔力傷害",
        [39] = "PVP免疫火",
        [40] = "PVP免疫水",
        [41] = "PVP免疫光",
        [42] = "PVP免疫暗",
    };
}
