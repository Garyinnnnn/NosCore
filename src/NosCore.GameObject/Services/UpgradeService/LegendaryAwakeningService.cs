//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NosCore.Algorithm.ShellService;
using NosCore.Core.Dao;
using NosCore.Dao.Interfaces;
using NosCore.Data.Dto;
using NosCore.Data.Enumerations.Items;
using NosCore.GameObject.Services.BattleService;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.GameObject.Services.ShellOptionService;
using NosCore.Shared.Enumerations;

namespace NosCore.GameObject.Services.UpgradeService;

public interface ILegendaryAwakeningService
{
    // 按稀有度重擲武器／防具全部殼屬性（PvP 打孔欄位表，數值為 wiki 固定範圍）。
    IReadOnlyList<EquipmentOptionDto> Roll(WearableInstance gear, sbyte rare);

    // Writes the new options over the old ones. When honorLock is set and the gear names a
    // valid option, only that option is rerolled and the lock stays.
    Task ApplyAsync(WearableInstance gear, sbyte rare, bool honorLock = false);
}

public sealed class LegendaryAwakeningService(
    IShellService shellService,
    IShellOptionService shellOptionService,
    IDao<IItemInstanceDto?, Guid> itemInstanceDao,
    IRandomProvider random) : ILegendaryAwakeningService
{
    // 伺服器把 R8 當 R7 處理，欄位表不會比 R7 多。
    private const byte SlotTableMaxRarity = 7;
    private const double RandomSlotChance = 0.5;

    public IReadOnlyList<EquipmentOptionDto> Roll(WearableInstance gear, sbyte rare)
    {
        if (rare < 1)
        {
            return [];
        }

        var pool = gear.Item.ItemType == ItemType.Weapon
            ? LegendaryAwakeningOptions.Weapon
            : LegendaryAwakeningOptions.Armor;
        var rolled = new List<EquipmentOptionDto>();
        foreach (var slot in shellService.GetSlots(ShellType.Pvp, (byte)Math.Min(rare, SlotTableMaxRarity)))
        {
            if (!slot.Guaranteed && random.NextDouble() >= RandomSlotChance)
            {
                continue;
            }

            var candidates = pool
                .Where(o => o.Level == slot.Level && rolled.All(r => r.Type != o.Type))
                .ToList();
            if (candidates.Count == 0)
            {
                continue;
            }

            var picked = candidates[Pick(candidates.Count)];
            rolled.Add(new EquipmentOptionDto
            {
                Id = Guid.NewGuid(),
                WearableInstanceId = gear.Id,
                Level = slot.Level,
                Type = picked.Type,
                Value = picked.Minimum + Pick(picked.Maximum - picked.Minimum + 1),
            });
        }

        return rolled;
    }

    public async Task ApplyAsync(WearableInstance gear, sbyte rare, bool honorLock = false)
    {
        gear.ShellRarity = (byte)Math.Clamp((int)rare, 1, SlotTableMaxRarity);
        var current = shellOptionService.Load(gear.Id).ToList();
        IReadOnlyList<EquipmentOptionDto> next;
        if (honorLock && gear.RerollTargetSlot is byte slot && slot >= 1 && slot <= current.Count)
        {
            next = RollLocked(gear, current, slot);
        }
        else
        {
            // A full reroll replaces every line, so an old lock index would point at a different option.
            gear.RerollTargetSlot = null;
            next = Roll(gear, rare);
        }

        // EquipmentOption has a foreign key to ItemInstance. A piece that has not been saved yet
        // would make the option write fail, so the gear row is stored first.
        await itemInstanceDao.TryInsertOrUpdateAsync(gear).OrThrowAsync();
        await shellOptionService.ReplaceAsync(gear.Id, next);
        gear.EquipmentOptions = null;
    }

    // Keeps every option except the locked line, and rerolls that line's type and value at the same level.
    private IReadOnlyList<EquipmentOptionDto> RollLocked(
        WearableInstance gear, IReadOnlyList<EquipmentOptionDto> current, byte slot)
    {
        var target = current[slot - 1];
        var keptTypes = current.Where((_, index) => index != slot - 1).Select(o => o.Type).ToHashSet();
        var pool = (gear.Item.ItemType == ItemType.Weapon
                ? LegendaryAwakeningOptions.Weapon
                : LegendaryAwakeningOptions.Armor)
            .Where(o => o.Level == target.Level && !keptTypes.Contains(o.Type))
            .ToList();

        var rolled = current.Select(CopyOption).ToList();
        if (pool.Count == 0)
        {
            return rolled;
        }

        var picked = pool[Pick(pool.Count)];
        rolled[slot - 1] = new EquipmentOptionDto
        {
            Id = Guid.NewGuid(),
            WearableInstanceId = gear.Id,
            Level = target.Level,
            Type = picked.Type,
            Value = picked.Minimum + Pick(picked.Maximum - picked.Minimum + 1),
        };
        return rolled;
    }

    private static EquipmentOptionDto CopyOption(EquipmentOptionDto option) => new()
    {
        Id = Guid.NewGuid(),
        WearableInstanceId = option.WearableInstanceId,
        Level = option.Level,
        Type = option.Type,
        Value = option.Value,
    };

    private int Pick(int count) => Math.Min((int)(random.NextDouble() * count), count - 1);
}
