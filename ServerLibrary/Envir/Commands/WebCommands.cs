using Server.Envir.Commands.Command;
using Server.Envir.Commands.Handler;
using Server.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Server.Envir.Commands
{
    /// <summary>
    /// P5-13 item 7: run a game command (@MAKE, @MOVE, ...) from the web admin. A command acts as an online character
    /// (it is the "you" of the command: where @MAKE puts the item, who @MOVE moves), with the web admin's level instead
    /// of the character's own. Its replies are collected and returned, not sent to that character's chat.
    /// </summary>
    public static class WebCommands
    {
        public sealed record Info(string Name, string Kind, GMLevel Level, int Parameters, IReadOnlyList<string> Aliases, bool NoCharacter);

        /// <summary>P9-5: admin commands that use the character who types them for nothing but their name and the reply.</summary>
        private static readonly HashSet<string> NoCharacter = new(StringComparer.OrdinalIgnoreCase)
        {
            "BAN", "CHATBAN", "GLOBALBAN", "KICK", "CLEARIPBLOCKS", "STARTCONQUEST", "ENDCONQUEST", "GCOLLECT",
            "GIVEGAMEGOLD", "TAKEGAMEGOLD", "REMOVEGAMEGOLD", "REFUNDGAMEGOLD", "REFUNDHUNTGOLD", "GIVEHORSE", "REMOVECAPTION",
            "在线统计", "在线角色", "角色信息", "账号信息", "命令列表", "保存数据库", "仅限管理员登录", "大BOSS暴击", "屏蔽掉落", "批量屏蔽掉落",
            "强行邀请入会", "强行驱逐离会", "设备黑名单", "解除设备", "结束怪物攻城", "恢复误删",
        };

        /// <summary>Whether this line's command can run without choosing a character.</summary>
        public static bool RunsAlone(string line)
        {
            string name = (line ?? "").Trim().TrimStart('@').Split(' ', 2)[0];
            return name.Length > 0 && NoCharacter.Contains(CommandAliases.Resolve(name));
        }

        private static PlayerObject _standIn;

        /// <summary>
        /// Someone to be the "you" of a command that needs no character: only a name, an account to compare levels by and a
        /// connection whose replies are collected. Made without constructors, so it is in no list, on no map and never saved.
        /// </summary>
        private static PlayerObject StandIn()
        {
            if (_standIn != null) return _standIn;
            static T Bare<T>() => (T)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(T));
            static void Set(object ob, string field, object value) =>
                ob.GetType().GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(ob, value);
            var account = Bare<Server.DBModels.AccountInfo>();
            Set(account, "_EMailAddress", "web admin");
            var character = Bare<Server.DBModels.CharacterInfo>();
            Set(character, "_CharacterName", "网页后台");
            Set(character, "_Account", account);
            var connection = Bare<SConnection>();
            connection.Observers = new List<SConnection>();
            var player = Bare<PlayerObject>();
            player.Character = character;
            player.Connection = connection;
            return _standIn = player;
        }

        /// <summary>Runs a command that needs no character (<see cref="RunsAlone"/>).</summary>
        public static List<string> RunAlone(string line, GMLevel level)
        {
            if (!RunsAlone(line)) throw new ArgumentException("The command needs a character.");
            return Run(StandIn(), line, level);
        }

        /// <summary>Runs one command line (with or without the leading @) on the game thread; returns what it said.</summary>
        public static List<string> Run(PlayerObject player, string line, GMLevel level)
        {
            if (player?.Connection == null) throw new ArgumentException("The character is not online.");
            string text = (line ?? "").Trim();
            if (text.StartsWith("@")) text = text.Substring(1);
            string[] parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) throw new ArgumentException("No command.");

            var said = new List<string>();
            var account = player.Character.Account;
            CommandLevels.OverrideAccount = account;
            CommandLevels.OverrideLevel = level;
            SConnection.CaptureConnection = player.Connection;
            SConnection.CapturedChat = said;
            try
            {
                SEnvir.CommandHandler.Handle(player, parts);
            }
            finally
            {
                CommandLevels.OverrideAccount = null;
                SConnection.CaptureConnection = null;
                SConnection.CapturedChat = null;
            }
            return said;
        }

        /// <summary>The commands there are, with the level each needs and its other names.</summary>
        public static List<Info> List()
        {
            var list = new List<Info>();
            if (SEnvir.CommandHandler is not ErrorHandlingCommandHandler handler) return list;
            foreach (IValidatingCommandHandler h in handler.Handlers)
            {
                var commands = h.GetType().GetField("Commands")?.GetValue(h) as IEnumerable<ICommand>;
                if (commands == null) continue;
                bool admin = h is AdminCommandHandler;
                foreach (ICommand c in commands.OrderBy(c => c.VALUE, StringComparer.Ordinal))
                {
                    var aliases = CommandAliases.Map.Where(p => string.Equals(p.Value, c.VALUE, StringComparison.OrdinalIgnoreCase)).Select(p => p.Key).ToList();
                    list.Add(new Info(c.VALUE, admin ? "admin" : "player", admin ? CommandLevels.Required(c.VALUE) : GMLevel.None,
                        (c as IParameterizedCommand)?.PARAMS_LENGTH ?? 0, aliases, admin && NoCharacter.Contains(c.VALUE)));
                }
            }
            return list;
        }
    }
}
