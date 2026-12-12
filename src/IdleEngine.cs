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
        private readonly HashSet<int> temporarilyExposedApps = new HashSet<int>();
        private readonly object procLock = new object();

        public event Action<string> OnLog;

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

            Log("Önceki oturumdan geçici açık kalmış " + leftover.Count + " oyun tespit edildi, hemen tekrar ÖZEL yapılıyor...");
            string err;
            if (SteamClientService.SetAppsPrivacy(cfg.SteamLoginSecure, leftover, true, out err))
            {
                lock (procLock)
                {
                    temporarilyExposedApps.Clear();
                    storage.SaveGuard(temporarilyExposedApps);
                }
                Log("Güvenlik Kalkanı: Açık kalan tüm oyunlar başarıyla tekrar ÖZEL yapıldı.");
            }
            else
            {
                Log("UYARI: Geçici açık oyunlar gizlenirken hata oluştu: " + err);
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
                    Log("HATA: steam-idle.exe bulunamadı: " + workerExePath);
                    return false;
                }

                // B2 (CWE-59): ReparsePoint / Junction kontrolü
                string parentDir = Path.GetDirectoryName(baseDir);
                if ((Directory.Exists(parentDir) && (File.GetAttributes(parentDir) & FileAttributes.ReparsePoint) != 0) ||
                    (Directory.Exists(baseDir) && (File.GetAttributes(baseDir) & FileAttributes.ReparsePoint) != 0))
                {
                    Log("GÜVENLİK ENGELİ: Runtime dizininde ReparsePoint/Junction tespit edildi!");
                    return false;
                }

                // B1 (CWE-367 TOCTOU): Tüm dosyaları FileShare.Read (yazmaya kapalı kilit) ile açıp
                // SHA-256 doğrulamasını kilit altındayken yap ve Process.Start tamamlanana kadar kilidi bırakma!
                FileStream lockWorker = null, lockApi = null, lockNet = null;
                try
                {
                    if (!VerifyAndLockRuntimeFile("steam-idle.exe", workerExePath, out lockWorker) ||
                        !VerifyAndLockRuntimeFile("steam_api.dll", Path.Combine(baseDir, "steam_api.dll"), out lockApi) ||
                        !VerifyAndLockRuntimeFile("Steamworks.NET.dll", Path.Combine(baseDir, "Steamworks.NET.dll"), out lockNet))
                    {
                        Log("GÜVENLİK ENGELİ: Çalışma zamanı ikili bütünlük doğrulaması başarısız! Başlatma durduruldu.");
                        return false;
                    }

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
                        Log("Çalıştırıldı: " + gameName + " (" + appId + ")");
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    Log("Başlatma hatası (" + gameName + "): " + ex.Message);
                }
                finally
                {
                    if (lockWorker != null) lockWorker.Dispose();
                    if (lockApi != null) lockApi.Dispose();
                    if (lockNet != null) lockNet.Dispose();
                }
                return false;
            }
        }

        private static bool VerifyAndLockRuntimeFile(string resourceName, string diskPath, out FileStream lockedStream)
        {
            lockedStream = null;
            try
            {
                if (!File.Exists(diskPath)) return false;
                if ((File.GetAttributes(diskPath) & FileAttributes.ReparsePoint) != 0) return false;

                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                using (var stream = asm.GetManifestResourceStream(resourceName))
                {
                    if (stream == null) return false;
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                    {
                        byte[] embHash = sha.ComputeHash(stream);
                        // FileShare.Read: Başka süreçler okuyabilir (Process.Start dahil) ama HİÇ KİMSE yazamaz/değiştiremez/silemez!
                        var fs = new FileStream(diskPath, FileMode.Open, FileAccess.Read, FileShare.Read);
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
                        Log("Durduruldu: " + gameName + " (" + appId + ")");
                }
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
                    Log("GÜVENLİK ENGELİ: Koruma kaydı diske yazılamadığı için oyun özelden çıkarılmadı.");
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
                Log("GİZLİ KART MODU: '" + game.Name + "' kart düşürmek için geçici olarak ÖZELden çıkarıldı.");
                return true;
            }
            else
            {
                lock (procLock)
                {
                    temporarilyExposedApps.Remove(game.AppId);
                    storage.SaveGuard(temporarilyExposedApps);
                }
                Log("Özelden çıkarma hatası (" + game.Name + "): " + err);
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
                Log("GİZLENDİ: '" + (gameName ?? ("App " + appId)) + "' tekrar ÖZEL (Aileye Görünmez) yapıldı.");
                return true;
            }
            else
            {
                Log("UYARI - Tekrar gizleme hatası (" + (gameName ?? appId.ToString()) + "): " + err);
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
                            g.StatusText = "Gizlendi (Özel)";
                        }
                    }
                    Log("GÜVENLİK KALKANI: Geçici açık olan " + toHide.Count + " oyun anında tekrar ÖZEL yapıldı!");
                }
                else
                {
                    Log("KRİTİK UYARI: Toplu gizleme sırasında hata: " + err);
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
                    g.StatusText = g.IsRunning ? "Saat Kasılıyor (Whitelist)" : "Whitelist Dışı";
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
                        g.StatusText = "Eş Zamanlı Çalışıyor";
                    }
                }
                else if (cfg.IdleBehavior == 1) // Her oyunu tek tek çalıştır
                {
                    if (publicList.Count > 0)
                    {
                        var solo = publicList[0];
                        normalRunning.Add(solo.AppId);
                        solo.StatusText = "Tekli Kart Düşürülüyor";
                    }
                }
                else // 0: Hızlı Mod (2 saate kadar toplu, sonra tek tek)
                {
                    var underThreshold = publicList.Where(g => g.HoursPlayed < 2.0).ToList();
                    if (underThreshold.Count > 0)
                    {
                        foreach (var g in underThreshold.Take(maxParallel))
                        {
                            normalRunning.Add(g.AppId);
                            g.StatusText = "Süre Barajı Kasılıyor (< 2 sa)";
                        }
                    }
                    else if (publicList.Count > 0)
                    {
                        var solo = publicList[0];
                        normalRunning.Add(solo.AppId);
                        solo.StatusText = "Kart Düşürülüyor (Tekli Hızlı)";
                    }
                }

                foreach (var g in games.Where(x => !normalRunning.Contains(x.AppId)))
                {
                    if (g.IsCurrentlyPrivate || g.IsProtectedPrivate)
                        g.StatusText = "Atlandı (Özel Oyun)";
                    else if (cfg.IdleOnlyPlayed && g.HoursPlayed <= 0.0)
                        g.StatusText = "Atlandı (0 saat)";
                    else
                        g.StatusText = "Sırada Bekliyor";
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
                    ReprivateGame(cfg, expId, "Kartları Tamamlanan Oyun #" + expId);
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
                g.StatusText = string.Format("Gizli Baraj ({0:0.0}/{1:0.0} sa)", g.HoursPlayed, cfg.TargetHiddenHours);
            }

            // B) Gece penceresindeysek (ve Tam Gizli modda değilsek) barajı geçmiş ÖZEL oyunlardan
            //    aynı anda SADECE 1 TANESİNİ geçici açıp kart düşür
            var readyProtected = SortCandidates(games.Where(g => isEligible(g) && g.IsProtectedPrivate && g.HoursPlayed >= cfg.TargetHiddenHours), cfg)
                                      .OrderByDescending(g => GetExposedAppIds().Contains(g.AppId))
                                      .ToList();

            if (allowExposingProtected && readyProtected.Count > 0)
            {
                var target = readyProtected[0];
                foreach (int otherExp in GetExposedAppIds().Where(id => id != target.AppId))
                {
                    var og = games.FirstOrDefault(x => x.AppId == otherExp);
                    StopGameProcess(otherExp);
                    if (ReprivateGame(cfg, otherExp, og != null ? og.Name : null) && og != null)
                    {
                        og.IsCurrentlyPrivate = true;
                        og.IsTemporarilyExposed = false;
                    }
                }

                bool exposedOk = true;
                if (target.IsCurrentlyPrivate)
                {
                    exposedOk = TemporarilyExposeGame(cfg, target);
                }
                else
                {
                    target.IsTemporarilyExposed = true;
                }

                if (exposedOk)
                {
                    desiredRunning.Add(target.AppId);
                    target.StatusText = "Gizli Mod: Kart Düşürülüyor";
                }
                else
                {
                    target.StatusText = "Özelden Çıkarma Başarısız (Gizli Kaldı)";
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
                    g.StatusText = "Açık - Eş Zamanlı Çalışıyor";
                }
            }
            else if (cfg.IdleBehavior == 1)
            {
                if (desiredRunning.Count == 0 && publicGames.Count > 0)
                {
                    var soloPub = publicGames[0];
                    desiredRunning.Add(soloPub.AppId);
                    soloPub.StatusText = "Açık - Tekli Kart Düşürülüyor";
                }
            }
            else
            {
                var publicUnder2 = publicGames.Where(g => g.HoursPlayed < 2.0).ToList();
                if (publicUnder2.Count > 0)
                {
                    int slotsLeft = Math.Max(0, maxParallel - desiredRunning.Count);
                    foreach (var g in publicUnder2.Take(slotsLeft))
                    {
                        desiredRunning.Add(g.AppId);
                        g.StatusText = "Açık - Süre Barajı Kasılıyor";
                    }
                }
                else if (desiredRunning.Count == 0 && publicGames.Count > 0)
                {
                    var soloPub = publicGames[0];
                    desiredRunning.Add(soloPub.AppId);
                    soloPub.StatusText = "Açık - Tekli Hızlı Kart Düşürülüyor";
                }
            }

            foreach (var g in games.Where(x => !desiredRunning.Contains(x.AppId)))
            {
                if (cfg.IdleOnlyPlayed && g.HoursPlayed <= 0.0)
                    g.StatusText = "Atlandı (0 saat)";
                else if (g.IsProtectedPrivate && g.HoursPlayed >= cfg.TargetHiddenHours && isTamGizliMod)
                    g.StatusText = "Tam Gizli (Özelden Çıkarılmayacak)";
                else if (g.IsProtectedPrivate && g.HoursPlayed >= cfg.TargetHiddenHours && !allowExposingProtected)
                    g.StatusText = string.Format("Gece ({0:D2}:{1:D2}) Bekleniyor", cfg.NightStartHour, cfg.NightStartMinute);
                else if (g.IsProtectedPrivate && g.HoursPlayed >= cfg.TargetHiddenHours)
                    g.StatusText = "Kart Sırasında (Gizli)";
                else
                    g.StatusText = "Sırada Bekliyor";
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

            // Çalışması gerekenleri başlat
            foreach (int startId in desiredRunning)
            {
                var g = games.FirstOrDefault(x => x.AppId == startId);
                bool ok = StartGameProcess(startId, g != null ? g.Name : ("App " + startId));
                if (g != null) g.IsRunning = ok;
            }

            var aliveNow = new HashSet<int>(GetRunningAppIds());
            foreach (var g in games)
            {
                g.IsRunning = aliveNow.Contains(g.AppId);
                g.IsTemporarilyExposed = GetExposedAppIds().Contains(g.AppId);
            }
        }
    }
}
