//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using Microsoft.Extensions.Options;
using NosCore.Algorithm.EquipmentUpgradeService;
using NosCore.Core.Configuration;

namespace NosCore.GameObject.Services.UpgradeService;

/// <summary>
/// 用 world.yml 調校裝備強化上限／成功率。
/// </summary>
public sealed class ConfigurableEquipmentUpgradeService(
    EquipmentUpgradeService inner,
    IOptions<WorldConfiguration> worldConfiguration) : IEquipmentUpgradeService
{
    public byte MaxUpgrade
    {
        get
        {
            var configured = worldConfiguration.Value.EquipmentUpgradeMax;
            return configured < inner.MaxUpgrade ? configured : inner.MaxUpgrade;
        }
    }

    public short PityGaugeMaximum => inner.PityGaugeMaximum;

    public double GetSuccessRate(byte upgrade) =>
        Math.Min(100d, Scale(inner.GetSuccessRate(ClampLevel(upgrade)),
            worldConfiguration.Value.EquipmentUpgradeSuccessPercent));

    public double GetFixedRate(byte upgrade) => inner.GetFixedRate(ClampLevel(upgrade));

    public double GetFailureRate(byte upgrade) => inner.GetFailureRate(ClampLevel(upgrade));

    public long GetGoldCost(byte upgrade) => inner.GetGoldCost(ClampLevel(upgrade));

    public short GetCellaCost(byte upgrade) => inner.GetCellaCost(ClampLevel(upgrade));

    public short GetGemCost(byte upgrade) => inner.GetGemCost(ClampLevel(upgrade));

    public UpgradeGemType GetGemType(byte upgrade) => inner.GetGemType(ClampLevel(upgrade));

    public short GetShardCost(byte upgrade) => inner.GetShardCost(ClampLevel(upgrade));

    public short GetPityGaugeGain(byte upgrade) => inner.GetPityGaugeGain(ClampLevel(upgrade));

    private byte ClampLevel(byte upgrade) =>
        upgrade > inner.MaxUpgrade ? inner.MaxUpgrade : upgrade;

    private static double Scale(double baseRate, int percent) =>
        baseRate * Math.Max(0, percent) / 100d;
}
