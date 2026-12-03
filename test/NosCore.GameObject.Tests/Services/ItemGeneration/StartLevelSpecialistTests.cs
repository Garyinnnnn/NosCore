//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using Microsoft.VisualStudio.TestTools.UnitTesting;
using NosCore.Algorithm.SpExperienceService;
using NosCore.Data.Dto;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.Tests.Shared;
using System;
using System.Threading.Tasks;

namespace NosCore.GameObject.Tests.Services.ItemGeneration
{
    [TestClass]
    public class StartLevelSpecialistTests
    {
        private const short Card = 912;

        private TestWorld World;

        [TestInitialize]
        public async Task SetupAsync() => World = await TestWorld.CreateAsync();

        [TestMethod]
        public void NewCardsStartAtLevelOneByDefault()
        {
            var card = (SpecialistInstance)World.GenerateItemProvider().Create(Card, 1, 0, 5);
            Assert.AreEqual((byte)1, card.SpLevel);
        }

        [TestMethod]
        public void NewCardsStartAtTheConfiguredLevelWithoutTouchingUpgrade()
        {
            World.WorldConfiguration.Value.SpCardStartLevel = 99;
            var card = (SpecialistInstance)World.GenerateItemProvider().Create(Card, 1, 0, 5, 3);
            Assert.AreEqual((byte)99, card.SpLevel);
            Assert.AreEqual((byte)5, card.Upgrade);
            Assert.AreEqual((byte)3, card.Design);
            Assert.AreEqual((byte)0, card.SpStoneUpgrade);
        }

        [TestMethod]
        public void TheMaximumLevelStillHasAnExperienceBar()
        {
            Assert.IsTrue(new SpExperienceService().GetSpExperience(99, isSecondarySp: false) > 0);
        }

        [TestMethod]
        public void StoredLowLevelCardsAreRaisedWhenLoaded()
        {
            World.WorldConfiguration.Value.SpCardStartLevel = 99;
            var stored = new SpecialistInstanceDto
            {
                Id = Guid.NewGuid(), ItemVNum = Card, Amount = 1, SpLevel = 20, Xp = 500, Upgrade = 7, SpStoneUpgrade = 40
            };
            var loaded = (SpecialistInstance)World.GenerateItemProvider().Convert(stored);
            Assert.AreEqual((byte)99, loaded.SpLevel);
            Assert.AreEqual(0, loaded.Xp);
            Assert.AreEqual((byte)7, loaded.Upgrade);
            Assert.AreEqual((byte)40, loaded.SpStoneUpgrade);
        }
    }
}