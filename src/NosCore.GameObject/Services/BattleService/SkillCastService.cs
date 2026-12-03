//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NodaTime;
using NosCore.Data.StaticEntities;
using NosCore.Data.Enumerations.Buff;
using NosCore.GameObject.Ecs;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Services.EquipmentService;
using NosCore.GameObject.Services.InventoryService;

namespace NosCore.GameObject.Services.BattleService;

public sealed class SkillCastService(IClock clock, IEquipmentStatsService equipmentStatsService, IBuffService buffService)
    : ISkillCastService
{
    private const int ReagentsPerCast = 1;

    public CharacterSkill? FindLearned(PlayerComponentBundle character, long castId) =>
        SkillResolver.FindLearned(character, castId);

    public SkillCastRefusal Check(PlayerComponentBundle character, CharacterSkill skill, out int mpCost)
    {
        mpCost = 0;
        var now = clock.GetCurrentInstant();
        if (skill.Skill == null)
        {
            return SkillCastRefusal.OnCooldown;
        }

        // 優先比對本次施放鎖定的 CooldownUntil，與 SkillResetSystem (readyAt <= now) 嚴格互補；
        // 若僅設定了 LastUse（例如既有測試），改用嚴格大於（>），避免 sr 解鎖當下邊界誤判冷卻中。
        var readyAt = skill.CooldownUntil
            ?? (skill.LastUse is { } lastUse ? lastUse.Plus(Cooldown(character, skill.Skill.Cooldown)) : (Instant?)null);
        if (readyAt is { } until && until > now)
        {
            return SkillCastRefusal.OnCooldown;
        }

        var equipment = equipmentStatsService.Resolve(character);
        var decrease = Math.Clamp(equipment.MpConsumptionDecrease, 0, 100);
        var percent = Percent(character, equipment.BCards, BCardEffect.CastingManaForSkillsIncreased, BCardEffect.CastingManaForSkillsDecreased);
        mpCost = skill.Skill.MpCost * (100 - decrease) / 100 * Math.Max(0, 100 + percent) / 100;
        if (buffService.HasEffect(character, BCardEffect.TimeCircleSkillsDisableMpConsumption))
        {
            mpCost = 0;
        }

        if (character.Mp < mpCost)
        {
            return SkillCastRefusal.NotEnoughMp;
        }

        return skill.Skill.ItemVNum > 0 && character.InventoryService.CountItem(skill.Skill.ItemVNum) < ReagentsPerCast
            ? SkillCastRefusal.MissingItem
            : SkillCastRefusal.None;
    }

    public async Task SpendAsync(PlayerComponentBundle character, CharacterSkill skill, int mpCost)
    {
        var now = clock.GetCurrentInstant();
        skill.LastUse = now;
        if (skill.Skill != null)
        {
            // 與 BattleService.ScheduleCooldownReset 排入的 PendingResets 共用同一截止時間，
            // 防止 SpendAsync 較晚寫入時間戳導致伺服器冷卻晚於客戶端 sr 解鎖，並同步留存跨 SP 切換冷卻。
            var readyAt = character.PendingResets.TryGetValue(skill.Skill.CastId, out var scheduled) && scheduled >= now
                ? scheduled
                : now.Plus(Cooldown(character, skill.Skill.Cooldown));
            skill.CooldownUntil = readyAt;
            if (character.SkillCooldowns != null)
            {
                if (readyAt > now)
                {
                    character.SkillCooldowns[skill.SkillVNum] = readyAt;
                }
                else
                {
                    character.SkillCooldowns.TryRemove(skill.SkillVNum, out _);
                }
            }
        }

        if (skill.Skill is { ItemVNum: > 0 } withReagent)
        {
            await character.SendPacketsAsync(character.InventoryService.RemoveItemAmountByVNum(withReagent.ItemVNum, ReagentsPerCast));
        }

        if (mpCost > 0)
        {
            character.Mp = Math.Max(0, character.Mp - mpCost);
            await character.SendPacketAsync(character.GenerateStat());
        }

        await buffService.ApplyCastingEffectsAsync(character);
    }

    public Duration Cooldown(PlayerComponentBundle character, short cooldown)
    {
        var percent = Percent(character, equipmentStatsService.Resolve(character).BCards,
            BCardEffect.MoraleSkillCooldownIncreased, BCardEffect.MoraleSkillCooldownDecreased);
        return Duration.FromMilliseconds(cooldown * 100L * Math.Max(0, 100 + percent) / 100);
    }

    private int Percent(PlayerComponentBundle character, IEnumerable<BCardDto>? gear, BCardEffect increase, BCardEffect decrease) =>
        buffService.GetActiveBuffs(character).SelectMany(b => b.BCards)
            .Concat(gear ?? [])
            .Sum(bCard => bCard.Effect() == increase ? BattleStatsProvider.ScaleByLevel(bCard, character.Level)
                : bCard.Effect() == decrease ? -BattleStatsProvider.ScaleByLevel(bCard, character.Level)
                : 0);
}
