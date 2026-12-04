//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NosCore.Core.Configuration;
using NosCore.Data.CommandPackets;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Infastructure;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.Networking;
using NosCore.Packets.Enumerations;

namespace NosCore.PacketHandlers.Command
{
    // 執行期改 SP 石完美度連嵌目標（只改記憶體內嘅 WorldConfiguration，重啟後回復 world.yml 值）。
    public class SetSpPerfectPacketHandler(IOptions<WorldConfiguration> worldConfiguration)
        : PacketHandler<SetSpPerfectPacket>, IWorldPacketHandler
    {
        private const byte Off = 0;
        private const byte Highest = 100;

        public override Task ExecuteAsync(SetSpPerfectPacket packet, ClientSession session)
        {
            var configuration = worldConfiguration.Value;
            if (packet.Target is not { } requested)
            {
                return Say(session, $"SP 石完美度目標目前為 {Describe(configuration.SpPerfectionTarget)}", SayColorType.Green);
            }

            if (requested > Highest)
            {
                return Say(session, $"目標必須介乎 {Off}–{Highest}（0＝關閉）", SayColorType.Red);
            }

            configuration.SpPerfectionTarget = requested;
            return Say(session, $"SP 石完美度目標已設為 {Describe(requested)}：嵌一次連續嵌到達標先停", SayColorType.Green);
        }

        private static string Describe(byte value) => value == Off ? "關閉（0）" : $"完美度 {value}";

        private static Task Say(ClientSession session, string message, SayColorType color) =>
            session.SendPacketAsync(session.Character.GenerateSay(message, color));
    }
}
