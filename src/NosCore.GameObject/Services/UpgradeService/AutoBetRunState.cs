using System.Collections.Generic;
using System.Linq;

namespace NosCore.GameObject.Services.UpgradeService;

// One overlay auto-rarify session. Resume starts a new segment and keeps the totals.
public sealed class AutoBetRunState
{
    public bool Recording { get; set; }

    // ESC／取消在連衝中先立旗，等目前這一輪扣料結束後再停。同一連線的下一幀要等目前封包處理完才讀得到。
    public volatile bool CancelRequested;

    public bool MuteRoundMessages { get; set; }

    public bool Continued { get; set; }

    public string StopReason { get; set; } = "-";

    public int Attempts { get; set; }

    public int SegmentAttempts { get; set; }

    public long GoldSpent { get; set; }

    public long SegmentGold { get; set; }

    public int AmuletUses { get; set; }

    public int SegmentAmuletUses { get; set; }

    // Counts of VNum 4261 actually removed. One scroll covers three uses, so this is not Attempts.
    public int ScrollsUsed { get; set; }

    public int SegmentScrollsUsed { get; set; }

    public Dictionary<short, int> Consumed { get; } = [];

    public Dictionary<short, int> SegmentConsumed { get; } = [];

    public void BeginSession()
    {
        Recording = true;
        MuteRoundMessages = true;
        Continued = false;
        CancelRequested = false;
        StopReason = "-";
        Attempts = 0;
        SegmentAttempts = 0;
        GoldSpent = 0;
        SegmentGold = 0;
        AmuletUses = 0;
        SegmentAmuletUses = 0;
        ScrollsUsed = 0;
        SegmentScrollsUsed = 0;
        Consumed.Clear();
        SegmentConsumed.Clear();
    }

    public void BeginSegment()
    {
        Recording = true;
        MuteRoundMessages = true;
        Continued = Attempts > 0;
        CancelRequested = false;
        StopReason = "-";
        SegmentAttempts = 0;
        SegmentGold = 0;
        SegmentAmuletUses = 0;
        SegmentScrollsUsed = 0;
        SegmentConsumed.Clear();
    }

    public void EndSegment()
    {
        Recording = false;
        MuteRoundMessages = false;
    }

    public void AddConsumed(short vnum, int amount)
    {
        if (vnum <= 0 || amount <= 0)
        {
            return;
        }

        Consumed[vnum] = Consumed.GetValueOrDefault(vnum) + amount;
        SegmentConsumed[vnum] = SegmentConsumed.GetValueOrDefault(vnum) + amount;
    }

    public string ConsumedText() => Format(SegmentConsumed.Count > 0 ? SegmentConsumed : Consumed);

    public static string Format(IReadOnlyDictionary<short, int> consumed)
    {
        if (consumed.Count == 0)
        {
            return "-";
        }

        return string.Join(',', consumed.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}:{pair.Value}"));
    }
}
