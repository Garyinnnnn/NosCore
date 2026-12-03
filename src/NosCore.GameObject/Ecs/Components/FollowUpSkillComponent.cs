//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NodaTime;

namespace NosCore.GameObject.Ecs.Components;

// 記錄目前因 BCard 68/11（連鎖後續技能）暫時開放的技能 VNum、有效期限、
// 最初被替換的快捷列原始 CastId（供多段連鎖如 1122→1125→1126 沿用同一格圖示），
// 以及本次連擊中 BCard 72/21（FearSkillTimesUsed）已累積的施放次數。
public record struct FollowUpSkillComponent(
    short FollowUpSkillVnum,
    Instant FollowUpExpiresAt,
    short FollowUpOriginCastId = 0,
    byte FollowUpTimesUsed = 0);
