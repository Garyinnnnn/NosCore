//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using System.Linq;
using System.Threading.Tasks;
using NosCore.Core.Dao;
using NosCore.Dao.Interfaces;
using NosCore.Data.Dto;
using NosCore.Data.Enumerations;
using NosCore.Data.Enumerations.Items;
using NosCore.GameObject.Ecs;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Services.InventoryService;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.GameObject.Services.ShellOptionService;

namespace NosCore.GameObject.Services.OptionLockService;

public interface IOptionLockService
{
    InventoryItemInstance? FindScroll(PlayerComponentBundle character, ItemEffectType effect);

    WearableInstance? FindGear(PlayerComponentBundle character, NoscorePocketType pocket, short slot);

    string DescribeOptions(WearableInstance gear);

    Task<OptionLockResult> LockAsync(PlayerComponentBundle character, WearableInstance gear, byte optionIndex);

    Task<OptionLockResult> UnlockAsync(PlayerComponentBundle character, WearableInstance gear);
}

public readonly record struct OptionLockResult(bool Ok, string Message);

public sealed class OptionLockService(
    IShellOptionService shellOptionService,
    IDao<IItemInstanceDto?, Guid> itemInstanceDao) : IOptionLockService
{
    public const short LockScrollVNum = 18000;
    public const short UnlockScrollVNum = 18001;

    public InventoryItemInstance? FindScroll(PlayerComponentBundle character, ItemEffectType effect) =>
        character.InventoryService.GetAll()
            .FirstOrDefault(i => i.Type != NoscorePocketType.Wear
                && i.ItemInstance.Item.Effect == effect
                && i.ItemInstance.Amount > 0);

    public WearableInstance? FindGear(PlayerComponentBundle character, NoscorePocketType pocket, short slot)
    {
        if (pocket is not (NoscorePocketType.Equipment or NoscorePocketType.Wear))
        {
            return null;
        }

        return character.InventoryService.LoadBySlotAndType(slot, pocket)?.ItemInstance as WearableInstance;
    }

    public string DescribeOptions(WearableInstance gear)
    {
        var options = shellOptionService.Load(gear.Id).ToList();
        if (options.Count == 0)
        {
            return "這件裝備沒有殼屬性。";
        }

        var lines = options.Select((option, index) =>
            $"{index + 1}) 等級 {option.Level} 類型 {option.Type} 數值 {option.Value}");
        var locked = gear.RerollTargetSlot is byte slot && slot > 0 ? $"目前鎖定第 {slot} 條。" : "目前沒有鎖定。";
        return locked + " " + string.Join("；", lines);
    }

    public async Task<OptionLockResult> LockAsync(PlayerComponentBundle character, WearableInstance gear, byte optionIndex)
    {
        if (FindScroll(character, ItemEffectType.OptionLockScroll) is not { } scroll)
        {
            return new(false, "背包裡沒有單條鎖定捲軸。");
        }

        if (gear.Item.ItemType is not (ItemType.Weapon or ItemType.Armor))
        {
            return new(false, "只能鎖定武器或防具的殼屬性。");
        }

        var options = shellOptionService.Load(gear.Id).ToList();
        if (options.Count == 0)
        {
            return new(false, "這件裝備沒有殼屬性。");
        }

        if (options.Count < 2)
        {
            return new(false, "只有一條屬性時不能鎖定。");
        }

        if (gear.RerollTargetSlot is > 0)
        {
            return new(false, "這件裝備已經鎖定一條屬性，請先解除鎖定。");
        }

        if (optionIndex < 1 || optionIndex > options.Count)
        {
            return new(false, $"屬性編號必須是 1 到 {options.Count}。");
        }

        var before = character.InventoryService.CountItem(LockScrollVNum);
        gear.RerollTargetSlot = optionIndex;
        try
        {
            await itemInstanceDao.TryInsertOrUpdateAsync(gear).OrThrowAsync();
        }
        catch
        {
            gear.RerollTargetSlot = null;
            throw;
        }

        await character.UseUpOneAsync(scroll);
        if (character.InventoryService.CountItem(LockScrollVNum) >= before)
        {
            gear.RerollTargetSlot = null;
            await itemInstanceDao.TryInsertOrUpdateAsync(gear).OrThrowAsync();
            return new(false, "單條鎖定捲軸扣除失敗，鎖定已取消。");
        }

        return new(true, $"已鎖定第 {optionIndex} 條屬性。下次傳奇覺醒只會重骰這一條。");
    }

    public async Task<OptionLockResult> UnlockAsync(PlayerComponentBundle character, WearableInstance gear)
    {
        if (FindScroll(character, ItemEffectType.OptionUnlockScroll) is not { } scroll)
        {
            return new(false, "背包裡沒有解除鎖定捲軸。");
        }

        if (gear.Item.ItemType is not (ItemType.Weapon or ItemType.Armor))
        {
            return new(false, "只能對武器或防具解除鎖定。");
        }

        if (gear.RerollTargetSlot is not > 0)
        {
            return new(false, "這件裝備沒有鎖定的屬性。");
        }

        var before = character.InventoryService.CountItem(UnlockScrollVNum);
        var previous = gear.RerollTargetSlot;
        gear.RerollTargetSlot = null;
        try
        {
            await itemInstanceDao.TryInsertOrUpdateAsync(gear).OrThrowAsync();
        }
        catch
        {
            gear.RerollTargetSlot = previous;
            throw;
        }

        await character.UseUpOneAsync(scroll);
        if (character.InventoryService.CountItem(UnlockScrollVNum) >= before)
        {
            gear.RerollTargetSlot = previous;
            await itemInstanceDao.TryInsertOrUpdateAsync(gear).OrThrowAsync();
            return new(false, "解除鎖定捲軸扣除失敗，鎖定已還原。");
        }

        return new(true, "已解除鎖定。下次傳奇覺醒會重骰全部殼屬性。");
    }
}
