//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Text.RegularExpressions;

namespace NosCore.GameObject.Services.CharacterService
{
    // Character and family names share one character set; it has no space, so a name always fits a
    // single packet field.
    public static partial class NameRules
    {
        // 涵蓋可列印 ASCII、Latin-1 補充、CJK 擴充 A（U+3400-U+4DBF）與完整 BMP 中日韓統一表意文字（U+4E00-U+9FFF）、泰文，排除空白與控制字元。
        [GeneratedRegex(@"^[!-~¡-¬®-ÿ\u3400-\u4DBF\u4E00-\u9FFFก-ฺ฿-๛.]*$")]
        private static partial Regex AllowedCharacters();

        public static bool HasOnlyAllowedCharacters(string name) => AllowedCharacters().IsMatch(name);
    }
}
