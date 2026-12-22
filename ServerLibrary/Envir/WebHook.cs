using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Server.Envir
{
    /// <summary>
    /// P2-9 (from the fork's Server/WebHook): posts operations events as JSON to [WebHook] WebHookUrl.
    /// Off by default. Sending never blocks the caller: each event is posted on the thread pool with a 5 second
    /// timeout, failures are logged and dropped (no retry, no queue), so a dead receiver cannot slow the game.
    /// Events never carry passwords, hashes or keys. Event types and fields match the fork's guide:
    /// online_count_periodic, online_threshold_high / _low, admin_login_success / _fail.
    /// </summary>
    public static class WebHook
    {
        public static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(5);
        /// <summary>The shortest interval used, whatever the setting says.</summary>
        public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(10);

        private static readonly HttpClient Http = new HttpClient { Timeout = SendTimeout };
        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        private static int _sent, _failed;
        /// <summary>Posts answered with 2xx / posts that failed, since start (dashboard API: webHook).</summary>
        public static int Sent => _sent;
        public static int Failed => _failed;

        /// <summary>Why an admin login failed, as the fork reports it.</summary>
        public enum LoginFailure { AccountNotFound, PasswordError, InsufficientPermission, AccountBanned }

        /// <summary>Checks the switch and the URL, then posts in the background. Returns the posting task (tests wait on it), or null when nothing is sent.</summary>
        public static Task Send(string eventType, IDictionary<string, object> fields)
        {
            if (!Config.WebHookEnabled) return null;

            string url = Config.WebHookUrl;
            if (string.IsNullOrWhiteSpace(url))
            {
                SEnvir.Log("[WebHook] URL not set");
                return null;
            }
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                SEnvir.Log("[WebHook] URL is not a valid http:// or https:// address");
                return null;
            }

            var payload = new Dictionary<string, object> { ["eventType"] = eventType, ["timestamp"] = DateTime.UtcNow };
            foreach (var pair in fields) if (pair.Value != null) payload[pair.Key] = pair.Value;
            string body = JsonSerializer.Serialize(payload, Json);

            return Task.Run(async () =>
            {
                try
                {
                    using var content = new StringContent(body, Encoding.UTF8, "application/json");
                    using var response = await Http.PostAsync(uri, content).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                    {
                        Interlocked.Increment(ref _sent);
                        SEnvir.Log($"[WebHook] Sent {eventType}, status {(int)response.StatusCode}", false);
                    }
                    else
                    {
                        Interlocked.Increment(ref _failed);
                        SEnvir.Log($"[WebHook] Failed {eventType}, status {(int)response.StatusCode}");
                    }
                }
                catch (Exception ex) when (ex is TaskCanceledException || ex is TimeoutException)
                {
                    Interlocked.Increment(ref _failed);
                    SEnvir.Log($"[WebHook] Timed out {eventType}");
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref _failed);
                    SEnvir.Log($"[WebHook] Error {eventType}: {ex.GetBaseException().Message}");
                }
            });
        }

        public static Task AdminLoginSuccess(string email, string ip) =>
            Send("admin_login_success", new Dictionary<string, object> { ["email"] = email, ["ip"] = ip });

        public static Task AdminLoginFail(string email, string ip, LoginFailure reason) =>
            Send("admin_login_fail", new Dictionary<string, object> { ["email"] = email, ["ip"] = ip, ["failReason"] = FailReason(reason) });

        public static string FailReason(LoginFailure reason) => reason switch
        {
            LoginFailure.AccountNotFound => "account_not_found",
            LoginFailure.PasswordError => "password_error",
            LoginFailure.InsufficientPermission => "insufficient_permission",
            LoginFailure.AccountBanned => "account_banned",
            _ => "unknown",
        };

        // ---- online count: periodic report and threshold crossings, sampled on the game thread ----

        private static DateTime _nextSample = DateTime.MaxValue;
        private static bool _aboveHigh, _belowLow;

        /// <summary>Called when the game world starts: the first sample is one full interval later, crossing state is reset.</summary>
        public static void Reset(DateTime now)
        {
            _nextSample = now + Interval;
            _aboveHigh = _belowLow = false;
        }

        private static TimeSpan Interval => Config.WebHookInterval < MinInterval ? MinInterval : Config.WebHookInterval;

        /// <summary>Called by the game loop about once a second.</summary>
        public static void Tick(DateTime now, int onlineCount)
        {
            // A shorter interval set while running takes effect now, not after the old, longer wait.
            if (_nextSample - now > Interval) _nextSample = now + Interval;
            if (now < _nextSample) return;
            _nextSample = now + Interval;
            if (!Config.WebHookEnabled) return;

            Send("online_count_periodic", new Dictionary<string, object> { ["onlineCount"] = onlineCount });
            foreach (var crossing in Sample(onlineCount))
                Send(crossing.High ? "online_threshold_high" : "online_threshold_low", new Dictionary<string, object>
                {
                    ["currentCount"] = onlineCount,
                    ["threshold"] = crossing.Threshold,
                    ["direction"] = crossing.High ? "up" : "down",
                });
        }

        /// <summary>
        /// Threshold crossings for this sample: one event when the count goes above the high threshold (or below the
        /// low one), then nothing until it has come back to the threshold or past it.
        /// </summary>
        public static List<(bool High, int Threshold)> Sample(int count)
        {
            var events = new List<(bool, int)>();
            int high = Config.WebHookHighThreshold, low = Config.WebHookLowThreshold;

            if (high > 0)
            {
                if (count > high) { if (!_aboveHigh) events.Add((true, high)); _aboveHigh = true; }
                else _aboveHigh = false;
            }
            else _aboveHigh = false;

            if (low > 0)
            {
                if (count < low) { if (!_belowLow) events.Add((false, low)); _belowLow = true; }
                else _belowLow = false;
            }
            else _belowLow = false;

            return events;
        }
    }
}
