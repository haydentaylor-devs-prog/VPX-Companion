using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("GameSpan")]
[assembly: AssemblyDescription("Stretches the game window across two monitors.")]
[assembly: AssemblyProduct("GameSpan")]
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: AssemblyFileVersion("0.1.0.0")]

namespace GameSpan
{
    internal static class Program
    {
        public const string HomePage = "https://github.com/haydentaylor-devs-prog/GameSpan";
        const string InstanceName = "GameSpan.SingleInstance";
        const string ShowSignalName = "GameSpan.ShowWindow";

        public static string Version
        {
            get { Version v = Assembly.GetExecutingAssembly().GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
        }

        [STAThread]
        static void Main(string[] args)
        {
            bool isFirst;
            using (var mutex = new Mutex(true, InstanceName, out isFirst))
            using (var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName))
            {
                if (!isFirst)
                {
                    showSignal.Set();   // already running: bring that copy forward
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                bool startHidden = Array.IndexOf(args, "--tray") >= 0;
                Application.Run(new MainForm(Settings.DefaultPath, startHidden, showSignal));
                GC.KeepAlive(mutex);
            }
        }
    }
}
