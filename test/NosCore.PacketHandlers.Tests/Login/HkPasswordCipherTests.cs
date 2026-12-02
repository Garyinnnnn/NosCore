//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using Microsoft.VisualStudio.TestTools.UnitTesting;
using NosCore.PacketHandlers.Login;

namespace NosCore.PacketHandlers.Tests.Login
{
    [TestClass]
    public class HkPasswordCipherTests
    {
        [TestMethod]
        public void DecryptsTheHongKongPasswordField()
        {
            // 'A' is 0x41, first key is 0x2E: "41"+"2E" with the middle two digits swapped, then a one-digit suffix.
            Assert.AreEqual("A", HkPasswordCipher.Decrypt("421E1"));
        }

        [TestMethod]
        public void RejectsAFieldThatIsNotThisCipher()
        {
            Assert.IsNull(HkPasswordCipher.Decrypt("test"));
        }
    }
}
