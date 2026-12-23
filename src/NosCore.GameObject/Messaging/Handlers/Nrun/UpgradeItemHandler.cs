//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.Data.Enumerations.Interaction;
using NosCore.GameObject.Services.ShopService;
using System.Threading.Tasks;
using JetBrains.Annotations;
using NosCore.GameObject.Ecs;
using NosCore.GameObject.Ecs.Interfaces;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.GameObject.Services.NpcDialogService;
using NosCore.GameObject.Services.OptionLockService;
using NosCore.Packets.ClientPackets.Npcs;
using NosCore.Packets.Enumerations;
using NosCore.Packets.ServerPackets.UI;

namespace NosCore.GameObject.Messaging.Handlers.Nrun
{
    [UsedImplicitly]
    public sealed class UpgradeItemHandler(INpcDialogService npcDialogService, INpcServiceCatalog npcServices,
        IOptionLockOverlayService overlay) : INrunEventHandler
    {
        public NrunRunnerType Runner => NrunRunnerType.UpgradeItem;

        public bool RequiresNpc => true;

        public async Task HandleAsync(ClientSession session, IAliveEntity? target, NrunPacket packet)
        {
            if (target is not NpcComponentBundle npc || !npcServices.Offers(npc, NpcService.EquipmentUpgrade))
            {
                return;
            }

            npcDialogService.Open(session.Character, npc, NpcDialogWindow.Upgrade);

            await session.SendPacketAsync(new WopenPacket
            {
                Type = (WindowType?)packet.Type switch
                {
                    WindowType.UpgradeItemProtected => WindowType.UpgradeItemProtected,
                    WindowType.UpgradeItemGoldScroll => WindowType.UpgradeItemGoldScroll,
                    _ => WindowType.UpgradeItem,
                },
            });
            await overlay.OpenFromNpcAsync(session);
        }
    }
}
