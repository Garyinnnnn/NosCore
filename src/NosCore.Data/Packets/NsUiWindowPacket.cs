using NosCore.Packets;
using NosCore.Packets.Attributes;
using NosCore.Packets.Enumerations;

namespace NosCore.Data.Packets
{
    // Client overlay reads this header. Official client ignores unknown headers.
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

        [PacketIndex(6, EscapeSpaces = true)]
        public string? GearName { get; set; }

        // Rows follow ShellOptionService.Load order, matching RerollTargetSlot.
        // Format: level,value,name;...
        [PacketIndex(7, EscapeSpaces = true)]
        public string? Rows { get; set; }
    }
}
