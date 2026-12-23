//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.Data.Enumerations;
using NosCore.GameObject.Ecs.Interfaces;
using NosCore.GameObject.Services.InventoryService;
using NosCore.GameObject.Services.SkillService;
using NosCore.Packets.ServerPackets.Shop;
using NosCore.Shared.Enumerations;
using System.Collections.Generic;
using System.Linq;

namespace NosCore.GameObject.Services.ShopService;

public static class ShopPackets
{
    public static NInvPacket GenerateSkillNInv(this IAliveEntity aliveEntity, Shop shop, short tab,
        CharacterClassType viewerClass)
    {
        return new NInvPacket
        {
            VisualType = aliveEntity.VisualType,
            VisualId = aliveEntity.VisualId,
            Unknown = 0,
            ShopKind = (byte)tab,
            Skills = shop.ShopSkills
                .Where(s => s.Type == tab && (s.Skill.IsPassive() || s.Skill.Class == (byte)viewerClass))
                .OrderBy(s => s.Slot).Select(s => s.SkillVNum).ToList()
        };
    }

    public static NInvPacket GenerateNInv(this IAliveEntity aliveEntity, Shop shop, double percent, short typeshop,
        short? npcStock = null)
    {
        var list = shop.ShopItems.Values.Where(s => s.Type == typeshop).ToList();
        var shopItemList = new List<NInvItemSubPacket?>();
        if (aliveEntity.VisualType == VisualType.Npc)
        {
            // NPC 商店跨分頁共用唯一 Slot 編號（供 buy 封包定位），官方 n_inv 2 只送當前分頁項目、不補 -1 空槽。
            foreach (var item in list.OrderBy(s => s.Slot))
            {
                shopItemList.Add(CreateSubPacket(item, percent, npcStock));
            }
        }
        else
        {
            for (var i = 0; i < shop.Size; i++)
            {
                var item = list.Find(s => s.Slot == i);
                shopItemList.Add(item == null ? null : CreateSubPacket(item, percent));
            }
        }

        return new NInvPacket
        {
            VisualType = aliveEntity.VisualType,
            VisualId = aliveEntity.VisualId,
            ShopKind = (byte)(percent * 100),
            Unknown = 0,
            Items = shopItemList
        };
    }

    private static NInvItemSubPacket CreateSubPacket(ShopItem item, double percent, short? npcStock = null) => new()
    {
        Type = item.ItemInstance.Item.Type.ToPocketType(),
        Slot = item.Slot,
        Price = (int)(item.Price ?? (item.ItemInstance.Item.ReputPrice > 0
            ? item.ItemInstance.Item.ReputPrice : item.ItemInstance.Item.Price * percent)),
        // NPC 非裝備貨未設庫存時，把可買數量寫成世界堆疊上限，避免客戶端沿用舊的 999。
        RareAmount = item.ItemInstance.Item.Type == NoscorePocketType.Equipment
            ? item.ItemInstance.Rare
            : item.Amount ?? npcStock,
        UpgradeDesign = item.ItemInstance.Item.Type == NoscorePocketType.Equipment
            ? item.ItemInstance.Item.IsColored
                ? item.ItemInstance.Item.Color : item.ItemInstance.Upgrade : (short?)null,
        VNum = item.ItemInstance.Item.VNum
    };
}
