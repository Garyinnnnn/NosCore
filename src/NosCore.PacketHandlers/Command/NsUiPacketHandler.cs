using System.Threading.Tasks;
using NosCore.Data.CommandPackets;
using NosCore.GameObject.Infastructure;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.GameObject.Services.OptionLockService;
using NosCore.Networking;

namespace NosCore.PacketHandlers.Command
{
    public class NsUiPacketHandler(IOptionLockOverlayService overlay)
        : PacketHandler<NsUiPacket>, IWorldPacketHandler
    {
        public override Task ExecuteAsync(NsUiPacket packet, ClientSession session) =>
            overlay.HandleAsync(session, packet.Action ?? "", packet.Line);
    }
}
