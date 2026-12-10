using System;

namespace VPXCompanion
{
    // Smooths the "in the world" signal for one game window. Entering only counts after
    // EnterDelay with the world connection (logging in also opens a second connection
    // for a few seconds); leaving only counts after LeaveDelay without it, so a brief
    // gap while changing servers doesn't shrink the window during a loading screen.
    // Entering the world is normally caught earlier by EnterSignal; this is the fallback.
    public sealed class WorldState
    {
        public TimeSpan EnterDelay = TimeSpan.Zero;
        public TimeSpan LeaveDelay = TimeSpan.FromSeconds(3);

        bool inWorld, seen;
        DateTime? outSince, connectedSince;

        public bool InWorld { get { return inWorld; } }

        public bool Update(bool connectedToWorld, DateTime now)
        {
            bool first = !seen;
            seen = true;
            if (connectedToWorld)
            {
                outSince = null;
                if (first) inWorld = true;   // already connected when first seen (VPX Companion started mid-game)
                if (!connectedSince.HasValue) connectedSince = now;
                if (now - connectedSince.Value >= EnterDelay) inWorld = true;
            }
            else
            {
                connectedSince = null;
                if (!inWorld) return false;
                if (!outSince.HasValue) outSince = now;
                else if (now - outSince.Value >= LeaveDelay)
                {
                    inWorld = false;
                    outSince = null;
                }
            }
            return inWorld;
        }
    }
}
