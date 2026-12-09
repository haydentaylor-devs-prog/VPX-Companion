using System;
using System.Collections.Generic;
using System.Linq;

namespace VPXCompanion
{
    // Decides when each game window should be stretched. Kept free of Windows calls
    // (they are passed in) so the rules can be tested with fake windows and times.
    //
    //  - A new window is stretched once it has existed for Settle (the game finishes
    //    creating it first).
    //  - Shortly after a stretch, if the game resizes the window again, it is stretched
    //    again, at most MaxRetries times; after that the watcher gives up on it.
    //  - If the game puts its title bar back later (its display mode was changed),
    //    the window counts as new again.
    //  - Windows the user put back to normal, or that failed, are left alone.
    //  - Closed windows are forgotten, so the next launch is stretched again.
    public sealed class Watcher
    {
        sealed class Tracked
        {
            public DateTime Seen;
            public DateTime StretchedAt;
            public bool Done;
            public bool LeftAlone;
            public int Retries;
        }

        public TimeSpan Settle = TimeSpan.FromSeconds(4);
        public TimeSpan Recheck = TimeSpan.FromSeconds(20);
        public int MaxRetries = 3;
        public bool Auto = true;
        public event Action<IntPtr> GaveUp;

        readonly Dictionary<IntPtr, Tracked> windows = new Dictionary<IntPtr, Tracked>();

        public List<IntPtr> Due(IEnumerable<IntPtr> open, Func<IntPtr, bool> hasFrame, Func<IntPtr, bool> onTarget, DateTime now)
        {
            var alive = new HashSet<IntPtr>(open);
            foreach (IntPtr closed in windows.Keys.Where(h => !alive.Contains(h)).ToList()) windows.Remove(closed);

            var due = new List<IntPtr>();
            foreach (IntPtr h in alive)
            {
                Tracked t;
                if (!windows.TryGetValue(h, out t)) windows[h] = t = new Tracked { Seen = now };
                if (t.LeftAlone || !Auto) continue;

                if (t.Done)
                {
                    if (hasFrame(h)) { t.Done = false; t.Seen = now; t.Retries = 0; continue; }
                    if (now - t.StretchedAt < Recheck && !onTarget(h))
                    {
                        if (t.Retries < MaxRetries) { t.Retries++; due.Add(h); }
                        else { t.LeftAlone = true; if (GaveUp != null) GaveUp(h); }
                    }
                    continue;
                }
                if (now - t.Seen >= Settle) due.Add(h);
            }
            return due;
        }

        // True while a window is known but still waiting out Settle.
        public bool Waiting(IntPtr h)
        {
            Tracked t;
            return Auto && windows.TryGetValue(h, out t) && !t.Done && !t.LeftAlone;
        }

        public void MarkStretched(IntPtr h, DateTime now)
        {
            Tracked t = Get(h, now);
            t.Done = true;
            t.LeftAlone = false;
            t.StretchedAt = now;
        }

        // Where the window should go changed (entered the world, or back at character select):
        // move it on the next check, without waiting out Settle again.
        public void Retarget(IntPtr h, DateTime now)
        {
            Tracked t = Get(h, now);
            t.Done = false;
            t.Retries = 0;
            t.Seen = now - Settle;
        }

        // Failed, or the user put it back to normal: no more automatic stretching for this window.
        public void LeaveAlone(IntPtr h, DateTime now)
        {
            Get(h, now).LeftAlone = true;
        }

        Tracked Get(IntPtr h, DateTime now)
        {
            Tracked t;
            if (!windows.TryGetValue(h, out t)) windows[h] = t = new Tracked { Seen = now };
            return t;
        }
    }
}
