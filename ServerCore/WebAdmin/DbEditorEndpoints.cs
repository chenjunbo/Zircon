using System;
using Library.SystemModels;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MirDB;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// Generic game content editor API over <see cref="DbEditor"/>: types, schema, rows (search, sort, filter by reference,
    /// paging), edit, create, insert after, delete, batch, save / discard. Edits stay in the editor until saved;
    /// saved changes reach the game when the world is next started.
    /// </summary>
    public static class DbEditorEndpoints
    {
        public record ValuesRequest(Dictionary<string, JsonElement> Values);
        public record CreateRequest(Dictionary<string, JsonElement> Values, int? After);
        public record BatchRow(int? Index, Dictionary<string, JsonElement> Values);
        public record BatchRequest(List<BatchRow> Rows);
        public record RowsRequest(List<int> Indexes);
        public record DeleteBatchRequest(List<int> Indexes, bool? Cascade);

        public const int MaxBatchRows = 500;

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/db").RequireAuthorization();
            g.MapGet("", () => Run(Types));
            g.MapGet("/status", () => Results.Ok(Status()));
            // (Delegate): a lambda taking only HttpContext and returning a Task would bind as a RequestDelegate and drop its result.
            g.MapPost("/save", (Delegate)((HttpContext c) => Run(s => Save(s, c))));
            g.MapPost("/discard", (HttpContext c) => { DbEditor.Discard(); SEnvir.Log($"[Web Admin] Editor changes discarded; by {GameThread.Who(c)}"); return Results.Ok(Status()); });
            g.MapGet("/{type}/schema", (string type) => WithType(type, (s, t) => Schema(t)));
            g.MapGet("/{type}/lookup", (string type, string q, string unusedBy, bool? all) => WithType(type, (s, t) => Lookup(s, t, q, unusedBy, all == true)));
            g.MapGet("/{type}", (string type, string q, string sort, bool? desc, string where, int? page, int? pageSize) =>
                WithType(type, (s, t) => List(s, t, q, sort, desc, where, page, pageSize)));
            g.MapGet("/{type}/{index:int}", (string type, int index) => WithType(type, (s, t) => Get(s, t, index)));
            g.MapPut("/{type}/{index:int}", (string type, int index, ValuesRequest body, HttpContext c) => WithType(type, (s, t) => Update(s, t, index, body, c)));
            g.MapPost("/{type}", (string type, CreateRequest body, HttpContext c) => WithType(type, (s, t) => Create(s, t, body, c)));
            g.MapPost("/{type}/batch", (string type, BatchRequest body, HttpContext c) => WithType(type, (s, t) => Batch(s, t, body, c)));
            g.MapPost("/{type}/rows", (string type, RowsRequest body) => WithType(type, (s, t) => // the ticked rows as they are now
            {
                var wanted = (body?.Indexes ?? new List<int>()).ToHashSet();
                var fields = DbEditor.Fields(t);
                return Results.Ok(DbEditor.Objects(s, t).Where(o => wanted.Contains(o.Index)).OrderBy(o => o.Index).Select(o => Row(o, fields)).ToList());
            }));
            g.MapPost("/{type}/delete-batch", (string type, DeleteBatchRequest body, HttpContext c) => WithType(type, (s, t) => DeleteBatch(s, t, body, c)));
            g.MapGet("/{type}/export", (string type, string indexes, HttpContext c) => WithType(type, (s, t) => Export(s, t, indexes, c)));
            g.MapPost("/{type}/import", async (string type, HttpContext c) =>
            {
                string json;
                try { json = await ReadBody(c.Request); }
                catch (InvalidDataException ex) { return GameThread.Invalid(ex.Message); }
                return await WithType(type, (s, t) => Import(s, t, json, c));
            });
            g.MapDelete("/{type}/{index:int}", (string type, int index, bool? cascade, HttpContext c) => WithType(type, (s, t) => Delete(s, t, index, cascade == true, c)));
        }

        private static Task<IResult> Run(Func<Session, IResult> work) => Task.Run(() => DbEditor.Run(work));

        private static Task<IResult> WithType(string name, Func<Session, Type, IResult> work)
        {
            if (!DbEditor.Types.TryGetValue(name ?? "", out Type type)) return Task.FromResult(GameThread.NotFound("Table"));
            return Run(s => work(s, type));
        }

        public static object Status() => new
        {
            loaded = DbEditor.Loaded, dirty = DbEditor.Dirty, loadedAt = DbEditor.LoadedUtc, savedAt = DbEditor.SavedUtc,
            worldStopped = ServerControl.State == EnvironmentState.Stopped,
        };

        private static IResult Types(Session s) => Results.Ok(new
        {
            status = Status(),
            types = DbEditor.Types.Values.OrderBy(t => t.Name).Select(t => new { name = t.Name, count = s.GetCollection(t).Count }).ToList(),
        });

        private static object FieldInfo(DbEditor.Field f) => new
        {
            name = f.Name, kind = f.Kind, refType = f.RefType?.Name, readOnly = f.ReadOnly,
            values = f.Property.PropertyType.IsEnum ? Enum.GetNames(f.Property.PropertyType) : null,
            enumType = f.Property.PropertyType.IsEnum ? f.Property.PropertyType.Name : null,
            // A [Flags] enum (RequiredClass): each name's number, so the page can show one checkbox per single flag and
            // read a combined value ("All", "Warrior, Wizard") back into them.
            flagValues = f.Kind == "flags" ? Enum.GetNames(f.Property.PropertyType)
                .ToDictionary(n => n, n => Convert.ToInt64(Enum.Parse(f.Property.PropertyType, n), System.Globalization.CultureInfo.InvariantCulture)) : null,
        };

        private static IResult Schema(Type t) => Results.Ok(new
        {
            name = t.Name,
            fields = DbEditor.Fields(t).Select(FieldInfo).ToList(),
            children = DbEditor.Children(t).Select(c => new { name = c.Name, type = c.Type.Name, via = c.Via }).ToList(),
        });

        private static Dictionary<string, object> Row(DBObject ob, List<DbEditor.Field> fields)
        {
            var values = new Dictionary<string, object>(fields.Count + 2) { ["index"] = ob.Index, ["label"] = DbEditor.Label(ob) };
            foreach (var f in fields) values[f.Name] = DbEditor.ToJson(f, f.Property.GetValue(ob));
            return values;
        }

        private static IResult Lookup(Session s, Type t, string q, string unusedBy = null, bool all = false)
        {
            string needle = q?.Trim();
            IEnumerable<DBObject> objects = DbEditor.Objects(s, t);
            // unusedBy=Type.Field: leave out rows that a row of that table already points at with that field
            // (the old MovementInfo window's "Hide Used Sources / Destinations").
            if (!string.IsNullOrEmpty(unusedBy))
            {
                string[] parts = unusedBy.Split('.');
                if (parts.Length != 2 || !DbEditor.Types.TryGetValue(parts[0], out Type owner))
                    return GameThread.Invalid("unusedBy must be Table.Field.");
                var field = DbEditor.Fields(owner).FirstOrDefault(f => f.Name == parts[1] && f.Property.PropertyType == t);
                if (field == null) return GameThread.Invalid($"{parts[0]}.{parts[1]} does not refer to {t.Name}.");
                var used = DbEditor.Objects(s, owner).Select(o => field.Property.GetValue(o)).OfType<DBObject>().ToHashSet();
                objects = objects.Where(o => !used.Contains(o));
            }
            if (!string.IsNullOrEmpty(needle))
                objects = objects.Where(o => DbEditor.Label(o).Contains(needle, StringComparison.OrdinalIgnoreCase) || o.Index.ToString() == needle || ChineseMatch(o, needle));
            return Results.Ok(objects.Select(o => new { index = o.Index, label = DbEditor.Label(o) }).Take(all ? int.MaxValue : 50).ToList()); // all: the page looks for the one with exactly this name
        }

        /// <summary>The Chinese name the pages show contains the term (P5-17: 物品、怪物、NPC、地图、区域、任务 found by their Chinese names).</summary>
        private static bool ChineseMatch(DBObject o, string term) => o switch
        {
            ItemInfo i => WebNames.Matches("item", i.ItemName, term),
            MonsterInfo m => WebNames.Matches("monster", m.MonsterName, term),
            NPCInfo n => WebNames.Matches("npc", n.NPCName, term),
            MapInfo m => WebNames.Matches("map", m.Description, term),
            MagicInfo m => WebNames.Matches("magic", m.Name, term),
            QuestInfo q => WebNames.Matches("quest", q.QuestName, term),
            MapRegion r => WebNames.Matches("region", r.Description, term) || WebNames.Matches("map", r.Map?.Description, term),
            _ => false,
        };

        private static IComparable SortKey(object v) => v switch
        {
            null => null,
            bool b => b ? 1 : 0,
            IComparable c => c,
            _ => v.GetType().GetProperty("label")?.GetValue(v) as string ?? v.ToString(),
        };

        private static IResult List(Session s, Type t, string q, string sort, bool? desc, string where, int? page, int? pageSize)
        {
            var fields = DbEditor.Fields(t);
            IEnumerable<DBObject> objects = DbEditor.Objects(s, t);

            // where=Field:index keeps rows whose reference field points at that row (child rows of a parent).
            if (!string.IsNullOrEmpty(where))
            {
                string[] parts = where.Split(':');
                var f = fields.FirstOrDefault(x => x.Kind == "ref" && string.Equals(x.Name, parts[0], StringComparison.OrdinalIgnoreCase));
                if (f == null || parts.Length != 2 || !int.TryParse(parts[1], out int refIndex)) return GameThread.Invalid("where must be <reference field>:<index>.");
                objects = objects.Where(o => f.Property.GetValue(o) is DBObject r && r.Index == refIndex);
            }

            var rows = objects.Select(o => Row(o, fields)).ToList();
            int total = DbEditor.Objects(s, t).Count();

            string needle = q?.Trim();
            if (!string.IsNullOrEmpty(needle))
                rows = rows.Where(r => r.Values.Any(v => v switch
                {
                    string str => str.Contains(needle, StringComparison.OrdinalIgnoreCase),
                    int i => i.ToString() == needle,
                    null => false,
                    _ => (v.GetType().GetProperty("label")?.GetValue(v) as string)?.Contains(needle, StringComparison.OrdinalIgnoreCase) == true,
                })).ToList();

            string key = sort != null && (sort == "index" || sort == "label" || fields.Any(f => f.Name == sort)) ? sort : "index";
            bool descending = desc ?? false;
            var comparer = Comparer<IComparable>.Create((a, b) => a == null ? (b == null ? 0 : -1) : b == null ? 1 : a.GetType() == b.GetType() ? a.CompareTo(b) : string.CompareOrdinal(a.ToString(), b.ToString()));
            rows = (descending ? rows.OrderByDescending(r => SortKey(r[key]), comparer) : rows.OrderBy(r => SortKey(r[key]), comparer))
                .ThenBy(r => (int)r["index"]).ToList();

            int size = Math.Clamp(pageSize ?? 100, 1, 500);
            int pages = Math.Max(1, (rows.Count + size - 1) / size);
            int pageNo = Math.Clamp(page ?? 1, 1, pages);
            return Results.Ok(new { total, matched = rows.Count, page = pageNo, pageSize = size, sort = key, desc = descending, items = rows.Skip((pageNo - 1) * size).Take(size).ToList() });
        }

        private static IResult Get(Session s, Type t, int index)
        {
            DBObject ob = DbEditor.Find(s, t, index);
            if (ob == null) return GameThread.NotFound($"{t.Name} #{index}");
            var children = DbEditor.Children(t).Select(c => new { name = c.Name, type = c.Type.Name, via = c.Via, count = ((System.Collections.ICollection)t.GetProperty(c.Name).GetValue(ob))?.Count ?? 0 }).ToList();
            return Results.Ok(new { row = Row(ob, DbEditor.Fields(t)), children });
        }

        /// <summary>Validates every value first; returns the errors, or null after applying them all.</summary>
        private static Dictionary<string, string> Apply(Session s, Type t, DBObject ob, Dictionary<string, JsonElement> values, bool applyNow)
        {
            var fields = DbEditor.Fields(t).ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
            var errors = new Dictionary<string, string>();
            var parsed = new List<(DbEditor.Field, object)>();
            foreach (var pair in values ?? new Dictionary<string, JsonElement>())
            {
                if (!fields.TryGetValue(pair.Key, out var f)) { errors[pair.Key] = "is not a field"; continue; }
                // A stored number the enum no longer names (Gold's effect 1) may be sent back as it is, e.g. pasted from a spreadsheet.
                if (ob != null && f.Kind == "enum" && pair.Value.ValueKind == JsonValueKind.Number && pair.Value.TryGetInt64(out long same) && same == Convert.ToInt64(f.Property.GetValue(ob))) continue;
                string error = DbEditor.Parse(s, f, pair.Value, out object value);
                if (error != null) errors[f.Name] = error;
                else parsed.Add((f, value));
            }
            if (errors.Count > 0) return errors;
            if (applyNow)
                foreach (var (f, value) in parsed) f.Property.SetValue(ob, value);
            return null;
        }

        private static IResult Invalid(Dictionary<string, string> errors) =>
            Results.Json(new { error = "invalid", message = string.Join("; ", errors.Select(e => $"{e.Key} {e.Value}")), fields = errors }, statusCode: StatusCodes.Status400BadRequest);

        private static IResult Update(Session s, Type t, int index, ValuesRequest body, HttpContext c)
        {
            if (body?.Values == null || body.Values.Count == 0) return GameThread.Invalid("No values given.");
            DBObject ob = DbEditor.Find(s, t, index);
            if (ob == null) return GameThread.NotFound($"{t.Name} #{index}");
            var errors = Apply(s, t, ob, body.Values, applyNow: false);
            if (errors != null) return Invalid(errors);
            Apply(s, t, ob, body.Values, applyNow: true);
            DbEditor.MarkDirty();
            SEnvir.Log($"[Web Admin] Edit {t.Name} #{index} ({DbEditor.Label(ob)}): {string.Join(", ", body.Values.Keys)}; by {GameThread.Who(c)}");
            return Results.Ok(new { row = Row(ob, DbEditor.Fields(t)), status = Status() });
        }

        private static IResult Create(Session s, Type t, CreateRequest body, HttpContext c)
        {
            // Validate against a throw-away parse first so a bad value creates nothing.
            var probe = Apply(s, t, null, body?.Values, applyNow: false);
            if (probe != null) return Invalid(probe);

            DBObject ob;
            if (body?.After is int after)
            {
                // Renumbers later rows and the user records pointing at them: world stopped, nothing else pending, saved at once.
                if (ServerControl.State != EnvironmentState.Stopped)
                    return GameThread.Error(StatusCodes.Status409Conflict, "not_stopped", "Stop the game world first: inserting renumbers rows that player data refers to.");
                if (DbEditor.Dirty)
                    return GameThread.Error(StatusCodes.Status409Conflict, "editor_unsaved", "Save or discard the pending changes first; an insert is saved at once.");
                if (DbEditor.Find(s, t, after) == null) return GameThread.NotFound($"{t.Name} #{after}");

                bool shifts = DbEditor.Objects(s, t).Any(o => o.Index > after);
                bool started = ServerControl.RunWhileStopped(() =>
                {
                    ob = DbEditor.InsertAfter(s, t, after);
                    Apply(s, t, ob, body.Values, applyNow: true);
                    if (shifts) DbEditor.ShiftUserReferences(t, after);
                    DbEditor.Save(s);
                });
                if (!started) return GameThread.Error(StatusCodes.Status409Conflict, "not_stopped", "The game world started; try again after stopping it.");
                ob = DbEditor.Find(s, t, after + 1);
                SEnvir.Log($"[Web Admin] Insert {t.Name} #{ob.Index} after #{after} (later rows renumbered, saved); by {GameThread.Who(c)}");
            }
            else
            {
                ob = DbEditor.Create(s, t);
                Apply(s, t, ob, body?.Values, applyNow: true);
                DbEditor.MarkDirty();
                SEnvir.Log($"[Web Admin] Create {t.Name} #{ob.Index} ({DbEditor.Label(ob)}); by {GameThread.Who(c)}");
            }
            return Results.Ok(new { row = Row(ob, DbEditor.Fields(t)), status = Status() });
        }

        private static IResult Batch(Session s, Type t, BatchRequest body, HttpContext c)
        {
            if (body?.Rows == null || body.Rows.Count == 0) return GameThread.Invalid("No rows given.");
            if (body.Rows.Count > MaxBatchRows) return GameThread.Invalid($"At most {MaxBatchRows} rows per batch.");

            // All rows are checked before any is applied.
            var errors = new Dictionary<string, string>();
            for (int i = 0; i < body.Rows.Count; i++)
            {
                BatchRow r = body.Rows[i];
                DBObject target = r.Index is int idx ? DbEditor.Find(s, t, idx) : null;
                if (r.Index != null && target == null) { errors[$"row {i + 1}"] = $"#{r.Index} does not exist"; continue; }
                var e = Apply(s, t, target, r.Values, applyNow: false);
                if (e != null) foreach (var pair in e) errors[$"row {i + 1} {pair.Key}"] = pair.Value;
            }
            if (errors.Count > 0) return Invalid(errors);

            int created = 0, updated = 0;
            foreach (BatchRow r in body.Rows)
            {
                DBObject target = r.Index is int idx ? DbEditor.Find(s, t, idx) : null;
                if (target == null) { target = DbEditor.Create(s, t); created++; } else updated++;
                Apply(s, t, target, r.Values, applyNow: true);
            }
            DbEditor.MarkDirty();
            SEnvir.Log($"[Web Admin] Batch {t.Name}: {updated} updated, {created} created; by {GameThread.Who(c)}");
            return Results.Ok(new { updated, created, status = Status() });
        }

        private static IResult Delete(Session s, Type t, int index, bool cascade, HttpContext c)
        {
            // Rows no player data points at (a quest's requirements, rewards, monster details) can go while the world runs.
            if (ServerControl.State != EnvironmentState.Stopped && !HotReload.LiveRemoveTypes.Contains(t))
                return GameThread.Error(StatusCodes.Status409Conflict, "not_stopped", "Stop the game world first: deleting is checked against player data.");
            DBObject ob = DbEditor.Find(s, t, index);
            if (ob == null) return GameThread.NotFound($"{t.Name} #{index}");

            var refs = DbEditor.References(s, ob);
            if (refs.Count > 0)
                return Results.Json(new { error = "referenced", message = "Still used by " + string.Join(", ", refs.Select(r => $"{r.Key} ×{r.Value}")) + ".", references = refs },
                    statusCode: StatusCodes.Status409Conflict);

            // MirDB deletes aggregate children (e.g. an item's drop rows) with their parent: say so and ask for confirmation.
            var children = DbEditor.AggregateChildren(ob);
            if (children.Count > 0 && !cascade)
                return Results.Json(new { error = "has_children", message = "Deleting also deletes " + string.Join(", ", children.Select(r => $"{r.Key} ×{r.Value}")) + ". Repeat with cascade=true to confirm.", children },
                    statusCode: StatusCodes.Status409Conflict);

            string label = DbEditor.Label(ob);
            ob.Delete();
            DbEditor.MarkDirty();
            string also = children.Count > 0 ? " with " + string.Join(", ", children.Select(r => $"{r.Key} ×{r.Value}")) : "";
            SEnvir.Log($"[Web Admin] Delete {t.Name} #{index} ({label}){also}; by {GameThread.Who(c)}");
            return Results.Ok(new { status = Status(), deleted = children });
        }

        /// <summary>P9-12: deletes several rows. Rows something else still uses stay and are named with their users; when rows have
        /// children nothing is deleted until the request is repeated with cascade.</summary>
        private static IResult DeleteBatch(Session s, Type t, DeleteBatchRequest body, HttpContext c)
        {
            if (body?.Indexes == null || body.Indexes.Count == 0) return GameThread.Invalid("No rows given.");
            if (body.Indexes.Count > MaxBatchRows) return GameThread.Invalid($"At most {MaxBatchRows} rows per batch.");
            if (ServerControl.State != EnvironmentState.Stopped && !HotReload.LiveRemoveTypes.Contains(t))
                return GameThread.Error(StatusCodes.Status409Conflict, "not_stopped", "Stop the game world first: deleting is checked against player data.");
            var wanted = body.Indexes.ToHashSet();
            var rows = DbEditor.Objects(s, t).Where(o => wanted.Contains(o.Index)).ToList();
            if (rows.Count == 0) return GameThread.NotFound(t.Name);

            var used = DbEditor.UsedRows(s, t, rows);
            var free = rows.Where(o => !used.ContainsKey(o)).ToList();
            var children = new Dictionary<string, int>();
            foreach (DBObject ob in free)
                foreach (var pair in DbEditor.AggregateChildren(ob)) children[pair.Key] = children.GetValueOrDefault(pair.Key) + pair.Value;
            if (children.Count > 0 && body.Cascade != true)
                return Results.Json(new { error = "has_children", message = "Deleting also deletes " + string.Join(", ", children.Select(r => $"{r.Key} ×{r.Value}")) + ". Repeat with cascade=true to confirm.", children },
                    statusCode: StatusCodes.Status409Conflict);

            var deleted = free.Select(o => o.Index).ToList();
            foreach (DBObject ob in free) ob.Delete();
            if (deleted.Count > 0)
            {
                DbEditor.MarkDirty();
                SEnvir.Log($"[Web Admin] Delete {deleted.Count} {t.Name}: #{string.Join(", #", deleted)}{(children.Count > 0 ? " with " + string.Join(", ", children.Select(r => $"{r.Key} ×{r.Value}")) : "")}; by {GameThread.Who(c)}");
            }
            return Results.Ok(new { deleted, used = used.Select(p => new { index = p.Key.Index, label = DbEditor.Label(p.Key), references = p.Value }).ToList(), status = Status() });
        }

        public const int MaxImportBytes = 64 * 1024 * 1024;

        private static async Task<string> ReadBody(HttpRequest request)
        {
            if (request.ContentLength > MaxImportBytes) throw new InvalidDataException($"The file is larger than {MaxImportBytes / 1024 / 1024} MB.");
            using var reader = new StreamReader(request.Body, System.Text.Encoding.UTF8);
            var buffer = new char[81920];
            var text = new System.Text.StringBuilder();
            int n;
            while ((n = await reader.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                text.Append(buffer, 0, n);
                if (text.Length > MaxImportBytes) throw new InvalidDataException($"The file is larger than {MaxImportBytes / 1024 / 1024} MB.");
            }
            return text.ToString();
        }

        private static IResult Export(Session s, Type t, string indexes, HttpContext c)
        {
            HashSet<int> wanted = null;
            if (!string.IsNullOrWhiteSpace(indexes))
            {
                wanted = new HashSet<int>();
                foreach (string part in indexes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    if (int.TryParse(part, out int i)) wanted.Add(i);
                    else return GameThread.Invalid("indexes must be a comma separated list of row numbers.");
            }
            string json = DbEditor.ExportJson(s, t, wanted);
            int rows = wanted == null ? s.GetCollection(t).Count : DbEditor.Objects(s, t).Count(o => wanted.Contains(o.Index));
            string file = $"{t.Name} - {rows} - {DateTime.UtcNow:yyyy-MM-dd HH-mm-ss}.json";
            SEnvir.Log($"[Web Admin] Export {t.Name}: {rows} rows; by {GameThread.Who(c)}");
            return Results.File(System.Text.Encoding.UTF8.GetBytes(json), "application/json", file);
        }

        private static IResult Import(Session s, Type t, string json, HttpContext c)
        {
            if (string.IsNullOrWhiteSpace(json)) return GameThread.Invalid("The file is empty.");
            // An import can fail half way; with nothing else pending the editor can simply be reloaded from System.db then.
            if (DbEditor.Dirty)
                return GameThread.Error(StatusCodes.Status409Conflict, "editor_unsaved", "Save or discard the pending changes first; a failed import discards the editor's changes.");
            try
            {
                var r = DbEditor.ImportJson(s, t, json);
                if (r.Rows > 0) DbEditor.MarkDirty();
                SEnvir.Log($"[Web Admin] Import {t.Name}: {r.Rows} rows ({r.Created} new), {r.Resolved} references resolved later, {r.Pending} missing; by {GameThread.Who(c)}");
                return Results.Ok(new { rows = r.Rows, created = r.Created, resolved = r.Resolved, pending = r.Pending, status = Status() });
            }
            catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or InvalidOperationException or NotSupportedException or InvalidCastException)
            {
                DbEditor.DropLoadedSession();
                SEnvir.Log($"[Web Admin] Import {t.Name} failed: {ex.Message}; by {GameThread.Who(c)}");
                return GameThread.Error(StatusCodes.Status400BadRequest, "import_failed", ex.Message);
            }
        }

        private static IResult Save(Session s, HttpContext c)
        {
            if (!DbEditor.Dirty) return GameThread.Error(StatusCodes.Status409Conflict, "no_change", "There are no unsaved changes.");
            return Results.Ok(SaveAndApply(s, c));
        }

        /// <summary>Saves the editor's changes to System.db and applies them to the running world (the editor lock is held).</summary>
        internal static object SaveAndApply(Session s, HttpContext c)
        {
            DbEditor.Save(s);

            // P1-24: copy the saved values onto the running world (on the game thread; this thread holds the editor lock).
            HotReload.Report hot = new HotReload.Report { WorldRunning = false };
            if (ServerControl.State == EnvironmentState.Running)
            {
                try
                {
                    var task = MainThreadDispatcher.InvokeAsync(() => HotReload.Apply(s));
                    hot = task.Wait(TimeSpan.FromSeconds(30)) ? task.Result : new HotReload.Report { WorldRunning = true, Errors = { "The game loop did not answer in time." } };
                }
                catch (Exception ex) when (ex is AggregateException || ex is InvalidOperationException)
                {
                    hot = new HotReload.Report { WorldRunning = true };
                    hot.Errors.Add((ex as AggregateException)?.InnerException?.Message ?? ex.Message);
                }
            }
            SEnvir.Log($"[Web Admin] Game data saved to System.db (version {s.SystemDatabaseVersion}); {hot.Summary}; by {GameThread.Who(c)}");
            foreach (string e in hot.Errors) SEnvir.Log($"[Web Admin] Hot apply error: {e}");
            ClientDataEndpoints.Announce(); // P1-23: online clients fetch the changed tables
            return new
            {
                status = Status(), version = s.SystemDatabaseVersion,
                hot = new { worldRunning = hot.WorldRunning, rows = hot.Rows, fields = hot.Fields, inserted = hot.Inserted, removed = hot.Removed, playersRefreshed = hot.PlayersRefreshed, regions = hot.Regions, spawnsAdded = hot.SpawnsAdded, mapsRemarked = hot.MapsRemarked, npcsRespawned = hot.NPCsRespawned, heldBack = hot.HeldBack, safeZoneMaps = hot.SafeZoneMaps, playersSafeZoneChanged = hot.PlayersSafeZoneChanged, applied = hot.Applied, restart = hot.Restart, errors = hot.Errors },
            };
        }
    }
}
