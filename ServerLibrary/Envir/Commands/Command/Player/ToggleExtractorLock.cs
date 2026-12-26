using Library;
using Server.Envir.Commands.Command;
using Server.Envir.Commands.Command.Player;
using Server.Models;

namespace Server.Envir.Commands.Player
{
    class ToggleExtractorLock : AbstractCommand<IPlayerCommand>
    {
        public override string VALUE => "EXTRACTORLOCK";

        public override void Action(PlayerObject player)
        {
            player.ExtractorLock = !player.ExtractorLock;
            player.Connection.ReceiveChatWithObservers(con => player.ExtractorLock ? con.Language.ExtractionEnabled : con.Language.ExtractionLocked, MessageType.System);
        }
    }
}
