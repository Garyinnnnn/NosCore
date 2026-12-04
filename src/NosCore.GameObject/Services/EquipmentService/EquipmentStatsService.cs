//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.GameObject.Services.InventoryService;
using System;
using NosCore.GameObject.Ecs;
using System.Collections.Generic;
using System.Linq;
using NosCore.Dao.Interfaces;
using NosCore.Data.Dto;
using NosCore.Data.Enumerations;
using NosCore.Data.Enumerations.Buff;
using NosCore.Data.Enumerations.Items;
using NosCore.Data.Enumerations.Map;
using NosCore.Data.StaticEntities;
using NosCore.Packets.Enumerations;
using NosCore.GameObject.Ecs.Interfaces;
using NosCore.GameObject.Infastructure;
using NosCore.GameObject.Services.BattleService.Model;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.GameObject.Services.SpecialistCardService;
using NosCore.Shared.Enumerations;

namespace NosCore.GameObject.Services.EquipmentService;

// Main weapon feeds melee, secondary feeds range, the rest feed defences and resistances. The
// specialist card counts only while the character is transformed into it.
//
// Each stat is summed from both the model and the instance: the model carries the base, the
// instance carries what upgrade and rarity changed.
public sealed class EquipmentStatsService(
    BattleService.ICardCatalog cardCatalog,
    IDao<EquipmentOptionDto, Guid> equipmentOptionDao,
    SpecialistCardService.ISpecialistCardService specialistCardService)
    : IEquipmentStatsService, ISingletonService
{
    public EquipmentStats Resolve(IAliveEntity entity)
    {
        if (entity is not PlayerComponentBundle character)
        {
            return EquipmentStats.None;
        }

        var inventory = character.InventoryService;
        if (inventory == null)
        {
            return EquipmentStats.None;
        }

        var stats = EquipmentStats.None;

        // The effects are gathered along the way and handed over whole: the fold by type and
        // subtype already exists in BattleStatsProvider, and a second copy would drift from it.
        var bcards = new List<BCardDto>();
        var raceDamage = new List<RaceDamage>();

        var main = Worn(character, EquipmentType.MainWeapon);
        if (main != null)
        {
            stats = stats with
            {
                MinHit = stats.MinHit + Sum(main.DamageMinimum, main.Item?.DamageMinimum),
                MaxHit = stats.MaxHit + Sum(main.DamageMaximum, main.Item?.DamageMaximum),
                HitRate = stats.HitRate + Sum(main.HitRate, main.Item?.HitRate),
                CriticalChance = stats.CriticalChance + Sum(main.CriticalLuckRate, main.Item?.CriticalLuckRate),
                CriticalRate = stats.CriticalRate + Sum(main.CriticalRate, main.Item?.CriticalRate),
                MainWeaponUpgrade = main.Upgrade,
            };
        }

        var secondary = Worn(character, EquipmentType.SecondaryWeapon);
        if (secondary != null)
        {
            stats = stats with
            {
                MinDistance = stats.MinDistance + Sum(secondary.DamageMinimum, secondary.Item?.DamageMinimum),
                MaxDistance = stats.MaxDistance + Sum(secondary.DamageMaximum, secondary.Item?.DamageMaximum),
                DistanceRate = stats.DistanceRate + Sum(secondary.HitRate, secondary.Item?.HitRate),
                DistanceCriticalChance = stats.DistanceCriticalChance
                    + Sum(secondary.CriticalLuckRate, secondary.Item?.CriticalLuckRate),
                DistanceCriticalRate = stats.DistanceCriticalRate
                    + Sum(secondary.CriticalRate, secondary.Item?.CriticalRate),
                SecondaryWeaponUpgrade = secondary.Upgrade,
            };
        }

        var armour = Worn(character, EquipmentType.Armor);
        if (armour != null)
        {
            stats = stats with
            {
                CloseDefence = stats.CloseDefence + Sum(armour.CloseDefence, armour.Item?.CloseDefence),
                DistanceDefence = stats.DistanceDefence + Sum(armour.DistanceDefence, armour.Item?.DistanceDefence),
                MagicDefence = stats.MagicDefence + Sum(armour.MagicDefence, armour.Item?.MagicDefence),
                DefenceDodge = stats.DefenceDodge + Sum(armour.DefenceDodge, armour.Item?.DefenceDodge),
                DistanceDefenceDodge = stats.DistanceDefenceDodge
                    + Sum(armour.DistanceDefenceDodge, armour.Item?.DistanceDefenceDodge),
                ArmourUpgrade = armour.Upgrade,
            };
        }

        var fairy = Worn(character, EquipmentType.Fairy);
        if (fairy != null)
        {
            stats = stats with
            {
                ElementRate = stats.ElementRate + Sum(fairy.ElementRate, fairy.Item?.ElementRate),
                Element = fairy.Item?.Element ?? ElementType.Neutral,
                FairyWorn = true,
            };
        }

        if (character.UseSp
            && inventory.LoadBySlotAndType(EquipmentType.Sp, NoscorePocketType.Wear)?.ItemInstance
                is SpecialistInstance specialist)
        {
            stats = AddSpecialist(stats, specialist, TotalSlBoost(character, main, secondary));
        }

        foreach (var slot in Enum.GetValues<EquipmentType>())
        {
            var piece = inventory.LoadBySlotAndType(slot, NoscorePocketType.Wear)?.ItemInstance
                as WearableInstance;
            if (piece?.Item == null)
            {
                continue;
            }

            // Effects, HP and MP come off every piece including the weapons and armour handled
            // above; only the flat stats below skip them, having already been counted.
            AddItemBCards(bcards, piece.Item.EquipmentSlot, cardCatalog.GetItemBCards(piece.ItemVNum) ?? []);
            if (piece.Item.EquipmentSlot is EquipmentType.Necklace or EquipmentType.Ring or EquipmentType.Bracelet)
            {
                var options = Options(piece);
                bcards.AddRange(options.Select(CellonBCard).OfType<BCardDto>());
                stats = stats with
                {
                    MpConsumptionDecrease = stats.MpConsumptionDecrease
                        + options.Where(o => o.Cellon() == CellonType.MpConsumption).Sum(o => o.Value),
                };
            }
            else if (piece.Item.EquipmentSlot is EquipmentType.MainWeapon or EquipmentType.SecondaryWeapon)
            {
                var options = Options(piece);
                bcards.AddRange(options.Select(WeaponShellBCard).OfType<BCardDto>());
                raceDamage.AddRange(options.SelectMany(WeaponShellRaceDamage));
                bcards.AddRange(options.Select(WeaponShellHitCard).OfType<BCardDto>());
                stats = stats with
                {
                    MpConsumptionDecrease = stats.MpConsumptionDecrease
                        + options.Where(o => o.WeaponShell() == WeaponShellOptionType.ReducedMpConsumption).Sum(o => o.Value),
                    MapBossDamagePercent = stats.MapBossDamagePercent
                        + options.Where(o => o.WeaponShell() == WeaponShellOptionType.IncreasedDamageToMapBosses).Sum(o => o.Value),
                    PvpShell = AddPvpShell(stats.PvpShell, options),
                    HpRecoveryPerKill = Math.Max(stats.HpRecoveryPerKill,
                        MaxWeaponOption(options, WeaponShellOptionType.HpRecoveryPerKill)),
                    MpRecoveryPerKill = Math.Max(stats.MpRecoveryPerKill,
                        MaxWeaponOption(options, WeaponShellOptionType.MpRecoveryPerKill)),
                };
            }
            else if (piece.Item.EquipmentSlot is EquipmentType.Armor)
            {
                var options = Options(piece);
                bcards.AddRange(options.Select(ArmorShellBCard).OfType<BCardDto>());
                stats = stats with
                {
                    PvpShell = AddArmorPvpShell(stats.PvpShell, options),
                    HpRecoveryWhileRestingPercent = stats.HpRecoveryWhileRestingPercent
                        + SumArmorOption(options, ArmorShellOptionType.IncreasedHpRecoveryWhileResting),
                    NaturalHpRecoveryPercent = stats.NaturalHpRecoveryPercent
                        + SumArmorOption(options, ArmorShellOptionType.IncreasedNaturalHpRecovery),
                    MpRecoveryWhileRestingPercent = stats.MpRecoveryWhileRestingPercent
                        + SumArmorOption(options, ArmorShellOptionType.IncreasedMpRecoveryWhileResting),
                    NaturalMpRecoveryPercent = stats.NaturalMpRecoveryPercent
                        + SumArmorOption(options, ArmorShellOptionType.IncreasedNaturalMpRecovery),
                    RecoverDamageTakenAsHpPercent = stats.RecoverDamageTakenAsHpPercent
                        + SumArmorOption(options, ArmorShellOptionType.RecoverDamageTakenAsHp),
                    DebuffResistance = AddArmorDebuffResistance(stats.DebuffResistance, options),
                };
            }

            stats = stats with
            {
                Hp = stats.Hp + piece.Item.Hp,
                Mp = stats.Mp + piece.Item.Mp,
            };

            var equipmentSlot = piece.Item.EquipmentSlot;
            if (equipmentSlot is EquipmentType.MainWeapon or EquipmentType.SecondaryWeapon
                or EquipmentType.Armor or EquipmentType.Sp or EquipmentType.Fairy)
            {
                continue;
            }

            stats = stats with
            {
                CloseDefence = stats.CloseDefence + Sum(piece.CloseDefence, piece.Item.CloseDefence),
                DistanceDefence = stats.DistanceDefence + Sum(piece.DistanceDefence, piece.Item.DistanceDefence),
                MagicDefence = stats.MagicDefence + Sum(piece.MagicDefence, piece.Item.MagicDefence),
                DefenceDodge = stats.DefenceDodge + Sum(piece.DefenceDodge, piece.Item.DefenceDodge),
                DistanceDefenceDodge = stats.DistanceDefenceDodge
                    + Sum(piece.DistanceDefenceDodge, piece.Item.DistanceDefenceDodge),
                FireResistance = stats.FireResistance + Sum(piece.FireResistance, piece.Item.FireResistance),
                WaterResistance = stats.WaterResistance + Sum(piece.WaterResistance, piece.Item.WaterResistance),
                LightResistance = stats.LightResistance + Sum(piece.LightResistance, piece.Item.LightResistance),
                DarkResistance = stats.DarkResistance + Sum(piece.DarkResistance, piece.Item.DarkResistance),
            };
        }

        // Array.Empty so "nothing worn" compares equal to EquipmentStats.None.
        return stats with
        {
            BCards = bcards.Count == 0 ? System.Array.Empty<BCardDto>() : bcards,
            RaceDamage = raceDamage.Count == 0 ? null : raceDamage,
        };
    }

    // The card adds to both the melee and the ranged profile, since a transformed character
    // attacks with the card's skills whatever the weapon.
    private EquipmentStats AddSpecialist(EquipmentStats stats, SpecialistInstance specialist, SpecialistLevelBoost boost)
    {
        var item = specialist.Item;
        var points = specialistCardService.GetBonus(specialist, boost);
        // SP 石完美度（SpStoneUpgrade）累積的點數原本只有屬性／抗性有套用；攻防每點 10、血魔每點 100，需併入戰鬥數值。
        var perfectionDamage = specialist.SpDamage * 10;
        var perfectionDefence = specialist.SpDefence * 10;
        var perfectionHpMp = specialist.SpHp * 100;
        var minHit = Sum(specialist.DamageMinimum, item?.DamageMinimum) + points.Damage + perfectionDamage;
        var maxHit = Sum(specialist.DamageMaximum, item?.DamageMaximum) + points.Damage + perfectionDamage;
        var hitRate = Sum(specialist.HitRate, item?.HitRate) + points.HitRate;
        var criticalChance = Sum(specialist.CriticalLuckRate, item?.CriticalLuckRate) + points.CriticalChance;
        var criticalRate = Sum(specialist.CriticalRate, item?.CriticalRate) + points.CriticalRate;
        // 未配戴精靈時以變身 SP 卡本身屬性作為攻擊屬性，避免 Element 維持 Neutral 導致屬性傷害與 SL 屬性加成歸零。
        var element = stats.Element != ElementType.Neutral
            ? stats.Element
            : item?.Element ?? ElementType.Neutral;
        return stats with
        {
            MinHit = stats.MinHit + minHit,
            MaxHit = stats.MaxHit + maxHit,
            HitRate = stats.HitRate + hitRate,
            CriticalChance = stats.CriticalChance + criticalChance,
            CriticalRate = stats.CriticalRate + criticalRate,
            MinDistance = stats.MinDistance + minHit,
            MaxDistance = stats.MaxDistance + maxHit,
            DistanceRate = stats.DistanceRate + hitRate,
            DistanceCriticalChance = stats.DistanceCriticalChance + criticalChance,
            DistanceCriticalRate = stats.DistanceCriticalRate + criticalRate,
            CloseDefence = stats.CloseDefence + Sum(specialist.CloseDefence, item?.CloseDefence) + points.Defence
                + perfectionDefence,
            DistanceDefence = stats.DistanceDefence + Sum(specialist.DistanceDefence, item?.DistanceDefence)
                + points.Defence + perfectionDefence,
            MagicDefence = stats.MagicDefence + Sum(specialist.MagicDefence, item?.MagicDefence)
                + points.Defence + points.MagicDefence + perfectionDefence,
            DefenceDodge = stats.DefenceDodge + Sum(specialist.DefenceDodge, item?.DefenceDodge) + points.Dodge,
            DistanceDefenceDodge = stats.DistanceDefenceDodge
                + Sum(specialist.DistanceDefenceDodge, item?.DistanceDefenceDodge) + points.Dodge,
            FireResistance = stats.FireResistance + Sum(specialist.FireResistance, item?.FireResistance)
                + specialist.SpFire + points.Resistance,
            WaterResistance = stats.WaterResistance + Sum(specialist.WaterResistance, item?.WaterResistance)
                + specialist.SpWater + points.Resistance,
            LightResistance = stats.LightResistance + Sum(specialist.LightResistance, item?.LightResistance)
                + specialist.SpLight + points.Resistance,
            DarkResistance = stats.DarkResistance + Sum(specialist.DarkResistance, item?.DarkResistance)
                + specialist.SpDark + points.Resistance,
            Element = element,
            SpecialistElementRate = stats.SpecialistElementRate
                + Sum(specialist.ElementRate, item?.ElementRate) + specialist.SpElement + points.ElementRate,
            Hp = stats.Hp + points.Hp + perfectionHpMp,
            Mp = stats.Mp + points.Mp + perfectionHpMp,
            SpecialistHpMpPercent = points.HpMpPercent,
            // 補回 SP 防禦／能量里程碑的降被爆率與減傷百分比，讓 SL 防禦／SL 能量／SL 全屬性實際進入戰鬥計算。
            SpecialistCriticalDodge = stats.SpecialistCriticalDodge + points.CriticalDodge,
            SpecialistDamageReductionPercent = stats.SpecialistDamageReductionPercent + points.DamageReduction,
        };
    }

    public SpecialistLevelBoost ResolveShellBoost(IAliveEntity entity)
    {
        if (entity is not PlayerComponentBundle { InventoryService: not null } character)
        {
            return default;
        }

        return TotalSlBoost(character, Worn(character, EquipmentType.MainWeapon), Worn(character, EquipmentType.SecondaryWeapon));
    }

    private void AddItemBCards(List<BCardDto> bcards, EquipmentType slot, IReadOnlyList<BCardDto> itemBCards)
    {
        foreach (var card in itemBCards)
        {
            var effect = card.Effect();
            // 裝備的 128/41（GuaranteedBuffOnOwnerOnly）與 128/42（GuaranteedBuff）會賦予穿戴者常駐 Buff 卡
            // （如 Aw97 防具 8829..8835 的海龍儀式 Card 4310..4313），此處僅於玩家本人 Resolve 時展開其 BCards。
            if (effect is BCardEffect.GuaranteedBuffOnOwnerOnly or BCardEffect.GuaranteedBuff && card.FirstData > 0)
            {
                bcards.AddRange(cardCatalog.GetCardBCards((short)card.FirstData) ?? []);
                continue;
            }

            // 裝備上的 25/11（BuffChanceCausing）需轉譯為 OnHitBuffService 支援的觸發類型，才能在攻擊／受擊時觸發。
            if (effect == BCardEffect.BuffChanceCausing && card.FirstData > 0 && card.SecondData > 0)
            {
                var mapped = MapEquipmentBuffChance(slot, card);
                bcards.Add(new BCardDto
                {
                    Type = mapped.Type(),
                    SubType = mapped.SubType(),
                    FirstData = card.FirstData,
                    SecondData = card.SecondData,
                    ThirdData = card.ThirdData,
                });
                continue;
            }

            bcards.Add(card);
        }
    }

    // 依裝備槽位、BUFF 第 5 欄 CastType（ThirdData：1=敵方/攻擊、2=自身/防禦、0=舊資料相容）與目標 Card 的 BuffType，
    // 將裝備的 25/11 映射至對應的 OnHitBuff 觸發效果。
    private BCardEffect MapEquipmentBuffChance(EquipmentType slot, BCardDto card)
    {
        var targetCard = cardCatalog.GetCard((short)card.SecondData);
        var isSelfBuff = targetCard != null
            ? targetCard.BuffType == BuffType.Good
            : card.ThirdData == 2;

        return slot switch
        {
            EquipmentType.MainWeapon => isSelfBuff
                ? BCardEffect.ChanceReceivingXBuffOnAttack
                : BCardEffect.SpecialEffects2MainWeaponCausingChance,
            EquipmentType.SecondaryWeapon => isSelfBuff
                ? BCardEffect.ChanceReceivingXBuffOnAttack
                : BCardEffect.SpecialEffects2SecondaryWeaponCausingChance,
            EquipmentType.Armor => isSelfBuff
                ? BCardEffect.ChanceReceivingXBuffOnDefence
                : BCardEffect.ChanceCausingXBuffOnEnemyOnDefence,
            _ => card.ThirdData switch
            {
                2 => isSelfBuff
                    ? BCardEffect.ChanceReceivingXBuffOnDefence
                    : BCardEffect.ChanceCausingXBuffOnEnemyOnDefence,
                1 => isSelfBuff
                    ? BCardEffect.ChanceReceivingXBuffOnAttack
                    : BCardEffect.ChanceCausingXBuffOnEnemyOnAttack,
                _ => isSelfBuff
                    ? BCardEffect.ChanceReceivingXBuffOnDefence
                    : BCardEffect.ChanceCausingXBuffOnEnemyOnAttack,
            },
        };
    }

    private SpecialistLevelBoost TotalSlBoost(PlayerComponentBundle character, WearableInstance? main, WearableInstance? secondary)
    {
        var shell = ShellLevelBoost(main, secondary);
        var inventory = character.InventoryService;
        if (inventory == null)
        {
            return shell;
        }

        int damage = 0, defence = 0, element = 0, energy = 0;
        foreach (var slot in Enum.GetValues<EquipmentType>())
        {
            var piece = inventory.LoadBySlotAndType(slot, NoscorePocketType.Wear)?.ItemInstance as WearableInstance;
            if (piece?.Item == null)
            {
                continue;
            }

            // 疊加裝備橙字自帶的 SL 點數加成（BCard 102/11..42，如 Aw98 面具 8894 的 +3 屬性 SL）。
            foreach (var card in cardCatalog.GetItemBCards(piece.ItemVNum) ?? [])
            {
                switch (card.Effect())
                {
                    case BCardEffect.IncreaseSLDamage: damage += card.FirstData; break;
                    case BCardEffect.DecreaseSLDamage: damage -= card.FirstData; break;
                    case BCardEffect.IncreaseSLDefence: defence += card.FirstData; break;
                    case BCardEffect.DecreaseSLDefence: defence -= card.FirstData; break;
                    case BCardEffect.IncreaseSLElement: element += card.FirstData; break;
                    case BCardEffect.DecreaseSLElement: element -= card.FirstData; break;
                    case BCardEffect.IncreaseSLHp: energy += card.FirstData; break;
                    case BCardEffect.DecreaseSLHp: energy -= card.FirstData; break;
                }
            }
        }

        return new SpecialistLevelBoost(
            Math.Max(0, shell.Attack + damage),
            Math.Max(0, shell.Defence + defence),
            Math.Max(0, shell.Element + element),
            Math.Max(0, shell.HpMp + energy));
    }

    // 主副武器各 SL 屬性取較高值（同類不疊加），再與 SL 全屬性（同樣取主副武較高值）相加。
    private SpecialistLevelBoost ShellLevelBoost(params WearableInstance?[] weapons)
    {
        var options = weapons.OfType<WearableInstance>().SelectMany(Options).ToList();
        var all = MaxWeaponOption(options, WeaponShellOptionType.IncreasedSlAll);
        return new SpecialistLevelBoost(
            MaxWeaponOption(options, WeaponShellOptionType.IncreasedSlDamage) + all,
            MaxWeaponOption(options, WeaponShellOptionType.IncreasedSlDefence) + all,
            MaxWeaponOption(options, WeaponShellOptionType.IncreasedSlElement) + all,
            MaxWeaponOption(options, WeaponShellOptionType.IncreasedSlEnergy) + all);
    }

    private static int MaxWeaponOption(IReadOnlyCollection<EquipmentOptionDto> options, WeaponShellOptionType type) =>
        options.Where(o => o.WeaponShell() == type).Select(o => o.Value).DefaultIfEmpty(0).Max();

    private static int SumArmorOption(IReadOnlyCollection<EquipmentOptionDto> options, ArmorShellOptionType type) =>
        options.Where(o => o.ArmorShell() == type).Sum(o => o.Value);

    // Cellons on jewellery and shells on weapons and armour share one store of options per instance.
    private List<EquipmentOptionDto> Options(WearableInstance piece) =>
        piece.EquipmentOptions ??= equipmentOptionDao.Where(o => o.WearableInstanceId == piece.Id)?.ToList() ?? [];

    // MP consumption has no effect card: it is read straight off the gear when a skill is paid for.
    private static BCardDto? CellonBCard(EquipmentOptionDto option) => OptionBCard(option, option.Cellon() switch
    {
        CellonType.Hp => BCardEffect.MaxHpmpMaximumHpIncreased,
        CellonType.Mp => BCardEffect.MaxHpmpMaximumMpIncreased,
        CellonType.HpRecovery => BCardEffect.RecoveryHpRecoveryIncreased,
        CellonType.MpRecovery => BCardEffect.RecoveryMpRecoveryIncreased,
        CellonType.CriticalDamageDecrease => BCardEffect.CriticalDamageFromCriticalDecreased,
        _ => null,
    });

    // The SL options raise the specialist card and the race options go to RaceDamage instead.
    // The debuff options carry a card as well as a chance, so WeaponShellHitCard builds them.
    private static BCardDto? WeaponShellBCard(EquipmentOptionDto option) => OptionBCard(option, option.WeaponShell() switch
    {
        WeaponShellOptionType.EnhancedDamage => BCardEffect.AttackPowerAllAttacksIncreased,
        // 武器貝殼「攻擊力增加 %」應映射至 BCard 103/11（自身攻擊力 %），而非 BCard 15/11（受擊傷害 %）。
        WeaponShellOptionType.IncreasedDamage => BCardEffect.IncreaseAllAttack,
        WeaponShellOptionType.IncreasedCriticalChance => BCardEffect.CriticalInflictingIncreased,
        WeaponShellOptionType.IncreasedCriticalDamage => BCardEffect.CriticalDamageIncreased,
        WeaponShellOptionType.IncreasedFireElement => BCardEffect.ElementFireIncreased,
        WeaponShellOptionType.IncreasedWaterElement => BCardEffect.ElementWaterIncreased,
        WeaponShellOptionType.IncreasedLightElement => BCardEffect.ElementLightIncreased,
        WeaponShellOptionType.IncreasedShadowElement => BCardEffect.ElementDarkIncreased,
        WeaponShellOptionType.IncreasedAllElements => BCardEffect.ElementAllIncreased,
        WeaponShellOptionType.IncreasedGold => BCardEffect.ItemIncreaseEarnedGold,
        WeaponShellOptionType.IncreasedCombatExperience => BCardEffect.ItemExpIncreased,
        WeaponShellOptionType.IncreasedJobExperience => BCardEffect.IncreaseJXpGain,
        WeaponShellOptionType.PvpIncreasedDamage => BCardEffect.LeonaPassiveSkillAttackIncreasedInPvp,
        _ => null,
    });

    // The PvP damage option is a plain PvP attack bonus and goes through WeaponShellBCard.
    private static PvpShellStats AddPvpShell(PvpShellStats pvp, IReadOnlyCollection<EquipmentOptionDto> options)
    {
        int Sum(WeaponShellOptionType type) => options.Where(o => o.WeaponShell() == type).Sum(o => o.Value);
        bool Has(WeaponShellOptionType type) => options.Any(o => o.WeaponShell() == type);
        var all = Sum(WeaponShellOptionType.PvpReducedEnemyAllResistances);
        return pvp with
        {
            EnemyDefenceReduction = pvp.EnemyDefenceReduction + Sum(WeaponShellOptionType.PvpReducedEnemyDefence),
            EnemyFireResistance = pvp.EnemyFireResistance - Sum(WeaponShellOptionType.PvpReducedEnemyFireResistance) - all,
            EnemyWaterResistance = pvp.EnemyWaterResistance - Sum(WeaponShellOptionType.PvpReducedEnemyWaterResistance) - all,
            EnemyLightResistance = pvp.EnemyLightResistance - Sum(WeaponShellOptionType.PvpReducedEnemyLightResistance) - all,
            EnemyDarkResistance = pvp.EnemyDarkResistance - Sum(WeaponShellOptionType.PvpReducedEnemyShadowResistance) - all,
            AlwaysHits = pvp.AlwaysHits || Has(WeaponShellOptionType.PvpAlwaysHit),
            MpDrain = pvp.MpDrain + Sum(WeaponShellOptionType.PvpDrainMp),
            IgnoresFireResistance = pvp.IgnoresFireResistance || Has(WeaponShellOptionType.PvpIgnoreFireResistance),
            IgnoresWaterResistance = pvp.IgnoresWaterResistance || Has(WeaponShellOptionType.PvpIgnoreWaterResistance),
            IgnoresLightResistance = pvp.IgnoresLightResistance || Has(WeaponShellOptionType.PvpIgnoreLightResistance),
            IgnoresDarkResistance = pvp.IgnoresDarkResistance || Has(WeaponShellOptionType.PvpIgnoreShadowResistance),
            OccasionalDamagePercent = pvp.OccasionalDamagePercent + Sum(WeaponShellOptionType.PvpDamageAtFifteenPercent),
        };
    }

    // The levelled groups split plants, animals and monsters by RaceType; the other options name a
    // whole group. Vampires are counted as undead because they share its group.
    private static IEnumerable<RaceDamage> WeaponShellRaceDamage(EquipmentOptionDto option)
    {
        IEnumerable<RaceDamage> Levelled(MonsterRaceType type) =>
        [
            new(MonsterRace.LowLevel, type, option.Value),
            new(MonsterRace.HighLevel, type, option.Value),
        ];

        return option.WeaponShell() switch
        {
            WeaponShellOptionType.IncreasedDamageToPlants => Levelled(MonsterRaceType.Plant),
            WeaponShellOptionType.IncreasedDamageToAnimals => Levelled(MonsterRaceType.Animal),
            WeaponShellOptionType.IncreasedDamageToMonsters => Levelled(MonsterRaceType.Monster),
            WeaponShellOptionType.IncreasedDamageToUndead => [new(MonsterRace.Undead, null, option.Value)],
            WeaponShellOptionType.IncreasedDamageToSmallAnimals => [new(MonsterRace.Furry, null, option.Value)],
            _ => [],
        };
    }

    // The equipment family of each debuff: Minor Bleeding, Bleeding and Heavy Bleeding are cards
    // 189 to 191, Blackout and Deadly Blackout 196 and 197, Freeze 200.
    private static BCardDto? WeaponShellHitCard(EquipmentOptionDto option)
    {
        short? card = option.WeaponShell() switch
        {
            WeaponShellOptionType.MinorBleeding => 189,
            WeaponShellOptionType.Bleeding => 190,
            WeaponShellOptionType.HeavyBleeding => 191,
            WeaponShellOptionType.Blackout => 196,
            WeaponShellOptionType.DeadlyBlackout => 197,
            WeaponShellOptionType.Freeze => 200,
            _ => null,
        };
        return card is { } id
            ? new BCardDto
            {
                Type = BCardEffect.ChanceCausingXBuffOnEnemyOnAttack.Type(),
                SubType = BCardEffect.ChanceCausingXBuffOnEnemyOnAttack.SubType(),
                FirstData = option.Value,
                SecondData = id,
            }
            : null;
    }

    private static PvpShellStats AddArmorPvpShell(PvpShellStats pvp, IReadOnlyCollection<EquipmentOptionDto> options) =>
        pvp with
        {
            PvpDodgeMelee = pvp.PvpDodgeMelee + SumArmorOption(options, ArmorShellOptionType.PvpDodgeMelee),
            PvpDodgeRanged = pvp.PvpDodgeRanged + SumArmorOption(options, ArmorShellOptionType.PvpDodgeRanged),
            PvpDodgeMagic = pvp.PvpDodgeMagic + SumArmorOption(options, ArmorShellOptionType.PvpDodgeMagic),
            PvpDodgeAll = pvp.PvpDodgeAll + SumArmorOption(options, ArmorShellOptionType.PvpDodgeAll),
            PvpProtectMp = pvp.PvpProtectMp || options.Any(o => o.ArmorShell() == ArmorShellOptionType.PvpProtectionAgainstManaDamage),
        };

    private static ShellDebuffResistance AddArmorDebuffResistance(ShellDebuffResistance current, IReadOnlyCollection<EquipmentOptionDto> options) =>
        current with
        {
            MinorBleeding = current.MinorBleeding + SumArmorOption(options, ArmorShellOptionType.ReducedMinorBleeding),
            Bleeding = current.Bleeding + SumArmorOption(options, ArmorShellOptionType.ReducedBleeding),
            AllBleeding = current.AllBleeding + SumArmorOption(options, ArmorShellOptionType.ReducedAllBleeding),
            Blackout = current.Blackout + SumArmorOption(options, ArmorShellOptionType.ReducedBlackout),
            AllBlackouts = current.AllBlackouts + SumArmorOption(options, ArmorShellOptionType.ReducedAllBlackouts),
            HandOfDeath = current.HandOfDeath + SumArmorOption(options, ArmorShellOptionType.ReducedHandOfDeath),
            Freeze = current.Freeze + SumArmorOption(options, ArmorShellOptionType.ReducedFreeze),
            Blind = current.Blind + SumArmorOption(options, ArmorShellOptionType.ReducedBlind),
            Bind = current.Bind + SumArmorOption(options, ArmorShellOptionType.ReducedBind),
            WeakenDefence = current.WeakenDefence + SumArmorOption(options, ArmorShellOptionType.ReducedWeakenDefence),
            Shock = current.Shock + SumArmorOption(options, ArmorShellOptionType.ReducedShock),
            Paralysis = current.Paralysis + SumArmorOption(options, ArmorShellOptionType.ReducedParalysis),
            AllNegativeEffects = current.AllNegativeEffects + SumArmorOption(options, ArmorShellOptionType.ReducedAllNegativeEffects),
        };

    private static BCardDto? ArmorShellBCard(EquipmentOptionDto option) => OptionBCard(option, option.ArmorShell() switch
    {
        ArmorShellOptionType.EnhancedMeleeDefence => BCardEffect.DefenceMeleeIncreased,
        ArmorShellOptionType.EnhancedRangedDefence => BCardEffect.DefenceRangedIncreased,
        ArmorShellOptionType.EnhancedMagicDefence => BCardEffect.DefenceMagicalIncreased,
        ArmorShellOptionType.IncreasedOverallDefence => BCardEffect.DodgeAndDefencePercentDefenceIncreased,
        ArmorShellOptionType.ReducedCriticalChanceReceived => BCardEffect.CriticalReceivingDecreased,
        ArmorShellOptionType.IncreasedFireResistance => BCardEffect.ElementResistanceFireIncreased,
        ArmorShellOptionType.IncreasedWaterResistance => BCardEffect.ElementResistanceWaterIncreased,
        ArmorShellOptionType.IncreasedLightResistance => BCardEffect.ElementResistanceLightIncreased,
        ArmorShellOptionType.IncreasedShadowResistance => BCardEffect.ElementResistanceDarkIncreased,
        ArmorShellOptionType.IncreasedAllResistances => BCardEffect.ElementResistanceAllIncreased,
        ArmorShellOptionType.IncreasedItemRecovery => BCardEffect.LeonaPassiveSkillIncreaseRecoveryItems,
        ArmorShellOptionType.PvpIncreasedOverallDefence => BCardEffect.LeonaPassiveSkillDefenceIncreasedInPvp,
        _ => null,
    });

    private static BCardDto? OptionBCard(EquipmentOptionDto option, BCardEffect? effect) =>
        effect is { } e
            ? new BCardDto { Type = e.Type(), SubType = e.SubType(), FirstData = option.Value }
            : null;

    // The equipment slot is the index in the pocket, which is why a weapon in the bag does
    // not count.
    private static WearableInstance? Worn(PlayerComponentBundle character, EquipmentType slot) =>
        character.InventoryService?
            .LoadBySlotAndType(slot, NoscorePocketType.Wear)?.ItemInstance as WearableInstance;

    private static int Sum(short? instanceValue, short? itemValue) =>
        (instanceValue ?? 0) + (itemValue ?? 0);

    private static int Sum(byte? instanceValue, byte? itemValue) =>
        (instanceValue ?? 0) + (itemValue ?? 0);

    private static int Sum(short? instanceValue, short itemValue) =>
        (instanceValue ?? 0) + itemValue;

    private static int Sum(byte? instanceValue, byte itemValue) =>
        (instanceValue ?? 0) + itemValue;
}
