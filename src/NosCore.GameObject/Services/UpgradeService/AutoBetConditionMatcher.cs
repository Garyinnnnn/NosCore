using System.Collections.Generic;
using System.Linq;
using NosCore.Data.Dto;

namespace NosCore.GameObject.Services.UpgradeService;

public static class AutoBetConditionMatcher
{
    public static bool AnyPageMet(AutoBetSessionState state, IReadOnlyList<EquipmentOptionDto> options) =>
        state.Pages.Any(page => PageMet(page, options));

    public static bool PageMet(AutoBetPage page, IReadOnlyList<EquipmentOptionDto> options)
    {
        var rows = page.Rows.Where(row => row.IsSet).ToList();
        // An empty page is not a completed condition, otherwise the chain would stop immediately.
        if (rows.Count == 0)
        {
            return false;
        }

        var need = page.MinMatchCount <= 0 ? rows.Count : page.MinMatchCount;
        if (need > rows.Count)
        {
            need = rows.Count;
        }

        var used = new bool[options.Count];
        var hits = 0;
        foreach (var row in rows)
        {
            for (var i = 0; i < options.Count; i++)
            {
                if (used[i] || !Matches(options[i], row))
                {
                    continue;
                }

                used[i] = true;
                hits++;
                break;
            }
        }

        return hits >= need;
    }

    public static bool Matches(EquipmentOptionDto option, AutoBetCondition row) =>
        row.IsSet
        && option.Type == row.Type
        && (row.Level == 0 || option.Level == row.Level)
        && (row.MinValue is not { } min || option.Value >= min);

    public static string PageFlags(AutoBetSessionState state, IReadOnlyList<EquipmentOptionDto> options) =>
        string.Join(',', state.Pages.Select(page => PageMet(page, options) ? "1" : "0"));

    // 1-based option rows that satisfy at least one condition on a page that is already met.
    public static string MatchedSlots(AutoBetSessionState state, IReadOnlyList<EquipmentOptionDto> options)
    {
        var metRows = state.Pages.Where(page => PageMet(page, options))
            .SelectMany(page => page.Rows.Where(row => row.IsSet))
            .ToList();
        if (metRows.Count == 0)
        {
            return "-";
        }

        var slots = options
            .Select((option, index) => (option, index))
            .Where(item => metRows.Any(row => Matches(item.option, row)))
            .Select(item => (item.index + 1).ToString());
        var text = string.Join(',', slots);
        return string.IsNullOrEmpty(text) ? "-" : text;
    }
}
