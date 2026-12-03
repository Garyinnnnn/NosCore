using NodaTime;
using NosCore.Data.Dto;
using NosCore.Data.StaticEntities;

namespace NosCore.GameObject.Services.BattleService
{
    public class CharacterSkill : CharacterSkillDto
    {
        public Instant? LastUse { get; set; }

        // 記錄本次施放鎖定的冷卻截止時間，與 PendingResets／sr 封包對齊，
        // 避免冷卻期間 Buff 變動或邊界時間差導致客戶端已解鎖但伺服器仍判冷卻中。
        public Instant? CooldownUntil { get; set; }

        public required SkillDto Skill { get; set; }
    }
}
