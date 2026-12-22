//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Threading.Tasks;
using JetBrains.Annotations;
using NosCore.Data.Enumerations.Items;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Messaging.Events;
using NosCore.GameObject.Services.InventoryService;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.GameObject.Services.OptionLockService;
using NosCore.Packets.Enumerations;
using NosCore.Shared.Enumerations;

namespace NosCore.GameObject.Messaging.Handlers.UseItem;

// The client does not treat this borrowed scroll as a drop-on-item item, so a use without a
// target only explains the command. A drop that does arrive selects the gear and waits for $LockOption.
[UsedImplicitly]
public sealed class OptionLockScrollHandler(IOptionLockService optionLock)
{
    [UsedImplicitly]
    public async Task Handle(ItemUsedEvent evt)
    {
        if (evt.InventoryItem.ItemInstance.Item.Effect != ItemEffectType.OptionLockScroll)
        {
            return;
        }

        var session = evt.ClientSession;
        var character = session.Character;
        if (evt.Packet.TargetType is not { } targetType || evt.Packet.TargetSlot is not { } targetSlot)
        {
            await Say(session, "把鎖定捲軸留在背包，對裝備使用：$LockOption bag <格> <編號> 或 $LockOption wear <格> <編號>。",
                SayColorType.Yellow);
            return;
        }

        if (character.InventoryService.LoadBySlotAndType(targetSlot, targetType.ToNoscorePocketType())?.ItemInstance
            is not WearableInstance gear)
        {
            await Say(session, "請對武器或防具使用鎖定捲軸。", SayColorType.Red);
            return;
        }

        session.PendingOptionLockEquipmentId = gear.Id;
        await Say(session, optionLock.DescribeOptions(gear) + " 輸入 $LockOption <編號> 確認，捲軸這時才會消耗。",
            SayColorType.Yellow);
    }

    private static Task Say(NosCore.GameObject.Networking.ClientSession.ClientSession session, string message, SayColorType color) =>
        session.SendPacketAsync(session.Character.GenerateSay(message, color));
}
