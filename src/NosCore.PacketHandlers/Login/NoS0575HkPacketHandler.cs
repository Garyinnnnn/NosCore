//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.Core.Encryption;
using NosCore.Data.Packets;
using NosCore.GameObject.Infastructure;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.GameObject.Services.LoginService;
using NosCore.Shared.Enumerations;
using System.Threading.Tasks;

namespace NosCore.PacketHandlers.Login
{
    public class NoS0575HkPacketHandler(ILoginService loginService)
        : PacketHandler<NoS0575HkPacket>, ILoginPacketHandler
    {
        public override async Task ExecuteAsync(NoS0575HkPacket packet, ClientSession clientSession)
        {
            var plain = HkPasswordCipher.Decrypt(packet.Password);
            if (plain is null)
            {
                // 解不出密碼時要回覆，否則港版會停在登入框。不能用 failc，那個確認鍵會關掉遊戲。
                await clientSession.SendPacketAsync(new HkFailNoticePacket
                {
                    Message = "Wrong account or password"
                });
                return;
            }

            // 帳號資料庫存的是雜湊；港版送來的是明文打亂後的結果。
            var hash = new Sha512Hasher().Hash(plain).ToUpperInvariant();
            await loginService.LoginAsync(packet.Username, null, null, clientSession, hash, false, RegionType.EN, true);
        }
    }
}
