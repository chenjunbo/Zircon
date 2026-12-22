using Library;
using Server.Envir;
using Server.WebAdmin;
using System;
using System.Reflection;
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
            SEnvir.StartServer();

            Console.CancelKeyPress += Console_CancelKeyPress;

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

            // EnvirThread is set to null once SEnvir has fully stopped (after saving).
            while (SEnvir.EnvirThread != null)
                Thread.Sleep(100);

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
                        SEnvir.Started = false;
                        return;
                }
            }
        }

        private static void Console_CancelKeyPress(object sender, ConsoleCancelEventArgs e)
        {
            // Keep the process alive so the environment loop can save before exiting.
            e.Cancel = true;
            SEnvir.Started = false;
        }
    }
}
