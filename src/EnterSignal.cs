using System;
using System.Collections.Generic;

namespace VPXCompanion
{
    // An early sign that the player clicked Enter World. The world connection only
    // appears a few seconds after the game has built its interface, and resizing the
    // window after that leaves some text oversized until a reload. But the game saves
    // WTF\Config.wtf the moment Enter World is clicked, about 5 seconds before it
    // builds the interface (measured 2026-12-10). So a Config.wtf save counts as
    // entering the world when, and only when:
    //  - the window is currently placed for character select, and
    //  - the game has had exactly one game-server connection for at least Steady
    //    (logged in and sitting at character select). At the login screen it has none;
    //    on arriving at character select after logging in, the game also saves
    //    Config.wtf, but the connection count changed moments before, so that's ignored.
    // If the world connection doesn't follow within Timeout, it was something else and
    // the window goes back to character select. While the world connection is there
    // but not yet trusted (WorldState.EnterDelay), Renew keeps the signal alive.
    public sealed class EnterSignal
    {
        public TimeSpan Timeout = TimeSpan.FromSeconds(30);
        public TimeSpan Steady = TimeSpan.FromSeconds(3);

        readonly Dictionary<IntPtr, DateTime> since = new Dictionary<IntPtr, DateTime>();

        // Config.wtf was saved. Returns true if it counts as entering the world.
        public bool ConfigSaved(IntPtr window, bool placedForCharacterSelect, int connections, TimeSpan connectionsUnchangedFor, DateTime now)
        {
            if (!placedForCharacterSelect || connections != 1 || connectionsUnchangedFor < Steady) return false;
            since[window] = now;
            return true;
        }

        // True while the window should count as in the world because of a recent signal.
        public bool Entering(IntPtr window, DateTime now)
        {
            DateTime t;
            if (!since.TryGetValue(window, out t)) return false;
            if (now - t < Timeout) return true;
            since.Remove(window);
            return false;
        }

        // The world connection is there but not trusted yet: keep the signal alive.
        public void Renew(IntPtr window, DateTime now)
        {
            if (since.ContainsKey(window)) since[window] = now;
        }

        // In the world for sure (or the window closed): the signal is no longer needed.
        public void Clear(IntPtr window)
        {
            since.Remove(window);
        }
    }
}
