//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Threading.Tasks;
using NosCore.Data.CommandPackets;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Infastructure;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.GameObject.Services.OptionLockService;
using NosCore.Networking;
using NosCore.Packets.Enumerations;

namespace NosCore.PacketHandlers.Command
{
    public class LockUiPacketHandler(IOptionLockDialogService dialog)
        : PacketHandler<LockUiPacket>, IWorldPacketHandler
    {
        public override async Task ExecuteAsync(LockUiPacket packet, ClientSession session)
        {
            if (packet.Answer is not ("yes" or "no"))
            {
                await session.SendPacketAsync(session.Character.GenerateSay(
                    "請用捲軸打開鎖定對話框。", SayColorType.Yellow));
                return;
            }

            await dialog.AnswerAsync(session, packet.Answer == "yes");
        }
    }
}
