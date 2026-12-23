using System;
using System.Collections.Generic;
using System.Linq;
using Library.SystemModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;
using Server.Models;

namespace Server.WebAdmin
{
    /// <summary>
    /// Instances (P5-10): every instance type with its running copies (maps, players, monsters, time left), who is
    /// recorded in each and the cooldowns; close a running copy (players are moved out exactly as when it expires)
    /// and clear cooldowns.
    /// </summary>
    public static class InstanceEndpoints
    {
        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/instances").RequireAuthorization();
            g.MapGet("", () => GameThread.Run(List));
            g.MapPost("/{index:int}/{sequence:int}/close", (int index, int sequence, HttpContext c) => GameThread.Run(() => Close(index, sequence, c)));
            g.MapPost("/{index:int}/cooldowns/clear", (int index, HttpContext c) => GameThread.Run(() => ClearCooldowns(index, c)));
        }

        private static DateTime? Utc(DateTime d) => d == DateTime.MinValue ? null : DateTime.SpecifyKind(d, DateTimeKind.Utc);

        private static IResult List()
        {
            var rows = new List<object>();
            foreach (InstanceInfo info in SEnvir.InstanceInfoList.Binding)
            {
                var copies = new List<object>();
                Dictionary<MapInfo, Map>[] loaded = SEnvir.GetInstance(info);
                if (loaded != null)
                    for (int seq = 0; seq < loaded.Length; seq++)
                    {
                        if (loaded[seq] == null) continue;
                        var maps = loaded[seq].Values.ToList();
                        DateTime expiry = maps.Select(m => m.InstanceExpiry).Where(d => d != DateTime.MinValue).DefaultIfEmpty(DateTime.MinValue).Min();
                        copies.Add(new
                        {
                            sequence = seq,
                            maps = maps.Select(m => new { name = m.Info.Description, fileName = m.Info.FileName, players = m.Players.Count, monsters = m.Objects.OfType<MonsterObject>().Count(x => x.PetOwner == null) }).ToList(),
                            players = maps.SelectMany(m => m.Players).Select(p => p.Name).ToList(),
                            recorded = (info.UserRecord ?? new()).Where(r => r.Value == seq).Select(r => r.Key).ToList(),
                            expires = Utc(expiry),
                            lastPlayer = Utc(maps.Select(m => m.LastPlayer).DefaultIfEmpty(DateTime.MinValue).Max()),
                        });
                    }
                rows.Add(new
                {
                    index = info.Index,
                    name = info.Name,
                    type = info.Type.ToString(),
                    maxInstances = info.MaxInstances,
                    minLevel = info.MinPlayerLevel, maxLevel = info.MaxPlayerLevel,
                    timeLimit = info.TimeLimitInMinutes,
                    cooldown = info.CooldownTimeInMinutes,
                    running = copies,
                    userCooldowns = (info.UserCooldown ?? new()).Where(c => c.Value > SEnvir.Now).Select(c => new { name = c.Key, until = Utc(c.Value) }).ToList(),
                    guildCooldowns = (info.GuildCooldown ?? new()).Where(c => c.Value > SEnvir.Now).Select(c => new { name = c.Key, until = Utc(c.Value) }).ToList(),
                });
            }
            return Results.Ok(new { instanceUnloadMinutes = Library.Globals.InstanceUnloadTimeInMinutes, items = rows });
        }

        private static IResult Close(int index, int sequence, HttpContext context)
        {
            InstanceInfo info = SEnvir.InstanceInfoList.Binding.FirstOrDefault(x => x.Index == index);
            if (info == null) return GameThread.NotFound("Instance");
            Dictionary<MapInfo, Map>[] loaded = SEnvir.GetInstance(info);
            if (loaded == null || sequence < 0 || sequence >= loaded.Length || loaded[sequence] == null) return GameThread.NotFound("Running instance");
            int players = loaded[sequence].Values.Sum(m => m.Players.Count);
            SEnvir.UnloadInstance(info, (byte)sequence);
            SEnvir.Log($"[Web Admin] Instance {info.Name} #{sequence} closed ({players} players moved out); by {GameThread.Who(context)}");
            return Results.Ok(new { closed = sequence, players });
        }

        private static IResult ClearCooldowns(int index, HttpContext context)
        {
            InstanceInfo info = SEnvir.InstanceInfoList.Binding.FirstOrDefault(x => x.Index == index);
            if (info == null) return GameThread.NotFound("Instance");
            int n = (info.UserCooldown?.Count ?? 0) + (info.GuildCooldown?.Count ?? 0);
            info.UserCooldown?.Clear();
            info.GuildCooldown?.Clear();
            SEnvir.Log($"[Web Admin] Instance {info.Name}: {n} cooldowns cleared; by {GameThread.Who(context)}");
            return Results.Ok(new { cleared = n });
        }
    }
}
