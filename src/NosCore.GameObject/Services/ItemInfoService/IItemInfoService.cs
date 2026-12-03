//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.GameObject.Services.SpecialistCardService;
using NosCore.Packets.Interfaces;

namespace NosCore.GameObject.Services.ItemInfoService;

public interface IItemInfoService
{
    // The detail window the client opens on a right click: the item's stats and options.
    // Null for the items it does not cover yet.
    IPacket? GenerateInfo(IItemInstance itemInstance);

    // 附帶穿戴武器殼 SL 加成產生詳情封包，讓 SP 卡介面以 (+N) 顯示殼 SL。
    IPacket? GenerateInfo(IItemInstance itemInstance, SpecialistLevelBoost shellBoost) => GenerateInfo(itemInstance);
}
