//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.Data.Dto;
using NosCore.Data.Enumerations;
using NosCore.GameObject.Services.InventoryService;
using NosCore.Packets.Enumerations;
using NosCore.Packets.ServerPackets.Battle;
using NosCore.Packets.ServerPackets.Quicklist;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NosCore.GameObject.Ecs.Extensions;

// Each specialist form keeps its own quicklist, keyed by the morph worn when the entry was set.
public static class QuicklistExtensions
{
    public static QsetClientPacket SetQuicklistEntry(this PlayerComponentBundle player, QSetType type,
        short quickListIndex, short slot, short iconType, short iconVNum)
    {
        var morph = player.QuicklistMorph();
        player.QuicklistEntries.RemoveAll(
            n => (n.QuickListIndex == quickListIndex) && (n.Slot == slot) && (n.Morph == morph));
        player.QuicklistEntries.Add(new QuicklistEntryDto
        {
            Id = Guid.NewGuid(),
            CharacterId = player.CharacterId,
            Type = (short)type,
            QuickListIndex = quickListIndex,
            Slot = slot,
            IconType = iconType,
            IconVNum = iconVNum,
            Morph = morph
        });
        return GenerateQset(quickListIndex, slot, type, iconType, iconVNum);
    }

    // Swaps with whatever occupies the destination, or empties the origin when nothing does.
    public static IReadOnlyList<QsetClientPacket> MoveQuicklistEntry(this PlayerComponentBundle player,
        short fromIndex, short fromSlot, short toIndex, short toSlot)
    {
        var morph = player.QuicklistMorph();
        var qlFrom = player.QuicklistEntries.Find(n =>
            (n.QuickListIndex == fromIndex) && (n.Slot == fromSlot) && (n.Morph == morph));
        if (qlFrom == null)
        {
            return [];
        }

        var qlTo = player.QuicklistEntries.Find(n =>
            (n.QuickListIndex == toIndex) && (n.Slot == toSlot) && (n.Morph == morph));

        qlFrom.QuickListIndex = toIndex;
        qlFrom.Slot = toSlot;
        var moved = GenerateQset(qlFrom);

        if (qlTo == null)
        {
            return [moved, GenerateReset(fromIndex, fromSlot)];
        }

        qlTo.QuickListIndex = fromIndex;
        qlTo.Slot = fromSlot;
        return [moved, GenerateQset(qlTo)];
    }

    public static QsetClientPacket RemoveQuicklistEntry(this PlayerComponentBundle player, short quickListIndex,
        short slot)
    {
        var morph = player.QuicklistMorph();
        player.QuicklistEntries.RemoveAll(
            n => (n.QuickListIndex == quickListIndex) && (n.Slot == slot) && (n.Morph == morph));
        return GenerateReset(quickListIndex, slot);
    }

    // 暫時將快捷列上原技能 CastId 的圖示改顯示為後續技能 CastId，不改動資料庫／記憶體內儲存的設定，
    // 讓後續機會結束時重送快捷列即可自動復原。
    public static IReadOnlyList<QsetClientPacket> ShowSkillIconsAs(this PlayerComponentBundle player, short castId,
        short shownCastId)
    {
        var morph = player.QuicklistMorph();
        return player.QuicklistEntries
            .Where(n => (n.Morph == morph) && (n.IconType == SkillIcon) && (n.IconVNum == castId))
            .Select(n => GenerateQset(n.QuickListIndex, n.Slot, (QSetType)n.Type, n.IconType, shownCastId))
            .ToList();
    }

    private const short SkillIcon = 1;

    // 後續技能機會結束：送出 ms_c 0 關閉暫時欄並重送快捷列還原原圖示。
    public static async Task SendFollowUpWithdrawnAsync(this PlayerComponentBundle player)
    {
        await player.SendPacketAsync(new MscPacket());
        await player.SendPacketsAsync(player.GenerateQuicklist());
    }

    // A skin changes the look, not the specialist, so the worn card's own morph keys its quicklist.
    private static short QuicklistMorph(this PlayerComponentBundle player) =>
        !player.UseSp ? (short)0
        : player.InventoryService.LoadBySlotAndType(EquipmentType.Sp, NoscorePocketType.Wear)?.ItemInstance.Item.Morph
          ?? player.Morph;

    private static QsetClientPacket GenerateQset(QuicklistEntryDto entry) =>
        GenerateQset(entry.QuickListIndex, entry.Slot, (QSetType)entry.Type, entry.IconType, entry.IconVNum);

    private static QsetClientPacket GenerateReset(short quickListIndex, short slot) =>
        GenerateQset(quickListIndex, slot, QSetType.Reset, 7, -1);

    private static QsetClientPacket GenerateQset(short quickListIndex, short slot, QSetType type, short data1,
        short data2) => new()
    {
        OriginQuickList = quickListIndex,
        OriginQuickListSlot = slot,
        Data = new QsetClientSubPacket
        {
            Type = type,
            OriginQuickList = data1,
            OriginQuickListSlot = data2,
            Data = 0
        }
    };

    public static IEnumerable<QSlotPacket> GenerateQuicklist(this PlayerComponentBundle characterEntity)
    {
        var morph = characterEntity.QuicklistMorph();
        var pktQs = new QSlotPacket[2];
        for (var i = 0; i < pktQs.Length; i++)
        {
            var subpacket = new List<QsetClientSubPacket?>();
            for (var j = 0; j < 30; j++)
            {
                var qi = characterEntity.QuicklistEntries.FirstOrDefault(n =>
                    (n.QuickListIndex == i) && (n.Slot == j) && (n.Morph == morph));

                subpacket.Add(qi == null
                    ? new QsetClientSubPacket { Type = QSetType.Reset, OriginQuickList = -1, OriginQuickListSlot = -1 }
                    : new QsetClientSubPacket
                    {
                        Type = (QSetType)qi.Type,
                        OriginQuickList = qi.IconType,
                        OriginQuickListSlot = qi.IconVNum
                    });
            }

            pktQs[i] = new QSlotPacket
            {
                Slot = i,
                Data = subpacket
            };
        }

        return pktQs;
    }
}
