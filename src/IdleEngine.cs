using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace SteamHayaletKart
{
    public class IdleEngine
    {
        private readonly string baseDir;
        private readonly string workerExePath;
        private readonly StorageManager storage;
        private readonly Dictionary<int, Process> runningProcesses = new Dictionary<int, Process>();
        private readonly List<FileStream> heldRuntimeLocks = new List<FileStream>();
        private readonly HashSet<int> temporarilyExposedApps = new HashSet<int>();
        private readonly object procLock = new object();

        private readonly object fastLock = new object();
        private bool fastCycleInSwitchPhase = false;
        private DateTime fastPhaseStartedUtc = DateTime.MinValue;
        private int fastSwitchIndex = 0;
        private List<int> fastSwitchQueue = new List<int>();
        private bool fastCycleNeedsBadgeRefresh = false;
        private int lastSoloPulseAppId = 0;
        private DateTime lastSoloPulseUtc = DateTime.MinValue;

        private const double FastBulkWarmupMinutes = 10.0;
        private const double FastSoloSwitchSeconds = 40.0;
        private const double FastSoloPulseMinutes = 10.0;

        public event Action<string> OnLog;

        public void ResetFastModeCycle()
        {
            lock (fastLock)
            {
                fastCycleInSwitchPhase = false;
                fastPhaseStartedUtc = DateTime.MinValue;
                fastSwitchIndex = 0;
                fastSwitchQueue.Clear();
                fastCycleNeedsBadgeRefresh = false;
                lastSoloPulseAppId = 0;
                lastSoloPulseUtc = DateTime.MinValue;
            }
        }

        public bool ConsumeFastCycleRefreshRequest()
        {
            lock (fastLock)
            {
                bool req = fastCycleNeedsBadgeRefresh;
                fastCycleNeedsBadgeRefresh = false;
                return req;
            }
        }

        public IdleEngine(string appDir, StorageManager storageManager)
        {
            // Güvenlik (CWE-426): Harici/uygulama klasöründeki doğrulanmamış steam-idle.exe asla çalıştırılmaz;
            // yalnızca gömülü SHA-256 doğrulamalı runtime dizini kullanılır.
            string runtimeDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteamHayaletKart", "runtime");
            baseDir = runtimeDir;
            workerExePath = Path.Combine(runtimeDir, "steam-idle.exe");
            storage = storageManager;

            var guard = storage.LoadGuard();
            if (guard.TemporarilyUnprivatedAppIds != null)
            {
                foreach (int id in guard.TemporarilyUnprivatedAppIds)
                    temporarilyExposedApps.Add(id);
            }
        }

        private void Log(string msg)
        {
            var handler = OnLog;
            if (handler != null)
                handler("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg);
        }

        public List<int> GetExposedAppIds()
        {
            lock (procLock)
            {
                return temporarilyExposedApps.ToList();
            }
        }

        public void ClearExposedState()
        {
            lock (procLock)
            {
                temporarilyExposedApps.Clear();
                storage.SaveGuard(temporarilyExposedApps);
            }
        }

        public List<int> GetRunningAppIds()
        {
            lock (procLock)
            {
                var alive = new List<int>();
                var dead = new List<int>();
                foreach (var kv in runningProcesses)
                {
                    try
                    {
                        if (kv.Value != null && !kv.Value.HasExited)
                            alive.Add(kv.Key);
                        else
                            dead.Add(kv.Key);
                    }
                    catch
                    {
                        dead.Add(kv.Key);
                    }
                }
                foreach (int d in dead)
                    runningProcesses.Remove(d);
                ReleaseRuntimeLocksIfNoRunningProcesses();
                return alive;
            }
        }

        public void RecoverAnyLeftoverExposedGames(AppConfig cfg)
        {
            List<int> leftover;
            lock (procLock)
            {
                leftover = temporarilyExposedApps.ToList();
            }
            if (leftover.Count == 0 || string.IsNullOrWhiteSpace(cfg.SteamLoginSecure))
                return;

            Log(string.Format(AppLang.T(
                "Önceki oturumdan geçici açık kalmış {0} oyun tespit edildi, hemen tekrar ÖZEL yapılıyor...",
                "Detected {0} game(s) left temporarily public from the previous session, setting back to PRIVATE..."), leftover.Count));
            string err;
            if (SteamClientService.SetAppsPrivacy(cfg.SteamLoginSecure, leftover, true, out err))
            {
                lock (procLock)
                {
                    temporarilyExposedApps.Clear();
                    storage.SaveGuard(temporarilyExposedApps);
                }
                Log(AppLang.T(
                    "Güvenlik Kalkanı: Açık kalan tüm oyunlar başarıyla tekrar ÖZEL yapıldı.",
                    "Privacy Shield: All leftover exposed games were successfully set back to PRIVATE."));
            }
            else
            {
                Log(AppLang.T("UYARI: Geçici açık oyunlar gizlenirken hata oluştu: ", "WARNING: Failed to hide leftover public games: ") + err);
            }
        }

        public void KillExternalSteamIdleProcesses()
        {
            try
            {
                var myPids = new HashSet<int>();
                lock (procLock)
                {
                    foreach (var p in runningProcesses.Values)
                    {
                        try { if (p != null && !p.HasExited) myPids.Add(p.Id); } catch { }
                    }
                }

                foreach (var proc in Process.GetProcessesByName("steam-idle"))
                {
                    try
                    {
                        if (!myPids.Contains(proc.Id))
                            proc.Kill();
                    }
                    catch { }
                }
            }
            catch { }
        }

        public bool StartGameProcess(int appId, string gameName)
        {
            lock (procLock)
            {
                Process existing;
                if (runningProcesses.TryGetValue(appId, out existing))
                {
                    try
                    {
                        if (existing != null && !existing.HasExited)
                            return true;
                    }
                    catch { }
                    runningProcesses.Remove(appId);
                }

                if (!File.Exists(workerExePath))
                {
                    Log(AppLang.T("HATA: steam-idle.exe bulunamadı: ", "ERROR: steam-idle.exe not found: ") + workerExePath);
                    return false;
                }

                // Handle tabanlı ReparsePoint / Junction kontrolü
                string parentDir = Path.GetDirectoryName(baseDir);
                try
                {
                    NativeSecurityHelper.AssertDirectoryNotReparsePoint(parentDir);
                    NativeSecurityHelper.AssertDirectoryNotReparsePoint(baseDir);
                }
                catch (Exception ex)
                {
                    Log(AppLang.T("GÜVENLİK ENGELİ: ", "SECURITY BLOCK: ") + SteamClientService.SanitizeErrorMessage(ex.Message));
                    return false;
                }

                // Madde 1.b (Tamamlayıcı kilit koruma katmanı): Tüm çalışma zamanı dosyalarını FileShare.Read ile kilitle,
                // SHA-256 doğrula ve çalışan worker süreçleri hayatta kaldığı sürece kilitleri BIRAKMA!
                if (!EnsureAndVerifyRuntimeLocks())
                {
                    Log(AppLang.T(
                        "GÜVENLİK ENGELİ: Çalışma zamanı ikili bütünlük doğrulaması başarısız! Başlatma durduruldu.",
                        "SECURITY BLOCK: Runtime binary integrity check failed! Launch aborted."));
                    ReleaseRuntimeLocksIfNoRunningProcesses();
                    return false;
                }

                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = workerExePath,
                        Arguments = appId.ToString(),
                        WorkingDirectory = baseDir,
                        WindowStyle = ProcessWindowStyle.Hidden,
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    var proc = Process.Start(psi);
                    if (proc != null)
                    {
                        runningProcesses[appId] = proc;
                        Log(AppLang.T("Çalıştırıldı: ", "Started: ") + gameName + " (" + appId + ")");
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    Log(AppLang.T("Başlatma hatası (", "Launch error (") + gameName + "): " + SteamClientService.SanitizeErrorMessage(ex.Message));
                }

                ReleaseRuntimeLocksIfNoRunningProcesses();
                return false;
            }
        }

        private bool EnsureAndVerifyRuntimeLocks()
        {
            string[] names = new string[] { "steam-idle.exe", "steam_api.dll", "Steamworks.NET.dll" };
            string[] paths = new string[]
            {
                workerExePath,
                Path.Combine(baseDir, "steam_api.dll"),
                Path.Combine(baseDir, "Steamworks.NET.dll")
            };

            if (heldRuntimeLocks.Count == 3)
            {
                for (int i = 0; i < 3; i++)
                {
                    if (!VerifyExistingLockedStream(names[i], heldRuntimeLocks[i]))
                    {
                        ReleaseAllRuntimeLocks();
                        return false;
                    }
                }
                return true;
            }

            ReleaseAllRuntimeLocks();
            for (int i = 0; i < 3; i++)
            {
                FileStream fs;
                if (!VerifyAndLockRuntimeFile(names[i], paths[i], out fs))
                {
                    ReleaseAllRuntimeLocks();
                    return false;
                }
                heldRuntimeLocks.Add(fs);
            }
            return true;
        }

        private void ReleaseRuntimeLocksIfNoRunningProcesses()
        {
            bool anyAlive = false;
            foreach (var p in runningProcesses.Values)
            {
                try
                {
                    if (p != null && !p.HasExited)
                    {
                        anyAlive = true;
                        break;
                    }
                }
                catch { }
            }
            if (!anyAlive)
                ReleaseAllRuntimeLocks();
        }

        private void ReleaseAllRuntimeLocks()
        {
            foreach (var fs in heldRuntimeLocks)
            {
                try { if (fs != null) fs.Dispose(); } catch { }
            }
            heldRuntimeLocks.Clear();
        }

        private static bool VerifyExistingLockedStream(string resourceName, FileStream lockedStream)
        {
            try
            {
                if (lockedStream == null || !lockedStream.CanRead) return false;
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                using (var stream = asm.GetManifestResourceStream(resourceName))
                {
                    if (stream == null) return false;
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                    {
                        byte[] embHash = sha.ComputeHash(stream);
                        lockedStream.Position = 0;
                        byte[] diskHash = sha.ComputeHash(lockedStream);
                        return StructuralComparisonsEqual(embHash, diskHash);
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool VerifyAndLockRuntimeFile(string resourceName, string diskPath, out FileStream lockedStream)
        {
            lockedStream = null;
            try
            {
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                using (var stream = asm.GetManifestResourceStream(resourceName))
                {
                    if (stream == null) return false;
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                    {
                        byte[] embHash = sha.ComputeHash(stream);
                        // Handle tabanlı ReparsePoint kontrolü ve FileShare.Read (yazmaya kapalı) kilidi
                        var fs = NativeSecurityHelper.OpenReadLockedNoReparse(diskPath);
                        byte[] diskHash = sha.ComputeHash(fs);
                        if (StructuralComparisonsEqual(embHash, diskHash))
                        {
                            lockedStream = fs;
                            return true;
                        }
                        fs.Dispose();
                        return false;
                    }
                }
            }
            catch
            {
                if (lockedStream != null) { lockedStream.Dispose(); lockedStream = null; }
                return false;
            }
        }

        private static bool VerifyRuntimeFileIntegrity(string resourceName, string diskPath)
        {
            FileStream fs = null;
            try
            {
                return VerifyAndLockRuntimeFile(resourceName, diskPath, out fs);
            }
            finally
            {
                if (fs != null) fs.Dispose();
            }
        }

        private static bool StructuralComparisonsEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        public void StopGameProcess(int appId, string gameName = null)
        {
            lock (procLock)
            {
                Process proc;
                if (runningProcesses.TryGetValue(appId, out proc))
                {
                    try
                    {
                        if (proc != null && !proc.HasExited)
                            proc.Kill();
                    }
                    catch { }
                    runningProcesses.Remove(appId);
                    if (!string.IsNullOrEmpty(gameName))
                        Log(AppLang.T("Durduruldu: ", "Stopped: ") + gameName + " (" + appId + ")");
                }
                ReleaseRuntimeLocksIfNoRunningProcesses();
            }
        }

        public void StopAllProcesses()
        {
            lock (procLock)
            {
                foreach (var kv in runningProcesses.ToList())
                {
                    try
                    {
                        if (kv.Value != null && !kv.Value.HasExited)
                            kv.Value.Kill();
                    }
                    catch { }
                }
                runningProcesses.Clear();
                ReleaseAllRuntimeLocks();
                ResetFastModeCycle();
            }
        }

        public bool TemporarilyExposeGame(AppConfig cfg, GameBadgeInfo game)
        {
            lock (procLock)
            {
                // ÖNCE diske şifreli koruma kaydı yaz! Yazılamazsa Steam'de oyunu kesinlikle açma!
                temporarilyExposedApps.Add(game.AppId);
                if (!storage.SaveGuard(temporarilyExposedApps))
                {
                    temporarilyExposedApps.Remove(game.AppId);
                    Log(AppLang.T(
                        "GÜVENLİK ENGELİ: Koruma kaydı diske yazılamadığı için oyun özelden çıkarılmadı.",
                        "SECURITY BLOCK: Game was not set public because the guard file could not be written."));
                    return false;
                }
                if (!cfg.ProtectedPrivateApps.Contains(game.AppId))
                {
                    cfg.ProtectedPrivateApps.Add(game.AppId);
                    storage.SaveConfig(cfg);
                }
            }

            string err;
            if (SteamClientService.SetAppsPrivacy(cfg.SteamLoginSecure, new[] { game.AppId }, false, out err))
            {
                game.IsCurrentlyPrivate = false;
                game.IsTemporarilyExposed = true;
                Log(string.Format(AppLang.T(
                    "GİZLİ KART MODU: '{0}' kart düşürmek için geçici olarak ÖZELden çıkarıldı.",
                    "PRIVACY MODE: '{0}' was temporarily set public to drop cards."), game.Name));
                return true;
            }
            else
            {
                lock (procLock)
                {
                    temporarilyExposedApps.Remove(game.AppId);
                    storage.SaveGuard(temporarilyExposedApps);
                }
                Log(AppLang.T("Özelden çıkarma hatası (", "Unprivate error (") + game.Name + "): " + err);
                return false;
            }
        }

        public bool ReprivateGame(AppConfig cfg, int appId, string gameName = null)
        {
            string err;
            if (SteamClientService.SetAppsPrivacy(cfg.SteamLoginSecure, new[] { appId }, true, out err))
            {
                lock (procLock)
                {
                    temporarilyExposedApps.Remove(appId);
                    storage.SaveGuard(temporarilyExposedApps);
                }
                Log(string.Format(AppLang.T(
                    "GİZLENDİ: '{0}' tekrar ÖZEL (Aileye Görünmez) yapıldı.",
                    "HIDDEN: '{0}' was set back to PRIVATE (Hidden from Family)."), gameName ?? ("App " + appId)));
                return true;
            }
            else
            {
                Log(AppLang.T("UYARI - Tekrar gizleme hatası (", "WARNING - Re-private error (") + (gameName ?? appId.ToString()) + "): " + err);
                return false;
            }
        }

        public void EmergencyReprivateAll(AppConfig cfg, List<GameBadgeInfo> currentGames = null)
        {
            StopAllProcesses();

            List<int> toHide;
            lock (procLock)
            {
                toHide = temporarilyExposedApps.ToList();
            }

            if (currentGames != null)
            {
                foreach (var g in currentGames)
                {
                    if (g.IsProtectedPrivate && !g.IsCurrentlyPrivate && !toHide.Contains(g.AppId))
                        toHide.Add(g.AppId);
                }
            }

            if (toHide.Count > 0 && !string.IsNullOrWhiteSpace(cfg.SteamLoginSecure))
            {
                string err;
                if (SteamClientService.SetAppsPrivacy(cfg.SteamLoginSecure, toHide, true, out err))
                {
                    lock (procLock)
                    {
                        temporarilyExposedApps.Clear();
                        storage.SaveGuard(temporarilyExposedApps);
                    }
                    if (currentGames != null)
                    {
                        foreach (var g in currentGames.Where(x => toHide.Contains(x.AppId)))
                        {
                            g.IsCurrentlyPrivate = true;
                            g.IsTemporarilyExposed = false;
                            g.IsRunning = false;
                            g.StatusText = AppLang.T("Gizlendi (Özel)", "Hidden (Private)");
                        }
                    }
                    Log(string.Format(AppLang.T(
                        "GÜVENLİK KALKANI: Geçici açık olan {0} oyun anında tekrar ÖZEL yapıldı!",
                        "PRIVACY SHIELD: {0} temporary public game(s) immediately set back to PRIVATE!"), toHide.Count));
                }
                else
                {
                    Log(AppLang.T("KRİTİK UYARI: Toplu gizleme sırasında hata: ", "CRITICAL WARNING: Bulk hide error: ") + err);
                }
            }
        }

        public static bool IsInsideNightWindow(DateTime now, AppConfig cfg)
        {
            TimeSpan cur = now.TimeOfDay;
            TimeSpan start = new TimeSpan(cfg.NightStartHour, cfg.NightStartMinute, 0);
            TimeSpan end = new TimeSpan(cfg.NightEndHour, cfg.NightEndMinute, 0);

            if (start <= end)
                return cur >= start && cur < end;
            else // Gece yarısını aşan pencere (örn. 23:30 - 06:30)
                return cur >= start || cur < end;
        }

        private List<GameBadgeInfo> SortCandidates(IEnumerable<GameBadgeInfo> source, AppConfig cfg)
        {
            var prios = new HashSet<int>(cfg.PriorityAppIds ?? new List<int>());
            IOrderedEnumerable<GameBadgeInfo> ordered = source.OrderByDescending(g => prios.Contains(g.AppId));
            if (cfg.IdleSortOrder == 1)
                return ordered.ThenByDescending(g => g.CardsRemaining).ThenBy(g => g.Name).ToList();
            if (cfg.IdleSortOrder == 2)
                return ordered.ThenBy(g => g.CardsRemaining).ThenBy(g => g.Name).ToList();
            return ordered.ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public void ApplyOrchestration(AppConfig cfg, List<GameBadgeInfo> games)
        {
            int maxParallel = Math.Max(1, cfg.MaxParallelIdle);

            // Whitelist (Sadece Saat Kasıcı) modu aktifse: önce geçici açık kalmış özel oyunları gizle, sonra WhitelistAppIds çalıştır
            if (cfg.IdleBehavior == 3)
            {
                foreach (int expId in GetExposedAppIds())
                {
                    var gObj = games.FirstOrDefault(x => x.AppId == expId);
                    StopGameProcess(expId, gObj != null ? gObj.Name : null);
                    ReprivateGame(cfg, expId, gObj != null ? gObj.Name : null);
                }
                var wlSet = new HashSet<int>((cfg.WhitelistAppIds ?? new List<int>()).Take(maxParallel));
                foreach (int runId in GetRunningAppIds())
                {
                    if (!wlSet.Contains(runId))
                        StopGameProcess(runId);
                }
                foreach (int wlId in wlSet)
                {
                    StartGameProcess(wlId, "Whitelist App " + wlId);
                }
                var aliveWl = new HashSet<int>(GetRunningAppIds());
                foreach (var g in games)
                {
                    g.IsRunning = aliveWl.Contains(g.AppId);
                    g.StatusText = g.IsRunning
                        ? AppLang.T("Saat Kasılıyor (Whitelist)", "Idling Hours (Whitelist)")
                        : AppLang.T("Whitelist Dışı", "Not in Whitelist");
                }
                return;
            }

            Func<GameBadgeInfo, bool> isEligible = g => g.CardsRemaining > 0 && (!cfg.IdleOnlyPlayed || g.HoursPlayed > 0.0);

            // Eğer Gizli Oyun Koruması KAPALI ise: Normal Idle Master gibi davran!
            if (!cfg.EnablePrivacyShield)
            {
                foreach (int expId in GetExposedAppIds())
                {
                    var gObj = games.FirstOrDefault(x => x.AppId == expId);
                    StopGameProcess(expId, gObj != null ? gObj.Name : null);
                    ReprivateGame(cfg, expId, gObj != null ? gObj.Name : null);
                }

                var normalRunning = new HashSet<int>();
                var publicList = SortCandidates(games.Where(g => isEligible(g) && !g.IsCurrentlyPrivate && !g.IsProtectedPrivate), cfg);

                if (cfg.IdleBehavior == 2) // Eş Zamanlı (Hepsi Aynı Anda)
                {
                    foreach (var g in publicList.Take(maxParallel))
                    {
                        normalRunning.Add(g.AppId);
                        g.StatusText = AppLang.T("Eş Zamanlı Çalışıyor", "Idling Simultaneously");
                    }
                }
                else if (cfg.IdleBehavior == 1) // Her oyunu tek tek çalıştır
                {
                    if (publicList.Count > 0)
                    {
                        var solo = publicList[0];
                        normalRunning.Add(solo.AppId);
                        solo.StatusText = AppLang.T("Tekli Kart Düşürülüyor", "Dropping Cards (Solo)");
                    }
                }
                else // 0: Hızlı Mod (2 saate kadar toplu, sonra 10 dk toplu ısıtma + 40 sn tekli geçiş döngüsü)
                {
                    SelectFastModeTargets(publicList, maxParallel, normalRunning);
                }

                foreach (var g in games.Where(x => !normalRunning.Contains(x.AppId)))
                {
                    if (g.IsCurrentlyPrivate || g.IsProtectedPrivate)
                        g.StatusText = AppLang.T("Atlandı (Özel Oyun)", "Skipped (Private Game)");
                    else if (cfg.IdleOnlyPlayed && g.HoursPlayed <= 0.0)
                        g.StatusText = AppLang.T("Atlandı (0 saat)", "Skipped (0 hrs)");
                    else
                        g.StatusText = AppLang.T("Sırada Bekliyor", "Queued");
                }

                foreach (int runId in GetRunningAppIds())
                {
                    if (!normalRunning.Contains(runId))
                    {
                        var g = games.FirstOrDefault(x => x.AppId == runId);
                        StopGameProcess(runId, g != null ? g.Name : null);
                    }
                }
                foreach (int startId in normalRunning)
                {
                    var g = games.FirstOrDefault(x => x.AppId == startId);
                    bool ok = StartGameProcess(startId, g != null ? g.Name : ("App " + startId));
                    if (g != null) g.IsRunning = ok;
                }
                var aliveNormal = new HashSet<int>(GetRunningAppIds());
                foreach (var g in games)
                {
                    g.IsRunning = aliveNormal.Contains(g.AppId);
                    g.IsTemporarilyExposed = false;
                }
                return;
            }

            // Gizli Oyun Koruması AÇIK ise: 0 = Otomatik Gece Korumalı, 1 = Tam Gizli (Özel Oyunları Hiç Açma)
            bool isTamGizliMod = (cfg.Mode == 1);
            bool inNight = IsInsideNightWindow(DateTime.Now, cfg);

            // 1) Kartı bitmiş (listeden düşmüş) ama önceden geçici açtığımız oyun varsa HEMEN tekrar ÖZEL yap!
            var activeIdsInList = new HashSet<int>(games.Where(g => g.CardsRemaining > 0).Select(g => g.AppId));
            foreach (int expId in GetExposedAppIds())
            {
                if (!activeIdsInList.Contains(expId))
                {
                    StopGameProcess(expId);
                    ReprivateGame(cfg, expId, AppLang.T("Kartları Tamamlanan Oyun #", "Completed Cards App #") + expId);
                }
            }

            // 2) Tam Gizli moddaysak veya gece penceresi dışındaysak geçici açık oyun kalmasın!
            bool allowExposingProtected = !isTamGizliMod && inNight;

            if (!allowExposingProtected)
            {
                foreach (int expId in GetExposedAppIds())
                {
                    var gObj = games.FirstOrDefault(x => x.AppId == expId);
                    StopGameProcess(expId, gObj != null ? gObj.Name : null);
                    if (ReprivateGame(cfg, expId, gObj != null ? gObj.Name : null) && gObj != null)
                    {
                        gObj.IsCurrentlyPrivate = true;
                        gObj.IsTemporarilyExposed = false;
                    }
                }
            }

            var desiredRunning = new HashSet<int>();

            // A) Baraj altındaki (< TargetHiddenHours) ÖZEL oyunları ÖZEL KALARAK paralel çalıştır
            var hiddenWarmup = SortCandidates(games.Where(g => isEligible(g) && g.IsProtectedPrivate && g.HoursPlayed < cfg.TargetHiddenHours), cfg)
                                    .Take(maxParallel)
                                    .ToList();
            foreach (var g in hiddenWarmup)
            {
                desiredRunning.Add(g.AppId);
                g.StatusText = string.Format(AppLang.T("Gizli Baraj ({0:0.0}/{1:0.0} sa)", "Hidden Warmup ({0:0.0}/{1:0.0} hrs)"), g.HoursPlayed, cfg.TargetHiddenHours);
            }

            // B) Gece penceresindeysek (ve Tam Gizli modda değilsek) barajı geçmiş ÖZEL oyunları çalıştır:
            //    Tekli Mod (IdleBehavior == 1) ise aynı anda 1 tane; Hızlı Mod (0) veya Eş Zamanlı (2) ise hepsini paralel aç!
            var readyProtected = SortCandidates(games.Where(g => isEligible(g) && g.IsProtectedPrivate && g.HoursPlayed >= cfg.TargetHiddenHours), cfg)
                                      .OrderByDescending(g => GetExposedAppIds().Contains(g.AppId))
                                      .ToList();

            var fastExposedTargets = new List<GameBadgeInfo>();
            if (allowExposingProtected && readyProtected.Count > 0)
            {
                // Hızlı Mod (0) ve Eş Zamanlı (2)'da birden fazla özel oyun geçici açılır;
                // Tekli Mod (1)'da yalnızca 1 oyun açılır. Hızlı Mod 40 sn geçişlerinde gizlilik API'sine dokunmaz.
                int exposeLimit = (cfg.IdleBehavior == 1) ? 1 : Math.Max(1, maxParallel - desiredRunning.Count);
                var targets = readyProtected.Take(exposeLimit).ToList();
                var targetSet = new HashSet<int>(targets.Select(t => t.AppId));

                foreach (int otherExp in GetExposedAppIds().Where(id => !targetSet.Contains(id)))
                {
                    var og = games.FirstOrDefault(x => x.AppId == otherExp);
                    StopGameProcess(otherExp);
                    if (ReprivateGame(cfg, otherExp, og != null ? og.Name : null) && og != null)
                    {
                        og.IsCurrentlyPrivate = true;
                        og.IsTemporarilyExposed = false;
                    }
                }

                foreach (var target in targets)
                {
                    bool exposedOk = true;
                    if (target.IsCurrentlyPrivate)
                        exposedOk = TemporarilyExposeGame(cfg, target);
                    else
                        target.IsTemporarilyExposed = true;

                    if (exposedOk)
                    {
                        if (cfg.IdleBehavior == 0)
                        {
                            fastExposedTargets.Add(target);
                        }
                        else
                        {
                            desiredRunning.Add(target.AppId);
                            target.StatusText = AppLang.T("Gizli Mod: Kart Düşürülüyor", "Privacy Mode: Dropping Cards");
                        }
                    }
                    else
                    {
                        target.StatusText = AppLang.T("Özelden Çıkarma Başarısız (Gizli Kaldı)", "Unprivate Failed (Kept Private)");
                    }
                }
            }

            // C) Normal (Açık) oyunları çalıştır
            var publicGames = SortCandidates(games.Where(g => isEligible(g) && !g.IsProtectedPrivate && !g.IsCurrentlyPrivate), cfg);
            if (cfg.IdleBehavior == 2)
            {
                int slotsLeft = Math.Max(0, maxParallel - desiredRunning.Count);
                foreach (var g in publicGames.Take(slotsLeft))
                {
                    desiredRunning.Add(g.AppId);
                    g.StatusText = g.HoursPlayed < 2.0
                        ? AppLang.T("Açık - Süre Barajı Kasılıyor", "Public - Warming Up (< 2 hrs)")
                        : AppLang.T("Açık - Kart Düşürülüyor", "Public - Dropping Cards");
                }
            }
            else if (cfg.IdleBehavior == 0)
            {
                var combinedFastPool = new List<GameBadgeInfo>(fastExposedTargets);
                combinedFastPool.AddRange(publicGames);
                int slotsLeft = Math.Max(0, maxParallel - desiredRunning.Count);
                if (slotsLeft > 0 && combinedFastPool.Count > 0)
                    SelectFastModeTargets(combinedFastPool, slotsLeft, desiredRunning);
                else if (combinedFastPool.Count == 0)
                    ResetFastModeCycle();
            }
            else if (cfg.IdleBehavior == 1)
            {
                if (desiredRunning.Count == 0 && publicGames.Count > 0)
                {
                    var soloPub = publicGames[0];
                    desiredRunning.Add(soloPub.AppId);
                    soloPub.StatusText = AppLang.T("Açık - Tekli Kart Düşürülüyor", "Public - Dropping Cards (Solo)");
                }
            }

            foreach (var g in games.Where(x => !desiredRunning.Contains(x.AppId)))
            {
                if (cfg.IdleOnlyPlayed && g.HoursPlayed <= 0.0)
                    g.StatusText = AppLang.T("Atlandı (0 saat)", "Skipped (0 hrs)");
                else if (g.IsProtectedPrivate && g.HoursPlayed >= cfg.TargetHiddenHours && isTamGizliMod)
                    g.StatusText = AppLang.T("Tam Gizli (Özelden Çıkarılmayacak)", "Full Private (Won't Unprivate)");
                else if (g.IsProtectedPrivate && g.HoursPlayed >= cfg.TargetHiddenHours && !allowExposingProtected)
                    g.StatusText = string.Format(AppLang.T("Gece ({0:D2}:{1:D2}) Bekleniyor", "Waiting for Night ({0:D2}:{1:D2})"), cfg.NightStartHour, cfg.NightStartMinute);
                else if (cfg.IdleBehavior == 0 && allowExposingProtected && (g.IsTemporarilyExposed || GetExposedAppIds().Contains(g.AppId)))
                    g.StatusText = AppLang.T("Hızlı Mod: Geçiş Sırasında Bekliyor", "Fast Mode: Waiting in Switch Queue");
                else if (g.IsProtectedPrivate && g.HoursPlayed >= cfg.TargetHiddenHours)
                    g.StatusText = AppLang.T("Kart Sırasında (Gizli)", "Queued for Cards (Private)");
                else
                    g.StatusText = AppLang.T("Sırada Bekliyor", "Queued");
            }

            // Çalışmaması gerekenleri durdur
            foreach (int runId in GetRunningAppIds())
            {
                if (!desiredRunning.Contains(runId))
                {
                    var g = games.FirstOrDefault(x => x.AppId == runId);
                    StopGameProcess(runId, g != null ? g.Name : null);
                }
            }

            // Çalışması gerekenleri başlat (Steam istemcisinin her süreci yakalaması için kısa 250ms nefes payı bırak)
            bool firstStarted = true;
            foreach (int startId in desiredRunning)
            {
                if (!firstStarted) System.Threading.Thread.Sleep(250);
                var g = games.FirstOrDefault(x => x.AppId == startId);
                bool ok = StartGameProcess(startId, g != null ? g.Name : ("App " + startId));
                if (g != null) g.IsRunning = ok;
                firstStarted = false;
            }

            var aliveNow = new HashSet<int>(GetRunningAppIds());
            foreach (var g in games)
            {
                g.IsRunning = aliveNow.Contains(g.AppId);
                g.IsTemporarilyExposed = GetExposedAppIds().Contains(g.AppId);
            }
        }

        private void SelectFastModeTargets(List<GameBadgeInfo> candidateList, int maxSlots, HashSet<int> targetRunning)
        {
            var underThreshold = candidateList.Where(g => !g.IsProtectedPrivate && g.HoursPlayed < 2.0).ToList();
            if (underThreshold.Count > 0)
            {
                lock (fastLock)
                {
                    fastCycleInSwitchPhase = false;
                    fastPhaseStartedUtc = DateTime.MinValue;
                    lastSoloPulseAppId = 0;
                }
                foreach (var g in underThreshold.Take(maxSlots))
                {
                    targetRunning.Add(g.AppId);
                    g.StatusText = AppLang.T("Süre Barajı Kasılıyor (< 2 sa)", "Warming Up (< 2 hrs)");
                }
                return;
            }

            var readyList = candidateList.Where(g => g.IsProtectedPrivate || g.HoursPlayed >= 2.0).ToList();
            if (readyList.Count == 0)
            {
                ResetFastModeCycle();
                return;
            }

            if (readyList.Count == 1)
            {
                var solo = readyList[0];
                targetRunning.Add(solo.AppId);
                solo.StatusText = solo.IsProtectedPrivate
                    ? AppLang.T("Gizli Mod: Kart Düşürülüyor (Tekli Hızlı)", "Privacy Mode: Dropping Cards (Solo Fast)")
                    : AppLang.T("Kart Düşürülüyor (Tekli Hızlı)", "Dropping Cards (Solo Fast)");
                lock (fastLock)
                {
                    fastCycleInSwitchPhase = false;
                    fastPhaseStartedUtc = DateTime.MinValue;
                    if (lastSoloPulseAppId != solo.AppId)
                    {
                        lastSoloPulseAppId = solo.AppId;
                        lastSoloPulseUtc = DateTime.UtcNow;
                    }
                }
                return;
            }

            lock (fastLock)
            {
                lastSoloPulseAppId = 0;
                if (!fastCycleInSwitchPhase)
                {
                    if (fastPhaseStartedUtc == DateTime.MinValue)
                    {
                        fastPhaseStartedUtc = DateTime.UtcNow;
                        Log(string.Format(AppLang.T(
                            "Hızlı Mod: {0} oyun toplu ısıtılıyor (10 dk)...",
                            "Fast Mode: Bulk warming {0} game(s) (10 min)..."), Math.Min(maxSlots, readyList.Count)));
                    }

                    double elapsedMin = (DateTime.UtcNow - fastPhaseStartedUtc).TotalMinutes;
                    if (elapsedMin < FastBulkWarmupMinutes)
                    {
                        int remMin = Math.Max(1, (int)Math.Ceiling(FastBulkWarmupMinutes - elapsedMin));
                        foreach (var g in readyList.Take(maxSlots))
                        {
                            targetRunning.Add(g.AppId);
                            g.StatusText = string.Format(AppLang.T("Hızlı Mod: Toplu Isıtma ({0} dk)", "Fast Mode: Bulk Warmup ({0} min)"), remMin);
                        }
                        return;
                    }

                    fastCycleInSwitchPhase = true;
                    fastSwitchQueue = readyList.Take(maxSlots).Select(x => x.AppId).ToList();
                    fastSwitchIndex = 0;
                    fastPhaseStartedUtc = DateTime.UtcNow;
                    Log(AppLang.T(
                        "Hızlı Mod: 40 sn tekli kart tetikleme geçişleri başladı...",
                        "Fast Mode: Started 40s solo drop-trigger switches..."));
                }

                var validIds = new HashSet<int>(readyList.Select(x => x.AppId));
                fastSwitchQueue = fastSwitchQueue.Where(id => validIds.Contains(id)).ToList();

                if ((DateTime.UtcNow - fastPhaseStartedUtc).TotalSeconds >= FastSoloSwitchSeconds)
                {
                    fastSwitchIndex++;
                    fastPhaseStartedUtc = DateTime.UtcNow;
                }

                if (fastSwitchQueue.Count == 0 || fastSwitchIndex >= fastSwitchQueue.Count)
                {
                    fastCycleInSwitchPhase = false;
                    fastSwitchIndex = 0;
                    fastPhaseStartedUtc = DateTime.UtcNow;
                    fastCycleNeedsBadgeRefresh = true;
                    foreach (var g in readyList.Take(maxSlots))
                    {
                        targetRunning.Add(g.AppId);
                        g.StatusText = AppLang.T("Hızlı Mod: Toplu Isıtma (10 dk)", "Fast Mode: Bulk Warmup (10 min)");
                    }
                    return;
                }

                int activeId = fastSwitchQueue[fastSwitchIndex];
                targetRunning.Add(activeId);
                var activeGame = readyList.FirstOrDefault(x => x.AppId == activeId);
                if (activeGame != null)
                {
                    activeGame.StatusText = string.Format(AppLang.T(
                        "Hızlı Mod: Kart Tetikleniyor ({0}/{1} - 40 sn)",
                        "Fast Mode: Triggering Drops ({0}/{1} - 40s)"), fastSwitchIndex + 1, fastSwitchQueue.Count);
                }
            }
        }

        public bool AdvanceFastModeTick(AppConfig cfg, List<GameBadgeInfo> games)
        {
            if (cfg == null || cfg.IdleBehavior != 0 || games == null || games.Count == 0)
                return false;

            bool needOrchestrate = false;
            lock (fastLock)
            {
                if (fastPhaseStartedUtc != DateTime.MinValue)
                {
                    if (!fastCycleInSwitchPhase && (DateTime.UtcNow - fastPhaseStartedUtc).TotalMinutes >= FastBulkWarmupMinutes)
                        needOrchestrate = true;
                    else if (fastCycleInSwitchPhase && (DateTime.UtcNow - fastPhaseStartedUtc).TotalSeconds >= FastSoloSwitchSeconds)
                        needOrchestrate = true;
                }
            }

            if (needOrchestrate)
            {
                ApplyOrchestration(cfg, games);
                return true;
            }

            var running = GetRunningAppIds();
            if (running.Count == 1)
            {
                int soloId = running[0];
                var g = games.FirstOrDefault(x => x.AppId == soloId);
                double thresh = (g != null && g.IsProtectedPrivate) ? cfg.TargetHiddenHours : 2.0;
                if (g != null && g.HoursPlayed >= thresh)
                {
                    bool doPulse = false;
                    lock (fastLock)
                    {
                        if (!fastCycleInSwitchPhase)
                        {
                            if (lastSoloPulseAppId != soloId)
                            {
                                lastSoloPulseAppId = soloId;
                                lastSoloPulseUtc = DateTime.UtcNow;
                            }
                            else if ((DateTime.UtcNow - lastSoloPulseUtc).TotalMinutes >= FastSoloPulseMinutes)
                            {
                                lastSoloPulseUtc = DateTime.UtcNow;
                                doPulse = true;
                            }
                        }
                    }

                    if (doPulse)
                    {
                        Log(AppLang.T("Hızlı Mod: Kart düşürme tetiklemesi yapılıyor (", "Fast Mode: Triggering card drop check (") + g.Name + ")...");
                        StopGameProcess(soloId);
                        System.Threading.Thread.Sleep(3500);
                        StartGameProcess(soloId, g.Name);
                        lock (fastLock)
                        {
                            fastCycleNeedsBadgeRefresh = true;
                        }
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
