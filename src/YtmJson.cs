using System;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Walkman
{
    /// <summary>The current song as the app reports it (GET /api/v1/song).</summary>
    public class SongInfo
    {
        public string Title = "";
        public string Artist = "";
        public string Album = "";
        public string VideoId = "";
        public double Duration;
        public double Elapsed;
        public bool IsPaused = true;

        public bool SameSongAs(SongInfo o) => o != null && o.VideoId == VideoId && o.Title == Title;
    }

    /// <summary>Parsing of the app's JSON answers and of links typed into the Walkman. Pure functions (self-tested).</summary>
    public static class YtmJson
    {
        private static JObject Obj(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JToken.Parse(json) as JObject; }
            catch (Exception) { return null; }
        }

        public static string ParseToken(string json) => Obj(json)?["accessToken"]?.Type == JTokenType.String
            ? (string)Obj(json)["accessToken"] : null;

        /// <summary>Null when nothing is playing (the app answers 204 with no body) or the JSON is unusable.</summary>
        public static SongInfo ParseSong(string json)
        {
            JObject o = Obj(json);
            if (o == null) return null;
            var s = new SongInfo
            {
                Title = Str(o, "title"),
                Artist = Str(o, "artist"),
                Album = Str(o, "album"),
                VideoId = Str(o, "videoId"),
                Duration = Num(o, "songDuration"),
                Elapsed = Num(o, "elapsedSeconds"),
                IsPaused = o["isPaused"]?.Type == JTokenType.Boolean ? (bool)o["isPaused"] : true
            };
            if (s.Title.Length == 0 && s.VideoId.Length == 0) return null;
            return s;
        }

        /// <summary>GET /volume: {"state": 0..100, "isMuted": bool}. Volume -1 when unknown.</summary>
        public static int ParseVolume(string json, out bool muted)
        {
            JObject o = Obj(json);
            muted = o?["isMuted"]?.Type == JTokenType.Boolean && (bool)o["isMuted"];
            JToken t = o?["state"];
            if (t == null || (t.Type != JTokenType.Integer && t.Type != JTokenType.Float)) return -1;
            return (int)Math.Round(Math.Clamp((double)t, 0, 100));
        }

        /// <summary>
        /// Pear Desktop answers {"state":0,"isMuted":false} when it isn't tracking the volume (the API Server plugin was
        /// turned on after the player loaded, until the app restarts). So an unmuted 0 is only believed when the Walkman
        /// knows nothing better; otherwise the last known volume stays. Returns -1 for "no volume known".
        /// </summary>
        public static int TrustedVolume(int reported, bool muted, int lastKnown)
        {
            if (reported < 0) return lastKnown;
            if (reported == 0 && !muted && lastKnown > 0) return lastKnown;
            return reported;
        }

        /// <summary>GET /shuffle: {"state": bool|null}.</summary>
        public static bool? ParseShuffle(string json)
        {
            JToken t = Obj(json)?["state"];
            return t?.Type == JTokenType.Boolean ? (bool)t : (bool?)null;
        }

        /// <summary>GET /repeat-mode: {"mode": "NONE"|"ALL"|"ONE"|null}.</summary>
        public static string ParseRepeat(string json)
        {
            JToken t = Obj(json)?["mode"];
            return t?.Type == JTokenType.String ? (string)t : null;
        }

        /// <summary>GET /like-state: {"state": "LIKE"|"DISLIKE"|"INDIFFERENT"|null}.</summary>
        public static string ParseLike(string json)
        {
            JToken t = Obj(json)?["state"];
            return t?.Type == JTokenType.String ? (string)t : null;
        }

        private static readonly Regex IdRx = new Regex("^[A-Za-z0-9_-]{11}$");
        /// <summary>
        /// Eleven characters that are plainly words ("Radioactive", "rock-n-roll", "Summertime1", "99-problems"), not an id:
        /// real ids mix capitals and digits. About 1 real id in 1400 looks like this too: it is searched for, and its link always works.
        /// </summary>
        private const string Word = "(?:(?:[A-Z]?[a-z]+|[A-Z]+)[0-9]*|[0-9]+)";
        private static readonly Regex WordRx = new Regex("^" + Word + "(?:-" + Word + ")*$");
        private static readonly Regex VParamRx = new Regex(@"[?&]v=([A-Za-z0-9_-]{11})(?:[&#]|$)");
        private static readonly Regex PathIdRx = new Regex(@"(?:youtu\.be/|/shorts/|/embed/|/live/)([A-Za-z0-9_-]{11})(?:[?&#/]|$)");

        /// <summary>
        /// The video id in a YouTube / YouTube Music link (watch?v=, youtu.be/, shorts/, embed/) or a bare 11-character id.
        /// Null for anything else, e.g. a playlist link without a song or plain search words.
        /// </summary>
        public static string ParseVideoId(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            string s = input.Trim();
            if (IdRx.IsMatch(s)) return WordRx.IsMatch(s) ? null : s;
            if (!s.Contains("youtu")) return null;
            Match m = VParamRx.Match(s);
            if (m.Success) return m.Groups[1].Value;
            m = PathIdRx.Match(s);
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>True for text that looks like a link (so it is never sent to search).</summary>
        public static bool LooksLikeLink(string input) =>
            input != null && (input.Contains("://") || input.Contains("youtu.be") || input.Contains("youtube.com"));

        /// <summary>
        /// The first song in a POST /search answer (YouTube Music's own search result JSON, passed through by the app):
        /// the first watchEndpoint.videoId in document order, which is the top result's play button.
        /// </summary>
        public static string FirstVideoIdInSearch(string json)
        {
            JToken root;
            try { root = JToken.Parse(json ?? ""); }
            catch (Exception) { return null; }
            foreach (JToken t in root.SelectTokens("$..watchEndpoint.videoId"))
            {
                if (t.Type == JTokenType.String && IdRx.IsMatch((string)t)) return (string)t;
            }
            return null;
        }

        public static string FormatTime(double seconds)
        {
            if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
            int s = (int)seconds;
            return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
        }

        private static string Str(JObject o, string key) => o[key]?.Type == JTokenType.String ? ((string)o[key]).Trim() : "";

        private static double Num(JObject o, string key)
        {
            JToken t = o[key];
            return t != null && (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) ? (double)t : 0;
        }
    }
}
