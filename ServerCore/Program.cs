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
        static void Main(string[] args)
        {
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

            if (Config.EncryptionEnabled)
                Encryption.SetKey(SEnvir.CryptoKey);

            SEnvir.UseLogConsole = true;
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
