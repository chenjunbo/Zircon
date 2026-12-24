using System;
using System.Collections.Generic;
using System.ComponentModel;
using Server.DBModels;

namespace Server.Envir.Commands
{
    /// <summary>Decision 13: game master levels (the fork's 监督者 / 运营者 / 管理员 / 超级管理员).</summary>
    public enum GMLevel : byte
    {
        [Description("普通玩家")] None = 0,
        [Description("监督者")] Supervisor = 1,
        [Description("运营者")] Operator = 2,
        [Description("管理员")] Admin = 3,
        [Description("超级管理员")] SuperAdmin = 4,
    }

    /// <summary>
    /// Decision 13: which GM level each admin command needs, taken from the fork's checks (its 普通玩家 check means any GM,
    /// i.e. 监督者). Commands not listed, and the fork's commands that need 管理员, need <see cref="GMLevel.Admin"/>.
    /// Signing in with the master password counts as <see cref="GMLevel.SuperAdmin"/>.
    /// </summary>
    public static class CommandLevels
    {
        private static readonly Dictionary<string, GMLevel> Levels = new(StringComparer.OrdinalIgnoreCase)
        {
            // fork: any GM
            ["RECALL"] = GMLevel.Supervisor,
            ["GAMEMASTER"] = GMLevel.Supervisor,
            ["GOTO"] = GMLevel.Supervisor,
            ["MOVE"] = GMLevel.Supervisor,
            ["SETCOMPANIONSTAT"] = GMLevel.Supervisor,
            ["GLOBALBAN"] = GMLevel.Supervisor,
            ["在线统计"] = GMLevel.Supervisor,
            ["在线角色"] = GMLevel.Supervisor,
            ["禁止登录"] = GMLevel.Supervisor,
            ["恢复误删"] = GMLevel.Supervisor,
            ["找怪物"] = GMLevel.Supervisor,
            ["角色信息"] = GMLevel.Supervisor,
            ["命令列表"] = GMLevel.Supervisor,
            ["修改密码"] = GMLevel.Supervisor, // only accounts below the GM's own level, or their own
            // fork: 运营者
            ["清理怪物"] = GMLevel.Operator,
            ["开始怪物攻城"] = GMLevel.Operator, // P2-17 ②
            ["大BOSS暴击"] = GMLevel.Operator, // P2-17 ① (fork: 运营者)
            ["账号信息"] = GMLevel.Supervisor, // fork: any GM
            ["屏蔽掉落"] = GMLevel.Operator, // P2-17 ③ (fork 屏蔽物品掉落: GM and 运营者); 批量屏蔽掉落 stays 管理员 as in the fork
            ["怪物攻城"] = GMLevel.Operator,
            ["结束怪物攻城"] = GMLevel.Operator,
        };

        public static GMLevel Required(string command) => command != null && Levels.TryGetValue(command, out GMLevel level) ? level : GMLevel.Admin;

        /// <summary>The level an account plays with: the master password sign-in is the highest.</summary>
        public static GMLevel Of(AccountInfo account) =>
            account == null ? GMLevel.None : account == OverrideAccount ? OverrideLevel : account.TempAdmin ? GMLevel.SuperAdmin : account.GMLevel;

        // P5-13 item 7: while the web admin runs a command as a character, that account plays with the web admin's level.
        internal static AccountInfo OverrideAccount;
        internal static GMLevel OverrideLevel;

        /// <summary>
        /// How well an account is protected from other game masters: its GM level, and at least 管理员 for accounts with
        /// web admin rights (<see cref="AccountInfo.Admin"/>). A GM may only change accounts below their own level.
        /// </summary>
        public static GMLevel Rank(AccountInfo account)
        {
            GMLevel level = Of(account);
            return account != null && account.Admin && level < GMLevel.Admin ? GMLevel.Admin : level;
        }

        /// <summary>A level typed in a command: 0–4, the Chinese name, the English name, or true/false (管理员 / 普通玩家).</summary>
        public static bool TryParse(string text, out GMLevel level)
        {
            level = GMLevel.None;
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = text.Trim();
            if (bool.TryParse(text, out bool admin)) { level = admin ? GMLevel.Admin : GMLevel.None; return true; }
            if (int.TryParse(text, out int n)) { if (n < 0 || n > (int)GMLevel.SuperAdmin) return false; level = (GMLevel)n; return true; }
            foreach (GMLevel l in Enum.GetValues<GMLevel>())
                if (Name(l) == text || string.Equals(l.ToString(), text, StringComparison.OrdinalIgnoreCase)) { level = l; return true; }
            return false;
        }

        public static string Name(GMLevel level) => level switch
        {
            GMLevel.Supervisor => "监督者", GMLevel.Operator => "运营者", GMLevel.Admin => "管理员", GMLevel.SuperAdmin => "超级管理员", _ => "普通玩家",
        };
    }

    /// <summary>What the host (ServerCore) lends to commands.</summary>
    public static class CommandHooks
    {
        /// <summary>@修改配置: (setting, value, who) → message for the GM. Null when the host has no settings editor.</summary>
        public static Func<string, string, string, string> ConfigEditor;
    }
}
