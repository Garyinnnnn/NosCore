//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Linq;
using System.Threading.Tasks;
using NosCore.Data.Enumerations;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Infastructure;
using NosCore.GameObject.Services.BroadcastService;
using NosCore.GameObject.Services.EquipmentService;
using NosCore.GameObject.Services.FamilyService;
using NosCore.GameObject.Services.WarehouseService;
using NosCore.Data.Enumerations.Miniland;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.GameObject.Services.ItemGenerationService;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.GameObject.Services.ItemInfoService;
using NosCore.GameObject.Services.OptionLockService;
using NosCore.Packets.ClientPackets.Player;
using NosCore.Packets.Enumerations;
using NosCore.Data.Enumerations.Character;

namespace NosCore.PacketHandlers.Inventory
{
    public class EquipmentInfoPacketHandler(IItemInfoService itemInfoService, IItemCatalog itemCatalog,
            IItemGenerationService itemProvider, ISessionRegistry sessionRegistry,
            IPersonalWarehouseService personalWarehouse, IFamilyWarehouseService familyWarehouse,
            IEquipmentStatsService equipmentStatsService, IOptionLockDialogService optionLockDialog,
            IOptionLockOverlayService optionLockOverlay)
        : PacketHandler<EquipmentInfoPacket>, IWorldPacketHandler
    {
        public override async Task ExecuteAsync(EquipmentInfoPacket packet, ClientSession clientSession)
        {
            var (item, ownedByCharacter) = await FindAsync(packet, clientSession);
            if (item == null)
            {
                return;
            }

            if (ownedByCharacter && clientSession.PendingOptionScroll != 0 && item is WearableInstance gear)
            {
                var unlock = clientSession.PendingOptionScroll == 2;
                clientSession.PendingOptionScroll = 0;
                clientSession.PendingOptionLockEquipmentId = gear.Id;
                if (clientSession.UiOverlayReady)
                {
                    await optionLockOverlay.OpenLockAsync(clientSession, gear);
                }
                else
                {
                    await optionLockDialog.OpenAsync(clientSession, gear, unlock);
                }
            }
            else if (ownedByCharacter && item is WearableInstance followed)
            {
                await optionLockOverlay.FollowGearAsync(clientSession, followed);
            }

            // 檢視自己的 SP 卡時帶入目前穿戴武器殼的 SL 加成，讓介面顯示 (+N)；交易／個人商店／樣品則不帶。
            var info = ownedByCharacter && item is SpecialistInstance
                ? itemInfoService.GenerateInfo(item, equipmentStatsService.ResolveShellBoost(clientSession.Character))
                : itemInfoService.GenerateInfo(item);
            if (ownedByCharacter && info is NosCore.Packets.ServerPackets.Inventory.EInfoAmuletPacket amuletInfo
                && item.Item.IsStackableMainAmulet())
            {
                // 護符格啟用狀態顯示主要格未啟封堆疊與啟用件剩餘次數的總剩餘可用次數。
                amuletInfo.RemainingTime = clientSession.Character.InventoryService.GetStackableAmuletRemainingUses(item);
            }
            if (info != null)
            {
                await clientSession.SendPacketAsync(info);
            }
        }

        private async Task<(IItemInstance? Item, bool OwnedByCharacter)> FindAsync(EquipmentInfoPacket packet, ClientSession clientSession)
        {
            var character = clientSession.Character;
            return packet.Type switch
            {
                EquipmentInfoType.Warehouse => (await personalWarehouse.GetItemAsync(clientSession, WarehouseType.Warehouse, packet.Slot), true),
                EquipmentInfoType.PartnerWarehouse => (await personalWarehouse.GetItemAsync(clientSession, WarehouseType.PetWarehouse, packet.Slot), false),
                EquipmentInfoType.FamilyWarehouse => (await familyWarehouse.GetItemAsync(clientSession, packet.Slot), false),
                EquipmentInfoType.Worn => (InPocket(NoscorePocketType.Wear, packet.Slot), true),
                EquipmentInfoType.Equipment => (InPocket(NoscorePocketType.Equipment, packet.Slot), true),
                EquipmentInfoType.Specialist => (InPocket(NoscorePocketType.Specialist, packet.Slot), true),
                EquipmentInfoType.Costume => (InPocket(NoscorePocketType.Costume, packet.Slot), true),
                // The slot is the partner's position counted from 1, the second field its equipment slot.
                EquipmentInfoType.PartnerEquipment => (character.Mates.Values
                        .FirstOrDefault(m => m.MateType == MateType.Partner && m.PetSlot == packet.Slot - 1)?
                        .EquipmentPocket() is { } pocket
                    ? InPocket(pocket, packet.MateSlot)
                    : null, false),
                // 港版裝備格右鍵送 eqinfo 2，後面的數字是物品編號。身上有同一件就用那一件，強化才對得上；沒有才當商店樣品。
                EquipmentInfoType.NpcShop => Owned(packet.Slot) is { } owned ? (owned, true) : (Blank(packet.Slot), false),
                // The slot is the cell of the partner's offer, in the order it was offered.
                EquipmentInfoType.Exchange => (character.Exchange is { } exchange && exchange.PartnerId == packet.ShopOwnerId
                    ? exchange.Partner.ExchangeItems.Keys.ElementAtOrDefault(packet.Slot)?.ItemInstance
                    : null, false),
                EquipmentInfoType.PersonalShop => (sessionRegistry.TryGetCharacter(
                        s => s.VisualId == packet.ShopOwnerId && s.MapInstanceId == character.MapInstanceId, out var owner)
                    ? owner.Shop?.ShopItems.Values.FirstOrDefault(i => i.Slot == packet.Slot)?.ItemInstance
                    : null, false),
                _ => (null, false)
            };

            IItemInstance? InPocket(NoscorePocketType pocket, short slot) =>
                character.InventoryService.LoadBySlotAndType(slot, pocket)?.ItemInstance;

            IItemInstance? Blank(short vnum) =>
                itemCatalog.GetItem(vnum) == null ? null : itemProvider.Create(vnum);

            // 穿在身上的優先，其次才是背包、專精卡和時裝。
            IItemInstance? Owned(short vnum)
            {
                IItemInstance? carried = null;
                foreach (var entry in character.InventoryService.Snapshot())
                {
                    if (entry.ItemInstance is not { ItemVNum: var owned } || owned != vnum)
                    {
                        continue;
                    }

                    if (entry.Type == NoscorePocketType.Wear)
                    {
                        return entry.ItemInstance;
                    }

                    if (carried == null && entry.Type is NoscorePocketType.Equipment or NoscorePocketType.Specialist or NoscorePocketType.Costume)
                    {
                        carried = entry.ItemInstance;
                    }
                }

                return carried;
            }
        }
    }
}
