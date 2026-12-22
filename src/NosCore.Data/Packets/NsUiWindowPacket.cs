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

        [PacketIndex(4, EscapeSpaces = true)]
        public string? GearName { get; set; }

        // level,value,name rows separated by ';'.
        [PacketIndex(5, EscapeSpaces = true)]
        public string? Rows { get; set; }
    }
}
