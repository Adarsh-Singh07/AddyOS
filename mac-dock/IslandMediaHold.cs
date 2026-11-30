// While a player switches tracks it briefly reports no session, no title or no timeline. The last track is held
// for a few seconds so the Now Playing card stays where it is until the new one is ready.

using System;

namespace MacDock
{
    static partial class MediaFeed
    {
        const double HoldSeconds = 6;
        static MediaInfo held;
        static MediaTimeline heldTimeline;
        static DateTime heldAt, timelineAt;

        public static MediaInfo Poll()
        {
            MediaInfo now = PollNow();
            DateTime t = DateTime.UtcNow;
            if (now == null)
            {
                if (held == null || (t - heldAt).TotalSeconds >= HoldSeconds) { held = null; return null; }
                Timeline = heldTimeline;
                return held;
            }
            held = now; heldAt = t;
            if (Timeline != null) { heldTimeline = Timeline; timelineAt = t; }
            else if (heldTimeline != null && (t - timelineAt).TotalSeconds < HoldSeconds) Timeline = heldTimeline; // same card height meanwhile
            else heldTimeline = null;
            return now;
        }
    }
}
