//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.Networking.Encoding;
using NosCore.Packets.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace NosCore.WorldServer.Encoding
{
    // 歐版繁中客戶端（ACP 950）多數 UI 路徑以 Big5 解讀封包字串；utf8text 無法覆蓋所有繪字路徑。
    // 因此 S→C 改送 CP950，與 net10 透過 Latin-1 保位元組往返的實際效果一致，名牌／clist／c_info 才不會把 UTF-8 當 Big5 畫成亂碼。
    // C→S 仍由 Utf8WorldDecoder 嚴格 UTF-8 優先、失敗退回 CP950；DB 維持正確 Unicode。
    public class Utf8WorldEncoder(ISerializer serializer) : IEncoder
    {
        private static readonly global::System.Text.Encoding PacketEncoding = CreatePacketEncoding();

        private static global::System.Text.Encoding CreatePacketEncoding()
        {
            global::System.Text.Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return global::System.Text.Encoding.GetEncoding(950);
        }

        public byte[] Encode(string clientSessionId, IEnumerable<IPacket> packets)
        {
            _ = clientSessionId;
            return packets.SelectMany(packet =>
            {
                var strBytes = PacketEncoding.GetBytes(serializer.Serialize(packet)).AsSpan();
                var bytesLength = strBytes.Length;
                var encryptedData = new byte[bytesLength + (int)Math.Ceiling(bytesLength / 126m) + 1];
                var j = 0;
                for (var i = 0; i < bytesLength; i++)
                {
                    if (i % 0x7E == 0)
                    {
                        encryptedData[i + j] = (byte)(bytesLength - i > 0x7E ? 0x7E : bytesLength - i);
                        j++;
                    }

                    encryptedData[i + j] = (byte)~strBytes[i];
                }

                encryptedData[^1] = 0xFF;
                return encryptedData;
            }).ToArray();
        }
    }
}
