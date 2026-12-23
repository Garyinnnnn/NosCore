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
    }
}
