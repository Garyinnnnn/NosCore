//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using Microsoft.Extensions.Options;
using NosCore.Algorithm.SpPerfectionService;
using NosCore.Core.Configuration;

namespace NosCore.GameObject.Services.UpgradeService;

/// <summary>
/// 用 world.yml 調校 SP 石完美度上限／成功率。
/// </summary>
public sealed class ConfigurableSpPerfectionService(
    SpPerfectionService inner,
    IOptions<WorldConfiguration> worldConfiguration) : ISpPerfectionService
{
    public byte MaxPerfection
    {
        get
        {
            var configured = worldConfiguration.Value.SpPerfectionMax;
            return configured < inner.MaxPerfection ? configured : inner.MaxPerfection;
        }
    }

    public byte GetSuccessRate(byte perfection)
    {
        var scaled = Scale(inner.GetSuccessRate(ClampLevel(perfection)),
            worldConfiguration.Value.SpPerfectionSuccessPercent);
        return (byte)Math.Clamp(Math.Round(scaled), 0, 100);
    }

    public long GetGoldCost(byte perfection) => inner.GetGoldCost(ClampLevel(perfection));

    public short GetStoneCost(byte perfection) => inner.GetStoneCost(ClampLevel(perfection));

    public byte GetMinimumGain(byte perfection) => inner.GetMinimumGain(ClampLevel(perfection));

    public byte GetMaximumGain(byte perfection) => inner.GetMaximumGain(ClampLevel(perfection));

    private byte ClampLevel(byte perfection) =>
        perfection > inner.MaxPerfection ? inner.MaxPerfection : perfection;

    private static double Scale(double baseRate, int percent) =>
        baseRate * Math.Max(0, percent) / 100d;
}
