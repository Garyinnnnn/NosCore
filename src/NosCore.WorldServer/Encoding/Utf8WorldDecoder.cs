//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using Microsoft.Extensions.Logging;
using NosCore.Data.CommandPackets;
using NosCore.Networking.Encoding;
using NosCore.Networking.Resource;
using NosCore.Networking.SessionRef;
using NosCore.Packets;
using NosCore.Packets.Attributes;
using NosCore.Packets.Interfaces;
using NosCore.Shared.I18N;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;

namespace NosCore.WorldServer.Encoding
{
    // 港版 NostaleX 的行程字元碼是 UTF-8。區域字元碼（例如 1252）會把中文變成問號。
    public class Utf8WorldDecoder(IDeserializer deserializer, ILogger<Utf8WorldDecoder> logger, ISessionRefHolder sessionRefHolder,
        ILogLanguageLocalizer<LogLanguageKey> logLanguage) : IDecoder
    {
        private static readonly char[] PlainAlphabet = { ' ', '-', '.', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9', 'n' };
        private static readonly global::System.Text.Encoding StrictUtf8 =
            new global::System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        private static readonly global::System.Text.Encoding Big5 = CreateBig5Encoding();

        private static global::System.Text.Encoding CreateBig5Encoding()
        {
            global::System.Text.Encoding.RegisterProvider(global::System.Text.CodePagesEncodingProvider.Instance);
            return global::System.Text.Encoding.GetEncoding(950);
        }

        internal static string DecodePacketBytes(byte[] bytes)
        {
            try
            {
                return StrictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                // 歐版／繁中 Windows 客戶端（ACP 950）輸入框送出的創角名稱、聊天與商店名稱為 Big5 位元組，
                // 嚴格 UTF-8 解碼失敗時自動退回 CP950，避免產生 U+FFFD 導致名稱驗證失敗或亂碼。
                return Big5.GetString(bytes);
            }
        }

        public IEnumerable<IPacket> Decode(string clientSessionId, Span<byte> message)
        {
            var temp = new List<IPacket>();
            var mapper = sessionRefHolder[clientSessionId];
            var sessionId = mapper.SessionId;
            var str = message.ToArray();
            var continueToDecode = true;
            if (sessionId == 0)
            {
                // 港版第一包不是國際版的半位元金鑰。客戶端還沒有模式，整包先加 0x0F，
                // 結尾 0xFF 因此變成 0x0E。正文是「存活序號 金鑰」。
                var hkPacket = TryReadHkWorldKey(str, out sessionId, out var hkKeepAlive, out var hkRest);
                if (!hkPacket && !TryReadInternationalWorldKey(str, out sessionId, out hkRest))
                {
                    logger.LogError(logLanguage[LogLanguageKey.ERROR_SESSIONID], mapper.SessionId);
                    return [];
                }

                sessionRefHolder[clientSessionId].SessionId = sessionId;
                logger.LogInformation(logLanguage[LogLanguageKey.CLIENT_CONNECTED], mapper.SessionId);
                temp.Add(new UnresolvedPacket
                {
                    Header = sessionId.ToString(),
                    // 港版正文第一個數字是存活序號。記下來，下一包才不會被當成新連線。
                    KeepAliveId = hkPacket ? hkKeepAlive : null
                });
                if (hkRest.Length == 0)
                {
                    continueToDecode = false;
                }

                str = hkRest;
            }

            if (!continueToDecode)
            {
                return temp;
            }

            var sessionKey = sessionId & 0xFF;
            var sessionNumber = unchecked((byte)(sessionId >> 6));
            sessionNumber &= 0xFF;
            sessionNumber &= unchecked((byte)0x80000003);
            var encryptedString = sessionNumber switch
            {
                0 => new string(str.Select(character => (char)unchecked((byte)(character - (byte)(sessionKey + 0x40)))).ToArray()),
                1 => new string(str.Select(character => (char)unchecked((byte)(character + (byte)(sessionKey + 0x40)))).ToArray()),
                2 => new string(str.Select(character => (char)unchecked((byte)((character - (byte)(sessionKey + 0x40)) ^ 0xC3))).ToArray()),
                3 => new string(str.Select(character => (char)unchecked((byte)((character + (byte)(sessionKey + 0x40)) ^ 0xC3))).ToArray()),
                _ => "\u000F"
            };

            foreach (var piece in encryptedString.Split((char)0xFF, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var decrypt = CompleteEquipmentInfo(CanonicalizeCommand(DecryptPrivate(piece)));
                    var packet = deserializer.Deserialize(decrypt);
                    if (!packet.IsValid)
                    {
                        logger.LogError(logLanguage[LogLanguageKey.CORRUPTED_PACKET], packet.Header, decrypt);
                    }

                    temp.Add(packet);
                }
                catch (Exception ex)
                {
                    logger.LogError(logLanguage[LogLanguageKey.ERROR_DECODING], ex.Data["Packet"]);
                    ushort? keepalive = null;
                    if (ushort.TryParse(ex.Data["Packet"]?.ToString()?.Split(' ')[0], out var parsed))
                    {
                        keepalive = parsed;
                    }

                    temp.Add(new UnresolvedPacket { KeepAliveId = keepalive, Header = "0" });
                }
            }

            return temp;
        }

        // 指令頭是 $Help 這種大小寫。港版對話框打成 $help 時，對不上就整句消失。
        private static readonly Dictionary<string, string> CommandHeaders = BuildCommandHeaders();

        private static Dictionary<string, string> BuildCommandHeaders()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var type in typeof(HelpPacket).Assembly.GetTypes())
            {
                var header = type.GetCustomAttribute<PacketHeaderAttribute>()?.Identification;
                if (header == null || header.Length == 0 || header[0] != '$' || map.ContainsKey(header))
                {
                    continue;
                }

                map.Add(header, header);
            }

            return map;
        }

        private static string CanonicalizeCommand(string packet)
        {
            // 世界服遊戲內封包開頭帶有 "<KeepAliveId> " 前綴，需跳過該前綴再比對指令頭。
            var firstSpace = packet.IndexOf(' ');
            if (firstSpace <= 0 || firstSpace + 1 >= packet.Length || !ushort.TryParse(packet[..firstSpace], out _))
            {
                return CanonicalizeCommandBody(packet);
            }

            var body = packet[(firstSpace + 1)..];
            var canonicalBody = CanonicalizeCommandBody(body);
            return ReferenceEquals(canonicalBody, body) ? packet : string.Concat(packet.AsSpan(0, firstSpace + 1), canonicalBody);
        }

        private static string CanonicalizeCommandBody(string body)
        {
            if (body.Length == 0 || body[0] != '$')
            {
                return body;
            }

            var space = body.IndexOf(' ');
            var header = space < 0 ? body : body[..space];
            if (!CommandHeaders.TryGetValue(header, out var canonical) || canonical == header)
            {
                return body;
            }

            return space < 0 ? canonical : canonical + body[space..];
        }

        // 港版與歐版右鍵武器只送「<KeepAliveId> eqinfo 類型 格子」。若封包定義要求同伴格和商店主人，少了就整包作廢，詳情窗不會開。
        private static string CompleteEquipmentInfo(string packet)
        {
            var firstSpace = packet.IndexOf(' ');
            var hasKeepAlive = firstSpace > 0 && firstSpace + 1 < packet.Length && ushort.TryParse(packet[..firstSpace], out _);
            var body = hasKeepAlive ? packet[(firstSpace + 1)..] : packet;

            const string header = "eqinfo ";
            if (!body.StartsWith(header, StringComparison.Ordinal))
            {
                return packet;
            }

            var fields = 1;
            foreach (var character in body)
            {
                if (character == ' ')
                {
                    fields++;
                }
            }

            if (fields >= 5)
            {
                return packet;
            }

            var sb = new StringBuilder(packet);
            while (fields < 5)
            {
                sb.Append(" 0");
                fields++;
            }

            return sb.ToString();
        }

        private static string DecryptPrivate(string str)
        {
            var receiveData = new List<byte>();
            for (var count = 0; count < str.Length; count++)
            {
                if (str[count] <= 0x7A)
                {
                    var len = str[count];
                    for (var i = 0; i < len; i++)
                    {
                        count++;
                        try
                        {
                            receiveData.Add(unchecked((byte)(str[count] ^ 0xFF)));
                        }
                        catch (IndexOutOfRangeException)
                        {
                            receiveData.Add(255);
                        }
                    }
                }
                else
                {
                    var len = str[count] & 0x7F;
                    for (var i = 0; i < len; i++)
                    {
                        count++;
                        var high = str.Length > count ? str[count] : '\0';
                        var low = high;
                        high = (char)((high & 0xF0) >> 4);
                        low = (char)(low & 0x0F);
                        if (high != 0x0 && high != 0xF)
                        {
                            receiveData.Add((byte)PlainAlphabet[high - 1]);
                            i++;
                        }

                        if (low != 0x0 && low != 0xF)
                        {
                            receiveData.Add((byte)PlainAlphabet[low - 1]);
                        }
                    }
                }
            }

            return DecodePacketBytes(receiveData.ToArray());
        }

        // 減回 0x0F 之後，必須是「數字 空白 數字」。國際版第一包解不出這個形狀。
        private static bool TryReadHkWorldKey(byte[] raw, out int sessionId, out ushort? keepAlive, out byte[] rest)
        {
            sessionId = 0;
            keepAlive = null;
            rest = [];
            var end = Array.IndexOf(raw, (byte)0x0E);
            if (end <= 1)
            {
                return false;
            }

            var body = new char[end];
            for (var i = 0; i < end; i++)
            {
                body[i] = (char)unchecked((byte)(raw[i] - 0x0F));
            }

            if ((body[0] & 0x80) == 0)
            {
                return false;
            }

            var plain = DecryptPrivate(new string(body));
            var space = plain.IndexOf(' ');
            if (space <= 0 || space != plain.LastIndexOf(' '))
            {
                return false;
            }

            if (!int.TryParse(plain[(space + 1)..], out sessionId))
            {
                return false;
            }

            if (!ushort.TryParse(plain[..space], out var parsedKeepAlive))
            {
                return false;
            }

            keepAlive = parsedKeepAlive;
            rest = raw[(end + 1)..];
            return true;
        }

        private bool TryReadInternationalWorldKey(byte[] raw, out int sessionId, out byte[] rest)
        {
            rest = [];
            sessionId = 0;
            if (deserializer.Deserialize(DecryptCustomParameter(raw, out rest)) is not UnresolvedPacket pack)
            {
                return false;
            }

            return int.TryParse(pack.Header, out sessionId);
        }

        private static string DecryptCustomParameter(byte[] str, out byte[] endOfPacket)
        {
            endOfPacket = [];
            try
            {
                var encrypted = new StringBuilder();
                for (var i = 1; i < str.Length; i++)
                {
                    if (str[i] == 0xE)
                    {
                        endOfPacket = str.Skip(i + 1).ToArray();
                        return encrypted.ToString();
                    }

                    var first = str[i] - 0xF;
                    var second = first & 0xF0;
                    first -= second;
                    second >>= 4;
                    encrypted.Append(Nibble(second));
                    encrypted.Append(Nibble(first));
                }

                return encrypted.ToString();
            }
            catch (OverflowException)
            {
                return string.Empty;
            }
        }

        private static char Nibble(int value) => value switch
        {
            0 or 1 => ' ',
            2 => '-',
            3 => '.',
            _ => (char)(value + 0x2C)
        };
    }
}
