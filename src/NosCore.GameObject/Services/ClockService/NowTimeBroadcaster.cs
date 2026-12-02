//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using NodaTime;
using NosCore.GameObject.Services.BroadcastService;

namespace NosCore.GameObject.Services.ClockService
{
    // Official servers send nowtime once on entry and the client ticks itself. On the EU client
    // with the Chinese font patches that self-tick stalls for several seconds, so the world
    // realigns the wall clock every second. Named without a Service suffix so Master's
    // RegisterAssemblyTypes(...EndsWith("Service")) scan does not pick it up as IHostedService.
    public sealed class NowTimeBroadcaster(
        ISessionRegistry sessionRegistry,
        IClock clock) : BackgroundService
    {
        private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var ms = clock.GetCurrentInstant().InUtc().Millisecond;
            var delay = Interval - TimeSpan.FromMilliseconds(ms);
            if (delay > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(delay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            using var timer = new PeriodicTimer(Interval);
            do
            {
                // 單次 tick／單一 session 失敗唔可以中斷整個迴圈，否則時鐘永遠停喺進場那一次。
                try
                {
                    await BroadcastAsync();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }

        private async Task BroadcastAsync()
        {
            var packet = GameClockPackets.GenerateNowTime(clock);
            var sessions = sessionRegistry.GetSessions(s => s.GameStarted).ToArray();
            foreach (var session in sessions)
            {
                try
                {
                    await session.SendPacketAsync(packet);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                }
            }
        }
    }
}
