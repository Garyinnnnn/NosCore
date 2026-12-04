//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using NodaTime;
using NosCore.Algorithm.DodgeChanceService;
using NosCore.Algorithm.MonsterLevelDamageService;
using NosCore.Algorithm.UpgradeBonusService;
using NosCore.Data.Enumerations.Battle;
using NosCore.Data.Enumerations.Buff;
using NosCore.Data.StaticEntities;
using NosCore.GameObject.Ecs;
using NosCore.GameObject.Ecs.Interfaces;
using NosCore.GameObject.Services.BattleService;
using NosCore.GameObject.Services.BattleService.Model;
using NosCore.GameObject.Services.EquipmentService;
using NosCore.Packets.Enumerations;
using NosCore.Shared.Enumerations;
using NosCore.Tests.Shared;

namespace NosCore.GameObject.Tests.Services.BattleService
{
    [TestClass]
    public class AwakeningWeaponDamageTests
    {
        private static readonly SkillInfo RangedLightSkill = new(
            SkillVnum: 1000, CastId: 1, Cooldown: 10, AttackAnimation: 11, CastEffect: 0, Effect: 0,
            Type: 1, HitType: TargetHitType.SingleTargetHit, Range: 11, TargetRange: 0, TargetType: 1,
            Element: 3, Duration: 0, MpCost: 0, BCards: System.Array.Empty<BCardDto>());

        private static readonly SkillInfo MeleeLightSkill = RangedLightSkill with { Type = 0 };
        private static readonly SkillInfo MagicLightSkill = RangedLightSkill with { Type = 2 };

        private static DamageCalculator DeterministicCalculator(bool forceCrit = false)
        {
            var rng = new Mock<IRandomProvider>();
            // 迴避與暴擊判定皆以 NextDouble()*100 比較；forceCrit=false 時 0.99 必不暴擊，forceCrit=true 時 0.0 必暴擊且先給足命中避免迴避。
            rng.Setup(r => r.NextDouble()).Returns(forceCrit ? 0.0 : 0.99);
            // 取攻擊區間中位數，穩定比較不同武器傷害。
            rng.Setup(r => r.Next(It.IsAny<int>(), It.IsAny<int>()))
                .Returns((int min, int max) => (min + max - 1) / 2);
            return new DamageCalculator(rng.Object, new MonsterLevelDamageService(), new UpgradeBonusService(), new DodgeChanceService());
        }

        private static BCardDto Card(BCardEffect effect, short first, short second = 0) =>
            new() { Type = effect.Type(), SubType = effect.SubType(), FirstData = first, SecondData = second };

        private static async Task<CombatStats> ResolvePlayerStatsAsync(
            CharacterClassType cls,
            EquipmentStats gear,
            params BCardDto[] buffCards)
        {
            var character = (await (await TestWorld.CreateAsync()).CreateSessionAsync()).Character;
            character.Class = cls;
            character.Level = 99;
            character.HeroLevel = 99;

            var buffs = new Mock<IBuffService>();
            var active = buffCards.Length == 0
                ? new List<BuffInstance>()
                : new List<BuffInstance>
                {
                    new(CardId: 1, BuffType: BuffType.Good, Caster: null,
                        StartedAt: Instant.MinValue, ExpiresAt: Instant.MaxValue, BCards: buffCards),
                };
            buffs.Setup(b => b.GetActiveBuffs(It.IsAny<IAliveEntity>())).Returns(active);

            var equipment = new Mock<IEquipmentStatsService>();
            equipment.Setup(s => s.Resolve(It.IsAny<IAliveEntity>())).Returns(gear);

            return BattleStats.Provider(buffs.Object, equipment.Object).GetStats(character);
        }

        private static CombatStats DummyMonster() => new(
            Level: 99, HeroLevel: 90, Class: CharacterClassType.Adventurer, Morale: 99,
            MinHit: 500, MaxHit: 500, HitRate: 500, CriticalChance: 0, CriticalRate: 0, MeleeUpgrade: 0,
            MinDistance: 500, MaxDistance: 500, DistanceRate: 500, DistanceCriticalChance: 0, DistanceCriticalRate: 0, RangedUpgrade: 0,
            Element: 0, ElementRate: 0, ElementRateSp: 0,
            Defence: 800, DefenceRate: 0, DistanceDefence: 800, DistanceDefenceRate: 0, MagicDefence: 800,
            DefenceDodge: 0, DistanceDefenceDodge: 0, DefenceUpgrade: 8,
            FireResistance: 50, WaterResistance: 50, LightResistance: 50, DarkResistance: 50);

        [TestMethod]
        [DataRow(CharacterClassType.Swordsman, 1252, 1394, 276, 38, 1450, 1600, 43, (byte)0)]
        [DataRow(CharacterClassType.Archer, 1146, 1418, 259, 40, 1350, 1650, 45, (byte)1)]
        [DataRow(CharacterClassType.Mage, 1334, 1511, 324, 45, 1550, 1750, 50, (byte)2)]
        [DataRow(CharacterClassType.MartialArtist, 1264, 1400, 246, 40, 1450, 1600, 45, (byte)0)]
        public async Task Aw99MainWeaponOutdamagesAw90MainWeaponAcrossAllClasses(
            CharacterClassType cls,
            int aw90Min, int aw90Max, int aw90ElementAll, int aw90ResDown,
            int aw99Min, int aw99Max, int aw99ResDown,
            byte skillType)
        {
            // 以實際 Item.dat 基礎傷害、R8 稀有度加成（約 +380/+394）、+10 強化、80% 精靈與 SP 屬性倍率 100% 比較 Aw90 vs Aw99。
            var aw90Gear = EquipmentStats.None with
            {
                MinHit = aw90Min + 380,
                MaxHit = aw90Max + 380,
                HitRate = 1000,
                MainWeaponUpgrade = 10,
                Element = ElementType.Light,
                ElementRate = 80,
                SpecialistElementRate = 100,
                FairyWorn = true,
                BCards = new[]
                {
                    Card(BCardEffect.ElementAllIncreased, (short)aw90ElementAll),
                    Card(BCardEffect.EnemyElementResistanceAllDecreased, (short)aw90ResDown),
                },
            };
            var aw99Gear = EquipmentStats.None with
            {
                MinHit = aw99Min + 394,
                MaxHit = aw99Max + 394,
                HitRate = 1125,
                MainWeaponUpgrade = 10,
                Element = ElementType.Light,
                ElementRate = 80,
                SpecialistElementRate = 100,
                FairyWorn = true,
                BCards = new[]
                {
                    Card(BCardEffect.EnemyElementResistanceAllDecreased, (short)aw99ResDown),
                },
            };

            var aw90Stats = await ResolvePlayerStatsAsync(cls, aw90Gear);
            var aw99Stats = await ResolvePlayerStatsAsync(cls, aw99Gear);

            // 7/51 必須進入固定屬性攻擊力 ElementPower，不可膨脹百分比 ElementRate。
            Assert.AreEqual(80, aw90Stats.ElementRate);
            Assert.AreEqual(aw90ElementAll, aw90Stats.ElementPower);
            Assert.AreEqual(80, aw99Stats.ElementRate);
            Assert.AreEqual(0, aw99Stats.ElementPower);

            var skill = skillType switch
            {
                1 => RangedLightSkill,
                2 => MagicLightSkill,
                _ => MeleeLightSkill,
            };
            var calc = DeterministicCalculator(forceCrit: false);
            var target = DummyMonster();

            var aw90Damage = calc.Calculate(aw90Stats, target, skill).Damage;
            var aw99Damage = calc.Calculate(aw99Stats, target, skill).Damage;

            Assert.IsTrue(aw99Damage > aw90Damage,
                $"{cls} Aw99 傷害 ({aw99Damage}) 應高於 Aw90 ({aw90Damage})");
        }

        [TestMethod]
        public void SkillFlatElementPowerAddsToElementalDamageWithoutScalingBaseDamage()
        {
            var calc = DeterministicCalculator(forceCrit: false);
            var attacker = new CombatStats(
                Level: 99, HeroLevel: 99, Class: CharacterClassType.Archer, Morale: 99,
                MinHit: 1000, MaxHit: 1000, HitRate: 1000, CriticalChance: 0, CriticalRate: 0, MeleeUpgrade: 0,
                MinDistance: 0, MaxDistance: 0, DistanceRate: 0, DistanceCriticalChance: 0, DistanceCriticalRate: 0, RangedUpgrade: 0,
                Element: 3, ElementRate: 100, ElementRateSp: 0,
                Defence: 0, DefenceRate: 0, DistanceDefence: 0, DistanceDefenceRate: 0, MagicDefence: 0,
                DefenceDodge: 0, DistanceDefenceDodge: 0, DefenceUpgrade: 0,
                FireResistance: 0, WaterResistance: 0, LightResistance: 0, DarkResistance: 0,
                WeaponMinHit: 0, WeaponMaxHit: 0, IsPlayer: true);
            var defender = DummyMonster() with { DistanceDefence = 0, DefenceUpgrade = 0, LightResistance = 0 };

            var withoutSkillElement = calc.Calculate(attacker, defender, RangedLightSkill).Damage;
            var withSkillElement = calc.Calculate(attacker, defender, RangedLightSkill with
            {
                BCards = new[] { Card(BCardEffect.ElementLightIncreased, 1000) },
            }).Damage;

            // 光屬性對無屬性倍率 1.3x、0 抗性下，技能 +1000 固定光屬性應恰好增加 1300 傷害。
            Assert.AreEqual(1300, withSkillElement - withoutSkillElement);
        }

        [TestMethod]
        public async Task ArcherRangedAndMeleeCardsMapToBowAndDaggerRespectively()
        {
            var gear = EquipmentStats.None with
            {
                MinHit = 1500,
                MaxHit = 1700,
                HitRate = 900,
                MinDistance = 1200,
                MaxDistance = 1400,
                DistanceRate = 800,
            };

            var baseline = await ResolvePlayerStatsAsync(CharacterClassType.Archer, gear);
            var buffed = await ResolvePlayerStatsAsync(
                CharacterClassType.Archer,
                gear,
                Card(BCardEffect.AttackPowerRangedAttacksIncreased, 200),
                Card(BCardEffect.IncreaseRangedAttack, 10),
                Card(BCardEffect.TargetRangedHitRateIncreased, 50),
                Card(BCardEffect.AttackPowerMeleeAttacksIncreased, 100),
                Card(BCardEffect.TargetMeleeHitRateIncreased, 30));

            Assert.AreEqual((baseline.MinHit + 200) * 110 / 100, buffed.MinHit);
            Assert.AreEqual((baseline.MaxHit + 200) * 110 / 100, buffed.MaxHit);
            Assert.AreEqual(baseline.HitRate + 50, buffed.HitRate);
            Assert.AreEqual(baseline.MinDistance + 100, buffed.MinDistance);
            Assert.AreEqual(baseline.MaxDistance + 100, buffed.MaxDistance);
            Assert.AreEqual(baseline.DistanceRate + 30, buffed.DistanceRate);
        }

        [TestMethod]
        public void ArcherClassTypedSkillUsesMainBowUnlessSecondaryFlagged()
        {
            var calc = DeterministicCalculator(forceCrit: false);
            var archer = new CombatStats(
                Level: 99, HeroLevel: 99, Class: CharacterClassType.Archer, Morale: 99,
                MinHit: 2000, MaxHit: 2000, HitRate: 1000, CriticalChance: 0, CriticalRate: 0, MeleeUpgrade: 0,
                MinDistance: 500, MaxDistance: 500, DistanceRate: 1000, DistanceCriticalChance: 0, DistanceCriticalRate: 0, RangedUpgrade: 0,
                Element: 0, ElementRate: 0, ElementRateSp: 0,
                Defence: 0, DefenceRate: 0, DistanceDefence: 0, DistanceDefenceRate: 0, MagicDefence: 0,
                DefenceDodge: 0, DistanceDefenceDodge: 0, DefenceUpgrade: 0,
                FireResistance: 0, WaterResistance: 0, LightResistance: 0, DarkResistance: 0,
                WeaponMinHit: 1800, WeaponMaxHit: 1800, WeaponMinDistance: 400, WeaponMaxDistance: 400, IsPlayer: true);
            var target = DummyMonster() with { DistanceDefence = 0, DefenceUpgrade = 0 };

            var classBowSkill = RangedLightSkill with { Type = 5, Element = 0, UsesSecondaryWeapon = false };
            var classDaggerSkill = classBowSkill with { UsesSecondaryWeapon = true };

            var bowDamage = calc.Calculate(archer, target, classBowSkill).Damage;
            var daggerDamage = calc.Calculate(archer, target, classDaggerSkill).Damage;

            Assert.IsTrue(bowDamage > 1900, $"弓手 Type=5 主武技能應使用弓 (MinHit=2000)，實際傷害={bowDamage}");
            Assert.IsTrue(daggerDamage < 700, $"弓手 Type=5 副武技能才使用匕首 (MinDistance=500)，實際傷害={daggerDamage}");
        }

        [TestMethod]
        public void Aw99WeaponDebuffIncreasesDamageTakenByTargetRatherThanBuffingTargetsAttack()
        {
            var calc = DeterministicCalculator(forceCrit: false);
            var attacker = new CombatStats(
                Level: 99, HeroLevel: 99, Class: CharacterClassType.Archer, Morale: 99,
                MinHit: 2000, MaxHit: 2000, HitRate: 1000, CriticalChance: 0, CriticalRate: 0, MeleeUpgrade: 0,
                MinDistance: 0, MaxDistance: 0, DistanceRate: 0, DistanceCriticalChance: 0, DistanceCriticalRate: 0, RangedUpgrade: 0,
                Element: 0, ElementRate: 0, ElementRateSp: 0,
                Defence: 0, DefenceRate: 0, DistanceDefence: 0, DistanceDefenceRate: 0, MagicDefence: 0,
                DefenceDodge: 0, DistanceDefenceDodge: 0, DefenceUpgrade: 0,
                FireResistance: 0, WaterResistance: 0, LightResistance: 0, DarkResistance: 0,
                WeaponMinHit: 1800, WeaponMaxHit: 1800, IsPlayer: true);
            var target = DummyMonster() with { DistanceDefence = 0, DefenceUpgrade = 0 };
            var neutralRanged = RangedLightSkill with { Element = 0 };

            // 模擬 Aw99 弓 Debuff Card 4293：15/11 (+10% 全傷承受) 與 15/31 (+20% 遠程承受)。
            var debuffedTarget = target with
            {
                DamageTakenAllPercent = 10,
                DamageTakenRangedPercent = 20,
            };

            var baseDamage = calc.Calculate(attacker, target, neutralRanged).Damage;
            var debuffedDamage = calc.Calculate(attacker, debuffedTarget, neutralRanged).Damage;

            Assert.AreEqual(baseDamage * 130 / 100, debuffedDamage);
        }
    }
}
