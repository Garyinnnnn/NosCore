//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using Moq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NosCore.Data.Enumerations;
using NosCore.GameObject.Services.InventoryService;
using NosCore.PacketHandlers.Inventory;
using NosCore.Packets.ClientPackets.Inventory;
using NosCore.Packets.Enumerations;
using NosCore.Packets.ServerPackets.Inventory;
using NosCore.Packets.ServerPackets.UI;
using NosCore.Tests.Shared;
using NosCore.Tests.Shared.BDD;
using SpecLight;
using System.Linq;
using System.Threading.Tasks;

namespace NosCore.PacketHandlers.Tests.Inventory
{
    [TestClass]
    public class RemovePacketHandlerTests : SpecBase
    {
        private RemovePacketHandler RemovePacketHandler;

        [TestInitialize]
        public override async Task SetupAsync()
        {
            await base.SetupAsync();
            RemovePacketHandler = World.Create<RemovePacketHandler>();
        }

        [TestMethod]
        public async Task RemovingEquippedWeaponShouldMoveToEquipmentPocket()
        {
            await new Spec("Removing equipped weapon should move to equipment pocket")
                .Given(CharacterHasWeaponEquipped)
                .WhenAsync(RemovingMainWeapon)
                .Then(WeaponShouldBeInEquipmentPocket)
                .And(WeaponSlotShouldBeEmpty)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task RemovingNonExistentItemShouldDoNothing()
        {
            await new Spec("Removing non existent item should do nothing")
                .WhenAsync(RemovingMainWeapon)
                .Then(InventoryShouldBeEmpty)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task RemovingEquippedArmorShouldWork()
        {
            await new Spec("Removing equipped armor should work")
                .Given(CharacterHasArmorEquipped)
                .WhenAsync(RemovingArmor)
                .Then(ArmorShouldBeInEquipmentPocket)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task RemovingItemWithFullInventoryShouldShowNotEnoughSpaceMessage()
        {
            await new Spec("Removing item with full inventory should show not enough space message")
                .Given(CharacterHasWeaponEquipped)
                .And(EquipmentInventoryIsFull)
                .WhenAsync(RemovingMainWeapon)
                .Then(ShouldReceiveNotEnoughSpaceMessage)
                .And(WeaponShouldStillBeEquipped)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task RemovingEquippedItemShouldSendPocketChangePacket()
        {
            await new Spec("Removing equipped item should send pocket change packet")
                .Given(CharacterHasWeaponEquipped)
                .WhenAsync(RemovingMainWeapon)
                .Then(ShouldReceivePocketChangePacket)
                .ExecuteAsync();
        }

        private void CharacterHasWeaponEquipped()
        {
            var item = ItemProvider.Create(1, 1);
            Session.Character.InventoryService.AddItemToPocket(
                InventoryItemInstance.Create(item, Session.Character.CharacterId),
                NoscorePocketType.Wear, (short)EquipmentType.MainWeapon);
        }

        private void CharacterHasArmorEquipped()
        {
            var item = ItemProvider.Create(1, 1);
            Session.Character.InventoryService.AddItemToPocket(
                InventoryItemInstance.Create(item, Session.Character.CharacterId),
                NoscorePocketType.Wear, (short)EquipmentType.Armor);
        }

        private void EquipmentInventoryIsFull()
        {
            for (short i = 0; i < World.WorldConfiguration.Value.BackpackSize; i++)
            {
                var item = ItemProvider.Create(1, 1);
                Session.Character.InventoryService.AddItemToPocket(
                    InventoryItemInstance.Create(item, Session.Character.CharacterId),
                    NoscorePocketType.Equipment, i);
            }
        }

        private async Task RemovingMainWeapon()
        {
            await RemovePacketHandler.ExecuteAsync(new RemovePacket
            {
                InventorySlot = EquipmentType.MainWeapon
            }, Session);
        }

        private async Task RemovingArmor()
        {
            await RemovePacketHandler.ExecuteAsync(new RemovePacket
            {
                InventorySlot = EquipmentType.Armor
            }, Session);
        }

        private void WeaponShouldBeInEquipmentPocket()
        {
            var item = Session.Character.InventoryService.FirstOrDefault(i =>
                i.Value.Type == NoscorePocketType.Equipment);
            Assert.IsNotNull(item.Value);
            Assert.AreEqual(1, item.Value.ItemInstance.ItemVNum);
        }

        private void ArmorShouldBeInEquipmentPocket()
        {
            var item = Session.Character.InventoryService.FirstOrDefault(i =>
                i.Value.Type == NoscorePocketType.Equipment);
            Assert.IsNotNull(item.Value);
            Assert.AreEqual(1, item.Value.ItemInstance.ItemVNum);
        }

        private void WeaponSlotShouldBeEmpty()
        {
            var item = Session.Character.InventoryService.LoadBySlotAndType(
                (short)EquipmentType.MainWeapon, NoscorePocketType.Wear);
            Assert.IsNull(item);
        }

        private void WeaponShouldStillBeEquipped()
        {
            var item = Session.Character.InventoryService.LoadBySlotAndType(
                (short)EquipmentType.MainWeapon, NoscorePocketType.Wear);
            Assert.IsNotNull(item);
            Assert.AreEqual(1, item.ItemInstance.ItemVNum);
        }

        private void ShouldReceiveNotEnoughSpaceMessage()
        {
            var packet = GetLastPacket<MsgiPacket>();
            Assert.IsNotNull(packet);
            Assert.AreEqual(Game18NConstString.NotEnoughSpace, packet.Message);
        }

        private void ShouldReceivePocketChangePacket()
        {
            var packet = GetLastPacket<IvnPacket>();
            Assert.IsNotNull(packet);
        }

        [TestMethod]
        public async Task RemovingActiveStackableAmuletClearsWearSlotWithoutCopyingToEquipmentEvenWhenFull()
        {
            EquipmentInventoryIsFull();

            var amuletItem = new NosCore.GameObject.Services.ItemGenerationService.Item.Item
            {
                VNum = 4261,
                Type = NoscorePocketType.Main,
                ItemType = NosCore.Data.Enumerations.Items.ItemType.Main,
                ItemSubType = 0,
                EquipmentSlot = EquipmentType.Amulet,
                Effect = NosCore.Data.Enumerations.Items.ItemEffectType.LegendaryAwakeningAmulet,
                EffectValue = 3,
            };
            var mainStack = InventoryItemInstance.Create(
                new NosCore.GameObject.Services.ItemGenerationService.Item.ItemInstance(amuletItem) { Amount = 12 },
                Session.Character.CharacterId);
            mainStack.Type = NoscorePocketType.Main;
            mainStack.Slot = 0;
            Session.Character.InventoryService[mainStack.ItemInstanceId] = mainStack;

            var proxy = NosCore.GameObject.Services.EquipmentService.StackableAmuletExtensions
                .CreateStackableAmuletProxy(amuletItem, Session.Character.CharacterId);
            Session.Character.InventoryService.AddItemToPocket(proxy, NoscorePocketType.Wear, (short)EquipmentType.Amulet);

            await RemovePacketHandler.ExecuteAsync(new RemovePacket
            {
                InventorySlot = EquipmentType.Amulet
            }, Session);

            Assert.IsNull(Session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear));
            Assert.AreEqual(12, Session.Character.InventoryService.CountItem(4261));
            Assert.IsFalse(Session.LastPackets.OfType<MsgiPacket>().Any(m => m.Message == Game18NConstString.NotEnoughSpace));
            var buff = Session.LastPackets.OfType<NosCore.Packets.ServerPackets.Battle.BfPacket>().LastOrDefault();
            Assert.IsNotNull(buff?.Buff);
            Assert.AreEqual((short)62, buff.Buff.BuffId);
            Assert.AreEqual(0, buff.Buff.ChargeValue);
        }
    }
}
