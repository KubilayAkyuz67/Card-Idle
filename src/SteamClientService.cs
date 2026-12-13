using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using HtmlAgilityPack;
using Microsoft.Win32.SafeHandles;

namespace SteamHayaletKart
{
    public static class AppLang
    {
        public static volatile bool IsEnglish = false;

        public static void SetLanguage(string lang)
        {
            IsEnglish = string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase);
        }

        public static string T(string tr, string en)
        {
            return IsEnglish ? en : tr;
        }
    }

    public enum FarmingMode
    {
        GeceZamanliGizli = 0,  // Özel oyunlarda önce gizli 2.1 saat kas, sonra gece penceresinde TEK TEK aç -> kart düşür -> hemen gizle
        SadeceGizliSure = 1,   // Hiçbir özel oyunu açma! Sadece hedef saate kadar gizli süre kas
        SadeceAcikOyunlar = 2, // Özel oyunlara dokunma, sadece açık oyunlardan kart düşür
        AnindaTekliGizli = 3   // Gece saatini beklemeden şimdi TEK TEK aç -> kart düşür -> hemen gizle (çıkışta/panikte anında gizler)
    }

    public class BlacklistedAppEntry
    {
        public int AppId { get; set; }
        public string Name { get; set; }
    }

    public class AppConfig
    {
        [ScriptIgnore]
        public string SteamLoginSecure { get; set; }
        [ScriptIgnore]
        public string SessionId { get; set; }
        [ScriptIgnore]
        public string ProfileUrl { get; set; }
        public int Mode { get; set; }
        public double TargetHiddenHours { get; set; }
        public int NightStartHour { get; set; }
        public int NightStartMinute { get; set; }
        public int NightEndHour { get; set; }
        public int NightEndMinute { get; set; }
        public bool AutoReprivateOnExit { get; set; }
        public int MaxParallelIdle { get; set; }
        public bool EnablePrivacyShield { get; set; }
        public bool Skip2HourThreshold { get; set; }
        public bool PreventSleep { get; set; }
        public bool ShutdownWhenDone { get; set; }
        public bool MostCardsFirst { get; set; }
        public int IdleBehavior { get; set; } // 0: Hızlı Mod, 1: Tek Tek, 2: Eş Zamanlı
        public int IdleSortOrder { get; set; } // 0: Alfabetik, 1: En çok kart, 2: En az kart
        public bool IdleOnlyPlayed { get; set; }
        public bool MinimizeToTray { get; set; }
        public string Language { get; set; }
        public List<int> PriorityAppIds { get; set; }
        public List<int> WhitelistAppIds { get; set; }
        [ScriptIgnore]
        public List<int> ProtectedPrivateApps { get; set; }
        [ScriptIgnore]
        public List<BlacklistedAppEntry> BlacklistedApps { get; set; }

        public AppConfig()
        {
            SteamLoginSecure = "";
            SessionId = "";
            ProfileUrl = "";
            Mode = (int)FarmingMode.GeceZamanliGizli;
            TargetHiddenHours = 2.1;
            NightStartHour = 1;
            NightStartMinute = 30;
            NightEndHour = 6;
            NightEndMinute = 30;
            AutoReprivateOnExit = true;
            MaxParallelIdle = 15;
            EnablePrivacyShield = false;
            Skip2HourThreshold = false;
            PreventSleep = true;
            ShutdownWhenDone = false;
            MostCardsFirst = false;
            IdleBehavior = 0;
            IdleSortOrder = 0;
            IdleOnlyPlayed = false;
            MinimizeToTray = false;
            Language = "tr";
            PriorityAppIds = new List<int>();
            WhitelistAppIds = new List<int>();
            ProtectedPrivateApps = new List<int>();
            BlacklistedApps = new List<BlacklistedAppEntry>();
        }
    }

    internal class EncryptedVaultPayload
    {
        public string SteamLoginSecure { get; set; }
        public string SessionId { get; set; }
        public string ProfileUrl { get; set; }
        public List<int> ProtectedPrivateApps { get; set; }
        public List<BlacklistedAppEntry> BlacklistedApps { get; set; }
    }

    public class PrivacyGuardState
    {
        public List<int> TemporarilyUnprivatedAppIds { get; set; }
        public string LastUpdated { get; set; }

        public PrivacyGuardState()
        {
            TemporarilyUnprivatedAppIds = new List<int>();
            LastUpdated = DateTime.Now.ToString("o");
        }
    }

    public class GameBadgeInfo
    {
        public int AppId { get; set; }
        public string Name { get; set; }
        public int CardsRemaining { get; set; }
        public double HoursPlayed { get; set; }
        public bool IsCurrentlyPrivate { get; set; }
        public bool IsProtectedPrivate { get; set; } // Başlangıçta özel olan veya kullanıcının gizli kalmasını istediği oyun
        public bool IsTemporarilyExposed { get; set; }
        public bool IsRunning { get; set; }
        public string StatusText { get; set; }

        public GameBadgeInfo()
        {
            Name = "";
            StatusText = AppLang.T("Beklemede", "Idle");
        }
    }

    internal static class NativeSecurityHelper
    {
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint DELETE_ACCESS = 0x00010000;
        private const uint FILE_READ_ATTRIBUTES = 0x00000080;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint FILE_SHARE_DELETE = 0x00000004;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
        private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x00000400;
        private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
        private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        private const int ERROR_FILE_NOT_FOUND = 2;
        private const int ERROR_PATH_NOT_FOUND = 3;
        private const uint MOVEFILE_REPLACE_EXISTING = 0x00000001;
        private const uint MOVEFILE_WRITE_THROUGH = 0x00000008;
        private const int FileDispositionInfo = 4;

        [StructLayout(LayoutKind.Sequential)]
        private struct FILE_DISPOSITION_INFO
        {
            [MarshalAs(UnmanagedType.U1)]
            public bool DeleteFile;
        }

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
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool MoveFileExW(string lpExistingFileName, string lpNewFileName, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetFileInformationByHandle(
            SafeFileHandle hFile,
            int FileInformationClass,
            ref FILE_DISPOSITION_INFO lpFileInformation,
            uint dwBufferSize);

        public static void AssertDirectoryNotReparsePoint(string dirPath)
        {
            if (string.IsNullOrWhiteSpace(dirPath))
                throw new ArgumentException("Geçersiz dizin yolu.");

            using (SafeFileHandle handle = CreateFileW(
                dirPath,
                FILE_READ_ATTRIBUTES,
                FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT,
                IntPtr.Zero))
            {
                if (handle.IsInvalid)
                {
                    int err = Marshal.GetLastWin32Error();
                    throw new IOException("Dizin güvenlik kontrolü başarısız (" + Path.GetFileName(dirPath) + ", Win32=" + err + ").");
                }

                BY_HANDLE_FILE_INFORMATION info;
                if (!GetFileInformationByHandle(handle, out info))
                {
                    int err = Marshal.GetLastWin32Error();
                    throw new IOException("Dizin özniteliği okunamadı (" + Path.GetFileName(dirPath) + ", Win32=" + err + ").");
                }

                if ((info.FileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                    throw new InvalidOperationException("Güvenlik engeli: Dizin bir ReparsePoint/Junction olamaz: " + Path.GetFileName(dirPath));

                if ((info.FileAttributes & FILE_ATTRIBUTE_DIRECTORY) == 0)
                    throw new InvalidOperationException("Güvenlik engeli: Beklenen konum bir dizin değil: " + Path.GetFileName(dirPath));
            }
        }

        public static bool CheckExistingFileNotReparsePoint(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return false;

            using (SafeFileHandle handle = CreateFileW(
                filePath,
                FILE_READ_ATTRIBUTES,
                FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_OPEN_REPARSE_POINT,
                IntPtr.Zero))
            {
                if (handle.IsInvalid)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err == ERROR_FILE_NOT_FOUND || err == ERROR_PATH_NOT_FOUND)
                        return false;
                    throw new IOException("Dosya güvenlik kontrolü başarısız (" + Path.GetFileName(filePath) + ", Win32=" + err + ").");
                }

                BY_HANDLE_FILE_INFORMATION info;
                if (!GetFileInformationByHandle(handle, out info))
                {
                    int err = Marshal.GetLastWin32Error();
                    throw new IOException("Dosya özniteliği okunamadı (" + Path.GetFileName(filePath) + ", Win32=" + err + ").");
                }

                if ((info.FileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                    throw new InvalidOperationException("Güvenlik engeli: Hedef dosya bir ReparsePoint/Symlink olamaz: " + Path.GetFileName(filePath));

                if ((info.FileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
                    throw new InvalidOperationException("Güvenlik engeli: Hedef dosya bir dizin olamaz: " + Path.GetFileName(filePath));

                return true;
            }
        }

        public static FileStream OpenReadLockedNoReparse(string filePath)
        {
            SafeFileHandle handle = CreateFileW(
                filePath,
                GENERIC_READ,
                FILE_SHARE_READ,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_OPEN_REPARSE_POINT,
                IntPtr.Zero);

            if (handle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new IOException("Dosya kilidi açılamadı (" + Path.GetFileName(filePath) + ", Win32=" + err + ").");
            }

            try
            {
                BY_HANDLE_FILE_INFORMATION info;
                if (!GetFileInformationByHandle(handle, out info))
                {
                    int err = Marshal.GetLastWin32Error();
                    throw new IOException("Dosya bilgisi alınamadı (" + Path.GetFileName(filePath) + ", Win32=" + err + ").");
                }

                if ((info.FileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                    throw new InvalidOperationException("Güvenlik engeli: Dosya bir ReparsePoint/Symlink olamaz: " + Path.GetFileName(filePath));

                if ((info.FileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
                    throw new InvalidOperationException("Güvenlik engeli: Dosya yolu bir dizin olamaz: " + Path.GetFileName(filePath));

                return new FileStream(handle, FileAccess.Read);
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }

        public static void ApplyCurrentUserDirectoryAcl(string dirPath)
        {
            AssertDirectoryNotReparsePoint(dirPath);
            using (var identity = WindowsIdentity.GetCurrent())
            {
                if (identity == null || identity.User == null) return;
                var sec = new DirectorySecurity();
                sec.SetAccessRuleProtection(true, false);
                sec.AddAccessRule(new FileSystemAccessRule(
                    identity.User,
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));
                sec.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));
                sec.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));
                Directory.SetAccessControl(dirPath, sec);
            }
        }

        public static void ApplyCurrentUserFileAcl(string filePath)
        {
            if (!CheckExistingFileNotReparsePoint(filePath)) return;
            using (var identity = WindowsIdentity.GetCurrent())
            {
                if (identity == null || identity.User == null) return;
                var sec = new FileSecurity();
                sec.SetAccessRuleProtection(true, false);
                sec.AddAccessRule(new FileSystemAccessRule(
                    identity.User,
                    FileSystemRights.FullControl,
                    AccessControlType.Allow));
                sec.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                    FileSystemRights.FullControl,
                    AccessControlType.Allow));
                sec.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                    FileSystemRights.FullControl,
                    AccessControlType.Allow));
                File.SetAccessControl(filePath, sec);
            }
        }

        public static void AtomicWriteProtectedFile(string dirPath, string targetPath, byte[] data, bool applyAcl)
        {
            AssertDirectoryNotReparsePoint(dirPath);
            string tmpPath = Path.Combine(dirPath, Path.GetFileName(targetPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (data != null && data.Length > 0)
                        fs.Write(data, 0, data.Length);
                    fs.Flush(true);
                }

                if (applyAcl)
                    ApplyCurrentUserFileAcl(tmpPath);

                // YAMA (CWE-367): hedefin reparse kontrolü handle tabanlı yapılır; yazma yol tabanlı
                // File.Replace/Move yerine MOVEFILE_REPLACE_EXISTING ile dizin girdisi üzerinden atomik taşınır.
                // Böylece kontrol ile yazma arasında hedef symlink'e çevrilse bile link hedefi takip edilmez.
                bool exists = CheckExistingFileNotReparsePoint(targetPath);
                if (exists)
                {
                    var attrs = File.GetAttributes(targetPath);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(targetPath, FileAttributes.Normal);
                }
                if (!MoveFileExW(tmpPath, targetPath, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
                {
                    int err = Marshal.GetLastWin32Error();
                    throw new IOException("Atomik yazma başarısız (" + Path.GetFileName(targetPath) + ", Win32=" + err + ").");
                }
                // ACL zaten tmp dosyasına uygulandı ve taşıma ile korundu; yol tabanlı ikinci ACL çağrısı kaldırıldı.
            }
            finally
            {
                try
                {
                    if (File.Exists(tmpPath))
                        File.Delete(tmpPath);
                }
                catch { }
            }
        }

        public static void SecureZeroAndDeleteFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return;

            bool isReparse = false;
            using (SafeFileHandle handle = CreateFileW(
                filePath,
                FILE_READ_ATTRIBUTES,
                FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_OPEN_REPARSE_POINT,
                IntPtr.Zero))
            {
                if (handle.IsInvalid)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err == ERROR_FILE_NOT_FOUND || err == ERROR_PATH_NOT_FOUND)
                        return;
                    throw new IOException("Silme öncesi dosya açılamadı (" + Path.GetFileName(filePath) + ", Win32=" + err + ").");
                }

                BY_HANDLE_FILE_INFORMATION info;
                if (GetFileInformationByHandle(handle, out info))
                    isReparse = (info.FileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0;
            }

            if (isReparse)
            {
                File.Delete(filePath);
                return;
            }

            try { File.SetAttributes(filePath, FileAttributes.Normal); } catch { }

            // YAMA (CWE-367/CWE-59): aynı handle üzerinden sıfırla ve sil; arada yol tabanlı yeniden açma yok.
            // Hardlink koruması: birden fazla bağ varsa sıfırlama diğer adları da bozacağı için reddet.
            using (SafeFileHandle h = CreateFileW(
                filePath,
                GENERIC_READ | GENERIC_WRITE | DELETE_ACCESS,
                0,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_OPEN_REPARSE_POINT,
                IntPtr.Zero))
            {
                if (h.IsInvalid)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err == ERROR_FILE_NOT_FOUND || err == ERROR_PATH_NOT_FOUND)
                        return;
                    throw new IOException("Güvenli silme için dosya açılamadı (" + Path.GetFileName(filePath) + ", Win32=" + err + ").");
                }

                BY_HANDLE_FILE_INFORMATION info2;
                if (!GetFileInformationByHandle(h, out info2))
                    throw new IOException("Güvenli silme özniteliği okunamadı.");
                if ((info2.FileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0 ||
                    (info2.FileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
                    throw new InvalidOperationException("Güvenlik engeli: Silinecek hedef reparse/dizin olamaz.");
                if (info2.NumberOfLinks > 1)
                    throw new InvalidOperationException("Güvenlik engeli: Hardlink'li dosya güvenli silinmez (" + Path.GetFileName(filePath) + ").");

                using (var fs = new FileStream(h, FileAccess.ReadWrite))
                {
                    long len = fs.Length;
                    if (len > 0)
                    {
                        fs.Position = 0;
                        byte[] zeros = new byte[(int)Math.Min(len, 8192L)];
                        long remaining = len;
                        while (remaining > 0)
                        {
                            int chunk = (int)Math.Min(remaining, zeros.Length);
                            fs.Write(zeros, 0, chunk);
                            remaining -= chunk;
                        }
                        fs.Flush(true);
                    }

                    var disp = new FILE_DISPOSITION_INFO { DeleteFile = true };
                    if (!SetFileInformationByHandle(fs.SafeFileHandle, FileDispositionInfo, ref disp, 1))
                    {
                        int err = Marshal.GetLastWin32Error();
                        throw new IOException("Güvenli silme başarısız (Win32=" + err + ").");
                    }
                }
            }
        }
    }

    public class StorageManager
    {
        private readonly string localSecureDir;
        private readonly string configPath;
        private readonly string vaultPath;
        private readonly string guardPath;
        private readonly JavaScriptSerializer serializer;
        private readonly object syncLock = new object();
        private readonly List<string> bufferedWarnings = new List<string>();
        private static readonly byte[] EntropyBytes = Encoding.UTF8.GetBytes("SteamHayaletKart_LocalVault_v1");

        public event Action<string> OnStorageWarning;

        private void ReportWarning(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            var handler = OnStorageWarning;
            if (handler != null)
            {
                handler(msg);
                return;
            }
            lock (syncLock)
            {
                if (bufferedWarnings.Count < 20)
                    bufferedWarnings.Add(msg);
            }
        }

        public List<string> DrainBufferedWarnings()
        {
            lock (syncLock)
            {
                var copy = bufferedWarnings.ToList();
                bufferedWarnings.Clear();
                return copy;
            }
        }

        public StorageManager(string appDirectory)
        {
            // OneDrive sızıntısını önlemek için tüm oturum, AppID ve gizlilik kayıtları yalnızca yerel AppData\Local altında DPAPI şifreli tutulur!
            localSecureDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteamHayaletKart");
            if (!Directory.Exists(localSecureDir))
                Directory.CreateDirectory(localSecureDir);

            NativeSecurityHelper.AssertDirectoryNotReparsePoint(localSecureDir);
            try { NativeSecurityHelper.ApplyCurrentUserDirectoryAcl(localSecureDir); }
            catch (Exception ex) { ReportWarning(AppLang.T("Dizin ACL uyarısı: ", "Directory ACL warning: ") + SteamClientService.SanitizeErrorMessage(ex.Message)); }

            configPath = Path.Combine(localSecureDir, "settings.json");
            vaultPath = Path.Combine(localSecureDir, "vault.dpapi");
            guardPath = Path.Combine(localSecureDir, "privacy_guard.dpapi");
            serializer = new JavaScriptSerializer { MaxJsonLength = 10 * 1024 * 1024 };

            try { NativeSecurityHelper.ApplyCurrentUserFileAcl(configPath); }
            catch (Exception ex) { ReportWarning(AppLang.T("Ayar ACL uyarısı: ", "Settings ACL warning: ") + SteamClientService.SanitizeErrorMessage(ex.Message)); }
            try { NativeSecurityHelper.ApplyCurrentUserFileAcl(vaultPath); }
            catch (Exception ex) { ReportWarning(AppLang.T("Kasa ACL uyarısı: ", "Vault ACL warning: ") + SteamClientService.SanitizeErrorMessage(ex.Message)); }
            try { NativeSecurityHelper.ApplyCurrentUserFileAcl(guardPath); }
            catch (Exception ex) { ReportWarning(AppLang.T("Koruma ACL uyarısı: ", "Guard ACL warning: ") + SteamClientService.SanitizeErrorMessage(ex.Message)); }

            try
            {
                if (File.Exists(vaultPath) && File.Exists(vaultPath + ".bak"))
                    NativeSecurityHelper.SecureZeroAndDeleteFile(vaultPath + ".bak");
                if (File.Exists(configPath) && File.Exists(configPath + ".bak"))
                    NativeSecurityHelper.SecureZeroAndDeleteFile(configPath + ".bak");
                if (File.Exists(guardPath) && File.Exists(guardPath + ".bak"))
                    NativeSecurityHelper.SecureZeroAndDeleteFile(guardPath + ".bak");
            }
            catch (Exception ex)
            {
                ReportWarning(AppLang.T("Eski kasa yedeği temizlik uyarısı: ", "Legacy vault backup cleanup warning: ") + SteamClientService.SanitizeErrorMessage(ex.Message));
            }
        }

        private void WriteEncrypted(string path, string plainJson)
        {
            byte[] plain = Encoding.UTF8.GetBytes(plainJson);
            try
            {
                byte[] enc = ProtectedData.Protect(plain, EntropyBytes, DataProtectionScope.CurrentUser);
                NativeSecurityHelper.AtomicWriteProtectedFile(localSecureDir, path, enc, true);
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }

        private string ReadEncrypted(string path)
        {
            string target = File.Exists(path) ? path : (File.Exists(path + ".bak") ? path + ".bak" : null);
            if (target == null) return null;
            NativeSecurityHelper.CheckExistingFileNotReparsePoint(target);
            byte[] enc = File.ReadAllBytes(target);
            byte[] plain = ProtectedData.Unprotect(enc, EntropyBytes, DataProtectionScope.CurrentUser);
            try
            {
                return Encoding.UTF8.GetString(plain);
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }

        public AppConfig LoadConfig()
        {
            lock (syncLock)
            {
                var cfg = new AppConfig();
                try
                {
                    if (NativeSecurityHelper.CheckExistingFileNotReparsePoint(configPath))
                    {
                        string json = File.ReadAllText(configPath, Encoding.UTF8);
                        var loaded = serializer.Deserialize<AppConfig>(json);
                        if (loaded != null) cfg = loaded;
                    }
                }
                catch (Exception ex)
                {
                    ReportWarning(AppLang.T("Ayar dosyası okuma uyarısı: ", "Settings read warning: ") + SteamClientService.SanitizeErrorMessage(ex.Message));
                }

                try
                {
                    string vaultJson = ReadEncrypted(vaultPath);
                    if (!string.IsNullOrEmpty(vaultJson))
                    {
                        var vault = serializer.Deserialize<EncryptedVaultPayload>(vaultJson);
                        if (vault != null)
                        {
                            cfg.SteamLoginSecure = vault.SteamLoginSecure ?? "";
                            cfg.SessionId = vault.SessionId ?? "";
                            cfg.ProfileUrl = vault.ProfileUrl ?? "";
                            cfg.ProtectedPrivateApps = vault.ProtectedPrivateApps ?? new List<int>();
                            cfg.BlacklistedApps = vault.BlacklistedApps ?? new List<BlacklistedAppEntry>();
                        }
                    }
                }
                catch (Exception ex)
                {
                    ReportWarning(AppLang.T("Şifreli kasa okuma uyarısı: ", "Encrypted vault read warning: ") + SteamClientService.SanitizeErrorMessage(ex.Message));
                }

                if (cfg.ProtectedPrivateApps == null)
                    cfg.ProtectedPrivateApps = new List<int>();
                if (cfg.PriorityAppIds == null)
                    cfg.PriorityAppIds = new List<int>();
                if (cfg.WhitelistAppIds == null)
                    cfg.WhitelistAppIds = new List<int>();
                if (string.IsNullOrEmpty(cfg.Language))
                    cfg.Language = "tr";
                if (cfg.ProtectedPrivateApps.Count > 0 && !File.Exists(configPath))
                    cfg.EnablePrivacyShield = true;
                if (cfg.BlacklistedApps == null)
                    cfg.BlacklistedApps = new List<BlacklistedAppEntry>();
                if (cfg.TargetHiddenHours < 0.5)
                    cfg.TargetHiddenHours = 2.1;
                if (cfg.MaxParallelIdle < 1)
                    cfg.MaxParallelIdle = 15;
                return cfg;
            }
        }

        public void SaveConfig(AppConfig cfg)
        {
            lock (syncLock)
            {
                try
                {
                    string json = serializer.Serialize(cfg);
                    NativeSecurityHelper.AtomicWriteProtectedFile(localSecureDir, configPath, Encoding.UTF8.GetBytes(json), true);

                    bool hasVaultContent =
                        !string.IsNullOrEmpty(cfg.SteamLoginSecure) ||
                        !string.IsNullOrEmpty(cfg.SessionId) ||
                        !string.IsNullOrEmpty(cfg.ProfileUrl) ||
                        (cfg.ProtectedPrivateApps != null && cfg.ProtectedPrivateApps.Count > 0) ||
                        (cfg.BlacklistedApps != null && cfg.BlacklistedApps.Count > 0);

                    if (hasVaultContent || File.Exists(vaultPath))
                    {
                        var vault = new EncryptedVaultPayload
                        {
                            SteamLoginSecure = cfg.SteamLoginSecure ?? "",
                            SessionId = cfg.SessionId ?? "",
                            ProfileUrl = cfg.ProfileUrl ?? "",
                            ProtectedPrivateApps = cfg.ProtectedPrivateApps ?? new List<int>(),
                            BlacklistedApps = cfg.BlacklistedApps ?? new List<BlacklistedAppEntry>()
                        };
                        WriteEncrypted(vaultPath, serializer.Serialize(vault));
                    }
                }
                catch (Exception ex)
                {
                    ReportWarning(AppLang.T("Ayar kaydetme uyarısı: ", "Settings save warning: ") + SteamClientService.SanitizeErrorMessage(ex.Message));
                }
            }
        }

        public void SecureDeleteVault(AppConfig cfg)
        {
            lock (syncLock)
            {
                if (cfg != null)
                {
                    cfg.SteamLoginSecure = "";
                    cfg.SessionId = "";
                    cfg.ProfileUrl = "";
                }

                try
                {
                    NativeSecurityHelper.SecureZeroAndDeleteFile(vaultPath);
                    NativeSecurityHelper.SecureZeroAndDeleteFile(vaultPath + ".bak");
                    NativeSecurityHelper.SecureZeroAndDeleteFile(vaultPath + ".tmp");
                    if (cfg != null)
                    {
                        string json = serializer.Serialize(cfg);
                        NativeSecurityHelper.AtomicWriteProtectedFile(localSecureDir, configPath, Encoding.UTF8.GetBytes(json), true);
                    }
                }
                catch (Exception ex)
                {
                    ReportWarning(AppLang.T("Kasa güvenli silme uyarısı: ", "Vault secure delete warning: ") + SteamClientService.SanitizeErrorMessage(ex.Message));
                }
            }
        }

        public PrivacyGuardState LoadGuard()
        {
            lock (syncLock)
            {
                try
                {
                    string json = ReadEncrypted(guardPath);
                    if (!string.IsNullOrEmpty(json))
                    {
                        var g = serializer.Deserialize<PrivacyGuardState>(json);
                        if (g != null && g.TemporarilyUnprivatedAppIds != null)
                            return g;
                    }
                }
                catch (Exception ex)
                {
                    ReportWarning(AppLang.T("Gizlilik koruma durumu okuma uyarısı: ", "Privacy guard read warning: ") + SteamClientService.SanitizeErrorMessage(ex.Message));
                }
                return new PrivacyGuardState();
            }
        }

        public bool SaveGuard(IEnumerable<int> exposedIds)
        {
            lock (syncLock)
            {
                try
                {
                    var state = new PrivacyGuardState
                    {
                        TemporarilyUnprivatedAppIds = exposedIds.Distinct().ToList(),
                        LastUpdated = DateTime.Now.ToString("o")
                    };
                    WriteEncrypted(guardPath, serializer.Serialize(state));
                    return true;
                }
                catch (Exception ex)
                {
                    ReportWarning(AppLang.T("Gizlilik koruma durumu kaydetme uyarısı: ", "Privacy guard save warning: ") + SteamClientService.SanitizeErrorMessage(ex.Message));
                    return false;
                }
            }
        }
    }

    public class SteamClientService
    {
        static SteamClientService()
        {
            // Ortak ağda eski SSL/TLS downgrade saldırılarına karşı yalnızca güçlü TLS 1.2 ve CRL kontrolü zorunlu!
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            ServicePointManager.CheckCertificateRevocationList = true;
        }

        public static string SanitizeErrorMessage(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return "";
            string s = Regex.Replace(msg, @"access_token=[^&\s""']+", "access_token=[REDACTED]", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"steamLoginSecure=[^;\s&""']+", "steamLoginSecure=[REDACTED]", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}", "[REDACTED_JWT]");
            return s;
        }

        public static string GenerateRandomSessionId()
        {
            byte[] bytes = new byte[12];
            using (var rng = new RNGCryptoServiceProvider())
                rng.GetBytes(bytes);
            var sb = new StringBuilder(24);
            foreach (byte b in bytes)
                sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        public static string ValidateSteamProfileUrl(string url, string fallbackSteamId64)
        {
            if (!string.IsNullOrWhiteSpace(url))
            {
                Uri uri;
                if (Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri) &&
                    uri.Scheme == Uri.UriSchemeHttps &&
                    string.Equals(uri.Host, "steamcommunity.com", StringComparison.OrdinalIgnoreCase) &&
                    (uri.AbsolutePath.StartsWith("/profiles/", StringComparison.OrdinalIgnoreCase) ||
                     uri.AbsolutePath.StartsWith("/id/", StringComparison.OrdinalIgnoreCase)))
                {
                    return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
                }
            }
            return string.IsNullOrEmpty(fallbackSteamId64) ? "" : ("https://steamcommunity.com/profiles/" + fallbackSteamId64);
        }

        private static string ReadResponseLimited(HttpWebResponse resp, int maxBytes)
        {
            using (var stream = resp.GetResponseStream())
            {
                if (stream == null) return "";
                using (var ms = new MemoryStream())
                {
                    byte[] buffer = new byte[8192];
                    int total = 0;
                    int read;
                    while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        total += read;
                        if (total > maxBytes)
                            throw new InvalidOperationException(AppLang.T("Sunucu yanıtı güvenli boyut sınırını aştı.", "Server response exceeded safe size limit."));
                        ms.Write(buffer, 0, read);
                    }
                    return Encoding.UTF8.GetString(ms.ToArray());
                }
            }
        }

        public class QrSessionInfo
        {
            public string ClientId { get; set; }
            public string RequestId { get; set; }
            public string ChallengeUrl { get; set; }
            public int IntervalSeconds { get; set; }
        }

        public static QrSessionInfo BeginQrLogin()
        {
            string inputJson = "{\"device_friendly_name\":\"CardIdle\",\"platform_type\":2}";
            string postBody = "input_json=" + Uri.EscapeDataString(inputJson);
            byte[] bodyBytes = Encoding.ASCII.GetBytes(postBody);

            var req = (HttpWebRequest)WebRequest.Create("https://api.steampowered.com/IAuthenticationService/BeginAuthSessionViaQR/v1/");
            req.Method = "POST";
            req.ContentType = "application/x-www-form-urlencoded";
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";
            req.AllowAutoRedirect = false;
            req.CachePolicy = new HttpRequestCachePolicy(HttpRequestCacheLevel.NoCacheNoStore);
            req.ContentLength = bodyBytes.Length;
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;

            using (var rs = req.GetRequestStream())
                rs.Write(bodyBytes, 0, bodyBytes.Length);

            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                string json = ReadResponseLimited(resp, 1024 * 1024);
                var ser = new JavaScriptSerializer();
                var root = ser.Deserialize<Dictionary<string, object>>(json);
                object respObj;
                if (root == null || !root.TryGetValue("response", out respObj) || !(respObj is Dictionary<string, object>))
                    throw new InvalidOperationException(AppLang.T("Geçersiz Steam QR yanıtı.", "Invalid Steam QR response."));
                var r = (Dictionary<string, object>)respObj;
                object ridObj, urlObj, intObj;
                // JavaScriptSerializer 53-bit üstü uint64 sayıları double'a çevirip son haneleri bozabileceği için client_id ham JSON'dan Regex ile okunur!
                var cidMatch = Regex.Match(json, @"""client_id""\s*:\s*""?(\d+)""?");
                if (!cidMatch.Success || !r.TryGetValue("request_id", out ridObj) || !r.TryGetValue("challenge_url", out urlObj))
                    throw new InvalidOperationException(AppLang.T("Eksik QR oturum alanı.", "Missing QR session field."));
                return new QrSessionInfo
                {
                    ClientId = cidMatch.Groups[1].Value,
                    RequestId = Convert.ToString(ridObj),
                    ChallengeUrl = Convert.ToString(urlObj),
                    IntervalSeconds = r.TryGetValue("interval", out intObj) ? Convert.ToInt32(intObj) : 5
                };
            }
        }

        public static bool PollQrLogin(QrSessionInfo session, out string steamLoginSecure, out string newChallengeUrl, out bool hadRemoteInteraction, out bool sessionExpired, out string errorMsg)
        {
            steamLoginSecure = "";
            newChallengeUrl = "";
            hadRemoteInteraction = false;
            sessionExpired = false;
            errorMsg = "";
            try
            {
                ulong cidNum;
                if (session == null || !ulong.TryParse(session.ClientId, out cidNum))
                {
                    errorMsg = AppLang.T("Geçersiz client_id.", "Invalid client_id.");
                    return false;
                }
                var ser = new JavaScriptSerializer();
                string reqIdJson = ser.Serialize(session.RequestId);
                // Steam Protobuf-JSON fixed64 alanlarını string olarak bekler; tırnaksız gönderimde uint64 >= 2^63 değerleri X-eresult=9 hatası verir.
                string inputJson = "{\"client_id\":\"" + cidNum.ToString(CultureInfo.InvariantCulture) + "\",\"request_id\":" + reqIdJson + "}";
                string postBody = "input_json=" + Uri.EscapeDataString(inputJson);
                byte[] bodyBytes = Encoding.ASCII.GetBytes(postBody);

                var req = (HttpWebRequest)WebRequest.Create("https://api.steampowered.com/IAuthenticationService/PollAuthSessionStatus/v1/");
                req.Method = "POST";
                req.ContentType = "application/x-www-form-urlencoded";
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";
                req.AllowAutoRedirect = false;
                req.CachePolicy = new HttpRequestCachePolicy(HttpRequestCacheLevel.NoCacheNoStore);
                req.ContentLength = bodyBytes.Length;
                req.Timeout = 15000;
                req.ReadWriteTimeout = 15000;

                using (var rs = req.GetRequestStream())
                    rs.Write(bodyBytes, 0, bodyBytes.Length);

                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    string eresult = resp.Headers["X-eresult"] ?? "";
                    if (!string.IsNullOrEmpty(eresult) && eresult != "1")
                    {
                        if (eresult == "27" || eresult == "9")
                        {
                            sessionExpired = true;
                            return false;
                        }
                        errorMsg = AppLang.T("Steam QR yanıt hatası (X-eresult=", "Steam QR response error (X-eresult=") + eresult + ").";
                        return false;
                    }

                    string json = ReadResponseLimited(resp, 1024 * 1024);
                    var root = ser.Deserialize<Dictionary<string, object>>(json);
                    object respObj;
                    if (root == null || !root.TryGetValue("response", out respObj) || !(respObj is Dictionary<string, object>))
                        return false;
                    var r = (Dictionary<string, object>)respObj;

                    object hriObj;
                    if (r.TryGetValue("had_remote_interaction", out hriObj) && hriObj is bool)
                        hadRemoteInteraction = (bool)hriObj;

                    object ncuObj, atObj, rtObj;
                    if (r.TryGetValue("new_challenge_url", out ncuObj) && ncuObj != null)
                        newChallengeUrl = Convert.ToString(ncuObj);
                    var nciMatch = Regex.Match(json, @"""new_client_id""\s*:\s*""?(\d+)""?");
                    if (nciMatch.Success)
                    {
                        ulong nextCid;
                        if (ulong.TryParse(nciMatch.Groups[1].Value, out nextCid))
                            session.ClientId = nextCid.ToString(CultureInfo.InvariantCulture);
                    }

                    string accessToken = (r.TryGetValue("access_token", out atObj) && atObj != null) ? Convert.ToString(atObj) : "";
                    string refreshToken = (r.TryGetValue("refresh_token", out rtObj) && rtObj != null) ? Convert.ToString(rtObj) : "";

                    if (string.IsNullOrEmpty(accessToken) && !string.IsNullOrEmpty(refreshToken))
                    {
                        string sidFromRt = ExtractSteamIdFromJwt(refreshToken);
                        if (!string.IsNullOrEmpty(sidFromRt))
                        {
                            string exErr;
                            accessToken = ExchangeRefreshTokenForAccessToken(refreshToken, sidFromRt, out exErr);
                            if (string.IsNullOrEmpty(accessToken) && !string.IsNullOrEmpty(exErr))
                            {
                                errorMsg = AppLang.T("Token değişim hatası: ", "Token exchange error: ") + SanitizeErrorMessage(exErr);
                                return false;
                            }
                        }
                    }

                    if (!string.IsNullOrEmpty(accessToken))
                    {
                        string steamId64 = ExtractSteamIdFromJwt(accessToken);
                        if (!string.IsNullOrEmpty(steamId64))
                        {
                            steamLoginSecure = Uri.EscapeDataString(steamId64 + "||" + accessToken);
                            return true;
                        }
                    }
                    return false;
                }
            }
            catch (Exception ex)
            {
                errorMsg = SanitizeErrorMessage(ex.Message);
                return false;
            }
        }

        private static string ExchangeRefreshTokenForAccessToken(string refreshToken, string steamId64, out string err)
        {
            err = "";
            try
            {
                ulong sid;
                if (!ulong.TryParse(steamId64, out sid)) { err = AppLang.T("Geçersiz SteamID", "Invalid SteamID"); return ""; }
                var ser = new JavaScriptSerializer();
                string inputJson = ser.Serialize(new Dictionary<string, object>
                {
                    { "refresh_token", refreshToken },
                    { "steamid", sid.ToString(CultureInfo.InvariantCulture) },
                    { "renewal_type", 1 }
                });
                string postBody = "input_json=" + Uri.EscapeDataString(inputJson);
                byte[] bodyBytes = Encoding.ASCII.GetBytes(postBody);

                var req = (HttpWebRequest)WebRequest.Create("https://api.steampowered.com/IAuthenticationService/GenerateAccessTokenForApp/v1/");
                req.Method = "POST";
                req.ContentType = "application/x-www-form-urlencoded";
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";
                req.AllowAutoRedirect = false;
                req.CachePolicy = new HttpRequestCachePolicy(HttpRequestCacheLevel.NoCacheNoStore);
                req.ContentLength = bodyBytes.Length;
                req.Timeout = 15000;
                req.ReadWriteTimeout = 15000;

                using (var rs = req.GetRequestStream())
                    rs.Write(bodyBytes, 0, bodyBytes.Length);

                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    string json = ReadResponseLimited(resp, 1024 * 1024);
                    var root = ser.Deserialize<Dictionary<string, object>>(json);
                    object respObj, atObj;
                    if (root != null && root.TryGetValue("response", out respObj) && respObj is Dictionary<string, object>)
                    {
                        var r = (Dictionary<string, object>)respObj;
                        if (r.TryGetValue("access_token", out atObj) && atObj != null)
                            return Convert.ToString(atObj);
                    }
                    err = "X-eresult=" + (resp.Headers["X-eresult"] ?? "");
                }
            }
            catch (Exception ex) { err = ex.Message; }
            return "";
        }

        private static string ExtractSteamIdFromJwt(string jwt)
        {
            try
            {
                var parts = jwt.Split('.');
                if (parts.Length != 3 || string.IsNullOrWhiteSpace(parts[2])) return "";
                string payload = parts[1].Replace('-', '+').Replace('_', '/');
                while (payload.Length % 4 != 0) payload += "=";
                string json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
                var ser = new JavaScriptSerializer();
                var dict = ser.Deserialize<Dictionary<string, object>>(json);
                object subObj;
                if (dict != null && dict.TryGetValue("sub", out subObj) && subObj != null)
                {
                    string sub = Convert.ToString(subObj).Trim();
                    if (Regex.IsMatch(sub, @"^\d{17}$"))
                        return sub;
                }
            }
            catch { }
            return "";
        }

        public static string ExtractSteamId64(string steamLoginSecure)
        {
            if (string.IsNullOrWhiteSpace(steamLoginSecure)) return "";
            string decoded = Uri.UnescapeDataString(steamLoginSecure.Trim());
            int idx = decoded.IndexOf("||", StringComparison.Ordinal);
            if (idx > 0)
            {
                string sid = decoded.Substring(0, idx).Trim();
                if (Regex.IsMatch(sid, @"^\d{17}$"))
                    return sid;
            }
            return "";
        }

        public static string ExtractAccessToken(string steamLoginSecure)
        {
            if (string.IsNullOrWhiteSpace(steamLoginSecure)) return "";
            string decoded = Uri.UnescapeDataString(steamLoginSecure.Trim());
            int idx = decoded.IndexOf("||", StringComparison.Ordinal);
            if (idx > 0 && idx + 2 < decoded.Length)
                return decoded.Substring(idx + 2).Trim();
            return "";
        }

        public static HashSet<int> GetPrivateAppIds(string steamLoginSecure)
        {
            var result = new HashSet<int>();
            string token = ExtractAccessToken(steamLoginSecure);
            if (string.IsNullOrEmpty(token))
                throw new InvalidOperationException(AppLang.T("steamLoginSecure içinden JWT access_token çıkarılamadı.", "Could not extract JWT access_token from steamLoginSecure."));

            // Not: Steam IAccountPrivateAppsService/GetPrivateAppList/v1 sadece GET kabul eder (POST -> HTTP 405, Allow: GET).
            // Önbelleğe yazmayı engellemek için NoCacheNoStore uygulanır ve hata mesajları SanitizeErrorMessage ile maskelenir.
            string url = "https://api.steampowered.com/IAccountPrivateAppsService/GetPrivateAppList/v1/?access_token=" + Uri.EscapeDataString(token);
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";
            req.AllowAutoRedirect = false;
            req.CachePolicy = new HttpRequestCachePolicy(HttpRequestCacheLevel.NoCacheNoStore);
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;

            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    string json = ReadResponseLimited(resp, 2 * 1024 * 1024);
                    var ser = new JavaScriptSerializer();
                    var root = ser.Deserialize<Dictionary<string, object>>(json);
                    object respObj, privObj, appidsObj;
                    if (root != null && root.TryGetValue("response", out respObj) && respObj is Dictionary<string, object>)
                    {
                        var rDict = (Dictionary<string, object>)respObj;
                        if (rDict.TryGetValue("private_apps", out privObj) && privObj is Dictionary<string, object>)
                        {
                            var pDict = (Dictionary<string, object>)privObj;
                            if (pDict.TryGetValue("appids", out appidsObj) && appidsObj is System.Collections.IEnumerable)
                            {
                                foreach (object item in (System.Collections.IEnumerable)appidsObj)
                                {
                                    int id;
                                    if (int.TryParse(Convert.ToString(item), out id) && id > 0)
                                        result.Add(id);
                                }
                            }
                        }
                    }
                }
            }
            catch (WebException wex)
            {
                var httpResp = wex.Response as HttpWebResponse;
                if (httpResp != null && httpResp.StatusCode == HttpStatusCode.Unauthorized)
                    throw;
                throw new InvalidOperationException(AppLang.T("Özel oyun listesi alınamadı: ", "Failed to fetch private game list: ") + SanitizeErrorMessage(wex.Message));
            }
            return result;
        }

        public static bool SetAppsPrivacy(string steamLoginSecure, IEnumerable<int> appIds, bool makePrivate, out string errorMsg)
        {
            errorMsg = "";
            var list = appIds != null ? appIds.Distinct().ToList() : new List<int>();
            if (list.Count == 0) return true;

            string token = ExtractAccessToken(steamLoginSecure);
            if (string.IsNullOrEmpty(token))
            {
                errorMsg = AppLang.T("Geçerli access_token bulunamadı.", "Valid access_token not found.");
                return false;
            }

            try
            {
                // access_token URL query string yerine POST form body içinde gönderilir
                string url = "https://api.steampowered.com/IAccountPrivateAppsService/ToggleAppPrivacy/v1/";
                var sb = new StringBuilder();
                sb.Append("access_token=").Append(Uri.EscapeDataString(token));
                sb.Append("&private=").Append(makePrivate ? "true" : "false");
                for (int i = 0; i < list.Count; i++)
                {
                    sb.Append("&appids[").Append(i).Append("]=").Append(list[i]);
                }

                byte[] bodyBytes = Encoding.ASCII.GetBytes(sb.ToString());
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = "application/x-www-form-urlencoded";
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";
                req.AllowAutoRedirect = false;
                req.CachePolicy = new HttpRequestCachePolicy(HttpRequestCacheLevel.NoCacheNoStore);
                req.ContentLength = bodyBytes.Length;
                req.Timeout = 15000;
                req.ReadWriteTimeout = 15000;

                using (var reqStream = req.GetRequestStream())
                {
                    reqStream.Write(bodyBytes, 0, bodyBytes.Length);
                }

                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    string eresult = resp.Headers["X-eresult"] ?? "";
                    if (resp.StatusCode == HttpStatusCode.OK && (eresult == "1" || eresult == "29"))
                    {
                        return true;
                    }
                    errorMsg = "Steam EResult: " + eresult + " (HTTP " + (int)resp.StatusCode + ")";
                    return false;
                }
            }
            catch (Exception ex)
            {
                errorMsg = SanitizeErrorMessage(ex.Message);
                return false;
            }
        }

        public static List<GameBadgeInfo> FetchBadgesWithCardDrops(AppConfig cfg, HashSet<int> currentPrivateIds)
        {
            var games = new Dictionary<int, GameBadgeInfo>();
            string steamId64 = ExtractSteamId64(cfg.SteamLoginSecure);
            string baseUrl = ValidateSteamProfileUrl(cfg.ProfileUrl, steamId64);

            if (string.IsNullOrEmpty(baseUrl))
                throw new InvalidOperationException(AppLang.T("Geçerli Steam Profil URL veya SteamID64 bulunamadı.", "Valid Steam Profile URL or SteamID64 not found."));

            string sessionId = !string.IsNullOrWhiteSpace(cfg.SessionId)
                ? cfg.SessionId.Trim()
                : GenerateRandomSessionId();

            var blacklistedIds = new HashSet<int>(
                cfg.BlacklistedApps != null ? cfg.BlacklistedApps.Select(b => b.AppId) : Enumerable.Empty<int>());

            int maxPage = 1;
            for (int page = 1; page <= maxPage && page <= 25; page++)
            {
                string pageUrl = baseUrl + "/badges/?l=english&p=" + page;
                string html = DownloadSteamPage(pageUrl, cfg.SteamLoginSecure, sessionId);
                if (string.IsNullOrEmpty(html))
                    break;

                if (page == 1 && (html.Contains("g_steamID = false") || (!html.Contains("badges_sheet") && html.Contains("/login/"))))
                    throw new UnauthorizedAccessException(AppLang.T(
                        "Steam oturum süresi dolmuş veya çerez geçersiz! '📱 QR Giriş' veya 'Çerez' ile yeniden bağlanın.",
                        "Steam session expired or cookie is invalid! Reconnect using '📱 QR Login' or 'Cookie'."));

                if (page == 1)
                {
                    var pageMatches = Regex.Matches(html, @"[?&]p=(\d+)");
                    foreach (Match pm in pageMatches)
                    {
                        int pNum;
                        if (int.TryParse(pm.Groups[1].Value, out pNum) && pNum > maxPage)
                            maxPage = pNum;
                    }
                }

                var doc = new HtmlAgilityPack.HtmlDocument();
                doc.LoadHtml(html);

                var rows = doc.DocumentNode.SelectNodes("//div[contains(@class, 'badge_row')]");
                if (rows == null || rows.Count == 0)
                    break;

                int dropsFoundOnThisPage = 0;
                foreach (var row in rows)
                {
                    var linkNode = row.SelectSingleNode(".//a[contains(@class, 'badge_row_overlay')]");
                    if (linkNode == null) continue;
                    string href = linkNode.GetAttributeValue("href", "");
                    var appMatch = Regex.Match(href, @"/gamecards/(\d+)");
                    if (!appMatch.Success) continue;

                    int appId;
                    if (!int.TryParse(appMatch.Groups[1].Value, out appId)) continue;
                    if (blacklistedIds.Contains(appId)) continue;

                    var dropNode = row.SelectSingleNode(".//span[contains(@class, 'progress_info_bold')]");
                    if (dropNode == null) continue;
                    string dropText = WebUtility.HtmlDecode(dropNode.InnerText ?? "").Trim();
                    var dropMatch = Regex.Match(dropText, @"(\d+)\s+card\s+drops?\s+remaining", RegexOptions.IgnoreCase);
                    if (!dropMatch.Success) continue;

                    int cardsRem;
                    if (!int.TryParse(dropMatch.Groups[1].Value, out cardsRem) || cardsRem <= 0)
                        continue;

                    dropsFoundOnThisPage++;

                    double hours = 0.0;
                    var timeNode = row.SelectSingleNode(".//div[contains(@class, 'badge_title_stats_playtime')]");
                    if (timeNode != null)
                    {
                        string timeText = WebUtility.HtmlDecode(timeNode.InnerText ?? "").Trim();
                        var timeMatch = Regex.Match(timeText, @"([\d\.,]+)\s+hrs\s+on\s+record", RegexOptions.IgnoreCase);
                        if (timeMatch.Success)
                        {
                            string numStr = timeMatch.Groups[1].Value.Replace(',', '.');
                            double.TryParse(numStr, NumberStyles.Any, CultureInfo.InvariantCulture, out hours);
                        }
                    }

                    string gameName = "App " + appId;
                    var infoLink = row.SelectSingleNode(".//a[contains(@class, 'how_to_get_card_drops')]");
                    if (infoLink != null)
                    {
                        string hrefJs = WebUtility.HtmlDecode(infoLink.GetAttributeValue("href", ""));
                        var jsMatch = Regex.Match(hrefJs, @"ShowCardDropInfo\(\s*""([^""]+)""");
                        if (jsMatch.Success && !string.IsNullOrWhiteSpace(jsMatch.Groups[1].Value))
                            gameName = jsMatch.Groups[1].Value.Trim();
                    }
                    if (gameName == "App " + appId)
                    {
                        var titleNode = row.SelectSingleNode(".//div[contains(@class, 'badge_title') and not(contains(@class, 'badge_title_'))]");
                        if (titleNode != null)
                        {
                            string directText = string.Join(" ", titleNode.ChildNodes
                                .Where(n => n.NodeType == HtmlNodeType.Text)
                                .Select(n => WebUtility.HtmlDecode(n.InnerText).Trim())
                                .Where(s => !string.IsNullOrEmpty(s)));
                            if (!string.IsNullOrEmpty(directText))
                                gameName = Regex.Replace(directText, @"\s+", " ").Trim();
                        }
                    }

                    bool isPriv = currentPrivateIds != null && currentPrivateIds.Contains(appId);
                    bool isProt = isPriv || (cfg.ProtectedPrivateApps != null && cfg.ProtectedPrivateApps.Contains(appId));

                    games[appId] = new GameBadgeInfo
                    {
                        AppId = appId,
                        Name = gameName,
                        CardsRemaining = cardsRem,
                        HoursPlayed = hours,
                        IsCurrentlyPrivate = isPriv,
                        IsProtectedPrivate = isProt
                    };
                }

                // Steam sıralamasında kart düşme hakkı olanlar ilk sayfalardadır; hiç kalmadıysa boşuna 20 sayfa taramaya gerek yok (ama ilk 3 sayfaya kesin bak)
                if (page >= 3 && dropsFoundOnThisPage == 0)
                    break;
            }

            return games.Values.OrderByDescending(g => g.IsProtectedPrivate).ThenByDescending(g => g.HoursPlayed).ToList();
        }

        private static string DownloadSteamPage(string url, string steamLoginSecure, string sessionId)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";
            req.AllowAutoRedirect = false;
            req.Timeout = 20000;
            req.ReadWriteTimeout = 20000;
            req.CookieContainer = new CookieContainer();

            string cleanSls = steamLoginSecure.Trim();
            if (!cleanSls.Contains("%"))
                cleanSls = Uri.EscapeDataString(cleanSls);

            req.CookieContainer.Add(new Cookie("steamLoginSecure", cleanSls, "/", "steamcommunity.com") { Secure = true, HttpOnly = true });
            req.CookieContainer.Add(new Cookie("sessionid", sessionId, "/", "steamcommunity.com") { Secure = true, HttpOnly = true });
            req.CookieContainer.Add(new Cookie("birthtime", "568022401", "/", "steamcommunity.com") { Secure = true });
            req.CookieContainer.Add(new Cookie("mature_content", "1", "/", "steamcommunity.com") { Secure = true });

            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                if ((int)resp.StatusCode >= 300 && (int)resp.StatusCode < 400)
                {
                    string loc = resp.Headers["Location"] ?? "";
                    if (loc.IndexOf("/login/", StringComparison.OrdinalIgnoreCase) >= 0)
                        throw new UnauthorizedAccessException(AppLang.T(
                            "Steam oturum süresi dolmuş! '📱 QR Giriş' veya 'Çerez' ile yeniden bağlanın.",
                            "Steam session expired! Reconnect using '📱 QR Login' or 'Cookie'."));
                }
                return ReadResponseLimited(resp, 10 * 1024 * 1024);
            }
        }
    }
}
