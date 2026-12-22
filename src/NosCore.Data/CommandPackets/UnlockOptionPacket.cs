//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.Packets.Attributes;
using NosCore.Shared.Enumerations;

namespace NosCore.Data.CommandPackets
{
    [CommandPacketHeader("$UnlockOption", AuthorityType.User)]
    public class UnlockOptionPacket : CommandPacket
    {
        [PacketIndex(0, IsOptional = true)]
        public string? Place { get; set; }

        [PacketIndex(1, IsOptional = true)]
        public short? Slot { get; set; }

        public override string Help() => "$UnlockOption bag|wear <slot>";
    }
}
