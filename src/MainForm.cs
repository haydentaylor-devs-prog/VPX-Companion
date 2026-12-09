using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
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
        readonly CheckBox startupBox = new CheckBox();
        readonly TextBox processBox = new TextBox();
        readonly TextBox pathBox = new TextBox();
        readonly LinkLabel helpLink = new LinkLabel();
        readonly Label status = new Label();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ToolStripMenuItem trayAuto = new ToolStripMenuItem("Stretch Automatically");
        readonly ToolStripMenuItem trayStartup = new ToolStripMenuItem("Start with Windows");
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly float dpiScale;

        bool allowVisible;
        bool exiting;
        bool busy;
        bool hideHintShown;
        bool gameOpen;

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
            ClientSize = Scaled(600, 470);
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
            timer.Interval = 2000;
            timer.Tick += async delegate { await Tick(); };
            timer.Start();
            SetStatus("Waiting for the game to open.", false);
            Log.Write("VPX Companion " + Program.Version + " started" + (startHidden ? " in the tray" : ""));

            if (showSignal != null)
            {
                if (!IsHandleCreated) CreateHandle();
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

            startupBox.Text = "Start with Windows (in the notification area)";
            startupBox.AutoSize = true;
            startupBox.Location = new Point(Px(12), Px(346));
            startupBox.Checked = IsStartupEnabled();
            startupBox.CheckedChanged += delegate { SetStartup(startupBox.Checked); };

            var gameRow = new FlowLayoutPanel { Location = new Point(Px(9), Px(376)), Size = Scaled(580, 30), WrapContents = false };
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

            status.Bounds = new Rectangle(Px(12), Px(420), Px(576), Px(40));
            status.AutoEllipsis = true;

            Controls.AddRange(new Control[] { pickLabel, map, targetLabel, stretchButton, restoreButton,
                autoBox, startupBox, gameRow, helpLink, status });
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

        async Task Tick()
        {
            if (busy) return;
            List<IntPtr> open = GameWindows();

            if (open.Count == 0 && gameOpen)
            {
                gameOpen = false;
                SetStatus("The game closed. Waiting for it to open again.", false);
            }

            Rectangle? target = Target();
            watcher.Auto = settings.AutoStretch && target.HasValue;
            Rectangle t = target ?? Rectangle.Empty;
            List<IntPtr> due = watcher.Due(open, SpanEngine.HasFrame, h => SpanEngine.WindowRect(h) == t, DateTime.UtcNow);

            if (open.Count > 0 && !gameOpen)
            {
                gameOpen = true;
                if (due.Count == 0)
                    SetStatus(watcher.Waiting(open[0]) ? "Found the game. Stretching its window in a few seconds."
                        : "Found the game. Automatic stretching is off: press Stretch Now.", false);
            }
            if (due.Count > 0) await StretchWindows(due, t);
        }

        async Task StretchNow()
        {
            if (busy) return;
            Rectangle? target = Target();
            if (!target.HasValue) { SetStatus("Pick at least one monitor first.", true); return; }
            List<IntPtr> open = GameWindows();
            if (open.Count == 0) { SetStatus("The game isn't running, or its program name or folder doesn't match the settings below.", true); return; }
            await StretchWindows(open, target.Value);
        }

        async Task StretchWindows(List<IntPtr> windows, Rectangle target)
        {
            busy = true;
            try
            {
                foreach (IntPtr window in windows)
                {
                    IntPtr h = window;
                    string error = await Task.Run(() => SpanEngine.Stretch(h, target));
                    if (error == null)
                    {
                        watcher.MarkStretched(h, DateTime.UtcNow);
                        SetStatus(string.Format("Stretched the game window to {0} x {1} at {2:t}.", target.Width, target.Height, DateTime.Now), false);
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
                timer.Dispose();
                tray.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
