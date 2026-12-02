//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using NosCore.Dao.Interfaces;
using NosCore.Data.Dto;
using NosCore.Data.Enumerations.I18N;
using NosCore.GameObject.Infastructure;
using NosCore.GameObject.InterChannelCommunication.Hubs.AuthHub;
using NosCore.GameObject.InterChannelCommunication.Hubs.ChannelHub;
using NosCore.GameObject.Networking.ClientSession;
using NosCore.Networking.SessionRef;
using NosCore.Packets.ClientPackets.CharacterSelectionScreen;
using NosCore.Packets.ClientPackets.Infrastructure;
using NosCore.Shared.I18N;
using Microsoft.Extensions.Logging;
using NosCore.GameObject.Services.PenaltyService;
using System;
using System.Threading.Tasks;

namespace NosCore.PacketHandlers.CharacterScreen
{
    public class DacPacketHandler(IDao<AccountDto, long> accountDao,
            ILogger<DacPacketHandler> logger, IAuthHub authHttpClient,
            IChannelHub channelHub, IPenaltyService penaltyService, ISessionRefHolder sessionRefHolder,
            ILogLanguageLocalizer<LogLanguageKey> logLanguage)
        : PacketHandler<DacPacket>, IWorldPacketHandler
    {
        public override async Task ExecuteAsync(DacPacket packet, ClientSession clientSession)
        {
            if (clientSession.HasAccount
                && string.Equals(clientSession.Account.Name, packet.AccountName, StringComparison.OrdinalIgnoreCase))
            {
                await clientSession.HandlePacketsAsync(new[] { new SelectPacket { Slot = packet.Slot } });
                return;
            }

            await EntryPointPacketHandler.VerifyConnectionAsync(clientSession, logger, authHttpClient,
                accountDao, channelHub, penaltyService, packet.AccountName, async _ =>
                {
                    // 換頻才有換頻登記。港版第一次進來對的是登入時留下的金鑰。
                    var grant = await authHttpClient.RedeemChannelChangeAsync(packet.AccountName)
                        ?? await authHttpClient.RedeemWorldEntryAsync(packet.AccountName, clientSession.SessionId);
                    clientSession.MfaValidated = grant?.MfaValidated ?? false;
                    return grant != null;
                }, sessionRefHolder, logLanguage);
            if (!clientSession.HasAccount)
            {
                return;
            }
            await clientSession.HandlePacketsAsync(new[] { new SelectPacket { Slot = packet.Slot } })
                ;

            logger.LogInformation(logLanguage[LogLanguageKey.ACCOUNT_ARRIVED],
                clientSession.Account.Name);
        }
    }
}
