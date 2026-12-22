//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System;
using System.Threading.Tasks;
using NosCore.Data.CommandPackets;
using NosCore.Data.Enumerations;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Infastructure;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.GameObject.Services.ItemGenerationService.Item;
using NosCore.GameObject.Services.OptionLockService;
using NosCore.Networking;
using NosCore.Packets.Enumerations;

namespace NosCore.PacketHandlers.Command
{
    public class LockOptionPacketHandler(IOptionLockService optionLock)
        : PacketHandler<LockOptionPacket>, IWorldPacketHandler
    {
        public override async Task ExecuteAsync(LockOptionPacket packet, ClientSession session)
        {
            if (packet.PlaceOrIndex is null)
            {
                var pending = FindPending(session);
                await Say(session, pending is null
                    ? "用法：$LockOption <編號>，或 $LockOption bag|wear <格> <編號>。"
                    : optionLock.DescribeOptions(pending) + " 輸入 $LockOption <編號>。",
                    SayColorType.Yellow);
                return;
            }

            if (!TryResolve(packet, session, out var gear, out var optionIndex, out var error) || gear is null)
            {
                await Say(session, error, SayColorType.Red);
                return;
            }

            var result = await optionLock.LockAsync(session.Character, gear, optionIndex);
            if (result.Ok)
            {
                session.PendingOptionLockEquipmentId = null;
            }

            await Say(session, result.Message, result.Ok ? SayColorType.Green : SayColorType.Red);
        }

        private bool TryResolve(LockOptionPacket packet, ClientSession session, out WearableInstance? gear,
            out byte optionIndex, out string error)
        {
            gear = null;
            optionIndex = 0;
            error = "用法：$LockOption <編號>，或 $LockOption bag|wear <格> <編號>。先查看屬性可用不帶參數。";

            if (packet.PlaceOrIndex is null)
            {
                if (FindPending(session) is not { } pending)
                {
                    error = optionUsage();
                    return false;
                }

                error = optionLock.DescribeOptions(pending) + " 輸入 $LockOption <編號>。";
                return false;
            }

            if (packet.Slot is null && packet.OptionIndex is null && byte.TryParse(packet.PlaceOrIndex, out optionIndex))
            {
                if (FindPending(session) is not { } pending)
                {
                    error = "請先把鎖定捲軸拖到裝備上，或使用 $LockOption bag|wear <格> <編號>。";
                    return false;
                }

                gear = pending;
                return true;
            }

            if (packet.Slot is not { } slot || packet.OptionIndex is not { } index
                || Pocket(packet.PlaceOrIndex) is not { } pocket)
            {
                return false;
            }

            if (optionLock.FindGear(session.Character, pocket, slot) is not { } found)
            {
                error = "找不到這格的武器或防具。";
                return false;
            }

            gear = found;
            optionIndex = index;
            return true;
        }

        private WearableInstance? FindPending(ClientSession session)
        {
            if (session.PendingOptionLockEquipmentId is not { } id)
            {
                return null;
            }

            foreach (var item in session.Character.InventoryService.GetAll())
            {
                if (item.ItemInstance is WearableInstance gear && gear.Id == id)
                {
                    return gear;
                }
            }

            session.PendingOptionLockEquipmentId = null;
            return null;
        }

        private static NoscorePocketType? Pocket(string place) => place.ToLowerInvariant() switch
        {
            "bag" or "equipment" => NoscorePocketType.Equipment,
            "wear" or "worn" => NoscorePocketType.Wear,
            _ => null,
        };

        private static string optionUsage() =>
            "用法：$LockOption <編號>，或 $LockOption bag|wear <格> <編號>。";

        private static Task Say(ClientSession session, string message, SayColorType color) =>
            session.SendPacketAsync(session.Character.GenerateSay(message, color));
    }
}
