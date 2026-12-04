//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Collections.Generic;
using NosCore.Data.StaticEntities;
using NosCore.GameObject.Ecs.Interfaces;
using NosCore.Packets.Enumerations;

namespace NosCore.GameObject.Services.EquipmentService;

public interface IEquipmentStatsService
{
    /// <summary>The sum of the worn equipment, or zeros if nothing is worn.</summary>
    EquipmentStats Resolve(IAliveEntity entity);

    /// <summary>解析角色穿戴主／副武器殼提供的 SP SL 加成（同類型取較高值，再疊加 SL 全屬性）。</summary>
    SpecialistCardService.SpecialistLevelBoost ResolveShellBoost(IAliveEntity entity);
}

public readonly record struct EquipmentStats(
    int MinHit,
    int MaxHit,
    int HitRate,
    int CriticalChance,
    int CriticalRate,
    int MainWeaponUpgrade,
    int MinDistance,
    int MaxDistance,
    int DistanceRate,
    int DistanceCriticalChance,
    int DistanceCriticalRate,
    int SecondaryWeaponUpgrade,
    int CloseDefence,
    int DistanceDefence,
    int MagicDefence,
    int DefenceDodge,
    int DistanceDefenceDodge,
    int ArmourUpgrade,
    int ElementRate,
    int FireResistance,
    int WaterResistance,
    int LightResistance,
    int DarkResistance,
    // Raise the entity's maximum rather than feeding CombatStats.
    int Hp,
    int Mp,
    IReadOnlyList<BCardDto> BCards,
    // Kept apart from ElementRate the way CombatStats keeps it, so it can be shown on its own.
    int SpecialistElementRate = 0,
    // The worn fairy's element is the one a character attacks with.
    ElementType Element = ElementType.Neutral,
    // Effects on "the equipped fairy's element" have nothing to act on without one.
    bool FairyWorn = false,
    // Percentage taken off every skill's MP cost.
    int MpConsumptionDecrease = 0,
    // Applied to the whole maximum, gear included, rather than added to it.
    int SpecialistHpMpPercent = 0,
    IReadOnlyList<BattleService.Model.RaceDamage>? RaceDamage = null,
    int MapBossDamagePercent = 0,
    BattleService.Model.PvpShellStats PvpShell = default,
    int HpRecoveryPerKill = 0,
    int MpRecoveryPerKill = 0,
    int HpRecoveryWhileRestingPercent = 0,
    int NaturalHpRecoveryPercent = 0,
    int MpRecoveryWhileRestingPercent = 0,
    int NaturalMpRecoveryPercent = 0,
    int RecoverDamageTakenAsHpPercent = 0,
    BattleService.Model.ShellDebuffResistance DebuffResistance = default,
    int SpecialistCriticalDodge = 0,
    int SpecialistDamageReductionPercent = 0)
{
    public static EquipmentStats None => new() { BCards = System.Array.Empty<BCardDto>() };
}
