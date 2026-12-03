//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using System.Threading.Tasks;
using JetBrains.Annotations;
using Microsoft.Extensions.Options;
using NodaTime;
using NosCore.Core.Configuration;
using NosCore.Data.Enumerations;
using NosCore.Data.Enumerations.Items;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Messaging.Events;
using NosCore.GameObject.Messaging;
using NosCore.GameObject.Services.EquipmentService;
using NosCore.GameObject.Services.InventoryService;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.GameObject.Services.SpecialistCardService;
using NosCore.Networking;
using NosCore.Packets.Enumerations;
using NosCore.Packets.ServerPackets.Chats;
using NosCore.Packets.ServerPackets.UI;
using NosCore.Shared.Enumerations;

namespace NosCore.GameObject.Messaging.Handlers.UseItem
{
    [UsedImplicitly]
    public sealed class WearHandler(
        IClock clock,
        IOptions<WorldConfiguration> worldConfiguration,
        Services.BattleService.IVitalityService vitalityService,
        Services.BattleService.IBattleStatsProvider battleStatsProvider,
        IGameEventDispatcher gameEvents)
    {
        [UsedImplicitly]
        public async Task Handle(ItemUsedEvent evt)
        {
            var item = evt.InventoryItem.ItemInstance.Item;
            var itemType = item.ItemType;
            var isStackableAmulet = item.IsStackableMainAmulet()
                && evt.InventoryItem.Type == NoscorePocketType.Main;
            if (!isStackableAmulet
                && itemType != ItemType.Weapon
                && itemType != ItemType.Jewelery
                && itemType != ItemType.Armor
                && itemType != ItemType.Fashion
                && itemType != ItemType.Specialist)
            {
                return;
            }

            var session = evt.ClientSession;
            var itemInstance = evt.InventoryItem;
            var packet = evt.Packet;

            if (itemInstance.ItemInstance.BoundCharacterId == null && packet.Mode == 0 && itemInstance.ItemInstance.Item.RequireBinding)
            {
                await session.SendPacketAsync(new QnaiPacket
                {
                    YesPacket = session.Character.GenerateUseItem(
                        itemInstance.Type.ToPocketType(),
                        itemInstance.Slot, 1, (byte)(packet.Parameter ?? 0)),
                    Question = Game18NConstString.CannotTradeAskWearing
                });
                return;
            }

            if (itemInstance.ItemInstance.Item.LevelMinimum > (itemInstance.ItemInstance.Item.IsHeroic
                    ? session.Character.HeroLevel : session.Character.Level)
                || !itemInstance.ItemInstance.Item.FitsGender(session.Character.Gender)
                || !itemInstance.ItemInstance.Item.FitsClass(session.Character.Class)
                || (itemInstance.ItemInstance.Item.ReputationMinimum > 0 &&
                    session.Character.ReputIconValue < itemInstance.ItemInstance.Item.ReputationMinimum))
            {
                await session.SendPacketAsync(new SayiPacket
                {
                    VisualType = VisualType.Player,
                    VisualId = session.Character.CharacterId,
                    Type = SayColorType.Yellow,
                    Message = Game18NConstString.CanNotWearThat
                });
                return;
            }

            if (session.Character.UseSp && itemInstance.ItemInstance.Item.EquipmentSlot == EquipmentType.Fairy)
            {
                var sp = session.Character.InventoryService.LoadBySlotAndType(
                    EquipmentType.Sp, NoscorePocketType.Wear);

                if (sp != null && sp.ItemInstance.Item.Element != 0
                    && itemInstance.ItemInstance.Item.Element != sp.ItemInstance.Item.Element
                    && itemInstance.ItemInstance.Item.Element != sp.ItemInstance.Item.SecondaryElement)
                {
                    await session.SendPacketAsync(new MsgiPacket
                    {
                        Type = MessageType.Default,
                        Message = Game18NConstString.SpecialistAndFairyDifferentElement
                    });
                    return;
                }
            }

            if (itemInstance.ItemInstance.Item.EquipmentSlot == EquipmentType.Sp)
            {
                var timeSpanSinceLastSpUsage = clock.GetCurrentInstant().Minus(session.Character.LastSp).TotalSeconds;
                var sp = session.Character.InventoryService.LoadBySlotAndType(
                    EquipmentType.Sp, NoscorePocketType.Wear);
                if (timeSpanSinceLastSpUsage < session.Character.SpCooldown && sp != null)
                {
                    await session.SendPacketAsync(new MsgiPacket
                    {
                        Type = MessageType.Default,
                        Message = Game18NConstString.CantTrasformWithSideEffect,
                        ArgumentType = 4,
                        Game18NArguments = { session.Character.SpCooldown - (int)Math.Round(timeSpanSinceLastSpUsage) }
                    });
                    return;
                }

                if (session.Character.UseSp)
                {
                    await session.SendPacketAsync(new SayiPacket
                    {
                        VisualType = VisualType.Player,
                        VisualId = session.Character.CharacterId,
                        Type = SayColorType.Yellow,
                        Message = Game18NConstString.SpecialistCardsCannotBeTradedWhileTransformed
                    });
                    return;
                }

                if (itemInstance.ItemInstance.Rare == -2)
                {
                    await session.SendPacketAsync(new MsgiPacket
                    {
                        Type = MessageType.Default,
                        Message = Game18NConstString.CantUseBecauseSoulDestroyed
                    });
                    return;
                }
            }

            // The class gate is the combined check above, which sends CanNotWearThat; this one
            // is the job level and was answering with the class message.
            if (session.Character.JobLevel < itemInstance.ItemInstance.Item.LevelJobMinimum)
            {
                await session.SendPacketAsync(new MsgiPacket
                {
                    Type = MessageType.Default,
                    Message = Game18NConstString.CanNotBeWornLowJobLevel
                });
                return;
            }

            if (isStackableAmulet)
            {
                await ActivateStackableAmuletAsync(session, item);
                return;
            }

            if (itemInstance.ItemInstance.Item.EquipmentSlot == EquipmentType.Amulet
                && session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear)
                    ?.ItemInstance?.Item.IsStackableMainAmulet() == true)
            {
                // 穿上一般裝備護符覆蓋主要格護符啟用狀態時，必須先清除代理，避免 swap 把代理換回裝備欄造成刷裝。
                session.Character.InventoryService.DeleteFromTypeAndSlot(NoscorePocketType.Wear, EquipmentType.Amulet);
            }

            session.Character.InventoryService.MoveInPocket(packet.Slot, packet.Type.ToNoscorePocketType(),
                NoscorePocketType.Wear, (short)itemInstance.ItemInstance.Item.EquipmentSlot, true);
            var newItem = session.Character.InventoryService
                .LoadBySlotAndType(packet.Slot, packet.Type.ToNoscorePocketType());

            await gameEvents.RaiseAsync(new MovementConditionChangedEvent(session.Character));
            var fairy = session.Character.InventoryService
                .LoadBySlotAndType(EquipmentType.Fairy, NoscorePocketType.Wear)?.ItemInstance as WearableInstance;
            if (itemInstance.ItemInstance.Item.EquipmentSlot == EquipmentType.Fairy)
            {
                await session.Character.MapInstance.SendPacketAsync(session.Character.GeneratePairy(fairy));
            }
            else
            {
                await session.SendPacketAsync(session.Character.GeneratePairy(fairy));
            }

            await vitalityService.RefreshAndNotifyAsync(session.Character);
            await session.SendPacketAsync(session.Character.GenerateSc(battleStatsProvider));
            await gameEvents.RaiseAsync(new MovementConditionChangedEvent(session.Character));
            await session.SendPacketAsync(session.Character.GenerateEquipment());
            await session.SendPacketAsync(newItem.GeneratePocketChange(packet.Type, packet.Slot));
            if (itemInstance.ItemInstance.Item.EquipmentSlot == EquipmentType.MiniPet)
            {
                await session.Character.MapInstance.SendPacketAsync(session.Character.GenerateMinipet());
            }

            await session.Character.MapInstance.SendPacketAsync(session.Character.GenerateEq());

            if (itemInstance.ItemInstance.Item.EquipmentSlot == EquipmentType.Sp)
            {
                await session.SendPacketAsync(session.Character.GenerateSpPoint(worldConfiguration));
            }

            if (itemInstance.ItemInstance.Item.EquipmentSlot == EquipmentType.Amulet)
            {
                await session.SendPacketAsync(session.Character.GenerateEff(39));
            }

            itemInstance.ItemInstance.BoundCharacterId = session.Character.CharacterId;

            if (itemInstance.ItemInstance.Item.ItemValidTime > 0 && itemInstance.ItemInstance.BoundCharacterId != null)
            {
                itemInstance.ItemInstance.ItemDeleteTime =
                    clock.GetCurrentInstant().Plus(Duration.FromSeconds(itemInstance.ItemInstance.Item.ItemValidTime));
            }

            if (itemInstance.ItemInstance.Item.EquipmentSlot == EquipmentType.Amulet)
            {
                // 穿上護符後同步 Card 62 狀態圖示（顯示剩餘次數或剩餘時間）。
                await session.SendPacketAsync(session.Character.GenerateAmuletBuff(clock));
            }

            await gameEvents.RaiseAsync(new ItemWornEvent(session.Character, itemInstance.ItemInstance.ItemVNum));
        }

        // 啟用主要格可疊加護符（4261／4262）：本體留在主要格保留數量顯示，只在護符格放一個啟用代理。
        private async Task ActivateStackableAmuletAsync(Networking.ClientSession.ClientSession session, Item item)
        {
            var inventory = session.Character.InventoryService;
            var existing = inventory.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear);
            if (existing?.ItemInstance?.ItemVNum == item.VNum)
            {
                await session.SendPacketAsync(session.Character.GenerateEquipment());
                await session.SendPacketAsync(session.Character.GenerateEff(39));
                await session.SendPacketAsync(session.Character.GenerateAmuletBuff(clock));
                return;
            }

            if (existing != null)
            {
                if (existing.ItemInstance.Item.IsStackableMainAmulet())
                {
                    inventory.DeleteFromTypeAndSlot(NoscorePocketType.Wear, EquipmentType.Amulet);
                }
                else
                {
                    var returned = inventory.MoveInPocket((short)EquipmentType.Amulet,
                        NoscorePocketType.Wear, NoscorePocketType.Equipment);
                    if (returned == null)
                    {
                        await session.SendPacketAsync(new MsgiPacket
                        {
                            Type = MessageType.Default,
                            Message = Game18NConstString.NotEnoughSpace
                        });
                        return;
                    }

                    await session.SendPacketAsync(returned.GeneratePocketChange(returned.Type.ToPocketType(), returned.Slot));
                }
            }

            inventory.AddItemToPocket(item.CreateStackableAmuletProxy(session.Character.CharacterId),
                NoscorePocketType.Wear, (short)EquipmentType.Amulet);

            await gameEvents.RaiseAsync(new MovementConditionChangedEvent(session.Character));
            var fairy = inventory.LoadBySlotAndType(EquipmentType.Fairy, NoscorePocketType.Wear)?.ItemInstance as WearableInstance;
            await session.SendPacketAsync(session.Character.GeneratePairy(fairy));
            await vitalityService.RefreshAndNotifyAsync(session.Character);
            await session.SendPacketAsync(session.Character.GenerateSc(battleStatsProvider));
            await gameEvents.RaiseAsync(new MovementConditionChangedEvent(session.Character));
            await session.SendPacketAsync(session.Character.GenerateEquipment());
            await session.Character.MapInstance.SendPacketAsync(session.Character.GenerateEq());
            await session.SendPacketAsync(session.Character.GenerateEff(39));
            await session.SendPacketAsync(session.Character.GenerateAmuletBuff(clock));
            await gameEvents.RaiseAsync(new ItemWornEvent(session.Character, item.VNum));
        }
    }
}
