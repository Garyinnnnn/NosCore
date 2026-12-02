//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Threading.Tasks;
using JetBrains.Annotations;
using NosCore.GameObject.Ecs.Interfaces;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.GameObject.Services.RaidService;
using NosCore.Packets.ClientPackets.Npcs;
using NosCore.Packets.Enumerations;

namespace NosCore.GameObject.Messaging.Handlers.Nrun
{
    // 港服動作目錄「時空門競技場」會送 n_run TimeCircleSkill（18）；
    // 歐服舊客戶端則有機會送未入 enum 的 39。兩者都應打開突擊隊列表（rl）。
    [UsedImplicitly]
    public sealed class TimeCircleSkillHandler(IRaidService raidService) : INrunEventHandler
    {
        public NrunRunnerType Runner => NrunRunnerType.TimeCircleSkill;

        public bool RequiresNpc => false;

        public Task HandleAsync(ClientSession session, IAliveEntity? target, NrunPacket packet) =>
            raidService.ShowBoardAsync(session);
    }

    // n_run 39：精英論壇記錄的 Raid List runner；NosCore.Packets 枚舉缺此值，用顯式轉型接住。
    [UsedImplicitly]
    public sealed class RaidListNrunHandler(IRaidService raidService) : INrunEventHandler
    {
        public NrunRunnerType Runner => (NrunRunnerType)39;

        public bool RequiresNpc => false;

        public Task HandleAsync(ClientSession session, IAliveEntity? target, NrunPacket packet) =>
            raidService.ShowBoardAsync(session);
    }
}
