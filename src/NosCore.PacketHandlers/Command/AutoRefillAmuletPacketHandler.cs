//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//
using System.Collections.Generic;
using System.Linq;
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
    // 執行期增減『用完自動補上』嘅護符 vnum（只改記憶體內嘅 WorldConfiguration，重啟後回復 world.yml 值）。
    public class AutoRefillAmuletPacketHandler(IOptions<WorldConfiguration> worldConfiguration)
        : PacketHandler<AutoRefillAmuletPacket>, IWorldPacketHandler
    {
        public override Task ExecuteAsync(AutoRefillAmuletPacket packet, ClientSession session)
        {
            var configuration = worldConfiguration.Value;
            if (packet.VNum is not { } vnum)
            {
                var current = configuration.AutoRefillAmuletVNums;
                return Say(session, current.Count == 0
                    ? "目前冇設定自動補上嘅護符"
                    : $"自動補上護符 vnum：{string.Join(", ", current)}", SayColorType.Green);
            }

            if (vnum <= 0)
            {
                return Say(session, "VNum 必須大於 0", SayColorType.Red);
            }

            // 整個清單換新實例，避免衝裝執行緒讀取時清單被改動。
            var updated = new List<short>(configuration.AutoRefillAmuletVNums.Where(v => v != vnum));
            var enabled = packet.Enabled != 0;
            if (enabled)
            {
                updated.Add(vnum);
            }

            configuration.AutoRefillAmuletVNums = updated;
            return Say(session, $"護符 {vnum} 用完自動補上：{(enabled ? "開" : "關")}（重啟 World 後回復 world.yml）",
                SayColorType.Green);
        }

        private static Task Say(ClientSession session, string message, SayColorType color = SayColorType.Green) =>
            session.SendPacketAsync(session.Character.GenerateSay(message, color));
    }
}