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
    // 執行期改 NPC 衝裝下限／目標 rare（只改記憶體內嘅 WorldConfiguration，重啟後回復 world.yml 值）。
    public class SetMinRarePacketHandler(IOptions<WorldConfiguration> worldConfiguration)
        : PacketHandler<SetMinRarePacket>, IWorldPacketHandler
    {
        private const byte Off = 0;
        private const byte Highest = 8;

        public override Task ExecuteAsync(SetMinRarePacket packet, ClientSession session)
        {
            var configuration = worldConfiguration.Value;
            if (packet.MinRare is not { } requested)
            {
                return Say(session, $"NPC 衝裝下限目前為 {Describe(configuration.MinRareOnNpcUpgrade)}", SayColorType.Green);
            }

            if (requested > Highest)
            {
                return Say(session, $"下限必須介乎 {Off}–{Highest}（0＝關閉）", SayColorType.Red);
            }

            configuration.MinRareOnNpcUpgrade = requested;
            return Say(session, $"NPC 衝裝下限已設為 {Describe(requested)}：按一次連續衝到 rare 達標先停（重啟 World 後回復 world.yml）",
                SayColorType.Green);
        }

        private static string Describe(byte value) => value == Off ? "關閉（0）" : $"rare {value}";

        private static Task Say(ClientSession session, string message, SayColorType color) =>
            session.SendPacketAsync(session.Character.GenerateSay(message, color));
    }
}