//  __  _  __    __   ___ __  ___ ___
// |  \| |/__\ /' _/ / _//__\| _ \ __|
// | | ' | \/ |`._`.| \_| \/ | v / _|
// |_|\__|\__/ |___/ \__/\__/|_|_\___|
//

using Microsoft.Extensions.Options;
using NosCore.Core;
using NosCore.Core.Configuration;
using NosCore.Dao.Interfaces;
using NosCore.Data.WebApi;
using NosCore.Data.Dto;
using NosCore.Data.Enumerations.Character;
using NosCore.GameObject.InterChannelCommunication.Hubs.AuthHub;
using NosCore.GameObject.InterChannelCommunication.Hubs.ChannelHub;
using NosCore.GameObject.InterChannelCommunication.Hubs.PubSub;
using NosCore.GameObject.Services.PenaltyService;
using NosCore.Networking.SessionRef;
using NosCore.Packets.ClientPackets.Login;
using NosCore.Packets.Enumerations;
using NosCore.Packets.ServerPackets.Login;
using NosCore.Shared.Enumerations;
using NosCore.Data.Packets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;


namespace NosCore.GameObject.Services.LoginService
{
    public class LoginService(IOptions<LoginConfiguration> loginConfiguration, IDao<AccountDto, long> accountDao,
            IAuthHub authHttpClient,
            IPubSubHub pubSubHub, IChannelHub channelHub,
            IDao<CharacterDto, long> characterDao, ISessionRefHolder sessionRefHolder,
            IPenaltyService penaltyService, TimeProvider time)
        : ILoginService
    {
        // The session left behind by a client that was just closed is often still open; this
        // login takes the account over from it, saved character and all, before answering.
        private static readonly TimeSpan TakeOverTimeout = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan TakeOverPoll = TimeSpan.FromMilliseconds(200);

        public async Task LoginAsync(string? username, string? md5String, ClientVersionSubPacket? clientVersion,
            Networking.ClientSession.ClientSession clientSession, string passwordToken, bool useApiAuth, RegionType language,
            bool useHkChannelList = false)
        {
            try
            {
                clientSession.SessionId = clientSession.Channel?.Id != null
                    ? sessionRefHolder[clientSession.Channel.Id].SessionId : 0;


                if (((loginConfiguration.Value.ClientVersion != null) &&
                        (clientVersion != loginConfiguration.Value.ClientVersion))
                    || ((loginConfiguration.Value.Md5String != null) && (md5String != loginConfiguration.Value.Md5String)))
                {
                    await FailAsync(clientSession, LoginFailType.OldClient, useHkChannelList);
                    return;
                }

                if (useApiAuth)
                {
                    username = await authHttpClient.GetAwaitingConnectionAsync(null, passwordToken, clientSession.SessionId);
                }

                var acc = await accountDao.FirstOrDefaultAsync(s => s.Name == username);

                if ((acc == null)
                    || (!useApiAuth && !string.Equals(acc.Password?.ToUpper(), passwordToken, StringComparison.Ordinal)))
                {
                    await FailAsync(clientSession, LoginFailType.AccountOrPasswordWrong, useHkChannelList);
                    return;
                }

                var authority = await penaltyService.IsBannedAsync(acc.AccountId) ? AuthorityType.Banned : acc.Authority;
                switch (authority)
                {
                    case AuthorityType.Banned:
                        await FailAsync(clientSession, LoginFailType.Banned, useHkChannelList);
                        return;
                    case AuthorityType.Closed:
                    case AuthorityType.Unconfirmed:
                        await FailAsync(clientSession, LoginFailType.CantConnect, useHkChannelList);
                        return;
                    default:
                        var connectedAccount = await pubSubHub.GetSubscribersAsync();
                        var comChannels = await channelHub.GetCommunicationChannels();
                        var servers = comChannels.Where(x => x.IsListed()).OrderBy(x => x.ServerId).ThenBy(x => x.Id).ToList();
                        if (connectedAccount.Any(x => x.Name == acc.Name))
                        {
                            connectedAccount = await TakeOverAsync(acc.Name);
                            // The closed session saved the account on its way out; writing back the copy
                            // read before it would undo that save.
                            var accountId = acc.AccountId;
                            acc = await accountDao.FirstOrDefaultAsync(s => s.AccountId == accountId) ?? acc;
                        }

                        if (connectedAccount.Any(x => x.Name == acc.Name))
                        {
                            await FailAsync(clientSession, LoginFailType.AlreadyConnected, useHkChannelList);
                            return;
                        }

                        acc.Language = language;

                        acc = await accountDao.TryInsertOrUpdateAsync(acc);
                        if (servers.Count <= 0)
                        {
                            await FailAsync(clientSession, LoginFailType.CantConnect, useHkChannelList);
                            return;
                        }

                        if (servers.Count(s => !s.IsMaintenance) == 0 && acc.Authority < AuthorityType.GameMaster)
                        {
                            await FailAsync(clientSession, LoginFailType.Maintenance, useHkChannelList);
                            return;
                        }

                        if (useHkChannelList)
                        {
                            // SessionId=0 唔能當世界金鑰，否則 FindReadyAccount 對唔上／多人撞 0。
                            if (clientSession.SessionId == 0)
                            {
                                await FailAsync(clientSession, LoginFailType.CantConnect, useHkChannelList);
                                return;
                            }

                            // 港版選完人物送 DAC，裡面沒有密碼。先把這次金鑰登記在主伺服器，世界才能認這個人。
                            var ticket = Guid.NewGuid().ToString();
                            await authHttpClient.StoreAuthCodeAsync(ticket, acc.Name);
                            if (await authHttpClient.GetAwaitingConnectionAsync(null, ticket, clientSession.SessionId) == null)
                            {
                                await FailAsync(clientSession, LoginFailType.CantConnect, useHkChannelList);
                                return;
                            }

                            // 港版 NostaleX 沒有 NsTeST。成功回覆必須是「ok 金鑰 頻道…」，連線留著等客戶端自己選頻道。
                            await clientSession.SendPacketAsync(new HkServerListPacket
                            {
                                Line = HkChannelList(clientSession.SessionId, servers, connectedAccount, useApiAuth)
                            });
                            return;
                        }

                        var subpacket = new List<NsTeStSubPacket?>();
                        var i = 1;
                        var nstest = new NsTestPacket
                        {
                            AccountName = username,
                            SubPacket = subpacket,
                            SessionId = clientSession.SessionId,
                            Unknown = useApiAuth ? 2 : (int?)null,
                            RegionType = language
                        };
                        var serverId = 0;
                        foreach (var server in servers)
                        {
                            if (serverId != server.ServerId)
                            {
                                i = 1;
                                serverId = server.ServerId;
                            }

                            // Color=0：唔畫負載色點；CharacterCount=0：隱藏角色數。
                            // WorldCount 唔可以係 0（歐服會令地區欄多個空位綠點）；ServerId=0 時顯示用 1。
                            // connectedAccount／characterDao 暫留 DI。
                            _ = connectedAccount;
                            _ = characterDao;
                            var worldGroup = serverId == 0 ? 1 : serverId;
                            subpacket.Add(new NsTeStSubPacket
                            {
                                Host = server.DisplayHost ?? server.Host,
                                Port = server.DisplayPort ?? server.Port,
                                Color = 0,
                                WorldCount = worldGroup,
                                WorldId = i,
                                Name = server.Name,
                            });

                            nstest.ServerCharacters[worldGroup].WorldId = i;
                            nstest.ServerCharacters[worldGroup].CharacterCount = 0;

                            i++;
                        }

                        subpacket.Add(new NsTeStSubPacket
                        {
                            Host = "-1",
                            Port = null,
                            Color = null,
                            WorldCount = 10000,
                            WorldId = 10000,
                            Name = useApiAuth ? "4" : "1"
                        }); //useless server to end the client reception

                        await clientSession.SendPacketAsync(nstest);
                        return;
                }
            }
            catch
            {
                if (useHkChannelList)
                {
                    await clientSession.SendPacketAsync(new HkFailNoticePacket
                    {
                        Message = HkFailMessage(LoginFailType.UnhandledError)
                    });
                }
                else
                {
                    await clientSession.SendPacketAsync(new FailcPacket
                    {
                        Type = LoginFailType.UnhandledError
                    });
                }

                throw;
            }
        }

        // 港版 NostaleX 收到 failc 後，確認鍵會呼叫 PostQuitMessage，整隻遊戲關掉。
        // 改送 fail 文字，客戶端留在登入畫面，連線也不拆，可以立刻再試。
        private static async Task FailAsync(Networking.ClientSession.ClientSession clientSession, LoginFailType type, bool useHkChannelList)
        {
            if (useHkChannelList)
            {
                await clientSession.SendPacketAsync(new HkFailNoticePacket
                {
                    Message = HkFailMessage(type)
                });
                return;
            }

            await clientSession.SendPacketAsync(new FailcPacket
            {
                Type = type
            });
            await clientSession.DisconnectAsync();
        }

        // 登入編碼只送 ASCII。中文會被換成問號，港版畫面就只看得到 ?。
        private static string HkFailMessage(LoginFailType type) => type switch
        {
            LoginFailType.OldClient => "Client version does not match",
            LoginFailType.Maintenance => "Server is under maintenance",
            LoginFailType.AlreadyConnected => "This account is already online",
            LoginFailType.AccountOrPasswordWrong => "Wrong account or password",
            LoginFailType.CantConnect => "Channel is unavailable",
            LoginFailType.Banned => "This account is banned",
            LoginFailType.WrongCaps => "Password is case sensitive",
            LoginFailType.WrongCountry => "Region does not match",
            _ => "Login failed"
        };

        // 港版頻道列：金鑰是世界握手用的 SessionId。頻道格式是 ip:port:人數:群組.頻道.名稱，最後一筆是結束標記。
        private static string HkChannelList(int sessionId, List<ChannelInfo> servers, List<Subscriber> connectedAccount, bool useApiAuth)
        {
            var builder = new StringBuilder();
            builder.Append(sessionId);
            var serverId = 0;
            var channel = 1;
            foreach (var server in servers)
            {
                if (serverId != server.ServerId)
                {
                    channel = 1;
                    serverId = server.ServerId;
                }

                // 同 NsTeST：color 0＝唔顯示負載綠點；ServerId 0 顯示群組用 1。
                _ = connectedAccount;
                _ = server.ConnectedAccountLimit;
                var worldGroup = serverId == 0 ? 1 : serverId;
                var name = HkChannelName(server.Name);
                builder.Append(' ');
                builder.Append(server.DisplayHost ?? server.Host);
                builder.Append(':');
                builder.Append(server.DisplayPort ?? server.Port);
                builder.Append(':');
                builder.Append(0);
                builder.Append(':');
                builder.Append(worldGroup);
                builder.Append('.');
                builder.Append(channel);
                builder.Append('.');
                builder.Append(name);
                channel++;
            }

            builder.Append(" -1:-1:-1:10000.10000.");
            builder.Append(useApiAuth ? '4' : '1');
            return builder.ToString();
        }

        // 名稱裡的空白、冒號、句點會被客戶端當成欄位分隔，先清掉。
        private static string HkChannelName(string? name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "NosCore";
            }

            var cleaned = name.Replace(" ", string.Empty, StringComparison.Ordinal)
                .Replace(":", string.Empty, StringComparison.Ordinal)
                .Replace(".", string.Empty, StringComparison.Ordinal);
            return cleaned.Length == 0 ? "NosCore" : cleaned;
        }

        // The accounts connected once the account's session is gone, or as they stand when it
        // outlasts the wait.
        private async Task<List<Subscriber>> TakeOverAsync(string accountName)
        {
            await pubSubHub.DisconnectAccountAsync(accountName);
            var started = time.GetTimestamp();
            while (true)
            {
                await Task.Delay(TakeOverPoll, time);
                var connected = await pubSubHub.GetSubscribersAsync();
                if (connected.All(x => x.Name != accountName) || time.GetElapsedTime(started) >= TakeOverTimeout)
                {
                    return connected;
                }
            }
        }
    }
}
