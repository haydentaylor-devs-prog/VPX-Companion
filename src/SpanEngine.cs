using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Text;

namespace VPXCompanion
{
    // Everything that touches the game window. It only changes the window's border,
    // size and position, the same as dragging it by hand: no game memory, files or input.
    public static class SpanEngine
    {
        // ---- Monitors ------------------------------------------------------

        // The main monitor plus the one directly to its right (or, failing that, its left).
        public static List<Rectangle> DefaultSelection(IList<Rectangle> screens, Rectangle primary)
        {
            var picked = new List<Rectangle> { primary };
            Rectangle? right = Neighbour(screens, primary, true);
            Rectangle? left = right.HasValue ? null : Neighbour(screens, primary, false);
            if (right.HasValue) picked.Add(right.Value);
            else if (left.HasValue) picked.Insert(0, left.Value);
            return picked;
        }

        static Rectangle? Neighbour(IList<Rectangle> screens, Rectangle primary, bool toTheRight)
        {
            var touching = screens.Where(s =>
                (toTheRight ? s.Left == primary.Right : s.Right == primary.Left)
                && s.Top < primary.Bottom && s.Bottom > primary.Top).ToList();
            if (touching.Count == 0) return null;
            return touching.OrderBy(s => Math.Abs(s.Top - primary.Top)).First();
        }

        public static Rectangle Union(IEnumerable<Rectangle> rects)
        {
            Rectangle? all = null;
            foreach (Rectangle r in rects) all = all.HasValue ? Rectangle.Union(all.Value, r) : r;
            return all ?? Rectangle.Empty;
        }

        // Pixels of the target that no monitor shows (monitors of different heights, or not lined up).
        public static long HiddenPixels(Rectangle target, IEnumerable<Rectangle> screens)
        {
            long shown = 0;
            foreach (Rectangle s in screens)
            {
                Rectangle overlap = Rectangle.Intersect(target, s);
                shown += (long)overlap.Width * overlap.Height;
            }
            return Math.Max(0, (long)target.Width * target.Height - shown);
        }

        // ---- Finding the game ----------------------------------------------

        // Visible main windows of processes called processName (no ".exe") whose full path
        // contains pathContains (any path when it is empty). Case is ignored.
        public static List<IntPtr> FindGameWindows(string processName, string pathContains)
        {
            var found = new List<IntPtr>();
            string name = (processName ?? "").Trim();
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            if (name.Length == 0) return found;

            foreach (Process p in Process.GetProcessesByName(name))
            {
                using (p)
                {
                    IntPtr window;
                    try { window = p.MainWindowHandle; }
                    catch (InvalidOperationException) { continue; }   // exited meanwhile
                    if (window == IntPtr.Zero) continue;
                    if (!string.IsNullOrEmpty(pathContains))
                    {
                        string path = ImagePath(p.Id);
                        if (path == null || path.IndexOf(pathContains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    }
                    found.Add(window);
                }
            }
            return found;
        }

        // Works for games running as administrator too, where Process.MainModule would throw.
        public static string ImagePath(int processId)
        {
            IntPtr handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            if (handle == IntPtr.Zero) return null;
            try
            {
                var buffer = new StringBuilder(1024);
                int size = buffer.Capacity;
                return NativeMethods.QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
            }
            finally { NativeMethods.CloseHandle(handle); }
        }

        // ---- The window ----------------------------------------------------

        public static bool HasFrame(IntPtr window)
        {
            return (NativeMethods.GetWindowLong(window, NativeMethods.GWL_STYLE) & NativeMethods.WS_CAPTION) == NativeMethods.WS_CAPTION;
        }

        public static Rectangle WindowRect(IntPtr window)
        {
            NativeMethods.RECT r;
            if (!NativeMethods.GetWindowRect(window, out r)) return Rectangle.Empty;
            return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        }

        // Removes the title bar and borders and covers the target exactly.
        // Returns null when it worked, otherwise a message for the user.
        public static string Stretch(IntPtr window, Rectangle target)
        {
            if (!NativeMethods.IsWindow(window)) return "The game window closed before it could be stretched.";
            if (NativeMethods.IsIconic(window) || NativeMethods.IsZoomed(window))
                NativeMethods.ShowWindow(window, NativeMethods.SW_RESTORE);

            int style = NativeMethods.GetWindowLong(window, NativeMethods.GWL_STYLE);
            int wanted = style & ~NativeMethods.FrameBits;
            if (style != wanted) NativeMethods.SetWindowLong(window, NativeMethods.GWL_STYLE, wanted);
            NativeMethods.SetWindowPos(window, IntPtr.Zero, target.X, target.Y, target.Width, target.Height,
                NativeMethods.SWP_FRAMECHANGED | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);

            if (HasFrame(window))
                return "Windows blocked the change. If the game runs as administrator, run VPX Companion as administrator too.";
            Rectangle now = WindowRect(window);
            if (now != target)
                return string.Format("The game window ended up {0} x {1} instead of {2} x {3}. In the game, set Options > Graphics > Display Mode to Windowed.",
                    now.Width, now.Height, target.Width, target.Height);
            return null;
        }

        // Puts the title bar back and makes the window a normal size on the given monitor.
        public static string Restore(IntPtr window, Rectangle monitor)
        {
            if (!NativeMethods.IsWindow(window)) return "The game window is already closed.";
            int style = NativeMethods.GetWindowLong(window, NativeMethods.GWL_STYLE);
            NativeMethods.SetWindowLong(window, NativeMethods.GWL_STYLE, style | NativeMethods.FrameBits);
            int w = monitor.Width * 4 / 5, h = monitor.Height * 4 / 5;
            NativeMethods.SetWindowPos(window, IntPtr.Zero, monitor.X + (monitor.Width - w) / 2, monitor.Y + (monitor.Height - h) / 2, w, h,
                NativeMethods.SWP_FRAMECHANGED | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            return HasFrame(window) ? null
                : "Windows blocked the change. If the game runs as administrator, run VPX Companion as administrator too.";
        }
    }
}
