using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using SteamP2PInfo.Config;
using Steamworks;

namespace SteamP2PInfo
{
    /// <summary>
    /// Manage a list of active Steam P2P peers. The peers must be in a steam lobby with the current user to be detected.
    /// They will automatically be removed from the list if no packet was sent/recieved for a set amount of time.
    /// </summary>
    static class SteamPeerManager
    {
        private static FileStream fs;
        private static StreamReader sr;
        private static FileSystemWatcher fsWatcher;
        private static bool mustReopenLog = true;
        private static readonly Regex steamid3User = new Regex(@"\[U:1:(?<id>\d+)\]", RegexOptions.Compiled);
        private static readonly Regex steamid3Lobby = new Regex(@"\[L:1:(?<id>\d+)\]", RegexOptions.Compiled);
        private const long steamid64ident = 76561197960265728;

        /// <summary>
        /// List of Steam lobbies the local player is currently in. bool is true if the 1st-time lobby code has been ran
        /// </summary>
        private static Dictionary<CSteamID, bool> mLobbies = new Dictionary<CSteamID, bool>();

        /// <summary>
        /// List of peers mapped by Steam ID.
        /// </summary>
        private static Dictionary<CSteamID, SteamPeerBase> mPeers = new Dictionary<CSteamID, SteamPeerBase>();

        private static List<KeyValuePair<CSteamID, SteamPeerBase>> inactivePeers = new List<KeyValuePair<CSteamID, SteamPeerBase>>();
        private static List<CSteamID> inactiveLobbies = new List<CSteamID>();

        public static void Init()
        {
            fsWatcher = new FileSystemWatcher(Path.GetDirectoryName(Settings.Default.SteamLogPath));
            fsWatcher.Filter = Path.GetFileName(Settings.Default.SteamLogPath);
            fsWatcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size;
            fsWatcher.Changed += (e, s) => mustReopenLog = true;
            fsWatcher.EnableRaisingEvents = true;
        }

        private static CSteamID ExtractUser(string str)
        {
            Match m = steamid3User.Match(str);
            if (m.Success)
            {
                return new CSteamID(ulong.Parse(m.Groups["id"].Value) + steamid64ident);
            }
            else
            {
                return new CSteamID(0);
            }
        }

        private static CSteamID ExtractLobby(string str)
        {
            Match m = steamid3Lobby.Match(str);
            if (m.Success)
            {
                return new CSteamID(0x186000000000000ul | ulong.Parse(m.Groups["id"].Value));
            }
            else
            {
                return new CSteamID(0);
            }
        }

        private static void AddPeer(CSteamID player, bool authSession)
        {
            SteamPeerBase newPeer = GetPeer(player, authSession);
            if (newPeer != null)
            {
                mPeers.Add(player, newPeer);
            }
        }

        private static SteamPeerBase GetPeer(CSteamID player, bool authSession)
        {
            if (SteamNetworking.GetP2PSessionState(player, out P2PSessionState_t pConnectionState) && SteamPeerOldAPI.IsSessionStateOK(pConnectionState))
            {
                SteamPeerOldAPI peer = new SteamPeerOldAPI(player, authSession);
                if (GameConfig.Current.SetPlayedWith)
                {
                    SteamFriends.SetPlayedWith(player);
                }
                return peer;
            }
            else
            {
                SteamPeerNewAPI peer = new SteamPeerNewAPI(player, authSession);
                if (GameConfig.Current.SetPlayedWith)
                {
                    SteamFriends.SetPlayedWith(player);
                }
                return peer;
            }
        }

        public async static void UpdatePeerList()
        {
            // step 1: deal with log file
            if (mustReopenLog)
            {
                sr?.Dispose();
                fs?.Close();
                fs?.Dispose();

                try
                {
                    fs = new FileStream(Settings.Default.SteamLogPath, FileMode.OpenOrCreate, FileAccess.Read, FileShare.ReadWrite);
                    sr = new StreamReader(fs);
                    mustReopenLog = false;
                    Logger.WriteLine($"[PARSE INFO] Reopened log file");
                }
                catch (DirectoryNotFoundException)
                {
                    MessageBox.Show("Steam IPC log file directory does not exist", "Directory Not Found", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }

            // step 2: read lines from log file and peform per-line processing
            int processed = 0;
            while (!mustReopenLog)
            {
                string line = await sr.ReadLineAsync();
                if (line == null) break;

                // this should happen about once a second, so we can be generous and say a 100tick game sending 5 packets per tick over 2 seconds would create about 1000 log lines
                if (processed > 1000)
                {
                    Logger.WriteLine($"[PARSE LAG] Maximum lines parsed this tick, will try and catch up next tick.");
                    continue;
                }

                if (!line.Contains(GameConfig.Current.ProcessName))
                    continue;

                bool begin;
                if (line.Contains("IClientMatchmaking") && !line.Contains("IClientMatchmaking::LeaveLobby"))
                {
                    CSteamID lobby = ExtractLobby(line);
                    if (lobby.IsLobby() && !mLobbies.ContainsKey(lobby))
                    {
                        mLobbies.Add(lobby, false);
                        Logger.WriteLine($"[LOBBY CONNECT] {(ulong)lobby}");
                    }
                    // rest of lobby stuff is handled later
                    continue;
                }
                else if (line.Contains("BeginAuthSession"))
                {
                    begin = true;
                }
                else if (line.Contains("EndAuthSession"))
                {
                    begin = false;
                }
                else
                {
                    continue; // no idea wtf this line was, but it doesn't belong
                }

                // everything below this point handles AuthSession peers

                CSteamID steamID = ExtractUser(line);

                if (steamID.m_SteamID != 0)
                {
                    if (steamID.BIndividualAccount())
                    {
                        if (begin)
                        {
                            if (mPeers.TryGetValue(steamID, out SteamPeerBase peer))
                            {
                                peer.OnSessionRestart();
                            }
                            else
                            {
                                AddPeer(steamID, true);
                            }
                        }
                        else
                        {
                            // peer just disconnected
                            if (mPeers.TryGetValue(steamID, out SteamPeerBase peer))
                            {
                                mPeers.Remove(steamID);
                                peer.disconnectReason = SteamPeerBase.DisconnectReason.AUTH_SESSION_ENDED;
                                inactivePeers.Add(new KeyValuePair<CSteamID, SteamPeerBase>(steamID, peer));
                            }
                        }
                    }
                    else
                    {
                        Logger.WriteLine($"[PARSE ERROR] \"{steamID}\" was not a valid steam user");
                    }
                }
                else
                {
                    Logger.WriteLine($"[PARSE ERROR] could not extract SteamID from \"{line}\"");
                }

                processed += 1;
            }

            // step 3: deal with lobbies
            foreach (var lobbyPair in mLobbies)
            {
                var lobbyID = lobbyPair.Key;
                var lobbyInitialized = lobbyPair.Value;

                int numMembers = SteamMatchmaking.GetNumLobbyMembers(lobbyID);
                if (numMembers == 0)
                {
                    Logger.WriteLine($"[LOBBY DISCONNECT] empty lobby {(ulong)lobbyID}");
                    inactiveLobbies.Add(lobbyID);
                    continue;
                }

                bool selfInLobby = false;
                for (int i = 0; i < numMembers; i++)
                {
                    CSteamID steamID = SteamMatchmaking.GetLobbyMemberByIndex(lobbyID, i);

                    if (steamID == SteamUser.GetSteamID())
                    {
                        // peer is me
                        selfInLobby = true;
                        continue;
                    }
                    else if (steamID == (CSteamID)0 || mPeers.ContainsKey(steamID))
                    {
                        // peer is invalid OR already in map
                        continue;
                    }

                    AddPeer(steamID, false);
                }

                if (!selfInLobby)
                {
                    Logger.WriteLine($"[LOBBY DISCONNECT] I'm no longer in {(ulong)lobbyID}");
                    inactiveLobbies.Add(lobbyID);
                    continue;
                }

                // lobby is good, if it's not initialized do the debug printing
                if (!lobbyInitialized && Logger.Enabled())
                {
                    if (SteamMatchmaking.GetLobbyGameServer(lobbyID, out uint serverIP, out ushort serverPort, out CSteamID serverID))
                    {
                        Logger.WriteLine($"[LOBBY GAMESERVER] {(ulong)lobbyID} = [{serverIP}:{serverPort}] [{(ulong)serverID}]");
                    }
                    mLobbies[lobbyID] = true;
                }
            }
            // second pass to remove inactive lobbies from list
            foreach (var lobbyID in inactiveLobbies)
            {
                mLobbies.Remove(lobbyID);
            }

            // step 4: Handle each peer, including cleaning up old peers. We can't remove from a Dictionary while iterating, so we save the entries we need to delete and then do a second pass.
            foreach (var peerMapping in mPeers)
            {
                var player = peerMapping.Key;
                var peer = peerMapping.Value;

                // we only initialize here because we may have just done a big log catchup and done who-knows-how-many peer adds/removes
                if (!peer.Initialized)
                {
                    peer.Initialize();
                }

                bool peerAlive = true;
                if (!peer.AuthSession)
                {
                    // this was not an AuthSession peer, so we need to check for lobby ending
                    bool hasLobbyInCommon = false;
                    foreach (var lobbyPair in mLobbies)
                    {
                        var lobby = lobbyPair.Key;
                        if (SteamFriends.IsUserInSource(player, lobby))
                        {
                            hasLobbyInCommon = true;
                            break;
                        }
                    }
                    peerAlive &= hasLobbyInCommon;
                }

                // if the peer appears alive, do a final connection check
                if (peerAlive)
                {
                    peerAlive &= peer.UpdatePeerInfo();
                }

                // remove dead peers
                if (!peerAlive)
                {
                    peer.disconnectReason = SteamPeerBase.DisconnectReason.PEER_DISCONNECTED;
                    inactivePeers.Add(peerMapping);
                }
            }

            // step 5: do a second pass over the map to remove dead peers
            foreach (var peerKeyValuePair in inactivePeers)
            {
                var peer = peerKeyValuePair.Value;
                if (Logger.Enabled())
                {
                    string summary = peer.GetConnectionSummary();
                    double elapsed = peer.LastPeerActivityMilliseconds() / 1000.0;

                    switch (peer.disconnectReason)
                    {
                        case SteamPeerBase.DisconnectReason.AUTH_SESSION_ENDED:
                            Logger.WriteLine($"[PEER DISCONNECT] \"{peer.Name}\" (https://steamcommunity.com/profiles/{(ulong)peer.SteamID}) ({peer.RemoteIP}) ({peer.Location}) game session ended. {summary}. Lasted {elapsed:.0}ms.");
                            break;
                        case SteamPeerBase.DisconnectReason.PEER_DISCONNECTED:
                            Logger.WriteLine($"[PEER DISCONNECT] \"{peer.Name}\" (https://steamcommunity.com/profiles/{(ulong)peer.SteamID}) ({peer.RemoteIP}) ({peer.Location}) peer disconnected from monitoring connection. {summary}. Lasted {elapsed:.0}ms.");
                            break;
                        default:
                            Logger.WriteLine($"[PEER DISCONNECT] \"{peer.Name}\" (https://steamcommunity.com/profiles/{(ulong)peer.SteamID}) ({peer.RemoteIP}) ({peer.Location}) unknown reason. {summary}. Lasted {elapsed:.0}ms.");
                            break;
                    }

                }
                peer.Dispose();
                mPeers.Remove(peerKeyValuePair.Key);
            }
            inactivePeers.Clear(); // empty this in one operation vs during iteration because it's probably cheaper
        }

        public static IEnumerable<SteamPeerBase> GetPeers()
        {
            return mPeers
                .Select(entry => entry.Value)
                .Where(peer => peer.IsConnStateOK());
        }
    }
}
