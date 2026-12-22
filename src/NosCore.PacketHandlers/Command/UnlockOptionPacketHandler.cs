//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using System.Threading.Tasks;
using NosCore.Data.CommandPackets;
using NosCore.Data.Enumerations;
using NosCore.GameObject.Ecs.Extensions;
using NosCore.GameObject.Infastructure;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.GameObject.Services.OptionLockService;
using NosCore.Networking;
using NosCore.Packets.Enumerations;

namespace NosCore.PacketHandlers.Command
{
    public class UnlockOptionPacketHandler(IOptionLockService optionLock)
        : PacketHandler<UnlockOptionPacket>, IWorldPacketHandler
    {
        public override async Task ExecuteAsync(UnlockOptionPacket packet, ClientSession session)
        {
            if (packet.Place is null || packet.Slot is not { } slot || Pocket(packet.Place) is not { } pocket)
            {
                await Say(session, "用法：$UnlockOption bag|wear <格>。", SayColorType.Red);
                return;
            }

            if (optionLock.FindGear(session.Character, pocket, slot) is not { } gear)
            {
                await Say(session, "找不到這格的武器或防具。", SayColorType.Red);
                return;
            }

            var result = await optionLock.UnlockAsync(session.Character, gear);
            await Say(session, result.Message, result.Ok ? SayColorType.Green : SayColorType.Red);
        }

        private static NoscorePocketType? Pocket(string place) => place.ToLowerInvariant() switch
        {
            "bag" or "equipment" => NoscorePocketType.Equipment,
            "wear" or "worn" => NoscorePocketType.Wear,
            _ => null,
        };

        private static Task Say(ClientSession session, string message, SayColorType color) =>
            session.SendPacketAsync(session.Character.GenerateSay(message, color));
    }
}
