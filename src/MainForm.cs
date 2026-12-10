using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Media;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VPXCompanion
{
    public class MainForm : Form
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunValue = "VPX Companion";

        readonly string settingsPath;
        readonly Settings settings;
        readonly Watcher watcher = new Watcher();
        readonly MonitorMap map = new MonitorMap();
        readonly Label pickLabel = new Label();
        readonly Label targetLabel = new Label();
        readonly Button stretchButton = new Button();
        readonly Button restoreButton = new Button();
        readonly CheckBox autoBox = new CheckBox();
        readonly CheckBox selectBox = new CheckBox();
        readonly CheckBox startupBox = new CheckBox();
        readonly TextBox processBox = new TextBox();
        readonly TextBox pathBox = new TextBox();
        readonly LinkLabel helpLink = new LinkLabel();
        readonly Label status = new Label();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ToolStripMenuItem trayAuto = new ToolStripMenuItem("Stretch Automatically");
        readonly ToolStripMenuItem trayStartup = new ToolStripMenuItem("Start with Windows");
        readonly ToolStripMenuItem trayUnpin = new ToolStripMenuItem("Stop Keeping Windows Above the Game");
        readonly Label pinLabel = new Label();
        readonly ListBox pinList = new ListBox();
        readonly Button addPinButton = new Button();
        readonly Button removePinButton = new Button();
        readonly CheckBox pinActiveBox = new CheckBox();
        readonly ContextMenuStrip addPinMenu = new ContextMenuStrip();
        readonly Pinner pinner = new Pinner();
        readonly NativeMethods.WinEventProc foregroundProc;
        IntPtr foregroundHook;
        bool hotkeyOk;
        bool pinGameOpen;
        const int PinHotkeyId = 1;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly float dpiScale;

        bool allowVisible;
        bool exiting;
        bool busy;
        bool hideHintShown;
        bool gameOpen;
        readonly Dictionary<IntPtr, WorldState> worldStates = new Dictionary<IntPtr, WorldState>();
        readonly Dictionary<IntPtr, Placement> applied = new Dictionary<IntPtr, Placement>();
        readonly EnterSignal enterSignal = new EnterSignal();
        FileSystemWatcher configWatcher;
        // Early stretches the busy game was slow to take (see PlaceWindows): redone once in the world.
        readonly Dictionary<IntPtr, DateTime> redoInWorld = new Dictionary<IntPtr, DateTime>();
        const int SlowStretchMs = 1000;
        readonly HashSet<IntPtr> beenInWorld = new HashSet<IntPtr>();   // windows past their first world entry
        readonly Dictionary<IntPtr, int> lastCount = new Dictionary<IntPtr, int>();
        readonly Dictionary<IntPtr, DateTime> countSince = new Dictionary<IntPtr, DateTime>();
        IntPtr configWatcherWindow;

        sealed class Placement
        {
            public bool World;
            public Rectangle Rect;
        }

        public MainForm(string settingsPath, bool startHidden, EventWaitHandle showSignal)
        {
            this.settingsPath = settingsPath;
            settings = Settings.Load(settingsPath);
            allowVisible = !startHidden;

            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) dpiScale = g.DpiX / 96f;

            Text = "VPX Companion " + Program.Version;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            ClientSize = Scaled(600, 610);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = LoadIcon(Size.Empty);

            BuildControls();
            BuildTray();
            RefreshScreens();
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;

            watcher.Settle = TimeSpan.FromSeconds(settings.SettleSeconds);
            watcher.GaveUp += delegate
            {
                SetStatus("The game keeps changing its window size back. In the game, set Options > Graphics > Display Mode to Windowed.", true);
            };
            timer.Interval = 1000;
            timer.Tick += async delegate { await Tick(); };
            timer.Start();
            SetStatus("Waiting for the game to open.", false);
            Log.Write("VPX Companion " + Program.Version + " started" + (startHidden ? " in the tray" : ""));

            if (!IsHandleCreated) CreateHandle();
            TryRegisterHotkey();
            foregroundProc = delegate { UpdatePins(); };   // kept in a field so it isn't garbage collected
            foregroundHook = NativeMethods.SetWinEventHook(NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, foregroundProc, 0, 0, NativeMethods.WINEVENT_OUTOFCONTEXT);

            if (showSignal != null)
            {
                var waiter = new Thread(() =>
                {
                    while (showSignal.WaitOne())
                        BeginInvoke(new Action(ShowFromTray));
                });
                waiter.IsBackground = true;
                waiter.Start();
            }
        }

        int Px(int value) { return (int)Math.Round(value * dpiScale); }
        Size Scaled(int w, int h) { return new Size(Px(w), Px(h)); }

        void BuildControls()
        {
            var tips = new ToolTip();

            pickLabel.Text = "Click the monitors the game window should cover:";
            pickLabel.AutoSize = true;
            pickLabel.Location = new Point(Px(12), Px(12));

            map.Bounds = new Rectangle(Px(12), Px(36), Px(576), Px(190));
            map.SelectionChanged += delegate { SaveSelection(); };

            targetLabel.Bounds = new Rectangle(Px(12), Px(232), Px(576), Px(38));

            stretchButton.Text = "Stretch Now";
            stretchButton.Bounds = new Rectangle(Px(12), Px(274), Px(140), Px(32));
            stretchButton.Click += async delegate { await StretchNow(); };
            tips.SetToolTip(stretchButton, "Stretch the game window over the chosen monitors right away.");

            restoreButton.Text = "Put Window Back";
            restoreButton.Bounds = new Rectangle(Px(160), Px(274), Px(140), Px(32));
            restoreButton.Click += delegate { PutBack(); };
            tips.SetToolTip(restoreButton, "Give the game window its title bar back, at a normal size on the first chosen monitor.");

            autoBox.Text = "Stretch the game window automatically whenever it opens";
            autoBox.AutoSize = true;
            autoBox.Location = new Point(Px(12), Px(320));
            autoBox.Checked = settings.AutoStretch;
            autoBox.CheckedChanged += delegate
            {
                settings.AutoStretch = autoBox.Checked;
                trayAuto.Checked = autoBox.Checked;
                settings.Save(settingsPath);
            };

            selectBox.Text = "Keep login and character select on the left monitor; stretch when entering the world";
            selectBox.AutoSize = true;
            selectBox.Location = new Point(Px(12), Px(346));
            selectBox.Checked = settings.CharacterSelectOnOneMonitor;
            selectBox.CheckedChanged += delegate
            {
                settings.CharacterSelectOnOneMonitor = selectBox.Checked;
                settings.Save(settingsPath);
            };
            tips.SetToolTip(selectBox, "Uses how many game-server connections WoW has open (one at character select, two in the world). Nothing inside the game is read.");

            startupBox.Text = "Start with Windows (in the notification area)";
            startupBox.AutoSize = true;
            startupBox.Location = new Point(Px(12), Px(372));
            startupBox.Checked = IsStartupEnabled();
            startupBox.CheckedChanged += delegate { SetStartup(startupBox.Checked); };

            BuildPinControls(tips);

            var gameRow = new FlowLayoutPanel { Location = new Point(Px(9), Px(516)), Size = Scaled(580, 30), WrapContents = false };
            var nameLabel = new Label { Text = "Game program:", AutoSize = true, Margin = new Padding(3, Px(6), 3, 0) };
            processBox.Width = Px(80);
            processBox.Text = settings.ProcessName;
            var folderLabel = new Label { Text = "in a folder whose path contains:", AutoSize = true, Margin = new Padding(Px(8), Px(6), 3, 0) };
            pathBox.Width = Px(110);
            pathBox.Text = settings.PathContains;
            processBox.Leave += delegate { SaveGame(); };
            pathBox.Leave += delegate { SaveGame(); };
            tips.SetToolTip(processBox, "The game's program name without .exe. WoW is \"Wow\".");
            tips.SetToolTip(pathBox, "Only windows from this install are stretched. WoW: Forever lives in a \"_forever_\" folder. Leave empty for any install.");
            gameRow.Controls.AddRange(new Control[] { nameLabel, processBox, folderLabel, pathBox });

            helpLink.Text = "Help and updates";
            helpLink.AutoSize = true;
            helpLink.LinkClicked += delegate { OpenHomePage(); };

            status.Bounds = new Rectangle(Px(12), Px(560), Px(576), Px(40));
            status.AutoEllipsis = true;

            Controls.AddRange(new Control[] { pickLabel, map, targetLabel, stretchButton, restoreButton,
                autoBox, selectBox, startupBox, pinLabel, pinList, addPinButton, removePinButton, pinActiveBox,
                gameRow, helpLink, status });
            helpLink.Location = new Point(ClientSize.Width - Px(12) - helpLink.Width, Px(282));
        }

        void BuildTray()
        {
            var menu = new ContextMenuStrip();
            var stretchItem = new ToolStripMenuItem("Stretch Now");
            stretchItem.Font = new Font(stretchItem.Font, FontStyle.Bold);
            stretchItem.Click += async delegate { await StretchNow(); };
            menu.Items.Add(stretchItem);
            menu.Items.Add("Put Window Back", null, delegate { PutBack(); });
            menu.Items.Add("Show Window", null, delegate { ShowFromTray(); });
            menu.Items.Add(new ToolStripSeparator());
            trayAuto.Checked = autoBox.Checked;
            trayAuto.Click += delegate { autoBox.Checked = !autoBox.Checked; };
            menu.Items.Add(trayAuto);
            trayStartup.Checked = startupBox.Checked;
            trayStartup.Click += delegate { startupBox.Checked = !startupBox.Checked; };
            menu.Items.Add(trayStartup);
            trayUnpin.Click += delegate { pinner.UnpinAll(); RefreshPinList(); SetStatus("No windows are kept above the game now.", false); };
            menu.Items.Add(trayUnpin);
            menu.Items.Add("Exit", null, delegate { ExitApp(); });

            tray.Icon = LoadIcon(SystemInformation.SmallIconSize);
            tray.Text = "VPX Companion";
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowFromTray(); };
            tray.Visible = true;
        }

        static Icon LoadIcon(Size size)
        {
            using (Stream s = typeof(MainForm).Assembly.GetManifestResourceStream("VPXCompanion.app.ico"))
            {
                if (s == null) return SystemIcons.Application;
                return size.IsEmpty ? new Icon(s) : new Icon(s, size);
            }
        }

        // ---- Monitors ------------------------------------------------------

        void OnDisplayChanged(object sender, EventArgs e)
        {
            if (IsHandleCreated) BeginInvoke(new Action(RefreshScreens));
        }

        void RefreshScreens()
        {
            List<Rectangle> current = Screen.AllScreens.Select(s => s.Bounds).ToList();
            List<Rectangle> saved = settings.Monitors
                .Where(m => m != null && m.Length == 4)
                .Select(m => new Rectangle(m[0], m[1], m[2], m[3]))
                .Where(current.Contains).ToList();
            Rectangle primary = Screen.PrimaryScreen.Bounds;
            map.SetScreens(current, primary, saved.Count > 0 ? saved : SpanEngine.DefaultSelection(current, primary));
            ShowTarget();
        }

        void SaveSelection()
        {
            settings.Monitors = map.Selected.Select(r => new[] { r.X, r.Y, r.Width, r.Height }).ToList();
            settings.Save(settingsPath);
            ShowTarget();
        }

        Rectangle? Target()
        {
            List<Rectangle> chosen = map.Selected;
            return chosen.Count == 0 ? (Rectangle?)null : SpanEngine.Union(chosen);
        }

        void ShowTarget()
        {
            Rectangle? target = Target();
            if (!target.HasValue)
            {
                targetLabel.Text = "Pick at least one monitor.";
                targetLabel.ForeColor = Color.Firebrick;
                return;
            }
            Rectangle t = target.Value;
            string text = string.Format("The game window will be {0} x {1} pixels, from ({2}, {3}).", t.Width, t.Height, t.X, t.Y);
            bool hidden = SpanEngine.HiddenPixels(t, map.Screens) > 0;
            if (hidden)
                text += "\nThese monitors aren't the same height or aren't lined up, so part of the game will be off-screen. "
                    + "You can line them up in Windows Settings > System > Display.";
            targetLabel.Text = text;
            targetLabel.ForeColor = hidden ? Color.DarkGoldenrod : SystemColors.ControlText;
        }

        void SaveGame()
        {
            settings.ProcessName = processBox.Text.Trim();
            settings.PathContains = pathBox.Text.Trim();
            settings.Save(settingsPath);
        }

        // ---- Stretching ----------------------------------------------------

        List<IntPtr> GameWindows()
        {
            return SpanEngine.FindGameWindows(settings.ProcessName, settings.PathContains);
        }

        // Left chosen monitor: where login and character select go (the 3D view's side).
        Rectangle? CharacterSelectTarget()
        {
            List<Rectangle> chosen = map.Selected;
            return chosen.Count == 0 ? (Rectangle?)null : chosen[0];
        }

        bool InWorld(IntPtr window, DateTime now)
        {
            if (!settings.CharacterSelectOnOneMonitor) return true;
            WorldState state;
            if (!worldStates.TryGetValue(window, out state))
                worldStates[window] = state = new WorldState { LeaveDelay = TimeSpan.FromSeconds(settings.LeaveDelaySeconds), EnterDelay = TimeSpan.FromSeconds(8) };
            int count = SpanEngine.CountConnections(SpanEngine.ProcessIdOf(window), settings.WorldPort);
            NoteCount(window, count, now);
            bool connected = count < 0 || count >= 2;   // unknown counts as in the world
            bool world = state.Update(connected, now);
            if (world) { enterSignal.Clear(window); beenInWorld.Add(window); }
            else if (connected) enterSignal.Renew(window, now);
            return world || enterSignal.Entering(window, now);
        }

        void NoteCount(IntPtr window, int count, DateTime now)
        {
            int before;
            if (!lastCount.TryGetValue(window, out before) || before != count)
            {
                lastCount[window] = count;
                countSince[window] = now;
            }
        }

        // ---- Early Enter World signal (see EnterSignal) -------------------------

        // Watches the game's WTF\Config.wtf for the open game window's install.
        void WatchConfig(List<IntPtr> open)
        {
            IntPtr window = open.Count > 0 && settings.CharacterSelectOnOneMonitor ? open[0] : IntPtr.Zero;
            if (window == configWatcherWindow) return;
            if (configWatcher != null) { configWatcher.Dispose(); configWatcher = null; }
            configWatcherWindow = window;
            if (window == IntPtr.Zero) return;
            string exe = SpanEngine.ImagePath(SpanEngine.ProcessIdOf(window));
            string wtf = exe == null ? null : Path.Combine(Path.GetDirectoryName(exe), "WTF");
            if (wtf == null || !Directory.Exists(wtf)) return;
            try
            {
                configWatcher = new FileSystemWatcher(wtf, "Config.wtf") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size };
                configWatcher.Changed += delegate { if (IsHandleCreated) BeginInvoke(new Action(OnConfigSaved)); };
                configWatcher.EnableRaisingEvents = true;
            }
            catch (Exception e)
            {
                Log.Write("Could not watch the game's settings file: " + e.Message);
            }
        }

        async void OnConfigSaved()
        {
            DateTime now = DateTime.UtcNow;
            bool any = false;
            foreach (IntPtr h in GameWindows())
            {
                Placement p;
                bool atCharacterSelect = applied.TryGetValue(h, out p) && !p.World;
                if (!atCharacterSelect) continue;
                int count = SpanEngine.CountConnections(SpanEngine.ProcessIdOf(h), settings.WorldPort);
                NoteCount(h, count, now);
                DateTime since;
                TimeSpan unchanged = countSince.TryGetValue(h, out since) ? now - since : TimeSpan.Zero;
                if (enterSignal.ConfigSaved(h, true, count, unchanged, now)) any = true;
            }
            if (!any) return;
            Log.Write("Enter World clicked (the game saved its settings at character select): stretching during the loading screen.");
            await Tick();
        }

        // Where each open game window belongs right now.
        Dictionary<IntPtr, Placement> Placements(List<IntPtr> open, DateTime now)
        {
            var result = new Dictionary<IntPtr, Placement>();
            Rectangle? span = Target(), single = CharacterSelectTarget();
            if (!span.HasValue) return result;
            foreach (IntPtr h in open)
            {
                bool world = InWorld(h, now);
                result[h] = new Placement { World = world, Rect = world ? span.Value : single.Value };
            }
            return result;
        }

        async Task Tick()
        {
            if (busy) return;
            DateTime now = DateTime.UtcNow;
            List<IntPtr> open = GameWindows();
            foreach (IntPtr closed in worldStates.Keys.Where(h => !open.Contains(h)).ToList())
            {
                worldStates.Remove(closed);
                applied.Remove(closed);
                enterSignal.Clear(closed);
                redoInWorld.Remove(closed);
                beenInWorld.Remove(closed);
                lastCount.Remove(closed);
                countSince.Remove(closed);
            }
            WatchConfig(open);

            if (pinner.Prune(NativeMethods.IsWindow)) RefreshPinList();
            else if (Visible) RefreshPinList();   // titles change (browser tabs)
            if (!hotkeyOk) TryRegisterHotkey();
            if ((open.Count > 0) != pinGameOpen) UpdatePins();

            if (open.Count == 0 && gameOpen)
            {
                gameOpen = false;
                SetStatus("The game closed. Waiting for it to open again.", false);
            }

            Dictionary<IntPtr, Placement> wanted = Placements(open, now);
            watcher.Auto = settings.AutoStretch && wanted.Count > 0;
            foreach (KeyValuePair<IntPtr, Placement> w in wanted)
            {
                Placement before;
                if (applied.TryGetValue(w.Key, out before) && before.World != w.Value.World) watcher.Retarget(w.Key, now);
            }
            List<IntPtr> due = watcher.Due(open, SpanEngine.HasFrame,
                h => wanted.ContainsKey(h) && SpanEngine.WindowRect(h) == wanted[h].Rect, now);

            if (open.Count > 0 && !gameOpen)
            {
                gameOpen = true;
                if (due.Count == 0)
                    SetStatus(watcher.Waiting(open[0]) ? "Found the game. Placing its window in a few seconds."
                        : "Found the game. Automatic stretching is off: press Stretch Now.", false);
            }
            if (due.Count > 0) await PlaceWindows(due.Where(wanted.ContainsKey).ToList(), wanted);
            await RedoSlowStretches(open, wanted);
        }

        // Once the game is in the world (and idle), an early stretch it was too busy to take
        // is done again: to one monitor and back, like Put Window Back + Stretch Now.
        async Task RedoSlowStretches(List<IntPtr> open, Dictionary<IntPtr, Placement> wanted)
        {
            if (busy || redoInWorld.Count == 0) return;
            foreach (IntPtr h in redoInWorld.Keys.ToList())
            {
                Placement p;
                if (!open.Contains(h) || !wanted.TryGetValue(h, out p) || !p.World) { redoInWorld.Remove(h); continue; }
                if (SpanEngine.CountConnections(SpanEngine.ProcessIdOf(h), settings.WorldPort) < 2) continue;   // still loading
                if (DateTime.UtcNow - redoInWorld[h] < TimeSpan.FromSeconds(5)) continue;
                redoInWorld.Remove(h);
                Rectangle? single = CharacterSelectTarget();
                if (!single.HasValue) continue;
                busy = true;
                try
                {
                    IntPtr window = h;
                    string error = await Task.Run(() => SpanEngine.Stretch(window, single.Value) ?? SpanEngine.Stretch(window, p.Rect));
                    watcher.MarkStretched(h, DateTime.UtcNow);
                    SetStatus(error ?? "The game was busy loading when its window was stretched, so it was stretched again to make the picture fill it.", error != null);
                }
                finally { busy = false; }
            }
        }

        async Task StretchNow()
        {
            if (busy) return;
            if (!Target().HasValue) { SetStatus("Pick at least one monitor first.", true); return; }
            List<IntPtr> open = GameWindows();
            if (open.Count == 0) { SetStatus("The game isn't running, or its program name or folder doesn't match the settings below.", true); return; }
            await PlaceWindows(open, Placements(open, DateTime.UtcNow));
        }

        async Task PlaceWindows(List<IntPtr> windows, Dictionary<IntPtr, Placement> wanted)
        {
            busy = true;
            try
            {
                foreach (IntPtr window in windows)
                {
                    IntPtr h = window;
                    Placement p = wanted[h];
                    bool early = p.World && enterSignal.Entering(h, DateTime.UtcNow);
                    bool firstEntry = !beenInWorld.Contains(h);
                    var clock = Stopwatch.StartNew();
                    string error = await Task.Run(() => SpanEngine.Stretch(h, p.Rect));
                    long ms = clock.ElapsedMilliseconds;
                    if (error == null)
                    {
                        watcher.MarkStretched(h, DateTime.UtcNow);
                        applied[h] = p;
                        if (p.World) Log.Write(string.Format("The stretch took {0} ms{1}.", ms, early ? " (during the loading screen)" : ""));
                        // A cold launch keeps the game too busy to take in a resize properly: the
                        // window gets wider but the picture stays one monitor wide (2026-12-10).
                        // The first world entry after a cold launch keeps the old size however fast the
                        // stretch is (2026-12-10, 0.43 s), so that one is always redone.
                        if (early && (ms > SlowStretchMs || firstEntry)) redoInWorld[h] = DateTime.UtcNow;
                        SetStatus(p.World
                            ? string.Format("Stretched the game window to {0} x {1} at {2:t}.", p.Rect.Width, p.Rect.Height, DateTime.Now)
                            : "Login and character select are on the left monitor. The window stretches when you enter the world.", false);
                    }
                    else if (!NativeMethods.IsWindow(h))
                    {
                        applied.Remove(h);   // the game closed while its window was being placed
                    }
                    else
                    {
                        watcher.LeaveAlone(h, DateTime.UtcNow);
                        SetStatus(error, true);
                        if (!Visible) tray.ShowBalloonTip(5000, "VPX Companion", error, ToolTipIcon.Warning);
                    }
                }
            }
            finally { busy = false; }
        }

        void PutBack()
        {
            List<IntPtr> open = GameWindows();
            if (open.Count == 0) { SetStatus("The game isn't running.", true); return; }
            List<Rectangle> chosen = map.Selected;
            Rectangle monitor = chosen.Count > 0 ? chosen[0] : Screen.PrimaryScreen.Bounds;
            foreach (IntPtr h in open)
            {
                watcher.LeaveAlone(h, DateTime.UtcNow);
                string error = SpanEngine.Restore(h, monitor);
                if (error != null) { SetStatus(error, true); return; }
            }
            SetStatus("Put the game window back. It stays that way until you press Stretch Now or restart the game.", false);
        }

        void SetStatus(string text, bool problem)
        {
            status.Text = text;
            status.ForeColor = problem ? Color.Firebrick : SystemColors.ControlText;
            Log.Write(text);
        }

        void OpenHomePage()
        {
            try { Process.Start(Program.HomePage); }
            catch (Exception e) { SetStatus("Could not open the browser: " + e.Message, true); }
        }

        // ---- Windows kept above the game -----------------------------------

        void BuildPinControls(ToolTip tips)
        {
            pinLabel.Text = "Keep these windows above the game (press Win+Ctrl+T in any window to add or remove it):";
            pinLabel.AutoSize = true;
            pinLabel.Location = new Point(Px(12), Px(404));

            pinList.Bounds = new Rectangle(Px(12), Px(426), Px(436), Px(56));
            pinList.IntegralHeight = false;
            pinList.SelectedIndexChanged += delegate { removePinButton.Enabled = pinList.SelectedIndex >= 0; };

            addPinButton.Text = "Add Window...";
            addPinButton.Bounds = new Rectangle(Px(456), Px(425), Px(132), Px(26));
            addPinButton.Click += delegate { ShowAddPinMenu(); };
            tips.SetToolTip(addPinButton, "Pick an open window, such as a browser or video, to keep above the game.");

            removePinButton.Text = "Remove";
            removePinButton.Bounds = new Rectangle(Px(456), Px(457), Px(132), Px(26));
            removePinButton.Enabled = false;
            removePinButton.Click += delegate
            {
                int i = pinList.SelectedIndex;
                if (i >= 0 && i < pinner.Pinned.Count) TogglePin(pinner.Pinned[i]);
            };

            pinActiveBox.Text = "Only while the game is the active window (tabbing to another program lowers them)";
            pinActiveBox.AutoSize = true;
            pinActiveBox.Location = new Point(Px(12), Px(488));
            pinActiveBox.Checked = settings.PinOnlyWhileGameActive;
            pinActiveBox.CheckedChanged += delegate
            {
                settings.PinOnlyWhileGameActive = pinActiveBox.Checked;
                settings.Save(settingsPath);
                UpdatePins();
            };
            tips.SetToolTip(pinActiveBox, "Unticked, the windows stay on top of everything while the game is open, like \"Always on top\".");
            RefreshPinList();
        }

        void TryRegisterHotkey()
        {
            hotkeyOk = NativeMethods.RegisterHotKey(Handle, PinHotkeyId,
                NativeMethods.MOD_WIN | NativeMethods.MOD_CONTROL | NativeMethods.MOD_NOREPEAT, (uint)Keys.T);
            if (!hotkeyOk && pinLabel.Text.Length > 0)
                pinLabel.Text = "Keep these windows above the game (Win+Ctrl+T is in use by another program, such as PowerToys):";
            else if (hotkeyOk)
                pinLabel.Text = "Keep these windows above the game (press Win+Ctrl+T in any window to add or remove it):";
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt32() == PinHotkeyId)
            {
                OnPinHotkey();
                return;
            }
            base.WndProc(ref m);
        }

        void OnPinHotkey()
        {
            IntPtr h = Pinner.Root(NativeMethods.GetForegroundWindow());
            string refusal = PinRefusal(h);
            if (refusal != null)
            {
                SystemSounds.Beep.Play();
                SetStatus(refusal, true);
                return;
            }
            TogglePin(h);
        }

        string PinRefusal(IntPtr h)
        {
            if (h == IntPtr.Zero) return "No window is active.";
            if (GameWindows().Contains(h)) return "That's the game window. Press Win+Ctrl+T in the window you want kept above the game.";
            if (h == Handle) return "VPX Companion's own window can't be kept above the game.";
            string cls = Pinner.ClassOf(h);
            if (Pinner.IsPassingClass(cls) || cls == "Progman" || cls == "WorkerW") return "That window can't be kept above the game.";
            return null;
        }

        void TogglePin(IntPtr h)
        {
            bool nowPinned = pinner.Toggle(h);
            string title = Shorten(Pinner.TitleOf(h), 60);
            SystemSounds.Asterisk.Play();
            if (nowPinned)
                SetStatus("Keeping \"" + title + "\" above the game" + (GameWindows().Count > 0 ? "." : " once the game is open."), false);
            else
                SetStatus("No longer keeping \"" + title + "\" above the game.", false);
            RefreshPinList();
            UpdatePins();
        }

        void ShowAddPinMenu()
        {
            addPinMenu.Items.Clear();
            var exclude = new HashSet<IntPtr>(GameWindows()) { Handle };
            foreach (IntPtr p in pinner.Pinned) exclude.Add(p);
            foreach (IntPtr h in Pinner.Candidates(exclude))
            {
                IntPtr window = h;
                addPinMenu.Items.Add(Shorten(Pinner.TitleOf(h), 70), null, delegate { TogglePin(window); });
            }
            if (addPinMenu.Items.Count == 0) addPinMenu.Items.Add(new ToolStripMenuItem("No other windows are open") { Enabled = false });
            addPinMenu.Show(addPinButton, new Point(0, addPinButton.Height));
        }

        void RefreshPinList()
        {
            List<string> titles = pinner.Pinned.Select(h => Shorten(Pinner.TitleOf(h), 80)).ToList();
            bool same = titles.Count == pinList.Items.Count;
            for (int i = 0; same && i < titles.Count; i++) same = (string)pinList.Items[i] == titles[i];
            if (!same)
            {
                int selected = pinList.SelectedIndex;
                pinList.BeginUpdate();
                pinList.Items.Clear();
                foreach (string t in titles) pinList.Items.Add(t);
                if (selected >= 0 && selected < titles.Count) pinList.SelectedIndex = selected;
                pinList.EndUpdate();
            }
            removePinButton.Enabled = pinList.SelectedIndex >= 0;
            trayUnpin.Enabled = titles.Count > 0;
        }

        // Raises or lowers the pinned windows for whatever is active now.
        void UpdatePins()
        {
            List<IntPtr> games = GameWindows();
            pinGameOpen = games.Count > 0;
            if (pinner.Pinned.Count == 0) return;
            IntPtr active = Pinner.Root(NativeMethods.GetForegroundWindow());
            pinner.Apply(Pinner.WantRaised(pinGameOpen, settings.PinOnlyWhileGameActive, Classify(active, games)), active);
        }

        Foreground Classify(IntPtr active, List<IntPtr> games)
        {
            if (active == IntPtr.Zero) return Foreground.Passing;
            if (games.Contains(active)) return Foreground.Game;
            if (pinner.IsPinned(active)) return Foreground.Pinned;
            if (Pinner.IsPassingClass(Pinner.ClassOf(active))) return Foreground.Passing;
            return Foreground.Other;
        }

        static string Shorten(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "(untitled window)";
            return text.Length <= max ? text : text.Substring(0, max - 3) + "...";
        }

        // ---- Start with Windows --------------------------------------------

        static bool IsStartupEnabled()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key != null && key.GetValue(RunValue) != null;
        }

        void SetStartup(bool enabled)
        {
            trayStartup.Checked = enabled;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (enabled) key.SetValue(RunValue, "\"" + Application.ExecutablePath + "\" --tray");
                    else key.DeleteValue(RunValue, false);
                }
            }
            catch (Exception e)
            {
                SetStatus("Could not change the startup setting: " + e.Message, true);
            }
        }

        // ---- Window and tray behavior --------------------------------------

        protected override void SetVisibleCore(bool value)
        {
            base.SetVisibleCore(allowVisible && value);
        }

        void ShowFromTray()
        {
            allowVisible = true;
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        void ExitApp()
        {
            exiting = true;
            pinner.UnpinAll();   // don't leave a browser stuck on top after exiting
            tray.Visible = false;
            Application.Exit();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                SaveGame();
                Hide();
                if (!hideHintShown)
                {
                    hideHintShown = true;
                    tray.ShowBalloonTip(3000, "VPX Companion", "Still running here, and still stretching the game when it opens. Right-click the icon to exit.", ToolTipIcon.Info);
                }
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
                pinner.UnpinAll();
                if (foregroundHook != IntPtr.Zero) NativeMethods.UnhookWinEvent(foregroundHook);
                if (configWatcher != null) configWatcher.Dispose();
                if (hotkeyOk && IsHandleCreated) NativeMethods.UnregisterHotKey(Handle, PinHotkeyId);
                timer.Dispose();
                tray.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
