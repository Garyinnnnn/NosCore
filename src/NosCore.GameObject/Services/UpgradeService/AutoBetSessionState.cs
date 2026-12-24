using System.Linq;

namespace NosCore.GameObject.Services.UpgradeService;

public sealed class AutoBetCondition
{
    // 0 means any shell level.
    public byte Level { get; set; }

    public byte Type { get; set; }

    // Null means any value. Otherwise the rolled value must be at least this.
    public int? MinValue { get; set; }

    public bool IsSet => Type > 0;
}

public sealed class AutoBetPage
{
    public AutoBetCondition[] Rows { get; } = Enumerable.Range(0, 10).Select(_ => new AutoBetCondition()).ToArray();

    // 0 means every filled row on this page must match.
    public byte MinMatchCount { get; set; }

    public int FilledCount => Rows.Count(row => row.IsSet);
}

public sealed class AutoBetSessionState
{
    public AutoBetPage[] Pages { get; } = Enumerable.Range(0, 5).Select(_ => new AutoBetPage()).ToArray();

    public bool RareLockActive { get; set; }

    // 0 means fall back to the world rarity floor unless TargetRareSpecified is set.
    public sbyte TargetRare { get; set; }

    public bool TargetRareSpecified { get; set; }

    public bool HasAnyCondition => Pages.Any(page => page.FilledCount > 0);

    // 0 means the player did not set a scroll cap. world.yml MaxAutoRarifyRounds still applies.
    public int MaxScrolls { get; set; }

    public AutoBetRunState Run { get; } = new();
}
