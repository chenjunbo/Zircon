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
            // fork: 运营者
            ["清理怪物"] = GMLevel.Operator,
        };

        public static GMLevel Required(string command) => command != null && Levels.TryGetValue(command, out GMLevel level) ? level : GMLevel.Admin;

        /// <summary>The level an account plays with: the master password sign-in is the highest.</summary>
        public static GMLevel Of(AccountInfo account) =>
            account == null ? GMLevel.None : account.TempAdmin ? GMLevel.SuperAdmin : account.GMLevel;

        public static string Name(GMLevel level) => level switch
        {
            GMLevel.Supervisor => "监督者", GMLevel.Operator => "运营者", GMLevel.Admin => "管理员", GMLevel.SuperAdmin => "超级管理员", _ => "普通玩家",
        };
    }
}
