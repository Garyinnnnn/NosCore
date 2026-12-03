//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using NosCore.GameObject.Ecs;
using System.Linq;
using System.Threading.Tasks;
using NodaTime;
using NosCore.Algorithm.RecoveryRateService;
using NosCore.Data.Enumerations.Buff;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Infastructure;

namespace NosCore.GameObject.Services.BattleService;

public sealed class RegenerationService(
    IClock clock,
    EquipmentService.IEquipmentStatsService equipmentStatsService,
    IBuffService buffService,
    SkillService.IPassiveSkillService passiveSkillService,
    IRecoveryRateService recoveryRates) : IRegenerationService, ISingletonService
{
    // Flat points added to each regeneration tick, sitting or standing alike.
    private (int Hp, int Mp) RecoveryBonus(PlayerComponentBundle character, EquipmentService.EquipmentStats gear)
    {
        int hp = 0, mp = 0;
        var cards = gear.BCards
            .Concat(buffService.GetActiveBuffs(character).SelectMany(b => b.BCards))
            .Concat(passiveSkillService.GetBCards(character));
        foreach (var card in cards)
        {
            switch (card.Effect())
            {
                case BCardEffect.RecoveryHpRecoveryIncreased: hp += BattleStatsProvider.ScaleByLevel(card, character.Level); break;
                case BCardEffect.RecoveryHpRecoveryDecreased: hp -= BattleStatsProvider.ScaleByLevel(card, character.Level); break;
                case BCardEffect.RecoveryMpRecoveryIncreased: mp += BattleStatsProvider.ScaleByLevel(card, character.Level); break;
                case BCardEffect.RecoveryMpRecoveryDecreased: mp -= BattleStatsProvider.ScaleByLevel(card, character.Level); break;
            }
        }

        return (hp, mp);
    }

    public void NotifyDamaged(PlayerComponentBundle character)
    {
        character.LastDamaged = clock.GetCurrentInstant();
    }

    public async Task RegenerateAsync(PlayerComponentBundle character)
    {
        if (!character.IsAlive)
        {
            return;
        }

        var gear = equipmentStatsService.Resolve(character);
        var hpRate = recoveryRates.GetRestingHpRate(character.Class);
        var mpRate = recoveryRates.GetRestingMpRate(character.Class);
        if (character.IsSitting)
        {
            if (gear.HpRecoveryWhileRestingPercent > 0)
            {
                hpRate = (int)((long)hpRate * (100 + gear.HpRecoveryWhileRestingPercent) / 100);
            }

            if (gear.MpRecoveryWhileRestingPercent > 0)
            {
                mpRate = (int)((long)mpRate * (100 + gear.MpRecoveryWhileRestingPercent) / 100);
            }
        }
        else
        {
            hpRate = recoveryRates.GetStandingRate(hpRate, character.Level);
            mpRate = recoveryRates.GetStandingRate(mpRate, character.Level);
            if (gear.NaturalHpRecoveryPercent > 0)
            {
                hpRate = (int)((long)hpRate * (100 + gear.NaturalHpRecoveryPercent) / 100);
            }

            if (gear.NaturalMpRecoveryPercent > 0)
            {
                mpRate = (int)((long)mpRate * (100 + gear.NaturalMpRecoveryPercent) / 100);
            }
        }

        var (hpBonus, mpBonus) = RecoveryBonus(character, gear);
        hpRate += hpBonus;
        mpRate += mpBonus;

        if (buffService.HasEffect(character, BCardEffect.TimeCircleSkillsDisableHpRecovery))
        {
            hpRate = 0;
        }

        if (buffService.HasEffect(character, BCardEffect.TimeCircleSkillsDisableMpRecovery))
        {
            mpRate = 0;
        }

        var changed = false;
        if (character.Hp < character.MaxHp && hpRate > 0)
        {
            character.Hp = Math.Min(character.MaxHp, character.Hp + hpRate);
            changed = true;
        }

        if (character.Mp < character.MaxMp && mpRate > 0)
        {
            character.Mp = Math.Min(character.MaxMp, character.Mp + mpRate);
            changed = true;
        }

        if (changed)
        {
            await character.SendPacketAsync(character.GenerateStat());
        }
    }
}
