//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NodaTime;
using NosCore.Packets.ServerPackets.UI;

namespace NosCore.GameObject.Services.ClockService
{
    // Top-right clock reads nowtime; without it the client stays at 00:00:00.
    // Players see Hong Kong time (Asia/Hong_Kong, UTC+8, no DST).
    public static class GameClockPackets
    {
        private static readonly DateTimeZone HongKong = DateTimeZoneProviders.Tzdb["Asia/Hong_Kong"];

        public static NowTimePacket GenerateNowTime(IClock clock)
        {
            var local = clock.GetCurrentInstant().InZone(HongKong).TimeOfDay;
            // ExtraSpace must be empty so the wire line is "nowtime  H M S" (double space).
            return new NowTimePacket
            {
                ExtraSpace = string.Empty,
                Hour = (byte)local.Hour,
                Minute = (byte)local.Minute,
                Second = (byte)local.Second
            };
        }
    }
}
