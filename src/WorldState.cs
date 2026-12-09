using System;

namespace VPXCompanion
{
    // Smooths the "in the world" signal for one game window. Entering the world counts
    // at once; leaving only counts after LeaveDelay without the world connection, so a
    // brief gap while changing servers doesn't shrink the window during a loading screen.
    public sealed class WorldState
    {
        public TimeSpan LeaveDelay = TimeSpan.FromSeconds(15);

        bool inWorld;
        DateTime? outSince;

        public bool InWorld { get { return inWorld; } }

        public bool Update(bool connectedToWorld, DateTime now)
        {
            if (connectedToWorld)
            {
                inWorld = true;
                outSince = null;
            }
            else if (inWorld)
            {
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
