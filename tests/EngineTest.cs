// Checks the monitor rules, the watcher rules and settings with made-up data, then
// stretches and restores a test window this program creates itself.
// "live" as the first argument also stretches the real WoW: Forever window.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;

namespace VPXCompanion.Tests
{
    internal static class EngineTest
    {
        static int passed, failed;

        static void Check(string name, bool ok, string detail = "")
        {
            Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + name + (ok || detail == "" ? "" : "  (" + detail + ")"));
            if (ok) passed++; else failed++;
        }

        static Rectangle R(int x, int y, int w, int h) { return new Rectangle(x, y, w, h); }

        [STAThread]
        static int Main(string[] args)
        {
            Console.WriteLine("Monitors");
            Monitors();
            Console.WriteLine("Watcher");
            WatcherRules();
            Console.WriteLine("In the world or at character select");
            WorldRules();
            Connections();
            EnterSignalRules();
            Console.WriteLine("Settings");
            SettingsRoundTrip();
            Console.WriteLine("Keeping windows above the game");
            PinRules();
            PinWindows();
            Console.WriteLine("Test window");
            TestWindow();
            if (args.Length > 0 && args[0] == "live")
            {
                Console.WriteLine("Live game window");
                Live();
            }
            Console.WriteLine(failed == 0 ? "All " + passed + " checks passed." : failed + " of " + (passed + failed) + " checks FAILED.");
            return failed;
        }

        static void Monitors()
        {
            Rectangle main = R(0, 0, 1920, 1080), right = R(1920, 0, 1920, 1080), left = R(-2560, -200, 2560, 1440);

            List<Rectangle> pick = SpanEngine.DefaultSelection(new[] { main, right }, main);
            Check("default is main + right", pick.SequenceEqual(new[] { main, right }));
            Check("union of two 1080p side by side", SpanEngine.Union(pick) == R(0, 0, 3840, 1080));
            Check("nothing hidden when lined up", SpanEngine.HiddenPixels(R(0, 0, 3840, 1080), new[] { main, right }) == 0);

            pick = SpanEngine.DefaultSelection(new[] { left, main }, main);
            Check("default falls back to main + left", pick.SequenceEqual(new[] { left, main }));
            Rectangle both = SpanEngine.Union(pick);
            Check("mixed sizes give a bounding box", both == R(-2560, -200, 4480, 1440), both.ToString());
            Check("mixed sizes report hidden pixels", SpanEngine.HiddenPixels(both, new[] { left, main }) == (long)1920 * 1440 - (long)1920 * 1080);

            pick = SpanEngine.DefaultSelection(new[] { main }, main);
            Check("single monitor picks just the main one", pick.SequenceEqual(new[] { main }));

            Rectangle below = R(1920, 1080, 1920, 1080);
            pick = SpanEngine.DefaultSelection(new[] { main, below }, main);
            Check("a monitor only touching at a corner isn't picked", pick.SequenceEqual(new[] { main }));
        }

        static void WatcherRules()
        {
            var w = new Watcher();
            IntPtr a = new IntPtr(101);
            DateTime t0 = new DateTime(2026, 1, 1, 12, 0, 0);
            bool framed = true, onTarget = false;
            Func<IntPtr, bool> hasFrame = h => framed;
            Func<IntPtr, bool> isOnTarget = h => onTarget;
            int gaveUp = 0;
            w.GaveUp += h => gaveUp++;

            Check("new window waits to settle", w.Due(new[] { a }, hasFrame, isOnTarget, t0).Count == 0);
            Check("reported as waiting", w.Waiting(a));
            Check("due after 4 s", w.Due(new[] { a }, hasFrame, isOnTarget, t0.AddSeconds(4)).Contains(a));

            w.MarkStretched(a, t0.AddSeconds(4));
            framed = false; onTarget = true;
            Check("stretched window isn't due again", w.Due(new[] { a }, hasFrame, isOnTarget, t0.AddSeconds(6)).Count == 0);

            onTarget = false;   // the game resized it right after
            int retries = 0;
            for (int i = 0; i < 5; i++)
            {
                if (w.Due(new[] { a }, hasFrame, isOnTarget, t0.AddSeconds(8 + i)).Count == 1) { retries++; w.MarkStretched(a, t0.AddSeconds(4)); }
            }
            Check("re-stretched at most 3 times", retries == 3, retries.ToString());
            Check("then gives up and says so", gaveUp == 1);
            framed = true;
            Check("given-up window is left alone", w.Due(new[] { a }, hasFrame, isOnTarget, t0.AddSeconds(60)).Count == 0);

            w.MarkStretched(a, t0.AddSeconds(100));   // user pressed Stretch Now
            framed = false; onTarget = false;
            Check("much later, an off-target window is left alone (game's own fullscreen)",
                w.Due(new[] { a }, hasFrame, isOnTarget, t0.AddSeconds(200)).Count == 0);

            framed = true;   // display mode changed back to Windowed: title bar returns
            Check("title bar returning restarts the wait", w.Due(new[] { a }, hasFrame, isOnTarget, t0.AddSeconds(300)).Count == 0);
            Check("and stretches again after settling", w.Due(new[] { a }, hasFrame, isOnTarget, t0.AddSeconds(304)).Contains(a));

            w.LeaveAlone(a, t0.AddSeconds(305));   // user pressed Put Window Back
            Check("put-back window is left alone", w.Due(new[] { a }, hasFrame, isOnTarget, t0.AddSeconds(400)).Count == 0);

            w.Due(new IntPtr[0], hasFrame, isOnTarget, t0.AddSeconds(401));   // game closed
            Check("reopened window is new again", w.Due(new[] { a }, hasFrame, isOnTarget, t0.AddSeconds(402)).Count == 0
                && w.Due(new[] { a }, hasFrame, isOnTarget, t0.AddSeconds(406)).Contains(a));

            var off = new Watcher { Auto = false };
            Check("automatic off: never due", off.Due(new[] { a }, hasFrame, isOnTarget, t0).Count == 0
                && off.Due(new[] { a }, hasFrame, isOnTarget, t0.AddMinutes(5)).Count == 0);
        }

        static void WorldRules()
        {
            var s = new WorldState();
            DateTime t0 = new DateTime(2026, 1, 1, 12, 0, 0);
            Check("starts at character select", !s.Update(false, t0));
            Check("second connection = in the world at once (no delay set)", s.Update(true, t0.AddSeconds(30)));
            Check("a short gap (server change) keeps it in the world", s.Update(false, t0.AddSeconds(31)) && s.Update(false, t0.AddSeconds(33)));
            Check("connection back: still in the world", s.Update(true, t0.AddSeconds(34)));
            s.Update(false, t0.AddSeconds(40));
            Check("3 s without it = back at character select", !s.Update(false, t0.AddSeconds(43)));

            var mid = new WorldState { EnterDelay = TimeSpan.FromSeconds(8) };
            Check("already in the world when first seen: trusted at once", mid.Update(true, t0) && mid.Update(true, t0.AddSeconds(1)));
            var d = new WorldState { EnterDelay = TimeSpan.FromSeconds(8) };
            d.Update(false, t0.AddSeconds(-1));   // first seen at the login screen
            Check("with a delay: the second connection isn't trusted at once", !d.Update(true, t0) && !d.Update(true, t0.AddSeconds(6)));
            Check("the login's brief second connection (6 s) never counts", !d.Update(false, t0.AddSeconds(6.5)) && !d.Update(true, t0.AddSeconds(10)));
            Check("8 s of it = in the world", !d.Update(true, t0.AddSeconds(17)) && d.Update(true, t0.AddSeconds(18)));

            var w = new Watcher();
            IntPtr a = new IntPtr(202);
            Func<IntPtr, bool> noFrame = h => false, framed = h => true, onTarget = h => true;
            w.Due(new[] { a }, framed, onTarget, t0);
            w.MarkStretched(a, t0.AddSeconds(4));
            Check("placed window isn't due", w.Due(new[] { a }, noFrame, onTarget, t0.AddSeconds(60)).Count == 0);
            w.Retarget(a, t0.AddSeconds(61));
            Check("retarget moves it on the next check, no wait", w.Due(new[] { a }, noFrame, onTarget, t0.AddSeconds(61)).Contains(a));
            w.LeaveAlone(a, t0.AddSeconds(62));
            w.Retarget(a, t0.AddSeconds(63));
            Check("retarget doesn't override Put Window Back", w.Due(new[] { a }, noFrame, onTarget, t0.AddSeconds(63)).Count == 0);
        }

        // Real loopback connections owned by this test, counted the way the game's are.
        static void Connections()
        {
            int me = Process.GetCurrentProcess().Id;
            foreach (IPAddress loopback in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
            {
                var listener = new TcpListener(loopback, 0);
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                int before = SpanEngine.CountConnections(me, port);
                var clients = new List<TcpClient>();
                for (int i = 0; i < 2; i++)
                {
                    var c = new TcpClient(loopback.AddressFamily);
                    c.Connect(loopback, port);
                    clients.Add(c);
                    listener.AcceptTcpClient();
                }
                int after = SpanEngine.CountConnections(me, port);
                string kind = loopback.AddressFamily == AddressFamily.InterNetworkV6 ? "IPv6" : "IPv4";
                Check(kind + ": counts this program's 2 connections to a port", before == 0 && after == 2, before + " then " + after);
                Check(kind + ": other programs' connections aren't counted", SpanEngine.CountConnections(me + 999999, port) == 0);
                foreach (TcpClient c in clients) c.Close();
                listener.Stop();
            }
        }

        static void SettingsRoundTrip()
        {
            string path = Path.Combine(Path.GetTempPath(), "VPXCompanionTest", "settings.json");
            if (File.Exists(path)) File.Delete(path);
            Settings fresh = Settings.Load(path);
            Check("defaults target WoW: Forever", fresh.ProcessName == "Wow" && fresh.PathContains == "_forever_" && fresh.AutoStretch);

            fresh.AutoStretch = false;
            fresh.Monitors = new List<int[]> { new[] { 0, 0, 1920, 1080 }, new[] { 1920, 0, 2560, 1440 } };
            fresh.Save(path);
            Settings back = Settings.Load(path);
            Check("settings survive a save and load", !back.AutoStretch && back.Monitors.Count == 2 && back.Monitors[1][2] == 2560);

            File.WriteAllText(path, "{ not json");
            Check("broken file falls back to defaults", Settings.Load(path).AutoStretch);
        }

        static void EnterSignalRules()
        {
            var sig = new EnterSignal();
            IntPtr w = new IntPtr(7);
            DateTime t = new DateTime(2026, 12, 10, 15, 8, 34);
            TimeSpan long_ = TimeSpan.FromSeconds(20), justNow = TimeSpan.FromSeconds(0.1);
            Check("settings save in the world: ignored", !sig.ConfigSaved(w, false, 2, long_, t) && !sig.Entering(w, t));
            Check("settings save on logout (still stretched, 1 connection): ignored", !sig.ConfigSaved(w, false, 1, long_, t));
            Check("settings save at the login screen (no connection): ignored", !sig.ConfigSaved(w, true, 0, long_, t));
            Check("settings save on arriving at character select (count just changed): ignored", !sig.ConfigSaved(w, true, 1, justNow, t));
            Check("settings save at character select: entering the world", sig.ConfigSaved(w, true, 1, long_, t) && sig.Entering(w, t.AddSeconds(1)));
            Check("still entering 29 s later", sig.Entering(w, t.AddSeconds(29)));
            Check("no world connection after 30 s: back to character select", !sig.Entering(w, t.AddSeconds(30)) && !sig.Entering(w, t.AddSeconds(1)));
            sig.ConfigSaved(w, true, 1, long_, t);
            sig.Renew(w, t.AddSeconds(25));
            Check("renewed while the world connection settles", sig.Entering(w, t.AddSeconds(40)));
            sig.Clear(w);
            sig.Renew(w, t.AddSeconds(41));
            Check("renew doesn't start a signal by itself", !sig.Entering(w, t.AddSeconds(41)));
            sig.ConfigSaved(w, true, 1, long_, t);
            sig.Clear(w);
            Check("world connection arrived: signal cleared", !sig.Entering(w, t.AddSeconds(1)));
        }

        static void PinRules()
        {
            Check("game closed: lowered", Pinner.WantRaised(false, true, Foreground.Game) == false);
            Check("game closed, always mode: lowered", Pinner.WantRaised(false, false, Foreground.Game) == false);
            Check("game active: raised", Pinner.WantRaised(true, true, Foreground.Game) == true);
            Check("pinned window active: stays raised", Pinner.WantRaised(true, true, Foreground.Pinned) == true);
            Check("another program active: lowered", Pinner.WantRaised(true, true, Foreground.Other) == false);
            Check("taskbar or Alt+Tab: no change", Pinner.WantRaised(true, true, Foreground.Passing) == null);
            Check("always mode, another program: still raised", Pinner.WantRaised(true, false, Foreground.Other) == true);
            Check("taskbar class counts as passing", Pinner.IsPassingClass("Shell_TrayWnd") && Pinner.IsPassingClass("MultitaskingViewFrame"));
            Check("a browser class does not", !Pinner.IsPassingClass("Chrome_WidgetWin_1"));
        }

        static Form MakeWindow(string title, Rectangle bounds)
        {
            var form = new Form { Text = title, StartPosition = FormStartPosition.Manual, Bounds = bounds };
            form.Show();
            Application.DoEvents();
            return form;
        }

        static void PinWindows()
        {
            Rectangle main = Screen.PrimaryScreen.Bounds;
            Form game = MakeWindow("VPX pin test: game", R(main.X + 60, main.Y + 60, 500, 300));
            Form browser = MakeWindow("VPX pin test: browser", R(main.X + 200, main.Y + 120, 400, 250));
            Form other = MakeWindow("VPX pin test: other", R(main.X + 300, main.Y + 160, 400, 250));
            IntPtr b = browser.Handle;

            var pinner = new Pinner();
            Check("pinning adds the window", pinner.Toggle(b) && pinner.IsPinned(b));
            Check("not on top until raised", !Pinner.IsTopmost(b));
            pinner.Apply(true, game.Handle);
            Application.DoEvents();
            Check("raised: always on top", Pinner.IsTopmost(b) && pinner.Raised);
            Check("game window untouched", !Pinner.IsTopmost(game.Handle));
            pinner.Apply(null, IntPtr.Zero);
            Check("passing window: still on top", Pinner.IsTopmost(b));
            pinner.Apply(false, other.Handle);
            Application.DoEvents();
            Check("lowered: no longer on top", !Pinner.IsTopmost(b) && !pinner.Raised);
            Check("lowered just under the active window", NativeMethods.GetWindow(other.Handle, 2 /* GW_HWNDNEXT */) == b);
            pinner.Apply(true, game.Handle);
            Check("raised again", Pinner.IsTopmost(b));
            Check("unpinning while raised drops on-top", !pinner.Toggle(b) && !Pinner.IsTopmost(b));
            pinner.Toggle(b);
            pinner.Apply(true, game.Handle);
            pinner.UnpinAll();
            Check("unpin all clears on-top and the list", !Pinner.IsTopmost(b) && pinner.Pinned.Count == 0);

            pinner.Toggle(b);
            browser.Close();
            Application.DoEvents();
            Check("closed windows are forgotten", pinner.Prune(NativeMethods.IsWindow) && pinner.Pinned.Count == 0);

            var exclude = new HashSet<IntPtr> { game.Handle };
            List<IntPtr> candidates = Pinner.Candidates(exclude);
            Check("window list offers open windows", candidates.Contains(other.Handle));
            Check("window list leaves out excluded ones", !candidates.Contains(game.Handle));
            Check("root of a window is itself", Pinner.Root(other.Handle) == other.Handle);
            Check("title is read", Pinner.TitleOf(other.Handle) == "VPX pin test: other");
            game.Close();
            other.Close();
        }

        // Counts how often Windows moves, resizes or re-frames the window.
        sealed class CountingForm : Form
        {
            public int Moves;
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x0047 /* WM_WINDOWPOSCHANGED */) Moves++;
                base.WndProc(ref m);
            }
        }

        static void TestWindow()
        {
            Rectangle main = Screen.PrimaryScreen.Bounds;
            var form = new CountingForm
            {
                Text = "VPX Companion test window",
                StartPosition = FormStartPosition.Manual,
                Bounds = R(main.X + 100, main.Y + 100, 640, 400),
            };
            form.Show();
            Application.DoEvents();
            IntPtr h = form.Handle;

            string self = Process.GetCurrentProcess().ProcessName;
            Check("finds its own window by program and folder", SpanEngine.FindGameWindows(self + ".exe", "vpxcompaniontest").Contains(h));
            Check("folder filter excludes other installs", !SpanEngine.FindGameWindows(self, "_forever_").Contains(h));
            Check("starts with a title bar", SpanEngine.HasFrame(h));

            Rectangle target = R(main.X + 200, main.Y + 150, 700, 420);
            string error = SpanEngine.Stretch(h, target);
            Application.DoEvents();
            Check("stretch reports success", error == null, error ?? "");
            Check("title bar removed", !SpanEngine.HasFrame(h));
            Check("covers the target exactly", SpanEngine.WindowRect(h) == target, SpanEngine.WindowRect(h).ToString());
            int moves = form.Moves;
            error = SpanEngine.Stretch(h, target);
            Application.DoEvents();
            Check("already in place: left untouched", error == null && form.Moves == moves, (form.Moves - moves) + " window changes");

            error = SpanEngine.Restore(h, main);
            Application.DoEvents();
            Rectangle now = SpanEngine.WindowRect(h);
            Check("put back reports success", error == null, error ?? "");
            Check("title bar is back", SpanEngine.HasFrame(h));
            Check("normal size on the monitor", main.Contains(now) && now.Width == main.Width * 4 / 5, now.ToString());
            form.Close();
        }

        static void Live()
        {
            List<IntPtr> windows = SpanEngine.FindGameWindows("Wow", "_forever_");
            if (windows.Count == 0) { Console.WriteLine("  (WoW: Forever isn't running, skipped)"); return; }
            List<Rectangle> screens = Screen.AllScreens.Select(s => s.Bounds).ToList();
            Rectangle target = SpanEngine.Union(SpanEngine.DefaultSelection(screens, Screen.PrimaryScreen.Bounds));
            foreach (IntPtr h in windows)
            {
                Console.WriteLine("  window " + h + ": was " + SpanEngine.WindowRect(h) + (SpanEngine.HasFrame(h) ? " with title bar" : " borderless"));
                int world = SpanEngine.CountConnections(SpanEngine.ProcessIdOf(h), 3724);
                Console.WriteLine("  game-server connections: " + world + (world >= 2 ? " (in the world)" : " (login or character select)"));
                string error = SpanEngine.Stretch(h, target);
                Check("game window stretched to " + target, error == null, error ?? "");
            }
        }
    }
}
