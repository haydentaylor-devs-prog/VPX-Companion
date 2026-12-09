// Checks the monitor rules, the watcher rules and settings with made-up data, then
// stretches and restores a test window this program creates itself.
// "live" as the first argument also stretches the real WoW: Forever window.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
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
            Console.WriteLine("Settings");
            SettingsRoundTrip();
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

        static void TestWindow()
        {
            Rectangle main = Screen.PrimaryScreen.Bounds;
            var form = new Form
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
                string error = SpanEngine.Stretch(h, target);
                Check("game window stretched to " + target, error == null, error ?? "");
            }
        }
    }
}
