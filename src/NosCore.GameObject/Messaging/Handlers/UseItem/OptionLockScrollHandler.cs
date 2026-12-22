//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Threading.Tasks;
using JetBrains.Annotations;
using NosCore.Data.Enumerations;
using NosCore.Data.Enumerations.Items;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Messaging.Events;
using NosCore.GameObject.Services.InventoryService;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.GameObject.Services.OptionLockService;
using NosCore.Packets.Enumerations;

namespace NosCore.GameObject.Messaging.Handlers.UseItem;

[UsedImplicitly]
public sealed class OptionLockScrollHandler(IOptionLockDialogService dialog, IOptionLockOverlayService overlay)
{
    [UsedImplicitly]
    public async Task Handle(ItemUsedEvent evt)
    {
        if (evt.InventoryItem.ItemInstance.Item.Effect != ItemEffectType.OptionLockScroll)
        {
            return;
        }

        var session = evt.ClientSession;
        if (evt.Packet.TargetType is not { } targetType || evt.Packet.TargetSlot is not { } targetSlot)
        {
            // The local client sends u_i on double-click and does not enter target mode.
            session.PendingOptionScroll = 1;
            await session.SendPacketAsync(session.Character.GenerateSay(
                "請右鍵點選要鎖定的武器或防具。", SayColorType.Yellow));
            return;
        }

        session.PendingOptionScroll = 0;

        if (session.Character.InventoryService.LoadBySlotAndType(targetSlot, targetType.ToNoscorePocketType())?.ItemInstance
            is not WearableInstance gear)
        {
            await session.SendPacketAsync(session.Character.GenerateSay("請對武器或防具使用鎖定捲軸。", SayColorType.Red));
            return;
        }

        session.PendingOptionLockEquipmentId = gear.Id;
        if (session.UiOverlayReady)
        {
            await overlay.OpenLockAsync(session, gear);
            return;
        }

        await dialog.OpenAsync(session, gear, unlockScroll: false);
    }
}
