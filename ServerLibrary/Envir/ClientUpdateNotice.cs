using System.Linq;
using Library;

namespace Server.Envir
{
    /// <summary>P9-13: tells players in the game that there is a new client. Call on the game thread.</summary>
    public static class ClientUpdateNotice
    {
        /// <summary>Whether this client would be refused at its next login (it said its version and that one is not allowed any more).</summary>
        public static bool Outdated(SConnection con) =>
            Config.CheckVersion && con.ClientHash != null && Config.ClientHashes.Count > 0 && !Config.ClientHashes.Exists(h => Functions.IsMatch(h, con.ClientHash));

        /// <summary>
        /// One line to each player in the game: those whose client can no longer log in are told so; the others only when
        /// <paramref name="everyone"/> (new game files). Returns how many of each were told.
        /// </summary>
        public static (int Outdated, int Others) Send(bool everyone)
        {
            int outdated = 0, others = 0;
            foreach (SConnection con in SEnvir.Connections.Where(c => c.Stage == GameStage.Game && c.Player != null).ToList())
            {
                if (Outdated(con)) { con.ReceiveChat(con.Language.ClientOutdated, MessageType.Announcement); outdated++; }
                else if (everyone) { con.ReceiveChat(con.Language.ClientUpdated, MessageType.Announcement); others++; }
            }
            if (outdated + others > 0) SEnvir.Log($"[Version] New client announced to {outdated + others} players ({outdated} must update)");
            return (outdated, others);
        }
    }
}
