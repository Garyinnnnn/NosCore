using NosCore.Packets.Attributes;
using NosCore.Shared.Enumerations;

namespace NosCore.Data.CommandPackets
{
    [CommandPacketHeader("$NsUi", AuthorityType.User)]
    public class NsUiPacket : CommandPacket
    {
        [PacketIndex(0, IsOptional = true)]
        public string? Action { get; set; }

        [PacketIndex(1, IsOptional = true)]
        public byte? Line { get; set; }

        public override string Help() => "$NsUi hello|lock|unlock|start|cancel [line]";
    }
}
