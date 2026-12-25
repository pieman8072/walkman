using System;
using System.Threading.Tasks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;

namespace Walkman
{
    /// <summary>ModConfig/walkman-client.json on each player's own PC. Changed from the Walkman's menu.</summary>
    public class ClientConfig
    {
        /// <summary>Where the YouTube Music app's API Server plugin listens (its default is port 26538).</summary>
        public string Host { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 26538;

        /// <summary>Access token the app gave the Walkman when it was allowed (Connect button).</summary>
        public string Token { get; set; } = "";

        /// <summary>Show nearby players the song while it plays (on by default, switch in the Walkman's menu).</summary>
        public bool ShareNowPlaying { get; set; } = true;

        /// <summary>Show the song at the top of the screen while the Walkman is in your hand.</summary>
        public bool ShowHudWhenHeld { get; set; } = true;

        /// <summary>Show it whenever a Walkman is anywhere in the hotbar or backpack, not only in your hand.</summary>
        public bool ShowHudAlways { get; set; } = false;

        /// <summary>Last volume the Walkman knew (0-100, -1 = never), shown until the app reports a real one.</summary>
        public int LastVolume { get; set; } = -1;
    }

    /// <summary>
    /// Client side of the Walkman: polls the YouTube Music app in the background while the player carries a Walkman,
    /// runs the commands from the item, the menu and the hotkeys, shares the song with nearby players and drives the HUD.
    /// Network calls never run on the main thread; their results come back via EnqueueMainThreadTask.
    /// </summary>
    public class WalkmanClient : IDisposable
    {
        private readonly ICoreClientAPI capi;
        private readonly Mod mod;
        private const string ConfigFile = "walkman-client.json";

        public ClientConfig Config { get; private set; } = new ClientConfig();
        public YtmClient Ytm { get; private set; }

        // ---- state (main thread only) ----
        public YtmStatus Status { get; private set; } = YtmStatus.Unknown;
        public SongInfo Song { get; private set; }
        public long SongReceivedMs { get; private set; }
        public int Volume { get; private set; } = -1;
        public bool Muted { get; private set; }
        public bool? Shuffle { get; private set; }
        public string Repeat { get; private set; }
        public string Like { get; private set; }
        public string Message { get; private set; } = "";
        public bool Connecting { get; private set; }

        /// <summary>Fired on the main thread whenever anything above changes.</summary>
        public event Action Changed;

        private bool polling;
        private int pollCount;
        private long lastPollMs = -100000;
        private long pollSoonAt = -1;
        private int pendingVolume = -1;
        private string sharedLine;
        private bool disposed;
        private long tickId, hudTickId;

        private readonly PlayClock clock = new PlayClock();
        private GuiDialogWalkman dialog;
        private HudWalkman hud;

        public WalkmanClient(ICoreClientAPI capi, Mod mod)
        {
            this.capi = capi;
            this.mod = mod;
        }

        public void Start()
        {
            try { Config = capi.LoadModConfig<ClientConfig>(ConfigFile) ?? new ClientConfig(); }
            catch (Exception e)
            {
                mod.Logger.Warning("Could not read ModConfig/{0}, using the defaults: {1}", ConfigFile, e.Message);
                Config = new ClientConfig();
                KeepUnreadableConfig();
            }
            SaveConfig();
            Volume = Config.LastVolume;
            Ytm = new YtmClient(Config.Host, Config.Port, Config.Token);

            RegisterHotkeys();
            tickId = capi.Event.RegisterGameTickListener(OnTick, 250);
            hudTickId = capi.Event.RegisterGameTickListener(_ => UpdateHud(), 200);
        }

        /// <summary>The Walkman saves its settings by itself, so a file it can't read is put aside first (address and token are in it).</summary>
        private void KeepUnreadableConfig()
        {
            try
            {
                string path = System.IO.Path.Combine(GamePaths.ModConfig, ConfigFile);
                if (System.IO.File.Exists(path)) System.IO.File.Copy(path, path + ".unreadable", true);
            }
            catch (Exception e) { mod.Logger.Warning("Could not keep a copy of ModConfig/{0}: {1}", ConfigFile, e.Message); }
        }

        public void SaveConfig()
        {
            try { capi.StoreModConfig(Config, ConfigFile); }
            catch (Exception e) { mod.Logger.Warning("Could not save ModConfig/{0}: {1}", ConfigFile, e.Message); }
        }

        // ---------------- carrying ----------------

        private static bool IsWalkman(ItemSlot slot) => slot?.Itemstack?.Collectible is ItemWalkman;

        public bool IsHeld => IsWalkman(capi.World?.Player?.InventoryManager?.ActiveHotbarSlot);

        /// <summary>A Walkman in the hotbar or the backpack.</summary>
        public bool IsCarried
        {
            get
            {
                IPlayerInventoryManager inv = capi.World?.Player?.InventoryManager;
                if (inv == null) return false;
                foreach (string name in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName })
                {
                    IInventory i = inv.GetOwnInventory(name);
                    if (i == null) continue;
                    foreach (ItemSlot s in i)
                        if (IsWalkman(s)) return true;
                }
                return false;
            }
        }

        public bool DialogOpen => dialog?.IsOpened() == true;

        // ---------------- polling ----------------

        private void OnTick(float dt)
        {
            if (disposed) return;
            bool active = IsCarried || DialogOpen;
            if (!active)
            {
                UpdateSharing(false);
                return;
            }
            long now = capi.ElapsedMilliseconds;

            if (pendingVolume >= 0)
            {
                int v = pendingVolume;
                pendingVolume = -1;
                if (Config.LastVolume != v) { Config.LastVolume = v; SaveConfig(); }
                Run(y => y.SetVolume(v), null, false);
            }

            long interval = Status == YtmStatus.Offline || Status == YtmStatus.NeedsAuth || Status == YtmStatus.Denied ? 5000 : 1000;
            bool due = now - lastPollMs >= interval || (pollSoonAt >= 0 && now >= pollSoonAt);
            if (!due || polling || Connecting) return;
            pollSoonAt = -1;
            lastPollMs = now;
            polling = true;
            bool full = pollCount++ % 3 == 0 || DialogOpen;
            YtmClient y0 = Ytm;
            Task.Run(() => PollAsync(y0, full));
        }

        private async Task PollAsync(YtmClient y, bool full)
        {
            YtmResponse song = default, vol = default, shuf = default, rep = default, like = default;
            try
            {
                song = await y.Song().ConfigureAwait(false);
                if (full && song.Status >= 200 && song.Status < 300)
                {
                    vol = await y.Volume().ConfigureAwait(false);
                    shuf = await y.ShuffleState().ConfigureAwait(false);
                    rep = await y.RepeatMode().ConfigureAwait(false);
                    like = await y.LikeState().ConfigureAwait(false);
                }
            }
            catch (Exception e)
            {
                song = new YtmResponse { Status = -1, Error = e.Message };
            }
            capi.Event.EnqueueMainThreadTask(() => ApplyPoll(y, song, full, vol, shuf, rep, like), "walkman-poll");
        }

        private void ApplyPoll(YtmClient y, YtmResponse song, bool full, YtmResponse vol, YtmResponse shuf, YtmResponse rep, YtmResponse like)
        {
            polling = false;
            if (disposed || y != Ytm) return;
            YtmStatus st = song.ToStatus();
            if (st != Status && st == YtmStatus.Offline)
                mod.Logger.Debug("YouTube Music app not reachable at {0}: {1}", y.BaseUrl, song.Error);
            Status = st;
            if (st == YtmStatus.Connected)
            {
                SongInfo s = song.Status == 204 ? null : YtmJson.ParseSong(song.Body);
                Song = s;
                SongReceivedMs = capi.ElapsedMilliseconds;
                if (s == null) clock.Reset();
                else clock.Update(s.VideoId + "|" + s.Title, s.Elapsed, s.IsPaused, s.Duration, SongReceivedMs);
                if (full)
                {
                    if (vol.Ok)
                    {
                        int v = YtmJson.TrustedVolume(YtmJson.ParseVolume(vol.Body, out bool m), m, Config.LastVolume);
                        Muted = m;
                        if (v >= 0 && pendingVolume < 0)
                        {
                            Volume = v;
                            if (v != Config.LastVolume) { Config.LastVolume = v; SaveConfig(); }
                        }
                    }
                    if (shuf.Ok) Shuffle = YtmJson.ParseShuffle(shuf.Body);
                    if (rep.Ok) Repeat = YtmJson.ParseRepeat(rep.Body);
                    if (like.Ok) Like = YtmJson.ParseLike(like.Body);
                }
            }
            else
            {
                Song = null;
            }
            UpdateSharing(IsCarried);
            Changed?.Invoke();
        }

        /// <summary>Seconds into the current song, moving on between polls while it plays.</summary>
        public double ElapsedNow => Song == null ? 0 : clock.At(capi.ElapsedMilliseconds);

        // ---------------- commands ----------------

        /// <summary>Runs a command against the app in the background, then shows its outcome and polls again soon.</summary>
        public void Run(System.Func<YtmClient, Task<YtmResponse>> action, string doneLangKey, bool needsSong = false)
        {
            if (disposed) return;
            if (Status != YtmStatus.Connected && Status != YtmStatus.Unknown)
            {
                SetMessage(StatusText());
                return;
            }
            if (needsSong && Song == null)
            {
                SetMessage(Lang.Get("walkman:msg-nothing-playing"));
                return;
            }
            YtmClient y = Ytm;
            Task.Run(async () =>
            {
                YtmResponse r;
                try { r = await action(y).ConfigureAwait(false); }
                catch (Exception e) { r = new YtmResponse { Status = -1, Error = e.Message }; }
                capi.Event.EnqueueMainThreadTask(() =>
                {
                    if (disposed || y != Ytm) return;
                    if (r.Ok)
                    {
                        if (doneLangKey != null) SetMessage(Lang.Get(doneLangKey));
                    }
                    else
                    {
                        Status = r.ToStatus();
                        SetMessage(r.Status < 0 || r.Status == 401 || r.Status == 403 ? StatusText() : Lang.Get("walkman:msg-failed", r.Status));
                    }
                    pollSoonAt = capi.ElapsedMilliseconds + 350;
                }, "walkman-cmd");
            });
        }

        public void TogglePlay() => Run(y => y.TogglePlay(), null);
        public void Next() => Run(y => y.Next(), "walkman:msg-next");
        public void Previous() => Run(y => y.Previous(), "walkman:msg-previous");
        public void SeekBy(double seconds) =>
            Run(y => seconds < 0 ? y.GoBack(-seconds) : y.GoForward(seconds), null, true);
        public void ToggleLike() => Run(y => y.Like(), null, true);
        public void ToggleDislike() => Run(y => y.Dislike(), null, true);
        public void ToggleShuffle() => Run(y => y.Shuffle(), "walkman:msg-shuffled");
        public void SwitchRepeat() => Run(y => y.SwitchRepeat(), null);
        public void ToggleMute() => Run(y => y.ToggleMute(), null);

        public void ChangeVolume(int delta)
        {
            int baseVol = pendingVolume >= 0 ? pendingVolume : Math.Max(0, Volume);
            SetVolume(baseVol + delta);
        }

        /// <summary>Sent on the next tick, so dragging the slider sends at most 4 changes a second.</summary>
        public void SetVolume(int v)
        {
            v = Math.Clamp(v, 0, 100);
            pendingVolume = v;
            Volume = v;
            SetMessage(Lang.Get("walkman:msg-volume", v));
        }

        /// <summary>Plays a song from a link or an id now, or searches YouTube Music for the words and plays the top result.</summary>
        public void PlayFromText(string text, bool queueOnly)
        {
            text = text?.Trim() ?? "";
            if (text.Length == 0) return;
            string id = YtmJson.ParseVideoId(text);
            if (id == null && YtmJson.LooksLikeLink(text))
            {
                SetMessage(Lang.Get("walkman:msg-badlink"));
                return;
            }
            SetMessage(Lang.Get(id != null ? "walkman:msg-loading" : "walkman:msg-searching"));
            Run(async y =>
            {
                string vid = id;
                if (vid == null)
                {
                    YtmResponse s = await y.Search(text).ConfigureAwait(false);
                    if (!s.Ok) return s;
                    vid = YtmJson.FirstVideoIdInSearch(s.Body);
                    if (vid == null) return new YtmResponse { Status = 404 };
                }
                return queueOnly ? await y.AddToQueue(vid).ConfigureAwait(false) : await y.PlayNow(vid).ConfigureAwait(false);
            }, queueOnly ? "walkman:msg-queued" : "walkman:msg-playing-new");
        }

        /// <summary>Asks the app to allow the Walkman (the app shows a dialog on the PC that has to be clicked).</summary>
        public void Connect(string host, int port)
        {
            if (Connecting) return;
            host = string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host.Trim();
            if (port <= 0 || port > 65535) port = 26538;
            if (host != Config.Host || port != Config.Port || Ytm == null)
            {
                Config.Host = host;
                Config.Port = port;
                YtmClient old = Ytm;
                Ytm = new YtmClient(host, port, Config.Token);
                old?.Dispose();
            }
            Connecting = true;
            SetMessage(Lang.Get("walkman:msg-connecting"));
            YtmClient y = Ytm;
            Task.Run(async () =>
            {
                YtmResponse r;
                try { r = await y.Authorize().ConfigureAwait(false); }
                catch (Exception e) { r = new YtmResponse { Status = -1, Error = e.Message }; }
                capi.Event.EnqueueMainThreadTask(() =>
                {
                    Connecting = false;
                    if (disposed || y != Ytm) return;
                    if (r.Ok)
                    {
                        Config.Token = y.Token ?? "";
                        Status = YtmStatus.Connected;
                        SetMessage(Lang.Get("walkman:msg-connected"));
                    }
                    else
                    {
                        Status = r.ToStatus();
                        SetMessage(StatusText());
                    }
                    SaveConfig();
                    pollSoonAt = capi.ElapsedMilliseconds;
                }, "walkman-auth");
            });
        }

        public void SetMessage(string msg)
        {
            Message = msg ?? "";
            Changed?.Invoke();
        }

        public string StatusText()
        {
            switch (Status)
            {
                case YtmStatus.Offline: return Lang.Get("walkman:status-offline", Config.Host, Config.Port);
                case YtmStatus.NeedsAuth: return Lang.Get("walkman:status-needsauth");
                case YtmStatus.Denied: return Lang.Get("walkman:status-denied");
                case YtmStatus.Connected: return Song == null ? Lang.Get("walkman:msg-nothing-playing") : Lang.Get("walkman:status-connected");
                default: return Lang.Get("walkman:status-unknown");
            }
        }

        /// <summary>One line for the item tooltip and the HUD: "Playing: Title - Artist" etc.</summary>
        public string NowPlayingLine()
        {
            if (Status != YtmStatus.Connected || Song == null) return StatusText();
            string line = NowPlaying.LineFor(new NowPlayingPacket { Title = Song.Title, Artist = Song.Artist }) ?? "";
            return Lang.Get(Song.IsPaused ? "walkman:hud-paused" : "walkman:hud-playing", line);
        }

        // ---------------- sharing with nearby players ----------------

        public void SetSharing(bool on)
        {
            Config.ShareNowPlaying = on;
            SaveConfig();
            UpdateSharing(IsCarried);
            Changed?.Invoke();
        }

        private void UpdateSharing(bool carried)
        {
            string line = null;
            NowPlayingPacket p = null;
            if (carried && Config.ShareNowPlaying && Status == YtmStatus.Connected && Song != null && !Song.IsPaused)
            {
                p = new NowPlayingPacket { Title = Song.Title, Artist = Song.Artist };
                line = NowPlaying.LineFor(p);
            }
            if (line == sharedLine) return;
            IClientNetworkChannel ch = capi.Network.GetChannel(WalkmanModSystem.ChannelName);
            if (ch == null || !ch.Connected) return;
            ch.SendPacket(line == null ? new NowPlayingPacket() : p);
            sharedLine = line;
        }

        // ---------------- GUI, HUD, hotkeys ----------------

        public void OpenDialog()
        {
            if (dialog == null) dialog = new GuiDialogWalkman(capi, this);
            if (!dialog.IsOpened()) dialog.TryOpen();
            pollSoonAt = capi.ElapsedMilliseconds;
        }

        private void UpdateHud()
        {
            if (disposed) return;
            string mine = null, other = null;
            bool show = Config.ShowHudAlways ? IsCarried : Config.ShowHudWhenHeld && IsHeld;
            if (show && !DialogOpen)
            {
                // Two short lines (title / artist + time), each cut to fit the box, so nothing wraps out of it.
                if (Status == YtmStatus.Connected && Song != null)
                {
                    mine = Lang.Get(Song.IsPaused ? "walkman:hud-paused" : "walkman:hud-playing", NowPlaying.Clean(Song.Title, 46));
                    string second = NowPlaying.Clean(Song.Artist, 40);
                    if (Song.Duration > 0)
                        second += (second.Length > 0 ? "   " : "") + YtmJson.FormatTime(ElapsedNow) + " / " + YtmJson.FormatTime(Song.Duration);
                    if (second.Length > 0) mine += "\n" + second;
                }
                else mine = NowPlaying.Clean(StatusText(), 56);
            }
            Entity looked = capi.World?.Player?.CurrentEntitySelection?.Entity;
            if (looked is EntityPlayer ep && ep.EntityId != capi.World.Player.Entity?.EntityId)
            {
                string line = ep.WatchedAttributes?.GetString(WalkmanModSystem.NowPlayingAttr);
                if (!string.IsNullOrEmpty(line))
                    other = NowPlaying.Clean(Lang.Get("walkman:hud-other", ep.Player?.PlayerName ?? ep.GetName(), line), 56);
            }
            if (mine == null && other == null)
            {
                if (hud?.IsOpened() == true) hud.TryClose();
                return;
            }
            if (hud == null) hud = new HudWalkman(capi);
            hud.SetLines(mine, other);
        }

        private void RegisterHotkeys()
        {
            Hotkey("walkmanmenu", GlKeys.Keypad0, () => { OpenDialog(); return true; });
            Hotkey("walkmanplay", GlKeys.Keypad5, () => { TogglePlay(); return true; });
            Hotkey("walkmannext", GlKeys.Keypad6, () => { Next(); return true; });
            Hotkey("walkmanprev", GlKeys.Keypad4, () => { Previous(); return true; });
            Hotkey("walkmanvolup", GlKeys.Keypad8, () => { ChangeVolume(5); return true; });
            Hotkey("walkmanvoldown", GlKeys.Keypad2, () => { ChangeVolume(-5); return true; });
            Hotkey("walkmanlike", GlKeys.Keypad9, () => { ToggleLike(); return true; });
        }

        /// <summary>Hotkeys only do something while a Walkman is in the hotbar or backpack.</summary>
        private void Hotkey(string code, GlKeys key, System.Func<bool> action)
        {
            capi.Input.RegisterHotKey(code, Lang.Get($"walkman:hotkey-{code}"), key, HotkeyType.GUIOrOtherControls);
            capi.Input.SetHotKeyHandler(code, _ =>
            {
                if (!IsCarried) return false;
                return action();
            });
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (tickId != 0) capi.Event.UnregisterGameTickListener(tickId);
            if (hudTickId != 0) capi.Event.UnregisterGameTickListener(hudTickId);
            hud?.TryClose();
            hud?.Dispose();
            dialog?.TryClose();
            dialog?.Dispose();
            Ytm?.Dispose();
        }
    }
}
