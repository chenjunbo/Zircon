using System;
using System.Collections.Generic;

namespace Server.Envir.Commands
{
    /// <summary>
    /// P2-8: other names for existing commands. The fork's names (@MAP, @GM, @FORCEWAR ...) and Chinese names map to
    /// the upstream command; the command itself, its parameters and its permission are unchanged.
    /// See docs/GM_COMMANDS_zh.md.
    /// </summary>
    public static class CommandAliases
    {
        public static readonly IReadOnlyDictionary<string, string> Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // the fork's English names
            ["MAP"] = "MOVE",
            ["GM"] = "GAMEMASTER",
            ["FORCEWAR"] = "STARTCONQUEST",
            ["FORCEENDWAR"] = "ENDCONQUEST",
            ["GCCOLLECT"] = "GCOLLECT",

            // admin commands
            ["地图"] = "MOVE",
            ["飞到"] = "GOTO",
            ["召唤"] = "RECALL",
            ["制造"] = "MAKE",
            ["等级"] = "LEVEL",
            ["学技能"] = "GIVESKILLS",
            ["技能等级"] = "LEVELSKILL",
            ["武器等级"] = "LEVELWEAPON",
            ["制作等级"] = "LEVELCRAFTING",
            ["加属性"] = "ADDSTAT",
            ["禁言"] = "CHATBAN",
            ["禁止喊话"] = "GLOBALBAN",
            ["踢人"] = "KICK",
            ["封号"] = "BAN",
            ["清理地图"] = "CLEARMAP",
            ["清空背包"] = "CLEARBAG",
            ["刷怪"] = "MONSTER",
            ["开启怪物攻城"] = "开始怪物攻城", // P2-17 ②, the fork's other name
            // more of the fork's names (audit 4)
            ["传送"] = "GOTO",
            ["制造物品"] = "MAKE", ["打造物品"] = "MAKE", ["制造道具"] = "MAKE",
            ["清除IP黑名单"] = "CLEARIPBLOCKS",
            ["清理内存"] = "GCOLLECT",
            ["重生等级"] = "转生等级",
            ["PLAYERONLINE"] = "在线角色", ["CHARACTERONLINE"] = "在线角色",
            ["ADMIN"] = "身份",
            ["GROUPRECALL"] = "RECALLGROUP", ["队伍召唤"] = "RECALLGROUP",
            ["允许加入行会"] = "ALLOWGUILD",
            ["退出行会"] = "LEAVEGUILD", ["退出公会"] = "LEAVEGUILD", ["离开公会"] = "LEAVEGUILD", ["离开帮会"] = "LEAVEGUILD", ["退出帮会"] = "LEAVEGUILD",
            ["宠物技能3"] = "ENABLELEVEL3", ["宠物技能5"] = "ENABLELEVEL5", ["宠物技能7"] = "ENABLELEVEL7", ["宠物技能10"] = "ENABLELEVEL10",
            ["宠物技能11"] = "ENABLELEVEL11", ["宠物技能13"] = "ENABLELEVEL13", ["宠物技能15"] = "ENABLELEVEL15",
            ["屏蔽物品掉落"] = "屏蔽掉落", // P2-17 ③, the fork's name
            ["GM状态"] = "GAMEMASTER",
            ["观察者"] = "OBSERVER",
            ["无敌"] = "SUPERMAN",
            ["占领城堡"] = "TAKECASTLE",
            ["开始攻城"] = "STARTCONQUEST",
            ["结束攻城"] = "ENDCONQUEST",
            ["给元宝"] = "GIVEGAMEGOLD",
            ["扣元宝"] = "TAKEGAMEGOLD",
            ["撤销充值"] = "REMOVEGAMEGOLD",
            ["退还元宝"] = "REFUNDGAMEGOLD",
            ["退还赏金"] = "REFUNDHUNTGOLD",
            ["给坐骑"] = "GIVEHORSE",
            ["创建行会"] = "CREATEGUILD",
            ["清除PK值"] = "REMOVEPKPOINTS",
            ["去掉称号"] = "REMOVECAPTION",
            ["伙伴等级"] = "SETCOMPANIONLEVEL",
            ["伙伴状态"] = "SETCOMPANIONSTAT",
            ["垃圾回收"] = "GCOLLECT",
            ["管理"] = "身份", // the fork's other name

            // player commands
            ["离开行会"] = "LEAVEGUILD",
            ["允许交易"] = "ALLOWTRADE",
            ["允许召唤"] = "ALLOWRECALL",
            ["允许入会"] = "ALLOWGUILD",
            ["组队召唤"] = "RECALLGROUP",
            ["掷骰子"] = "ROLL",
            ["挂机充值"] = "BUYHUNTTIME",
            ["屏蔽私聊"] = "BLOCKWHISPER",
            ["清空快捷栏"] = "CLEARBELT",
            ["属性提取"] = "EXTRACTORLOCK", // the fork's name
        };

        /// <summary>The command name to run for what the player typed.</summary>
        public static string Resolve(string typed) => typed != null && Map.TryGetValue(typed, out string name) ? name : typed;
    }
}
