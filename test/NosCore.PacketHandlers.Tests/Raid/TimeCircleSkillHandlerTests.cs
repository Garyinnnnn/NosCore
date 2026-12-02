//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using NosCore.GameObject.Messaging.Handlers.Nrun;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.GameObject.Services.RaidService;
using NosCore.Packets.ClientPackets.Npcs;
using NosCore.Packets.Enumerations;
using NosCore.Shared.Enumerations;
using NosCore.Tests.Shared;
using SpecLight;
using System.Threading.Tasks;

namespace NosCore.PacketHandlers.Tests.Raid
{
    [TestClass]
    public class TimeCircleSkillHandlerTests
    {
        private TestWorld World;
        private ClientSession Session;
        private Mock<IRaidService> Raids;

        [TestInitialize]
        public async Task SetupAsync()
        {
            World = await TestWorld.CreateAsync();
            Session = await World.CreateSessionAsync();
            Raids = World.Freeze<Mock<IRaidService>>();
        }

        [TestMethod]
        public async Task TimeCircleSkillOpensTheRaidBoard()
        {
            await new Spec("動作目錄時空門競技場（TimeCircleSkill）打開突擊隊列表")
                .WhenAsync(ClickingTimeCircleSkill)
                .Then(TheBoardIsShown)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task RaidListRunnerThirtyNineOpensTheRaidBoard()
        {
            await new Spec("Raid list runner 39 also opens the board")
                .WhenAsync(SendingRaidListRunner)
                .Then(TheBoardIsShown)
                .ExecuteAsync();
        }

        private Task ClickingTimeCircleSkill() =>
            new TimeCircleSkillHandler(Raids.Object).HandleAsync(Session, null,
                new NrunPacket { Runner = NrunRunnerType.TimeCircleSkill, VisualType = VisualType.Map, VisualId = 1 });

        private Task SendingRaidListRunner() =>
            new RaidListNrunHandler(Raids.Object).HandleAsync(Session, null,
                new NrunPacket { Runner = (NrunRunnerType)39, VisualType = VisualType.Map, VisualId = 1 });

        private void TheBoardIsShown() => Raids.Verify(s => s.ShowBoardAsync(Session), Times.Once);
    }
}
