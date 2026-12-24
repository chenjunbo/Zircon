using Library;
using Library.SystemModels;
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

    /// <summary>@大BOSS暴击 [几率] — shows or sets the critical chance (%) of bosses from BigBossMinLevel up (P2-17 ①, fork).
    /// Applies to bosses as they spawn or refresh their stats; not saved to Server.ini (the web config page does that).</summary>
    class BigBossCritical : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "大BOSS暴击";
        public override int PARAMS_LENGTH => 2;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < 2)
            {
                Say.To(player, $"当前大BOSS暴击率：{Config.BigBossCriticalChance}%（{Config.BigBossMinLevel} 级以上的 BOSS）");
                return;
            }
            if (!int.TryParse(vals[1], out int value) || value < 0 || value > 100) throw new UserCommandException("用法：@大BOSS暴击 0-100");
            Config.BigBossCriticalChance = value;
            int refreshed = 0;
            foreach (MonsterObject boss in SEnvir.Objects.OfType<MonsterObject>().Where(m => !m.Dead && m.MonsterInfo.IsBoss && m.MonsterInfo.Level >= Config.BigBossMinLevel).ToList())
            {
                boss.RefreshStats();
                refreshed++;
            }
            Say.To(player, $"大BOSS暴击率改为 {value}%（已刷新 {refreshed} 个在场的 BOSS；重启后恢复 Server.ini 的设置）");
            SEnvir.Log($"[GM] {player.Name} @大BOSS暴击 {value}");
        }
    }

    /// <summary>@屏蔽掉落 物品名 true|false — monsters stop (or start again) dropping this item (P2-17 ③, fork). Saved with the database.</summary>
    class BlockDrop : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "屏蔽掉落";
        public override int PARAMS_LENGTH => 3;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH || !bool.TryParse(vals[^1], out bool block)) throw new UserCommandException("用法：@屏蔽掉落 物品名 true|false");
            string name = string.Join(" ", vals.Skip(1).Take(vals.Length - 2));
            ItemInfo item = SEnvir.GetItemInfo(name) ?? throw new UserCommandException($"找不到物品：{name}");
            if (item.BlockMonsterDrop == block)
            {
                Say.To(player, block ? $"{item.ItemName} 已经是不掉落了" : $"{item.ItemName} 已经是正常掉落了");
                return;
            }
            item.BlockMonsterDrop = block;
            SEnvir.NoteSystemEdit(item, nameof(ItemInfo.BlockMonsterDrop), block);
            Say.To(player, block ? $"怪物不再掉落 {item.ItemName}" : $"怪物恢复掉落 {item.ItemName}");
            SEnvir.Log($"[GM] {player.Name} @屏蔽掉落 {item.ItemName} {block}");
        }
    }

    /// <summary>@批量屏蔽掉落 物品名 — blocks the drop of this item and of every item after it in the item list (the fork's
    /// behaviour: the list is ordered as the database, so this cuts off the newer items).</summary>
    class BatchBlockDrop : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "批量屏蔽掉落";
        public override int PARAMS_LENGTH => 2;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH) throw new UserCommandException("用法：@批量屏蔽掉落 物品名（这个物品和它后面的所有物品都不再掉落）");
            string name = string.Join(" ", vals.Skip(1));
            int start = SEnvir.ItemInfoList.Binding.ToList().FindIndex(i => i.ItemName == name);
            if (start < 0) throw new UserCommandException($"找不到物品：{name}");
            int count = 0;
            foreach (ItemInfo item in SEnvir.ItemInfoList.Binding.Skip(start))
            {
                item.BlockMonsterDrop = true;
                SEnvir.NoteSystemEdit(item, nameof(ItemInfo.BlockMonsterDrop), true);
                count++;
            }
            Say.To(player, $"共屏蔽 {count} 种物品的掉落（从 {name} 起）");
            SEnvir.Log($"[GM] {player.Name} @批量屏蔽掉落 {name}: {count}");
        }
    }

    /// <summary>@强行邀请入会 账号或角色名 行会名 — puts the account in the guild (out of its old one first); it cannot leave
    /// by itself (P2-17 ⑥, fork).</summary>
    class ForceInviteGuild : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "强行邀请入会";
        public override int PARAMS_LENGTH => 3;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH) throw new UserCommandException("用法：@强行邀请入会 账号或角色名 行会名");
            CharacterInfo character = SEnvir.GetCharacter(vals[1]);
            AccountInfo account = Say.Account(vals[1]) ?? character?.Account ?? throw new UserCommandException($"找不到账号或角色：{vals[1]}");
            string guildName = string.Join(" ", vals.Skip(2));
            GuildInfo guild = SEnvir.GuildInfoList.Binding.FirstOrDefault(g => string.Equals(g.GuildName, guildName, StringComparison.OrdinalIgnoreCase))
                ?? throw new UserCommandException($"找不到行会：{guildName}");
            string error = GuildOps.ForceJoin(account, guild, character);
            if (error != null) throw new UserCommandException(error);
            Say.To(player, $"{vals[1]} 已加入行会 {guild.GuildName}（不能自己退出）");
            SEnvir.Log($"[GM] {player.Name} @强行邀请入会 {vals[1]} {guild.GuildName}");
        }
    }

    /// <summary>@强行驱逐离会 账号或角色名 — takes the account out of its guild (P2-17 ⑥, fork).</summary>
    class ForceLeaveGuild : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "强行驱逐离会";
        public override int PARAMS_LENGTH => 2;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH) throw new UserCommandException("用法：@强行驱逐离会 账号或角色名");
            AccountInfo account = Say.Account(vals[1]) ?? SEnvir.GetCharacter(vals[1])?.Account ?? throw new UserCommandException($"找不到账号或角色：{vals[1]}");
            GuildMemberInfo member = account.GuildMember ?? throw new UserCommandException("这个账号没有加入行会");
            string why = GuildOps.CannotRemove(member);
            if (why == "last_leader") throw new UserCommandException("这个账号是行会唯一的会长，先让别人当会长");
            if (why == "last_member") throw new UserCommandException("这个账号是行会唯一的成员，请解散行会");
            string name = member.Guild.GuildName;
            GuildOps.Remove(member, true);
            Say.To(player, $"{vals[1]} 已离开行会 {name}");
            SEnvir.Log($"[GM] {player.Name} @强行驱逐离会 {vals[1]} {name}");
        }
    }

    /// <summary>@设备黑名单 — the devices refused for wrong GM passwords (P2-17 ⑧).</summary>
    class BlockedDevices : AbstractCommand<IAdminCommand>
    {
        public override string VALUE => "设备黑名单";
        public override void Action(PlayerObject player) =>
            Say.List(player, "被封的设备", DeviceBlocks.Current().Select(e => $"{e.Key}（到 {e.UntilUtc.ToLocalTime():MM-dd HH:mm}，{e.Reason}）"));
    }

    /// <summary>@账号信息 账号 — the fork's account summary: registration, last login, ban, balances, online state.</summary>
    class AccountSummary : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "账号信息";
        public override int PARAMS_LENGTH => 2;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH) throw new UserCommandException("用法：@账号信息 账号");
            AccountInfo account = Say.Account(vals[1]) ?? throw new UserCommandException($"没有找到这个账号：{vals[1]}");
            Say.To(player, $"注册日期：{account.CreationDate}");
            Say.To(player, $"注册IP：{account.CreationIP}");
            Say.To(player, $"最后登录：{account.LastLogin} [{account.LastIP}] [{account.LastSum}]");
            if (account.Banned && account.BanExpiry > SEnvir.Now) Say.To(player, $"禁止登录：{account.BanReason} 解封：{account.BanExpiry}");
            foreach (UserCurrency c in account.Currencies.Where(c => c.Amount != 0))
                Say.To(player, $"{c.Info.Name}：{c.Amount:N0}");
            Say.To(player, $"在线状态：{(account.Connection?.Player == null ? "当前离线" : $"[{account.Connection.Player.Name}]在线")}");
        }
    }

    /// <summary>@解除设备 设备码 — lets a blocked device log in again (P2-17 ⑧).</summary>
    class UnblockDevice : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "解除设备";
        public override int PARAMS_LENGTH => 2;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH) throw new UserCommandException("用法：@解除设备 设备码（@设备黑名单 列出）");
            if (!DeviceBlocks.Remove(vals[1])) throw new UserCommandException($"黑名单里没有这个设备：{vals[1]}");
            Say.To(player, $"设备 {vals[1]} 可以登录了");
            SEnvir.Log($"[GM] {player.Name} @解除设备 {vals[1]}");
        }
    }

    /// <summary>P2-17 ② (fork 怪物攻城): one siege at a time, on the map where it was started.</summary>
    public static class MonsterSiege
    {
        public static Map SiegeMap;
        public static bool Running => SiegeMap != null;

        /// <summary>Ends the siege: siege monsters go, the map's guards come back, everyone is told. Returns how many monsters went.</summary>
        public static int End()
        {
            var list = SEnvir.Objects.OfType<MonsterObject>().Where(m => m.Siege && !m.Dead).ToList();
            foreach (MonsterObject mon in list) mon.Despawn();
            Map map = SiegeMap;
            SiegeMap = null;
            map?.CreateGuards();
            foreach (SConnection con in SEnvir.Connections)
                con.ReceiveChat($"在各位英雄的英勇奋战下，成功击退了魔物大军，守护了【{map?.Info.Description}】！", MessageType.System);
            return list.Count;
        }
    }

    /// <summary>@开始怪物攻城 (also @开启怪物攻城) — starts a monster siege on the GM's map: its guards leave and everyone is told.</summary>
    class BeginMonsterSiege : AbstractCommand<IAdminCommand>
    {
        public override string VALUE => "开始怪物攻城";
        public override void Action(PlayerObject player)
        {
            if (MonsterSiege.Running) throw new UserCommandException($"怪物攻城已经在【{MonsterSiege.SiegeMap.Info.Description}】开始了，先 @结束怪物攻城");
            MonsterSiege.SiegeMap = player.CurrentMap;
            int guards = player.CurrentMap.ClearGuards();
            foreach (SConnection con in SEnvir.Connections)
                con.ReceiveChat($"魔物大军兵临城下，勇士们速来【{player.CurrentMap.Info.Description}】集结，守护家园！", MessageType.System);
            Say.To(player, $"怪物攻城开始：撤下守卫 {guards} 个。用 @怪物攻城 怪物名 数量 [范围] 刷攻城怪");
            SEnvir.Log($"[GM] {player.Name} @开始怪物攻城 {player.CurrentMap.Info.Description}");
        }
    }

    /// <summary>@怪物攻城 怪物名 数量 [范围] — spawns siege monsters around the GM (bosses only while a siege runs).</summary>
    class MonsterSiegeSpawn : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "怪物攻城";
        public override int PARAMS_LENGTH => 3;
        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH) throw new UserCommandException("用法：@怪物攻城 怪物名 数量(1-500) [范围，默认 5]");
            MonsterInfo info = SEnvir.MonsterInfoList.Binding.FirstOrDefault(m => string.Equals(m.MonsterName, vals[1], StringComparison.OrdinalIgnoreCase))
                ?? SEnvir.GetMonsterInfo(vals[1]) ?? throw new UserCommandException($"找不到怪物：{vals[1]}");
            if (!MonsterSiege.Running && info.IsBoss) throw new UserCommandException("没有开始怪物攻城，不能刷首领（先 @开始怪物攻城）");
            if (!int.TryParse(vals[2], out int amount) || amount < 1 || amount > 500) throw new UserCommandException($"数量要在 1-500 之间：{vals[2]}");
            int range = vals.Length > 3 && int.TryParse(vals[3], out int r) && r > 0 ? Math.Min(r, 50) : 5;
            int made = 0;
            for (int i = 0; i < amount; i++)
            {
                MonsterObject mob = MonsterObject.GetMonster(info);
                mob.Siege = true;
                if (mob.Spawn(player.CurrentMap, player.CurrentMap.GetRandomLocation(player.CurrentLocation, range))) made++;
            }
            Say.To(player, $"刷出攻城怪 {info.MonsterName} × {made}");
            SEnvir.Log($"[GM] {player.Name} @怪物攻城 {info.MonsterName} {made}");
        }
    }

    /// <summary>@结束怪物攻城 — removes the siege monsters, puts the guards back and tells everyone.</summary>
    class EndMonsterSiege : AbstractCommand<IAdminCommand>
    {
        public override string VALUE => "结束怪物攻城";
        public override void Action(PlayerObject player)
        {
            if (!MonsterSiege.Running) throw new UserCommandException("怪物攻城还没有开始");
            int gone = MonsterSiege.End();
            Say.To(player, $"怪物攻城结束：清理攻城怪 {gone} 只，守卫已回来");
            SEnvir.Log($"[GM] {player.Name} @结束怪物攻城: {gone}");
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
