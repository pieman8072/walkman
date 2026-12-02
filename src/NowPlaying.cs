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
