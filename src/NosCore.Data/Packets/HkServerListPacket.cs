//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.Packets;
using NosCore.Packets.Attributes;
using NosCore.Packets.Enumerations;

namespace NosCore.Data.Packets
{
    // 港版登入成功不認 NsTeST。第一個詞被丟掉，所以封包頭用 ok；真正的金鑰和頻道在 Line。
    [PacketHeader("ok", Scope.OnLoginScreen)]
    public class HkServerListPacket : PacketBase
    {
        [PacketIndex(0)]
        public string? Line { get; set; }
    }
}
