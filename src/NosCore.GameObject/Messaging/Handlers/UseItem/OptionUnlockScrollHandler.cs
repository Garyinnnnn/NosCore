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

namespace NosCore.GameObject.Messaging.Handlers.UseItem;

[UsedImplicitly]
public sealed class OptionUnlockScrollHandler(IOptionLockService optionLock)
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
            await session.SendPacketAsync(session.Character.GenerateSay(
                "把解除鎖定捲軸留在背包，使用：$UnlockOption bag <格> 或 $UnlockOption wear <格>。",
                SayColorType.Yellow));
            return;
        }

        var result = await optionLock.UnlockAsync(session.Character, gear);
        await session.SendPacketAsync(session.Character.GenerateSay(
            result.Message, result.Ok ? SayColorType.Green : SayColorType.Red));
    }
}
