//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |._.| \_| \/ | v / _|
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
    // 執行期改 NPC 衝裝 rare 上限（只改記憶體內嘅 WorldConfiguration，重啟後回復 world.yml 值）。
    public class SetMaxRarePacketHandler(IOptions<WorldConfiguration> worldConfiguration)
        : PacketHandler<SetMaxRarePacket>, IWorldPacketHandler
    {
        private const byte MinRare = 1;
        private const byte MaxRare = 8;

        public override Task ExecuteAsync(SetMaxRarePacket packet, ClientSession session)
        {
            var configuration = worldConfiguration.Value;
            if (packet.MaxRare is not { } requested)
            {
                return Say(session, $"NPC 衝裝 rare 上限目前為 {configuration.MaxRareOnNpcUpgrade}", SayColorType.Green);
            }

            if (requested is < MinRare or > MaxRare)
            {
                return Say(session, $"上限必須介乎 {MinRare}–{MaxRare}", SayColorType.Red);
            }

            configuration.MaxRareOnNpcUpgrade = requested;
            return Say(session, $"NPC 衝裝 rare 上限已設為 {requested}（重啟 World 後回復 world.yml）", SayColorType.Green);
        }

        private static Task Say(ClientSession session, string message, SayColorType color) =>
            session.SendPacketAsync(session.Character.GenerateSay(message, color));
    }
}