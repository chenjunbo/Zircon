using Library;
using Server.DBModels;
using Server.Envir.Commands.Exceptions;
using Server.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using G = Library.Network.GeneralPackets;

// P2-8: admin commands from the fork (GM命令使用指南.md) that fit upstream's single admin level (TempAdmin: logged in
// in game with the master password). Names and behaviour follow the fork; see docs/GM_COMMANDS_zh.md.
namespace Server.Envir.Commands.Command.Admin
{
    static class Say
    {
        public static void To(PlayerObject player, string text) => player.Connection.ReceiveChat(text, MessageType.System);

        /// <summary>Lines of names, so one chat message stays readable.</summary>
        public static void List(PlayerObject player, string title, IEnumerable<string> names)
        {
            var all = names.ToList();
            To(player, $"{title}（{all.Count}）");
            for (int i = 0; i < all.Count; i += 15) To(player, string.Join("、", all.Skip(i).Take(15)));
        }

        public static AccountInfo Account(string email) =>
            SEnvir.AccountInfoList.Binding.FirstOrDefault(a => string.Equals(a.EMailAddress, email, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>@在线统计 — players, observers, connections and distinct IP addresses online.</summary>
    class OnlineStats : AbstractCommand<IAdminCommand>
    {
        public override string VALUE => "在线统计";
        public override void Action(PlayerObject player)
        {
            int observers = SEnvir.Connections.Count(c => c.Stage == GameStage.Observer);
            int ips = SEnvir.Connections.Select(c => c.IPAddress).Distinct().Count();
            Say.To(player, $"在线角色 {SEnvir.Players.Count}，观战 {observers}，连接 {SEnvir.Connections.Count}，不同 IP {ips}");
        }
    }

    /// <summary>@在线角色 — names of the characters online.</summary>
    class OnlineCharacters : AbstractCommand<IAdminCommand>
    {
        public override string VALUE => "在线角色";
        public override void Action(PlayerObject player) =>
            Say.List(player, "在线角色", SEnvir.Players.Select(p => $"{p.Name}({p.Level})").OrderBy(n => n, StringComparer.Ordinal));
    }

    /// <summary>@找怪物 名字 — teleports next to a live monster of that name the admin cannot see now.</summary>
    class FindMonster : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "找怪物";
        public override int PARAMS_LENGTH => 2;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH) ThrowNewInvalidParametersException();
            string name = string.Join(" ", vals.Skip(1));

            var candidates = SEnvir.Objects.OfType<MonsterObject>()
                .Where(m => !m.Dead && m.CurrentMap != null && m.PetOwner == null && m.MonsterInfo != null
                            && string.Equals(m.MonsterInfo.MonsterName, name, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (candidates.Count == 0) throw new UserCommandException($"没有找到活着的怪物：{name}");

            // Not one already in view: another map, or out of view range.
            MonsterObject target = candidates.FirstOrDefault(m => m.CurrentMap != player.CurrentMap || !Functions.InRange(m.CurrentLocation, player.CurrentLocation, Config.MaxViewRange))
                ?? throw new UserCommandException($"{name} 都在你的视野里（{candidates.Count} 只）");

            var cell = target.CurrentMap.GetCells(target.CurrentLocation, 1, 3).FirstOrDefault(c => !c.IsBlocking(player, false));
            if (cell == null || !player.Teleport(target.CurrentMap, cell.Location))
                throw new UserCommandException($"无法传送到 {name} 旁边（{target.CurrentMap.Info.Description} {target.CurrentLocation.X},{target.CurrentLocation.Y}）");

            Say.To(player, $"已传送到 {name} 旁边：{target.CurrentMap.Info.Description} {target.CurrentLocation.X},{target.CurrentLocation.Y}（共 {candidates.Count} 只）");
        }
    }

    /// <summary>@角色信息 角色名 — a summary of a character, online or not.</summary>
    class CharacterSummary : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "角色信息";
        public override int PARAMS_LENGTH => 2;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH) ThrowNewInvalidParametersException();
            CharacterInfo character = SEnvir.GetCharacter(vals[vals.Length - 1])
                ?? throw new UserCommandException($"没有这个角色：{vals[vals.Length - 1]}");

            PlayerObject online = character.Player;
            string where = online != null
                ? $"{online.CurrentMap.Info.Description} {online.CurrentLocation.X},{online.CurrentLocation.Y}"
                : $"{character.CurrentMap?.Description ?? "?"} {character.CurrentLocation.X},{character.CurrentLocation.Y}";
            Say.To(player, $"{character.CharacterName}：{character.Level} 级 {character.Class} {character.Gender}，转生 {character.Rebirth}，" +
                           $"{(character.Deleted ? "已删除，" : "")}{(online != null ? "在线" : "离线")}，位置 {where}");
            Say.To(player, $"账号 {character.Account.EMailAddress}，上次登录 {character.LastLogin:yyyy-MM-dd HH:mm}" +
                           $"{(character.Account.Banned && character.Account.BanExpiry > SEnvir.Now ? $"，封禁到 {character.Account.BanExpiry:yyyy-MM-dd HH:mm}" : "")}");
        }
    }

    /// <summary>@禁止登录 账号 秒数 — bans an account for that many seconds (0 lifts the ban) and disconnects it.</summary>
    class BanAccount : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "禁止登录";
        public override int PARAMS_LENGTH => 3;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH || !int.TryParse(vals[2], out int seconds) || seconds < 0) throw ThrowNewInvalidParametersException();
            AccountInfo account = Say.Account(vals[1]) ?? throw new UserCommandException($"没有这个账号：{vals[1]}");
            if (account == player.Character.Account) throw new UserCommandException("不能封禁自己的账号");
            if (account.Admin || account.TempAdmin) throw new UserCommandException("不能封禁管理员账号");

            if (seconds == 0)
            {
                account.Banned = false;
                account.BanExpiry = DateTime.MinValue;
                Say.To(player, $"已解除 {account.EMailAddress} 的登录封禁");
            }
            else
            {
                account.Banned = true;
                account.BanReason = $"{player.Name} 用命令封禁";
                account.BanExpiry = SEnvir.Now.AddSeconds(seconds);
                account.Connection?.SendDisconnect(new G.Disconnect { Reason = DisconnectReason.Banned });
                Say.To(player, $"已禁止 {account.EMailAddress} 登录 {seconds} 秒（到 {account.BanExpiry:yyyy-MM-dd HH:mm:ss}）");
            }
            SEnvir.Log($"[GM] {player.Name} @禁止登录 {account.EMailAddress} {seconds}");
        }
    }

    /// <summary>@清理怪物 — removes the monsters of the current map (not pets, companions or guards); spawns refill it.</summary>
    class ClearMonsters : AbstractCommand<IAdminCommand>
    {
        public override string VALUE => "清理怪物";
        public override void Action(PlayerObject player)
        {
            int count = 0, corpses = 0;
            foreach (MonsterObject monster in player.CurrentMap.Objects.OfType<MonsterObject>().ToList())
            {
                if (monster.PetOwner != null || monster is Models.Monsters.Companion or Models.Monsters.Guard or Models.Monsters.CastleGuard) continue;
                if (monster.Dead) corpses++; else count++;
                monster.Despawn();
            }
            Say.To(player, $"已清理当前地图 {count} 只怪物（另有 {corpses} 具尸体），刷怪点会自动补充");
        }
    }

    /// <summary>@保存数据库 — saves the game now instead of at the next save interval.</summary>
    class SaveDatabase : AbstractCommand<IAdminCommand>
    {
        public override string VALUE => "保存数据库";
        public override void Action(PlayerObject player)
        {
            if (!SEnvir.SaveNow()) throw new UserCommandException("正在保存中，请稍后再试");
            Say.To(player, "已开始保存数据库");
            SEnvir.Log($"[GM] {player.Name} @保存数据库");
        }
    }

    /// <summary>@仅限管理员登录 true/false — refuses (or allows again) logins other than admin logins. Not written to Server.ini.</summary>
    class AdminOnlyLogin : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "仅限管理员登录";
        public override int PARAMS_LENGTH => 2;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH || !bool.TryParse(vals[1], out bool only)) throw ThrowNewInvalidParametersException();
            Config.AllowLogin = !only;
            Say.To(player, only ? "现在只允许管理员登录（重启后恢复 Server.ini 的设置）" : "现在允许所有玩家登录");
            SEnvir.Log($"[GM] {player.Name} @仅限管理员登录 {only}");
        }
    }

    /// <summary>@转生等级 [角色名] 等级 — sets an online character's rebirth level.</summary>
    class RebirthLevel : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "转生等级";
        public override int PARAMS_LENGTH => 2;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH) ThrowNewInvalidParametersException();
            PlayerObject target = player;
            if (vals.Length >= 3)
                target = SEnvir.GetPlayerByCharacter(vals[1]) ?? throw new UserCommandException($"角色不在线：{vals[1]}");
            if (!int.TryParse(vals[vals.Length - 1], out int level) || level < 0 || level > 100) ThrowNewInvalidParametersException();

            target.Character.Rebirth = level;
            target.RefreshStats();
            Say.To(player, $"{target.Name} 的转生等级已设为 {level}");
            SEnvir.Log($"[GM] {player.Name} @转生等级 {target.Name} {level}");
        }
    }

    /// <summary>@恢复误删 角色名 — restores a deleted character when its name is free and its account has a free slot.</summary>
    class RestoreCharacter : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "恢复误删";
        public override int PARAMS_LENGTH => 2;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH) ThrowNewInvalidParametersException();
            var matches = SEnvir.CharacterInfoList.Binding.Where(c => string.Equals(c.CharacterName, vals[1], StringComparison.OrdinalIgnoreCase)).ToList();
            CharacterInfo character = matches.Where(c => c.Deleted).OrderByDescending(c => c.LastLogin).FirstOrDefault()
                ?? throw new UserCommandException($"没有已删除的角色：{vals[1]}");
            if (matches.Any(c => !c.Deleted)) throw new UserCommandException($"名字 {vals[1]} 已被其他角色使用");
            if (character.Account.Characters.Count(c => !c.Deleted) >= Globals.MaxCharacterCount)
                throw new UserCommandException($"账号 {character.Account.EMailAddress} 的角色已满（{Globals.MaxCharacterCount} 个）");

            character.Deleted = false;
            Say.To(player, $"已恢复角色 {character.CharacterName}（账号 {character.Account.EMailAddress}），重新进入选人界面后可见");
            SEnvir.Log($"[GM] {player.Name} @恢复误删 {character.CharacterName}");
        }
    }

    /// <summary>
    /// @身份 账号 级别 — sets an account's GM level (0–4, 普通玩家/监督者/运营者/管理员/超级管理员, or true/false).
    /// Only for accounts below the GM's own level, and only to a level below it; takes effect at once.
    /// </summary>
    class SetGMLevel : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "身份";
        public override int PARAMS_LENGTH => 3;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH) ThrowNewInvalidParametersException();
            AccountInfo account = Say.Account(vals[1]) ?? throw new UserCommandException($"没有这个账号：{vals[1]}");
            if (!CommandLevels.TryParse(vals[2], out GMLevel level))
                throw new UserCommandException($"级别不正确：{vals[2]}（可用 0–4、普通玩家、监督者、运营者、管理员、超级管理员）");
            GMLevel mine = CommandLevels.Of(player.Character.Account);
            if (account == player.Character.Account) throw new UserCommandException("不能修改自己的身份");
            if (CommandLevels.Rank(account) >= mine) throw new UserCommandException("只能修改级别比自己低的账号");
            if (level >= mine) throw new UserCommandException($"只能设置比自己低的级别（你是{CommandLevels.Name(mine)}）");

            account.GMLevel = level;
            Say.To(player, $"{account.EMailAddress} 的身份已设为 {CommandLevels.Name(level)}");
            account.Connection?.ReceiveChat($"你的身份已改为 [{CommandLevels.Name(level)}]", MessageType.System);
            SEnvir.Log($"[GM] {player.Name} @身份 {account.EMailAddress} {level}");
        }
    }

    /// <summary>
    /// @修改密码 账号 新密码 — sets the password of the GM's own account or of an account below their level. Another
    /// account that is online is disconnected. The chat log keeps the line without the password.
    /// </summary>
    class ChangePassword : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "修改密码";
        public override int PARAMS_LENGTH => 3;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length != PARAMS_LENGTH) throw new UserCommandException("用法：@修改密码 账号 新密码（密码不能有空格）");
            AccountInfo account = Say.Account(vals[1]) ?? throw new UserCommandException($"没有这个账号：{vals[1]}");
            bool self = account == player.Character.Account;
            if (!self && CommandLevels.Rank(account) >= CommandLevels.Of(player.Character.Account))
                throw new UserCommandException("只能修改自己或级别比自己低的账号的密码");
            if (!Globals.PasswordRegex.IsMatch(vals[2]))
                throw new UserCommandException($"密码要 {Globals.MinPasswordLength}–{Globals.MaxPasswordLength} 个字符，不能有空格");

            account.Password = SEnvir.CreateHash(vals[2]);
            account.WrongPasswordCount = 0;
            bool kicked = !self && account.Connection != null;
            if (kicked) account.Connection.SendDisconnect(new G.Disconnect { Reason = DisconnectReason.AnotherUserPassword });
            Say.To(player, $"{account.EMailAddress} 的密码已修改{(kicked ? "，这个账号已被断开" : "")}");
            SEnvir.Log($"[GM] {player.Name} @修改密码 {account.EMailAddress}{(kicked ? "; disconnected" : "")}");
        }

        /// <summary>The chat log line for this command, without the password.</summary>
        public static string Redact(string text)
        {
            string[] parts = text.Substring(1).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return text;
            string name = CommandAliases.Map.TryGetValue(parts[0], out string real) ? real : parts[0];
            if (name != "修改密码") return text;
            return parts.Length > 1 ? $"@{parts[0]} {parts[1]} ******" : text;
        }
    }

    /// <summary>
    /// @修改配置 名称 值 — changes one server setting with the checks of the web admin settings page and saves Server.ini.
    /// Secrets, encryption, network and web admin settings can only be changed in the web admin.
    /// </summary>
    class EditConfig : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "修改配置";
        public override int PARAMS_LENGTH => 3;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH) ThrowNewInvalidParametersException();
            var editor = CommandHooks.ConfigEditor;
            if (editor == null) throw new UserCommandException("这个服务端不能在游戏里修改配置");
            Say.To(player, editor(vals[1], string.Join(" ", vals.Skip(2)), $"{player.Name} ({player.Character.Account.EMailAddress})"));
        }
    }

    /// <summary>@命令列表 — the commands this player may use, with their other names.</summary>
    class CommandList : AbstractCommand<IAdminCommand>
    {
        public override string VALUE => "命令列表";
        public override void Action(PlayerObject player)
        {
            var aliases = CommandAliases.Map.GroupBy(p => p.Value).ToDictionary(g => g.Key, g => string.Join("/", g.Select(p => p.Key)));
            var names = new List<string>();
            var player_ = new PlayerCommandHandler();
            var admin = new AdminCommandHandler();
            foreach (var handler in new Handler.IValidatingCommandHandler[] { player_, admin })
            {
                if (!handler.IsAllowedByPlayer(player)) continue;
                foreach (ICommand command in handler == player_ ? player_.Commands : admin.Commands)
                {
                    if (!handler.MayUse(player, command.VALUE)) continue; // decision 13: only what this GM level may use
                    names.Add(aliases.TryGetValue(command.VALUE, out string other) ? $"{command.VALUE}({other})" : command.VALUE);
                }
            }
            Say.List(player, "可用命令", names.OrderBy(n => n, StringComparer.Ordinal));
        }
    }
}
