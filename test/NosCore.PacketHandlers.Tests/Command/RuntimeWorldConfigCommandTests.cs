//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NosCore.Data.CommandPackets;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.PacketHandlers.Command;
using NosCore.Packets.ServerPackets.Chats;
using NosCore.Tests.Shared;

namespace NosCore.PacketHandlers.Tests.Command
{
    [TestClass]
    public class RuntimeWorldConfigCommandTests
    {
        private TestWorld World;
        private ClientSession Session;

        [TestInitialize]
        public async Task SetupAsync()
        {
            World = await TestWorld.CreateAsync();
            Session = await World.CreateSessionAsync();
        }

        [TestMethod]
        public async Task SetMinRareChangesTheFloor()
        {
            await World.Create<SetMinRarePacketHandler>().ExecuteAsync(new SetMinRarePacket { MinRare = 7 }, Session);
            Assert.AreEqual((byte)7, World.WorldConfiguration.Value.MinRareOnNpcUpgrade);
            Assert.IsTrue(Session.LastPackets.OfType<SayPacket>().Any());
        }

        [TestMethod]
        public async Task SetMinRareZeroTurnsItOff()
        {
            var handler = World.Create<SetMinRarePacketHandler>();
            await handler.ExecuteAsync(new SetMinRarePacket { MinRare = 7 }, Session);
            await handler.ExecuteAsync(new SetMinRarePacket { MinRare = 0 }, Session);
            Assert.AreEqual((byte)0, World.WorldConfiguration.Value.MinRareOnNpcUpgrade);
        }

        [TestMethod]
        public async Task SetMinRareRejectsValuesAboveEight()
        {
            await World.Create<SetMinRarePacketHandler>().ExecuteAsync(new SetMinRarePacket { MinRare = 9 }, Session);
            Assert.AreEqual((byte)0, World.WorldConfiguration.Value.MinRareOnNpcUpgrade);
        }

        [TestMethod]
        public async Task SetMinRareWithoutValueOnlyReports()
        {
            await World.Create<SetMinRarePacketHandler>().ExecuteAsync(new SetMinRarePacket(), Session);
            Assert.AreEqual((byte)0, World.WorldConfiguration.Value.MinRareOnNpcUpgrade);
            Assert.IsTrue(Session.LastPackets.OfType<SayPacket>().Any());
        }
        [TestMethod]
        public async Task SetSpPerfectChangesTheTarget()
        {
            var handler = World.Create<SetSpPerfectPacketHandler>();
            await handler.ExecuteAsync(new SetSpPerfectPacket { Target = 60 }, Session);
            Assert.AreEqual((byte)60, World.WorldConfiguration.Value.SpPerfectionTarget);
            await handler.ExecuteAsync(new SetSpPerfectPacket { Target = 0 }, Session);
            Assert.AreEqual((byte)0, World.WorldConfiguration.Value.SpPerfectionTarget);
        }

        [TestMethod]
        public async Task SetSpPerfectRejectsValuesAboveOneHundred()
        {
            await World.Create<SetSpPerfectPacketHandler>().ExecuteAsync(new SetSpPerfectPacket { Target = 101 }, Session);
            Assert.AreEqual((byte)0, World.WorldConfiguration.Value.SpPerfectionTarget);
        }

        [TestMethod]
        public async Task SetSpPerfectWithoutValueOnlyReports()
        {
            await World.Create<SetSpPerfectPacketHandler>().ExecuteAsync(new SetSpPerfectPacket(), Session);
            Assert.AreEqual((byte)0, World.WorldConfiguration.Value.SpPerfectionTarget);
            Assert.IsTrue(Session.LastPackets.OfType<SayPacket>().Any());
        }

        [TestMethod]
        public async Task AutoRefillAmuletAddsAndRemovesAVNum()
        {
            var handler = World.Create<AutoRefillAmuletPacketHandler>();
            await handler.ExecuteAsync(new AutoRefillAmuletPacket { VNum = 4262 }, Session);
            await handler.ExecuteAsync(new AutoRefillAmuletPacket { VNum = 4262 }, Session);
            CollectionAssert.AreEqual(new[] { (short)4262 }, World.WorldConfiguration.Value.AutoRefillAmuletVNums);

            await handler.ExecuteAsync(new AutoRefillAmuletPacket { VNum = 4262, Enabled = 0 }, Session);
            Assert.AreEqual(0, World.WorldConfiguration.Value.AutoRefillAmuletVNums.Count);
        }

        [TestMethod]
        public async Task AutoRefillAmuletRejectsNonPositiveVNum()
        {
            await World.Create<AutoRefillAmuletPacketHandler>()
                .ExecuteAsync(new AutoRefillAmuletPacket { VNum = 0 }, Session);
            Assert.AreEqual(0, World.WorldConfiguration.Value.AutoRefillAmuletVNums.Count);
        }
    }
}