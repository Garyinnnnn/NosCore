using NosCore.Packets;
using NosCore.Packets.Attributes;
using NosCore.Packets.Enumerations;

namespace NosCore.Data.Packets
{
    // Auxiliary overlay reads this header. Official client ignores unknown headers.
    [PacketHeader("nsui", Scope.InGame)]
    public class NsUiWindowPacket : PacketBase
    {
        [PacketIndex(0)]
        public string? Mode { get; set; }

        [PacketIndex(1)]
        public byte Locked { get; set; }

        [PacketIndex(2)]
        public byte Count { get; set; }

        [PacketIndex(3)]
        public sbyte Rare { get; set; }

        [PacketIndex(4)]
        public short LockScrolls { get; set; }

        [PacketIndex(5)]
        public short UnlockScrolls { get; set; }

        [PacketIndex(6)]
        public byte RareLock { get; set; }

        [PacketIndex(7)]
        public sbyte TargetRare { get; set; }

        [PacketIndex(8, EscapeSpaces = true)]
        public string? GearName { get; set; }

        // Rows follow ShellOptionService.Load order, matching RerollTargetSlot.
        // Format: level,value,name;...
        [PacketIndex(9, EscapeSpaces = true)]
        public string? Rows { get; set; }

        // page,row,level,type,min;... Empty min is -1.
        [PacketIndex(10, EscapeSpaces = true)]
        public string? Conditions { get; set; }

        // Min match count per page, five numbers separated by commas.
        [PacketIndex(11, EscapeSpaces = true)]
        public string? PageMatches { get; set; }

        // type,name;... for the current gear.
        [PacketIndex(12, EscapeSpaces = true)]
        public string? Pool { get; set; }

        // type,level,min,max;... legal roll range for the current gear slot.
        [PacketIndex(13, EscapeSpaces = true)]
        public string? Ranges { get; set; }

        // page, rare, both, or - when the window is not a confirm result.
        [PacketIndex(14, EscapeSpaces = true)]
        public string? HitKind { get; set; }

        // Five flags, one per condition page: 1 if that page is met.
        [PacketIndex(15, EscapeSpaces = true)]
        public string? HitPages { get; set; }

        // 1-based shell rows on the gear that matched a met page.
        [PacketIndex(16, EscapeSpaces = true)]
        public string? HitSlots { get; set; }

        // MatchedPage:n, RareReached, MaxAttempts, or - while the player is still editing.
        [PacketIndex(17, IsOptional = true, EscapeSpaces = true)]
        public string? StopReason { get; set; }

        [PacketIndex(18, IsOptional = true)]
        public int Attempts { get; set; }

        [PacketIndex(19, IsOptional = true)]
        public int GoldSpent { get; set; }

        // vnum:amount,vnum:amount for this segment. "-" when nothing was spent.
        [PacketIndex(20, IsOptional = true, EscapeSpaces = true)]
        public string? Consumed { get; set; }

        // Cumulative attempts across resume segments. Index 18 stays the current segment.
        [PacketIndex(21, IsOptional = true)]
        public int TotalAttempts { get; set; }

        // Equipment-bag choices: slot,rare,shells,name;... "-" when remote rarify is off or the bag has none.
        [PacketIndex(22, IsOptional = true, EscapeSpaces = true)]
        public string? GearChoices { get; set; }

        [PacketIndex(23, IsOptional = true)]
        public byte CanStart { get; set; }

        [PacketIndex(24, IsOptional = true, EscapeSpaces = true)]
        public string? BlockReason { get; set; }

        // Selected equipment-bag slot, or -1 when nothing is selected.
        [PacketIndex(25, IsOptional = true)]
        public short SelectedSlot { get; set; }

        // Legendary awakening scrolls (4261) actually removed in this segment.
        [PacketIndex(26, IsOptional = true)]
        public int SegmentScrollsUsed { get; set; }

        // Legendary awakening scrolls removed across resume segments.
        [PacketIndex(27, IsOptional = true)]
        public int ScrollsUsed { get; set; }
    }
}
