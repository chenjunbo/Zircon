using System;
using Server.Envir;

namespace Server
{
    public enum EnvironmentState
    {
        Stopped,
        Starting,
        Running,
        Stopping,
    }

    /// <summary>
    /// Process-level control. Stopping the game environment (from the web admin) keeps the process
    /// and the admin site alive so it can be started again; shutting down the process (console
    /// "exit", Ctrl+C, SIGTERM) stops the environment, waits for its save, then exits.
    /// </summary>
    public static class ServerControl
    {
        private static readonly object Gate = new object();
        private static volatile bool _stopRequested;

        public static volatile bool ShutdownRequested;

        /// <summary>When the environment was last started (UTC), or null if it never ran.</summary>
        public static DateTime? EnvironmentStartedUtc { get; private set; }

        public static EnvironmentState State
        {
            get
            {
                if (SEnvir.EnvirThread == null) return EnvironmentState.Stopped;
                if (_stopRequested) return EnvironmentState.Stopping;
                if (SEnvir.Started && MainThreadDispatcher.IsRunning) return EnvironmentState.Running;
                return EnvironmentState.Starting;
            }
        }

        /// <returns>False if the environment is not stopped.</returns>
        public static bool StartEnvironment()
        {
            lock (Gate)
            {
                if (ShutdownRequested || SEnvir.EnvirThread != null) return false;

                _stopRequested = false;
                SEnvir.StartServer();
                EnvironmentStartedUtc = DateTime.UtcNow;
                return true;
            }
        }

        /// <summary>
        /// Runs <paramref name="work"/> while the environment is stopped, holding the start gate so it cannot start meanwhile
        /// (e.g. while the database files are rewritten).
        /// </summary>
        /// <returns>False, without running it, if the environment is not stopped.</returns>
        public static bool RunWhileStopped(Action work)
        {
            lock (Gate)
            {
                if (ShutdownRequested || SEnvir.EnvirThread != null) return false;
                work();
                return true;
            }
        }

        /// <returns>False unless the environment is fully running (stopping during start-up would be ignored by the loop).</returns>
        public static bool StopEnvironment()
        {
            lock (Gate)
            {
                if (State != EnvironmentState.Running) return false;

                _stopRequested = true;
                SEnvir.Started = false;
                return true;
            }
        }

        /// <summary>Called by the environment thread watcher once EnvirThread is gone.</summary>
        public static void OnEnvironmentStopped()
        {
            lock (Gate)
                if (SEnvir.EnvirThread == null) _stopRequested = false;
        }

        public static void RequestShutdown()
        {
            ShutdownRequested = true;
            lock (Gate)
            {
                if (SEnvir.EnvirThread != null)
                {
                    _stopRequested = true;
                    SEnvir.Started = false;
                }
            }
        }
    }
}
