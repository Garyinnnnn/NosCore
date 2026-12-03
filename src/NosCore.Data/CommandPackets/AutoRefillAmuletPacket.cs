//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//
using NosCore.Packets.Attributes;
using NosCore.Shared.Enumerations;

namespace NosCore.Data.CommandPackets
{
    [CommandPacketHeader("$AutoRefillAmulet", AuthorityType.GameMaster)]
    public class AutoRefillAmuletPacket : CommandPacket
    {
        [PacketIndex(0)]
        public short? VNum { get; set; }

        [PacketIndex(1)]
        public byte? Enabled { get; set; }

        public override string Help()
        {
            return "$AutoRefillAmulet [VNum [0|1]]";
        }
    }
}