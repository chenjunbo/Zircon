using System;
using System.Collections.Generic;
using System.Linq;
using Library.SystemModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// World, player and monster events (P5-11): definitions with their triggers and actions and the live progress
    /// (event logs: current value, trigger counts, whose progress); advance a world event (its actions run as when
    /// a trigger fires) and reset progress.
    /// </summary>
    public static class EventEndpoints
    {
        public record AdvanceRequest(int Amount, string Player);
        public record ResetRequest(string Kind, int Event, string Key);

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/events").RequireAuthorization();
            g.MapGet("", () => GameThread.Run(List));
            g.MapPost("/{kind}/{index:int}/advance", (string kind, int index, AdvanceRequest body, HttpContext c) => GameThread.Run(() => Advance(kind, index, body, c)));
            g.MapPost("/reset", (ResetRequest body, HttpContext c) => GameThread.Run(() => Reset(body, c)));
        }

        private static string Who(EventLog l) =>
            l.PlayerIndex == 0 ? null : SEnvir.CharacterInfoList.Binding.FirstOrDefault(c => c.Index == l.PlayerIndex)?.CharacterName;

        private static object Log(EventLog l) => new
        {
            key = l.Key,
            player = Who(l),
            instance = l.InstanceInfo?.Name,
            value = l.CurrentValue,
        };

        private static IResult List()
        {
            var world = SEnvir.Session.GetCollection<WorldEventInfo>().Binding.Select(e =>
            {
                EventLog log = SEnvir.EventLogs.FirstOrDefault(x => x.WorldEvent == e);
                return new
                {
                    index = e.Index, description = e.Description, maxValue = e.MaxValue, resetWhenMax = e.ResetWhenMax,
                    value = log?.CurrentValue ?? 0,
                    triggers = e.Triggers.Select(t => new { type = t.Type.ToString(), value = t.Value, maxTriggers = t.MaxTriggers, fired = log != null && log.WorldTriggerCount.TryGetValue(t, out int n) ? n : 0 }).ToList(),
                    actions = e.Actions.Select(a => new { type = a.Type.ToString(), at = a.TriggerValue }).ToList(),
                };
            }).ToList();
            var player = SEnvir.Session.GetCollection<PlayerEventInfo>().Binding.Select(e => new
            {
                index = e.Index, description = e.Description, tracking = e.TrackingType.ToString(), maxValue = e.MaxValue, resetWhenMax = e.ResetWhenMax,
                triggers = e.Triggers.Select(t => new { type = t.Type.ToString(), value = t.Value, maxTriggers = t.MaxTriggers }).ToList(),
                actions = e.Actions.Select(a => new { type = a.Type.ToString(), at = a.TriggerValue }).ToList(),
                logs = SEnvir.EventLogs.Where(x => x.PlayerEvent == e).Select(Log).ToList(),
            }).ToList();
            var monster = SEnvir.Session.GetCollection<MonsterEventInfo>().Binding.Select(e => new
            {
                index = e.Index, description = e.Description, tracking = e.TrackingType.ToString(), maxValue = e.MaxValue, resetWhenMax = e.ResetWhenMax,
                triggers = e.Triggers.Select(t => new { type = t.Type.ToString(), monster = t.Monster?.MonsterName, value = t.Value, maxTriggers = t.MaxTriggers }).ToList(),
                actions = e.Actions.Select(a => new { type = a.Type.ToString(), at = a.TriggerValue }).ToList(),
                logs = SEnvir.EventLogs.Where(x => x.MonsterEvent == e).Select(Log).ToList(),
            }).ToList();
            return Results.Ok(new { world, player, monster });
        }

        private static IResult Advance(string kind, int index, AdvanceRequest body, HttpContext context)
        {
            if (kind != "world" && kind != "player" && kind != "monster") return GameThread.Invalid("Kind must be world, player or monster.");
            if (body == null) return GameThread.Invalid("No request body.");
            string description; int max;
            WorldEventInfo we = null; PlayerEventInfo pe = null; MonsterEventInfo me = null;
            switch (kind)
            {
                case "world": we = SEnvir.Session.GetCollection<WorldEventInfo>().Binding.FirstOrDefault(x => x.Index == index); description = we?.Description; max = we?.MaxValue ?? 0; break;
                case "player": pe = SEnvir.Session.GetCollection<PlayerEventInfo>().Binding.FirstOrDefault(x => x.Index == index); description = pe?.Description; max = pe?.MaxValue ?? 0; break;
                default: me = SEnvir.Session.GetCollection<MonsterEventInfo>().Binding.FirstOrDefault(x => x.Index == index); description = me?.Description; max = me?.MaxValue ?? 0; break;
            }
            if (we == null && pe == null && me == null) return GameThread.NotFound("Event");
            // Forward only, like triggers: lowering and raising again would fire one-time actions (spawns, rewards) twice; reset to start over.
            if (body.Amount < 1 || body.Amount > Math.Max(1, max)) return GameThread.Invalid($"Amount must be a whole number from 1 to {Math.Max(1, max)}.");

            int before, after;
            string forWhom = "";
            if (we != null)
            {
                before = SEnvir.EventLogs.FirstOrDefault(x => x.WorldEvent == we)?.CurrentValue ?? 0;
                after = SEnvir.EventHandler.AdvanceWorldEvent(we, body.Amount);
            }
            else
            {
                // Player and monster events count per player, guild, group or instance: they run for an online player.
                if (string.IsNullOrWhiteSpace(body.Player)) return GameThread.Invalid("Player is required for player and monster events.");
                Server.Models.PlayerObject player = SEnvir.Players.FirstOrDefault(p => string.Equals(p.Name, body.Player.Trim(), StringComparison.OrdinalIgnoreCase));
                if (player == null) return GameThread.NotFound("Online player");
                forWhom = " for " + player.Name;
                (int Before, int After)? value = pe != null ? SEnvir.EventHandler.AdvancePlayerEvent(pe, player, body.Amount) : SEnvir.EventHandler.AdvanceMonsterEvent(me, player, body.Amount);
                if (value == null) return GameThread.Error(StatusCodes.Status409Conflict, "no_event_key", "The player has nothing this event counts by (no group, guild or instance).");
                (before, after) = value.Value;
            }
            SEnvir.Log($"[Web Admin] {kind} event '{description}'{forWhom}: {before} -> {after} ({body.Amount:+#;-#}); by {GameThread.Who(context)}");
            return Results.Ok(new { index, before, value = after });
        }

        private static IResult Reset(ResetRequest body, HttpContext context)
        {
            if (body == null) return GameThread.Invalid("No request body.");
            Func<EventLog, bool> match = body.Kind switch
            {
                "world" => l => l.WorldEvent != null && l.WorldEvent.Index == body.Event,
                "player" => l => l.PlayerEvent != null && l.PlayerEvent.Index == body.Event,
                "monster" => l => l.MonsterEvent != null && l.MonsterEvent.Index == body.Event,
                _ => null,
            };
            if (match == null) return GameThread.Invalid("Kind must be world, player or monster.");
            List<EventLog> logs = SEnvir.EventLogs.Where(match).Where(l => body.Key == null || l.Key == body.Key).ToList();
            foreach (EventLog l in logs) l.Reset();
            SEnvir.Log($"[Web Admin] Event progress reset: {body.Kind} #{body.Event}{(body.Key != null ? " key " + GameThread.OneLine(body.Key) : "")} ({logs.Count}); by {GameThread.Who(context)}");
            return Results.Ok(new { reset = logs.Count });
        }
    }
}
