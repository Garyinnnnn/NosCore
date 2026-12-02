//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using Microsoft.Extensions.Options;
using NosCore.Algorithm.SpUpgradeService;
using NosCore.Core.Configuration;

namespace NosCore.GameObject.Services.UpgradeService;

/// <summary>
/// 用 world.yml 調校 SP 強化上限／成功率／破壞率；底表仍係 NosCore.Algorithm。
/// </summary>
public sealed class ConfigurableSpUpgradeService(
    SpUpgradeService inner,
    IOptions<WorldConfiguration> worldConfiguration) : ISpUpgradeService
{
    public byte MaxUpgrade
    {
        get
        {
            var configured = worldConfiguration.Value.SpUpgradeMax;
            return configured < inner.MaxUpgrade ? configured : inner.MaxUpgrade;
        }
    }

    public double GetSuccessRate(byte upgrade) =>
        Math.Min(100d, Scale(inner.GetSuccessRate(upgrade), worldConfiguration.Value.SpUpgradeSuccessPercent));

    public byte GetDestructionRate(byte upgrade)
    {
        var scaled = Scale(inner.GetDestructionRate(upgrade), worldConfiguration.Value.SpUpgradeDestructionPercent);
        return (byte)Math.Clamp(Math.Round(scaled), 0, 100);
    }

    public long GetGoldCost(byte upgrade) => inner.GetGoldCost(ClampLevel(upgrade));

    public short GetFeatherCost(byte upgrade) => inner.GetFeatherCost(ClampLevel(upgrade));

    public short GetFullMoonCost(byte upgrade) => inner.GetFullMoonCost(ClampLevel(upgrade));

    public short GetSoulCost(byte upgrade) => inner.GetSoulCost(ClampLevel(upgrade));

    public short GetDragonGemCost(byte upgrade) => inner.GetDragonGemCost(ClampLevel(upgrade));

    public short GetShardCost(byte upgrade) => inner.GetShardCost(ClampLevel(upgrade));

    public byte GetMinimumJobLevel(byte upgrade) => inner.GetMinimumJobLevel(ClampLevel(upgrade));

    private byte ClampLevel(byte upgrade) =>
        upgrade > inner.MaxUpgrade ? inner.MaxUpgrade : upgrade;

    private static double Scale(double baseRate, int percent) =>
        baseRate * Math.Max(0, percent) / 100d;
}
