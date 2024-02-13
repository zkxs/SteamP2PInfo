using Steamworks;

namespace SteamP2PInfo
{
    /// <summary>
    /// Represents a Steam P2P peer connected using the ISteamNetworkingMessages API.
    /// </summary>
    class SteamPeerNewAPI : SteamPeerBase
    {
        /// <summary>
        /// Object providing information on the steam P2P connection.
        /// </summary>
        private SteamNetConnectionInfo_t mConnInfo;

        /// <summary>
        /// Object providing realtime information on the steam P2P connection (namely ping)
        /// </summary>
        private SteamNetConnectionRealTimeStatus_t mRealTimeStatus;

        public override bool IsOldAPI { get { return false; } }

        public override double Ping => mRealTimeStatus.m_nPing;

        public override double ConnectionQuality => mRealTimeStatus.m_flConnectionQualityLocal;

        protected override SteamNetworkingIPAddr RemoteAddress { get { return mConnInfo.m_addrRemote; } }

        public override string RemoteIP { get; protected set; }

        public override string Location { get; protected set; }

        private ESteamNetworkingConnectionState connectionState = ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_None;

        public SteamPeerNewAPI(CSteamID steamId, bool authSession) : base(steamId, authSession) { }

        public override void Initialize()
        {
            mConnInfo = new SteamNetConnectionInfo_t();
            mRealTimeStatus = new SteamNetConnectionRealTimeStatus_t();

            UpdatePeerInfo();
            Logger.WriteLine($"[PEER CONNECT] \"{Name}\" (https://steamcommunity.com/profiles/{(ulong)SteamID}) has connected via SteamNetworkingMessages");
            Initialized = true;
        }

        public override bool UpdatePeerInfo()
        {
            SteamNetworkingIdentity networkingIdentity = new SteamNetworkingIdentity();
            networkingIdentity.SetSteamID(SteamID);

            var oldAddress = RemoteAddress;
            connectionState = SteamNetworkingMessages.GetSessionConnectionInfo(ref networkingIdentity, out mConnInfo, out mRealTimeStatus);
            if (!Initialized || !RemoteAddress.Equals(oldAddress))
            {
                OnAddressUpdate(oldAddress, mConnInfo.m_idPOPRelay.m_SteamNetworkingPOPID != 0);
            }

            bool connected = IsConnStateOK();
            if (connected)
            {
                RecordPeerInfo(Ping, ConnectionQuality);
            }
            return connected;
        }

        public override bool IsConnStateOK()
        {
            bool connected = (
                connectionState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting ||
                connectionState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected
            );

            return connected;
        }
    }
}
