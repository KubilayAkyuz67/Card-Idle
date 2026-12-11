using System;
using System.Drawing;
using System.Windows.Forms;
using Steamworks;

namespace steam_idle
{
    public class frmMain : Form
    {
        private Timer callbackTimer;

        public frmMain(long appId)
        {
            this.Text = "In-Game - AppID " + appId;
            this.ClientSize = new Size(292, 136);
            this.FormBorderStyle = FormBorderStyle.FixedToolWindow;
            this.MaximizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.FromArgb(23, 26, 33);

            Label lbl = new Label();
            lbl.Text = "Steam Idle Aktif\r\nAppID: " + appId;
            lbl.ForeColor = Color.FromArgb(199, 213, 224);
            lbl.Font = new Font("Segoe UI", 11F, FontStyle.Bold);
            lbl.TextAlign = ContentAlignment.MiddleCenter;
            lbl.Dock = DockStyle.Fill;
            this.Controls.Add(lbl);

            callbackTimer = new Timer();
            callbackTimer.Interval = 5000;
            callbackTimer.Tick += (s, e) =>
            {
                try { SteamAPI.RunCallbacks(); } catch { }
            };
            callbackTimer.Start();

            this.FormClosing += (s, e) =>
            {
                try
                {
                    if (callbackTimer != null) callbackTimer.Stop();
                    SteamAPI.Shutdown();
                }
                catch { }
            };
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args == null || args.Length == 0)
                return;

            long appId;
            if (!long.TryParse(args[0].Trim(), out appId))
                return;

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => { };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { };

            Environment.SetEnvironmentVariable("SteamAppId", appId.ToString());
            Environment.SetEnvironmentVariable("SteamGameId", appId.ToString());

            bool ok = false;
            try
            {
                ok = SteamAPI.Init();
            }
            catch
            {
                return;
            }

            if (!ok)
                return;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new frmMain(appId));
        }
    }
}
