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
using NosCore.Data.Dto;
using NosCore.Data.Enumerations;
using NosCore.Data.Enumerations.Items;
using NosCore.Packets.Enumerations;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.GameObject.Services.InventoryService;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.GameObject.Services.OptionLockService;
using NosCore.GameObject.Services.ShellOptionService;
using NosCore.Tests.Shared;

namespace NosCore.GameObject.Tests.Services.OptionLockService
{
    [TestClass]
    public class OptionLockServiceTests
    {
        private TestWorld World;
        private ClientSession _session;
        private Mock<IShellOptionService> _options;
        private Mock<NosCore.Dao.Interfaces.IDao<IItemInstanceDto?, Guid>> _items;
        private NosCore.GameObject.Services.OptionLockService.OptionLockService _service;
        private WearableInstance _weapon;
        private List<EquipmentOptionDto> _weaponOptions;

        [TestInitialize]
        public async Task SetupAsync()
        {
            World = await TestWorld.CreateAsync();
            _session = await World.CreateSessionAsync();
            _options = new Mock<IShellOptionService>();
            _items = new Mock<NosCore.Dao.Interfaces.IDao<IItemInstanceDto?, Guid>>();
            _items.Setup(d => d.TryInsertOrUpdateAsync(It.IsAny<IItemInstanceDto?>()))
                .ReturnsAsync((IItemInstanceDto? item) => item);
            _weaponOptions = [];
            _service = new NosCore.GameObject.Services.OptionLockService.OptionLockService(_options.Object, _items.Object);
            PlaceWeapon();
            _options.Setup(s => s.Load(_weapon.Id)).Returns(() => _weaponOptions);
        }

        [TestMethod]
        public async Task LockingOneOptionSpendsTheScrollAndStoresTheIndex()
        {
            GiveOptions(2);
            PlaceScroll(18000, ItemEffectType.OptionLockScroll);

            var result = await _service.LockAsync(_session.Character, _weapon, 2);

            Assert.IsTrue(result.Ok);
            Assert.AreEqual((byte)2, _weapon.RerollTargetSlot);
            Assert.AreEqual(0, _session.Character.InventoryService.CountItem(18000));
        }

        [TestMethod]
        public async Task AFailedLockKeepsTheScroll()
        {
            GiveOptions(1);
            PlaceScroll(18000, ItemEffectType.OptionLockScroll);

            var result = await _service.LockAsync(_session.Character, _weapon, 1);

            Assert.IsFalse(result.Ok);
            Assert.IsNull(_weapon.RerollTargetSlot);
            Assert.AreEqual(1, _session.Character.InventoryService.CountItem(18000));
        }

        [TestMethod]
        public async Task UnlockingClearsTheLockAndSpendsTheScroll()
        {
            GiveOptions(2);
            _weapon.RerollTargetSlot = 1;
            PlaceScroll(18001, ItemEffectType.OptionUnlockScroll);

            var result = await _service.UnlockAsync(_session.Character, _weapon);

            Assert.IsTrue(result.Ok);
            Assert.IsNull(_weapon.RerollTargetSlot);
            Assert.AreEqual(0, _session.Character.InventoryService.CountItem(18001));
        }

        [TestMethod]
        public async Task UnlockingAnUnlockedItemKeepsTheScroll()
        {
            GiveOptions(2);
            PlaceScroll(18001, ItemEffectType.OptionUnlockScroll);

            var result = await _service.UnlockAsync(_session.Character, _weapon);

            Assert.IsFalse(result.Ok);
            Assert.AreEqual(1, _session.Character.InventoryService.CountItem(18001));
        }

        private void PlaceWeapon()
        {
            _weapon = new WearableInstance(new Item
            {
                VNum = 1, Type = NoscorePocketType.Equipment, ItemType = ItemType.Weapon,
                EquipmentSlot = EquipmentType.MainWeapon,
            }, new Mock<ILogger<WearableInstance>>().Object, World.LogLanguageLocalizer)
            {
                Amount = 1,
            };
            var instance = InventoryItemInstance.Create(_weapon, _session.Character.CharacterId);
            instance.Slot = 0;
            instance.Type = NoscorePocketType.Equipment;
            _session.Character.InventoryService[instance.ItemInstanceId] = instance;
        }

        private void GiveOptions(int count)
        {
            _weaponOptions = Enumerable.Range(1, count).Select(i => new EquipmentOptionDto
            {
                Id = Guid.NewGuid(),
                WearableInstanceId = _weapon.Id,
                Level = (byte)i,
                Type = (byte)i,
                Value = 10,
            }).ToList();
        }

        private void PlaceScroll(short vnum, ItemEffectType effect)
        {
            var scroll = new ItemInstance(new Item
            {
                VNum = vnum, Type = NoscorePocketType.Main, ItemType = ItemType.Main, Effect = effect,
            })
            {
                Amount = 1,
            };
            var instance = InventoryItemInstance.Create(scroll, _session.Character.CharacterId);
            instance.Slot = 1;
            instance.Type = NoscorePocketType.Main;
            _session.Character.InventoryService[instance.ItemInstanceId] = instance;
        }
    }
}
