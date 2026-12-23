//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.Algorithm.RarityPointService;
using NosCore.GameObject.Services.ItemGenerationService;
using NosCore.Data.Enumerations.Items;
using JetBrains.Annotations;
using NosCore.Core.I18N;
using NosCore.Packets.Enumerations;
using NosCore.GameObject.Services.BattleService;
using Microsoft.Extensions.Options;
using NodaTime;
using NosCore.Core.Configuration;

namespace NosCore.GameObject.Services.UpgradeService;

[UsedImplicitly]
public sealed class RarifyOperation(IRandomProvider random, IGameLanguageLocalizer localizer,
        IItemCatalog itemCatalog, IRarityPointService rarityPoints,
        IOptions<WorldConfiguration> worldConfiguration, IItemGenerationService itemGeneration, IClock clock,
        ILegendaryAwakeningService legendaryAwakening,
        NosCore.GameObject.Services.ShellOptionService.IShellOptionService shellOptionService)
    : RarifyOperationBase(random, localizer, itemCatalog, rarityPoints, worldConfiguration, itemGeneration, clock, legendaryAwakening, shellOptionService)
{
    public override UpgradePacketType Kind => UpgradePacketType.RarifyItem;

    protected override bool IsProtected => false;
}

[UsedImplicitly]
public sealed class RarifyProtectedOperation(IRandomProvider random, IGameLanguageLocalizer localizer,
        IItemCatalog itemCatalog, IRarityPointService rarityPoints,
        IOptions<WorldConfiguration> worldConfiguration, IItemGenerationService itemGeneration, IClock clock,
        ILegendaryAwakeningService legendaryAwakening,
        NosCore.GameObject.Services.ShellOptionService.IShellOptionService shellOptionService)
    : RarifyOperationBase(random, localizer, itemCatalog, rarityPoints, worldConfiguration, itemGeneration, clock, legendaryAwakening, shellOptionService)
{
    public override UpgradePacketType Kind => UpgradePacketType.RarifyItemProtected;

    protected override bool IsProtected => true;
}
