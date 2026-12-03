//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Threading.Tasks;
using NosCore.Data.Enumerations;
using NosCore.Data.Enumerations.Items;
using NosCore.Data.StaticEntities;
using NosCore.GameObject.Ecs;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Services.InventoryService;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.Networking;
using NosCore.Packets.Enumerations;

namespace NosCore.GameObject.Services.EquipmentService;

// 主要格可疊加護符（4261 傳奇覺醒符咒／4262 勇者祝福護符 隨機）以主要格堆疊為唯一庫存來源，
// 穿戴欄護符格只保留一個不獨立兌回背包的啟用狀態代理，確保卸下或替換時絕不憑空生出道具。
public static class StackableAmuletExtensions
{
    public static bool IsStackableMainAmulet(this ItemDto? item) =>
        item is
        {
            Type: NoscorePocketType.Main,
            EquipmentSlot: EquipmentType.Amulet,
            Effect: ItemEffectType.LegendaryAwakeningAmulet or ItemEffectType.RandomHeroic,
        };

    public static InventoryItemInstance CreateStackableAmuletProxy(this Item item, long characterId)
    {
        var proxy = new WearableInstance(item)
        {
            Amount = 1,
            BoundCharacterId = characterId,
        };
        return InventoryItemInstance.Create(proxy, characterId);
    }

    // 載入存檔或防禦檢查時，若護符格啟用代理已無主要格堆疊支撐，直接移除避免殘留幽靈護符。
    public static bool PruneOrphanedStackableAmulet(this IInventoryService inventory)
    {
        var worn = inventory.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear);
        if (worn?.ItemInstance?.Item is not { } item || !item.IsStackableMainAmulet())
        {
            return false;
        }

        if (inventory.CountItem(item.VNum) > 0)
        {
            return false;
        }

        inventory.DeleteFromTypeAndSlot(NoscorePocketType.Wear, EquipmentType.Amulet);
        return true;
    }

    // 主要格堆疊經丟棄／刪除／出售／交易／倉庫／市集變動後呼叫：歸零時自動卸除護符格，未歸零則同步 Card 62 剩餘堆疊數。
    public static async Task SyncStackableAmuletAsync(this PlayerComponentBundle player, short? affectedVNum = null)
    {
        var worn = player.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear);
        if (worn?.ItemInstance?.Item is not { } item || !item.IsStackableMainAmulet())
        {
            return;
        }

        if (affectedVNum.HasValue && affectedVNum.Value != item.VNum)
        {
            return;
        }

        if (player.InventoryService.CountItem(item.VNum) <= 0)
        {
            player.InventoryService.DeleteFromTypeAndSlot(NoscorePocketType.Wear, EquipmentType.Amulet);
            if (player.MapInstance != null)
            {
                await player.MapInstance.SendPacketAsync(player.GenerateEq());
            }

            await player.SendPacketAsync(player.GenerateEquipment());
            await player.SendPacketAsync(player.GenerateEmptyAmuletBuff());
            return;
        }

        await player.SendPacketAsync(player.GenerateAmuletBuff());
    }
}
