using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// Runs web admin work on the game loop thread, where SEnvir data may be read and changed safely.
    /// The work must build its whole response there: materialise lists (ToList) instead of returning
    /// lazy LINQ, because the result is serialised later on a web thread.
    /// </summary>
    public static class GameThread
    {
        /// <summary>How long a request waits for the game loop before answering 503 busy.</summary>
        public static TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);

        public static IResult Error(int status, string error, string message) =>
            Results.Json(new { error, message }, statusCode: status);

        /// <summary>Free text for a log line: line breaks become spaces, so one action is one line (no forged lines).</summary>
        public static string OneLine(string text) =>
            text == null ? null : System.Text.RegularExpressions.Regex.Replace(text, @"[\r\n\u0085\u2028\u2029]+", " ");

        public static IResult NotFound(string what) => Error(StatusCodes.Status404NotFound, "not_found", $"{what} was not found.");
        public static IResult Invalid(string message) => Error(StatusCodes.Status400BadRequest, "invalid", message);

        public static IResult Stopped() =>
            Error(StatusCodes.Status503ServiceUnavailable, "world_stopped", "The game environment is not running.");

        public static async Task<IResult> Run(Func<IResult> work)
        {
            if (ServerControl.State != EnvironmentState.Running)
                return Stopped();

            try
            {
                Task<IResult> task = MainThreadDispatcher.InvokeAsync(work);
                if (await Task.WhenAny(task, Task.Delay(Timeout)) != task)
                    // The work stays queued and may still run; say so rather than pretend it failed.
                    return Error(StatusCodes.Status503ServiceUnavailable, "busy", "The game loop did not answer in time; the change may still be applied.");
                return await task;
            }
            catch (OperationCanceledException) { return Stopped(); }
            catch (InvalidOperationException) when (!MainThreadDispatcher.IsRunning) { return Stopped(); }
        }

        /// <summary>"name (Role, ip)" for log lines.</summary>
        public static string Who(HttpContext context) =>
            $"{context.User.FindFirstValue(ClaimTypes.Name)} ({context.User.FindFirstValue(ClaimTypes.Role)}, {context.Connection.RemoteIpAddress})";

        /// <summary>The signed-in account's e-mail, or null for the master password.</summary>
        public static string Account(HttpContext context) =>
            context.User.FindFirstValue(ClaimTypes.Role) == nameof(AdminRole.Master) ? null : context.User.FindFirstValue(ClaimTypes.Name);
    }
}
