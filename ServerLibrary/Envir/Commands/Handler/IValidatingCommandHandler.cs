using Server.Models;

namespace Server.Envir.Commands.Handler
{
    public interface IValidatingCommandHandler : ICommandHandler
    {
        bool IsAllowedByPlayer(PlayerObject player);
        bool CommandExists(string command);
        /// <summary>Decision 13: whether this player may run this command.</summary>
        bool MayUse(PlayerObject player, string command);
    }
}
