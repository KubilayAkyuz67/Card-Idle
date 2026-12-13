using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;
using Steamworks;

namespace steam_idle
{
    // Steam'in oyunu "Çalışıyor" olarak tanıması için gerçek bir pencere (mesaj döngüsü + HWND) gerekir.
    // Pencere kullanıcıya görünmez: görev çubuğunda yok, ekran dışında, tamamen saydam.
    public class IdleWindow : Form
    {
        private readonly System.Windows.Forms.Timer callbackTimer;

        public IdleWindow(long appId)
        {
            this.Text = "CardIdle Worker " + appId;
            this.ShowInTaskbar = false;
            this.FormBorderStyle = FormBorderStyle.FixedToolWindow;
            this.StartPosition = FormStartPosition.Manual;
            this.Location = new Point(-32000, -32000);
            this.Size = new Size(1, 1);
            this.Opacity = 0;

            callbackTimer = new System.Windows.Forms.Timer { Interval = 5000 };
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

    // Program sınıfında Steamworks tiplerine doğrudan referans verilmez; böylece JIT,
    // Main içindeki SHA-256 ve kilit doğrulaması tamamlanmadan Steamworks.NET.dll'i yüklemez.
    internal static class IdleRunner
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Run(long appId, string workerDir)
        {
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
                ok = false;
            }

            // Madde 1.a: SteamAPI.Init() hemen ardından yüklü modüllerin ve bellekteki steam_api.dll başlığının SHA-256/kimlik doğrulaması
            Program.VerifyLoadedModulesPostInitOrDie(workerDir, typeof(SteamAPI).Assembly);

            if (!ok) return;

            Application.EnableVisualStyles();
            Application.Run(new IdleWindow(appId));
        }
    }

    static class Program
    {
        private const string ExpectedSteamworksNetSha256 = "1F901D2D7163C7A5BE1B66FBE03BA22184933886C2959F9DD87393D3BD67CABD";
        private const string ExpectedSteamApiSha256 = "AF17DF745250D1814EAA274FFF7B0FAEB43381E6762E026267E5859778477ABD";

        private const uint GENERIC_READ = 0x80000000;
        private const uint FILE_READ_ATTRIBUTES = 0x00000080;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint FILE_SHARE_DELETE = 0x00000004;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
        private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x00000400;
        private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
        private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;

        private static FileStream s_lockedNet;
        private static FileStream s_lockedApi;
        private static IntPtr s_preloadedApiMod = IntPtr.Zero;
        private static byte[] s_expectedApiHeader;

        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BY_HANDLE_FILE_INFORMATION
        {
            public uint FileAttributes;
            public FILETIME CreationTime;
            public FILETIME LastAccessTime;
            public FILETIME LastWriteTime;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(
            SafeFileHandle hFile,
            out BY_HANDLE_FILE_INFORMATION lpFileInformation);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string lpLibFileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandleW(string lpModuleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetModuleFileNameW(IntPtr hModule, StringBuilder lpFilename, int nSize);

        private static bool IsDirectoryCleanNoReparse(string dirPath)
        {
            try
            {
                using (SafeFileHandle h = CreateFileW(
                    dirPath,
                    FILE_READ_ATTRIBUTES,
                    FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                    IntPtr.Zero,
                    OPEN_EXISTING,
                    FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT,
                    IntPtr.Zero))
                {
                    if (h.IsInvalid) return false;
                    BY_HANDLE_FILE_INFORMATION info;
                    if (!GetFileInformationByHandle(h, out info)) return false;
                    if ((info.FileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0) return false;
                    if ((info.FileAttributes & FILE_ATTRIBUTE_DIRECTORY) == 0) return false;
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static FileStream OpenReadLockedNoReparse(string filePath)
        {
            SafeFileHandle h = CreateFileW(
                filePath,
                GENERIC_READ,
                FILE_SHARE_READ,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_OPEN_REPARSE_POINT,
                IntPtr.Zero);
            if (h.IsInvalid)
            {
                h.Dispose();
                return null;
            }
            try
            {
                BY_HANDLE_FILE_INFORMATION info;
                if (!GetFileInformationByHandle(h, out info))
                {
                    h.Dispose();
                    return null;
                }
                if ((info.FileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0 ||
                    (info.FileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
                {
                    h.Dispose();
                    return null;
                }
                return new FileStream(h, FileAccess.Read);
            }
            catch
            {
                h.Dispose();
                return null;
            }
        }

        private static string ComputeSha256Hex(Stream s)
        {
            s.Position = 0;
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(s);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                    sb.Append(hash[i].ToString("X2"));
                return sb.ToString();
            }
        }

        private static bool ConstantTimeEqualsAscii(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private static bool ConstantTimeEqualsBytes(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }

        internal static void VerifyLoadedModulesPostInitOrDie(string workerDir, Assembly steamworksAsm)
        {
            try
            {
                if (steamworksAsm == null || string.IsNullOrEmpty(steamworksAsm.Location))
                    Environment.Exit(99);

                string expectedNet = Path.GetFullPath(Path.Combine(workerDir, "Steamworks.NET.dll"));
                string expectedApi = Path.GetFullPath(Path.Combine(workerDir, "steam_api.dll"));
                string expectedExe = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);

                string actualNet = Path.GetFullPath(steamworksAsm.Location);
                if (!string.Equals(actualNet, expectedNet, StringComparison.OrdinalIgnoreCase))
                    Environment.Exit(99);

                if (s_lockedNet == null || !ConstantTimeEqualsAscii(ComputeSha256Hex(s_lockedNet), ExpectedSteamworksNetSha256))
                    Environment.Exit(99);

                IntPtr hApi = GetModuleHandleW("steam_api.dll");
                if (hApi == IntPtr.Zero || hApi != s_preloadedApiMod)
                    Environment.Exit(99);

                var pathBuf = new StringBuilder(1024);
                uint pathLen = GetModuleFileNameW(hApi, pathBuf, pathBuf.Capacity);
                if (pathLen == 0)
                    Environment.Exit(99);

                string actualApi = Path.GetFullPath(pathBuf.ToString());
                if (!string.Equals(actualApi, expectedApi, StringComparison.OrdinalIgnoreCase))
                    Environment.Exit(99);

                if (s_lockedApi == null || !ConstantTimeEqualsAscii(ComputeSha256Hex(s_lockedApi), ExpectedSteamApiSha256))
                    Environment.Exit(99);

                if (s_expectedApiHeader == null || s_expectedApiHeader.Length < 512)
                    Environment.Exit(99);

                byte[] memHeader = new byte[s_expectedApiHeader.Length];
                Marshal.Copy(hApi, memHeader, 0, memHeader.Length);
                if (!ConstantTimeEqualsBytes(memHeader, s_expectedApiHeader))
                {
                    int peOffset = BitConverter.ToInt32(s_expectedApiHeader, 0x3C);
                    if (peOffset < 0x40 || peOffset + 0x38 > s_expectedApiHeader.Length)
                        Environment.Exit(99);

                    // Windows x86 ASLR, DLL'i farkli adrese tasidiginda bellekteki OPTIONAL_HEADER32.ImageBase (peOffset + 0x34) alanini hApi ile gunceller.
                    byte[] expectedRelocated = (byte[])s_expectedApiHeader.Clone();
                    byte[] actualBase = BitConverter.GetBytes(hApi.ToInt32());
                    Buffer.BlockCopy(actualBase, 0, expectedRelocated, peOffset + 0x34, 4);
                    if (!ConstantTimeEqualsBytes(memHeader, expectedRelocated))
                        Environment.Exit(99);
                }

                string mainExe = Path.GetFullPath(Process.GetCurrentProcess().MainModule.FileName);
                if (!string.Equals(mainExe, expectedExe, StringComparison.OrdinalIgnoreCase))
                    Environment.Exit(99);
            }
            catch
            {
                Environment.Exit(99);
            }
        }

        [STAThread]
        static void Main(string[] args)
        {
            if (args == null || args.Length == 0) return;

            long appId;
            if (!long.TryParse(args[0].Trim(), out appId) || appId <= 0) return;

            string exePath = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
            string workerDir = Path.GetDirectoryName(exePath);
            if (string.IsNullOrEmpty(workerDir) || !IsDirectoryCleanNoReparse(workerDir))
            {
                Environment.Exit(98);
                return;
            }

            string netPath = Path.GetFullPath(Path.Combine(workerDir, "Steamworks.NET.dll"));
            string apiPath = Path.GetFullPath(Path.Combine(workerDir, "steam_api.dll"));

            // Process yaşam döngüsü boyunca yazma kilitlerini (FileShare.Read) tut ve yüklemeden ÖNCE SHA-256 doğrula
            s_lockedNet = OpenReadLockedNoReparse(netPath);
            s_lockedApi = OpenReadLockedNoReparse(apiPath);
            if (s_lockedNet == null || s_lockedApi == null)
            {
                Environment.Exit(99);
                return;
            }

            string actualNetHash = ComputeSha256Hex(s_lockedNet);
            string actualApiHash = ComputeSha256Hex(s_lockedApi);
            if (!ConstantTimeEqualsAscii(actualNetHash, ExpectedSteamworksNetSha256) ||
                !ConstantTimeEqualsAscii(actualApiHash, ExpectedSteamApiSha256))
            {
                Environment.Exit(99);
                return;
            }

            s_expectedApiHeader = new byte[512];
            s_lockedApi.Position = 0;
            int headerRead = s_lockedApi.Read(s_expectedApiHeader, 0, s_expectedApiHeader.Length);
            if (headerRead != s_expectedApiHeader.Length)
            {
                Environment.Exit(99);
                return;
            }

            // Kilitler tutulu haldeyken tam yoldan modülleri yükle
            s_preloadedApiMod = LoadLibraryW(apiPath);
            if (s_preloadedApiMod == IntPtr.Zero)
            {
                Environment.Exit(99);
                return;
            }

            try
            {
                Assembly loadedNet = Assembly.LoadFrom(netPath);
                if (loadedNet == null)
                {
                    Environment.Exit(99);
                    return;
                }
            }
            catch
            {
                Environment.Exit(99);
                return;
            }

            IdleRunner.Run(appId, workerDir);
        }
    }
}
