//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Linq;
using System.Threading.Tasks;
using NodaTime;
using NosCore.Data.Enumerations.Buff;
using NosCore.Data.StaticEntities;
using NosCore.GameObject.Ecs;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Infastructure;
using NosCore.GameObject.Services.BattleService.Model;
using NosCore.Packets.Enumerations;
using NosCore.Packets.ServerPackets.Battle;

namespace NosCore.GameObject.Services.BattleService;

public interface IFollowUpSkillService
{
    // 玩家施放技能前檢查：後續技能只能在觸發有效窗內施放；
    // 改放普攻以外的其他技能時會收回本次後續技能機會。
    Task<bool> RefusesAsync(PlayerComponentBundle player, long castId);

    // 處理技能上的 BCard 68/11（MeditationSkillCausingChance）：
    // 按 FirstData 機率於 5 秒內開放 SecondData 指定的後續技能。
    Task OfferAsync(PlayerComponentBundle player, SkillInfo skill);
}

// 依官方封包流程實作 BCard 68/11（例如弓手 SP6 1115 猛禽突襲 → 1127 死亡弩擊彈）
// 與 BCard 72/21（例如 1126 螺旋連擊彈：使用第 1/2 次套用預備伏擊-1/2，累積達上限後終止連擊）：
// 命中結算後送出 `mslot <後續VNum> -1` 與 `qset` 將快捷列原技能圖示暫換成後續技能；
// 5 秒內施放該後續技能、改放其他非普攻技能、或逾時皆會先送 `ms_c 0` 並還原快捷列；
// 未觸發機會時直接施放後續技能會以 `cancel` 拒絕。
public sealed class FollowUpSkillService(
    INpcCombatCatalog catalog,
    IRandomProvider random,
    IClock clock,
    IBuffService buffService,
    ICardCatalog cardCatalog)
    : IFollowUpSkillService, ISingletonService
{
    private static readonly Duration Window = Duration.FromSeconds(5);

    private const short BasicAttackCastId = 0;

    public async Task<bool> RefusesAsync(PlayerComponentBundle player, long castId)
    {
        if (castId == BasicAttackCastId || SkillResolver.FindLearned(player, castId)?.Skill is not { } skill)
        {
            return false;
        }

        if (IsOffered(player, skill.SkillVNum))
        {
            // 保留 FollowUpOriginCastId 與 FollowUpTimesUsed，讓多段連鎖（如 1122→1125→1126）下一段能沿用原格與連擊計數。
            await WithdrawAsync(player, keepOrigin: true);
            return false;
        }

        if (IsFollowUp(player, skill.SkillVNum))
        {
            return true;
        }

        await WithdrawAsync(player, keepOrigin: false);
        return false;
    }

    public async Task OfferAsync(PlayerComponentBundle player, SkillInfo skill)
    {
        var timesUsedCards = skill.BCards
            .Where(b => b.Effect() == BCardEffect.FearSkillTimesUsed && b.FirstData > 0)
            .ToList();
        if (timesUsedCards.Count > 0)
        {
            var count = ++player.FollowUpTimesUsed;
            foreach (var card in timesUsedCards.Where(c => c.FirstData == count))
            {
                var cardId = (short)card.SecondData;
                if (cardCatalog.GetCard(cardId) is { } buffCard)
                {
                    await buffService.ApplyAsync(player, buffCard, cardCatalog.GetCardBCards(cardId), player);
                }
            }

            // BCard 72/21：累積達最高次數門檻（如 1126 第 2 次）後終止連擊，不再開放下一段 68/11，避免 1125↔1126 無限循環。
            var maxTimes = timesUsedCards.Max(c => c.FirstData);
            if (count >= maxTimes)
            {
                player.FollowUpTimesUsed = 0;
                player.FollowUpOriginCastId = 0;
                return;
            }
        }

        foreach (var card in skill.BCards.Where(b => b.Effect() == BCardEffect.MeditationSkillCausingChance))
        {
            if (card.FirstData <= 0 || random.Next(0, 100) >= card.FirstData
                || player.Skills.Values.FirstOrDefault(s => s.Skill?.SkillVNum == card.SecondData)?.Skill is not { } followUp)
            {
                continue;
            }

            var originCastId = player.FollowUpOriginCastId != 0 ? player.FollowUpOriginCastId : (short)skill.CastId;
            player.FollowUpSkillVnum = followUp.SkillVNum;
            player.FollowUpExpiresAt = clock.GetCurrentInstant().Plus(Window);
            player.FollowUpOriginCastId = originCastId;
            await player.SendPacketAsync(new MslotPacket { SkillCastId = followUp.SkillVNum, KeyId = KeyBind.SameKey });
            await player.SendPacketsAsync(player.ShowSkillIconsAs(originCastId, followUp.CastId));
            return;
        }

        // 本招未再開啟新連鎖且目前無有效機會時，清除殘留的原始快捷列 CastId 與連擊計數（普攻期間因仍有有效機會而不受影響）。
        if (player.FollowUpSkillVnum == 0 && (player.FollowUpOriginCastId != 0 || player.FollowUpTimesUsed != 0))
        {
            player.FollowUpOriginCastId = 0;
            player.FollowUpTimesUsed = 0;
        }
    }

    private static async Task WithdrawAsync(PlayerComponentBundle player, bool keepOrigin)
    {
        if (!keepOrigin)
        {
            player.FollowUpOriginCastId = 0;
            player.FollowUpTimesUsed = 0;
        }

        if (player.FollowUpSkillVnum == 0)
        {
            return;
        }

        player.FollowUpSkillVnum = 0;
        player.FollowUpExpiresAt = Instant.MinValue;
        await player.SendFollowUpWithdrawnAsync();
    }

    private bool IsOffered(PlayerComponentBundle player, short skillVnum) =>
        player.FollowUpSkillVnum == skillVnum && player.FollowUpExpiresAt > clock.GetCurrentInstant();

    // 若玩家已學會的任一技能透過 BCard 68/11 指定此技能為後續技，則不可繞過前置直接施放。
    private bool IsFollowUp(PlayerComponentBundle player, short skillVnum) =>
        player.Skills.Values.Any(s => s.Skill != null && catalog.GetSkillBCards(s.Skill.SkillVNum)
            .Any(b => b.Effect() == BCardEffect.MeditationSkillCausingChance && b.SecondData == skillVnum));
}
