//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.Data.CommandPackets;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Infastructure;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.Packets.Enumerations;
using System.Threading.Tasks;

namespace NosCore.PacketHandlers.Command
{
    public class SpeedPacketHandler : PacketHandler<SpeedPacket>, IWorldPacketHandler
    {
        public override async Task ExecuteAsync(SpeedPacket speedPacket, ClientSession session)
        {
            if ((speedPacket.Speed <= 0) || (speedPacket.Speed >= 60))
            {
                await session.SendPacketAsync(session.Character.GenerateSay(speedPacket.Help(), SayColorType.Yellow));
                return;
            }

            // VehicleSpeed：未騎乘時作 GM 強制速度（SpeedCalculationService 會讀）。
            // Speed：即時寫入 cond／walk 檢查用；否則只改 VehicleSpeed 畫面完全無感覺。
            session.Character.VehicleSpeed = speedPacket.Speed;
            session.Character.Speed = speedPacket.Speed;
            await session.SendPacketAsync(session.Character.GenerateCond());
            await session.SendPacketAsync(session.Character.GenerateSay(
                $"速度已設為 {speedPacket.Speed}。", SayColorType.Yellow));
        }
    }
}
