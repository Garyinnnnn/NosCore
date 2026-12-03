//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using System.Threading.Tasks;
using JetBrains.Annotations;
using NosCore.GameObject.Ecs;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Messaging.Events;
using NosCore.GameObject.Services.EquipmentService;
using NosCore.Networking;

namespace NosCore.GameObject.Messaging.Handlers.Battle
{
    // 武器殼「殺死敵方時 HP／MP 恢復」：角色擊殺目標後於目標所在或自身地圖執行緒回補 HP／MP。
    [UsedImplicitly]
    public sealed class ShellKillRecoveryHandler(IEquipmentStatsService equipmentStatsService)
    {
        [UsedImplicitly]
        public async Task Handle(EntityDiedEvent evt)
        {
            if (evt.Killer is not PlayerComponentBundle killer || !killer.IsAlive || ReferenceEquals(evt.Killer, evt.Victim))
            {
                return;
            }

            // 低於 75 級且比擊殺者低超過 15 級的目標不觸發擊殺回復，與官服等級差限制一致。
            if (evt.Victim.Level < 75 && killer.Level - evt.Victim.Level > 15)
            {
                return;
            }

            var gear = equipmentStatsService.Resolve(killer);
            if (gear.HpRecoveryPerKill <= 0 && gear.MpRecoveryPerKill <= 0)
            {
                return;
            }

            var changed = await killer.OnMapAsync(() =>
            {
                if (!killer.IsAlive)
                {
                    return Task.FromResult(false);
                }

                var adjusted = false;
                if (gear.HpRecoveryPerKill > 0 && killer.Hp < killer.MaxHp)
                {
                    killer.Hp = Math.Min(killer.MaxHp, killer.Hp + gear.HpRecoveryPerKill);
                    adjusted = true;
                }

                if (gear.MpRecoveryPerKill > 0 && killer.Mp < killer.MaxMp)
                {
                    killer.Mp = Math.Min(killer.MaxMp, killer.Mp + gear.MpRecoveryPerKill);
                    adjusted = true;
                }

                return Task.FromResult(adjusted);
            });

            if (!changed)
            {
                return;
            }

            await killer.SendPacketAsync(killer.GenerateStat());
            if (killer.MapInstance != null)
            {
                await killer.MapInstance.SendPacketAsync(killer.GenerateStatInfo());
            }
        }
    }
}
