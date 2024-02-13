using System;
using System.Linq;
using Steamworks;

namespace SteamP2PInfo
{
    /// <summary>
    /// Represents a Steam P2P peer connected using the ISteamNetworking API.
    /// </summary>
    class SteamPeerOldAPI : SteamPeerBase
    {
        /// <summary>
        /// Combination of IP/port. Used query ping for old API connections using the ETW ping monitor.
        /// </summary>
        private ulong mNetIdentity;

        /// <summary>
        /// Object providing information on the steam P2P connection.
        /// </summary>
        private P2PSessionState_t mSessionState;

        public override bool IsOldAPI { get { return true; } }

        /// <summary>
        /// Ping to peer in milliseconds.
        /// </summary>
        public override double Ping { get { return ETWPingMonitor.GetPing(mNetIdentity); } }

        public override double ConnectionQuality { get { return 1d / (0.01d * ETWPingMonitor.GetJitter(mNetIdentity) + 1d); } }

        public override string RemoteIP { get; protected set; }

        public override string Location { get; protected set; }

        protected override SteamNetworkingIPAddr RemoteAddress
        {
            get
            {
                SteamNetworkingIPAddr address = new SteamNetworkingIPAddr();
                address.SetIPv4(mSessionState.m_nRemoteIP, mSessionState.m_nRemotePort);
                return address;
            }
        }

        public SteamPeerOldAPI(CSteamID steamId, bool authSession) : base(steamId, authSession) { }

        public override void Initialize()
        {
            mSessionState = new P2PSessionState_t();
            UpdatePeerInfo();
            Logger.WriteLine($"[PEER CONNECT] \"{Name}\" (https://steamcommunity.com/profiles/{(ulong)SteamID}) ({RemoteIP}) has connected via SteamNetworking");
            Initialized = true;
        }

        public override void Dispose()
        {
            ETWPingMonitor.Unregister(mNetIdentity);
        }

        public override bool UpdatePeerInfo()
        {
            if (!SteamNetworking.GetP2PSessionState(SteamID, out P2PSessionState_t session) || !IsSessionStateOK(session))
                return false;

            var oldAddress = RemoteAddress;
            bool endpointChanged = mSessionState.m_nRemoteIP != session.m_nRemoteIP || mSessionState.m_nRemotePort != session.m_nRemotePort;
            mSessionState = session;

            if (!Initialized || endpointChanged)
            {
                ETWPingMonitor.Unregister(mNetIdentity);

                OnAddressUpdate(oldAddress, mSessionState.m_bUsingRelay != 0);
                byte[] ipBytes = BitConverter.GetBytes(mSessionState.m_nRemoteIP).Reverse().ToArray();
                mNetIdentity = (ulong)mSessionState.m_nRemotePort << 32 | BitConverter.ToUInt32(ipBytes, 0);
                ETWPingMonitor.Register(mNetIdentity);
            }
            RecordPeerInfo(Ping, ConnectionQuality);
            return true;
        }

        public static bool IsSessionStateOK(P2PSessionState_t session)
        {
            return session.m_eP2PSessionError == 0 && (session.m_bConnecting != 0 || session.m_bConnectionActive != 0);
        }

        public override bool IsConnStateOK()
        {
            return true;
        }
    }
}
