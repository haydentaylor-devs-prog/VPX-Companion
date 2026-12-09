using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace VPXCompanion
{
    // What the active (foreground) window is, as far as pinning cares.
    public enum Foreground
    {
        Game,      // the game window
        Pinned,    // one of the windows kept above the game
        Passing,   // the taskbar, Alt+Tab, Start menu and the like: brief, changes nothing
        Other      // any other program
    }

    // Keeps chosen windows (a browser, a video) above the game window, like
    // "Always on top", but by default only while the game is the active window, so
    // they don't sit over other programs after tabbing out. Only the chosen windows
    // are changed; the game window is never touched.
    public sealed class Pinner
    {
        readonly List<IntPtr> pinned = new List<IntPtr>();
        bool raised;

        public IList<IntPtr> Pinned { get { return pinned.AsReadOnly(); } }
        public bool Raised { get { return raised; } }
        public bool IsPinned(IntPtr h) { return pinned.Contains(h); }

        // Should the pinned windows be above everything right now? Null: leave them as they are.
        public static bool? WantRaised(bool gameOpen, bool onlyWhileGameActive, Foreground active)
        {
            if (!gameOpen) return false;
            if (!onlyWhileGameActive) return true;
            switch (active)
            {
                case Foreground.Game:
                case Foreground.Pinned: return true;
                case Foreground.Passing: return null;
                default: return false;
            }
        }

        // Window classes that take the foreground only in passing.
        static readonly HashSet<string> PassingClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
            "MultitaskingViewFrame", "XamlExplorerHostIslandWindow", "ForegroundStaging", "TaskSwitcherWnd",
            "TaskListThumbnailWnd", "Windows.UI.Core.CoreWindow", "#32768"
        };

        public static bool IsPassingClass(string className) { return className != null && PassingClasses.Contains(className); }

        // Adds or removes a window. Returns true if it is now pinned.
        public bool Toggle(IntPtr h)
        {
            if (pinned.Remove(h))
            {
                if (raised) Lower(h, IntPtr.Zero);
                return false;
            }
            pinned.Add(h);
            if (raised) Raise(h);
            return true;
        }

        public void UnpinAll()
        {
            if (raised) foreach (IntPtr h in pinned) Lower(h, IntPtr.Zero);
            pinned.Clear();
            raised = false;
        }

        // Forgets windows that were closed. Returns true if any were.
        public bool Prune(Func<IntPtr, bool> alive)
        {
            return pinned.RemoveAll(h => !alive(h)) > 0;
        }

        // Raises or lowers the pinned windows. When lowering, they go just under the
        // window that became active, so they stay above the game but not above it.
        public void Apply(bool? want, IntPtr active)
        {
            if (!want.HasValue) return;
            if (want.Value)
            {
                foreach (IntPtr h in pinned) Raise(h);   // every time: cheap, and covers new pins
                raised = true;
            }
            else if (raised)
            {
                foreach (IntPtr h in pinned) Lower(h, active);
                raised = false;
            }
        }

        const uint Quiet = NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE;

        static void Raise(IntPtr h)
        {
            NativeMethods.SetWindowPos(h, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0, Quiet);
        }

        static void Lower(IntPtr h, IntPtr below)
        {
            NativeMethods.SetWindowPos(h, NativeMethods.HWND_NOTOPMOST, 0, 0, 0, 0, Quiet);
            if (below != IntPtr.Zero && below != h && !IsTopmost(below))
                NativeMethods.SetWindowPos(h, below, 0, 0, 0, 0, Quiet);
        }

        public static bool IsTopmost(IntPtr h)
        {
            return (NativeMethods.GetWindowLong(h, NativeMethods.GWL_EXSTYLE) & NativeMethods.WS_EX_TOPMOST) != 0;
        }

        // ---- Window details ------------------------------------------------

        // The top-level window a foreground window belongs to (dialogs map to their main window).
        public static IntPtr Root(IntPtr h)
        {
            if (h == IntPtr.Zero) return h;
            IntPtr root = NativeMethods.GetAncestor(h, NativeMethods.GA_ROOTOWNER);
            return root == IntPtr.Zero ? h : root;
        }

        public static string ClassOf(IntPtr h)
        {
            var sb = new StringBuilder(256);
            return NativeMethods.GetClassName(h, sb, sb.Capacity) > 0 ? sb.ToString() : "";
        }

        public static string TitleOf(IntPtr h)
        {
            int length = NativeMethods.GetWindowTextLength(h);
            if (length <= 0) return "";
            var sb = new StringBuilder(length + 1);
            NativeMethods.GetWindowText(h, sb, sb.Capacity);
            return sb.ToString();
        }

        // Visible, titled top-level windows that could be pinned, excluding the ones given.
        public static List<IntPtr> Candidates(ICollection<IntPtr> exclude)
        {
            var found = new List<IntPtr>();
            NativeMethods.EnumWindows((h, _) =>
            {
                if (!exclude.Contains(h) && NativeMethods.IsWindowVisible(h)
                    && NativeMethods.GetWindow(h, NativeMethods.GW_OWNER) == IntPtr.Zero
                    && (NativeMethods.GetWindowLong(h, NativeMethods.GWL_EXSTYLE) & NativeMethods.WS_EX_TOOLWINDOW) == 0
                    && !IsCloaked(h) && TitleOf(h).Length > 0)
                {
                    string cls = ClassOf(h);
                    if (!IsPassingClass(cls) && cls != "Progman" && cls != "WorkerW") found.Add(h);
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        // Windows 10 keeps some invisible app windows "visible" but cloaked.
        static bool IsCloaked(IntPtr h)
        {
            int cloaked;
            return NativeMethods.DwmGetWindowAttribute(h, NativeMethods.DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0;
        }
    }
}
