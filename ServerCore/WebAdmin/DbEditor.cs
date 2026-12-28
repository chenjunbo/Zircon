using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using Library.SystemModels;
using MirDB;
using Server.DBModels;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// Game content editor backing (replaces the old server *InfoView grids): its own System-mode MirDB session, like
    /// SMain.Session in the WinForms server. Saving writes System.db; the running world keeps its loaded copy, so changes
    /// take effect when the world is next started. All access goes through <see cref="Run{T}"/> (one caller at a time).
    /// </summary>
    public static class DbEditor
    {
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);
        private static Session _session;
        private static bool _dirty;

        public static readonly Assembly[] Assemblies = { typeof(ItemInfo).Assembly, typeof(AccountInfo).Assembly };

        public static DateTime? LoadedUtc { get; private set; }
        public static DateTime? SavedUtc { get; private set; }
        public static bool Dirty => _dirty;
        public static bool Loaded => _session != null;

        /// <summary>System (non-user) DBObject types, by name.</summary>
        public static readonly IReadOnlyDictionary<string, Type> Types = Assemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => t.IsSubclassOf(typeof(DBObject)) && !t.IsAbstract && t.GetCustomAttribute<UserObjectAttribute>() == null
                        && t != typeof(SystemDatabaseInfo)) // version stamp, maintained by Session.Save
            .ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);

        /// <summary>Runs work while no editor call (and so no save of System.db) is running, without loading the session.</summary>
        public static T Locked<T>(Func<T> work)
        {
            Gate.Wait();
            try { return work(); }
            finally { Gate.Release(); }
        }

        /// <summary>Runs work with the editor session loaded, one caller at a time.</summary>
        public static T Run<T>(Func<Session, T> work)
        {
            Gate.Wait();
            try
            {
                if (_session == null) Load();
                ApplyGameEdits(_session);
                return work(_session);
            }
            finally { Gate.Release(); }
        }

        private static void Load()
        {
            var session = new Session(SessionMode.System) { BackUpDelay = 60 };
            session.Initialize(Assemblies);
            _session = session;
            _dirty = false;
            LoadedUtc = DateTime.UtcNow;
        }

        public static void MarkDirty() => _dirty = true;

        // P2-17: a GM command changed a System.db value in the running game (SEnvir.NoteSystemEdit). The editor's own copy
        // gets the same value before its next use, or its next save would put the old value back. Queued, because the game
        // thread must not wait for the editor (a save waits for the game thread).
        private static readonly System.Collections.Concurrent.ConcurrentQueue<(Type Type, int Index, string Field, object Value)> GameEdits = new();
        public static void NoteGameEdit(DBObject ob, string field, object value) => GameEdits.Enqueue((ob.GetType(), ob.Index, field, value));

        private static void ApplyGameEdits(Session session)
        {
            while (GameEdits.TryDequeue(out var e))
            {
                DBObject copy = Find(session, e.Type, e.Index);
                System.Reflection.PropertyInfo property = e.Type.GetProperty(e.Field);
                if (copy == null || property == null || !property.CanWrite) continue;
                if (Equals(property.GetValue(copy), e.Value)) continue;
                property.SetValue(copy, e.Value);
                _dirty = true;
            }
        }

        public static void Save(Session session)
        {
            session.Save(true);
            _dirty = false;
            SavedUtc = DateTime.UtcNow;
        }

        /// <summary>Inside <see cref="Run{T}"/>: forget the session (e.g. after a failed import left it half-changed).</summary>
        public static void DropLoadedSession() { _session = null; _dirty = false; }

        // ---------- JSON export / import (was Server/Helpers/JsonExporter + JsonImporter) ----------

        /// <summary>Rows as JSON in the format the WinForms server exported (references by identity, child lists inline).</summary>
        public static string ExportJson(Session session, Type type, ICollection<int> indexes) =>
            (string)typeof(DbEditor).GetMethod(nameof(ExportJsonOf), BindingFlags.NonPublic | BindingFlags.Static).MakeGenericMethod(type).Invoke(null, new object[] { session, indexes });

        private static string ExportJsonOf<T>(Session session, ICollection<int> indexes) where T : DBObject, new()
        {
            T[] rows = session.GetCollection<T>().Binding.Where(o => indexes == null || indexes.Contains(o.Index)).ToArray();
            var options = new JsonSerializerOptions { Converters = { new DBObjectArrayConverter<T>(session) }, WriteIndented = true };
            return JsonSerializer.Serialize(rows, options);
        }

        public sealed record ImportResult(int Rows, int Created, int Resolved, int Pending);

        /// <summary>
        /// Imports rows: a row whose identity fields match an existing row updates it, others are added; child lists are replaced.
        /// Throws on bad input; the caller drops the session then (changes may be half-applied).
        /// </summary>
        public static ImportResult ImportJson(Session session, Type type, string json)
        {
            try
            {
                return (ImportResult)typeof(DbEditor).GetMethod(nameof(ImportJsonOf), BindingFlags.NonPublic | BindingFlags.Static).MakeGenericMethod(type).Invoke(null, new object[] { session, json });
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null) { throw ex.InnerException; }
        }

        private static ImportResult ImportJsonOf<T>(Session session, string json) where T : DBObject, new()
        {
            int before = session.GetCollection<T>().Count;
            ImportReferenceResolver.SetDeferredResolution(true);
            var options = new JsonSerializerOptions { Converters = { new DBObjectArrayConverter<T>(session) }, PropertyNameCaseInsensitive = true };
            T[] rows = JsonSerializer.Deserialize<T[]>(json, options) ?? throw new JsonException("The file holds no rows.");
            var (resolved, pending) = ImportReferenceResolver.ResolvePendingReferences(session);
            ImportReferenceResolver.SetDeferredResolution(true); // forget references that stayed missing (they point into this session)
            return new ImportResult(rows.Length, session.GetCollection<T>().Count - before, resolved, pending);
        }

        /// <summary>Drops the session (unsaved changes are lost); the next call reloads System.db.</summary>
        public static void Discard()
        {
            Gate.Wait();
            try { _session = null; _dirty = false; }
            finally { Gate.Release(); }
        }

        /// <summary>Drops the session unless it has unsaved changes (e.g. before the database files are rewritten).</summary>
        public static bool TryRelease()
        {
            Gate.Wait();
            try
            {
                if (_dirty) return false;
                _session = null;
                return true;
            }
            finally { Gate.Release(); }
        }

        // ---------- fields ----------

        public sealed class Field
        {
            public PropertyInfo Property;
            public string Name => Property.Name;
            public string Kind;            // bool, int, decimal, float, string, enum, flags, ref, datetime, timespan, color, point, size, other
            public Type RefType;
            public bool ReadOnly;
        }

        public sealed class Child
        {
            public string Name;
            public Type Type;
            public string Via;             // the child's property pointing back to the parent
        }

        private static readonly Dictionary<Type, List<Field>> FieldCache = new();
        private static readonly Dictionary<Type, List<Child>> ChildCache = new();

        private static readonly HashSet<Type> Integers = new() { typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(long) };

        /// <summary>Stored properties, chosen as MirDB's DBMapping does.</summary>
        public static List<Field> Fields(Type type)
        {
            lock (FieldCache)
            {
                if (FieldCache.TryGetValue(type, out var cached)) return cached;
                var list = new List<Field>();
                foreach (PropertyInfo p in type.GetProperties(BindingFlags.FlattenHierarchy | BindingFlags.Public | BindingFlags.Instance | BindingFlags.GetProperty | BindingFlags.SetProperty))
                {
                    if (p.GetCustomAttribute<IgnorePropertyAttribute>() != null || p.GetCustomAttribute<MigrationPropertyAttribute>() != null) continue;
                    if (p.Name == nameof(DBObject.Index) || p.Name == nameof(DBObject.IsTemporary)) continue;
                    if (!p.CanWrite || p.SetMethod == null || !p.SetMethod.IsPublic) continue;
                    Type t = p.PropertyType;
                    string kind =
                        t == typeof(bool) ? "bool" :
                        Integers.Contains(t) ? "int" :
                        t == typeof(decimal) || t == typeof(double) ? "decimal" :
                        t == typeof(float) ? "float" :
                        t == typeof(string) ? "string" :
                        t.IsEnum ? (t.GetCustomAttribute<FlagsAttribute>() != null ? "flags" : "enum") :
                        t.IsSubclassOf(typeof(DBObject)) ? "ref" :
                        t == typeof(DateTime) ? "datetime" :
                        t == typeof(TimeSpan) ? "timespan" :
                        t == typeof(Color) ? "color" :
                        t == typeof(Point) ? "point" :
                        t == typeof(Size) ? "size" :
                        t == typeof(byte[]) || t == typeof(int[]) || t == typeof(char) ? "other" : null;
                    if (kind == null) continue;
                    list.Add(new Field { Property = p, Kind = kind, RefType = kind == "ref" ? t : null, ReadOnly = kind == "other" });
                }
                return FieldCache[type] = list;
            }
        }

        /// <summary>DBBindingList properties: child rows that point back to this object.</summary>
        public static List<Child> Children(Type type)
        {
            lock (ChildCache)
            {
                if (ChildCache.TryGetValue(type, out var cached)) return cached;
                var list = new List<Child>();
                foreach (PropertyInfo p in type.GetProperties())
                {
                    if (!p.PropertyType.IsGenericType || p.PropertyType.GetGenericTypeDefinition() != typeof(DBBindingList<>)) continue;
                    Type childType = p.PropertyType.GetGenericArguments()[0];
                    string identity = p.GetCustomAttribute<AssociationAttribute>()?.Identity;
                    PropertyInfo back = childType.GetProperties().FirstOrDefault(cp => cp.PropertyType == type &&
                                           (identity == null || cp.GetCustomAttribute<AssociationAttribute>()?.Identity == identity))
                                       ?? childType.GetProperties().FirstOrDefault(cp => cp.PropertyType == type);
                    list.Add(new Child { Name = p.Name, Type = childType, Via = back?.Name });
                }
                return ChildCache[type] = list;
            }
        }

        // ---------- labels ----------

        private static readonly string[] LabelNames = { "ItemName", "MonsterName", "MagicName", "Description", "Name", "FileName", "Title", "Key" };

        public static string Label(DBObject ob) => Label(ob, 0);

        private static string Label(DBObject ob, int depth)
        {
            if (ob == null) return null;
            if (depth > 2) return "#" + ob.Index;
            Type t = ob.GetType();
            MethodInfo toString = t.GetMethod(nameof(ToString), Type.EmptyTypes);
            if (toString != null && toString.DeclaringType != typeof(object) && toString.DeclaringType != typeof(DBObject))
            {
                string s = ob.ToString();
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }
            foreach (string name in LabelNames)
                if (t.GetProperty(name)?.GetValue(ob) is string v && !string.IsNullOrWhiteSpace(v)) return v;

            // Child rows (stats, drops, ...) have no name: describe them by what they point at and their first enum.
            var parts = new List<string>();
            var fields = Fields(t);
            var parent = fields.FirstOrDefault(f => f.Kind == "ref" && f.Property.GetValue(ob) is DBObject);
            if (parent != null) parts.Add(Label((DBObject)parent.Property.GetValue(ob), depth + 1));
            var kind = fields.FirstOrDefault(f => f.Kind == "enum");
            if (kind != null) parts.Add(kind.Property.GetValue(ob)?.ToString());
            return parts.Count > 0 ? string.Join(" · ", parts) + " #" + ob.Index : "#" + ob.Index;
        }

        // ---------- values ----------

        public static object ToJson(Field f, object value)
        {
            switch (f.Kind)
            {
                case "ref": return value is DBObject o ? new { index = o.Index, label = Label(o) } : null;
                case "enum":
                case "flags": return value?.ToString();
                case "datetime": return ((DateTime)value).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
                case "timespan": return ((TimeSpan)value).ToString("c", CultureInfo.InvariantCulture);
                case "color": var c = (Color)value; return $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
                case "point": var pt = (Point)value; return $"{pt.X},{pt.Y}";
                case "size": var sz = (Size)value; return $"{sz.Width},{sz.Height}";
                case "other": return value is Array a ? $"[{a.Length}]" : value?.ToString();
                default: return value;
            }
        }

        /// <summary>Parses a JSON value for a field. Returns an error, or null with <paramref name="value"/> set.</summary>
        public static string Parse(Session session, Field f, JsonElement json, out object value)
        {
            value = null;
            Type t = f.Property.PropertyType;
            if (f.ReadOnly) return "cannot be edited here";
            try
            {
                switch (f.Kind)
                {
                    case "bool":
                        if (json.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return "must be true or false";
                        value = json.GetBoolean(); return null;
                    case "int":
                        if (json.ValueKind != JsonValueKind.Number || !json.TryGetInt64(out long l)) return "must be a whole number";
                        try { value = Convert.ChangeType(l, t, CultureInfo.InvariantCulture); }
                        catch (OverflowException) { return $"is out of range for {t.Name}"; }
                        return null;
                    case "decimal":
                    case "float":
                        if (json.ValueKind != JsonValueKind.Number || !json.TryGetDecimal(out decimal d)) return "must be a number";
                        value = Convert.ChangeType(d, t, CultureInfo.InvariantCulture); return null;
                    case "string":
                        if (json.ValueKind == JsonValueKind.Null) { value = null; return null; }
                        if (json.ValueKind != JsonValueKind.String) return "must be text";
                        value = json.GetString(); return null;
                    case "enum":
                    case "flags":
                        if (json.ValueKind == JsonValueKind.Number && json.TryGetInt64(out long n))
                        {
                            object e = Enum.ToObject(t, n);
                            // Too big for the enum: it would silently become another value.
                            if (Enum.GetUnderlyingType(t) != typeof(ulong) && Convert.ToInt64(e) != n) return $"{n} is not a {t.Name}";
                            if (f.Kind == "enum" && !Enum.IsDefined(t, e)) return $"{n} is not a {t.Name}";
                            value = e; return null;
                        }
                        if (json.ValueKind == JsonValueKind.String && Enum.TryParse(t, json.GetString(), true, out object parsed)
                            && (f.Kind == "flags" || Enum.IsDefined(t, parsed)))
                        { value = parsed; return null; }
                        return $"must be one of {string.Join(", ", Enum.GetNames(t).Take(12))}{(Enum.GetNames(t).Length > 12 ? ", ..." : "")}";
                    case "ref":
                        if (json.ValueKind == JsonValueKind.Null) { value = null; return null; }
                        int idx;
                        if (json.ValueKind == JsonValueKind.Number && json.TryGetInt32(out int i)) idx = i;
                        else if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty("index", out var ij) && ij.TryGetInt32(out int i2)) idx = i2;
                        else return "must be a row index or null";
                        DBObject target = Find(session, f.RefType, idx);
                        if (target == null) return $"{f.RefType.Name} #{idx} does not exist";
                        value = target; return null;
                    case "datetime":
                        if (json.ValueKind != JsonValueKind.String || !DateTime.TryParse(json.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime dt))
                            return "must be a date such as 2026-12-31T00:00:00";
                        value = DateTime.SpecifyKind(dt, DateTimeKind.Utc); return null;
                    case "timespan":
                        if (json.ValueKind != JsonValueKind.String || !TimeSpan.TryParse(json.GetString(), CultureInfo.InvariantCulture, out TimeSpan ts)) return "must be a duration such as 00:05:00";
                        value = ts; return null;
                    case "color":
                        string cs = json.ValueKind == JsonValueKind.String ? json.GetString().TrimStart('#') : "";
                        if (cs.Length == 6) cs = "FF" + cs;
                        if (cs.Length != 8 || !uint.TryParse(cs, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb)) return "must be a colour such as #FF00FF00";
                        value = Color.FromArgb(unchecked((int)argb)); return null;
                    case "point":
                    case "size":
                        string[] parts = json.ValueKind == JsonValueKind.String ? json.GetString().Split(',') : Array.Empty<string>();
                        if (parts.Length != 2 || !int.TryParse(parts[0].Trim(), out int a) || !int.TryParse(parts[1].Trim(), out int b)) return "must be two whole numbers such as 10,20";
                        value = f.Kind == "point" ? new Point(a, b) : new Size(a, b); return null;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException or InvalidCastException)
            {
                return "has the wrong type";
            }
            return "cannot be edited here";
        }

        // ---------- objects ----------

        public static IEnumerable<DBObject> Objects(Session session, Type type) =>
            ((IEnumerable)session.GetCollection(type).GetType().GetField("Binding").GetValue(session.GetCollection(type))).Cast<DBObject>();

        public static DBObject Find(Session session, Type type, int index) => Objects(session, type).FirstOrDefault(o => o.Index == index);

        public static DBObject Create(Session session, Type type)
        {
            object collection = session.GetCollection(type);
            return (DBObject)collection.GetType().GetMethod("CreateNewObject").Invoke(collection, null);
        }

        public static DBObject InsertAfter(Session session, Type type, int afterIndex) =>
            (DBObject)typeof(Session).GetMethod(nameof(Session.InsertObjectAfter)).MakeGenericMethod(type).Invoke(session, new object[] { afterIndex });

        /// <summary>Highest index used so far in the type's collection.</summary>
        public static int CollectionIndex(Session session, Type type)
        {
            object collection = session.GetCollection(type);
            return (int)collection.GetType().GetProperty("Index").GetValue(collection);
        }

        /// <summary>Rows deleted together with <paramref name="ob"/> (aggregate child lists), type name -> count.</summary>
        public static Dictionary<string, int> AggregateChildren(DBObject ob)
        {
            var result = new Dictionary<string, int>();
            foreach (PropertyInfo p in ob.GetType().GetProperties())
                if (p.GetCustomAttribute<AssociationAttribute>()?.Aggregate == true && p.GetValue(ob) is ICollection items && items.Count > 0)
                {
                    string name = p.PropertyType.IsGenericType ? p.PropertyType.GetGenericArguments()[0].Name : p.PropertyType.Name;
                    result[name] = result.GetValueOrDefault(name) + items.Count;
                }
            return result;
        }

        /// <summary>
        /// Who points at <paramref name="ob"/>: other system rows in the editor session (not its own aggregate children, which are
        /// deleted with it) and user records in Users.db (by index). Returns type name -> count.
        /// </summary>
        public static Dictionary<string, int> References(Session session, DBObject ob)
        {
            var result = new Dictionary<string, int>();
            Type type = ob.GetType();
            var aggregates = new HashSet<DBObject>();
            foreach (PropertyInfo p in type.GetProperties())
                if (p.GetCustomAttribute<AssociationAttribute>()?.Aggregate == true && p.GetValue(ob) is IEnumerable items)
                    foreach (DBObject child in items) aggregates.Add(child);

            foreach (Type other in Types.Values)
                foreach (Field f in Fields(other).Where(f => f.RefType == type))
                {
                    int n = Objects(session, other).Count(o => !aggregates.Contains(o) && ReferenceEquals(f.Property.GetValue(o), ob));
                    if (n > 0) result[other.Name] = result.GetValueOrDefault(other.Name) + n;
                }

            // User data refers to system rows by index; read it from disk (the world is stopped for deletes).
            var users = new Session(SessionMode.Users) { BackUp = false };
            users.Initialize(Assemblies);
            foreach (Type userType in Assemblies.SelectMany(a => a.GetTypes()).Where(t => t.IsSubclassOf(typeof(DBObject)) && t.GetCustomAttribute<UserObjectAttribute>() != null))
                foreach (PropertyInfo p in userType.GetProperties().Where(p => p.PropertyType == type && p.GetCustomAttribute<IgnorePropertyAttribute>() == null))
                {
                    int n = Objects(users, userType).Count(o => p.GetValue(o) is DBObject r && r.Index == ob.Index);
                    if (n > 0) result[userType.Name] = result.GetValueOrDefault(userType.Name) + n;
                }
            return result;
        }

        /// <summary>As <see cref="References"/> for many rows of one type at once: the rows that cannot go, each with who uses it. A row used
        /// only by others of <paramref name="rows"/> that go themselves (or by its own or their children) can go.</summary>
        public static Dictionary<DBObject, Dictionary<string, int>> UsedRows(Session session, Type type, List<DBObject> rows)
        {
            var wanted = new HashSet<DBObject>(rows);
            // Which of the rows an object goes with: itself, or its aggregate parent.
            var goesWith = rows.ToDictionary(r => r, r => r);
            foreach (PropertyInfo p in type.GetProperties())
                if (p.GetCustomAttribute<AssociationAttribute>()?.Aggregate == true)
                    foreach (DBObject row in rows)
                        if (p.GetValue(row) is IEnumerable items) foreach (DBObject child in items) goesWith[child] = row;

            var uses = new List<(DBObject Row, DBObject With, string By)>(); // With: null when the user stays anyway
            foreach (Type other in Types.Values)
                foreach (Field f in Fields(other).Where(f => f.RefType == type))
                    foreach (DBObject o in Objects(session, other))
                        if (f.Property.GetValue(o) is DBObject r && wanted.Contains(r)) uses.Add((r, goesWith.GetValueOrDefault(o), other.Name));

            var byIndex = rows.ToDictionary(r => r.Index);
            var users = new Session(SessionMode.Users) { BackUp = false };
            users.Initialize(Assemblies);
            foreach (Type userType in Assemblies.SelectMany(a => a.GetTypes()).Where(t => t.IsSubclassOf(typeof(DBObject)) && t.GetCustomAttribute<UserObjectAttribute>() != null))
                foreach (PropertyInfo p in userType.GetProperties().Where(p => p.PropertyType == type && p.GetCustomAttribute<IgnorePropertyAttribute>() == null))
                    foreach (DBObject o in Objects(users, userType))
                        if (p.GetValue(o) is DBObject r && byIndex.TryGetValue(r.Index, out DBObject row)) uses.Add((row, null, userType.Name));

            var stays = new HashSet<DBObject>();
            while (true) // a row that stays keeps the rows it uses
            {
                int before = stays.Count;
                foreach (var u in uses) if (u.With == null || stays.Contains(u.With) && u.With != u.Row) stays.Add(u.Row);
                if (stays.Count == before) break;
            }
            return stays.ToDictionary(r => r, r => uses.Where(u => u.Row == r && u.With != r).GroupBy(u => u.By).ToDictionary(g => g.Key, g => g.Count()));
        }

        /// <summary>
        /// After inserting a row into the middle of a system collection, renumber the user records that point at the shifted rows
        /// (as SMain.ShiftUserDatabaseReferencesAfterInsert). The world must be stopped: it would overwrite Users.db otherwise.
        /// </summary>
        public static void ShiftUserReferences(Type type, int insertAfterIndex)
        {
            bool referenced = Assemblies.SelectMany(a => a.GetTypes())
                .Where(t => t.IsSubclassOf(typeof(DBObject)) && t.GetCustomAttribute<UserObjectAttribute>() != null)
                .Any(t => t.GetProperties().Any(p => p.PropertyType == type && p.GetCustomAttribute<IgnorePropertyAttribute>() == null));
            if (!referenced) return;

            var users = new Session(SessionMode.Users) { BackUpDelay = 60 };
            users.Initialize(Assemblies);
            if (!Objects(users, type).Any(o => o.Index > insertAfterIndex)) return;
            InsertAfter(users, type, insertAfterIndex);
            users.Save(true);
        }
    }
}
