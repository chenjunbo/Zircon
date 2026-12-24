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
        public sealed record Info(string Name, string Kind, GMLevel Level, int Parameters, IReadOnlyList<string> Aliases);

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
                        (c as IParameterizedCommand)?.PARAMS_LENGTH ?? 0, aliases));
                }
            }
            return list;
        }
    }
}
