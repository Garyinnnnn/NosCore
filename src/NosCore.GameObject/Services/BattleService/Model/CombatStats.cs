//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Collections.Generic;
using NosCore.Data.Enumerations.Buff;
using NosCore.Data.Enumerations.Map;
using NosCore.Data.StaticEntities;
using NosCore.Shared.Enumerations;

namespace NosCore.GameObject.Services.BattleService.Model;

// Snapshot of combat-relevant stats resolved for a single hit. Pulling these into a
// flat struct lets the damage calculator stay pure and easy to test.
//
// Characters and monsters share this shape so the damage formula can use these fields
// directly without introspecting the underlying entity.
public readonly record struct CombatStats(
    int Level,
    int HeroLevel,
    CharacterClassType Class,
    int Morale,
    // Melee profile
    int MinHit,
    int MaxHit,
    int HitRate,
    int CriticalChance,
    int CriticalRate,
    int MeleeUpgrade,
    // Ranged profile
    int MinDistance,
    int MaxDistance,
    int DistanceRate,
    int DistanceCriticalChance,
    int DistanceCriticalRate,
    int RangedUpgrade,
    // Element
    byte Element,
    int ElementRate,
    int ElementRateSp,
    // Defence
    int Defence,
    int DefenceRate,
    int DistanceDefence,
    int DistanceDefenceRate,
    int MagicDefence,
    int DefenceDodge,
    int DistanceDefenceDodge,
    int DefenceUpgrade,
    // Resistances (per-element % reduction of incoming element damage)
    int FireResistance,
    int WaterResistance,
    int LightResistance,
    int DarkResistance,
    // Type 14: what the ATTACKER does to the defender's resistances. Carried by the attacker and
    // read against the defender's own, so a "reduces the enemy's fire resistance by 20" arrives
    // here as -20 and the damage step adds the two together.
    int EnemyFireResistance = 0,
    int EnemyWaterResistance = 0,
    int EnemyLightResistance = 0,
    int EnemyDarkResistance = 0,
    // Type 16: overrides of the ordinary dodge roll, both as a percentage.
    int GuaranteedHitChance = 0,
    int GuaranteedDodgeChance = 0,
    // Percentage added to the critical bonus of hits this entity takes; negative shrinks it.
    int CriticalDamageReceived = 0,
    // Percentage points added to the critical chance of whoever hits this entity.
    int CriticalReceivedChance = 0,
    // Percentages applied only when a player hits a player: more damage dealt, less taken.
    int PvpAttackPercent = 0,
    int PvpDefencePercent = 0,
    // The worn weapons' own share of the attack above: an upgrade scales only this part.
    int WeaponMinHit = 0,
    int WeaponMaxHit = 0,
    int WeaponMinDistance = 0,
    int WeaponMaxDistance = 0,
    bool IsPlayer = false,
    IReadOnlyList<ChanceDamage>? ChanceDamage = null,
    IReadOnlyList<ChanceDamageTaken>? ChanceDamageTaken = null,
    // Type 24 subtype 1: attack added to hits on one race.
    IReadOnlyList<RaceAttack>? RaceAttack = null,
    // Set on monsters only, so that race bonuses never match a player.
    MonsterRace? Race = null,
    byte RaceType = 0,
    bool IsMapBoss = false,
    IReadOnlyList<RaceDamage>? RaceDamage = null,
    // Percentage added to hits on map bosses.
    int MapBossDamagePercent = 0,
    PvpShellStats PvpShell = default,
    // Magic hits read these rather than MinHit/MaxHit, which carry the melee bonuses.
    int? MinMagic = null,
    int? MaxMagic = null,
    // Type 84 subtype 3: percent chance that a hit calls an Onyx Dragon to strike again for half.
    int OnyxDragonChance = 0,
    // Type 81 subtype 2: percent chance of not being pushed, pulled or knocked back.
    int ForcedMovementResistance = 0,
    // Type 29 subtype 3: percent chance that a single-target hit also lands on everyone within
    // SurroundingDamageRadius cells of the target.
    int SurroundingDamageChance = 0,
    int SurroundingDamageRadius = 0,
    // Type 29 subtype 2: every attack blows up and deals ExplosionDamage to each enemy within
    // ExplosionRadius cells of the attacker.
    int ExplosionRadius = 0,
    int ExplosionDamage = 0,
    // Type 43 subtype 4: damage added to each blow of an attack made from hiding.
    int AmbushDamage = 0,
    // Type 38 subtype 3: percent added to the final damage of this entity's critical hits.
    int FinalCriticalDamagePercent = 0,
    // Type 38 subtype 4: percent added to the final damage of critical hits this entity takes.
    int FinalCriticalDamageTakenPercent = 0,
    // Type 2 subtype 5: every melee or ranged hit on this entity lands.
    bool CannotDodge = false,
    // Type 6: the critical chance of this entity's hits, and of hits it takes, replaced outright;
    // 0 is "never" and outweighs the other side's override.
    int? CriticalChanceOverride = null,
    int? CriticalReceivedChanceOverride = null,
    int RecoverDamageTakenAsHpPercent = 0,
    // SP 防禦里程碑減傷百分比（對近戰／遠程／魔法所受傷害生效）。
    int DamageReductionPercent = 0,
    // BCard 200/11 與 200/12：對所有怪物傷害增減百分比（如發光手套 22003、發光鞋子 22004、Aw97 帽等）。
    int MonsterDamagePercent = 0,
    // BCard 114/51 與 114/52：降低敵人觸發機率增傷效果的傷害百分比（如 Aw97 防具 8829..8835 海龍儀式、Aw86 防具 8644..8650）。
    int SoftCritDamageReductionPercent = 0,
    // BCard 84/11：攻擊時依機率無視目標百分比防禦力（如 Aw90/93/99 格鬥家武器 8633、8818、8819）。
    IReadOnlyList<IgnoreDefenceChance>? IgnoreDefenceChances = null,
    // BCard 7/11..52 與 8/21..52（裝備／貝殼／Buff／被動）提供的固定屬性攻擊力，不混入百分比 ElementRate。
    int ElementPower = 0,
    // BCard 15/11..42：受擊者承受傷害增減百分比（正值增傷、負值減傷，如 Aw90/99 武器 Debuff 與減傷防具／Buff）。
    int DamageTakenAllPercent = 0,
    int DamageTakenMeleePercent = 0,
    int DamageTakenRangedPercent = 0,
    int DamageTakenMagicalPercent = 0);

// Type 84 subtype 11: each hit rolls Chance percent to ignore Percent of the target's defence.
public readonly record struct IgnoreDefenceChance(int Chance, int Percent);

// Type 5 subtypes 3 and 4: each hit rolls Chance percent to change its damage by Percent.
public readonly record struct ChanceDamage(int Chance, int Percent);

// Type 11: each hit taken of the given kind, or of any kind when Kind is null, rolls Chance percent
// to change its damage by Percent.
public readonly record struct ChanceDamageTaken(int Chance, int Percent, AttackKind? Kind);

// The card names the race as Race * 10 + RaceType.
public readonly record struct RaceAttack(MonsterRace Race, byte RaceType, int Value)
{
    public static RaceAttack FromCard(int race, int value) => new((MonsterRace)(race / 10), (byte)(race % 10), value);

    public static RaceAttack? FromBCard(BCardDto card) => card.Effect() switch
    {
        BCardEffect.SpecialisationBuffResistanceIncreaseDamageAgainst => FromCard(card.FirstData, card.SecondData),
        BCardEffect.SpecialisationBuffResistanceReduceDamageAgainst => FromCard(card.FirstData, -card.SecondData),
        _ => null,
    };

    public bool Matches(MonsterRace race, byte raceType) => Race == race && RaceType == raceType;
}

// Percent added to hits on monsters of a race, or of one subtype of it when RaceType is set.
public readonly record struct RaceDamage(MonsterRace Race, MonsterRaceType? RaceType, int Percent)
{
    public bool Matches(MonsterRace race, byte raceType) =>
        Race == race && (RaceType == null || (byte)RaceType == raceType);
}

public enum AttackKind
{
    Melee,
    Ranged,
    Magical,
}
