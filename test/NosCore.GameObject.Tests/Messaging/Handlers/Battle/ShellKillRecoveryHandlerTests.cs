//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using NosCore.GameObject.Ecs.Interfaces;
using NosCore.GameObject.Messaging.Events;
using NosCore.GameObject.Messaging.Handlers.Battle;
using NosCore.GameObject.Services.EquipmentService;
using NosCore.Packets.ServerPackets.Player;
using NosCore.Tests.Shared;

namespace NosCore.GameObject.Tests.Messaging.Handlers.Battle
{
    [TestClass]
    public class ShellKillRecoveryHandlerTests
    {
        private TestWorld World;

        [TestInitialize]
        public async Task SetupAsync()
        {
            World = await TestWorld.CreateAsync();
        }

        [TestMethod]
        public async Task KillingATargetRestoresHpAndMpFromWeaponShellOptions()
        {
            var killerSession = await World.CreateSessionAsync();
            var victimSession = await World.CreateSessionAsync();
            killerSession.Character.Level = 80;
            killerSession.Character.MaxHp = 2000;
            killerSession.Character.Hp = 1000;
            killerSession.Character.MaxMp = 1000;
            killerSession.Character.Mp = 400;
            victimSession.Character.Level = 80;

            IAliveEntity killerEntity = killerSession.Character;
            IAliveEntity victimEntity = victimSession.Character;
            var equipment = new Mock<IEquipmentStatsService>();
            equipment.Setup(e => e.Resolve(killerEntity)).Returns(EquipmentStats.None with
            {
                HpRecoveryPerKill = 180,
                MpRecoveryPerKill = 150,
            });

            var handler = new ShellKillRecoveryHandler(equipment.Object);
            await handler.Handle(new EntityDiedEvent(victimEntity, killerEntity));

            Assert.AreEqual(1180, killerSession.Character.Hp);
            Assert.AreEqual(550, killerSession.Character.Mp);
            Assert.IsTrue(killerSession.LastPackets.OfType<StatPacket>().Any());
        }

        [TestMethod]
        public async Task LowLevelVictimOutsideRangeDoesNotTriggerKillRecovery()
        {
            var killerSession = await World.CreateSessionAsync();
            var victimSession = await World.CreateSessionAsync();
            killerSession.Character.Level = 80;
            killerSession.Character.MaxHp = 2000;
            killerSession.Character.Hp = 1000;
            victimSession.Character.Level = 20;

            IAliveEntity killerEntity = killerSession.Character;
            IAliveEntity victimEntity = victimSession.Character;
            var equipment = new Mock<IEquipmentStatsService>();
            equipment.Setup(e => e.Resolve(killerEntity)).Returns(EquipmentStats.None with
            {
                HpRecoveryPerKill = 180,
            });

            var handler = new ShellKillRecoveryHandler(equipment.Object);
            await handler.Handle(new EntityDiedEvent(victimEntity, killerEntity));

            Assert.AreEqual(1000, killerSession.Character.Hp);
            Assert.IsFalse(killerSession.LastPackets.OfType<StatPacket>().Any());
        }
    }
}
