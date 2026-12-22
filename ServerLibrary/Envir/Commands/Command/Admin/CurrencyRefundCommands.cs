using Library;
using Server.DBModels;
using Server.Envir.Commands.Command;
using Server.Envir.Commands.Command.Admin;
using Server.Envir.Commands.Exceptions;
using Server.Models;

namespace Server.Envir.Commands.Admin
{
    // P2-5: the fork's currency commands that upstream does not have (GIVEGAMEGOLD and TAKEGAMEGOLD it has).

    /// <summary>Reverses a payment: takes the game gold back, and the referrer's tenth share of hunt gold with it.</summary>
    class RemoveGameGold : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "REMOVEGAMEGOLD";
        public override int PARAMS_LENGTH => 3;

        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH) ThrowNewInvalidParametersException();
            CharacterInfo character = SEnvir.GetCharacter(vals[1]) ?? throw new UserCommandException(string.Format("Could not find player: {0}", vals[1]));
            if (!int.TryParse(vals[2], out int count) || count <= 0) throw ThrowNewInvalidParametersException();

            character.Account.GameGold.Amount -= count;
            character.Account.Connection?.ReceiveChat(string.Format(character.Account.Connection.Language.PaymentFailed, count), MessageType.System);
            character.Player?.GameGoldChanged();

            AccountInfo referral = character.Account.Referral;
            if (referral != null)
            {
                referral.HuntGold.Amount -= count / 10;
                if (referral.Connection != null)
                {
                    referral.Connection.ReceiveChat(string.Format(referral.Connection.Language.ReferralPaymentFailed, count / 10), MessageType.System, null, 0);
                    if (referral.Connection.Stage == GameStage.Game) referral.Connection.Player.HuntGoldChanged();
                }
            }
            player.Connection.ReceiveChat(string.Format("[REMOVE GAME GOLD] {0} Amount: {1}", character.CharacterName, count), MessageType.System);
        }
    }

    /// <summary>Gives game gold back as a refund (no referral share, unlike GIVEGAMEGOLD).</summary>
    class RefundGameGold : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "REFUNDGAMEGOLD";
        public override int PARAMS_LENGTH => 3;

        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH) ThrowNewInvalidParametersException();
            CharacterInfo character = SEnvir.GetCharacter(vals[1]) ?? throw new UserCommandException(string.Format("Could not find player: {0}", vals[1]));
            if (!int.TryParse(vals[2], out int count) || count <= 0) throw ThrowNewInvalidParametersException();

            character.Account.GameGold.Amount += count;
            character.Account.Connection?.ReceiveChat(string.Format(character.Account.Connection.Language.GameGoldRefund, count), MessageType.System);
            character.Player?.GameGoldChanged();
            player.Connection.ReceiveChat(string.Format("[REFUND GAME GOLD] {0} Amount: {1}", character.CharacterName, count), MessageType.System);
        }
    }

    /// <summary>Gives hunt gold back as a refund.</summary>
    class RefundHuntGold : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "REFUNDHUNTGOLD";
        public override int PARAMS_LENGTH => 3;

        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH) ThrowNewInvalidParametersException();
            CharacterInfo character = SEnvir.GetCharacter(vals[1]) ?? throw new UserCommandException(string.Format("Could not find player: {0}", vals[1]));
            if (!int.TryParse(vals[2], out int count) || count <= 0) throw ThrowNewInvalidParametersException();

            character.Account.HuntGold.Amount += count;
            character.Account.Connection?.ReceiveChat(string.Format(character.Account.Connection.Language.HuntGoldRefund, count), MessageType.System);
            character.Player?.HuntGoldChanged();
            player.Connection.ReceiveChat(string.Format("[REFUND HUNT GOLD] {0} Amount: {1}", character.CharacterName, count), MessageType.System);
        }
    }
}
