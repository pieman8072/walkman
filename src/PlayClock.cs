using System;

namespace Walkman
{
    /// <summary>
    /// The Walkman's own play-position clock. Pear Desktop's reported position can be stale (it only moves on
    /// play/pause and song changes until the app restarts with the API Server on), so the clock runs on its own while
    /// playing and only jumps to the app's value when that value really changed (a seek, a fresh report) and
    /// disagrees by more than a moment. Pure logic on millisecond timestamps (self-tested).
    /// </summary>
    public class PlayClock
    {
        private double anchorElapsed;
        private long anchorMs;
        private bool paused = true;
        private double duration;
        private string songKey;
        private double lastReported = -1;

        public const double JumpThreshold = 2.5;

        public void Update(string songKey, double reported, bool isPaused, double duration, long nowMs)
        {
            this.duration = duration;
            bool newSong = songKey != this.songKey;
            bool reportMoved = Math.Abs(reported - lastReported) > 0.01;
            double predicted = At(nowMs);
            if (newSong)
            {
                Anchor(reported, nowMs);
            }
            else if (reportMoved && Math.Abs(reported - predicted) > (isPaused || paused ? 0.6 : JumpThreshold))
            {
                Anchor(reported, nowMs);
            }
            else if (isPaused != paused)
            {
                // play/pause flips: the app reports the exact position with that event
                Anchor(reportMoved ? reported : predicted, nowMs);
            }
            this.songKey = songKey;
            paused = isPaused;
            lastReported = reported;
        }

        private void Anchor(double elapsed, long nowMs)
        {
            anchorElapsed = Math.Max(0, elapsed);
            anchorMs = nowMs;
        }

        /// <summary>Seconds into the song at <paramref name="nowMs"/>.</summary>
        public double At(long nowMs)
        {
            double e = anchorElapsed + (paused ? 0 : (nowMs - anchorMs) / 1000.0);
            return duration > 0 ? Math.Min(e, duration) : e;
        }

        public void Reset()
        {
            songKey = null;
            lastReported = -1;
            paused = true;
            anchorElapsed = 0;
        }
    }
}
