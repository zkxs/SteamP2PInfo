using System;
using System.Collections.Generic;
using System.Diagnostics;
using SteamP2PInfo.Config;
using Steamworks;

namespace SteamP2PInfo
{
    /// <summary>
    /// Repr
    /// </summary>
    abstract class SteamPeerBase : IDisposable
    {
        /// <summary>
        /// Steam ID of the peer.
        /// </summary>
        public CSteamID SteamID { get; protected set; }

        /// <summary>
        /// true if this peer came from BeginAuthSession logs
        /// </summary>
        public bool AuthSession { get; private set; }

        // The following field is probably useless now that Steam appears to have disabled the IsPlayingSharedGame request

        /// <summary>
        /// Main Steam ID of the peer, if playing on an alternate account. 
        /// </summary>
        public CSteamID MainSteamID { get; protected set; }

        /// <summary>
        /// Steam persona name of the peer.
        /// </summary>
        public virtual string Name { get { return SteamFriends.GetFriendPersonaName(SteamID); } }

        /// <summary>
        /// True if the peer is connected via the deprected api, ISteamNetworking.
        /// </summary>
        public abstract bool IsOldAPI { get; }

        /// <summary>
        /// Ping to peer in milliseconds.
        /// </summary>
        public abstract double Ping { get; }

        /// <summary>
        /// Subjective measure of connection quality to the remote peer where 0 = horrible and 1 = perfect.
        /// May not be very accurate if using the old API. When using the new API, should be directly related to packet loss.
        /// </summary>
        public abstract double ConnectionQuality { get; }

        protected abstract SteamNetworkingIPAddr RemoteAddress { get; }

        public abstract string RemoteIP { get; protected set; }

        public abstract string Location { get; protected set; }

        public bool Initialized { get; protected set; } = false;

        /// <summary>
        /// Initialize this class and establish the connection to the peer.
        /// </summary>
        public abstract void Initialize();

        /// <summary>
        /// handle address changes (including the initial setting of the address!).
        /// </summary>
        /// <param name="oldAddress"></param>
        /// <param name="relayed"></param>
        protected void OnAddressUpdate(SteamNetworkingIPAddr oldAddress, bool relayed)
        {
            RemoteAddress.ToString(out string ip, false);
            string oldIp = RemoteIP;
            RemoteIP = ip;

            if (Initialized)
            {
                Logger.WriteLine($"Address for {(ulong)SteamID} changed from \"{oldIp}\" to \"{RemoteIP}\"");
            }

            string oldLocation = Location;
            Location = null;

            // if the new address is invalid, handle it differently and skip the geoip call
            var fakeIpType = RemoteAddress.GetFakeIPType();
            if (fakeIpType == ESteamNetworkingFakeIPType.k_ESteamNetworkingFakeIPType_NotFake && ip != "" && ip != "::")
            {
                if (!relayed)
                {
                    IpLocationAPI.GetLocationAsync(ip, location =>
                    {
                        Location = location;
                        if (Initialized)
                        {
                            Logger.WriteLine($"Location for {(ulong)SteamID} changed from \"{oldLocation}\" to \"{location}\"");
                        }
                    });
                }
            }
            else
            {
                string location;
                switch (fakeIpType)
                {
                    case ESteamNetworkingFakeIPType.k_ESteamNetworkingFakeIPType_Invalid:
                        location = "ERROR: invalid IP";
                        break;
                    case ESteamNetworkingFakeIPType.k_ESteamNetworkingFakeIPType_GlobalIPv4:
                        location = "ERROR: global IP";
                        break;
                    case ESteamNetworkingFakeIPType.k_ESteamNetworkingFakeIPType_LocalIPv4:
                        location = "ERROR: local IP";
                        break;
                    case ESteamNetworkingFakeIPType.k_ESteamNetworkingFakeIPType__Force32Bit:
                        location = "ERROR: Force32Bit";
                        break;
                    default:
                        location = $"ERROR: {fakeIpType}";
                        break;
                }

                if (Initialized) Logger.WriteLine($"Location for {(ulong)SteamID} changed from \"{oldLocation}\" to \"{location}\"");
            }
        }

        private List<double> pings = new List<double>();
        private List<double> connectionQualities = new List<double>();

        private Stopwatch timeSinceLastSessionStarted;
        internal DisconnectReason disconnectReason;

        /// <summary>
        /// ARGB hexadecimal color code used to fill the ping text.
        /// </summary>
        public string PingColor
        {
            get
            {
                OverlayConfig.PingColorRange range = new OverlayConfig.PingColorRange()
                {
                    Threshold = double.NegativeInfinity,
                    Color = GameConfig.Current.OverlayConfig.TextColor
                };

                foreach (OverlayConfig.PingColorRange r in GameConfig.Current.OverlayConfig.PingColors)
                {
                    if (r.Threshold <= Ping && r.Threshold > range.Threshold)
                        range = r;
                }

                return range.Color;
            }
        }

        protected SteamPeerBase(CSteamID steamID, bool authSession)
        {
            SteamID = steamID;
            AuthSession = authSession;
            timeSinceLastSessionStarted = Stopwatch.StartNew();
            disconnectReason = DisconnectReason.NONE;
        }

        public void OnSessionRestart()
        {
            timeSinceLastSessionStarted.Restart();
        }

        /// <summary>
        /// Update peer info that may not be known at instance creation time.
        /// Should return true if the peer is still connected and false otherwise.
        /// </summary>
        public abstract bool UpdatePeerInfo();

        protected void RecordPeerInfo(double ping, double connectionQuality)
        {
            if (ping >= 0)
                pings.Add(ping);
            if (connectionQuality >= 0)
                connectionQualities.Add(connectionQuality);
        }

        public string GetConnectionSummary()
        {
            if (pings.Count == 0 && connectionQualities.Count == 0)
            {
                return "No ping/connection data available.";
            }

            // ping
            double minPing = double.PositiveInfinity;
            double maxPing = 0;
            double totalPing = 0;
            foreach (double ping in pings)
            {
                if (ping < minPing)
                {
                    minPing = ping;
                }
                if (ping > maxPing)
                {
                    maxPing = ping;
                }
                totalPing += ping;
            }
            double averagePing = totalPing / pings.Count;

            // connection quality
            double minConnectionQuality = double.PositiveInfinity;
            double maxConnectionQuality = 0;
            double totalConnectionQuality = 0;
            foreach (double connectionQuality in connectionQualities)
            {
                if (connectionQuality < minConnectionQuality)
                {
                    minConnectionQuality = connectionQuality;
                }
                if (connectionQuality > maxConnectionQuality)
                {
                    maxConnectionQuality = connectionQuality;
                }
                totalConnectionQuality += connectionQuality;
            }
            double averageConnectionQuality = totalConnectionQuality / connectionQualities.Count;

            return $"PING min={minPing:.0} avg={averagePing:.0} max={maxPing:.0}; QUALITY min={minConnectionQuality * 100:.0} avg={averageConnectionQuality * 100:.0} max={maxConnectionQuality * 100:.0}";
        }

        public virtual void Dispose() { }

        /// <summary>
        /// Check if the peer is okay to display. If false the peer may still be kept around in case it becomes active, but it won't be shown in any lists.
        /// </summary>
        /// <returns></returns>
        public abstract bool IsConnStateOK();

        internal long LastPeerActivityMilliseconds()
        {
            return timeSinceLastSessionStarted.ElapsedMilliseconds;
        }

        internal enum DisconnectReason
        {
            NONE,
            AUTH_SESSION_ENDED,
            PEER_DISCONNECTED,
        }
    }
}
