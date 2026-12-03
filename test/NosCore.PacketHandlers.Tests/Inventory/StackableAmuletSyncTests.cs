//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NosCore.Data.Enumerations;
using NosCore.Data.Enumerations.Items;
using NosCore.GameObject.Services.EquipmentService;
using NosCore.GameObject.Services.InventoryService;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.GameObject.Services.ItemInfoService;
using NosCore.PacketHandlers.Inventory;
using NosCore.Packets.ClientPackets.Inventory;
using NosCore.Packets.ClientPackets.Player;
using NosCore.Packets.Enumerations;
using NosCore.Packets.ServerPackets.Battle;
using NosCore.Packets.ServerPackets.Inventory;
using NosCore.Tests.Shared.BDD;

namespace NosCore.PacketHandlers.Tests.Inventory;

[TestClass]
public class StackableAmuletSyncTests : SpecBase
{
    private BiPacketHandler _biHandler;
    private PutPacketHandler _putHandler;
    private EquipmentInfoPacketHandler _eqInfoHandler;

    [TestInitialize]
    public override async Task SetupAsync()
    {
        await base.SetupAsync();
        World.Inject<IItemInfoService>(World.Create<ItemInfoService>());
        _biHandler = World.Create<BiPacketHandler>();
        _putHandler = World.Create<PutPacketHandler>();
        _eqInfoHandler = World.Create<EquipmentInfoPacketHandler>();
    }

    [TestMethod]
    public async Task DeletingLastMainStackAutoUnequipsWearSlot()
    {
        var item = CreateMainAmulet(4261, ItemEffectType.LegendaryAwakeningAmulet);
        PlaceMainStack(item, slot: 0, amount: 5);
        ActivateProxy(item);

        await _biHandler.ExecuteAsync(new BiPacket
        {
            PocketType = PocketType.Main,
            Slot = 0,
            Option = RequestDeletionType.Confirmed,
        }, Session);

        Assert.AreEqual(0, Session.Character.InventoryService.CountItem(4261));
        Assert.IsNull(Session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear));
        var buff = Session.LastPackets.OfType<BfPacket>().LastOrDefault();
        Assert.IsNotNull(buff?.Buff);
        Assert.AreEqual((short)62, buff.Buff.BuffId);
        Assert.AreEqual(0, buff.Buff.ChargeValue);
    }

    [TestMethod]
    public async Task DeletingOneOfTwoMainStacksKeepsWearActiveAndUpdatesBuffCount()
    {
        var item = CreateMainAmulet(4261, ItemEffectType.LegendaryAwakeningAmulet);
        PlaceMainStack(item, slot: 0, amount: 5);
        PlaceMainStack(item, slot: 1, amount: 8);
        ActivateProxy(item);

        await _biHandler.ExecuteAsync(new BiPacket
        {
            PocketType = PocketType.Main,
            Slot = 0,
            Option = RequestDeletionType.Confirmed,
        }, Session);

        Assert.AreEqual(8, Session.Character.InventoryService.CountItem(4261));
        Assert.IsNotNull(Session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear));
        var buff = Session.LastPackets.OfType<BfPacket>().LastOrDefault();
        Assert.IsNotNull(buff?.Buff);
        Assert.AreEqual((short)62, buff.Buff.BuffId);
        Assert.AreEqual(24, buff.Buff.ChargeValue);
    }

    [TestMethod]
    public async Task DeletingLastMainStackKeepsWearActiveWhenOpenedAmuletStillHasDurability()
    {
        var item = CreateMainAmulet(4261, ItemEffectType.LegendaryAwakeningAmulet);
        PlaceMainStack(item, slot: 0, amount: 2);
        ActivateProxy(item, durabilityPoint: 2);

        await _biHandler.ExecuteAsync(new BiPacket
        {
            PocketType = PocketType.Main,
            Slot = 0,
            Option = RequestDeletionType.Confirmed,
        }, Session);

        Assert.AreEqual(0, Session.Character.InventoryService.CountItem(4261));
        Assert.IsNotNull(Session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear));
        var buff = Session.LastPackets.OfType<BfPacket>().LastOrDefault();
        Assert.IsNotNull(buff?.Buff);
        Assert.AreEqual((short)62, buff.Buff.BuffId);
        Assert.AreEqual(2, buff.Buff.ChargeValue);
    }

    [TestMethod]
    public async Task DroppingLastMainStackAutoUnequipsWearSlot()
    {
        var item = CreateMainAmulet(4261, ItemEffectType.LegendaryAwakeningAmulet);
        PlaceMainStack(item, slot: 0, amount: 3);
        ActivateProxy(item);

        await _putHandler.ExecuteAsync(new PutPacket
        {
            PocketType = PocketType.Main,
            Slot = 0,
            Amount = 3,
        }, Session);

        Assert.AreEqual(0, Session.Character.InventoryService.CountItem(4261));
        Assert.IsNull(Session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear));
    }

    [TestMethod]
    public async Task EquipmentInfoForWornStackableAmuletReportsTotalRemainingUses()
    {
        var item = CreateMainAmulet(4261, ItemEffectType.LegendaryAwakeningAmulet);
        PlaceMainStack(item, slot: 0, amount: 17);
        ActivateProxy(item, durabilityPoint: 2);

        await _eqInfoHandler.ExecuteAsync(new EquipmentInfoPacket
        {
            Type = EquipmentInfoType.Worn,
            Slot = (short)EquipmentType.Amulet,
        }, Session);

        var info = Session.LastPackets.OfType<EInfoAmuletPacket>().LastOrDefault();
        Assert.IsNotNull(info);
        Assert.AreEqual((short)4261, info.ItemVNum);
        Assert.AreEqual((byte)100, info.Unknown);
        Assert.AreEqual(53L, info.RemainingTime);
    }

    [TestMethod]
    public void PruneOrphanedStackableAmuletRemovesUnbackedWearProxy()
    {
        var item = CreateMainAmulet(4262, ItemEffectType.RandomHeroic);
        ActivateProxy(item);

        Assert.IsTrue(Session.Character.InventoryService.PruneOrphanedStackableAmulet());
        Assert.IsNull(Session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear));
    }

    [TestMethod]
    public void PruneOrphanedStackableAmuletKeepsOpenedProxyWithRemainingUses()
    {
        var item = CreateMainAmulet(4261, ItemEffectType.LegendaryAwakeningAmulet);
        ActivateProxy(item, durabilityPoint: 2);

        Assert.IsFalse(Session.Character.InventoryService.PruneOrphanedStackableAmulet());
        Assert.IsNotNull(Session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear));
    }

    private static Item CreateMainAmulet(short vnum, ItemEffectType effect) => new()
    {
        VNum = vnum,
        Type = NoscorePocketType.Main,
        ItemType = ItemType.Main,
        ItemSubType = 0,
        EquipmentSlot = EquipmentType.Amulet,
        Effect = effect,
        EffectValue = 3,
        IsDroppable = true,
        IsSoldable = true,
        IsTradable = true,
    };

    private void PlaceMainStack(Item item, short slot, short amount)
    {
        var stack = InventoryItemInstance.Create(new ItemInstance(item) { Amount = amount }, Session.Character.CharacterId);
        stack.Type = NoscorePocketType.Main;
        stack.Slot = slot;
        Session.Character.InventoryService[stack.ItemInstanceId] = stack;
    }

    private void ActivateProxy(Item item, int durabilityPoint = 0)
    {
        var proxy = item.CreateStackableAmuletProxy(Session.Character.CharacterId);
        proxy.ItemInstance.DurabilityPoint = durabilityPoint;
        Session.Character.InventoryService.AddItemToPocket(proxy, NoscorePocketType.Wear, (short)EquipmentType.Amulet);
    }
}
