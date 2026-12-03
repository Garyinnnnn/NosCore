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

    // 寫入新屬性並換走舊屬性；寫入失敗時舊屬性保持不變。
    Task ApplyAsync(WearableInstance gear, sbyte rare);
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

    public async Task ApplyAsync(WearableInstance gear, sbyte rare)
    {
        gear.ShellRarity = (byte)Math.Clamp((int)rare, 1, SlotTableMaxRarity);
        // EquipmentOption 有外鍵指向 ItemInstance；剛生成／剛拾取、未經存檔的裝備 DB 內未有該列，
        // 直接寫殼屬性會因外鍵失敗而整個重擲落空（畫面就是 rare 變了但冇貝殼）。先把裝備本體寫入。
        await itemInstanceDao.TryInsertOrUpdateAsync(gear).OrThrowAsync();
        await shellOptionService.ReplaceAsync(gear.Id, Roll(gear, rare));
        // 戰鬥數值下次計算時重新讀取新屬性。
        gear.EquipmentOptions = null;
    }

    private int Pick(int count) => Math.Min((int)(random.NextDouble() * count), count - 1);
}
