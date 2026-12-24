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
using NosCore.Data.Enumerations;
using NosCore.Data.Enumerations.Items;
using NosCore.GameObject.Networking;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.GameObject.Services.InventoryService;
using NosCore.GameObject.Services.ItemGenerationService;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.Data.Dto;
using NosCore.GameObject.Services.ShellOptionService;
using NosCore.GameObject.Services.UpgradeService;
using NosCore.Packets.ClientPackets.Player;
using NosCore.Packets.Enumerations;
using NosCore.Packets.Interfaces;
using NosCore.Packets.ServerPackets.Shop;
using NosCore.Packets.ServerPackets.UI;
using NosCore.Tests.Shared;
using SpecLight;
using NosCore.GameObject.Services.BattleService;

namespace NosCore.GameObject.Tests.Services.UpgradeService
{
    [TestClass]
    public class RarifyOperationTests
    {
        private TestWorld World;
        private const short ArmorVNum = 1;
        private const short CellonVNum = 1014;
        private const short ScrollVNum = 1218;
        private const short RarityAmuletVNum = 259;
        private const short LegendaryAmuletVNum = 4261;

        private ClientSession _session;
        private Mock<IRandomProvider> _random;
        private Mock<ILegendaryAwakeningService> _legendary;
        private Mock<IShellOptionService> _shellOptions;
        private RarifyOperation _unprotected;
        private RarifyProtectedOperation _protected;
        private InventoryItemInstance _wearable;
        private IReadOnlyList<IPacket> _result;

        [TestInitialize]
        public async Task SetupAsync()
        {
            World = await TestWorld.CreateAsync();
            _session = await World.CreateSessionAsync();
            _random = World.Freeze<Mock<IRandomProvider>>();
            _legendary = World.Freeze<Mock<ILegendaryAwakeningService>>();
            _shellOptions = World.Freeze<Mock<IShellOptionService>>();
            _shellOptions.Setup(s => s.Load(It.IsAny<Guid>())).Returns([]);
            World.Inject(UpgradeMaterials.Catalog());
            _unprotected = World.Create<RarifyOperation>();
            _protected = World.Create<RarifyProtectedOperation>();
        }

        [TestMethod]
        public async Task LowRollLandsOnHighestRareAndIsCountedAsSuccess()
        {
            await new Spec("Roll inside the rare7 band rarifies up to 7")
                .Given(WearableAtRarity_, (sbyte)0)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.02)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)7)
                .And(CellonRemainingShouldBe_, (short)95)
                .And(GoldShouldBe_, 99_500L)
                .And(TheChatLineShouldCarryTheRarity_, 7L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task RollOutsideAllBandsDestroysTheItem()
        {
            await new Spec("Roll that matches no rare band destroys the wearable (unprotected)")
                .Given(WearableAtRarity_, (sbyte)5)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.50)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(SourceSlotShouldBeEmpty)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ProtectedScrollAbsorbsNoBandMatchAndKeepsOriginalRare()
        {
            await new Spec("Protected scroll absorbs a no-band-match roll; item kept at original rare")
                .Given(WearableAtRarity_, (sbyte)5)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.50)
                .WhenAsync(ProtectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)5)
                .And(WearableShouldNotBeFixed)
                .And(ScrollShouldHaveBeenConsumed)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ProtectedScrollSkipsBandsThatWouldDowngrade()
        {
            await new Spec("Protected scroll allows improvement bands (rare7 with originalRare=5)")
                .Given(WearableAtRarity_, (sbyte)5)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.02)
                .WhenAsync(ProtectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)7)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task SuccessRerollsTheRarityBonusOfTheArmour()
        {
            await new Spec("Successful rarify re-rolls the rarity bonus of the armour")
                .Given(WearableAtRarity_, (sbyte)0)
                .And(SourceWearableHasPreExistingDefenseStats)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.02)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)7)
                .And(TheArmourShouldSpend_RarityPointsOnDefenceAndDodge, 10)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task RarityAtMaxIsRejectedSilently()
        {
            await new Spec("Rarify at +8 cap is rejected with no charges")
                .Given(WearableAtRarity_, (sbyte)8)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(NoPacketsShouldHaveBeenReturned)
                .And(GoldShouldBe_, 100_000L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ARareEightChampionItemCanStillBeRerolledWithAWornLegendaryAmulet()
        {
            await new Spec("A worn Legendary Awakening Amulet can still gamble bound champion gear that is already at rare 8")
                .Given(ChampionWearableAtRarity_, (sbyte)8)
                .And(TheItemIsBoundToTheGambler)
                .And(LegendaryAmuletWith_UsesIsWorn_, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.30)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)2)
                .And(TheLegendaryAmuletShouldHave_UsesLeft, 2)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ARareEightChampionItemIsNotStoppedByAWornChampionBlessingAmulet()
        {
            await new Spec("A rare 8 champion item can still be gambled with the random Champion Blessing Amulet worn")
                .Given(ChampionWearableAtRarity_, (sbyte)8)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.RandomHeroic, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.90)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(TheAmuletShouldHave_UsesLeft, 2)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task NegativeRarityIsRejectedSilently()
        {
            await new Spec("Cursed (negative-rarity) item cannot be rarified")
                .Given(WearableAtRarity_, (sbyte)-1)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(NoPacketsShouldHaveBeenReturned)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ProtectedWithoutScrollIsRejected()
        {
            await new Spec("Protected rarify with no scroll in inventory rejects with InfoiPacket")
                .Given(WearableAtRarity_, (sbyte)0)
                .And(CellonInInventoryNoScroll)
                .And(CharacterHasGold_, 100_000L)
                .WhenAsync(ProtectedRarifyIsExecuted)
                .Then(SingleRejectionPacketShouldBeReturned)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ARingCannotBeRarified()
        {
            await new Spec("A ring sent to the rarity window is left alone and nothing is charged")
                .Given(RingAtRarity_, (sbyte)0)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.02)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(NoPacketsShouldHaveBeenReturned)
                .And(WearableRarityShouldBe_, (sbyte)0)
                .And(CellonRemainingShouldBe_, (short)100)
                .And(GoldShouldBe_, 100_000L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ABlessingAmuletWidensEveryBandAndSpendsAUse()
        {
            await new Spec("A roll just past the rare 1 band still lands on rare 1 with a Blessing Amulet worn")
                .Given(WearableAtRarity_, (sbyte)0)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.RedAmulet, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.52)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)1)
                .And(TheAmuletShouldHave_UsesLeft, 2)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AProtectionAmuletKeepsTheItemOnAFailedGamble()
        {
            await new Spec("A failed gamble with a Protection Amulet worn keeps the item at its rarity")
                .Given(WearableAtRarity_, (sbyte)5)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.BlueAmulet, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.90)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)5)
                .And(TheAmuletShouldHave_UsesLeft, 2)
                .And(TheResultShouldSay_, Game18NConstString.ItemSurvivedWithProtection)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AProtectionAmuletDoesNotWidenTheBands()
        {
            await new Spec("A roll just past the rare 1 band fails with a Protection Amulet worn")
                .Given(WearableAtRarity_, (sbyte)3)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.BlueAmulet, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.52)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)3)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AnAmuletDisappearsWithItsLastUse()
        {
            await new Spec("The amulet is taken off and gone after its last gamble")
                .Given(WearableAtRarity_, (sbyte)0)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.RedAmulet, 1)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.02)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)7)
                .And(NoAmuletShouldBeWorn)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AScrollGambleIsRefusedWhileAnAmuletIsWorn()
        {
            await new Spec("Gambling with a scroll while wearing a betting amulet is refused and charges nothing")
                .Given(WearableAtRarity_, (sbyte)0)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.RedAmulet, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.02)
                .WhenAsync(ProtectedRarifyIsExecuted)
                .Then(TheRefusalShouldBe_, Game18NConstString.UnequipTheAmuletFirstThenYou)
                .And(WearableRarityShouldBe_, (sbyte)0)
                .And(GoldShouldBe_, 100_000L)
                .And(TheAmuletShouldHave_UsesLeft, 3)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ABettingAmuletRefusesChampionGear()
        {
            await new Spec("A champion item cannot be gambled while wearing a normal betting amulet")
                .Given(ChampionWearableAtRarity_, (sbyte)0)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.BlueAmulet, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.02)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(TheRefusalShouldBe_, Game18NConstString.YouAreWearingAnIncorrectAmulet)
                .And(WearableRarityShouldBe_, (sbyte)0)
                .And(GoldShouldBe_, 100_000L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ALegendaryAmuletFollowsTheRandomChampionBlessingBands()
        {
            await new Spec("A worn Legendary Awakening Amulet lands on rare 1 for a roll in the widened rare 1 band, like 4262")
                .Given(ChampionWearableAtRarity_, (sbyte)8)
                .And(TheItemIsBoundToTheGambler)
                .And(LegendaryAmuletWith_UsesIsWorn_, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.45)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)1)
                .And(TheLegendaryOptionsShouldHaveBeenRolledForRare_, (sbyte)1)
                .And(TheLegendaryAmuletShouldHave_UsesLeft, 2)
                .And(CellonRemainingShouldBe_, (short)95)
                .And(GoldShouldBe_, 99_500L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ALegendaryAmuletRerollReachesRareEight()
        {
            await new Spec("The lowest roll of a Legendary Awakening Amulet lands on rare 8")
                .Given(ChampionWearableAtRarity_, (sbyte)2)
                .And(TheItemIsBoundToTheGambler)
                .And(LegendaryAmuletWith_UsesIsWorn_, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.0)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(TheLegendaryOptionsShouldHaveBeenRolledForRare_, (sbyte)8)
                .And(TheChatLineShouldCarryTheRarity_, 8L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ALegendaryAmuletKeepsTheGearOnAFailedGamble()
        {
            await new Spec("A failed gamble with a Legendary Awakening Amulet keeps the item like 4262 and rolls no shell options")
                .Given(ChampionWearableAtRarity_, (sbyte)5)
                .And(TheItemIsBoundToTheGambler)
                .And(LegendaryAmuletWith_UsesIsWorn_, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.90)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)5)
                .And(TheLegendaryAmuletShouldHave_UsesLeft, 2)
                .And(TheResultShouldSay_, Game18NConstString.ItemSurvivedWithProtection)
                .And(TheLegendaryOptionsShouldNotHaveBeenRolled)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ALegendaryAmuletIsRefusedWithAProtectionScroll()
        {
            await new Spec("A scroll gamble while wearing a Legendary Awakening Amulet is refused like with 4262")
                .Given(ChampionWearableAtRarity_, (sbyte)5)
                .And(LegendaryAmuletWith_UsesIsWorn_, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.0)
                .WhenAsync(ProtectedRarifyIsExecuted)
                .Then(TheRefusalShouldBe_, Game18NConstString.UnequipTheAmuletFirstThenYou)
                .And(WearableRarityShouldBe_, (sbyte)5)
                .And(GoldShouldBe_, 100_000L)
                .ExecuteAsync();
        }

        [TestMethod]
        [DataRow(ItemEffectType.RandomHeroic, 0.0, (sbyte)8)]
        [DataRow(ItemEffectType.LegendaryAwakeningAmulet, 0.0, (sbyte)8)]
        [DataRow(ItemEffectType.RandomHeroic, 0.02, (sbyte)7)]
        [DataRow(ItemEffectType.LegendaryAwakeningAmulet, 0.02, (sbyte)7)]
        [DataRow(ItemEffectType.RandomHeroic, 0.10, (sbyte)4)]
        [DataRow(ItemEffectType.LegendaryAwakeningAmulet, 0.10, (sbyte)4)]
        [DataRow(ItemEffectType.RandomHeroic, 0.54, (sbyte)1)]
        [DataRow(ItemEffectType.LegendaryAwakeningAmulet, 0.54, (sbyte)1)]
        [DataRow(ItemEffectType.RandomHeroic, 0.56, (sbyte)3)]
        [DataRow(ItemEffectType.LegendaryAwakeningAmulet, 0.56, (sbyte)3)]
        [DataRow(ItemEffectType.RandomHeroic, 0.90, (sbyte)3)]
        [DataRow(ItemEffectType.LegendaryAwakeningAmulet, 0.90, (sbyte)3)]
        public async Task TheLegendaryAndRandomChampionBlessingAmuletsShareTheSameBands(ItemEffectType effect,
            double roll, sbyte expectedRare)
        {
            ChampionWearableAtRarity_(3);
            TheItemIsBoundToTheGambler();
            AmuletWith_UsesIsWorn_(effect, 3);
            MaterialsInInventory();
            CharacterHasGold_(100_000L);
            NextRollWillBe_(roll);

            await UnprotectedRarifyIsExecuted();

            WearableRarityShouldBe_(expectedRare);
        }

        [TestMethod]
        public async Task TheLastUseOfALegendaryAmuletUsesItUp()
        {
            await new Spec("The last use takes the Legendary Awakening Amulet out of the bag")
                .Given(ChampionWearableAtRarity_, (sbyte)3)
                .And(TheItemIsBoundToTheGambler)
                .And(LegendaryAmuletWith_UsesIsWorn_, 1)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.30)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(NoLegendaryAmuletShouldBeCarried)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ALegendaryAmuletAwakensAndBindsUnboundChampionGear()
        {
            await new Spec("Unbound champion gear is awakened and bound to the gambler when wearing a Legendary Awakening Amulet")
                .Given(ChampionWearableAtRarity_, (sbyte)3)
                .And(LegendaryAmuletWith_UsesIsWorn_, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.0)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(TheWearableShouldBeBoundToTheGambler)
                .And(TheLegendaryAmuletShouldHave_UsesLeft, 2)
                .And(TheLegendaryOptionsShouldHaveBeenRolledForRare_, (sbyte)8)
                .And(TheAmuletBuffShouldShow_Of_Uses, 2, 3)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ALegendaryAmuletOnChampionGearBoundToAnotherPlayerBehavesLikeTheRandomBlessing()
        {
            await new Spec("Champion gear bound to another player is not refused and succeeds like 4262, keeping its binding")
                .Given(ChampionWearableAtRarity_, (sbyte)3)
                .And(TheItemIsBoundToCharacter_, 999L)
                .And(LegendaryAmuletWith_UsesIsWorn_, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.0)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(TheLegendaryAmuletShouldHave_UsesLeft, 2)
                .And(TheLegendaryOptionsShouldHaveBeenRolledForRare_, (sbyte)8)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ALegendaryAmuletIsIgnoredOnOrdinaryGear()
        {
            await new Spec("Ordinary gear gambles normally, but the carried Legendary Awakening Amulet stops it being destroyed")
                .Given(WearableAtRarity_, (sbyte)3)
                .And(LegendaryAmuletWith_UsesIsWorn_, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.90)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)3)
                .And(TheLegendaryAmuletShouldHave_UsesLeft, 2)
                .And(TheLegendaryOptionsShouldNotHaveBeenRolled)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ALegendaryAmuletChainsUntilMinimumRareIsReached()
        {
            await new Spec("With MinRare=8 a Legendary Awakening Amulet keeps chaining past R1 and across auto-refill until reaching rare 8")
                .Given(MinRareOnNpcUpgradeIs_, (byte)8)
                .And(LegendaryRefillIsEnabled)
                .And(ChampionWearableAtRarity_, (sbyte)0)
                .And(LegendaryAmuletWith_UsesIsWorn_, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollsAre_, new[] { 0.30, 0.45, 0.95, 0.0 })
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(TheWearableShouldBeBoundToTheGambler)
                .And(TheLegendaryAmuletShouldHave_UsesLeft, 2)
                .And(GoldShouldBe_, 98_000L)
                .And(CellonRemainingShouldBe_, (short)80)
                .And(TheLegendaryOptionsShouldHaveBeenRolledForRare_, (sbyte)8)
                .And(ExactlyOneShopEndShouldBeReturned)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AFailedRareEightRerollKeepsChainingUntilTheNextRareEight()
        {
            await new Spec("With MinRare=8 a failed gamble on a rare 8 item keeps chaining until a roll lands on rare 8 again")
                .Given(MinRareOnNpcUpgradeIs_, (byte)8)
                .And(ChampionWearableAtRarity_, (sbyte)8)
                .And(LegendaryAmuletWith_UsesIsWorn_, 5)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollsAre_, new[] { 0.95, 0.95, 0.0 })
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(TheLegendaryAmuletShouldHave_UsesLeft, 2)
                .And(GoldShouldBe_, 98_500L)
                .And(CellonRemainingShouldBe_, (short)85)
                .And(TheLegendaryOptionsShouldHaveBeenRolledForRare_, (sbyte)8)
                .And(ExactlyOneShopEndShouldBeReturned)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AFailedRareEightRerollDoesNotChainWhenMinimumIsBelowEight()
        {
            await new Spec("With MinRare=7 a failed gamble on a rare 8 item is a single round")
                .Given(MinRareOnNpcUpgradeIs_, (byte)7)
                .And(ChampionWearableAtRarity_, (sbyte)8)
                .And(LegendaryAmuletWith_UsesIsWorn_, 5)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.95)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(TheLegendaryAmuletShouldHave_UsesLeft, 4)
                .And(GoldShouldBe_, 99_500L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ALegendaryAmuletChainStopsWhenAmuletExpiresWithoutAutoRefill()
        {
            await new Spec("Without auto-refill a chained gamble stops once the Legendary Awakening Amulet expires so the item is not destroyed")
                .Given(MinRareOnNpcUpgradeIs_, (byte)8)
                .And(ChampionWearableAtRarity_, (sbyte)0)
                .And(LegendaryAmuletWith_UsesIsWorn_, 1)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollsWillBe_, 0.45, 0.90)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)1)
                .And(NoLegendaryAmuletShouldBeCarried)
                .And(GoldShouldBe_, 99_500L)
                .And(TheExpiredAmuletMessageShouldBeSent)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ALegendaryAmuletChainStopsAtTheRoundCap()
        {
            await new Spec("With MinRare=8 a Legendary Awakening Amulet chain stops after the configured round cap when rare 8 is never rolled")
                .Given(MinRareOnNpcUpgradeIs_, (byte)8)
                .And(MaxAutoRarifyRoundsIs_, 200)
                .And(LegendaryRefillIsEnabled)
                .And(ChampionWearableAtRarity_, (sbyte)0)
                .And(LegendaryAmuletWith_UsesIsWorn_, 3)
                .And(CellonInInventory_, (short)2_000)
                .And(CharacterHasGold_, 200_000L)
                .And(NextRollWillBe_, 0.45)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)1)
                .And(GoldShouldBe_, 100_000L)
                .And(CellonRemainingShouldBe_, (short)1_000)
                .And(TheStopReasonShouldBe_, "MaxAttempts")
                .And(ExactlyOneShopEndShouldBeReturned)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AChampionItemWithoutAnR8AmuletStopsAtSevenWhenMinimumIsEight()
        {
            await new Spec("A champion item without an R8-capable amulet stops at rare 7 even when MinRare is 8")
                .Given(MinRareOnNpcUpgradeIs_, (byte)8)
                .And(ChampionWearableAtRarity_, (sbyte)0)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollsWillBe_, 0.30, 0.02)
                .WhenAsync(ProtectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)7)
                .And(GoldShouldBe_, 99_000L)
                .And(CellonRemainingShouldBe_, (short)90)
                .ExecuteAsync();
        }
        [TestMethod]
        public async Task ACarriedRarityAmuletRaisesTheRarityByOneWithoutRolling()
        {
            await new Spec("A gamble with an Amulet for Increasing Rarity in the bag adds one rarity level and uses it up")
                .Given(WearableAtRarity_, (sbyte)3)
                .And(RarityAmuletIsCarried_, ItemEffectType.RarityIncreaseAmulet)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.90)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)4)
                .And(TheResultShouldSay_, Game18NConstString.RarityLevelIncreased)
                .And(NoRarityAmuletShouldBeCarried)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ARarityAmuletIsNotUsedOnARareSevenItem()
        {
            await new Spec("An item already at rare 7 rolls normally and keeps the Amulet for Increasing Rarity")
                .Given(WearableAtRarity_, (sbyte)7)
                .And(RarityAmuletIsCarried_, ItemEffectType.RarityIncreaseAmulet)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.01)
                .WhenAsync(ProtectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)7)
                .And(TheRarityAmuletShouldStillBeCarried)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AChampionRarityAmuletRaisesChampionGearToRareEight()
        {
            await new Spec("A champion item at rare 7 reaches rare 8 with a Champion Amulet for Increasing Rarity")
                .Given(ChampionWearableAtRarity_, (sbyte)7)
                .And(RarityAmuletIsCarried_, ItemEffectType.HeroicRarityIncreaseAmulet)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.90)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(NoRarityAmuletShouldBeCarried)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AChampionRarityAmuletIsIgnoredOnOrdinaryGear()
        {
            await new Spec("An ordinary item gambles normally and keeps a Champion Amulet for Increasing Rarity")
                .Given(WearableAtRarity_, (sbyte)3)
                .And(RarityAmuletIsCarried_, ItemEffectType.HeroicRarityIncreaseAmulet)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.90)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(SourceSlotShouldBeEmpty)
                .And(TheRarityAmuletShouldStillBeCarried)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AChampionBlessingAmuletCanReachRareEight()
        {
            await new Spec("A champion item gambled with a Champion Blessing Amulet worn can land on rare 8")
                .Given(ChampionWearableAtRarity_, (sbyte)0)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.Heroic, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.0130)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(TheAmuletShouldHave_UsesLeft, 2)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AChampionBlessingAmuletKeepsChampionGearOnAFailedGamble()
        {
            await new Spec("A failed champion gamble with a Champion Blessing Amulet worn keeps the item")
                .Given(ChampionWearableAtRarity_, (sbyte)5)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.Heroic, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.90)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)5)
                .And(TheResultShouldSay_, Game18NConstString.ItemSurvivedWithProtection)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AChampionBlessingAmuletRefusesOrdinaryGear()
        {
            await new Spec("An ordinary item cannot be gambled while wearing a Champion Blessing Amulet")
                .Given(WearableAtRarity_, (sbyte)0)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.Heroic, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.02)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(TheRefusalShouldBe_, Game18NConstString.YouAreWearingAnIncorrectAmulet)
                .And(GoldShouldBe_, 100_000L)
                .And(TheAmuletShouldHave_UsesLeft, 3)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ARandomChampionBlessingAmuletCanReachRareEight()
        {
            await new Spec("A champion item gambled with the random Champion Blessing Amulet worn can land on rare 8 and roll shell options")
                .Given(ChampionWearableAtRarity_, (sbyte)0)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.RandomHeroic, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.0130)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(TheWearableShouldBeBoundToTheGambler)
                .And(TheLegendaryOptionsShouldHaveBeenRolledForRare_, (sbyte)8)
                .And(TheAmuletShouldHave_UsesLeft, 2)
                .And(TheAmuletBuffShouldShow_Of_Uses, 2, 3)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ARandomChampionBlessingAmuletKeepsChampionGearOnAFailedGamble()
        {
            await new Spec("A failed champion gamble with the random Champion Blessing Amulet worn keeps the item")
                .Given(ChampionWearableAtRarity_, (sbyte)5)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.RandomHeroic, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.90)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)5)
                .And(TheResultShouldSay_, Game18NConstString.ItemSurvivedWithProtection)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ARandomChampionBlessingAmuletRefusesOrdinaryGear()
        {
            await new Spec("An ordinary item cannot be gambled while wearing the random Champion Blessing Amulet")
                .Given(WearableAtRarity_, (sbyte)0)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.RandomHeroic, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.02)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(TheRefusalShouldBe_, Game18NConstString.YouAreWearingAnIncorrectAmulet)
                .And(GoldShouldBe_, 100_000L)
                .And(TheAmuletShouldHave_UsesLeft, 3)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AChampionProtectionAmuletKeepsChampionGearAndIsGoneAfterItsOnlyUse()
        {
            await new Spec("A failed champion gamble with Weakened Fernon's Cursed Amulet worn keeps the item and spends the amulet")
                .Given(ChampionWearableAtRarity_, (sbyte)5)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.HeroicProtectionAmulet, 1)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.90)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)5)
                .And(TheResultShouldSay_, Game18NConstString.ItemSurvivedWithProtection)
                .And(NoAmuletShouldBeWorn)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AChampionProtectionAmuletCanReachRareEight()
        {
            await new Spec("A champion item gambled with Weakened Fernon's Cursed Amulet worn can land on rare 8")
                .Given(ChampionWearableAtRarity_, (sbyte)0)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.HeroicProtectionAmulet, 1)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.0120)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AChampionProtectionAmuletDoesNotWidenTheBands()
        {
            await new Spec("A roll just past the rare 1 band fails with Weakened Fernon's Cursed Amulet worn")
                .Given(ChampionWearableAtRarity_, (sbyte)3)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.HeroicProtectionAmulet, 1)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.52)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)3)
                .And(TheResultShouldSay_, Game18NConstString.ItemSurvivedWithProtection)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AChampionProtectionAmuletRefusesOrdinaryGear()
        {
            await new Spec("An ordinary item cannot be gambled while wearing Weakened Fernon's Cursed Amulet")
                .Given(WearableAtRarity_, (sbyte)0)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.HeroicProtectionAmulet, 1)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.02)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(TheRefusalShouldBe_, Game18NConstString.YouAreWearingAnIncorrectAmulet)
                .And(GoldShouldBe_, 100_000L)
                .And(TheAmuletShouldHave_UsesLeft, 1)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AnEventAmuletRefusesAnItemThatIsNotBound()
        {
            await new Spec("An item that is not bound cannot be gambled while wearing an event Blessing Amulet")
                .Given(WearableAtRarity_, (sbyte)0)
                .And(EventAmuletWith_UsesIsWorn_, ItemEffectType.RedAmulet, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.02)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(TheRefusalPacketsShouldBe_, Game18NConstString.CanOnlyBeUsedOnBoundItems)
                .And(WearableRarityShouldBe_, (sbyte)0)
                .And(GoldShouldBe_, 100_000L)
                .And(CellonRemainingShouldBe_, (short)100)
                .And(TheAmuletShouldHave_UsesLeft, 3)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AnEventAmuletRefusesAnItemBoundToAnotherCharacter()
        {
            await new Spec("An item bound to someone else cannot be gambled while wearing an event Protection Amulet")
                .Given(WearableAtRarity_, (sbyte)0)
                .And(TheItemIsBoundToCharacter_, 999L)
                .And(EventAmuletWith_UsesIsWorn_, ItemEffectType.BlueAmulet, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.02)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(TheRefusalPacketsShouldBe_, Game18NConstString.CanOnlyBeUsedOnBoundItems)
                .And(GoldShouldBe_, 100_000L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AnEventAmuletGuardsAnItemBoundToTheGambler()
        {
            await new Spec("A failed gamble of an item bound to the gambler keeps it with an event Blessing Amulet worn")
                .Given(WearableAtRarity_, (sbyte)5)
                .And(TheItemIsBoundToTheGambler)
                .And(EventAmuletWith_UsesIsWorn_, ItemEffectType.RedAmulet, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.90)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)5)
                .And(TheResultShouldSay_, Game18NConstString.ItemSurvivedWithProtection)
                .And(TheAmuletShouldHave_UsesLeft, 2)
                .And(GoldShouldBe_, 99_500L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AnEventChampionAmuletChecksTheChampionLevelFirst()
        {
            await new Spec("An ordinary item that is not bound is refused as the wrong amulet by an event Champion Blessing Amulet")
                .Given(WearableAtRarity_, (sbyte)0)
                .And(EventAmuletWith_UsesIsWorn_, ItemEffectType.Heroic, 3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.02)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(TheRefusalShouldBe_, Game18NConstString.YouAreWearingAnIncorrectAmulet)
                .And(GoldShouldBe_, 100_000L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AMinimumRareKeepsRarifyingUntilItIsReached()
        {
            await new Spec("With the NPC minimum rare at 7 one click chains rounds until the item reaches rare 7")
                .Given(MinRareOnNpcUpgradeIs_, (byte)7)
                .And(WearableAtRarity_, (sbyte)0)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollsWillBe_, 0.30, 0.02)
                .WhenAsync(ProtectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)7)
                .And(CellonRemainingShouldBe_, (short)90)
                .And(GoldShouldBe_, 99_000L)
                .And(ExactlyOneShopEndShouldBeReturned)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AnOverlayTargetRareKeepsChainingWhenTheWorldFloorIsOff()
        {
            await new Spec("An overlay target rare chains even when the world NPC floor is 0")
                .Given(OverlayTargetRareIs_, (sbyte)7)
                .And(WearableAtRarity_, (sbyte)0)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollsWillBe_, 0.30, 0.02)
                .WhenAsync(ProtectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)7)
                .And(GoldShouldBe_, 99_000L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AMatchedAutoBetPageStopsTheChainBeforeTheRarityFloor()
        {
            await new Spec("A filled auto-bet page stops the chain as soon as the current shells match")
                .Given(MinRareOnNpcUpgradeIs_, (byte)7)
                .And(TheFirstPageRequiresWeaponDamage)
                .And(TheGearAlreadyHas_, (byte)3, (byte)1, 20)
                .And(WearableAtRarity_, (sbyte)0)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollsWillBe_, 0.30, 0.02)
                .WhenAsync(ProtectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)2)
                .And(GoldShouldBe_, 99_500L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AnUnmetAutoBetPageKeepsChainingOnRareEightHeroicGear()
        {
            await new Spec("An unmet page keeps a rare 8 heroic chain going while the legendary amulet can still reroll shells")
                .Given(OverlayTargetRareIs_, (sbyte)8)
                .And(TheFirstPageRequiresWeaponDamage)
                .And(TheGearAlreadyHas_, (byte)3, (byte)1, 9)
                .And(ChampionWearableAtRarity_, (sbyte)8)
                .And(LegendaryAmuletWith_UsesIsWorn_, 5)
                .And(CellonInInventoryNoScroll)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollsAre_, new[] { 0.95, 0.95, 0.95, 0.95, 0.95 })
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(GoldShouldBe_, 97_500L)
                .And(NoLegendaryAmuletShouldBeCarried)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AnUnmetPageKeepsChainingAcrossStackableLegendaryUses()
        {
            await new Spec("An unmet page keeps chaining across stackable legendary amulet uses")
                .Given(OverlayTargetRareIs_, (sbyte)8)
                .And(TheFirstPageRequiresWeaponDamage)
                .And(TheGearAlreadyHas_, (byte)3, (byte)1, 9)
                .And(ChampionWearableAtRarity_, (sbyte)8)
                .And(StackableLegendaryAmuletWith_Items, (short)2)
                .And(CellonInInventoryNoScroll)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollsAre_, new[] { 0.95, 0.95, 0.95, 0.95, 0.95, 0.95 })
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(GoldShouldBe_, 97_000L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task RareLockKeepsShellOptionsAndStopsAtTheTargetRare()
        {
            await new Spec("Rare lock keeps the existing shells and stops once the target rare is reached")
                .Given(MinRareOnNpcUpgradeIs_, (byte)8)
                .And(RareLockIsOn)
                .And(TheGearAlreadyHas_, (byte)3, (byte)1, 20)
                .And(ChampionWearableAtRarity_, (sbyte)0)
                .And(LegendaryAmuletWith_UsesIsWorn_, 5)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.0)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(TheLegendaryOptionsShouldNotHaveBeenRolled)
                .And(TheLoadedShellShouldStay_, (byte)3, (byte)1, 20)
                .And(TheStopReasonShouldBe_, "RareLockReached")
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task OverlayRarifyFollowsTheChosenItemAfterItMovesSlot()
        {
            await new Spec("Overlay rarify charges the chosen item id after that item moves to another equipment slot")
                .Given(WearableAtRarity_, (sbyte)0)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.95)
                .WhenAsync(ChosenGearIsMovedThenRarified)
                .Then(GoldShouldBe_, 99_500L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task OverlayRarifySpendsNothingWhenTheChosenItemLeftTheBag()
        {
            await new Spec("Overlay rarify spends nothing when the chosen item is no longer in the equipment bag")
                .Given(WearableAtRarity_, (sbyte)0)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.0)
                .WhenAsync(ChosenGearIsRemovedThenRarified)
                .Then(GoldShouldBe_, 100_000L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AScrollCapStopsAfterTheConfiguredLegendaryScrollsAreRemoved()
        {
            _session.AutoBet.Run.BeginSession();
            _session.AutoBet.MaxScrolls = 1;
            await new Spec("One removed 4261 stops the chain even though that scroll still has uses left")
                .Given(MaxAutoRarifyRoundsIs_, 20)
                .And(OverlayTargetRareIs_, (sbyte)8)
                .And(TheFirstPageRequiresWeaponDamage)
                .And(TheGearAlreadyHas_, (byte)3, (byte)1, 9)
                .And(ChampionWearableAtRarity_, (sbyte)3)
                .And(StackableLegendaryAmuletWith_Items, (short)3)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollsAre_, new[] { 0.95, 0.95, 0.95 })
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(TheStopReasonShouldBe_, "MaxScrolls")
                .And(LegendaryScrollsShouldRemain_, 2)
                .And(TheSegmentShouldHaveUsed_Scrolls, 1)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AConfiguredRoundCapStopsTheChainWithMaxAttempts()
        {
            await new Spec("A configured round cap stops an unmet page and reports MaxAttempts")
                .Given(MaxAutoRarifyRoundsIs_, 2)
                .And(OverlayTargetRareIs_, (sbyte)8)
                .And(TheFirstPageRequiresWeaponDamage)
                .And(TheGearAlreadyHas_, (byte)3, (byte)1, 9)
                .And(ChampionWearableAtRarity_, (sbyte)8)
                .And(LegendaryAmuletWith_UsesIsWorn_, 5)
                .And(CellonInInventoryNoScroll)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollsAre_, new[] { 0.95, 0.95 })
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(GoldShouldBe_, 99_000L)
                .And(TheStopReasonShouldBe_, "MaxAttempts")
                .ExecuteAsync();
        }

        [TestMethod]
        public void AMissingOrOversizedRoundCapIsClamped()
        {
            Assert.AreEqual(2000, NosCore.Core.Configuration.WorldConfiguration.ClampAutoRarifyRounds(0));
            Assert.AreEqual(2000, NosCore.Core.Configuration.WorldConfiguration.ClampAutoRarifyRounds(-4));
            Assert.AreEqual(10000, NosCore.Core.Configuration.WorldConfiguration.ClampAutoRarifyRounds(25000));
            Assert.AreEqual(3500, NosCore.Core.Configuration.WorldConfiguration.ClampAutoRarifyRounds(3500));
        }

        [TestMethod]
        public async Task RareLockStopsAnUnmetPageAtTheTargetRare()
        {
            await new Spec("Rare lock ignores an unmet page and stops on a protected failure once the target rare is already reached")
                .Given(RareLockIsOn)
                .And(TheFirstPageRequiresWeaponDamage)
                .And(TheGearAlreadyHas_, (byte)3, (byte)1, 9)
                .And(ChampionWearableAtRarity_, (sbyte)8)
                .And(LegendaryAmuletWith_UsesIsWorn_, 5)
                .And(CellonInInventoryNoScroll)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollsAre_, new[] { 0.95, 0.95, 0.95, 0.95, 0.95 })
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(GoldShouldBe_, 99_500L)
                .And(TheLegendaryOptionsShouldNotHaveBeenRolled)
                .And(TheLoadedShellShouldStay_, (byte)3, (byte)1, 9)
                .And(TheStopReasonShouldBe_, "RareLockReached")
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task RareLockKeepsChainingUntilTheTargetRare()
        {
            await new Spec("Rare lock keeps rerolling rarity below the target and still does not reroll shells")
                .Given(RareLockIsOn)
                .And(TheFirstPageRequiresWeaponDamage)
                .And(TheGearAlreadyHas_, (byte)3, (byte)1, 9)
                .And(ChampionWearableAtRarity_, (sbyte)0)
                .And(LegendaryAmuletWith_UsesIsWorn_, 5)
                .And(CellonInInventoryNoScroll)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollsAre_, new[] { 0.95, 0.0 })
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(GoldShouldBe_, 99_000L)
                .And(TheLegendaryOptionsShouldNotHaveBeenRolled)
                .And(TheLoadedShellShouldStay_, (byte)3, (byte)1, 9)
                .And(TheStopReasonShouldBe_, "RareLockReached")
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task WithoutAMinimumRareOneClickIsOneRound()
        {
            await new Spec("Without a minimum rare a click is a single round")
                .Given(WearableAtRarity_, (sbyte)0)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollsWillBe_, 0.30, 0.02)
                .WhenAsync(ProtectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)2)
                .And(GoldShouldBe_, 99_500L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task TheChainStopsWhenTheItemIsDestroyed()
        {
            await new Spec("A failed unprotected round destroys the item and ends the chain")
                .Given(MinRareOnNpcUpgradeIs_, (byte)7)
                .And(WearableAtRarity_, (sbyte)0)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.50)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(SourceSlotShouldBeEmpty)
                .And(GoldShouldBe_, 99_500L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task TheChainStopsQuietlyWhenTheGoldRunsOut()
        {
            await new Spec("The chain stops without a rejection once the next round cannot be paid")
                .Given(MinRareOnNpcUpgradeIs_, (byte)7)
                .And(WearableAtRarity_, (sbyte)0)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 700L)
                .And(NextRollsWillBe_, 0.30, 0.02)
                .WhenAsync(ProtectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)2)
                .And(GoldShouldBe_, 200L)
                .And(NoRejectionShouldBeReturned)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AMinimumAboveSevenStopsOrdinaryGearAtSeven()
        {
            await new Spec("A minimum of 8 cannot be reached by ordinary gear, so it stops at rare 7")
                .Given(MinRareOnNpcUpgradeIs_, (byte)8)
                .And(WearableAtRarity_, (sbyte)0)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.02)
                .WhenAsync(ProtectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)7)
                .And(GoldShouldBe_, 99_500L)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AChampionItemChainsUpToRareEight()
        {
            await new Spec("A champion item with a minimum of 8 keeps going past rare 7")
                .Given(MinRareOnNpcUpgradeIs_, (byte)8)
                .And(ChampionWearableAtRarity_, (sbyte)0)
                .And(AmuletWith_UsesIsWorn_, ItemEffectType.Heroic, 5)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollsWillBe_, 0.02, 0.0130)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(TheAmuletShouldHave_UsesLeft, 3)
                .ExecuteAsync();
        }
        [TestMethod]
        public async Task AListedAmuletIsReplacedAndWornAfterItsLastUse()
        {
            await new Spec("A listed random Champion Blessing Amulet is replaced by a fresh worn one after its last use")
                .Given(AutoRefillIsEnabledFor_, ChampionAmuletVNum)
                .And(ChampionWearableAtRarity_, (sbyte)0)
                .And(ListedAmuletWith_UsesIsWorn_, ItemEffectType.RandomHeroic, 1)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.0130)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(WearableRarityShouldBe_, (sbyte)8)
                .And(TheAmuletShouldHave_UsesLeft, FreshAmuletUses)
                .And(TheWornAmuletShouldBeBoundToTheGambler)
                .And(TheResultShouldRefreshTheEquipment)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AnUnlistedAmuletIsNotReplaced()
        {
            await new Spec("A random Champion Blessing Amulet outside the refill list is gone after its last use")
                .Given(AutoRefillIsEnabledFor_, (short)1)
                .And(ChampionWearableAtRarity_, (sbyte)0)
                .And(ListedAmuletWith_UsesIsWorn_, ItemEffectType.RandomHeroic, 1)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.0130)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(NoAmuletShouldBeWorn)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AListedLegendaryAmuletIsReplacedInTheBagAfterItsLastUse()
        {
            await new Spec("A listed Legendary Awakening Amulet is replaced by a fresh one in the bag after its last use")
                .Given(LegendaryRefillIsEnabled)
                .And(ChampionWearableAtRarity_, (sbyte)3)
                .And(TheItemIsBoundToTheGambler)
                .And(LegendaryAmuletWith_UsesIsWorn_, 1)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.30)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(TheLegendaryAmuletShouldHave_UsesLeft, 3)
                .And(NoExpiredAmuletMessageShouldBeSent)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AnUnlistedLegendaryAmuletIsNotReplaced()
        {
            await new Spec("A Legendary Awakening Amulet outside the refill list is gone after its last use and says so")
                .Given(AutoRefillIsEnabledFor_, (short)1)
                .And(ChampionWearableAtRarity_, (sbyte)3)
                .And(TheItemIsBoundToTheGambler)
                .And(LegendaryAmuletWith_UsesIsWorn_, 1)
                .And(MaterialsInInventory)
                .And(CharacterHasGold_, 100_000L)
                .And(NextRollWillBe_, 0.30)
                .WhenAsync(UnprotectedRarifyIsExecuted)
                .Then(NoLegendaryAmuletShouldBeCarried)
                .And(TheExpiredAmuletMessageShouldBeSent)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ActiveStackable4261ConsumesMainStackOncePerThreeUsesAndKeepsWearActive()
        {
            ChampionWearableAtRarity_(3);
            TheItemIsBoundToTheGambler();
            ActivateStackableMainAmulet(LegendaryAmuletVNum, ItemEffectType.LegendaryAwakeningAmulet, amount: 3);
            MaterialsInInventory();
            CharacterHasGold_(100_000L);
            NextRollsAre_([0.30, 0.99, 0.99, 0.30]);

            // 第 1 次：由主要格扣 1 件展開為 3 次，扣完本次剩 DurabilityPoint=2，總剩餘次數 = 2*3 + 2 = 8。
            await UnprotectedRarifyIsExecuted();
            Assert.AreEqual(2, _session.Character.InventoryService.CountItem(LegendaryAmuletVNum));
            var worn = _session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear);
            Assert.IsNotNull(worn);
            Assert.AreEqual(2, worn.ItemInstance.DurabilityPoint);
            Assert.IsTrue(_result.OfType<NosCore.Packets.ServerPackets.Inventory.IvnPacket>()
                .Any(p => p.Type == PocketType.Main && p.IvnSubPackets?.Any(s => s?.VNum == LegendaryAmuletVNum && s.RareAmount == 2) == true));
            var buff = _result.OfType<NosCore.Packets.ServerPackets.Battle.BfPacket>().LastOrDefault();
            Assert.IsNotNull(buff?.Buff);
            Assert.AreEqual((short)62, buff.Buff.BuffId);
            Assert.AreEqual(8, buff.Buff.ChargeValue);
            TheLegendaryOptionsShouldHaveBeenRolledForRare_(2);
            NoExpiredAmuletMessageShouldBeSent();

            // 第 2 次（失敗保底）：唔再扣主要格，只扣 DurabilityPoint 2 -> 1，總剩餘次數 = 7。
            await UnprotectedRarifyIsExecuted();
            Assert.AreEqual(2, _session.Character.InventoryService.CountItem(LegendaryAmuletVNum));
            Assert.AreEqual(1, worn.ItemInstance.DurabilityPoint);
            Assert.AreEqual(7, _result.OfType<NosCore.Packets.ServerPackets.Battle.BfPacket>().Last().Buff?.ChargeValue);
            NoExpiredAmuletMessageShouldBeSent();

            // 第 3 次（失敗保底）：唔再扣主要格，DurabilityPoint 1 -> 0，主要格尚有 2 件，總剩餘次數 = 6。
            await UnprotectedRarifyIsExecuted();
            Assert.AreEqual(2, _session.Character.InventoryService.CountItem(LegendaryAmuletVNum));
            Assert.AreEqual(0, worn.ItemInstance.DurabilityPoint);
            Assert.AreEqual(6, _result.OfType<NosCore.Packets.ServerPackets.Battle.BfPacket>().Last().Buff?.ChargeValue);
            NoExpiredAmuletMessageShouldBeSent();

            // 第 4 次：再由主要格扣 1 件（2 -> 1），DurabilityPoint = 2，總剩餘次數 = 5。
            await UnprotectedRarifyIsExecuted();
            Assert.AreEqual(1, _session.Character.InventoryService.CountItem(LegendaryAmuletVNum));
            Assert.AreEqual(2, worn.ItemInstance.DurabilityPoint);
            Assert.AreEqual(5, _result.OfType<NosCore.Packets.ServerPackets.Battle.BfPacket>().Last().Buff?.ChargeValue);
            NoExpiredAmuletMessageShouldBeSent();
        }

        [TestMethod]
        public async Task SingleStackable4261SurvivesThreeConsecutiveFailuresBeforeExpiring()
        {
            World.WorldConfiguration.Value.AutoRefillAmuletVNums = [];
            ChampionWearableAtRarity_(3);
            TheItemIsBoundToTheGambler();
            ActivateStackableMainAmulet(LegendaryAmuletVNum, ItemEffectType.LegendaryAwakeningAmulet, amount: 1);
            MaterialsInInventory();
            CharacterHasGold_(100_000L);
            NextRollsAre_([0.99, 0.99, 0.99]);

            // 第 1 次失敗：主要格 1 -> 0，護符格仍啟用並餘 2 次，裝備無毀。
            await UnprotectedRarifyIsExecuted();
            Assert.AreEqual(0, _session.Character.InventoryService.CountItem(LegendaryAmuletVNum));
            var worn = _session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear);
            Assert.IsNotNull(worn);
            Assert.AreEqual(2, worn.ItemInstance.DurabilityPoint);
            Assert.AreEqual(2, _result.OfType<NosCore.Packets.ServerPackets.Battle.BfPacket>().Last().Buff?.ChargeValue);
            Assert.IsNotNull(_session.Character.InventoryService.LoadBySlotAndType(_wearable.Slot, _wearable.Type));
            NoExpiredAmuletMessageShouldBeSent();

            // 第 2 次失敗：護符格仍啟用並餘 1 次，裝備無毀。
            await UnprotectedRarifyIsExecuted();
            Assert.IsNotNull(_session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear));
            Assert.AreEqual(1, worn.ItemInstance.DurabilityPoint);
            Assert.AreEqual(1, _result.OfType<NosCore.Packets.ServerPackets.Battle.BfPacket>().Last().Buff?.ChargeValue);
            Assert.IsNotNull(_session.Character.InventoryService.LoadBySlotAndType(_wearable.Slot, _wearable.Type));
            NoExpiredAmuletMessageShouldBeSent();

            // 第 3 次失敗：3 次用盡先消失並發送 AmuletExpired，裝備依然保住無毀。
            await UnprotectedRarifyIsExecuted();
            Assert.IsNull(_session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear));
            Assert.IsNotNull(_session.Character.InventoryService.LoadBySlotAndType(_wearable.Slot, _wearable.Type));
            TheExpiredAmuletMessageShouldBeSent();
        }

        [TestMethod]
        public async Task ActiveStackable4261AutoUnequipsWearSlotAndStopsChainWhenAllThreeUsesReachZero()
        {
            MinRareOnNpcUpgradeIs_(8);
            World.WorldConfiguration.Value.AutoRefillAmuletVNums = [];
            ChampionWearableAtRarity_(3);
            TheItemIsBoundToTheGambler();
            ActivateStackableMainAmulet(LegendaryAmuletVNum, ItemEffectType.LegendaryAwakeningAmulet, amount: 1);
            MaterialsInInventory();
            CharacterHasGold_(100_000L);
            // 一件 4261 可連衝 3 輪（第 1 輪 R2、第 2 輪失敗保底、第 3 輪失敗保底），3 次全耗盡卸除護符格後必須立即停手，第 4 輪不可裸衝毀裝。
            NextRollsAre_([0.30, 0.99, 0.99, 0.99]);

            await UnprotectedRarifyIsExecuted();

            Assert.AreEqual(0, _session.Character.InventoryService.CountItem(LegendaryAmuletVNum));
            Assert.IsNull(_session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear));
            Assert.AreEqual((sbyte)2, _wearable.ItemInstance.Rare);
            Assert.IsNotNull(_session.Character.InventoryService.LoadBySlotAndType(_wearable.Slot, _wearable.Type));
            Assert.AreEqual(100_000L - 3 * RarifyOperationBase.BaseGoldCost, _session.Character.Gold);
            TheExpiredAmuletMessageShouldBeSent();
        }

        [TestMethod]
        public async Task ActiveStackable4261AutoRefillsOneAmuletAfterAllThreeUsesAndKeepsWearActiveWhenListed()
        {
            World.WorldConfiguration.Value.AutoRefillAmuletVNums = [LegendaryAmuletVNum];
            var generation = World.Freeze<Mock<IItemGenerationService>>();
            generation.Setup(g => g.Create(LegendaryAmuletVNum)).Returns(() => new ItemInstance(StackableAmuletItem(LegendaryAmuletVNum, ItemEffectType.LegendaryAwakeningAmulet))
            {
                Amount = 1,
            });
            _unprotected = World.Create<RarifyOperation>();

            ChampionWearableAtRarity_(3);
            TheItemIsBoundToTheGambler();
            ActivateStackableMainAmulet(LegendaryAmuletVNum, ItemEffectType.LegendaryAwakeningAmulet, amount: 1);
            MaterialsInInventory();
            CharacterHasGold_(100_000L);
            NextRollsAre_([0.99, 0.99, 0.30]);

            // 前兩次只消耗啟封件剩餘次數（2 -> 1），唔應提前補發。
            await UnprotectedRarifyIsExecuted();
            Assert.AreEqual(0, _session.Character.InventoryService.CountItem(LegendaryAmuletVNum));
            await UnprotectedRarifyIsExecuted();
            Assert.AreEqual(0, _session.Character.InventoryService.CountItem(LegendaryAmuletVNum));

            // 第 3 次耗盡先自動補發 1 件（享 3 次使用），保持護符格啟用並顯示剩餘 3 次。
            await UnprotectedRarifyIsExecuted();
            Assert.AreEqual(1, _session.Character.InventoryService.CountItem(LegendaryAmuletVNum));
            Assert.IsNotNull(_session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear));
            Assert.AreEqual(3, _result.OfType<NosCore.Packets.ServerPackets.Battle.BfPacket>().Last().Buff?.ChargeValue);
            NoExpiredAmuletMessageShouldBeSent();
        }

        [TestMethod]
        public async Task ActiveStackable4262ConsumesThreeUsesPerItemRollsShellsAndAutoUnequipsAtZero()
        {
            World.WorldConfiguration.Value.AutoRefillAmuletVNums = [];
            ChampionWearableAtRarity_(0);
            ActivateStackableMainAmulet(ChampionAmuletVNum, ItemEffectType.RandomHeroic, amount: 1);
            MaterialsInInventory();
            CharacterHasGold_(100_000L);
            NextRollsAre_([0.0130, 0.99, 0.99]);

            await UnprotectedRarifyIsExecuted();
            Assert.AreEqual(0, _session.Character.InventoryService.CountItem(ChampionAmuletVNum));
            var worn = _session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear);
            Assert.IsNotNull(worn);
            Assert.AreEqual(2, worn.ItemInstance.DurabilityPoint);
            TheLegendaryOptionsShouldHaveBeenRolledForRare_(8);
            NoExpiredAmuletMessageShouldBeSent();

            await UnprotectedRarifyIsExecuted();
            Assert.AreEqual(1, worn.ItemInstance.DurabilityPoint);
            NoExpiredAmuletMessageShouldBeSent();

            await UnprotectedRarifyIsExecuted();
            Assert.IsNull(_session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear));
            TheExpiredAmuletMessageShouldBeSent();
        }

        private static Item StackableAmuletItem(short vnum, ItemEffectType effect) => new()
        {
            VNum = vnum,
            Type = NoscorePocketType.Main,
            ItemType = ItemType.Main,
            ItemSubType = 0,
            EquipmentSlot = EquipmentType.Amulet,
            Effect = effect,
            EffectValue = 3,
        };

        private void ActivateStackableMainAmulet(short vnum, ItemEffectType effect, short amount)
        {
            World.WorldConfiguration.Value.BackpackSize = Math.Max(World.WorldConfiguration.Value.BackpackSize, (byte)10);
            var item = StackableAmuletItem(vnum, effect);
            var stack = InventoryItemInstance.Create(new ItemInstance(item) { Amount = amount }, _session.Character.CharacterId);
            stack.Type = NoscorePocketType.Main;
            stack.Slot = 2;
            _session.Character.InventoryService[stack.ItemInstanceId] = stack;

            var proxy = NosCore.GameObject.Services.EquipmentService.StackableAmuletExtensions
                .CreateStackableAmuletProxy(item, _session.Character.CharacterId);
            proxy.Type = NoscorePocketType.Wear;
            proxy.Slot = (short)EquipmentType.Amulet;
            _session.Character.InventoryService[proxy.ItemInstanceId] = proxy;
        }
        // --- Givens ---

        private const short ChampionAmuletVNum = 4262;
        private const int FreshAmuletUses = 5;

        private void MinRareOnNpcUpgradeIs_(byte floor) => World.WorldConfiguration.Value.MinRareOnNpcUpgrade = floor;

        private void MaxAutoRarifyRoundsIs_(int rounds) => World.WorldConfiguration.Value.MaxAutoRarifyRounds = rounds;

        private void OverlayTargetRareIs_(sbyte rare)
        {
            _session.AutoBet.TargetRare = rare;
            _session.AutoBet.TargetRareSpecified = true;
        }

        private void RareLockIsOn()
        {
            _session.AutoBet.RareLockActive = true;
            _session.AutoBet.TargetRare = 8;
            _session.AutoBet.TargetRareSpecified = true;
        }

        private void TheFirstPageRequiresWeaponDamage()
        {
            _session.AutoBet.Pages[0].Rows[0].Level = 3;
            _session.AutoBet.Pages[0].Rows[0].Type = 1;
            _session.AutoBet.Pages[0].Rows[0].MinValue = 10;
        }

        private void TheGearAlreadyHas_(byte level, byte type, int value) =>
            _shellOptions.Setup(s => s.Load(It.IsAny<Guid>())).Returns(
            [
                new EquipmentOptionDto { Level = level, Type = type, Value = value },
            ]);

        private void TheLoadedShellShouldStay_(byte level, byte type, int value)
        {
            var options = _shellOptions.Object.Load(_wearable.ItemInstance.Id);
            Assert.AreEqual(1, options.Count);
            Assert.AreEqual(level, options[0].Level);
            Assert.AreEqual(type, options[0].Type);
            Assert.AreEqual(value, options[0].Value);
            _shellOptions.Verify(s => s.ReplaceAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<EquipmentOptionDto>>()), Times.Never);
        }


        private void AutoRefillIsEnabledFor_(short vnum)
        {
            World.WorldConfiguration.Value.AutoRefillAmuletVNums = new List<short> { vnum };
            var generation = World.Freeze<Mock<IItemGenerationService>>();
            generation.Setup(g => g.Create(ChampionAmuletVNum)).Returns(() => new WearableInstance(
                new Item
                {
                    VNum = ChampionAmuletVNum,
                    Type = NoscorePocketType.Equipment,
                    ItemType = ItemType.Jewelery,
                    EquipmentSlot = EquipmentType.Amulet,
                    Effect = ItemEffectType.RandomHeroic,
                    EffectValue = FreshAmuletUses,
                },
                new Mock<ILogger<WearableInstance>>().Object, World.LogLanguageLocalizer)
            {
                ItemVNum = ChampionAmuletVNum,
                Amount = 1,
                DurabilityPoint = FreshAmuletUses,
            });
            _unprotected = World.Create<RarifyOperation>();
            _protected = World.Create<RarifyProtectedOperation>();
        }

        private void WearableAtRarity_(sbyte rare) => PlaceWearable(rare, EquipmentType.Armor);

        private void ChampionWearableAtRarity_(sbyte rare)
        {
            PlaceWearable(rare, EquipmentType.Armor);
            _wearable.ItemInstance.Item.IsHeroic = true;
        }

        private void AmuletWith_UsesIsWorn_(ItemEffectType effect, int uses) => WearAmulet(effect, uses, false);

        private void EventAmuletWith_UsesIsWorn_(ItemEffectType effect, int uses) => WearAmulet(effect, uses, true);

        private void TheItemIsBoundToCharacter_(long characterId) => _wearable.ItemInstance.BoundCharacterId = characterId;

        private void TheItemIsBoundToTheGambler() => _wearable.ItemInstance.BoundCharacterId = _session.Character.CharacterId;

        private void ListedAmuletWith_UsesIsWorn_(ItemEffectType effect, int uses) =>
            WearAmulet(effect, uses, false, ChampionAmuletVNum);

        private void WearAmulet(ItemEffectType effect, int uses, bool onlyForBoundItems, short vnum = 282)
        {
            var item = new Item
            {
                VNum = vnum,
                Type = NoscorePocketType.Equipment,
                ItemType = ItemType.Fashion,
                EquipmentSlot = EquipmentType.Amulet,
                Effect = effect,
                EffectValue = 3,
                OnlyForBoundItems = onlyForBoundItems,
            };
            var amulet = InventoryItemInstance.Create(
                new WearableInstance(item, new Mock<ILogger<WearableInstance>>().Object, World.LogLanguageLocalizer)
                {
                    DurabilityPoint = uses,
                },
                _session.Character.CharacterId);
            amulet.Slot = (short)EquipmentType.Amulet;
            amulet.Type = NoscorePocketType.Wear;
            _session.Character.InventoryService[amulet.ItemInstanceId] = amulet;
        }

        private void RingAtRarity_(sbyte rare) => PlaceWearable(rare, EquipmentType.Ring);

        private void LegendaryRefillIsEnabled()
        {
            World.WorldConfiguration.Value.AutoRefillAmuletVNums = new List<short> { LegendaryAmuletVNum };
            var generation = World.Freeze<Mock<IItemGenerationService>>();
            generation.Setup(g => g.Create(LegendaryAmuletVNum)).Returns(() => new WearableInstance(
                LegendaryAmuletItem(), new Mock<ILogger<WearableInstance>>().Object, World.LogLanguageLocalizer)
            {
                ItemVNum = LegendaryAmuletVNum,
                Amount = 1,
                DurabilityPoint = 3,
            });
            _unprotected = World.Create<RarifyOperation>();
            _protected = World.Create<RarifyProtectedOperation>();
        }

        private void TheExpiredAmuletMessageShouldBeSent() => Assert.IsTrue(_result
            .OfType<NosCore.Packets.ServerPackets.Chats.SayiPacket>().Any(s => s.Message == Game18NConstString.AmuletExpired));

        private void NoExpiredAmuletMessageShouldBeSent() => Assert.IsFalse(_result
            .OfType<NosCore.Packets.ServerPackets.Chats.SayiPacket>().Any(s => s.Message == Game18NConstString.AmuletExpired));

        private static Item LegendaryAmuletItem() => new()
        {
            VNum = LegendaryAmuletVNum,
            Type = NoscorePocketType.Equipment,
            ItemType = ItemType.Jewelery,
            EquipmentSlot = EquipmentType.Amulet,
            Effect = ItemEffectType.LegendaryAwakeningAmulet,
            EffectValue = 3,
        };

        private void LegendaryAmuletWith_UsesIsWorn_(int uses) =>
            WearAmulet(ItemEffectType.LegendaryAwakeningAmulet, uses, false, LegendaryAmuletVNum);

        private void StackableLegendaryAmuletWith_Items(short amount) =>
            ActivateStackableMainAmulet(LegendaryAmuletVNum, ItemEffectType.LegendaryAwakeningAmulet, amount);

        private void TheLegendaryAmuletShouldHave_UsesLeft(int uses) => TheAmuletShouldHave_UsesLeft(uses);

        private void NoLegendaryAmuletShouldBeCarried() => NoAmuletShouldBeWorn();

        private void TheLegendaryOptionsShouldNotHaveBeenRolled() =>
            _legendary.Verify(l => l.ApplyAsync(It.IsAny<WearableInstance>(), It.IsAny<sbyte>(), It.IsAny<bool>()), Times.Never);

        private void TheLegendaryOptionsShouldHaveBeenRolledForRare_(sbyte rare) =>
            _legendary.Verify(l => l.ApplyAsync(
                It.Is<WearableInstance>(w => w == _wearable.ItemInstance), rare, It.IsAny<bool>()), Times.Once);
        private void RarityAmuletIsCarried_(ItemEffectType effect)
        {
            var item = new Item
            {
                VNum = RarityAmuletVNum,
                Type = NoscorePocketType.Equipment,
                ItemType = ItemType.Fashion,
                EquipmentSlot = EquipmentType.Amulet,
                Effect = effect,
            };
            var amulet = InventoryItemInstance.Create(
                new WearableInstance(item, new Mock<ILogger<WearableInstance>>().Object, World.LogLanguageLocalizer),
                _session.Character.CharacterId);
            amulet.Slot = 1;
            amulet.Type = NoscorePocketType.Equipment;
            _session.Character.InventoryService[amulet.ItemInstanceId] = amulet;
        }

        private void PlaceWearable(sbyte rare, EquipmentType slot)
        {
            var item = new Item
            {
                VNum = ArmorVNum,
                Type = NoscorePocketType.Equipment,
                ItemType = ItemType.Armor,
                EquipmentSlot = slot,
            };
            var wearable = new WearableInstance(item, new Mock<ILogger<WearableInstance>>().Object,
                World.LogLanguageLocalizer)
            {
                Rare = rare,
            };
            _wearable = InventoryItemInstance.Create(wearable, _session.Character.CharacterId);
            _wearable.Slot = 0;
            _wearable.Type = NoscorePocketType.Equipment;
            _session.Character.InventoryService[_wearable.ItemInstanceId] = _wearable;
        }

        private void SourceWearableHasPreExistingDefenseStats()
        {
            var wearable = (WearableInstance)_wearable.ItemInstance;
            wearable.CloseDefence = 50;
            wearable.DistanceDefence = 50;
            wearable.MagicDefence = 50;
        }

        private void MaterialsInInventory()
        {
            AddStack(CellonVNum, 100, slot: 0);
            AddStack(ScrollVNum, 5, slot: 1);
        }

        private void CellonInInventoryNoScroll() => AddStack(CellonVNum, 100, slot: 0);

        private void CellonInInventory_(short amount) => AddStack(CellonVNum, amount, slot: 0);

        private void AddStack(short vnum, short amount, short slot)
        {
            var inst = InventoryItemInstance.Create(
                new ItemInstanceForTest(vnum) { Amount = amount },
                _session.Character.CharacterId);
            inst.Slot = slot;
            inst.Type = NoscorePocketType.Main;
            _session.Character.InventoryService[inst.ItemInstanceId] = inst;
        }

        private void CharacterHasGold_(long gold) => _session.Character.Gold = gold;

        private void NextRollWillBe_(double roll) => _random.Setup(r => r.NextDouble()).Returns(roll);

        private void NextRollsWillBe_(double first, double second) => NextRollsAre_([first, second]);

        private void NextRollsAre_(double[] rolls)
        {
            var queue = new Queue<double>(rolls);
            _random.Setup(r => r.NextDouble()).Returns(() => queue.Count > 1 ? queue.Dequeue() : queue.Peek());
        }

        // --- Whens ---

        private async Task ChosenGearIsMovedThenRarified()
        {
            _session.OverlayGearId = _wearable.ItemInstance.Id;
            _wearable.Slot = 3;
            _result = await _unprotected.ExecuteAsync(_session, BuildPacket(UpgradePacketType.RarifyItem));
        }

        private async Task ChosenGearIsRemovedThenRarified()
        {
            _session.OverlayGearId = _wearable.ItemInstance.Id;
            _session.Character.InventoryService.DeleteById(_wearable.ItemInstanceId);
            _result = await _unprotected.ExecuteAsync(_session, BuildPacket(UpgradePacketType.RarifyItem));
        }

        private async Task UnprotectedRarifyIsExecuted() => _result = await _unprotected.ExecuteAsync(
            _session, BuildPacket(UpgradePacketType.RarifyItem));

        private async Task ProtectedRarifyIsExecuted() => _result = await _protected.ExecuteAsync(
            _session, BuildPacket(UpgradePacketType.RarifyItemProtected));

        private static UpgradePacket BuildPacket(UpgradePacketType type) => new()
        {
            UpgradeType = type,
            InventoryType = PocketType.Equipment,
            Slot = 0,
        };

        // --- Thens ---

        private void WearableRarityShouldBe_(sbyte expected) =>
            Assert.AreEqual(expected, ((WearableInstance)_session.Character.InventoryService
                .LoadBySlotAndType(0, NoscorePocketType.Equipment).NotNull().ItemInstance).Rare);

        private void WearableShouldNotBeFixed() =>
            Assert.AreNotEqual(true, ((WearableInstance)_session.Character.InventoryService
                .LoadBySlotAndType(0, NoscorePocketType.Equipment).NotNull().ItemInstance).IsFixed);

        private void SourceSlotShouldBeEmpty() =>
            Assert.IsNull(_session.Character.InventoryService.LoadBySlotAndType(0, NoscorePocketType.Equipment));

        private void TheArmourShouldSpend_RarityPointsOnDefenceAndDodge(int points)
        {
            var armour = (WearableInstance)_session.Character.InventoryService
                .LoadBySlotAndType(0, NoscorePocketType.Equipment).NotNull().ItemInstance;
            Assert.AreEqual(points, armour.CloseDefence + armour.DefenceDodge);
            Assert.AreEqual(armour.CloseDefence, armour.DistanceDefence);
            Assert.AreEqual(armour.CloseDefence, armour.MagicDefence);
            Assert.AreEqual(armour.DefenceDodge, armour.DistanceDefenceDodge);
        }

        private InventoryItemInstance? WornAmulet() =>
            _session.Character.InventoryService.LoadBySlotAndType(EquipmentType.Amulet, NoscorePocketType.Wear);

        private void TheAmuletShouldHave_UsesLeft(int uses) =>
            Assert.AreEqual(uses, WornAmulet().NotNull().ItemInstance.DurabilityPoint);

        private void NoAmuletShouldBeWorn() => Assert.IsNull(WornAmulet());

        private void TheWearableShouldBeBoundToTheGambler() =>
            Assert.AreEqual(_session.Character.CharacterId, _wearable.ItemInstance.BoundCharacterId);

        private void TheAmuletBuffShouldShow_Of_Uses(int remaining, int max)
        {
            var buff = _result.OfType<NosCore.Packets.ServerPackets.Battle.BfPacket>()
                .Last(p => p.Buff?.BuffId == NosCore.GameObject.Services.EquipmentService.EquipmentPackets.AmuletBuffCardId)
                .Buff.NotNull();
            Assert.AreEqual(remaining, buff.ChargeValue);
            Assert.AreEqual(max, buff.Duration);
        }

        private void TheWornAmuletShouldBeBoundToTheGambler() =>
            Assert.AreEqual(_session.Character.CharacterId, WornAmulet().NotNull().ItemInstance.BoundCharacterId);

        private void TheResultShouldRefreshTheEquipment() =>
            Assert.IsTrue(_result.OfType<NosCore.Packets.ServerPackets.Inventory.EquipPacket>().Any());

        private int CarriedRarityAmulets() => _session.Character.InventoryService.GetAll()
            .Count(i => i.ItemInstance.Item.VNum == RarityAmuletVNum);

        private void NoRarityAmuletShouldBeCarried() => Assert.AreEqual(0, CarriedRarityAmulets());

        private void TheRarityAmuletShouldStillBeCarried() => Assert.AreEqual(1, CarriedRarityAmulets());

        private void TheResultShouldSay_(Game18NConstString message) =>
            Assert.AreEqual(message, _result.OfType<MsgiPacket>().Single().Message);

        private void TheChatLineShouldCarryTheRarity_(long rare)
        {
            var say = _result.OfType<NosCore.Packets.ServerPackets.Chats.SayiPacket>().Single();
            Assert.AreEqual(Game18NConstString.GambleSuccessful, say.Message);
            Assert.AreEqual(rare, say.Game18NArguments[0]);
        }

        private void TheRefusalShouldBe_(Game18NConstString message) =>
            Assert.AreEqual(message, _result.OfType<MsgiPacket>().Single().Message);

        private void TheRefusalPacketsShouldBe_(Game18NConstString message)
        {
            Assert.AreEqual(2, _result.Count);
            PacketAssert.AreEqual(new MsgiPacket { Type = MessageType.Default, Message = message }, _result[0] as MsgiPacket);
            PacketAssert.AreEqual(new ShopEndPacket { Type = ShopEndPacketType.CloseSubWindow }, _result[1] as ShopEndPacket);
        }

        private void CellonRemainingShouldBe_(short expected) =>
            Assert.AreEqual(expected, _session.Character.InventoryService.CountItem(CellonVNum));

        private void ScrollShouldHaveBeenConsumed() =>
            Assert.AreEqual(4, _session.Character.InventoryService.CountItem(ScrollVNum));

        private void GoldShouldBe_(long expected) => Assert.AreEqual(expected, _session.Character.Gold);

        private void TheStopReasonShouldBe_(string expected) =>
            Assert.AreEqual(expected, _session.AutoBet.Run.StopReason);

        private void LegendaryScrollsShouldRemain_(int expected) =>
            Assert.AreEqual(expected, _session.Character.InventoryService.CountItem(LegendaryAmuletVNum));

        private void TheSegmentShouldHaveUsed_Scrolls(int expected) =>
            Assert.AreEqual(expected, _session.AutoBet.Run.SegmentScrollsUsed);

        private void NoPacketsShouldHaveBeenReturned() => Assert.AreEqual(0, _result?.Count ?? 0);

        private void ExactlyOneShopEndShouldBeReturned() => Assert.AreEqual(1, _result.OfType<ShopEndPacket>().Count());

        private void NoRejectionShouldBeReturned() => Assert.AreEqual(0, _result.OfType<NosCore.Packets.ServerPackets.UI.InfoiPacket>().Count());

        private void SingleRejectionPacketShouldBeReturned() => Assert.AreEqual(1, _result?.Count ?? 0);

        private sealed class ItemInstanceForTest(short vnum) : NosCore.Data.Dto.ItemInstanceDto, IItemInstance
        {
            public new Guid Id { get; set; } = Guid.NewGuid();
            public new short ItemVNum { get; set; } = vnum;
            public Item Item { get; set; } = new() { VNum = vnum, Type = NoscorePocketType.Main };
            public object Clone() => MemberwiseClone();
        }
    }
}
