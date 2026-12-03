//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Collections.Concurrent;
using System.Threading;
using NodaTime;

namespace NosCore.GameObject.Ecs.Components;

// 防止同一角色在 CastTime 詠唱期間併發進入第二筆施放，造成繞過冷卻／MP 或狀態交錯卡死。
public sealed class CastGate
{
    private int _casting;

    public bool TryEnter() => Interlocked.CompareExchange(ref _casting, 1, 0) == 0;

    public void Exit() => Volatile.Write(ref _casting, 0);
}

// When each skill that was cast comes off cooldown and the client is told so: a player's by CastId, a
// pet's by the slot of its skill bar.
// SkillCooldowns 以 SkillVNum 跨 SP 變身／解除保留尚未到期的冷卻截止時間；
// CastGate 用於互斥保護進行中的施放流程。
public record struct SkillResetComponent(
    ConcurrentDictionary<long, Instant> PendingResets,
    ConcurrentDictionary<short, Instant>? SkillCooldowns = null,
    CastGate? CastGate = null)
{
    public static SkillResetComponent Create() =>
        new(new ConcurrentDictionary<long, Instant>(), new ConcurrentDictionary<short, Instant>(), new CastGate());
}
