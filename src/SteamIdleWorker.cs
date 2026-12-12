using System;
using System.Drawing;
using System.Windows.Forms;
using Steamworks;

namespace steam_idle
{
    // Steam'in oyunu "Çalışıyor" olarak tanıması için gerçek bir pencere (mesaj döngüsü + HWND) gerekir.
    // Pencere kullanıcıya görünmez: görev çubuğunda yok, ekran dışında, tamamen saydam.
    public class IdleWindow : Form
    {
        private readonly Timer callbackTimer;

        public IdleWindow(long appId)
        {
            this.Text = "CardIdle Worker " + appId;
            this.ShowInTaskbar = false;
            this.FormBorderStyle = FormBorderStyle.FixedToolWindow;
            this.StartPosition = FormStartPosition.Manual;
            this.Location = new Point(-32000, -32000);
            this.Size = new Size(1, 1);
            this.Opacity = 0;

            callbackTimer = new Timer { Interval = 5000 };
            callbackTimer.Tick += (s, e) => { try { SteamAPI.RunCallbacks(); } catch { } };
            callbackTimer.Start();

            this.FormClosing += (s, e) =>
            {
                try { callbackTimer.Stop(); callbackTimer.Dispose(); SteamAPI.Shutdown(); } catch { }
            };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80; // WS_EX_TOOLWINDOW: Alt+Tab listesinde de görünmez
                return cp;
            }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args == null || args.Length == 0) return;

            long appId;
            if (!long.TryParse(args[0].Trim(), out appId) || appId <= 0) return;

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => { };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { };

            Environment.SetEnvironmentVariable("SteamAppId", appId.ToString());
            Environment.SetEnvironmentVariable("SteamGameId", appId.ToString());

            bool ok;
            try { ok = SteamAPI.Init(); } catch { return; }
            if (!ok) return;

            Application.EnableVisualStyles();
            Application.Run(new IdleWindow(appId));
        }
    }
}
