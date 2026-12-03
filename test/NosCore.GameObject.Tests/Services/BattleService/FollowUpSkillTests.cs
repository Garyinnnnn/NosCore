//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Arch.Core;
using AutoFixture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using NodaTime;
using NosCore.Data.Dto;
using NosCore.Data.Enumerations.Battle;
using NosCore.Data.Enumerations.Buff;
using NosCore.Data.StaticEntities;
using NosCore.GameObject.Ecs;
using NosCore.GameObject.Ecs.Interfaces;
using NosCore.GameObject.Ecs.Systems;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.GameObject.Services.BattleService;
using NosCore.GameObject.Services.BattleService.Model;
using NosCore.Packets.Enumerations;
using NosCore.Packets.ServerPackets.Battle;
using NosCore.Packets.ServerPackets.Quicklist;
using NosCore.Tests.Shared;
using SpecLight;

namespace NosCore.GameObject.Tests.Services.BattleService
{
    // 以弓手 SP6 猛禽突襲（1115，CastId 1）→ 死亡弩擊彈（1127，CastId 13，BCard 68/11 100%）
    // 及多段連鎖 快速裝填（1122，CastId 8）→ 螺旋一擊彈（1125，CastId 11）→ 螺旋連擊彈（1126，CastId 12）驗證後續技能機制。
    [TestClass]
    public class FollowUpSkillTests
    {
        private const short FalconAssault = 1115;
        private const short DeathShot = 1127;
        private const short QuickReload = 1122;
        private const short SpiralShot = 1125;
        private const short SpiralCombo = 1126;
        private const short OtherSkill = 1116;
        private const short BasicAttack = 1114;

        private const short FalconAssaultCastId = 1;
        private const short DeathShotCastId = 13;
        private const short QuickReloadCastId = 8;
        private const short SpiralShotCastId = 11;
        private const short SpiralComboCastId = 12;
        private const short OtherSkillCastId = 2;
        private const short BasicAttackCastId = 0;

        private TestWorld World;
        private ClientSession _session;
        private int _chance = 100;
        private bool _castsRefused;
        private readonly List<Entity> _expired = new();

        private PlayerComponentBundle Player => _session.Character;

        [TestInitialize]
        public async Task SetupAsync()
        {
            World = await TestWorld.CreateAsync();
            _session = await World.CreateSessionAsync();
            var player = Player;
            player.UseSp = true;
            player.Morph = 21;
            Learn(BasicAttack, BasicAttackCastId);
            Learn(FalconAssault, FalconAssaultCastId);
            Learn(DeathShot, DeathShotCastId);
            Learn(OtherSkill, OtherSkillCastId);
            Learn(QuickReload, QuickReloadCastId);
            Learn(SpiralShot, SpiralShotCastId);
            Learn(SpiralCombo, SpiralComboCastId);

            var catalog = World.Freeze<Mock<INpcCombatCatalog>>();
            catalog.Setup(c => c.GetSkillBCards(FalconAssault))
                .Returns(() => new[] { FollowUpCard(_chance, DeathShot) });
            catalog.Setup(c => c.GetSkillBCards(QuickReload))
                .Returns(() => new[] { FollowUpCard(100, SpiralShot) });
            catalog.Setup(c => c.GetSkillBCards(SpiralShot))
                .Returns(() => new[] { FollowUpCard(100, SpiralCombo) });
            catalog.Setup(c => c.GetSkillBCards(SpiralCombo))
                .Returns(() => new[] { FollowUpCard(100, SpiralShot) });
        }

        [TestMethod]
        public async Task ACastOffersItsFollowUpSkill()
        {
            await new Spec("施放猛禽突襲並通過機率判定時，應開放死亡弩擊彈並送出 mslot 與快捷列換圖示")
                .Given(Skill_IsOnTheQuicklistAt__, FalconAssaultCastId, (short)1, (short)1)
                .WhenAsync(FalconAssaultHasBeenCast)
                .Then(FollowUpSkill_ShouldBeOffered, DeathShot)
                .And(TheFollowUp_ShouldBeAnnounced, DeathShot)
                .And(TheQuicklistIconAt__ShouldShowCastId_WhileKeeping_, (short)1, (short)1, DeathShotCastId, FalconAssaultCastId)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AFailedRollOffersNothing()
        {
            await new Spec("機率判定失敗時不應開放後續技能")
                .Given(TheFollowUpChanceIs_Percent, 20)
                .And(TheRollIs_, 20)
                .WhenAsync(FalconAssaultHasBeenCast)
                .Then(NothingShouldBeOffered)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AnUnlearnedFollowUpIsNotOffered()
        {
            await new Spec("角色未學會後續技能時不應開放")
                .Given(ThePlayerHasForgotten_, DeathShot)
                .WhenAsync(FalconAssaultHasBeenCast)
                .Then(NothingShouldBeOffered)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task TheFollowUpCannotBeCastOnItsOwn()
        {
            await new Spec("未經前置技能觸發時直接施放後續技能應被拒絕")
                .WhenAsync(ThePlayerCasts_, DeathShotCastId)
                .Then(TheCastShouldBeRefused)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task TheOfferedFollowUpCanBeCast()
        {
            await new Spec("有效窗內施放已開放的後續技能應放行，並先收回狀態與還原快捷列")
                .GivenAsync(FalconAssaultHasBeenCast)
                .WhenAsync(ThePlayerCasts_, DeathShotCastId)
                .Then(TheCastShouldGoThrough)
                .And(NothingShouldBeOffered)
                .And(TheChanceShouldBeShownOver)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task AnotherSkillTakesTheChanceBack()
        {
            await new Spec("施放其他技能時應收回後續技能機會並還原快捷列")
                .GivenAsync(FalconAssaultHasBeenCast)
                .WhenAsync(ThePlayerCasts_, OtherSkillCastId)
                .Then(TheCastShouldGoThrough)
                .And(NothingShouldBeOffered)
                .And(TheChanceShouldBeShownOver)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task TheBasicAttackKeepsTheChance()
        {
            await new Spec("施放普攻不應清除現有的後續技能機會")
                .GivenAsync(FalconAssaultHasBeenCast)
                .WhenAsync(ThePlayerCasts_, BasicAttackCastId)
                .Then(TheCastShouldGoThrough)
                .And(FollowUpSkill_ShouldBeOffered, DeathShot)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task TheChanceRunsOut()
        {
            await new Spec("超過 5 秒後後續技能應被收回一次，之後不可再施放")
                .GivenAsync(FalconAssaultHasBeenCast)
                .And(_SecondsPass, 5)
                .When(TheExpiredFollowUpsAreTaken)
                .Then(ThePlayerShouldBeAmongTheExpired_Times, 1)
                .And(NothingShouldBeOffered)
                .AndAsync(ThePlayerCasts_, DeathShotCastId)
                .And(TheCastShouldBeRefused)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task TheChanceLastsFiveSeconds()
        {
            await new Spec("5 秒內後續技能機會仍有效")
                .GivenAsync(FalconAssaultHasBeenCast)
                .And(_SecondsPass, 4)
                .When(TheExpiredFollowUpsAreTaken)
                .Then(ThePlayerShouldBeAmongTheExpired_Times, 0)
                .And(FollowUpSkill_ShouldBeOffered, DeathShot)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ChainedFollowUpKeepsSwappingTheOriginQuicklistSlot()
        {
            // 多段連鎖（1122→1125→1126）：第二段觸發 1126 時，仍應替換快捷列上原本 1122（CastId 8）那一格。
            Skill_IsOnTheQuicklistAt__(QuickReloadCastId, 0, 3);

            await Service.OfferAsync(Player, Skill(QuickReload, QuickReloadCastId, new[] { FollowUpCard(100, SpiralShot) }));
            FollowUpSkill_ShouldBeOffered(SpiralShot);
            TheQuicklistIconAt__ShouldShowCastId_WhileKeeping_(0, 3, SpiralShotCastId, QuickReloadCastId);

            await ThePlayerCasts_(SpiralShotCastId);
            TheCastShouldGoThrough();

            _session.LastPackets.Clear();
            await Service.OfferAsync(Player, Skill(SpiralShot, SpiralShotCastId, new[] { FollowUpCard(100, SpiralCombo) }));
            FollowUpSkill_ShouldBeOffered(SpiralCombo);
            TheFollowUp_ShouldBeAnnounced(SpiralCombo);
            TheQuicklistIconAt__ShouldShowCastId_WhileKeeping_(0, 3, SpiralComboCastId, QuickReloadCastId);
        }

        [TestMethod]
        public async Task ARefusedFollowUpIsCancelledBeforeItLands()
        {
            await new Spec("後續技能規則拒絕施放時，BattleService 應取消施放且不結算命中")
                .Given(TheFollowUpRuleRefusesEveryCast)
                .WhenAsync(ThePlayerAttacksAMonsterWithCastId_, DeathShotCastId)
                .Then(TheBattleShouldHaveRefusedTheCast)
                .And(ACancelShouldBeSentForCastId_, (long)DeathShotCastId)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task ALandedCastOffersItsFollowUp()
        {
            await new Spec("命中完成後 BattleService 應交由後續技能服務觸發下一招")
                .WhenAsync(ThePlayerAttacksAMonsterWithCastId_, FalconAssaultCastId)
                .Then(TheFollowUpRuleShouldHaveSeenSkill_, FalconAssault)
                .ExecuteAsync();
        }

        [TestMethod]
        public async Task StunnedCastDoesNotClearExistingFollowUpOffer()
        {
            // 暈眩狀態下嘗試施放其他技能應在 RefusesFollowUpAsync 前就被擋下，不得誤清已觸發的後續技能資格。
            await FalconAssaultHasBeenCast();
            FollowUpSkill_ShouldBeOffered(DeathShot);

            var monster = Player.MapInstance.SpawnMonster(new NpcMonsterDto { NpcMonsterVNum = 1, MaxHp = 1000 }, 5, 5, false);
            var battle = CreateRealFollowUpBattleService(
                new Dictionary<long, SkillInfo>
                {
                    [OtherSkillCastId] = Skill(OtherSkill, OtherSkillCastId, Array.Empty<BCardDto>()),
                },
                stunned: true);

            _session.LastPackets.Clear();
            var accepted = await battle.Hit(Player, monster, new HitArguments { SkillId = OtherSkillCastId });

            Assert.IsFalse(accepted);
            FollowUpSkill_ShouldBeOffered(DeathShot);
            Assert.AreEqual(0, _session.LastPackets.OfType<MscPacket>().Count());
        }

        [TestMethod]
        public async Task CastOnDeadTargetDoesNotClearExistingFollowUpOffer()
        {
            // 對已死亡目標施放其他技能應在 CanAttack 階段即被拒絕，不得誤清既有後續技能機會。
            await FalconAssaultHasBeenCast();
            FollowUpSkill_ShouldBeOffered(DeathShot);

            var deadMonster = Player.MapInstance.SpawnMonster(new NpcMonsterDto { NpcMonsterVNum = 1, MaxHp = 1000 }, 5, 5, false);
            deadMonster.IsAlive = false;
            var battle = CreateRealFollowUpBattleService(
                new Dictionary<long, SkillInfo>
                {
                    [OtherSkillCastId] = Skill(OtherSkill, OtherSkillCastId, Array.Empty<BCardDto>()),
                });

            _session.LastPackets.Clear();
            var accepted = await battle.Hit(Player, deadMonster, new HitArguments { SkillId = OtherSkillCastId });

            Assert.IsFalse(accepted);
            FollowUpSkill_ShouldBeOffered(DeathShot);
            Assert.AreEqual(0, _session.LastPackets.OfType<MscPacket>().Count());
        }

        [TestMethod]
        public async Task SupportCastOnEnemyDoesNotClearExistingFollowUpOffer()
        {
            // 對敵對怪物誤放友方支援技時，應在受術目標合法性檢查前擋下，不得誤清既有後續技能機會。
            await FalconAssaultHasBeenCast();
            FollowUpSkill_ShouldBeOffered(DeathShot);

            var monster = Player.MapInstance.SpawnMonster(new NpcMonsterDto { NpcMonsterVNum = 1, MaxHp = 1000 }, 5, 5, false);
            var allySupportSkill = new SkillInfo(OtherSkill, OtherSkillCastId, 0, 0, 0, 0, 0,
                TargetHitType.SingleTargetHit, 10, 0, SkillReach.AllySkill, 0, 0, 0, Array.Empty<BCardDto>(), Kind: SkillKind.Support);
            var battle = CreateRealFollowUpBattleService(new Dictionary<long, SkillInfo> { [OtherSkillCastId] = allySupportSkill });

            _session.LastPackets.Clear();
            var accepted = await battle.Hit(Player, monster, new HitArguments { SkillId = OtherSkillCastId });

            Assert.IsFalse(accepted);
            FollowUpSkill_ShouldBeOffered(DeathShot);
            Assert.AreEqual(0, _session.LastPackets.OfType<MscPacket>().Count());
        }

        [TestMethod]
        public async Task StunnedHitAreaDoesNotClearExistingFollowUpOffer()
        {
            // 暈眩狀態下嘗試施放地面範圍技時，不得誤清既有後續技能機會。
            await FalconAssaultHasBeenCast();
            FollowUpSkill_ShouldBeOffered(DeathShot);

            var groundSkill = new SkillInfo(OtherSkill, OtherSkillCastId, 0, 0, 0, 0, 0,
                TargetHitType.ZoneHit, 10, 3, SkillReach.GroundSkill, 0, 0, 0, Array.Empty<BCardDto>());
            var battle = CreateRealFollowUpBattleService(
                new Dictionary<long, SkillInfo> { [OtherSkillCastId] = groundSkill },
                stunned: true);

            _session.LastPackets.Clear();
            var accepted = await battle.HitArea(Player, 5, 5, new HitArguments { SkillId = OtherSkillCastId });

            Assert.IsFalse(accepted);
            FollowUpSkill_ShouldBeOffered(DeathShot);
            Assert.AreEqual(0, _session.LastPackets.OfType<MscPacket>().Count());
        }

        [TestMethod]
        public async Task AllMissedAttackDoesNotOfferFollowUpAndClearsStaleChain()
        {
            // 攻擊技能全部 Miss 時不得觸發 OfferAsync，且應清除殘留連擊原格與次數。
            var player = Player;
            player.FollowUpOriginCastId = QuickReloadCastId;
            player.FollowUpTimesUsed = 1;

            var monster = player.MapInstance.SpawnMonster(new NpcMonsterDto { NpcMonsterVNum = 1, MaxHp = 1000 }, 5, 5, false);
            var battle = CreateRealFollowUpBattleService(
                new Dictionary<long, SkillInfo>
                {
                    [FalconAssaultCastId] = Skill(FalconAssault, FalconAssaultCastId, new[] { FollowUpCard(100, DeathShot) }),
                },
                hitOutcomes: new[] { new HitOutcome(HitStatus.Missed, 0, SuPacketHitMode.Miss, false) });

            _session.LastPackets.Clear();
            var accepted = await battle.Hit(player, monster, new HitArguments { SkillId = FalconAssaultCastId });

            Assert.IsTrue(accepted);
            NothingShouldBeOffered();
            Assert.AreEqual(0, Player.FollowUpOriginCastId);
            Assert.AreEqual(0, Player.FollowUpTimesUsed);
            Assert.AreEqual(0, _session.LastPackets.OfType<MslotPacket>().Count());
        }

        [TestMethod]
        public async Task AoeWithAtLeastOneLandedHitStillOffersFollowUp()
        {
            // 範圍攻擊部分目標 Miss、只要至少有一個目標命中，仍應觸發後續技能。
            var m1 = Player.MapInstance.SpawnMonster(new NpcMonsterDto { NpcMonsterVNum = 1, MaxHp = 1000 }, 5, 5, false);
            var m2 = Player.MapInstance.SpawnMonster(new NpcMonsterDto { NpcMonsterVNum = 1, MaxHp = 1000 }, 6, 5, false);
            var battle = CreateRealFollowUpBattleService(
                new Dictionary<long, SkillInfo>
                {
                    [FalconAssaultCastId] = new SkillInfo(FalconAssault, FalconAssaultCastId, 0, 0, 0, 0, 0,
                        TargetHitType.AoeTargetHit, 10, 3, SkillReach.TargetedSkill, 0, 0, 0,
                        new[] { FollowUpCard(100, DeathShot) }),
                },
                resolvedTargets: new IAliveEntity[] { m1, m2 },
                hitOutcomes: new[]
                {
                    new HitOutcome(HitStatus.Missed, 0, SuPacketHitMode.Miss, false),
                    new HitOutcome(HitStatus.Landed, 10, SuPacketHitMode.SuccessAttack, false),
                });

            _session.LastPackets.Clear();
            var accepted = await battle.Hit(Player, m1, new HitArguments { SkillId = FalconAssaultCastId });

            Assert.IsTrue(accepted);
            FollowUpSkill_ShouldBeOffered(DeathShot);
            TheFollowUp_ShouldBeAnnounced(DeathShot);
        }

        [TestMethod]
        public async Task SelfSupportSkillStillOffersFollowUpWithoutAttackHit()
        {
            // 非攻擊型自身支援技（例如 1122 快速裝填、1131 閃爍）無須 HitQueue 命中結算，仍應觸發後續技能。
            var quickReloadSkill = new SkillInfo(QuickReload, QuickReloadCastId, 0, 0, 0, 0, 0,
                TargetHitType.SingleTargetHit, 0, 0, SkillReach.SelfSkill, 0, 0, 0,
                new[] { FollowUpCard(100, SpiralShot) }, Kind: SkillKind.Support);
            var battle = CreateRealFollowUpBattleService(new Dictionary<long, SkillInfo> { [QuickReloadCastId] = quickReloadSkill });

            _session.LastPackets.Clear();
            var accepted = await battle.Hit(Player, Player, new HitArguments { SkillId = QuickReloadCastId });

            Assert.IsTrue(accepted);
            FollowUpSkill_ShouldBeOffered(SpiralShot);
            TheFollowUp_ShouldBeAnnounced(SpiralShot);
        }

        [TestMethod]
        public async Task SpiralComboAppliesAmbushPrepBuffsAndStopsLoopAfterSecondUse()
        {
            // 1126 螺旋連擊彈含 BCard 72/21（第 1 次套用 567 預備伏擊-1 並再開 1125；
            // 第 2 次套用 568 預備伏擊-2 並終止連擊，不可再循環開出 1125）。
            const short AmbushPrep1 = 567;
            const short AmbushPrep2 = 568;
            var card567 = new CardDto { CardId = AmbushPrep1, GroupId = 647, Level = 1, BuffType = BuffType.Good, Duration = 400 };
            var card568 = new CardDto { CardId = AmbushPrep2, GroupId = 647, Level = 2, BuffType = BuffType.Good, Duration = 400 };
            var cardCatalog = World.Freeze<Mock<ICardCatalog>>();
            cardCatalog.Setup(c => c.GetCard(AmbushPrep1)).Returns(card567);
            cardCatalog.Setup(c => c.GetCard(AmbushPrep2)).Returns(card568);
            cardCatalog.Setup(c => c.GetCardBCards(It.IsAny<short>())).Returns(Array.Empty<BCardDto>());

            var realBuffs = World.Create<BuffService>();
            World.Fixture.Inject<IBuffService>(realBuffs);

            var spiralComboCards = new[]
            {
                FollowUpCard(100, SpiralShot),
                FearTimesUsedCard(1, AmbushPrep1),
                FearTimesUsedCard(2, AmbushPrep2),
            };
            var service = World.Create<FollowUpSkillService>();

            // 1122 快速裝填 → 開放 1125
            await service.OfferAsync(Player, Skill(QuickReload, QuickReloadCastId, new[] { FollowUpCard(100, SpiralShot) }));
            FollowUpSkill_ShouldBeOffered(SpiralShot);

            // 第 1 次 1125 → 開放 1126
            Assert.IsFalse(await service.RefusesAsync(Player, SpiralShotCastId));
            await service.OfferAsync(Player, Skill(SpiralShot, SpiralShotCastId, new[] { FollowUpCard(100, SpiralCombo) }));
            FollowUpSkill_ShouldBeOffered(SpiralCombo);

            // 第 1 次 1126 → 獲得 567 預備伏擊-1、FollowUpTimesUsed == 1、並再次開放 1125
            Assert.IsFalse(await service.RefusesAsync(Player, SpiralComboCastId));
            await service.OfferAsync(Player, Skill(SpiralCombo, SpiralComboCastId, spiralComboCards));
            Assert.AreEqual(1, Player.FollowUpTimesUsed);
            Assert.AreEqual(QuickReloadCastId, Player.FollowUpOriginCastId);
            FollowUpSkill_ShouldBeOffered(SpiralShot);
            CollectionAssert.AreEqual(new[] { AmbushPrep1 }, realBuffs.GetActiveBuffs(Player).Select(b => b.CardId).ToArray());

            // 第 2 次 1125 → 開放 1126（保留 FollowUpTimesUsed == 1）
            Assert.IsFalse(await service.RefusesAsync(Player, SpiralShotCastId));
            Assert.AreEqual(1, Player.FollowUpTimesUsed);
            await service.OfferAsync(Player, Skill(SpiralShot, SpiralShotCastId, new[] { FollowUpCard(100, SpiralCombo) }));
            FollowUpSkill_ShouldBeOffered(SpiralCombo);

            // 第 2 次 1126 → 獲得 568 預備伏擊-2（取代同組 567）、終止連擊不再開放 1125、狀態清零
            Assert.IsFalse(await service.RefusesAsync(Player, SpiralComboCastId));
            await service.OfferAsync(Player, Skill(SpiralCombo, SpiralComboCastId, spiralComboCards));
            Assert.AreEqual(0, Player.FollowUpTimesUsed);
            Assert.AreEqual(0, Player.FollowUpOriginCastId);
            NothingShouldBeOffered();
            CollectionAssert.AreEqual(new[] { AmbushPrep2 }, realBuffs.GetActiveBuffs(Player).Select(b => b.CardId).ToArray());

            // 連擊已終止，不可再直接施放 1125
            Assert.IsTrue(await service.RefusesAsync(Player, SpiralShotCastId));
        }

        [TestMethod]
        public async Task SwitchingSkillOrExpiringResetsFollowUpTimesUsed()
        {
            // 中途改放其他技能或逾時皆須將 FollowUpTimesUsed 歸零，避免殘留計數影響下一輪連擊。
            var cardCatalog = World.Freeze<Mock<ICardCatalog>>();
            cardCatalog.Setup(c => c.GetCard(567))
                .Returns(new CardDto { CardId = 567, GroupId = 647, Level = 1, BuffType = BuffType.Good, Duration = 400 });
            cardCatalog.Setup(c => c.GetCardBCards(It.IsAny<short>())).Returns(Array.Empty<BCardDto>());
            World.Fixture.Inject<IBuffService>(World.Create<BuffService>());

            var spiralComboCards = new[]
            {
                FollowUpCard(100, SpiralShot),
                FearTimesUsedCard(1, 567),
                FearTimesUsedCard(2, 568),
            };
            var service = World.Create<FollowUpSkillService>();

            await service.OfferAsync(Player, Skill(SpiralCombo, SpiralComboCastId, spiralComboCards));
            Assert.AreEqual(1, Player.FollowUpTimesUsed);
            FollowUpSkill_ShouldBeOffered(SpiralShot);

            // 改放他技應清零
            Assert.IsFalse(await service.RefusesAsync(Player, OtherSkillCastId));
            Assert.AreEqual(0, Player.FollowUpTimesUsed);
            NothingShouldBeOffered();

            // 重新累積後逾時，TakeExpired 的 default 重設也應清零
            await service.OfferAsync(Player, Skill(SpiralCombo, SpiralComboCastId, spiralComboCards));
            Assert.AreEqual(1, Player.FollowUpTimesUsed);
            _SecondsPass(5);
            TheExpiredFollowUpsAreTaken();
            Assert.AreEqual(0, Player.FollowUpTimesUsed);
            NothingShouldBeOffered();
        }

        private static BCardDto FearTimesUsedCard(int times, short cardId) => new()
        {
            Type = BCardType.CardType.FearSkill, SubType = 21, FirstData = times, SecondData = cardId,
        };

        private GameObject.Services.BattleService.BattleService CreateRealFollowUpBattleService(
            IReadOnlyDictionary<long, SkillInfo> skills,
            bool stunned = false,
            IReadOnlyList<IAliveEntity>? resolvedTargets = null,
            IReadOnlyList<HitOutcome>? hitOutcomes = null)
        {
            var realFollowUp = World.Create<FollowUpSkillService>();
            World.Fixture.Inject<IFollowUpSkillService>(realFollowUp);
            World.Freeze<Mock<ISkillResolver>>()
                .Setup(s => s.Resolve(It.IsAny<IAliveEntity>(), It.IsAny<long>()))
                .Returns<IAliveEntity, long>((_, id) => skills.TryGetValue(id, out var info) ? info : null);
            World.Freeze<Mock<ITargetResolver>>()
                .Setup(r => r.Resolve(It.IsAny<IAliveEntity>(), It.IsAny<IAliveEntity>(), It.IsAny<SkillInfo>()))
                .Returns<IAliveEntity, IAliveEntity, SkillInfo>((_, target, _) => resolvedTargets ?? new[] { target });

            var outcomes = new Queue<HitOutcome>(hitOutcomes ?? new[]
            {
                new HitOutcome(HitStatus.Landed, 10, SuPacketHitMode.SuccessAttack, false),
            });
            _hitQueue = World.Freeze<Mock<IHitQueue>>();
            _hitQueue.Setup(q => q.EnqueueAsync(It.IsAny<HitRequest>()))
                .ReturnsAsync(() => outcomes.Count > 0
                    ? outcomes.Dequeue()
                    : new HitOutcome(HitStatus.Landed, 10, SuPacketHitMode.SuccessAttack, false));

            World.Freeze<Mock<IBattleStatsProvider>>()
                .Setup(s => s.GetStats(It.IsAny<IAliveEntity>()))
                .Returns(new CombatStats());
            var buffs = World.Freeze<Mock<IBuffService>>();
            buffs.Setup(b => b.HasEffect(It.IsAny<IAliveEntity>(), BCardEffect.SpecialAttackNoAttack))
                .Returns(stunned);
            return World.Create<GameObject.Services.BattleService.BattleService>();
        }

        private static BCardDto FollowUpCard(int chance, short followUp) => new()
        {
            Type = BCardType.CardType.MeditationSkill, SubType = 11, FirstData = chance, SecondData = followUp,
        };

        private void Learn(short vnum, short castId)
        {
            Player.Skills[vnum] = new CharacterSkill
            {
                SkillVNum = vnum,
                Skill = new SkillDto { SkillVNum = vnum, CastId = castId, SkillType = 1, Class = 52, UpgradeType = 21 },
            };
        }

        private static SkillInfo Skill(short vnum, short castId, IReadOnlyList<BCardDto> cards) =>
            new(vnum, castId, 0, 0, 0, 0, 0, TargetHitType.SingleTargetHit, 10, 2, SkillReach.TargetedSkill, 0, 0, 0, cards);

        private FollowUpSkillService Service => World.Create<FollowUpSkillService>();

        private void Skill_IsOnTheQuicklistAt__(short castId, short list, short slot) =>
            Player.QuicklistEntries.Add(new QuicklistEntryDto
            {
                Id = Guid.NewGuid(), CharacterId = Player.CharacterId, Type = (short)QSetType.Set,
                QuickListIndex = list, Slot = slot, IconType = 1, IconVNum = castId, Morph = Player.Morph,
            });

        private void TheFollowUpChanceIs_Percent(int chance) => _chance = chance;

        private void TheRollIs_(int roll) => World.Random.Setup(r => r.Next(0, 100)).Returns(roll);

        private void ThePlayerHasForgotten_(short vnum) => Player.Skills.TryRemove(vnum, out _);

        private Task FalconAssaultHasBeenCast() =>
            Service.OfferAsync(Player, Skill(FalconAssault, FalconAssaultCastId, new[] { FollowUpCard(_chance, DeathShot) }));

        private async Task ThePlayerCasts_(short castId)
        {
            _session.LastPackets.Clear();
            _castsRefused = await Service.RefusesAsync(Player, castId);
        }

        private void _SecondsPass(int seconds) => World.Clock.Advance(Duration.FromSeconds(seconds));

        private void TheExpiredFollowUpsAreTaken()
        {
            var system = new FollowUpSkillSystem();
            system.TakeExpired(Player.MapInstance.EcsWorld, World.Clock.GetCurrentInstant(), _expired);
            system.TakeExpired(Player.MapInstance.EcsWorld, World.Clock.GetCurrentInstant(), _expired);
        }

        private void FollowUpSkill_ShouldBeOffered(short expectedVnum) => Assert.AreEqual(expectedVnum, Player.FollowUpSkillVnum);

        private void TheFollowUp_ShouldBeAnnounced(short expectedVnum)
        {
            var mslot = _session.LastPackets.OfType<MslotPacket>().Single();
            Assert.AreEqual(expectedVnum, mslot.SkillCastId);
            Assert.AreEqual(KeyBind.SameKey, mslot.KeyId);
        }

        private void NothingShouldBeOffered() => Assert.AreEqual(0, Player.FollowUpSkillVnum);

        private void TheQuicklistIconAt__ShouldShowCastId_WhileKeeping_(short list, short slot, short shownCastId, short storedCastId)
        {
            var qset = _session.LastPackets.OfType<QsetClientPacket>().Single();
            Assert.AreEqual(list, qset.OriginQuickList);
            Assert.AreEqual(slot, qset.OriginQuickListSlot);
            var data = qset.Data;
            Assert.IsNotNull(data);
            Assert.AreEqual(QSetType.Set, data.Type);
            Assert.AreEqual((short)1, data.OriginQuickList);
            Assert.AreEqual(shownCastId, data.OriginQuickListSlot);
            Assert.AreEqual(storedCastId, Player.QuicklistEntries.Single().IconVNum, "資料庫／記憶體原本的快捷列項目應維持不變");
        }

        private void TheCastShouldBeRefused() => Assert.IsTrue(_castsRefused);

        private void TheCastShouldGoThrough() => Assert.IsFalse(_castsRefused);

        private void TheChanceShouldBeShownOver()
        {
            Assert.AreEqual(1, _session.LastPackets.OfType<MscPacket>().Count());
            Assert.AreEqual(2, _session.LastPackets.OfType<QSlotPacket>().Count());
        }

        private void ThePlayerShouldBeAmongTheExpired_Times(int times) =>
            Assert.AreEqual(times, _expired.Count(e => e == Player.Entity));

        private Mock<IFollowUpSkillService> _followUps;
        private Mock<IHitQueue> _hitQueue;
        private bool _hitAccepted;

        private void TheFollowUpRuleRefusesEveryCast() => FollowUps()
            .Setup(f => f.RefusesAsync(It.IsAny<PlayerComponentBundle>(), It.IsAny<long>()))
            .ReturnsAsync(true);

        private Mock<IFollowUpSkillService> FollowUps() => _followUps ??= World.Freeze<Mock<IFollowUpSkillService>>();

        private async Task ThePlayerAttacksAMonsterWithCastId_(short castId)
        {
            FollowUps();
            var monster = Player.MapInstance.SpawnMonster(new NpcMonsterDto { NpcMonsterVNum = 1, MaxHp = 1000 }, 5, 5, false);
            World.Freeze<Mock<ISkillResolver>>()
                .Setup(s => s.Resolve(It.IsAny<IAliveEntity>(), It.IsAny<long>()))
                .Returns<IAliveEntity, long>((_, id) => Skill(id == FalconAssaultCastId ? FalconAssault : DeathShot, (short)id,
                    Array.Empty<BCardDto>()));
            World.Freeze<Mock<ITargetResolver>>()
                .Setup(r => r.Resolve(It.IsAny<IAliveEntity>(), It.IsAny<IAliveEntity>(), It.IsAny<SkillInfo>()))
                .Returns<IAliveEntity, IAliveEntity, SkillInfo>((_, target, _) => new[] { target });
            _hitQueue = World.Freeze<Mock<IHitQueue>>();
            _hitQueue.Setup(q => q.EnqueueAsync(It.IsAny<HitRequest>()))
                .ReturnsAsync(new HitOutcome(HitStatus.Landed, 10, SuPacketHitMode.SuccessAttack, false));
            World.Freeze<Mock<IBattleStatsProvider>>()
                .Setup(s => s.GetStats(It.IsAny<IAliveEntity>()))
                .Returns(new CombatStats());
            World.Freeze<Mock<IBuffService>>();
            _session.LastPackets.Clear();
            _hitAccepted = await World.Create<GameObject.Services.BattleService.BattleService>()
                .Hit(Player, monster, new HitArguments { SkillId = castId });
        }

        private void TheBattleShouldHaveRefusedTheCast()
        {
            Assert.IsFalse(_hitAccepted);
            _hitQueue.Verify(q => q.EnqueueAsync(It.IsAny<HitRequest>()), Times.Never);
        }

        private void ACancelShouldBeSentForCastId_(long castId)
        {
            var cancel = _session.LastPackets.OfType<CancelPacket>().Single();
            Assert.AreEqual(CancelPacketType.CancelAutoAttack, cancel.Type);
            Assert.AreEqual(castId, cancel.TargetId);
        }

        private void TheFollowUpRuleShouldHaveSeenSkill_(short vnum)
        {
            Assert.IsTrue(_hitAccepted);
            _followUps.Verify(f => f.OfferAsync(It.IsAny<PlayerComponentBundle>(), It.Is<SkillInfo>(s => s.SkillVnum == vnum)),
                Times.Once);
        }
    }
}
