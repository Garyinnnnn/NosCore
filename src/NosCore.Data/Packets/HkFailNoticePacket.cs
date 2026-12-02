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
    // 港版把 failc 的確認鍵接上結束程式。這個封包頭是 fail，客戶端只顯示文字，按掉不會關掉遊戲。
    [PacketHeader("fail", Scope.OnLoginScreen)]
    public class HkFailNoticePacket : PacketBase
    {
        [PacketIndex(0)]
        public string? Message { get; set; }
    }
}
