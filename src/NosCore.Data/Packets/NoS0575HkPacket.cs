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
    // 港版客戶端登入封包頭是 NoS0575Hk，欄位比國際服少：序號、帳號、打亂過的密碼、尾碼。
    [PacketHeader("NoS0575Hk", Scope.OnLoginScreen)]
    public class NoS0575HkPacket : PacketBase
    {
        [PacketIndex(0)]
        public int? SessionNumber { get; set; }

        [PacketIndex(1)]
        public string? Username { get; set; }

        [PacketIndex(2)]
        public string? Password { get; set; }

        [PacketIndex(3, IsOptional = true)]
        public string? Trailer { get; set; }
    }
}
