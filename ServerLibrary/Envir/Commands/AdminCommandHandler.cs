using Server.Envir.Commands.Command.Admin;
using Server.Envir.Commands.Handler;
using Server.Models;

namespace Server.Envir.Commands
{
    public class AdminCommandHandler : AbstractCommandHandler<IAdminCommand>
    {
        // Decision 13: any game master level may use admin commands; each command checks its own level (CommandLevels).
        public override bool IsAllowedByPlayer(PlayerObject player)
        {
            return CommandLevels.Of(player.Character.Account) >= GMLevel.Supervisor;
        }

        public override bool MayUse(PlayerObject player, string command) =>
            CommandLevels.Of(player.Character.Account) >= CommandLevels.Required(command);

        public override void Handle(PlayerObject player, string[] input)
        {
            string command = input[0].ToUpper();
            if (IsAllowedByPlayer(player) && CommandExists(command) && !MayUse(player, command))
                throw new Exceptions.UserCommandException(
                    $"@{command} 需要{CommandLevels.Name(CommandLevels.Required(command))}级别，你是{CommandLevels.Name(CommandLevels.Of(player.Character.Account))}。");
            base.Handle(player, input);
        }
    }
}
