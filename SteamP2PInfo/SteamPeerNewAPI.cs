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

        public SteamPeerNewAPI(CSteamID steamId) : base(steamId)
        {
            mConnInfo = new SteamNetConnectionInfo_t();
            mRealTimeStatus = new SteamNetConnectionRealTimeStatus_t();

            UpdatePeerInfo();
        }

        public override bool UpdatePeerInfo()
        {
            SteamNetworkingIdentity networkingIdentity = new SteamNetworkingIdentity();
            networkingIdentity.SetSteamID(SteamID);

            var oldAddress = RemoteAddress;
            var connState = SteamNetworkingMessages.GetSessionConnectionInfo(ref networkingIdentity, out mConnInfo, out mRealTimeStatus);
            if (!RemoteAddress.Equals(oldAddress))
            {
                OnAddressUpdate(oldAddress, mConnInfo.m_idPOPRelay.m_SteamNetworkingPOPID != 0);
            }

            RecordPeerInfo(Ping, ConnectionQuality);
            return IsConnStateOK(connState);
        }

        public static bool IsConnStateOK(ESteamNetworkingConnectionState connState)
        {
            return (connState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting ||
                     connState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected);
        }
    }
}
