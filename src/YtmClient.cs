using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace Walkman
{
    public enum YtmStatus
    {
        /// <summary>Not tried yet.</summary>
        Unknown,
        /// <summary>Nothing answers on the address: the app isn't running or its API Server plugin is off.</summary>
        Offline,
        /// <summary>The app answered 401: the Walkman has to be allowed in the app first (Connect button).</summary>
        NeedsAuth,
        /// <summary>The app said no to the Walkman.</summary>
        Denied,
        Connected
    }

    /// <summary>Result of one call to the app: the HTTP status (or -1 when nothing answered) and the body.</summary>
    public struct YtmResponse
    {
        public int Status;
        public string Body;
        public string Error;

        public bool Ok => Status >= 200 && Status < 300;

        public YtmStatus ToStatus()
        {
            if (Status < 0) return YtmStatus.Offline;
            if (Status == 401) return YtmStatus.NeedsAuth;
            if (Status == 403) return YtmStatus.Denied;
            return YtmStatus.Connected;
        }
    }

    /// <summary>
    /// Talks to the YouTube Music desktop app's API Server plugin (REST, default http://127.0.0.1:26538/api/v1/...).
    /// Every call is async and must never run on the game's main thread. Thread-safe: one HttpClient, no shared state
    /// apart from the token.
    /// </summary>
    public class YtmClient : IDisposable
    {
        /// <summary>The id the app shows in its "allow this client?" dialog and remembers once allowed.</summary>
        public const string ClientId = "vintagestory-walkman";
        public const string Api = "/api/v1";

        private readonly HttpClient http;
        private readonly string baseUrl;
        public volatile string Token;

        public YtmClient(string host, int port, string token)
        {
            baseUrl = "http://" + (string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host.Trim()) + ":" + port;
            Token = token;
            // No system proxy: the app is on this PC (or the LAN), and a proxy would only get in the way.
            http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan };
        }

        public string BaseUrl => baseUrl;

        public async Task<YtmResponse> Call(HttpMethod method, string path, object body = null, int timeoutMs = 2500)
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            try
            {
                using var req = new HttpRequestMessage(method, baseUrl + path);
                string token = Token;
                if (!string.IsNullOrEmpty(token)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                if (body != null) req.Content = new StringContent(JsonConvert.SerializeObject(body), Encoding.UTF8, "application/json");
                using HttpResponseMessage res = await http.SendAsync(req, cts.Token).ConfigureAwait(false);
                string text = res.Content == null ? "" : await res.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
                return new YtmResponse { Status = (int)res.StatusCode, Body = text ?? "" };
            }
            catch (Exception e)
            {
                // refused, timed out, bad address: all mean "nothing usable answered"
                return new YtmResponse { Status = -1, Body = "", Error = e.GetType().Name + ": " + e.Message };
            }
        }

        /// <summary>
        /// Asks the app to allow the Walkman. The app shows a dialog on the PC and only answers once it is clicked,
        /// so this can take a while. On success the token is kept in <see cref="Token"/>.
        /// </summary>
        public async Task<YtmResponse> Authorize(int timeoutMs = 90000)
        {
            YtmResponse r = await Call(HttpMethod.Post, "/auth/" + ClientId, null, timeoutMs).ConfigureAwait(false);
            if (r.Ok)
            {
                string token = YtmJson.ParseToken(r.Body);
                if (!string.IsNullOrEmpty(token)) Token = token;
            }
            return r;
        }

        public Task<YtmResponse> Song() => Call(HttpMethod.Get, Api + "/song");
        public Task<YtmResponse> Volume() => Call(HttpMethod.Get, Api + "/volume");
        public Task<YtmResponse> LikeState() => Call(HttpMethod.Get, Api + "/like-state");
        public Task<YtmResponse> ShuffleState() => Call(HttpMethod.Get, Api + "/shuffle");
        public Task<YtmResponse> RepeatMode() => Call(HttpMethod.Get, Api + "/repeat-mode");

        public Task<YtmResponse> TogglePlay() => Call(HttpMethod.Post, Api + "/toggle-play");
        public Task<YtmResponse> Next() => Call(HttpMethod.Post, Api + "/next");
        public Task<YtmResponse> Previous() => Call(HttpMethod.Post, Api + "/previous");
        public Task<YtmResponse> Like() => Call(HttpMethod.Post, Api + "/like");
        public Task<YtmResponse> Dislike() => Call(HttpMethod.Post, Api + "/dislike");
        public Task<YtmResponse> Shuffle() => Call(HttpMethod.Post, Api + "/shuffle");
        public Task<YtmResponse> SwitchRepeat() => Call(HttpMethod.Post, Api + "/switch-repeat", new { iteration = 1 });
        public Task<YtmResponse> ToggleMute() => Call(HttpMethod.Post, Api + "/toggle-mute");
        public Task<YtmResponse> SetVolume(int volume) => Call(HttpMethod.Post, Api + "/volume", new { volume = Math.Clamp(volume, 0, 100) });
        public Task<YtmResponse> SeekTo(double seconds) => Call(HttpMethod.Post, Api + "/seek-to", new { seconds = Math.Max(0, seconds) });
        public Task<YtmResponse> GoBack(double seconds) => Call(HttpMethod.Post, Api + "/go-back", new { seconds });
        public Task<YtmResponse> GoForward(double seconds) => Call(HttpMethod.Post, Api + "/go-forward", new { seconds });
        public Task<YtmResponse> Search(string query) => Call(HttpMethod.Post, Api + "/search", new { query }, 8000);

        /// <summary>Puts a song right after the current one in the app's queue and skips to it.</summary>
        public async Task<YtmResponse> PlayNow(string videoId)
        {
            YtmResponse r = await Call(HttpMethod.Post, Api + "/queue",
                new { videoId, insertPosition = "INSERT_AFTER_CURRENT_VIDEO" }, 5000).ConfigureAwait(false);
            if (!r.Ok) return r;
            await Task.Delay(400).ConfigureAwait(false); // the app adds it asynchronously
            return await Next().ConfigureAwait(false);
        }

        public Task<YtmResponse> AddToQueue(string videoId) =>
            Call(HttpMethod.Post, Api + "/queue", new { videoId, insertPosition = "INSERT_AT_END" }, 5000);

        public void Dispose() => http.Dispose();
    }
}
