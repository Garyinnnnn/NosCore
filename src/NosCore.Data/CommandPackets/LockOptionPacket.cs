//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.Packets.Attributes;
using NosCore.Shared.Enumerations;

namespace NosCore.Data.CommandPackets
{
    [CommandPacketHeader("$LockOption", AuthorityType.User)]
    public class LockOptionPacket : CommandPacket
    {
        [PacketIndex(0, IsOptional = true)]
        public string? PlaceOrIndex { get; set; }

        [PacketIndex(1, IsOptional = true)]
        public short? Slot { get; set; }

        [PacketIndex(2, IsOptional = true)]
        public byte? OptionIndex { get; set; }

        public override string Help() => "$LockOption <index> | bag|wear <slot> <index>";
    }
}
