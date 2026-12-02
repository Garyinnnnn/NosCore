//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using System.Globalization;
using System.Text;

namespace NosCore.PacketHandlers.Login
{
    // 港版每個密碼字元是「鑰匙、密碼、鑰匙、密碼」四個十六進位字，十進位亂數加在整串前面。
    public static class HkPasswordCipher
    {
        private static readonly byte[] Keys =
        {
            0x2E, 0x2A, 0x17, 0x4F, 0x20, 0x24, 0x47, 0x11, 0x5B, 0x37, 0x53, 0x43,
            0x15, 0x34, 0x45, 0x25, 0x4B, 0x1D, 0x2F, 0x58, 0x2B, 0x32, 0x63
        };

        public static string? Decrypt(string? cipher)
        {
            if (string.IsNullOrEmpty(cipher))
            {
                return null;
            }

            // Random(167) 經 IntToStr 後接在正文前面，所以前綴長度是 1 到 3。
            for (var prefixLength = 1; prefixLength <= 3 && prefixLength < cipher.Length; prefixLength++)
            {
                if ((cipher.Length - prefixLength) % 4 != 0)
                {
                    continue;
                }

                if (!IsDecimal(cipher.AsSpan(0, prefixLength)))
                {
                    continue;
                }

                var plain = TryBody(cipher[prefixLength..]);
                if (plain != null)
                {
                    return plain;
                }
            }

            return null;
        }

        private static bool IsDecimal(ReadOnlySpan<char> text)
        {
            foreach (var character in text)
            {
                if (character is < '0' or > '9')
                {
                    return false;
                }
            }

            return true;
        }

        private static string? TryBody(string body)
        {
            var count = body.Length / 4;
            for (var start = 0; start < Keys.Length; start++)
            {
                var text = new StringBuilder(count);
                var keyIndex = start;
                var matches = true;
                for (var i = 0; i < count; i++)
                {
                    var chunk = body.AsSpan(i * 4, 4);
                    // 客戶端先接成鑰匙十六進位再接密碼十六進位，然後對調中間兩個字：K V K V。
                    var keyHex = $"{chunk[0]}{chunk[2]}";
                    var valueHex = $"{chunk[1]}{chunk[3]}";
                    if (!byte.TryParse(keyHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var keyByte)
                        || keyByte != Keys[keyIndex]
                        || !byte.TryParse(valueHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
                    {
                        matches = false;
                        break;
                    }

                    text.Append((char)value);
                    keyIndex = (keyIndex + 1) % Keys.Length;
                }

                if (matches)
                {
                    return text.ToString();
                }
            }

            return null;
        }
    }
}
