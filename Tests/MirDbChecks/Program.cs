// T-MIRDB (P0-6): MirDB must keep values when a field's type changed between the code that wrote System.db and the
// code reading it (upstream bug: the value was converted to the *file's* type, the assignment failed and the error was
// swallowed, so the field silently became 0 — e.g. every map's Weather after Byte → enum, GameGoldAmount Int32 → Int64).
// The test writes a small System.db by hand with the old field types, loads it with the current types, saves and reloads.
//   dotnet run --project Tests/MirDbChecks
using System.Text;
using MirDB;
using Library.SystemModels.MirDbChecks;

int failures = 0, checks = 0;
void Check(bool ok, string name) { checks++; Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) failures++; }

string dir = Path.Combine(Path.GetTempPath(), "ZirconMirDb-" + Guid.NewGuid().ToString("N")) + Path.DirectorySeparatorChar;
Directory.CreateDirectory(dir);
try
{
    // The old layout: (field, file type, value writer) per field, in file order.
    var fields = new (string Name, string Type, Action<BinaryWriter, int> Write)[]
    {
        ("Index", "System.Int32", (w, i) => w.Write(i)),
        ("Amount", "System.Int32", (w, i) => w.Write(2_000_000_000 + i)),       // now Int64 (widened)
        ("Weather", "System.Byte", (w, i) => w.Write((byte)(i + 1))),            // now an Int32 enum
        ("Level", "System.Int16", (w, i) => w.Write((short)(300 + i))),           // now Int32
        ("Ratio", "System.Int32", (w, i) => w.Write(7 + i)),                      // now Decimal
        ("Count", "System.Int64", (w, i) => w.Write(i == 1 ? 5_000_000_000L : 40L + i)), // now Int32: row 1 does not fit
        ("Flag", "System.Int32", (w, i) => w.Write(i - 1)),                       // now Boolean: 0, 1, 2
        ("Kind", "System.Int32", (w, i) => w.Write(2)),                           // enum, same underlying type (unchanged case)
        ("Name", "System.String", (w, i) => w.Write("Widget " + i)),             // same type (unchanged case)
        ("Total", "System.Int64", (w, i) => w.Write(100L + i)),                   // now a get-only property: a [MigrationProperty] takes it
    };
    using (var ms = new MemoryStream())
    using (var w = new BinaryWriter(ms, Encoding.UTF8))
    {
        w.Write(2);
        w.Write(typeof(Widget).FullName!);
        w.Write(fields.Length);
        foreach (var f in fields) { w.Write(f.Name); w.Write(f.Type); }
        w.Write("Library.SystemModels.MirDbChecks.Gone"); // a table no class reads any more
        w.Write(1); w.Write("Index"); w.Write("System.Int32");
        using var block = new MemoryStream();
        using (var bw = new BinaryWriter(block, Encoding.UTF8, true))
        {
            bw.Write(3); // collection counter
            bw.Write(3);
            for (int i = 1; i <= 3; i++)
            {
                using var row = new MemoryStream();
                using (var rw = new BinaryWriter(row, Encoding.UTF8, true)) foreach (var f in fields) f.Write(rw, i);
                bw.Write((int)row.Length); bw.Write(row.ToArray());
            }
        }
        w.Write((int)block.Length); w.Write(block.ToArray());
        using var gone = new MemoryStream();
        using (var gw = new BinaryWriter(gone, Encoding.UTF8, true)) { gw.Write(1); gw.Write(1); gw.Write(4); gw.Write(1); }
        w.Write((int)gone.Length); w.Write(gone.ToArray());
        File.WriteAllBytes(Path.Combine(dir, "System.db"), ms.ToArray());
    }

    Session Open() { var s = new Session(SessionMode.System, dir, dir + "bk" + Path.DirectorySeparatorChar) { BackUp = false }; s.Initialize(typeof(Widget).Assembly); return s; }
    var session = Open();
    var rows = session.GetCollection<Widget>().Binding.OrderBy(r => r.Index).ToList();
    Check(rows.Count == 3, "three rows load");
    Check(rows.All(r => r.Amount == 2_000_000_000L + r.Index), $"Int32 → Int64 keeps the value ({string.Join(", ", rows.Select(r => r.Amount))})");
    Check(rows.All(r => (int)r.Weather == r.Index + 1), $"Byte → Int32 enum keeps the value ({string.Join(", ", rows.Select(r => r.Weather))})");
    Check(rows.All(r => r.Level == 300 + r.Index), $"Int16 → Int32 keeps the value ({string.Join(", ", rows.Select(r => r.Level))})");
    Check(rows.All(r => r.Ratio == 7 + r.Index), $"Int32 → Decimal keeps the value ({string.Join(", ", rows.Select(r => r.Ratio))})");
    Check(rows[1].Count == 42 && rows[2].Count == 43, "Int64 → Int32 keeps values that fit");
    Check(rows[0].Count == 0 && DBObject.ConversionFailures == 1, "a value that does not fit the new type stays 0 and is counted, the load goes on");
    Check(!rows[0].Flag && rows[1].Flag && rows[2].Flag, "Int32 → Boolean converts (0 = false)");
    Check(rows.All(r => r.Kind == WidgetKind.Second && r.Name == "Widget " + r.Index), "fields whose type did not change load as before (enum, text)");
    Check(rows.All(r => r.LegacyTotal == 100 + r.Index && r.Total == -1), "a field whose name is now a get-only property goes to the [MigrationProperty] with that name (P2-15: the fork's AccountInfo.Gold)");
    Check(session.UnloadedTables.SequenceEqual(new[] { "Library.SystemModels.MirDbChecks.Gone" }), "a table no class reads is reported (UnloadedTables), not loaded");

    session.Save(true);
    var again = Open().GetCollection<Widget>().Binding.OrderBy(r => r.Index).ToList();
    Check(again.Select(r => (r.Amount, r.Weather, r.Level, r.Ratio, r.Count, r.Flag, r.Kind, r.Name)).SequenceEqual(rows.Select(r => (r.Amount, r.Weather, r.Level, r.Ratio, r.Count, r.Flag, r.Kind, r.Name))),
        "after saving with the new types and loading again, every value is the same");
}
finally
{
    try { Directory.Delete(dir, true); } catch { }
}
Console.WriteLine(failures == 0 ? $"Passed {checks} MirDB checks." : $"FAILED {failures} of {checks} MirDB checks.");
return failures == 0 ? 0 : 1;

namespace Library.SystemModels.MirDbChecks // a plain System.db is recognised by this namespace prefix (Library.Encryption)
{
    public enum WeatherKind { None, Rain, Snow, Fog }
    public enum WidgetKind { First = 1, Second = 2 }

    public sealed class Widget : DBObject
    {
        public long Amount { get; set; }
        public WeatherKind Weather { get; set; }
        public int Level { get; set; }
        public decimal Ratio { get; set; }
        public int Count { get; set; }
        public bool Flag { get; set; }
        public WidgetKind Kind { get; set; }
        public string Name { get; set; }
        public long Total => -1;
        [MigrationProperty("Total")] public long LegacyTotal { get; set; }
    }
}
