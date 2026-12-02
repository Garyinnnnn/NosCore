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
                await BroadcastAsync();
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }

        private Task BroadcastAsync()
        {
            var packet = GameClockPackets.GenerateNowTime(clock);
            var sessions = sessionRegistry.GetSessions(s => s.GameStarted).ToArray();
            if (sessions.Length == 0)
            {
                return Task.CompletedTask;
            }

            return Task.WhenAll(sessions.Select(s => s.SendPacketAsync(packet)));
        }
    }
}
