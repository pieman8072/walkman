using System;
using System.Collections.Generic;
using System.Text;
using ProtoBuf;
using Vintagestory.API.Common.Entities;

namespace Walkman
{
    /// <summary>Client to server: what this player is listening to. Title null = stop sharing.</summary>
    [ProtoContract(ImplicitFields = ImplicitFields.AllFields)]
    public class NowPlayingPacket
    {
        public string Title;
        public string Artist;
    }

    /// <summary>
    /// Server side: at most four songs a second from one player. A song that comes too soon waits for its turn instead of
    /// being thrown away, so what the others see is always the last thing the player sent: clients send a song only once,
    /// so a lost one stayed hidden until the next. Clearing the line is never held back.
    /// </summary>
    public class SharingLimiter
    {
        public const int GapMs = 250;

        private readonly Func<long> clock;
        private readonly Action<Action, int> later;
        private readonly Action<string, NowPlayingPacket> show;
        private readonly Dictionary<string, long> lastMs = new Dictionary<string, long>();
        /// <summary>Players with a timer running and the song it will show (null = cleared in the meantime).</summary>
        private readonly Dictionary<string, NowPlayingPacket> waiting = new Dictionary<string, NowPlayingPacket>();

        /// <param name="clock">Milliseconds now.</param>
        /// <param name="later">Runs something after so many milliseconds.</param>
        /// <param name="show">Shows (or clears) the line of the player with this uid.</param>
        public SharingLimiter(Func<long> clock, Action<Action, int> later, Action<string, NowPlayingPacket> show)
        {
            this.clock = clock;
            this.later = later;
            this.show = show;
        }

        public void Received(string uid, NowPlayingPacket packet)
        {
            bool timer = waiting.ContainsKey(uid);
            if (packet?.Title == null)
            {
                if (timer) waiting[uid] = null;
                show(uid, null);
                return;
            }
            long wait = lastMs.TryGetValue(uid, out long last) ? last + GapMs - clock() : 0;
            if (!timer && wait <= 0)
            {
                lastMs[uid] = clock();
                show(uid, packet);
                return;
            }
            waiting[uid] = packet;
            if (!timer) later(() => ShowWaiting(uid), (int)wait);
        }

        private void ShowWaiting(string uid)
        {
            if (!waiting.Remove(uid, out NowPlayingPacket packet) || packet == null) return;
            lastMs[uid] = clock();
            show(uid, packet);
        }

        public void Forget(string uid)
        {
            lastMs.Remove(uid);
            waiting.Remove(uid);
        }
    }

    public static class NowPlaying
    {
        public const int MaxLength = 80;

        /// <summary>
        /// Makes text from the YouTube Music app safe to show in the game: no control characters, no &lt; or &gt;
        /// (the game reads them as tags), trimmed and cut to <paramref name="max"/> characters.
        /// </summary>
        public static string Clean(string s, int max = MaxLength)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (char.IsControl(c)) sb.Append(' ');
                else if (c == '<') sb.Append('(');
                else if (c == '>') sb.Append(')');
                else sb.Append(c);
            }
            string r = sb.ToString().Trim();
            while (r.Contains("  ")) r = r.Replace("  ", " ");
            if (r.Length > max) r = r.Substring(0, max - 1).TrimEnd() + "…";
            return r;
        }

        /// <summary>The line other players see, or null when there is nothing to share.</summary>
        public static string LineFor(NowPlayingPacket p)
        {
            if (p == null) return null;
            string title = Clean(p.Title);
            if (title.Length == 0) return null;
            string artist = Clean(p.Artist);
            return artist.Length == 0 ? title : title + " - " + artist;
        }

        /// <summary>Server side: set or clear the shared line on a player entity (synced to nearby clients).</summary>
        public static void Apply(Entity entity, NowPlayingPacket p)
        {
            if (entity?.WatchedAttributes == null) return;
            string line = LineFor(p);
            string old = entity.WatchedAttributes.GetString(WalkmanModSystem.NowPlayingAttr);
            if (line == old) return;
            if (line == null)
            {
                entity.WatchedAttributes.RemoveAttribute(WalkmanModSystem.NowPlayingAttr);
                entity.WatchedAttributes.MarkPathDirty(WalkmanModSystem.NowPlayingAttr);
            }
            else
            {
                entity.WatchedAttributes.SetString(WalkmanModSystem.NowPlayingAttr, line);
            }
        }
    }
}
