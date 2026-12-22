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
public sealed class OptionUnlockScrollHandler(IOptionLockDialogService dialog, IOptionLockOverlayService overlay)
{
    [UsedImplicitly]
    public async Task Handle(ItemUsedEvent evt)
    {
        if (evt.InventoryItem.ItemInstance.Item.Effect != ItemEffectType.OptionUnlockScroll)
        {
            return;
        }

        var session = evt.ClientSession;
        if (evt.Packet.TargetType is not { } targetType || evt.Packet.TargetSlot is not { } targetSlot
            || session.Character.InventoryService.LoadBySlotAndType(targetSlot, targetType.ToNoscorePocketType())?.ItemInstance
                is not WearableInstance gear)
        {
            var message = evt.Packet.TargetType is null
                ? "雙擊解除鎖定捲軸，再點選要解除的武器或防具。"
                : "請對武器或防具使用解除鎖定捲軸。";
            await session.SendPacketAsync(session.Character.GenerateSay(message, SayColorType.Yellow));
            return;
        }

        if (session.UiOverlayReady)
        {
            await overlay.OpenLockAsync(session, gear);
            return;
        }

        await dialog.OpenAsync(session, gear, unlockScroll: true);
    }
}
