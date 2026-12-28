using Library;
using Server.Models;

namespace Server.Envir.Commands.Command.Player
{
    /// <summary>
    /// @挂机充值 &lt;hours&gt; (@BUYHUNTTIME): buys hunting time with game gold, Config.AutoHuntGoldPerHour a whole hour. Only when
    /// hunting time is limited and a price is set (both off by default).
    /// </summary>
    class BuyAutoHuntTime : AbstractParameterizedCommand<IPlayerCommand>
    {
        public override string VALUE => "BUYHUNTTIME";
        public override int PARAMS_LENGTH => 1;

        public const int MaxHours = 720;

        public override void Action(PlayerObject player, string[] vals)
        {
            if (!Config.AutoHuntTimeLimited || Config.AutoHuntGoldPerHour <= 0)
            {
                player.Connection.ReceiveChat("这个服务器不能用元宝购买挂机时间。", MessageType.System);
                return;
            }
            if (vals.Length < 2 || !int.TryParse(vals[1], out int hours) || hours < 1 || hours > MaxHours)
            {
                player.Connection.ReceiveChat($"用法：@挂机充值 小时数（1–{MaxHours}），每小时 {Config.AutoHuntGoldPerHour} 元宝。", MessageType.System);
                return;
            }
            long cost = (long)hours * Config.AutoHuntGoldPerHour;
            if (player.GameGold.Amount < cost)
            {
                player.Connection.ReceiveChat($"元宝不够：{hours} 小时要 {cost} 元宝，你有 {player.GameGold.Amount}。", MessageType.System);
                return;
            }
            AutoHuntTime.Apply(player.Character.Account, SEnvir.Now); // a reset that is due first, so the bought time is not reset away
            player.GameGold.Amount -= cost;
            player.GameGoldChanged();
            SEnvir.Log($"[Auto-hunt] {player.Name} bought {hours} h of hunting time for {cost} game gold.");
            player.AddAutoHuntTime(hours * 3600);
        }
    }
}
