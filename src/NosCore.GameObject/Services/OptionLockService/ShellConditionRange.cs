using System;
using System.Collections.Generic;
using System.Linq;
using NosCore.Data.Enumerations.Items;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.GameObject.Services.UpgradeService;

namespace NosCore.GameObject.Services.OptionLockService;

// Legal min/max for an overlay condition. NPC rarify shell rerolls use the legendary table.
public static class ShellConditionRange
{
    public static bool TryGet(WearableInstance? gear, byte type, byte level, out int minimum, out int maximum)
    {
        minimum = 0;
        maximum = 0;
        if (type == 0)
        {
            return false;
        }

        var pool = Pool(gear);
        IEnumerable<LegendaryAwakeningOptions.Entry> matches = pool.Where(entry => entry.Type == type);
        if (level != 0)
        {
            matches = matches.Where(entry => entry.Level == level);
        }

        var list = matches.ToList();
        if (list.Count == 0)
        {
            return false;
        }

        minimum = list.Min(entry => entry.Minimum);
        maximum = list.Max(entry => entry.Maximum);
        return true;
    }

    public static int Clamp(WearableInstance? gear, byte type, byte level, int value)
    {
        if (!TryGet(gear, type, level, out var minimum, out var maximum))
        {
            return Math.Clamp(value, 0, 1000);
        }

        return Math.Clamp(value, minimum, maximum);
    }

    public static string Serialize(WearableInstance? gear) =>
        string.Join(';', Pool(gear).Select(entry => $"{entry.Type},{entry.Level},{entry.Minimum},{entry.Maximum}"));

    private static IReadOnlyList<LegendaryAwakeningOptions.Entry> Pool(WearableInstance? gear) =>
        gear?.Item.ItemType == ItemType.Armor
            ? LegendaryAwakeningOptions.Armor
            : LegendaryAwakeningOptions.Weapon;
}
