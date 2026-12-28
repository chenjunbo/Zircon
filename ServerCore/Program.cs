using Library;
using Server.Envir;
using Server.WebAdmin;
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace Server
{
    class Program
    {
        static int Main(string[] args)
        {
            // Server update (ServerUpdater): the new version copying itself over the server and starting it again, and a
            // development machine publishing a version (the package and server-update.json) from a build folder.
            if (args.Length >= 3 && args[0] == "--apply-update")
                return ServerUpdater.Apply(args[1], int.TryParse(args[2], out int old) ? old : 0, args[3..]);
            if (args.Length >= 1 && args[0] == "--publish-update")
            {
                if (args.Length < 3) { Console.Error.WriteLine("Usage: ServerCore --publish-update <server build folder> <output folder> [version] [notes]"); return 2; }
                try
                {
                    var m = ServerUpdater.Publish(PathUtil.Native(args[1]), PathUtil.Native(args[2]), args.Length > 3 ? args[3] : null, args.Length > 4 ? args[4] : null);
                    Console.WriteLine($"Published {m.Version}: {ServerUpdater.PackageName} ({m.Size / 1048576.0:0.0} MB, sha256 {m.Sha256}) and {ServerUpdater.ManifestName} in {args[2]}");
                    return 0;
                }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
            }
            // ServerCore --extract-maps <folder with .map files> [<output folder>]: write the server-only collision files.
            if (args.Length >= 2 && args[0] == "--extract-maps") return ExtractMaps(args[1], args.Length >= 3 ? args[2] : args[1]);
            // ServerCore --build-patch <clean client folder> <output folder>: the Launcher's HTTP patch (decision 17).
            if (args.Length >= 1 && args[0] == "--build-patch")
            {
                if (args.Length < 3) { Console.Error.WriteLine("Usage: ServerCore --build-patch <clean client folder> <output folder>"); return 2; }
                return BuildPatch(args[1], args[2]);
            }
            // P8-6: ServerCore --build-pack <pack folder> <patch output folder> <hd-ui|hd-world>: an optional pack, written to
            // <patch output>/packs/<name>/. The pack folder is laid out like the client (Data\HD\..., Data\Classic145\HD\...).
            if (args.Length >= 1 && args[0] == "--build-pack")
            {
                if (args.Length < 4 || !PatchBuilder.OptionalPacks.Contains(args[3]))
                { Console.Error.WriteLine("Usage: ServerCore --build-pack <pack folder> <patch output folder> <" + string.Join("|", PatchBuilder.OptionalPacks) + ">"); return 2; }
                return BuildPatch(args[1], System.IO.Path.Combine(PathUtil.Native(args[2]), PatchBuilder.PacksFolder, args[3]), pack: true);
            }

            // The compiled-in default is public; the web admin refuses master logins while it is still in use.
            AdminAuth.DefaultMasterPassword = Config.MasterPassword;

            var assembly = Assembly.GetAssembly(typeof(Config));
            ConfigReader.Load(assembly);
            Config.LoadVersion();
            try
            {
                if (!string.IsNullOrEmpty(Config.EncryptionKey))
                    SEnvir.CryptoKey = Convert.FromBase64String(Config.EncryptionKey);
            }
            catch (Exception)
            {
                throw new ApplicationException($"Invalid format encryption key, expected a base64 with 32 bytes");
            }

            if (Config.EncryptionEnabled && SEnvir.CryptoKey == null)
                throw new ApplicationException($"Encryption is enabled but not specified key [System] => DatabaseKey");

            if (!string.IsNullOrEmpty(Config.UsersEncryptionKey))
            {
                SEnvir.UsersCryptoKey = DatabaseEncryption.ParseKey(Config.UsersEncryptionKey)
                    ?? throw new ApplicationException("Invalid format [System] UsersEncryptionKey, expected a base64 with 32 bytes");
            }

            if (Config.EncryptionEnabled)
            {
                Encryption.SetKey(SEnvir.CryptoKey);
                Encryption.SetUsersKey(SEnvir.UsersCryptoKey);
            }

            SEnvir.UseLogConsole = true;
            Server.Envir.Commands.CommandHooks.ConfigEditor = WebAdmin.ConfigEndpoints.ChangeFromGame; // @修改配置
            WebAdmin.PluginEndpoints.LoadPlugins(); // P3-5: editor plugins (Plugin.*.dll)
            ServerControl.StartEnvironment();

            Console.CancelKeyPress += Console_CancelKeyPress;
            // docker stop / systemd send SIGTERM: save and exit instead of being killed.
            using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                context.Cancel = true;
                SEnvir.Log("Shutdown requested by SIGTERM.");
                ServerControl.RequestShutdown();
            });

            try
            {
                WebAdminHost.Start();
            }
            catch (Exception ex)
            {
                SEnvir.Log($"Web admin failed to start: {ex.Message}");
            }

            // Console commands are read on a background thread so the main thread can notice shutdown
            // even while ReadLine is blocked, and so a closed/redirected stdin (Docker, services) cannot spin.
            new Thread(ReadConsoleCommands) { IsBackground = true, Name = "ConsoleInput" }.Start();

            // The process lives until a shutdown is requested AND the environment has fully stopped
            // (EnvirThread becomes null after the final save). Stopping only the environment from the
            // web admin keeps the process, so it can be started again.
            bool wasRunning = true;
            while (!(ServerControl.ShutdownRequested && SEnvir.EnvirThread == null))
            {
                // A shutdown requested during start-up is re-applied once the loop is running.
                if (ServerControl.ShutdownRequested && SEnvir.Started)
                    SEnvir.Started = false;

                bool running = SEnvir.EnvirThread != null;
                if (wasRunning && !running) ServerControl.OnEnvironmentStopped();
                wasRunning = running;

                Thread.Sleep(100);
            }

            WebAdminHost.Stop();

            ConfigReader.Save(typeof(Config).Assembly);
            // A downloaded version asked for from the web admin: its program takes over once this one has exited.
            if (ServerUpdater.ApplyOnExit && ServerUpdater.InContainer)
            {
                // The container's entrypoint installs data/Updates/next when Docker starts the container again.
                SEnvir.Log("[Server update] Exiting; Docker restarts the container and its entrypoint installs the new version.");
                return ServerUpdater.ContainerUpdateExitCode;
            }
            if (ServerUpdater.ApplyOnExit && ServerUpdater.StartApply(args))
                SEnvir.Log("[Server update] Exiting; the new version copies itself in and starts the server again.");
            return 0;
        }

        private static int ExtractMaps(string source, string target)
        {
            source = PathUtil.Native(source); target = PathUtil.Native(target);
            if (!System.IO.Directory.Exists(source)) { Console.Error.WriteLine($"Folder not found: {source}"); return 2; }
            Console.WriteLine($"Extracting collision maps: {source} -> {target}");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = Server.Models.MapGrid.ExtractFolder(source, target, Console.WriteLine);
            Console.WriteLine($"{result.Maps} maps, {result.SourceBytes / 1048576.0:0.0} MB -> {result.CollisionBytes / 1048576.0:0.00} MB in {watch.Elapsed.TotalSeconds:0.0}s; {result.Failed.Count} failed.");
            Console.WriteLine("Point [System] MapPath at the output folder; the server then needs no client map files.");
            return result.Failed.Count == 0 && result.Maps > 0 ? 0 : 1;
        }

        private static int BuildPatch(string client, string output, bool pack = false)
        {
            client = PathUtil.Native(client); output = PathUtil.Native(output);
            if (!System.IO.Directory.Exists(client)) { Console.Error.WriteLine($"Folder not found: {client}"); return 2; }
            Console.WriteLine($"Building patch: {client} -> {output}");
            try
            {
                var result = PatchBuilder.Build(client, output, null, pack);
                foreach (string name in result.Changed) Console.WriteLine("  + " + name);
                foreach (string name in result.Removed) Console.WriteLine("  - " + name + " (no longer in the client folder; launchers delete it)");
                foreach (string name in result.Ignored) Console.WriteLine("  x " + name + " (not sent: PatchIgnore)");
                Console.WriteLine($"{result.Files} files, {result.Changed.Count} compressed ({result.ChangedBytes / 1048576.0:0.0} MB), " +
                                  $"{result.Removed.Count} removed, {result.Ignored.Count} not sent, patch size {result.TotalCompressedBytes / 1048576.0:0.0} MB, {result.Elapsed.TotalSeconds:0.0}s.");
                Console.WriteLine($"Put the output folder on the patch web site (the Launcher's Host); {PatchBuilder.ListFileName} is written last.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Patch failed: " + ex.Message);
                return 1;
            }
        }

        private static void ReadConsoleCommands()
        {
            while (true)
            {
                string command = Console.ReadLine();

                if (command == null) return; // stdin closed: stop listening, keep the server running.

                switch (command.Trim().ToLowerInvariant())
                {
                    case "exit":
                    case "quit":
                    case "stop":
                        SEnvir.Log("Shutdown requested from console.");
                        ServerControl.RequestShutdown();
                        return;
                }
            }
        }

        private static void Console_CancelKeyPress(object sender, ConsoleCancelEventArgs e)
        {
            // Keep the process alive so the environment loop can save before exiting.
            e.Cancel = true;
            ServerControl.RequestShutdown();
        }
    }
}
