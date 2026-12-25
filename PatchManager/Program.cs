using Library;
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PatchManager
{
    static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static int Main(string[] args)
        {
            ConfigReader.Load(Assembly.GetAssembly(typeof(Config)));

            // Decision 17: command line, no window.
            //   PatchManager --build <clean client folder> <output folder>   build the patch into a folder (any web host / CDN)
            //   PatchManager --upload [<clean client folder>]                build and upload with the PatchManager.ini settings
            if (args.Length > 0 && args[0].StartsWith("--"))
            {
                AttachConsole(-1); // print to the console this was started from
                Console.WriteLine();
                return RunCommandLine(args);
            }

            Application.EnableVisualStyles();
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.SetCompatibleTextRenderingDefault(false);

            Application.Run(new PMain());

            ConfigReader.Save(typeof(Config).Assembly);
            return 0;
        }

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);

        private static int RunCommandLine(string[] args)
        {
            switch (args[0])
            {
                case "--build" when args.Length >= 3:
                    try
                    {
                        var result = PatchBuilder.Build(args[1], args[2]);
                        foreach (string name in result.Changed) Console.WriteLine("  + " + name);
                        foreach (string name in result.Removed) Console.WriteLine("  - " + name);
                        foreach (string name in result.Ignored) Console.WriteLine("  x " + name + " (not sent)");
                        Console.WriteLine($"{result.Files} files, {result.Changed.Count} compressed, {result.Removed.Count} removed, {result.Ignored.Count} not sent.");
                        return 0;
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("Patch failed: " + ex.Message);
                        return 1;
                    }
                case "--upload":
                    if (args.Length >= 2) Config.CleanClient = args[1].EndsWith("\\") ? args[1] : args[1] + "\\";
                    Console.WriteLine($"Uploading {Config.CleanClient} to {Config.Host} ({Config.Protocol})");
                    return new PatchUploader().Run(new SyncProgress()) ? 0 : 1;
                default:
                    Console.WriteLine("Usage: PatchManager --build <clean client folder> <output folder>");
                    Console.WriteLine("       PatchManager --upload [<clean client folder>]   (host and login from PatchManager.ini)");
                    return 2;
            }
        }

        /// <summary>Reports at once on the calling thread (Progress&lt;T&gt; posts to a thread pool, which a console run would not wait for).</summary>
        private sealed class SyncProgress : IProgress<string>
        {
            public void Report(string value) => Console.WriteLine(value);
        }
    }
}
