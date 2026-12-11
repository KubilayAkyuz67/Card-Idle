using System;
using System.Windows.Forms;
using Steamworks;

namespace steam_idle
{
    public class HiddenIdleContext : ApplicationContext
    {
        private Timer callbackTimer;

        public HiddenIdleContext()
        {
            callbackTimer = new Timer();
            callbackTimer.Interval = 5000;
            callbackTimer.Tick += (s, e) =>
            {
                try { SteamAPI.RunCallbacks(); } catch { }
            };
            callbackTimer.Start();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try
                {
                    if (callbackTimer != null) callbackTimer.Stop();
                    SteamAPI.Shutdown();
                }
                catch { }
            }
            base.Dispose(disposing);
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

            Application.Run(new HiddenIdleContext());
        }
    }
}
