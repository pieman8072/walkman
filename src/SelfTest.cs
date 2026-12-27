using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace Walkman
{
    /// <summary>
    /// Checks the mod against the live game on a real server. Enabled by "SelfTestOnStart" in ModConfig/walkman.json
    /// (CI writes it). Writes ModData/walkman/selftest.txt (PASS/FAIL/INFO lines, then DONE).
    /// The client's HTTP code is tested end to end against a fake YouTube Music API server started on localhost,
    /// built from the real app's API (th-ch/youtube-music, src/plugins/api-server). The GUI, HUD and hotkeys are
    /// client-only and can't run here.
    /// </summary>
    public class SelfTest
    {
        private const string M = WalkmanModSystem.ModId;
        private readonly ICoreServerAPI sapi;
        private readonly ILogger log;
        private readonly List<string> lines = new List<string>();
        private int passed, failed;
        private bool finished;

        public SelfTest(ICoreServerAPI sapi, ILogger log)
        {
            this.sapi = sapi;
            this.log = log;
        }

        public void Schedule()
        {
            sapi.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () =>
            {
                Guard("registry checks", RunRegistryTests);
                Guard("parsing checks", RunParsingTests);
                Guard("now-playing sharing", RunSharingTests);
                Guard("YouTube Music API client", RunHttpTests);
                Finish();
            });
        }

        // ---------------- registries ----------------

        private void RunRegistryTests()
        {
            IWorldAccessor world = sapi.World;
            Item item = world.GetItem(new AssetLocation(M, "walkman"));
            Check("item walkman registered as ItemWalkman", item is ItemWalkman, item?.GetType().FullName ?? "null");
            if (item != null)
            {
                Check("walkman in the Walkman creative tab", item.CreativeInventoryTabs?.Contains(M) == true,
                    string.Join(",", item.CreativeInventoryTabs ?? new string[0]));
                Check("walkman has a shape", item.Shape?.Base != null && sapi.Assets.Exists(item.Shape.Base.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json")),
                    item.Shape?.Base?.ToString() ?? "no shape");
                Check("walkman stacks to 1", item.MaxStackSize == 1, item.MaxStackSize.ToString());
            }
            var ours = world.Items.Where(i => i?.Code?.Domain == M).ToList();
            Check("every Walkman item is in its creative tab", ours.Count > 0 && ours.All(i => i.CreativeInventoryTabs?.Contains(M) == true),
                $"{ours.Count} items");
            Check("creative tab name translated", Lang.Get("game:tabname-" + M) == "Walkman", Lang.Get("game:tabname-" + M));

            foreach (string code in new[] { "game:ingot-copper", "game:gear-rusty", "game:leather-normal-plain", "game:clearquartz" })
            {
                CollectibleObject c = (CollectibleObject)world.GetItem(new AssetLocation(code)) ?? world.GetBlock(new AssetLocation(code));
                Check($"recipe ingredient {code} exists", c != null && c.Id != 0, "missing");
            }
            CheckRecipe();

            foreach (string k in new[] { "item-walkman", "itemdesc-walkman", "help-playpause", "help-menu", "status-offline",
                         "status-needsauth", "gui-title", "gui-help", "hud-other", "hotkey-walkmanplay", "hotkey-walkmanmenu" })
            {
                string full = M + ":" + k;
                Check($"lang '{k}' translated", Lang.Get(full) != full, "missing");
            }
            string hud = Lang.Get("walkman:hud-other", "Alice", "Song - Band");
            Check("other player's HUD line", hud == "Alice is listening to: Song - Band", hud);
            string offline = Lang.Get("walkman:status-offline", "127.0.0.1", 26538);
            Check("offline status names the address", offline.Contains("127.0.0.1:26538"), offline);
        }

        private void CheckRecipe()
        {
            IEnumerable recipes = Member(sapi.World, "GridRecipes") as IEnumerable;
            if (recipes == null) { Fail("crafting recipes loaded", "grid recipe list not found"); return; }
            int found = 0;
            foreach (object r in recipes)
            {
                ItemStack s = FindOutputStack(r);
                if (s?.Collectible?.Code?.Domain == M && s.Collectible.Code.Path == "walkman") found++;
            }
            Check("Walkman crafting recipe loaded with a resolved output", found >= 1, $"{found} found");
        }

        // ---------------- parsing ----------------

        private void RunParsingTests()
        {
            var ids = new (string input, string id)[]
            {
                ("https://music.youtube.com/watch?v=dQw4w9WgXcQ&list=RDAMVM", "dQw4w9WgXcQ"),
                ("https://www.youtube.com/watch?feature=share&v=dQw4w9WgXcQ", "dQw4w9WgXcQ"),
                ("https://youtu.be/dQw4w9WgXcQ?si=abc", "dQw4w9WgXcQ"),
                ("https://youtube.com/shorts/dQw4w9WgXcQ", "dQw4w9WgXcQ"),
                ("  dQw4w9WgXcQ ", "dQw4w9WgXcQ"),
                ("https://music.youtube.com/playlist?list=PL123", null),
                ("never gonna give you up", null),
                ("Radioactive", null),   // eleven letters, but a song title
                ("radioactive", null),
                ("RADIOACTIVE", null),
                ("rock-n-roll", null),   // eleven characters with hyphens or a number, but words
                ("self-titled", null),
                ("Rock-n-Roll", null),
                ("Summertime1", null),
                ("99-problems", null),
                ("abcdefghijK", "abcdefghijK"),
                ("a-bC3_dE-f1", "a-bC3_dE-f1"),
                ("https://youtu.be/rock-n-roll", "rock-n-roll"),   // in a link it is an id, whatever it looks like
                ("https://music.youtube.com/watch?v=short", null),
                ("", null)
            };
            foreach (var (input, id) in ids)
            {
                string got = YtmJson.ParseVideoId(input);
                Check($"video id from '{input.Trim()}'", got == id, $"got {got ?? "null"}");
            }
            Check("search words are not a link", !YtmJson.LooksLikeLink("lofi beats"), "");
            Check("a playlist link is a link", YtmJson.LooksLikeLink("https://music.youtube.com/playlist?list=PL1"), "");

            SongInfo s = YtmJson.ParseSong(FakeYtm.SongJson("Bohemian Rhapsody", "Queen", false, 61.5));
            Check("song JSON parsed", s != null && s.Title == "Bohemian Rhapsody" && s.Artist == "Queen" && s.Album == "A Night at the Opera"
                && s.VideoId == "fJ9rUzIMcZQ" && !s.IsPaused && Math.Abs(s.Duration - 354) < 0.01 && Math.Abs(s.Elapsed - 61.5) < 0.01,
                s == null ? "null" : $"{s.Title}|{s.Artist}|{s.Album}|{s.VideoId}|{s.IsPaused}|{s.Duration}|{s.Elapsed}");
            SongInfo n = YtmJson.ParseSong("{\"title\":\"X\",\"artist\":\"Y\",\"views\":1,\"songDuration\":10,\"videoId\":\"abcdefghijk\",\"album\":null,\"mediaType\":\"AUDIO\"}");
            Check("song JSON with null album and no isPaused", n != null && n.Album == "" && n.IsPaused, n == null ? "null" : n.Album + "|" + n.IsPaused);
            Check("empty body = nothing playing", YtmJson.ParseSong("") == null, "");
            Check("broken JSON = nothing playing", YtmJson.ParseSong("{oops") == null, "");

            int v = YtmJson.ParseVolume("{\"state\":42.6,\"isMuted\":true}", out bool muted);
            Check("volume JSON parsed", v == 43 && muted, $"{v} {muted}");
            Check("app's untracked 0 keeps the last known volume", YtmJson.TrustedVolume(0, false, 65) == 65, YtmJson.TrustedVolume(0, false, 65).ToString());
            Check("muted 0 is believed", YtmJson.TrustedVolume(0, true, 65) == 0, "");
            Check("first ever reading of 0 is believed", YtmJson.TrustedVolume(0, false, -1) == 0, "");
            Check("a real volume replaces the remembered one", YtmJson.TrustedVolume(30, false, 65) == 30, "");
            Check("unreadable volume keeps the remembered one", YtmJson.TrustedVolume(-1, false, 65) == 65, "");
            Check("shuffle JSON parsed", YtmJson.ParseShuffle("{\"state\":true}") == true && YtmJson.ParseShuffle("{\"state\":null}") == null, "");
            Check("repeat JSON parsed", YtmJson.ParseRepeat("{\"mode\":\"ONE\"}") == "ONE", "");
            Check("like JSON parsed", YtmJson.ParseLike("{\"state\":\"LIKE\"}") == "LIKE" && YtmJson.ParseLike("{\"state\":null}") == null, "");
            Check("token JSON parsed", YtmJson.ParseToken("{\"accessToken\":\"abc.def\"}") == "abc.def", "");
            Check("search result: top song id", YtmJson.FirstVideoIdInSearch(FakeYtm.SearchJson) == "fJ9rUzIMcZQ",
                YtmJson.FirstVideoIdInSearch(FakeYtm.SearchJson) ?? "null");
            Check("search result without songs", YtmJson.FirstVideoIdInSearch("{\"contents\":{}}") == null, "");

            RunClockTests();
            Check("time 0:05", YtmJson.FormatTime(5.9) == "0:05", YtmJson.FormatTime(5.9));
            Check("time 3:54", YtmJson.FormatTime(234) == "3:54", YtmJson.FormatTime(234));
            Check("time 1:01:01", YtmJson.FormatTime(3661) == "1:01:01", YtmJson.FormatTime(3661));
        }

        private void RunClockTests()
        {
            var c = new PlayClock();
            c.Update("a", 10, false, 200, 0);
            Check("clock runs while playing", Math.Abs(c.At(5000) - 15) < 0.01, c.At(5000).ToString());
            c.Update("a", 10, false, 200, 5000); // stale report from the app
            Check("stale position from the app is ignored", Math.Abs(c.At(6000) - 16) < 0.01, c.At(6000).ToString());
            c.Update("a", 17, false, 200, 7000); // fresh report, close to ours
            Check("fresh close position keeps the clock smooth", Math.Abs(c.At(7000) - 17) < 0.01, c.At(7000).ToString());
            c.Update("a", 120, false, 200, 8000); // seek
            Check("a seek in the app moves the clock", Math.Abs(c.At(8000) - 120) < 0.01, c.At(8000).ToString());
            c.Update("a", 125, true, 200, 13000); // paused
            Check("pause stops at the app's position", Math.Abs(c.At(20000) - 125) < 0.01, c.At(20000).ToString());
            c.Update("a", 125, false, 200, 30000); // resumed, report unchanged
            Check("resume continues from there", Math.Abs(c.At(32000) - 127) < 0.01, c.At(32000).ToString());
            c.Update("b", 0, false, 180, 33000);
            Check("new song starts from its own position", Math.Abs(c.At(34000) - 1) < 0.01, c.At(34000).ToString());
            Check("clock never passes the song's length", Math.Abs(c.At(999000) - 180) < 0.01, c.At(999000).ToString());
        }

        // ---------------- sharing ----------------

        private void RunSharingTests()
        {
            Check("clean: tags made harmless", NowPlaying.Clean("<font color=red>Hi</font>") == "(font color=red)Hi(/font)", NowPlaying.Clean("<font color=red>Hi</font>"));
            Check("clean: control characters and spaces", NowPlaying.Clean(" a\n\tb  c ") == "a b c", NowPlaying.Clean(" a\n\tb  c "));
            string longText = new string('x', 300);
            Check("clean: cut to 80 characters", NowPlaying.Clean(longText).Length == NowPlaying.MaxLength, NowPlaying.Clean(longText).Length.ToString());
            Check("line: title - artist", NowPlaying.LineFor(new NowPlayingPacket { Title = "Song", Artist = "Band" }) == "Song - Band", "");
            Check("line: no artist", NowPlaying.LineFor(new NowPlayingPacket { Title = "Song" }) == "Song", "");
            Check("line: empty packet clears", NowPlaying.LineFor(new NowPlayingPacket()) == null && NowPlaying.LineFor(null) == null, "");

            // What the others see after a quick series of packets, with a clock of our own. Every step: at this time (ms) this title, null = stopped.
            Check("sharing: off and on again within a moment shows the song", Shown((0, "A"), (1000, null), (1100, "A")) == "0:A 1000:- 1100:A",
                Shown((0, "A"), (1000, null), (1100, "A")));
            Check("sharing: a song that comes too soon is shown a moment later", Shown((0, "A"), (100, "B")) == "0:A 250:B", Shown((0, "A"), (100, "B")));
            Check("sharing: of many quick songs the last one stays", Shown((0, "A"), (50, "B"), (100, "C"), (200, "D")) == "0:A 250:D",
                Shown((0, "A"), (50, "B"), (100, "C"), (200, "D")));
            Check("sharing: stopping while a song waits shows nothing", Shown((0, "A"), (100, "B"), (150, null)) == "0:A 150:-", Shown((0, "A"), (100, "B"), (150, null)));
            Check("sharing: a song after that is shown", Shown((0, "A"), (100, "B"), (150, null), (180, "C")) == "0:A 150:- 250:C",
                Shown((0, "A"), (100, "B"), (150, null), (180, "C")));
            Check("sharing: songs further apart come at once", Shown((0, "A"), (250, "B"), (600, "C")) == "0:A 250:B 600:C", Shown((0, "A"), (250, "B"), (600, "C")));

            EntityProperties type = sapi.World.EntityTypes.FirstOrDefault(t => t?.Code != null);
            if (type == null) { Fail("an entity type to test on", "none"); return; }
            Entity e = sapi.World.ClassRegistry.CreateEntity(type);
            NowPlaying.Apply(e, new NowPlayingPacket { Title = "Song <b>", Artist = "Band" });
            string got = e.WatchedAttributes.GetString(WalkmanModSystem.NowPlayingAttr);
            Check("shared line stored on the entity", got == "Song (b) - Band", got ?? "null");
            NowPlaying.Apply(e, new NowPlayingPacket());
            Check("empty packet removes the shared line", !e.WatchedAttributes.HasAttribute(WalkmanModSystem.NowPlayingAttr),
                e.WatchedAttributes.GetString(WalkmanModSystem.NowPlayingAttr) ?? "");
            Check("server allows sharing by default", new ServerConfig().AllowSharing, "");
            Check("players share by default", new ClientConfig().ShareNowPlaying, "");
        }

        /// <summary>Sends packets through the limiter with a clock of its own and writes down when what was shown.</summary>
        private static string Shown(params (long at, string title)[] packets)
        {
            long now = 0;
            var timers = new List<(long at, Action run)>();
            var seen = new List<string>();
            var limiter = new SharingLimiter(() => now, (run, ms) => timers.Add((now + ms, run)), (uid, p) => seen.Add(now + ":" + (p?.Title ?? "-")));
            for (int i = 0; now <= 2000; now += 10)
            {
                foreach (var t in timers.Where(t => t.at <= now).ToList()) { timers.Remove(t); t.run(); }
                for (; i < packets.Length && packets[i].at <= now; i++) limiter.Received("uid", new NowPlayingPacket { Title = packets[i].title });
            }
            return string.Join(" ", seen);
        }

        // ---------------- HTTP against a fake YouTube Music app ----------------

        private void RunHttpTests()
        {
            using var fake = new FakeYtm();
            Add($"INFO fake YouTube Music API on {fake.Url}");

            using (var y = new YtmClient("127.0.0.1", fake.Port, ""))
            {
                YtmResponse r = Wait(y.Song());
                Check("without a token the app answers 401", r.Status == 401 && r.ToStatus() == YtmStatus.NeedsAuth, $"{r.Status} {r.Error}");

                r = Wait(y.Authorize(5000));
                Check("connect: token received", r.Ok && y.Token == FakeYtm.Token, $"{r.Status} token={y.Token}");
                Check("connect used our client id", fake.AuthIds.Contains(YtmClient.ClientId), string.Join(",", fake.AuthIds));

                r = Wait(y.Song());
                SongInfo s = r.Ok ? YtmJson.ParseSong(r.Body) : null;
                Check("song read with the token", s?.Title == "Bohemian Rhapsody" && s.IsPaused == false, $"{r.Status} {r.Body}");

                r = Wait(y.TogglePlay());
                s = YtmJson.ParseSong(Wait(y.Song()).Body);
                Check("play/pause toggles", r.Status == 204 && s?.IsPaused == true, $"{r.Status} paused={s?.IsPaused}");

                r = Wait(y.SetVolume(150));
                int vol = YtmJson.ParseVolume(Wait(y.Volume()).Body, out _);
                Check("volume capped at 100 and read back", r.Ok && fake.Volume == 100 && vol == 100, $"{r.Status} {fake.Volume} {vol}");

                r = Wait(y.GoForward(10));
                Check("seek forward sends seconds", r.Ok && fake.Calls.Contains("go-forward:10"), string.Join(" ", fake.Calls));

                r = Wait(y.PlayNow("dQw4w9WgXcQ"));
                Check("play a link: queued after the current song, then skipped to it",
                    r.Ok && fake.Calls.Contains("queue:dQw4w9WgXcQ:INSERT_AFTER_CURRENT_VIDEO") && fake.Calls.Last() == "next",
                    string.Join(" ", fake.Calls));

                r = Wait(y.Search("bohemian"));
                Check("search: top result", r.Ok && YtmJson.FirstVideoIdInSearch(r.Body) == "fJ9rUzIMcZQ", $"{r.Status}");

                r = Wait(y.SwitchRepeat());
                string rep = YtmJson.ParseRepeat(Wait(y.RepeatMode()).Body);
                Check("repeat switches", r.Ok && rep == "ALL", rep ?? "null");

                fake.NothingPlaying = true;
                r = Wait(y.Song());
                Check("nothing playing = 204", r.Status == 204 && r.ToStatus() == YtmStatus.Connected && YtmJson.ParseSong(r.Body) == null, $"{r.Status}");

                fake.Deny = true;
                r = Wait(new YtmClient("127.0.0.1", fake.Port, "").Authorize(5000));
                Check("app says no = denied", r.Status == 403 && r.ToStatus() == YtmStatus.Denied, $"{r.Status}");
            }

            int closed = FreePort();
            using (var off = new YtmClient("127.0.0.1", closed, ""))
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                YtmResponse r = Wait(off.Song());
                Check("app not running = offline, quickly", r.Status == -1 && r.ToStatus() == YtmStatus.Offline && sw.ElapsedMilliseconds < 3000,
                    $"{r.Status} in {sw.ElapsedMilliseconds} ms: {r.Error}");
            }
        }

        private static YtmResponse Wait(Task<YtmResponse> t) => t.Wait(10000) ? t.Result : new YtmResponse { Status = -2, Error = "test timeout" };

        internal static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        // ---------------- helpers ----------------

        private static ItemStack FindOutputStack(object recipe)
        {
            foreach (string outName in new[] { "Output", "Outputs" })
            {
                object output = Member(recipe, outName);
                if (output is IEnumerable list && !(output is string))
                {
                    foreach (object o in list) { output = o; break; }
                }
                foreach (string stackName in new[] { "ResolvedItemstack", "ResolvedItemStack", "Resolved" })
                {
                    if (Member(output, stackName) is ItemStack s) return s;
                }
            }
            return null;
        }

        private static object Member(object obj, string name)
        {
            if (obj == null) return null;
            const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            for (Type t = obj.GetType(); t != null; t = t.BaseType)
            {
                PropertyInfo p = t.GetProperty(name, F);
                if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(obj);
                FieldInfo f = t.GetField(name, F);
                if (f != null) return f.GetValue(obj);
            }
            foreach (Type i in obj.GetType().GetInterfaces())
            {
                PropertyInfo p = i.GetProperty(name);
                if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(obj);
            }
            return null;
        }

        private void Guard(string what, Action action)
        {
            try { action(); }
            catch (Exception e) { Fail(what, "exception: " + e); }
        }

        private void Check(string name, bool ok, string detail)
        {
            if (ok) Pass(name); else Fail(name, detail);
        }

        private void Pass(string name)
        {
            passed++;
            Add("PASS " + name);
        }

        private void Fail(string name, string detail)
        {
            failed++;
            Add($"FAIL {name}: {detail}");
        }

        private void Add(string line)
        {
            lines.Add(line);
            log.Notification("[selftest] " + line);
        }

        private void Finish()
        {
            if (finished) return;
            finished = true;
            Add($"DONE {passed} passed, {failed} failed (game {GameVersion.OverallVersion})");
            try
            {
                string dir = Path.Combine(GamePaths.DataPath, "ModData", M);
                Directory.CreateDirectory(dir);
                File.WriteAllLines(Path.Combine(dir, "selftest.txt"), lines);
            }
            catch (Exception e)
            {
                log.Error("[selftest] could not write selftest.txt: {0}", e);
            }
        }
    }

    /// <summary>
    /// A tiny stand-in for the YouTube Music app's API Server plugin, for the self-test only.
    /// Same routes, auth rule (Bearer token after POST /auth/{id}) and status codes as the real app.
    /// </summary>
    internal sealed class FakeYtm : IDisposable
    {
        public const string Token = "fake-token-123";
        private readonly HttpListener listener = new HttpListener();
        private readonly CancellationTokenSource cts = new CancellationTokenSource();
        public readonly int Port;
        public string Url => $"http://127.0.0.1:{Port}/";

        public readonly List<string> AuthIds = new List<string>();
        public readonly List<string> Calls = new List<string>();
        public volatile bool NothingPlaying, Deny;
        public volatile int Volume = 50;
        private volatile bool paused;
        private volatile string repeat = "NONE";

        public FakeYtm()
        {
            Port = SelfTest.FreePort();
            listener.Prefixes.Add(Url);
            listener.Start();
            Task.Run(Loop);
        }

        private async Task Loop()
        {
            while (!cts.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync().ConfigureAwait(false); }
                catch (Exception) { return; }
                try { Handle(ctx); }
                catch (Exception) { try { ctx.Response.StatusCode = 500; ctx.Response.Close(); } catch (Exception) { } }
            }
        }

        private void Handle(HttpListenerContext ctx)
        {
            string path = ctx.Request.Url.AbsolutePath;
            string method = ctx.Request.HttpMethod;
            string body = new StreamReader(ctx.Request.InputStream, Encoding.UTF8).ReadToEnd();
            JObject json = null;
            try { if (body.Length > 0) json = JObject.Parse(body); } catch (Exception) { }

            if (method == "POST" && path.StartsWith("/auth/"))
            {
                lock (AuthIds) AuthIds.Add(path.Substring(6));
                if (Deny) { Reply(ctx, 403, null); return; }
                Reply(ctx, 200, "{\"accessToken\":\"" + Token + "\"}");
                return;
            }
            if (ctx.Request.Headers["Authorization"] != "Bearer " + Token) { Reply(ctx, 401, "Unauthorized"); return; }

            string p = path.Replace("/api/v1/", "");
            lock (Calls)
            {
                switch (method + " " + p)
                {
                    case "GET song":
                        if (NothingPlaying) Reply(ctx, 204, null);
                        else Reply(ctx, 200, SongJson("Bohemian Rhapsody", "Queen", paused, 61.5));
                        return;
                    case "POST toggle-play": paused = !paused; Calls.Add("toggle-play"); Reply(ctx, 204, null); return;
                    case "POST next": Calls.Add("next"); Reply(ctx, 204, null); return;
                    case "POST previous": Calls.Add("previous"); Reply(ctx, 204, null); return;
                    case "POST volume":
                        Volume = (int)json["volume"];
                        Calls.Add("volume:" + Volume); Reply(ctx, 204, null); return;
                    case "GET volume": Reply(ctx, 200, "{\"state\":" + Volume + ",\"isMuted\":false}"); return;
                    case "POST go-forward": Calls.Add("go-forward:" + (double)json["seconds"]); Reply(ctx, 204, null); return;
                    case "POST go-back": Calls.Add("go-back:" + (double)json["seconds"]); Reply(ctx, 204, null); return;
                    case "POST queue":
                        Calls.Add($"queue:{json["videoId"]}:{json["insertPosition"]}"); Reply(ctx, 204, null); return;
                    case "POST search": Reply(ctx, 200, SearchJson); return;
                    case "POST switch-repeat":
                        repeat = repeat == "NONE" ? "ALL" : repeat == "ALL" ? "ONE" : "NONE"; Reply(ctx, 204, null); return;
                    case "GET repeat-mode": Reply(ctx, 200, "{\"mode\":\"" + repeat + "\"}"); return;
                    default: Reply(ctx, 404, "Not found"); return;
                }
            }
        }

        private static void Reply(HttpListenerContext ctx, int status, string body)
        {
            ctx.Response.StatusCode = status;
            if (body != null)
            {
                byte[] b = Encoding.UTF8.GetBytes(body);
                ctx.Response.ContentType = "application/json";
                ctx.Response.ContentLength64 = b.Length;
                ctx.Response.OutputStream.Write(b, 0, b.Length);
            }
            ctx.Response.Close();
        }

        public static string SongJson(string title, string artist, bool isPaused, double elapsed) =>
            "{\"title\":\"" + title + "\",\"artist\":\"" + artist + "\",\"views\":1700000000,\"uploadDate\":\"1975-10-31\"," +
            "\"imageSrc\":\"https://example.invalid/a.jpg\",\"isPaused\":" + (isPaused ? "true" : "false") + ",\"songDuration\":354," +
            "\"elapsedSeconds\":" + elapsed.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            ",\"url\":\"https://music.youtube.com/watch?v=fJ9rUzIMcZQ\",\"album\":\"A Night at the Opera\"," +
            "\"videoId\":\"fJ9rUzIMcZQ\",\"playlistId\":\"RDAMVMfJ9rUzIMcZQ\",\"mediaType\":\"AUDIO\"}";

        /// <summary>Shaped like YouTube Music's search answer: an artist card first (no song), then songs.</summary>
        public const string SearchJson =
            "{\"contents\":{\"tabbedSearchResultsRenderer\":{\"tabs\":[{\"tabRenderer\":{\"content\":{\"sectionListRenderer\":{\"contents\":[" +
            "{\"musicCardShelfRenderer\":{\"title\":{\"runs\":[{\"text\":\"Queen\",\"navigationEndpoint\":{\"browseEndpoint\":{\"browseId\":\"UCiMhD4jzUqG-IgPzUmmytRQ\"}}}]}}}," +
            "{\"musicShelfRenderer\":{\"contents\":[{\"musicResponsiveListItemRenderer\":{\"overlay\":{\"musicItemThumbnailOverlayRenderer\":{\"content\":" +
            "{\"musicPlayButtonRenderer\":{\"playNavigationEndpoint\":{\"watchEndpoint\":{\"videoId\":\"fJ9rUzIMcZQ\",\"watchEndpointMusicSupportedConfigs\":{}}}}}}}}}," +
            "{\"musicResponsiveListItemRenderer\":{\"overlay\":{\"musicItemThumbnailOverlayRenderer\":{\"content\":" +
            "{\"musicPlayButtonRenderer\":{\"playNavigationEndpoint\":{\"watchEndpoint\":{\"videoId\":\"2ZBtPf7FOoM\"}}}}}}}}]}}]}}}}]}}}";

        public void Dispose()
        {
            cts.Cancel();
            try { listener.Stop(); listener.Close(); } catch (Exception) { }
        }
    }
}
