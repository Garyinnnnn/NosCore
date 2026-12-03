//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using NosCore.Algorithm.ShellService;
using NosCore.Data.Dto;
using NosCore.Data.Enumerations;
using NosCore.Data.Enumerations.Items;
using NosCore.Data.StaticEntities;
using NosCore.GameObject.Services.BattleService;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.GameObject.Services.ShellOptionService;
using NosCore.GameObject.Services.UpgradeService;
using NosCore.Shared.Enumerations;
using NosCore.Tests.Shared;

namespace NosCore.GameObject.Tests.Services.UpgradeService
{
    [TestClass]
    public class LegendaryAwakeningServiceTests
    {
        private TestWorld World;
        private Mock<IRandomProvider> _random;
        private Mock<IShellOptionService> _shellOptions;
        private Mock<NosCore.Dao.Interfaces.IDao<IItemInstanceDto?, Guid>> _itemInstances;
        private LegendaryAwakeningService _service;

        [TestInitialize]
        public async Task SetupAsync()
        {
            World = await TestWorld.CreateAsync();
            _random = new Mock<IRandomProvider>();
            _random.Setup(r => r.NextDouble()).Returns(0.0);
            _shellOptions = new Mock<IShellOptionService>();
            _itemInstances = new Mock<NosCore.Dao.Interfaces.IDao<IItemInstanceDto?, Guid>>();
            _itemInstances.Setup(d => d.TryInsertOrUpdateAsync(It.IsAny<IItemInstanceDto?>()))
                .ReturnsAsync((IItemInstanceDto? i) => i);
            _service = new LegendaryAwakeningService(new ShellService(), _shellOptions.Object, _itemInstances.Object, _random.Object);
        }

        private WearableInstance Gear(ItemType type) => new(
            new Item { VNum = 1, Type = NoscorePocketType.Equipment, ItemType = type, IsHeroic = true },
            new Mock<ILogger<WearableInstance>>().Object, World.LogLanguageLocalizer)
        {
            Id = Guid.NewGuid(),
        };

        [TestMethod]
        [DataRow(ItemType.Weapon)]
        [DataRow(ItemType.Armor)]
        public void EveryTableTypeExistsInTheShellOptionPools(ItemType type)
        {
            var shellService = new ShellService();
            var table = type == ItemType.Weapon ? LegendaryAwakeningOptions.Weapon : LegendaryAwakeningOptions.Armor;
            var known = Enumerable.Range(1, 12).SelectMany(level => type == ItemType.Weapon
                ? shellService.GetWeaponOptions((byte)level).Select(o => (byte)o.Type)
                : shellService.GetArmorOptions((byte)level).Select(o => (byte)o.Type)).ToHashSet();
            foreach (var entry in table)
            {
                Assert.IsTrue(known.Contains(entry.Type), $"殼屬性池沒有類型 {entry.Type}");
                Assert.IsTrue(entry.Minimum <= entry.Maximum);
            }
        }
        [TestMethod]
        [DataRow(ItemType.Weapon, 1)]
        [DataRow(ItemType.Weapon, 4)]
        [DataRow(ItemType.Weapon, 7)]
        [DataRow(ItemType.Weapon, 8)]
        [DataRow(ItemType.Armor, 1)]
        [DataRow(ItemType.Armor, 5)]
        [DataRow(ItemType.Armor, 8)]
        public void RolledOptionsFollowTheSlotTableAndTheWikiRanges(ItemType type, int rare)
        {
            _random.Setup(r => r.NextDouble()).Returns(0.99);
            var gear = Gear(type);
            var rolled = _service.Roll(gear, (sbyte)rare);
            var slots = new ShellService().GetSlots(ShellType.Pvp, (byte)Math.Min(rare, 7)).ToList();
            var table = type == ItemType.Weapon ? LegendaryAwakeningOptions.Weapon : LegendaryAwakeningOptions.Armor;

            Assert.AreEqual(slots.Count(s => s.Guaranteed), rolled.Count);
            Assert.AreEqual(rolled.Count, rolled.Select(o => o.Type).Distinct().Count());
            foreach (var option in rolled)
            {
                Assert.AreEqual(gear.Id, option.WearableInstanceId);
                var entry = table.Single(e => e.Type == option.Type && e.Level == option.Level);
                Assert.IsTrue(option.Value >= entry.Minimum && option.Value <= entry.Maximum);
            }
        }

        [TestMethod]
        public void TheHighestRollsReachTheMaximumValueAndSkipEveryRandomSlot()
        {
            _random.Setup(r => r.NextDouble()).Returns(0.99);
            var gear = Gear(ItemType.Weapon);
            var rolled = _service.Roll(gear, 7);
            Assert.AreEqual(new ShellService().GetSlots(ShellType.Pvp, 7).Count(s => s.Guaranteed), rolled.Count);
            foreach (var option in rolled)
            {
                var maximums = LegendaryAwakeningOptions.Weapon.Where(e => e.Level == option.Level).Select(e => e.Maximum);
                CollectionAssert.Contains(maximums.ToList(), option.Value);
            }
        }

        [TestMethod]
        public async Task ApplyReplacesTheOptionsAndRefreshesTheShellRarity()
        {
            var gear = Gear(ItemType.Armor);
            gear.EquipmentOptions = new List<EquipmentOptionDto>();
            await _service.ApplyAsync(gear, 8);

            // 裝備本體要先落庫，殼屬性（外鍵）才寫得進。
            _itemInstances.Verify(d => d.TryInsertOrUpdateAsync(gear), Times.Once);
            _shellOptions.Verify(s => s.ReplaceAsync(gear.Id, It.IsAny<IReadOnlyList<EquipmentOptionDto>>()), Times.Once);
            Assert.IsNull(gear.EquipmentOptions);
            Assert.AreEqual((byte)7, gear.ShellRarity);
        }

        [TestMethod]
        public void NonPositiveRareRollsNothing() => Assert.AreEqual(0, _service.Roll(Gear(ItemType.Armor), 0).Count);
    }
}
