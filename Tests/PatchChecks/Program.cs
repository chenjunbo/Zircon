// T-PATCH (decision 17): the shared patch builder writes what the Launcher reads, compresses only what changed, and the
// ServerCore command line builds the same patch.
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using Library;

int checks = 0, failures = 0;
void Check(bool ok, string name) { checks++; Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) failures++; }

string work = Path.Combine(Path.GetTempPath(), "ZirconPatchChecks-" + Guid.NewGuid().ToString("N"));
string client = Path.Combine(work, "client"), output = Path.Combine(work, "patch");
var rng = new Random(7);
void Put(string relative, int size)
{
    string path = Path.Combine(client, relative.Replace('\\', Path.DirectorySeparatorChar));
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    var bytes = new byte[size]; rng.NextBytes(bytes);
    if (size > 0) Array.Fill(bytes, (byte)'a', 0, size / 2); // compressible half
    File.WriteAllBytes(path, bytes);
}
// What a Launcher reads from PList.Bin: its own PatchInformation(BinaryReader).
List<Launcher.PatchInformation> LauncherList()
{
    using var reader = new BinaryReader(File.OpenRead(Path.Combine(output, "PList.Bin")));
    var list = new List<Launcher.PatchInformation>();
    while (reader.BaseStream.Position < reader.BaseStream.Length) list.Add(new Launcher.PatchInformation(reader));
    return list;
}
byte[] Gunzip(string path)
{
    using var gz = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
    using var ms = new MemoryStream(); gz.CopyTo(ms); return ms.ToArray();
}
try
{
    Put("Zircon.exe", 20000); Put(@"Data\Interface.Zl", 50000); Put(@"Map\0.map", 3000); Put(@"Sound\Deep\a b.wav", 1000); Put("empty.txt", 0);

    var first = PatchBuilder.Build(client, output);
    var list = LauncherList();
    Check(first.Files == 5 && first.Changed.Count == 5 && list.Count == 5, $"first build: every file compressed and listed ({first.Changed.Count}/{list.Count})");
    Check(list.Any(f => f.FileName == @"Data\Interface.Zl") && list.Any(f => f.FileName == @"Sound\Deep\a b.wav") && list.All(f => !f.FileName.Contains('/') && !f.FileName.StartsWith("\\")),
          "names are relative with backslashes on every system (what the Launcher joins to its client folder)");
    bool contentOk = true;
    foreach (var f in list)
    {
        string source = Path.Combine(client, f.FileName.Replace('\\', Path.DirectorySeparatorChar));
        string gz = Path.Combine(output, f.FileName.Replace("\\", "-") + ".gz"); // the Launcher's web name
        contentOk &= File.Exists(gz) && new FileInfo(gz).Length == f.CompressedLength && MD5.HashData(File.ReadAllBytes(source)).SequenceEqual(f.CheckSum)
                     && Gunzip(gz).SequenceEqual(File.ReadAllBytes(source));
    }
    Check(contentOk, "each file: MD5 checksum, compressed length and the .gz under the Launcher's web name unpack to the original");

    byte[] listBytes = File.ReadAllBytes(Path.Combine(output, "PList.Bin"));
    var again = PatchBuilder.Build(client, output);
    Check(again.Changed.Count == 0 && File.ReadAllBytes(Path.Combine(output, "PList.Bin")).SequenceEqual(listBytes), "nothing changed: nothing compressed, same list");

    Put("Zircon.exe", 21000); Put(@"Data\New.Zl", 500); File.Delete(Path.Combine(client, "Map", "0.map"));
    var third = PatchBuilder.Build(client, output);
    list = LauncherList();
    Check(third.Changed.SequenceEqual(new[] { @"Data\New.Zl", "Zircon.exe" }) && third.Removed.SequenceEqual(new[] { @"Map\0.map" }) && list.Count == 5
          && !list.Any(f => f.FileName == @"Map\0.map"), $"a changed and a new file are compressed, a deleted one leaves the list ({string.Join(", ", third.Changed)}; removed {string.Join(", ", third.Removed)})");

    File.Delete(Path.Combine(output, "empty.txt.gz"));
    Check(PatchBuilder.Build(client, output).Changed.SequenceEqual(new[] { "empty.txt" }), "a missing .gz is made again");
    Check(!Directory.GetFiles(output, "*.tmp").Any(), "no temporary files are left");

    bool refused = false;
    try { PatchBuilder.Build(client, Path.Combine(client, "out")); } catch (ArgumentException) { refused = true; }
    Check(refused && !Directory.Exists(Path.Combine(client, "out")), "an output folder inside the client folder is refused");

    // The ServerCore command line builds the same patch.
    string cliOut = Path.Combine(work, "cli");
    string serverCore = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "Debug", "ServerCore", "ServerCore.dll"));
    var psi = new ProcessStartInfo("dotnet", $"\"{serverCore}\" --build-patch \"{client}\" \"{cliOut}\"") { RedirectStandardOutput = true, RedirectStandardError = true };
    using (var p = Process.Start(psi)!)
    {
        string text = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        Check(p.ExitCode == 0 && File.ReadAllBytes(Path.Combine(cliOut, "PList.Bin")).SequenceEqual(File.ReadAllBytes(Path.Combine(output, "PList.Bin"))),
              $"ServerCore --build-patch writes the same list (exit {p.ExitCode}; {text.Split('\n').LastOrDefault(l => l.Contains("files,"))?.Trim()})");
    }
    using (var p = Process.Start(new ProcessStartInfo("dotnet", $"\"{serverCore}\" --build-patch") { RedirectStandardError = true, RedirectStandardOutput = true })!)
    {
        p.WaitForExit();
        Check(p.ExitCode == 2, "--build-patch without folders prints the usage and fails");
    }
}
finally
{
    try { Directory.Delete(work, true); } catch { }
}
Console.WriteLine(failures == 0 ? $"Passed {checks} patch checks." : $"{failures} of {checks} patch checks failed.");
return failures == 0 ? 0 : 1;
