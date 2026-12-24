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

        [PacketIndex(2, IsOptional = true)]
        public byte? Page { get; set; }

        [PacketIndex(3, IsOptional = true)]
        public byte? Level { get; set; }

        [PacketIndex(4, IsOptional = true)]
        public byte? Type { get; set; }

        [PacketIndex(5, IsOptional = true)]
        public int? Value { get; set; }

        public override string Help() => "$NsUi hello|open|pick|lock|unlock|start|cancel|set|match|rarelock|target|clear|resume|stop. start/resume may pass MaxScrolls in Value; omitted or 0 means no extra scroll cap.";
    }
}
