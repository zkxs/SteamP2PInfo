using Steamworks;

namespace SteamP2PInfo
{
    public class SteamLobby
    {
        public CSteamID ID { get; private set; }
        public bool Initialized { get; set; }

        public ulong IDLong { get { return (ulong)ID; } }

        public SteamLobby(CSteamID ID)
        {
            this.ID = ID;
            Initialized = false;
        }

        public override bool Equals(object obj)
        {
            return obj is SteamLobby lobby &&
                   ID.Equals(lobby.ID);
        }

        public override int GetHashCode()
        {
            return ID.GetHashCode();
        }
    }
}
