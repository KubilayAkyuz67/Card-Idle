using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SteamHayaletKart
{
    public class MainForm : Form
    {
        private readonly string appDir;
        private readonly StorageManager storage;
        private AppConfig config;
        private readonly IdleEngine engine;
        private List<GameBadgeInfo> games = new List<GameBadgeInfo>();

        private bool isFarming = false;
        private bool isRefreshing = false;
        private bool isOrchestratingTick = false;
        private readonly bool autoStartOnLaunch = false;

        private int sessionInitialCards = -1;
        private int sessionDroppedCards = 0;

        // UI Controls
        private Label lblAuthStatus;
        private Label lblSearch;
        private Label lblSummaryStats;
        private TextBox txtSearch;
        private Button btnStartStop;
        private Button btnRefreshMain;
        private Button btnSettings;
        private Button btnQuickPanic;
        private Button btnBlacklistAdd;
        private Button btnBlacklistManage;
        private Button btnWhitelist;
        private Button btnMinimizeTray;
        private Button btnQrLogin;
        private Button btnCookieSettings;
        private Button btnLogoutMain;
        private ToolStripMenuItem miPriority;
        private ToolStripMenuItem miWhitelist;
        private ToolStripMenuItem miBadgePage;
        private ToolStripMenuItem miBlacklist;
        private ToolStripMenuItem miSetPrivate;
        private ToolStripMenuItem miSetPublic;
        private ToolStripMenuItem miRefreshGrid;
        private ToolStripMenuItem miTrayShow;
        private ToolStripMenuItem miTrayPanic;
        private ToolStripMenuItem miTrayExit;
        private DataGridView gridGames;
        private TextBox txtLog;
        private Timer refreshTimer;
        private Timer guardWatchTimer;
        private NotifyIcon trayIcon;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint SetThreadExecutionState(uint esFlags);
        private const uint ES_CONTINUOUS = 0x80000000;
        private const uint ES_SYSTEM_REQUIRED = 0x00000001;

        // Colors
        private readonly Color bgDark = Color.FromArgb(23, 26, 33);
        private readonly Color bgPanel = Color.FromArgb(27, 40, 56);
        private readonly Color bgInput = Color.FromArgb(18, 26, 36);
        private readonly Color fgText = Color.FromArgb(199, 213, 224);
        private readonly Color accentBlue = Color.FromArgb(102, 192, 244);
        private readonly Color accentGreen = Color.FromArgb(115, 173, 33);
        private readonly Color accentRed = Color.FromArgb(201, 52, 52);
        private readonly Color accentOrange = Color.FromArgb(224, 150, 42);

        public MainForm(bool autoStart = false)
        {
            autoStartOnLaunch = autoStart;
            appDir = AppDomain.CurrentDomain.BaseDirectory;
            storage = new StorageManager(appDir);
            storage.OnStorageWarning += AppendLogSafe;
            config = storage.LoadConfig();
            AppLang.SetLanguage(config.Language);

            // Mevcut kullanıcıda özel oyunlar zaten korumadaysa gizlilik kalkanı açık kalsın
            if (config.ProtectedPrivateApps != null && config.ProtectedPrivateApps.Count > 0)
                config.EnablePrivacyShield = true;

            engine = new IdleEngine(appDir, storage);
            engine.OnLog += AppendLogSafe;

            InitializeUi();
            LoadConfigToUi();

            this.Shown += async (s, e) => await OnFirstShownAsync();
            this.FormClosing += OnMainFormClosing;
            this.Resize += (s, e) =>
            {
                if (config != null && config.MinimizeToTray && this.WindowState == FormWindowState.Minimized)
                    HideToTray();
            };
        }

        private static bool IsRunningAsAdmin()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                {
                    var p = new WindowsPrincipal(id);
                    return p.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        private void InitializeUi()
        {
            string adminTag = IsRunningAsAdmin() ? AppLang.T(" [Yönetici]", " [Admin]") : "";
            this.Text = "CardIdle" + adminTag;
            this.Size = new Size(880, 680);
            this.MinimumSize = new Size(740, 540);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = bgDark;
            this.ForeColor = fgText;
            this.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
            try
            {
                var exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null) this.Icon = exeIcon;
            }
            catch { }

            // Top Header Panel
            var pnlTop = new Panel
            {
                Dock = DockStyle.Top,
                Height = 56,
                BackColor = bgPanel,
                Padding = new Padding(12, 8, 12, 8)
            };

            var picLogo = new PictureBox
            {
                Location = new Point(12, 8),
                Size = new Size(38, 38),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.Transparent
            };
            try
            {
                string icoFile = Path.Combine(appDir, "app.ico");
                if (!File.Exists(icoFile))
                    icoFile = Path.Combine(GetRuntimeDir(), "app.ico");
                if (File.Exists(icoFile))
                {
                    using (var hiIco = new Icon(icoFile, new Size(64, 64)))
                        picLogo.Image = hiIco.ToBitmap();
                }
                else if (this.Icon != null)
                {
                    picLogo.Image = this.Icon.ToBitmap();
                }
            }
            catch { }

            lblAuthStatus = new Label
            {
                Text = AppLang.T("Oturum kontrol ediliyor...", "Checking session..."),
                AutoSize = false,
                Location = new Point(56, 16),
                Size = new Size(265, 24),
                AutoEllipsis = true,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = accentBlue
            };

            var topRightFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = Color.Transparent,
                Padding = new Padding(0, 3, 0, 0)
            };

            btnSettings = CreateButton("⚙️ Ayarlar", Point.Empty, new Size(94, 34), Color.FromArgb(52, 74, 98));
            btnSettings.Margin = new Padding(6, 0, 0, 0);
            btnSettings.Click += async (s, e) => await OpenSettingsDialogAsync();

            btnLogoutMain = CreateButton("Oturumu Kapat", Point.Empty, new Size(112, 34), accentRed);
            btnLogoutMain.Margin = new Padding(6, 0, 0, 0);
            btnLogoutMain.Visible = false;
            btnLogoutMain.Click += async (s, e) => await PerformLogoutAsync(null);

            btnCookieSettings = CreateButton("Çerez", Point.Empty, new Size(68, 34), Color.FromArgb(42, 71, 94));
            btnCookieSettings.Margin = new Padding(6, 0, 0, 0);
            btnCookieSettings.Click += (s, e) => OpenCookieDialog();

            btnQrLogin = CreateButton("📱 QR Giriş", Point.Empty, new Size(104, 34), Color.FromArgb(46, 112, 168));
            btnQrLogin.Margin = new Padding(6, 0, 0, 0);
            btnQrLogin.Click += async (s, e) => await OpenQrLoginDialogAsync();

            topRightFlow.Controls.AddRange(new Control[] { btnSettings, btnLogoutMain, btnCookieSettings, btnQrLogin });
            pnlTop.Controls.AddRange(new Control[] { picLogo, lblAuthStatus, topRightFlow });

            // Clean Main Controls Bar (Normal Idle Master View)
            var pnlControls = new Panel
            {
                Dock = DockStyle.Top,
                Height = 62,
                BackColor = Color.FromArgb(20, 30, 42),
                Padding = new Padding(12, 10, 12, 10)
            };

            btnStartStop = CreateButton("▶ BAŞLAT", new Point(12, 11), new Size(155, 40), accentGreen);
            btnStartStop.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            btnStartStop.Click += async (s, e) => await ToggleFarmingAsync();

            btnRefreshMain = CreateButton("🔄 Yenile", new Point(176, 11), new Size(115, 40), Color.FromArgb(46, 112, 168));
            btnRefreshMain.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            btnRefreshMain.Click += async (s, e) => await RefreshBadgesAndOrchestrateAsync();

            btnQuickPanic = CreateButton("🚨 Acil Gizle", new Point(300, 11), new Size(112, 40), accentRed);
            btnQuickPanic.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            btnQuickPanic.Visible = false;
            btnQuickPanic.Click += (s, e) => ExecutePanicHide();

            lblSearch = new Label { Text = "🔍 Ara:", Location = new Point(418, 21), AutoSize = true, ForeColor = fgText };
            txtSearch = new TextBox
            {
                Location = new Point(486, 18),
                Size = new Size(128, 26),
                BackColor = bgInput,
                ForeColor = fgText,
                BorderStyle = BorderStyle.FixedSingle
            };
            txtSearch.TextChanged += (s, e) => RenderGrid();

            lblSummaryStats = new Label
            {
                Text = AppLang.T("Hazır.", "Ready."),
                Location = new Point(622, 21),
                AutoSize = true,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(164, 208, 7)
            };

            pnlControls.Controls.AddRange(new Control[]
            {
                btnStartStop, btnRefreshMain, btnQuickPanic, lblSearch, txtSearch, lblSummaryStats
            });

            // Bottom Action + Log Panel
            var pnlBottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 175,
                BackColor = bgPanel,
                Padding = new Padding(12, 8, 12, 10)
            };

            btnBlacklistAdd = CreateButton("🚫 Bu Oyunu Kasma (Blacklist)", new Point(12, 8), new Size(215, 32), Color.FromArgb(128, 42, 68));
            btnBlacklistAdd.Click += async (s, e) => await AddSelectedToBlacklistAsync();

            btnBlacklistManage = CreateButton("📋 Kara Liste (0)", new Point(234, 8), new Size(130, 32), Color.FromArgb(62, 52, 82));
            btnBlacklistManage.Click += async (s, e) => await OpenBlacklistManagerDialogAsync();

            btnWhitelist = CreateButton("⏱️ Whitelist (0)", new Point(371, 8), new Size(135, 32), Color.FromArgb(48, 82, 92));
            btnWhitelist.Click += async (s, e) => await OpenWhitelistDialogAsync();

            btnMinimizeTray = CreateButton("Tepsiye Gizle", new Point(734, 8), new Size(120, 32), Color.FromArgb(42, 55, 70));
            btnMinimizeTray.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnMinimizeTray.Click += (s, e) => HideToTray();

            txtLog = new TextBox
            {
                Location = new Point(12, 46),
                Size = new Size(842, 118),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.FromArgb(14, 18, 24),
                ForeColor = Color.FromArgb(180, 200, 215),
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 9F)
            };

            pnlBottom.Controls.AddRange(new Control[] { btnBlacklistAdd, btnBlacklistManage, btnWhitelist, btnMinimizeTray, txtLog });

            // Center DataGridView
            gridGames = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = bgDark,
                BorderStyle = BorderStyle.None,
                EnableHeadersVisualStyles = false,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                ReadOnly = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = true,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                GridColor = Color.FromArgb(38, 52, 68)
            };
            typeof(DataGridView).InvokeMember("DoubleBuffered",
                BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.SetProperty,
                null, gridGames, new object[] { true });

            gridGames.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Color.FromArgb(32, 48, 66),
                ForeColor = accentBlue,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Padding = new Padding(6)
            };
            gridGames.ColumnHeadersHeight = 36;
            gridGames.DefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Color.FromArgb(24, 31, 41),
                ForeColor = fgText,
                SelectionBackColor = Color.FromArgb(45, 78, 110),
                SelectionForeColor = Color.White,
                Padding = new Padding(6, 3, 6, 3)
            };
            gridGames.RowTemplate.Height = 32;

            gridGames.Columns.Add(new DataGridViewTextBoxColumn { Name = "AppId", HeaderText = "AppID", FillWeight = 11 });
            gridGames.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "Oyun Adı", FillWeight = 36 });
            gridGames.Columns.Add(new DataGridViewTextBoxColumn { Name = "Privacy", HeaderText = "Gizlilik", FillWeight = 19 });
            gridGames.Columns.Add(new DataGridViewTextBoxColumn { Name = "Hours", HeaderText = "Saat", FillWeight = 10 });
            gridGames.Columns.Add(new DataGridViewTextBoxColumn { Name = "Cards", HeaderText = "Kalan Kart", FillWeight = 11 });
            gridGames.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Durum", FillWeight = 33 });

            var gridMenu = new ContextMenuStrip();
            miPriority = new ToolStripMenuItem("⚡ Öncelikli Kas (Sıradaki Yap)", null, async (s, e) => await TogglePrioritySelectedAsync());
            miWhitelist = new ToolStripMenuItem("✅ Whitelist'e Ekle / Çıkar", null, async (s, e) => await ToggleWhitelistSelectedAsync());
            miBadgePage = new ToolStripMenuItem("🌐 Steam Rozet Sayfasını Aç", null, (s, e) => OpenSelectedBadgePage());
            miBlacklist = new ToolStripMenuItem("🚫 Bu Oyunu Kasma (Kara Listeye Ekle)", null, async (s, e) => await AddSelectedToBlacklistAsync());
            miSetPrivate = new ToolStripMenuItem("🔒 Seçilileri ÖZEL Yap (Aileden Gizle)", null, async (s, e) => await ManualSetPrivacySelectedAsync(true));
            miSetPublic = new ToolStripMenuItem("🌐 Seçilileri ÖZELDEN ÇIKAR (Açık Yap)", null, async (s, e) => await ManualSetPrivacySelectedAsync(false));
            miRefreshGrid = new ToolStripMenuItem("🔄 Rozetleri Yenile", null, async (s, e) => await RefreshBadgesAndOrchestrateAsync());
            gridMenu.Items.AddRange(new ToolStripItem[]
            {
                miPriority, miWhitelist, miBadgePage,
                new ToolStripSeparator(),
                miBlacklist,
                new ToolStripSeparator(),
                miSetPrivate, miSetPublic,
                new ToolStripSeparator(),
                miRefreshGrid
            });
            gridGames.ContextMenuStrip = gridMenu;
            gridGames.CellMouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && !gridGames.Rows[e.RowIndex].Selected)
                {
                    gridGames.ClearSelection();
                    gridGames.Rows[e.RowIndex].Selected = true;
                }
            };

            this.Controls.Add(gridGames);
            this.Controls.Add(pnlBottom);
            this.Controls.Add(pnlControls);
            this.Controls.Add(pnlTop);

            // Tray Icon
            trayIcon = new NotifyIcon
            {
                Text = "CardIdle",
                Icon = this.Icon ?? SystemIcons.Shield,
                Visible = true
            };
            var trayMenu = new ContextMenuStrip();
            miTrayShow = new ToolStripMenuItem("Pencereyi Göster", null, (s, e) => ShowFromTray());
            miTrayPanic = new ToolStripMenuItem("🚨 Acil Gizle (Panik)", null, (s, e) => ExecutePanicHide());
            miTrayExit = new ToolStripMenuItem("Çıkış", null, (s, e) => this.Close());
            trayMenu.Items.AddRange(new ToolStripItem[]
            {
                miTrayShow, miTrayPanic, new ToolStripSeparator(), miTrayExit
            });
            trayIcon.ContextMenuStrip = trayMenu;
            trayIcon.DoubleClick += (s, e) => ShowFromTray();

            // Timers
            refreshTimer = new Timer { Interval = 180000 };
            refreshTimer.Tick += async (s, e) =>
            {
                if (isFarming && !isRefreshing)
                    await RefreshBadgesAndOrchestrateAsync();
            };

            guardWatchTimer = new Timer { Interval = 10000 };
            guardWatchTimer.Tick += async (s, e) =>
            {
                if (!isFarming || isRefreshing || isOrchestratingTick) return;
                isOrchestratingTick = true;
                try
                {
                    if (config.EnablePrivacyShield &&
                        config.Mode == 0 &&
                        !IdleEngine.IsInsideNightWindow(DateTime.Now, config) &&
                        engine.GetExposedAppIds().Count > 0)
                    {
                        AppendLogSafe(AppLang.T(
                            "Sabah güvenlik saati geldi! Geçici açık özel oyunlar gizleniyor...",
                            "Morning safety time reached! Hiding temporary public private games..."));
                        await Task.Run(() => engine.ApplyOrchestration(config, games));
                        RenderGrid();
                        return;
                    }

                    if (config.IdleBehavior == 0)
                    {
                        bool changed = await Task.Run(() => engine.AdvanceFastModeTick(config, games));
                        if (changed)
                            RenderGrid();
                        if (engine.ConsumeFastCycleRefreshRequest() && isFarming && !isRefreshing)
                            await RefreshBadgesAndOrchestrateAsync();
                    }
                }
                finally
                {
                    isOrchestratingTick = false;
                }
            };
            guardWatchTimer.Start();
        }

        private Button CreateButton(string text, Point loc, Size size, Color backColor)
        {
            var btn = new Button
            {
                Text = text,
                Location = loc,
                Size = size,
                BackColor = backColor,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            return btn;
        }

        private void LoadConfigToUi()
        {
            UpdatePrivacyUiVisibility();
            UpdateAuthLabel();
            UpdateBlacklistButtonLabel();
            UpdateWhitelistButtonLabel();
            ApplyLanguageUi();
        }

        private void ApplyLanguageUi()
        {
            AppLang.SetLanguage(config.Language);
            bool en = AppLang.IsEnglish;
            this.Text = "CardIdle" + (IsRunningAsAdmin() ? AppLang.T(" [Yönetici]", " [Admin]") : "");
            btnStartStop.Text = isFarming ? AppLang.T("⏹ DURDUR", "⏹ STOP") : AppLang.T("▶ BAŞLAT", "▶ START");
            btnRefreshMain.Text = isRefreshing ? AppLang.T("⏳ Taranıyor...", "⏳ Scanning...") : AppLang.T("🔄 Yenile", "🔄 Refresh");
            btnQuickPanic.Text = AppLang.T("🚨 Acil Gizle", "🚨 Panic Hide");
            btnSettings.Text = AppLang.T("⚙️ Ayarlar", "⚙️ Settings");
            if (btnLogoutMain != null) btnLogoutMain.Text = AppLang.T("Oturumu Kapat", "Logout");
            btnCookieSettings.Text = AppLang.T("Çerez", "Cookie");
            btnQrLogin.Text = AppLang.T("📱 QR Giriş", "📱 QR Login");
            if (lblSearch != null) lblSearch.Text = AppLang.T("🔍 Ara:", "🔍 Search:");
            btnBlacklistAdd.Text = AppLang.T("🚫 Bu Oyunu Kasma (Blacklist)", "🚫 Blacklist Game");
            if (btnMinimizeTray != null) btnMinimizeTray.Text = AppLang.T("Tepsiye Gizle", "Hide to Tray");
            if (gridGames.Columns["Name"] != null) gridGames.Columns["Name"].HeaderText = en ? "Game Name" : "Oyun Adı";
            if (gridGames.Columns["Privacy"] != null) gridGames.Columns["Privacy"].HeaderText = en ? "Privacy" : "Gizlilik";
            if (gridGames.Columns["Hours"] != null) gridGames.Columns["Hours"].HeaderText = en ? "Hours" : "Saat";
            if (gridGames.Columns["Cards"] != null) gridGames.Columns["Cards"].HeaderText = en ? "Cards Left" : "Kalan Kart";
            if (gridGames.Columns["Status"] != null) gridGames.Columns["Status"].HeaderText = en ? "Status" : "Durum";
            if (miPriority != null) miPriority.Text = AppLang.T("⚡ Öncelikli Kas (Sıradaki Yap)", "⚡ Prioritize (Idle Next)");
            if (miWhitelist != null) miWhitelist.Text = AppLang.T("✅ Whitelist'e Ekle / Çıkar", "✅ Add / Remove Whitelist");
            if (miBadgePage != null) miBadgePage.Text = AppLang.T("🌐 Steam Rozet Sayfasını Aç", "🌐 Open Steam Badge Page");
            if (miBlacklist != null) miBlacklist.Text = AppLang.T("🚫 Bu Oyunu Kasma (Kara Listeye Ekle)", "🚫 Skip This Game (Blacklist)");
            if (miSetPrivate != null) miSetPrivate.Text = AppLang.T("🔒 Seçilileri ÖZEL Yap (Aileden Gizle)", "🔒 Set Selected PRIVATE (Hide from Family)");
            if (miSetPublic != null) miSetPublic.Text = AppLang.T("🌐 Seçilileri ÖZELDEN ÇIKAR (Açık Yap)", "🌐 Set Selected PUBLIC (Unprivate)");
            if (miRefreshGrid != null) miRefreshGrid.Text = AppLang.T("🔄 Rozetleri Yenile", "🔄 Refresh Badges");
            if (miTrayShow != null) miTrayShow.Text = AppLang.T("Pencereyi Göster", "Show Window");
            if (miTrayPanic != null) miTrayPanic.Text = AppLang.T("🚨 Acil Gizle (Panik)", "🚨 Panic Hide");
            if (miTrayExit != null) miTrayExit.Text = AppLang.T("Çıkış", "Exit");
            UpdateBlacklistButtonLabel();
            UpdateWhitelistButtonLabel();
            UpdateAuthLabel();
            foreach (var g in games)
            {
                if (g.StatusText == "Beklemede" || g.StatusText == "Idle")
                    g.StatusText = AppLang.T("Beklemede", "Idle");
                else if (g.StatusText == "Durduruldu" || g.StatusText == "Stopped")
                    g.StatusText = AppLang.T("Durduruldu", "Stopped");
            }
            RenderGrid();
        }

        private void UpdatePrivacyUiVisibility()
        {
            bool privOn = config.EnablePrivacyShield;
            if (gridGames.Columns["Privacy"] != null)
                gridGames.Columns["Privacy"].Visible = privOn;
            btnQuickPanic.Visible = privOn;
            lblSummaryStats.Location = privOn ? new Point(622, 21) : new Point(622, 21);
        }

        private void UpdateBlacklistButtonLabel()
        {
            if (btnBlacklistManage != null)
            {
                bool en = string.Equals(config.Language, "en", StringComparison.OrdinalIgnoreCase);
                int cnt = config.BlacklistedApps != null ? config.BlacklistedApps.Count : 0;
                btnBlacklistManage.Text = (en ? "📋 Blacklist (" : "📋 Kara Liste (") + cnt + ")";
            }
        }

        private void UpdateWhitelistButtonLabel()
        {
            if (btnWhitelist != null)
            {
                int cnt = config.WhitelistAppIds != null ? config.WhitelistAppIds.Count : 0;
                btnWhitelist.Text = "⏱️ Whitelist (" + cnt + ")";
            }
        }

        private void UpdateAuthLabel()
        {
            string sid64 = SteamClientService.ExtractSteamId64(config.SteamLoginSecure);
            string token = SteamClientService.ExtractAccessToken(config.SteamLoginSecure);
            bool hasAuth = !string.IsNullOrEmpty(sid64) && !string.IsNullOrEmpty(token);
            if (btnLogoutMain != null)
                btnLogoutMain.Visible = hasAuth;

            if (hasAuth)
            {
                lblAuthStatus.Text = AppLang.T("✔ Steam Bağlı (" + sid64 + ")", "✔ Steam Connected (" + sid64 + ")");
                lblAuthStatus.ForeColor = Color.FromArgb(140, 214, 62);
            }
            else
            {
                lblAuthStatus.Text = AppLang.T(
                    "✖ Oturum yok — '📱 QR Giriş' veya 'Çerez'e basın",
                    "✖ Not signed in — click '📱 QR Login' or 'Cookie'");
                lblAuthStatus.ForeColor = accentOrange;
            }
        }

        private async Task OnFirstShownAsync()
        {
            AppendLogSafe(AppLang.T("Uygulama hazır.", "Application ready."));
            foreach (string w in storage.DrainBufferedWarnings())
                AppendLogSafe(w);

            if (!string.IsNullOrWhiteSpace(config.SteamLoginSecure))
            {
                await Task.Run(() => engine.RecoverAnyLeftoverExposedGames(config));
                if (autoStartOnLaunch)
                    await ToggleFarmingAsync();
                else
                    await RefreshBadgesAndOrchestrateAsync();
            }
        }

        private void OpenCookieDialog()
        {
            using (var dlg = new Form())
            {
                dlg.Text = AppLang.T("Steam Oturum Çerezleri", "Steam Session Cookies");
                dlg.Size = new Size(540, 240);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = bgPanel;
                dlg.ForeColor = fgText;

                var l1 = new Label { Text = "steamLoginSecure:", Location = new Point(16, 20), AutoSize = true };
                var t1 = new TextBox { Text = config.SteamLoginSecure, Location = new Point(145, 17), Size = new Size(365, 26), BackColor = bgInput, ForeColor = fgText, UseSystemPasswordChar = true };

                var l2 = new Label { Text = AppLang.T("sessionid (opsiyonel):", "sessionid (optional):"), Location = new Point(16, 60), AutoSize = true };
                var t2 = new TextBox { Text = config.SessionId, Location = new Point(145, 57), Size = new Size(365, 26), BackColor = bgInput, ForeColor = fgText, UseSystemPasswordChar = true };

                var l3 = new Label { Text = AppLang.T("Profil URL (opsiyonel):", "Profile URL (optional):"), Location = new Point(16, 100), AutoSize = true };
                var t3 = new TextBox { Text = config.ProfileUrl, Location = new Point(145, 97), Size = new Size(365, 26), BackColor = bgInput, ForeColor = fgText };

                var btnLogout = CreateButton(AppLang.T("Oturumu Kapat", "Logout"), new Point(16, 148), new Size(135, 34), accentRed);
                var btnSave = CreateButton(AppLang.T("Kaydet", "Save"), new Point(315, 148), new Size(92, 34), accentGreen);
                var btnCancel = CreateButton(AppLang.T("İptal", "Cancel"), new Point(418, 148), new Size(92, 34), Color.FromArgb(65, 75, 88));

                btnLogout.Click += async (s, e) =>
                {
                    await PerformLogoutAsync(dlg);
                };

                btnSave.Click += (s, e) =>
                {
                    config.SteamLoginSecure = t1.Text.Trim();
                    config.SessionId = t2.Text.Trim();
                    config.ProfileUrl = t3.Text.Trim();
                    storage.SaveConfig(config);
                    UpdateAuthLabel();
                    dlg.DialogResult = DialogResult.OK;
                    dlg.Close();
                };
                btnCancel.Click += (s, e) => dlg.Close();

                dlg.Controls.AddRange(new Control[] { l1, t1, l2, t2, l3, t3, btnLogout, btnSave, btnCancel });
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    var _ = RecoverAndRefreshAfterLoginAsync();
                }
            }
        }

        private async Task RecoverAndRefreshAfterLoginAsync()
        {
            await Task.Run(() => engine.RecoverAnyLeftoverExposedGames(config));
            await RefreshBadgesAndOrchestrateAsync();
        }

        private async Task PerformLogoutAsync(Form dialogToClose)
        {
            if (isFarming) await StopFarmingInternalAsync();
            storage.SecureDeleteVault(config);
            games.Clear();
            sessionInitialCards = -1;
            sessionDroppedCards = 0;
            UpdateAuthLabel();
            RenderGrid();
            AppendLogSafe(AppLang.T(
                "Oturum kapatıldı ve yerel kasa (vault.dpapi) sıfırlanarak güvenli şekilde silindi.",
                "Signed out and local vault (vault.dpapi) was securely zeroed and deleted."));
            if (dialogToClose != null) dialogToClose.Close();
            MessageBox.Show(
                this,
                AppLang.T(
                    "Yerel oturum bilgileri (vault.dpapi) sıfırlanarak güvenli şekilde silindi.\n\n" +
                    "Bilgi: Steam oturum anahtarı 24 saatliktir; sunucu tarafında hemen sonlandırmak isterseniz Steam hesap ayarlarından diğer cihazları çıkarabilirsiniz.",
                    "Local session credentials (vault.dpapi) were securely zeroed and deleted.\n\n" +
                    "Note: Steam access tokens expire in 24 hours; to revoke server-side immediately, deauthorize other devices in Steam Account Settings."),
                AppLang.T("Oturum Kapatıldı", "Logged Out"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private async Task OpenQrLoginDialogAsync()
        {
            using (var dlg = new Form())
            {
                dlg.Text = AppLang.T("Steam Mobil QR ile Giriş", "Sign in with Steam Mobile QR");
                dlg.Size = new Size(380, 472);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = bgPanel;
                dlg.ForeColor = fgText;

                var lblTop = new Label
                {
                    Text = AppLang.T(
                        "Telefonundaki Steam uygulamasını açıp QR kodu okut:",
                        "Open the Steam Mobile app on your phone and scan this QR code:"),
                    Location = new Point(16, 12),
                    Size = new Size(332, 34),
                    TextAlign = ContentAlignment.MiddleCenter,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
                };

                var picQr = new PictureBox
                {
                    Location = new Point(42, 52),
                    Size = new Size(280, 280),
                    SizeMode = PictureBoxSizeMode.CenterImage,
                    BackColor = Color.White
                };

                var lblStatus = new Label
                {
                    Text = AppLang.T("QR kodu oluşturuluyor...", "Generating QR code..."),
                    Location = new Point(16, 340),
                    Size = new Size(332, 36),
                    TextAlign = ContentAlignment.MiddleCenter,
                    ForeColor = accentBlue
                };

                var btnRefreshQr = CreateButton(AppLang.T("Yeni QR", "New QR"), new Point(74, 384), new Size(102, 32), Color.FromArgb(46, 108, 178));
                var btnCancel = CreateButton(AppLang.T("İptal", "Cancel"), new Point(188, 384), new Size(102, 32), Color.FromArgb(65, 75, 88));
                btnCancel.Click += (s, e) => dlg.Close();

                dlg.Controls.AddRange(new Control[] { lblTop, picQr, lblStatus, btnRefreshQr, btnCancel });

                SteamClientService.QrSessionInfo qrSession = null;
                var pollTimer = new Timer { Interval = 3000 };
                bool closed = false;
                int qrGeneration = 0;
                int autoRefreshCount = 0;
                int consecutiveErrors = 0;

                Action<string> setQrImage = url =>
                {
                    var oldImg = picQr.Image;
                    picQr.Image = SimpleQrEncoder.GenerateFittedBitmap(url, 280, 4);
                    if (oldImg != null) oldImg.Dispose();
                };

                dlg.FormClosing += (s, e) =>
                {
                    closed = true;
                    pollTimer.Stop();
                    pollTimer.Dispose();
                    if (picQr.Image != null)
                    {
                        var img = picQr.Image;
                        picQr.Image = null;
                        img.Dispose();
                    }
                };

                Func<string, Task> startNewQrSessionAsync = async statusBanner =>
                {
                    int myGen = ++qrGeneration;
                    pollTimer.Stop();
                    consecutiveErrors = 0;
                    btnRefreshQr.Enabled = false;
                    lblStatus.ForeColor = accentBlue;
                    lblStatus.Text = string.IsNullOrEmpty(statusBanner)
                        ? AppLang.T("Yeni QR kodu oluşturuluyor...", "Generating new QR code...")
                        : statusBanner;
                    try
                    {
                        var nextSession = await Task.Run(() => SteamClientService.BeginQrLogin());
                        if (closed || myGen != qrGeneration) return;
                        qrSession = nextSession;
                        setQrImage(qrSession.ChallengeUrl);
                        int baseMs = Math.Max(2000, Math.Min((qrSession.IntervalSeconds > 0 ? qrSession.IntervalSeconds : 5) * 1000, 3000));
                        pollTimer.Interval = baseMs;
                        lblStatus.ForeColor = accentBlue;
                        lblStatus.Text = string.IsNullOrEmpty(statusBanner)
                            ? AppLang.T("Telefondan onay bekleniyor...", "Waiting for phone approval...")
                            : (statusBanner + AppLang.T("\nTelefondan okutup onayla.", "\nScan and approve on your phone."));
                        btnRefreshQr.Enabled = true;
                        pollTimer.Start();
                    }
                    catch (Exception ex)
                    {
                        if (!closed && myGen == qrGeneration)
                        {
                            btnRefreshQr.Enabled = true;
                            lblStatus.ForeColor = accentRed;
                            lblStatus.Text = AppLang.T("QR hatası: ", "QR error: ") + SteamClientService.SanitizeErrorMessage(ex.Message);
                        }
                    }
                };

                btnRefreshQr.Click += async (s, e) =>
                {
                    autoRefreshCount = 0;
                    await startNewQrSessionAsync(null);
                };

                dlg.Shown += async (s, e) => await startNewQrSessionAsync(null);

                pollTimer.Tick += async (s, e) =>
                {
                    if (qrSession == null || closed) return;
                    int myGen = qrGeneration;
                    SteamClientService.QrSessionInfo activeSession = qrSession;
                    pollTimer.Stop();
                    try
                    {
                        string sls = "", newUrl = "", err = "";
                        bool hadRemote = false, expired = false;
                        bool loggedIn = await Task.Run(() => SteamClientService.PollQrLogin(activeSession, out sls, out newUrl, out hadRemote, out expired, out err));
                        if (closed || myGen != qrGeneration) return;

                        if (loggedIn && !string.IsNullOrEmpty(sls))
                        {
                            config.SteamLoginSecure = sls;
                            if (string.IsNullOrEmpty(config.SessionId))
                                config.SessionId = SteamClientService.GenerateRandomSessionId();
                            string sid64 = SteamClientService.ExtractSteamId64(sls);
                            config.ProfileUrl = "https://steamcommunity.com/profiles/" + sid64;
                            storage.SaveConfig(config);
                            UpdateAuthLabel();
                            AppendLogSafe(AppLang.T("QR ile Steam girişi başarılı! (SteamID: ", "Steam QR login succeeded! (SteamID: ") + sid64 + ")");
                            dlg.DialogResult = DialogResult.OK;
                            dlg.Close();
                            return;
                        }

                        if (expired)
                        {
                            if (autoRefreshCount < 5)
                            {
                                autoRefreshCount++;
                                await startNewQrSessionAsync(AppLang.T("QR süresi doldu, yeni QR oluşturuldu...", "QR expired, generated a new QR..."));
                            }
                            else
                            {
                                lblStatus.ForeColor = Color.FromArgb(245, 194, 66);
                                lblStatus.Text = AppLang.T(
                                    "QR süresi doldu. Devam etmek için 'Yeni QR' butonuna bas.",
                                    "QR expired. Click 'New QR' to continue.");
                            }
                            return;
                        }

                        if (!string.IsNullOrEmpty(err))
                        {
                            consecutiveErrors++;
                            if (consecutiveErrors < 3)
                            {
                                lblStatus.ForeColor = Color.FromArgb(245, 194, 66);
                                lblStatus.Text = AppLang.T("Bağlantı gecikmesi, yeniden deneniyor...", "Connection delay, retrying...");
                                pollTimer.Start();
                            }
                            else
                            {
                                lblStatus.ForeColor = accentRed;
                                lblStatus.Text = AppLang.T("Hata: ", "Error: ") + SteamClientService.SanitizeErrorMessage(err);
                            }
                            return;
                        }

                        consecutiveErrors = 0;

                        if (!string.IsNullOrEmpty(newUrl))
                            setQrImage(newUrl);

                        if (hadRemote)
                        {
                            lblStatus.ForeColor = accentGreen;
                            lblStatus.Text = AppLang.T(
                                "Telefon QR'ı okudu! Steam uygulamasından 'Onayla'ya bas...",
                                "Phone scanned QR! Tap 'Approve' in the Steam app...");
                            pollTimer.Interval = 2000;
                        }
                        else
                        {
                            int baseMs = Math.Max(2000, Math.Min((activeSession.IntervalSeconds > 0 ? activeSession.IntervalSeconds : 5) * 1000, 3000));
                            pollTimer.Interval = baseMs;
                            lblStatus.ForeColor = accentBlue;
                            lblStatus.Text = AppLang.T("Telefondan onay bekleniyor...", "Waiting for phone approval...");
                        }

                        pollTimer.Start();
                    }
                    catch (Exception ex)
                    {
                        if (!closed && myGen == qrGeneration)
                        {
                            consecutiveErrors++;
                            if (consecutiveErrors < 3)
                            {
                                lblStatus.ForeColor = Color.FromArgb(245, 194, 66);
                                lblStatus.Text = AppLang.T("Bağlantı yenileniyor...", "Refreshing connection...");
                                pollTimer.Start();
                            }
                            else
                            {
                                lblStatus.ForeColor = accentRed;
                                lblStatus.Text = AppLang.T("QR hata: ", "QR error: ") + SteamClientService.SanitizeErrorMessage(ex.Message);
                            }
                        }
                    }
                };

                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    await Task.Run(() => engine.RecoverAnyLeftoverExposedGames(config));
                    await RefreshBadgesAndOrchestrateAsync();
                }
            }
        }

        private async Task OpenWhitelistDialogAsync()
        {
            if (config.WhitelistAppIds == null)
                config.WhitelistAppIds = new List<int>();
            using (var dlg = new Form())
            {
                dlg.Text = AppLang.T("Whitelist (AppID Listesi)", "Whitelist (AppID List)");
                dlg.Size = new Size(440, 360);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = bgPanel;
                dlg.ForeColor = fgText;

                var lbl = new Label
                {
                    Text = AppLang.T(
                        "Yalnızca burada seçili AppID'ler çalıştırılır (Blacklist'in tersi):",
                        "Only the AppIDs listed here will be idled (opposite of Blacklist):"),
                    Location = new Point(14, 14),
                    AutoSize = true
                };
                var txtId = new TextBox { Location = new Point(14, 40), Size = new Size(280, 26), BackColor = bgInput, ForeColor = fgText };
                var btnAdd = CreateButton(AppLang.T("Ekle", "Add"), new Point(302, 38), new Size(110, 28), accentGreen);

                var lst = new ListBox
                {
                    Location = new Point(14, 76),
                    Size = new Size(398, 190),
                    BackColor = bgInput,
                    ForeColor = fgText
                };
                Action reload = () =>
                {
                    lst.Items.Clear();
                    foreach (int id in (config.WhitelistAppIds ?? new List<int>()))
                        lst.Items.Add(id);
                };
                reload();

                btnAdd.Click += (s, e) =>
                {
                    int appId;
                    if (int.TryParse(txtId.Text.Trim(), out appId) && appId > 0)
                    {
                        if (!config.WhitelistAppIds.Contains(appId))
                            config.WhitelistAppIds.Add(appId);
                        storage.SaveConfig(config);
                        UpdateWhitelistButtonLabel();
                        txtId.Clear();
                        reload();
                    }
                };

                var btnDel = CreateButton(AppLang.T("Seçiliyi Sil", "Remove Selected"), new Point(14, 276), new Size(132, 32), accentRed);
                btnDel.Click += (s, e) =>
                {
                    if (lst.SelectedItem != null)
                    {
                        int selId;
                        if (int.TryParse(lst.SelectedItem.ToString(), out selId))
                        {
                            config.WhitelistAppIds.Remove(selId);
                            storage.SaveConfig(config);
                            UpdateWhitelistButtonLabel();
                            reload();
                        }
                    }
                };
                var btnClose = CreateButton(AppLang.T("Kapat", "Close"), new Point(312, 276), new Size(100, 32), Color.FromArgb(65, 75, 88));
                btnClose.Click += (s, e) => dlg.Close();

                dlg.Controls.AddRange(new Control[] { lbl, txtId, btnAdd, lst, btnDel, btnClose });
                dlg.ShowDialog(this);
            }
            if (isFarming && config.IdleBehavior == 3)
                await RefreshBadgesAndOrchestrateAsync();
        }

        private async Task ToggleWhitelistSelectedAsync()
        {
            if (gridGames.SelectedRows.Count == 0) return;
            if (config.WhitelistAppIds == null) config.WhitelistAppIds = new List<int>();
            foreach (DataGridViewRow row in gridGames.SelectedRows)
            {
                int id;
                if (row.Cells["AppId"].Value != null && int.TryParse(row.Cells["AppId"].Value.ToString(), out id))
                {
                    if (config.WhitelistAppIds.Contains(id))
                        config.WhitelistAppIds.Remove(id);
                    else
                        config.WhitelistAppIds.Add(id);
                }
            }
            storage.SaveConfig(config);
            UpdateWhitelistButtonLabel();
            if (isFarming && config.IdleBehavior == 3)
                await Task.Run(() => engine.ApplyOrchestration(config, games));
            RenderGrid();
        }

        private async Task TogglePrioritySelectedAsync()
        {
            if (gridGames.SelectedRows.Count == 0) return;
            if (config.PriorityAppIds == null) config.PriorityAppIds = new List<int>();
            foreach (DataGridViewRow row in gridGames.SelectedRows)
            {
                int id;
                if (row.Cells["AppId"].Value != null && int.TryParse(row.Cells["AppId"].Value.ToString(), out id))
                {
                    if (config.PriorityAppIds.Contains(id))
                        config.PriorityAppIds.Remove(id);
                    else
                        config.PriorityAppIds.Add(id);
                }
            }
            storage.SaveConfig(config);
            if (isFarming)
                await Task.Run(() => engine.ApplyOrchestration(config, games));
            RenderGrid();
        }

        private void OpenSelectedBadgePage()
        {
            if (gridGames.SelectedRows.Count == 0) return;
            int id;
            if (gridGames.SelectedRows[0].Cells["AppId"].Value != null && int.TryParse(gridGames.SelectedRows[0].Cells["AppId"].Value.ToString(), out id))
            {
                string sid64 = SteamClientService.ExtractSteamId64(config.SteamLoginSecure);
                ulong sidNum;
                if (ulong.TryParse(sid64, out sidNum))
                {
                    string url = "https://steamcommunity.com/profiles/" + sidNum + "/gamecards/" + id + "/";
                    try { Process.Start(url); } catch { }
                }
            }
        }

        private async Task OpenSettingsDialogAsync()
        {
            bool changed = false;
            using (var dlg = new Form())
            {
                dlg.Text = "Ayarlar";
                dlg.Size = new Size(515, 600);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = bgPanel;
                dlg.ForeColor = fgText;

                // 1) Genel
                var grpGeneral = new GroupBox
                {
                    Text = "Genel",
                    Location = new Point(14, 10),
                    Size = new Size(471, 132),
                    ForeColor = accentBlue,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
                };

                var chkMinTray = new CheckBox
                {
                    Text = "Küçültüldüğünde sistem tepsisine gizle",
                    Checked = config.MinimizeToTray,
                    Location = new Point(14, 24),
                    AutoSize = true,
                    ForeColor = fgText,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Regular)
                };

                var chkPreventSleep = new CheckBox
                {
                    Text = "Kart kasılırken bilgisayarın uykuya geçmesini engelle",
                    Checked = config.PreventSleep,
                    Location = new Point(14, 50),
                    AutoSize = true,
                    ForeColor = fgText,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Regular)
                };

                var chkShutdownDone = new CheckBox
                {
                    Text = "Tüm kartlar bitince bilgisayarı kapat (60 sn içinde)",
                    Checked = config.ShutdownWhenDone,
                    Location = new Point(14, 76),
                    AutoSize = true,
                    ForeColor = fgText,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Regular)
                };

                var chkOnlyPlayed = new CheckBox
                {
                    Text = "Sadece daha önce oynanmış (>0 sa) oyunları kas",
                    Checked = config.IdleOnlyPlayed,
                    Location = new Point(14, 102),
                    AutoSize = true,
                    ForeColor = fgText,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Regular)
                };

                var lblLang = new Label { Text = "Dil:", Location = new Point(286, 26), AutoSize = true, ForeColor = fgText, Font = new Font("Segoe UI", 9F) };
                var cmbLang = new ComboBox
                {
                    Location = new Point(356, 22),
                    Size = new Size(102, 26),
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    BackColor = bgInput,
                    ForeColor = fgText
                };
                cmbLang.Items.AddRange(new object[] { "Türkçe", "English" });
                cmbLang.SelectedIndex = string.Equals(config.Language, "en", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

                grpGeneral.Controls.AddRange(new Control[] { chkMinTray, chkPreventSleep, chkShutdownDone, chkOnlyPlayed, lblLang, cmbLang });

                // 2) Çalışma Davranışı
                var grpBehavior = new GroupBox
                {
                    Text = "Çalışma Davranışı",
                    Location = new Point(14, 148),
                    Size = new Size(471, 124),
                    ForeColor = accentBlue,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
                };

                var rbFast = new RadioButton
                {
                    Text = "Hızlı Mod (2 saate kadar toplu, sonra 10 dk ısıtma + 40 sn geçiş)",
                    Checked = (config.IdleBehavior == 0),
                    Location = new Point(14, 24),
                    AutoSize = true,
                    ForeColor = fgText,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Regular)
                };
                var rbSolo = new RadioButton
                {
                    Text = "Her oyunu ayrı ayrı çalıştır (Tek tek)",
                    Checked = (config.IdleBehavior == 1),
                    Location = new Point(14, 48),
                    AutoSize = true,
                    ForeColor = fgText,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Regular)
                };
                var rbAll = new RadioButton
                {
                    Text = "Tüm oyunları aynı anda (eş zamanlı) çalıştır",
                    Checked = (config.IdleBehavior == 2),
                    Location = new Point(14, 72),
                    AutoSize = true,
                    ForeColor = fgText,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Regular)
                };
                var rbWhitelist = new RadioButton
                {
                    Text = "Whitelist Modu (Sadece Whitelist listesindekileri çalıştır)",
                    Checked = (config.IdleBehavior == 3),
                    Location = new Point(14, 96),
                    AutoSize = true,
                    ForeColor = fgText,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Regular)
                };
                grpBehavior.Controls.AddRange(new Control[] { rbFast, rbSolo, rbAll, rbWhitelist });

                // 3) Çalışma Sıralaması
                var grpSort = new GroupBox
                {
                    Text = "Çalışma Sıralaması",
                    Location = new Point(14, 278),
                    Size = new Size(471, 102),
                    ForeColor = accentBlue,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
                };

                var rbSortAlpha = new RadioButton
                {
                    Text = "Varsayılan (Alfabetik Sırayla)",
                    Checked = (config.IdleSortOrder == 0),
                    Location = new Point(14, 24),
                    AutoSize = true,
                    ForeColor = fgText,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Regular)
                };
                var rbSortMost = new RadioButton
                {
                    Text = "En çok kart sayısı olan oyunlara öncelik ver",
                    Checked = (config.IdleSortOrder == 1),
                    Location = new Point(14, 48),
                    AutoSize = true,
                    ForeColor = fgText,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Regular)
                };
                var rbSortLeast = new RadioButton
                {
                    Text = "En az kart sayısı olan oyunlara öncelik ver",
                    Checked = (config.IdleSortOrder == 2),
                    Location = new Point(14, 72),
                    AutoSize = true,
                    ForeColor = fgText,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Regular)
                };
                grpSort.Controls.AddRange(new Control[] { rbSortAlpha, rbSortMost, rbSortLeast });

                // 4) Gizli Oyun ve Aile Koruması
                var grpPrivacy = new GroupBox
                {
                    Text = "Gizli Oyun ve Aile Koruması",
                    Location = new Point(14, 386),
                    Size = new Size(471, 122),
                    ForeColor = accentBlue,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
                };

                var chkEnablePriv = new CheckBox
                {
                    Text = "Gizli (Özel) oyunları da kart kasmaya dahil et",
                    Checked = config.EnablePrivacyShield,
                    Location = new Point(14, 24),
                    AutoSize = true,
                    ForeColor = Color.FromArgb(140, 214, 62),
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
                };

                var chkNightExpose = new CheckBox
                {
                    Text = "Gece saatlerinde açıp kart düşür (bitince geri gizler)",
                    Checked = (config.Mode != 1),
                    Location = new Point(14, 50),
                    AutoSize = true,
                    ForeColor = fgText,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Regular)
                };

                var lblBaraj = new Label { Text = "Baraj:", Location = new Point(14, 84), AutoSize = true, ForeColor = fgText, Font = new Font("Segoe UI", 9.5F) };
                var numBaraj = new NumericUpDown
                {
                    Location = new Point(76, 81),
                    Size = new Size(52, 26),
                    DecimalPlaces = 1,
                    Increment = 0.5M,
                    Minimum = 0.5M,
                    Maximum = 24.0M,
                    Value = (decimal)Math.Max(0.5, Math.Min(24.0, config.TargetHiddenHours)),
                    BackColor = bgInput,
                    ForeColor = fgText
                };

                var lblNight = new Label { Text = "Gece:", Location = new Point(134, 84), AutoSize = true, ForeColor = fgText, Font = new Font("Segoe UI", 9.5F) };
                var dtpStart = new DateTimePicker
                {
                    Location = new Point(182, 81),
                    Size = new Size(54, 26),
                    Format = DateTimePickerFormat.Custom,
                    CustomFormat = "HH:mm",
                    ShowUpDown = true,
                    Value = DateTime.Today.AddHours(config.NightStartHour).AddMinutes(config.NightStartMinute)
                };
                var lblDash = new Label { Text = "-", Location = new Point(238, 84), AutoSize = true, ForeColor = fgText };
                var dtpEnd = new DateTimePicker
                {
                    Location = new Point(248, 81),
                    Size = new Size(54, 26),
                    Format = DateTimePickerFormat.Custom,
                    CustomFormat = "HH:mm",
                    ShowUpDown = true,
                    Value = DateTime.Today.AddHours(config.NightEndHour).AddMinutes(config.NightEndMinute)
                };

                var btnPanicInside = CreateButton("🚨 Acil Gizle", new Point(316, 79), new Size(140, 28), accentRed);
                btnPanicInside.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
                btnPanicInside.Click += (s, e) => ExecutePanicHide();

                Action syncEnabled = () =>
                {
                    bool on = chkEnablePriv.Checked;
                    chkNightExpose.Enabled = on;
                    numBaraj.Enabled = on;
                    dtpStart.Enabled = on && chkNightExpose.Checked;
                    dtpEnd.Enabled = on && chkNightExpose.Checked;
                    btnPanicInside.Enabled = on;
                };
                chkEnablePriv.CheckedChanged += (s, e) => syncEnabled();
                chkNightExpose.CheckedChanged += (s, e) => syncEnabled();
                syncEnabled();

                grpPrivacy.Controls.AddRange(new Control[]
                {
                    chkEnablePriv, chkNightExpose, lblBaraj, numBaraj,
                    lblNight, dtpStart, lblDash, dtpEnd, btnPanicInside
                });

                var btnSave = CreateButton("Kaydet", new Point(285, 518), new Size(95, 34), accentGreen);
                var btnCancel = CreateButton("İptal", new Point(390, 518), new Size(95, 34), Color.FromArgb(65, 75, 88));

                Action<bool> applyDialogLang = isEn =>
                {
                    dlg.Text = isEn ? "Settings" : "Ayarlar";
                    grpGeneral.Text = isEn ? "General" : "Genel";
                    chkMinTray.Text = isEn ? "Minimize to system tray" : "Küçültüldüğünde sistem tepsisine gizle";
                    chkPreventSleep.Text = isEn ? "Prevent sleep while idling cards" : "Kart kasılırken bilgisayarın uykuya geçmesini engelle";
                    chkShutdownDone.Text = isEn ? "Shut down PC when all cards finish (60s)" : "Tüm kartlar bitince bilgisayarı kapat (60 sn içinde)";
                    chkOnlyPlayed.Text = isEn ? "Only idle previously played (>0 hrs) games" : "Sadece daha önce oynanmış (>0 sa) oyunları kas";
                    lblLang.Text = isEn ? "Language:" : "Dil:";

                    grpBehavior.Text = isEn ? "Idle Behavior" : "Çalışma Davranışı";
                    rbFast.Text = isEn ? "Fast Mode (Warm to 2h in bulk, then 10m + 40s switch)" : "Hızlı Mod (2 saate kadar toplu, sonra 10 dk ısıtma + 40 sn geçiş)";
                    rbSolo.Text = isEn ? "Idle each game one by one (Solo)" : "Her oyunu ayrı ayrı çalıştır (Tek tek)";
                    rbAll.Text = isEn ? "Idle all games simultaneously" : "Tüm oyunları aynı anda (eş zamanlı) çalıştır";
                    rbWhitelist.Text = isEn ? "Whitelist Mode (Only idle AppIDs in Whitelist)" : "Whitelist Modu (Sadece Whitelist listesindekileri çalıştır)";

                    grpSort.Text = isEn ? "Idle Order" : "Çalışma Sıralaması";
                    rbSortAlpha.Text = isEn ? "Default (Alphabetical order)" : "Varsayılan (Alfabetik Sırayla)";
                    rbSortMost.Text = isEn ? "Prioritize games with the most cards" : "En çok kart sayısı olan oyunlara öncelik ver";
                    rbSortLeast.Text = isEn ? "Prioritize games with the fewest cards" : "En az kart sayısı olan oyunlara öncelik ver";

                    grpPrivacy.Text = isEn ? "Private Games & Family Protection" : "Gizli Oyun ve Aile Koruması";
                    chkEnablePriv.Text = isEn ? "Include hidden (Private) games in card idling" : "Gizli (Özel) oyunları da kart kasmaya dahil et";
                    chkNightExpose.Text = isEn ? "Unprivate during night hours to drop cards (re-hides when done)" : "Gece saatlerinde açıp kart düşür (bitince geri gizler)";
                    lblBaraj.Text = isEn ? "Target:" : "Baraj:";
                    lblNight.Text = isEn ? "Night:" : "Gece:";
                    btnPanicInside.Text = isEn ? "🚨 Panic Hide" : "🚨 Acil Gizle";
                    btnSave.Text = isEn ? "Save" : "Kaydet";
                    btnCancel.Text = isEn ? "Cancel" : "İptal";
                };
                cmbLang.SelectedIndexChanged += (s, e) => applyDialogLang(cmbLang.SelectedIndex == 1);
                applyDialogLang(cmbLang.SelectedIndex == 1);

                btnSave.Click += (s, e) =>
                {
                    config.MinimizeToTray = chkMinTray.Checked;
                    config.PreventSleep = chkPreventSleep.Checked;
                    config.ShutdownWhenDone = chkShutdownDone.Checked;
                    config.IdleOnlyPlayed = chkOnlyPlayed.Checked;
                    config.Language = (cmbLang.SelectedIndex == 1) ? "en" : "tr";
                    config.IdleBehavior = rbSolo.Checked ? 1 : (rbAll.Checked ? 2 : (rbWhitelist.Checked ? 3 : 0));
                    config.IdleSortOrder = rbSortMost.Checked ? 1 : (rbSortLeast.Checked ? 2 : 0);
                    config.AutoReprivateOnExit = true;
                    config.EnablePrivacyShield = chkEnablePriv.Checked;
                    config.Mode = chkNightExpose.Checked ? 0 : 1;
                    config.TargetHiddenHours = (double)numBaraj.Value;
                    config.NightStartHour = dtpStart.Value.Hour;
                    config.NightStartMinute = dtpStart.Value.Minute;
                    config.NightEndHour = dtpEnd.Value.Hour;
                    config.NightEndMinute = dtpEnd.Value.Minute;
                    storage.SaveConfig(config);
                    UpdatePrivacyUiVisibility();
                    ApplyLanguageUi();
                    changed = true;
                    dlg.Close();
                };
                btnCancel.Click += (s, e) => dlg.Close();

                dlg.Controls.AddRange(new Control[] { grpGeneral, grpBehavior, grpSort, grpPrivacy, btnSave, btnCancel });
                dlg.ShowDialog(this);
            }

            if (changed)
            {
                AppendLogSafe(AppLang.T("Ayarlar kaydedildi.", "Settings saved."));
                await RefreshBadgesAndOrchestrateAsync();
            }
        }

        private async Task RefreshBadgesAndOrchestrateAsync()
        {
            if (isRefreshing) return;
            if (string.IsNullOrWhiteSpace(config.SteamLoginSecure))
            {
                AppendLogSafe(AppLang.T(
                    "Önce oturum bağlayın ('📱 QR Giriş' veya 'Çerez').",
                    "Connect your Steam session first ('📱 QR Login' or 'Cookie')."));
                return;
            }

            isRefreshing = true;
            btnRefreshMain.Enabled = false;
            btnRefreshMain.Text = AppLang.T("⏳ Taranıyor...", "⏳ Scanning...");

            bool authExpired = false;
            string authExpiredMsg = "";
            try
            {
                AppendLogSafe(AppLang.T("Steam Rozetler sayfası taranıyor...", "Scanning Steam Badges page..."));
                var exposedSet = new HashSet<int>(engine.GetExposedAppIds());

                var fetched = await Task.Run(() =>
                {
                    var privIds = SteamClientService.GetPrivateAppIds(config.SteamLoginSecure);
                    return SteamClientService.FetchBadgesWithCardDrops(config, privIds);
                });

                bool cfgChanged = false;
                foreach (var g in fetched)
                {
                    if (exposedSet.Contains(g.AppId))
                    {
                        g.IsProtectedPrivate = true;
                        g.IsTemporarilyExposed = true;
                    }
                    if (g.IsProtectedPrivate && !config.ProtectedPrivateApps.Contains(g.AppId))
                    {
                        config.ProtectedPrivateApps.Add(g.AppId);
                        cfgChanged = true;
                    }
                }
                if (cfgChanged)
                    storage.SaveConfig(config);

                games = fetched;

                if (isFarming)
                {
                    if (games.Count == 0 && config.IdleBehavior != 3)
                    {
                        AppendLogSafe(AppLang.T("Tebrikler! Düşürülecek kart kalmadı.", "All done! No card drops remaining."));
                        bool shouldShutdown = config.ShutdownWhenDone;
                        await StopFarmingInternalAsync();
                        if (shouldShutdown)
                        {
                            AppendLogSafe(AppLang.T(
                                "Tüm kartlar bittiği için bilgisayar 60 saniye içinde kapatılıyor...",
                                "All cards finished. Shutting down PC in 60 seconds..."));
                            try
                            {
                                string shutdownExe = Path.Combine(Environment.SystemDirectory, "shutdown.exe");
                                Process.Start(new ProcessStartInfo(shutdownExe, "/s /t 60") { UseShellExecute = false, CreateNoWindow = true });
                            }
                            catch { }
                        }
                    }
                    else
                    {
                        await Task.Run(() => engine.ApplyOrchestration(config, games));
                    }
                }

                RenderGrid();
                int totalCards = games.Sum(x => x.CardsRemaining);
                if (sessionInitialCards < 0)
                    sessionInitialCards = totalCards;
                sessionDroppedCards = Math.Max(0, sessionInitialCards - totalCards);
                AppendLogSafe(string.Format(
                    AppLang.T(
                        "Tarama tamamlandı: {0} oyun, {1} kalan kart (Bu oturumda düşen: {2}).",
                        "Scan complete: {0} game(s), {1} card(s) remaining (Dropped this session: {2})."),
                    games.Count, totalCards, sessionDroppedCards));
            }
            catch (UnauthorizedAccessException uex)
            {
                authExpired = true;
                authExpiredMsg = uex.Message;
                AppendLogSafe(AppLang.T("OTURUM UYARISI: ", "SESSION WARNING: ") + uex.Message);
            }
            catch (System.Net.WebException wex)
            {
                var httpResp = wex.Response as System.Net.HttpWebResponse;
                if (httpResp != null && httpResp.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    authExpired = true;
                    authExpiredMsg = AppLang.T(
                        "Steam oturumunun 24 saatlik süresi doldu! Üstten '📱 QR Giriş' butonuna basıp telefonundan okutarak yenileyebilirsin.",
                        "Steam 24-hour session expired! Click '📱 QR Login' at the top and scan with your phone to renew.");
                    AppendLogSafe(AppLang.T(
                        "OTURUM SÜRESİ DOLDU (401): '📱 QR Giriş' ile yeniden bağlanın.",
                        "SESSION EXPIRED (401): Reconnect with '📱 QR Login'."));
                    lblAuthStatus.Text = AppLang.T("⚠ Oturum süresi doldu — QR Giriş yapın", "⚠ Session expired — Sign in via QR");
                    lblAuthStatus.ForeColor = accentOrange;
                }
                else
                {
                    AppendLogSafe(AppLang.T("Ağ hatası: ", "Network error: ") + SteamClientService.SanitizeErrorMessage(wex.Message));
                }
            }
            catch (Exception ex)
            {
                AppendLogSafe(AppLang.T("Tarama hatası: ", "Scan error: ") + SteamClientService.SanitizeErrorMessage(ex.Message));
            }
            finally
            {
                btnRefreshMain.Enabled = true;
                btnRefreshMain.Text = AppLang.T("🔄 Yenile", "🔄 Refresh");
                isRefreshing = false;
            }

            if (authExpired)
            {
                if (isFarming) await StopFarmingInternalAsync();
                MessageBox.Show(authExpiredMsg, AppLang.T("Steam Oturumu Yenilenmeli", "Steam Session Renewal Required"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private async Task ToggleFarmingAsync()
        {
            if (!isFarming)
            {
                if (string.IsNullOrWhiteSpace(config.SteamLoginSecure))
                {
                    MessageBox.Show(
                        AppLang.T("Önce Steam oturumunu bağlamalısın ('📱 QR Giriş' veya 'Çerez').", "Connect your Steam session first ('📱 QR Login' or 'Cookie')."),
                        AppLang.T("Oturum Gerekli", "Session Required"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                engine.ResetFastModeCycle();
                engine.KillExternalSteamIdleProcesses();
                isFarming = true;
                if (config.PreventSleep)
                {
                    try { SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED); } catch { }
                }
                btnStartStop.Text = AppLang.T("⏹ DURDUR", "⏹ STOP");
                btnStartStop.BackColor = accentOrange;
                refreshTimer.Start();

                AppendLogSafe(AppLang.T("Kart kasma başlatıldı.", "Card idling started."));
                await RefreshBadgesAndOrchestrateAsync();
            }
            else
            {
                await StopFarmingInternalAsync();
            }
        }

        private async Task StopFarmingInternalAsync()
        {
            isFarming = false;
            refreshTimer.Stop();
            try { SetThreadExecutionState(ES_CONTINUOUS); } catch { }
            btnStartStop.Text = AppLang.T("▶ BAŞLAT", "▶ START");
            btnStartStop.BackColor = accentGreen;

            await Task.Run(() => engine.EmergencyReprivateAll(config, games));
            engine.ResetFastModeCycle();
            foreach (var g in games)
            {
                bool wasRunning = g.IsRunning;
                g.IsRunning = false;
                if (wasRunning ||
                    g.StatusText.Contains("Kasılıyor") || g.StatusText.Contains("Gizli Mod") ||
                    g.StatusText.Contains("Baraj") || g.StatusText.Contains("Kart Düşürülüyor") ||
                    g.StatusText.Contains("Hızlı Mod") || g.StatusText.Contains("Eş Zamanlı") ||
                    g.StatusText.Contains("Warming") || g.StatusText.Contains("Privacy") ||
                    g.StatusText.Contains("Dropping") || g.StatusText.Contains("Fast Mode") ||
                    g.StatusText.Contains("Idling") || g.StatusText.Contains("Triggering"))
                {
                    g.StatusText = AppLang.T("Durduruldu", "Stopped");
                }
            }
            RenderGrid();
            AppendLogSafe(AppLang.T("Durduruldu.", "Stopped."));
        }

        private void ExecutePanicHide()
        {
            isFarming = false;
            refreshTimer.Stop();
            try { SetThreadExecutionState(ES_CONTINUOUS); } catch { }
            btnStartStop.Text = AppLang.T("▶ BAŞLAT", "▶ START");
            btnStartStop.BackColor = accentGreen;

            var allToHide = games.Where(g => g.IsProtectedPrivate || (!g.IsCurrentlyPrivate && config.ProtectedPrivateApps.Contains(g.AppId)))
                                 .Select(g => g.AppId)
                                 .Union(engine.GetExposedAppIds())
                                 .Distinct()
                                 .ToList();

            engine.StopAllProcesses();
            engine.KillExternalSteamIdleProcesses();

            if (allToHide.Count > 0 && !string.IsNullOrWhiteSpace(config.SteamLoginSecure))
            {
                string err;
                if (SteamClientService.SetAppsPrivacy(config.SteamLoginSecure, allToHide, true, out err))
                {
                    engine.ClearExposedState();
                    foreach (var g in games.Where(x => allToHide.Contains(x.AppId)))
                    {
                        g.IsCurrentlyPrivate = true;
                        g.IsTemporarilyExposed = false;
                        g.IsRunning = false;
                        g.StatusText = AppLang.T("Gizlendi (Özel)", "Hidden (Private)");
                    }
                    AppendLogSafe(string.Format(AppLang.T(
                        "🚨 ACİL GİZLEME: {0} oyun durduruldu ve ÖZEL yapıldı!",
                        "🚨 PANIC HIDE: {0} game(s) stopped and set to PRIVATE!"), allToHide.Count));
                }
                else
                {
                    AppendLogSafe(AppLang.T("GİZLEME HATASI: ", "HIDE ERROR: ") + err);
                }
            }
            else
            {
                AppendLogSafe(AppLang.T("🚨 Tüm oyun işlemleri durduruldu.", "🚨 All game processes stopped."));
            }
            RenderGrid();
        }

        private async Task AddSelectedToBlacklistAsync()
        {
            if (gridGames.SelectedRows.Count == 0)
            {
                MessageBox.Show(
                    AppLang.T("Kara listeye eklemek istediğin oyunu tablodan seç.", "Select the game(s) you want to blacklist from the table."),
                    AppLang.T("Oyun Seçilmedi", "No Game Selected"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            var selectedIds = new List<int>();
            foreach (DataGridViewRow row in gridGames.SelectedRows)
            {
                int id;
                if (row.Cells["AppId"].Value != null && int.TryParse(row.Cells["AppId"].Value.ToString(), out id))
                    selectedIds.Add(id);
            }
            if (selectedIds.Count == 0) return;

            if (config.BlacklistedApps == null)
                config.BlacklistedApps = new List<BlacklistedAppEntry>();

            var exposedNow = new HashSet<int>(engine.GetExposedAppIds());
            foreach (int appId in selectedIds)
            {
                var g = games.FirstOrDefault(x => x.AppId == appId);
                string gName = g != null ? g.Name : ("App " + appId);

                engine.StopGameProcess(appId, gName);
                if (exposedNow.Contains(appId) || (g != null && g.IsProtectedPrivate && !g.IsCurrentlyPrivate))
                    await Task.Run(() => engine.ReprivateGame(config, appId, gName));

                if (!config.BlacklistedApps.Any(b => b.AppId == appId))
                    config.BlacklistedApps.Add(new BlacklistedAppEntry { AppId = appId, Name = gName });

                AppendLogSafe(AppLang.T("🚫 Kara Listeye alındı: ", "🚫 Blacklisted: ") + gName + " (" + appId + ")");
            }

            storage.SaveConfig(config);
            UpdateBlacklistButtonLabel();

            games.RemoveAll(x => selectedIds.Contains(x.AppId));
            if (isFarming && games.Count > 0)
                await Task.Run(() => engine.ApplyOrchestration(config, games));
            RenderGrid();
        }

        private async Task OpenBlacklistManagerDialogAsync()
        {
            bool changed = false;
            using (var dlg = new Form())
            {
                dlg.Text = AppLang.T("Kara Liste (Kasılmayacak Oyunlar)", "Blacklist (Skipped Games)");
                dlg.Size = new Size(500, 380);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = bgPanel;
                dlg.ForeColor = fgText;

                var lblInfo = new Label
                {
                    Text = AppLang.T("Kara listedeki oyunlar kart kasmada atlanır:", "Blacklisted games are skipped during card idling:"),
                    Location = new Point(16, 14),
                    AutoSize = true
                };
                var lst = new ListBox
                {
                    Location = new Point(16, 40),
                    Size = new Size(452, 240),
                    SelectionMode = SelectionMode.MultiExtended,
                    BackColor = bgInput,
                    ForeColor = fgText,
                    Font = new Font("Segoe UI", 9.5F)
                };

                Action reloadList = () =>
                {
                    lst.Items.Clear();
                    if (config.BlacklistedApps != null)
                        foreach (var item in config.BlacklistedApps)
                            lst.Items.Add(item.AppId + " — " + item.Name);
                };
                reloadList();

                var btnRemoveSel = CreateButton(AppLang.T("Seçilileri Çıkar", "Remove Selected"), new Point(16, 294), new Size(165, 34), accentGreen);
                var btnClearAll = CreateButton(AppLang.T("Tümünü Temizle", "Clear All"), new Point(190, 294), new Size(135, 34), accentRed);
                var btnClose = CreateButton(AppLang.T("Kapat", "Close"), new Point(368, 294), new Size(100, 34), Color.FromArgb(65, 75, 88));

                btnRemoveSel.Click += (s, e) =>
                {
                    if (lst.SelectedIndices.Count == 0) return;
                    foreach (int idx in lst.SelectedIndices.Cast<int>().OrderByDescending(i => i))
                        if (idx >= 0 && idx < config.BlacklistedApps.Count) config.BlacklistedApps.RemoveAt(idx);
                    storage.SaveConfig(config);
                    UpdateBlacklistButtonLabel();
                    reloadList();
                    changed = true;
                };

                btnClearAll.Click += (s, e) =>
                {
                    if (config.BlacklistedApps == null || config.BlacklistedApps.Count == 0) return;
                    config.BlacklistedApps.Clear();
                    storage.SaveConfig(config);
                    UpdateBlacklistButtonLabel();
                    reloadList();
                    changed = true;
                };

                btnClose.Click += (s, e) => dlg.Close();

                dlg.Controls.AddRange(new Control[] { lblInfo, lst, btnRemoveSel, btnClearAll, btnClose });
                dlg.ShowDialog(this);
            }

            if (changed)
                await RefreshBadgesAndOrchestrateAsync();
        }

        private async Task ManualSetPrivacySelectedAsync(bool makePrivate)
        {
            if (gridGames.SelectedRows.Count == 0)
            {
                MessageBox.Show(
                    AppLang.T("Tablodan en az bir oyun seçmelisin.", "Select at least one game from the table."),
                    AppLang.T("Seçim Yok", "No Selection"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            var selectedIds = new List<int>();
            foreach (DataGridViewRow row in gridGames.SelectedRows)
            {
                int id;
                if (row.Cells["AppId"].Value != null && int.TryParse(row.Cells["AppId"].Value.ToString(), out id))
                    selectedIds.Add(id);
            }
            if (selectedIds.Count == 0) return;

            string err = "";
            bool ok = await Task.Run(() => SteamClientService.SetAppsPrivacy(config.SteamLoginSecure, selectedIds, makePrivate, out err));
            if (ok)
            {
                if (makePrivate && !config.EnablePrivacyShield)
                {
                    config.EnablePrivacyShield = true;
                    UpdatePrivacyUiVisibility();
                }

                foreach (var g in games.Where(x => selectedIds.Contains(x.AppId)))
                {
                    g.IsCurrentlyPrivate = makePrivate;
                    g.IsProtectedPrivate = makePrivate;
                    g.IsTemporarilyExposed = false;
                    if (makePrivate)
                    {
                        if (!config.ProtectedPrivateApps.Contains(g.AppId))
                            config.ProtectedPrivateApps.Add(g.AppId);
                    }
                    else
                    {
                        config.ProtectedPrivateApps.Remove(g.AppId);
                    }
                }
                storage.SaveConfig(config);
                RenderGrid();
                AppendLogSafe(string.Format(
                    AppLang.T("{0} oyun {1} yapıldı.", "{0} game(s) set to {1}."),
                    selectedIds.Count,
                    makePrivate ? AppLang.T("🔒 ÖZEL", "🔒 PRIVATE") : AppLang.T("🌐 AÇIK", "🌐 PUBLIC")));
            }
            else
            {
                MessageBox.Show(
                    AppLang.T("Steam API hatası: ", "Steam API error: ") + err,
                    AppLang.T("Hata", "Error"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void RenderGrid()
        {
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action(RenderGrid));
                return;
            }

            var selectedIds = new HashSet<int>();
            foreach (DataGridViewRow r in gridGames.SelectedRows)
            {
                int id;
                if (r.Cells["AppId"].Value != null && int.TryParse(r.Cells["AppId"].Value.ToString(), out id))
                    selectedIds.Add(id);
            }

            gridGames.SuspendLayout();
            gridGames.Rows.Clear();

            var visibleList = config.EnablePrivacyShield
                ? games
                : games.Where(g => !g.IsCurrentlyPrivate && !g.IsProtectedPrivate).ToList();

            string query = (txtSearch != null && txtSearch.Text != null) ? txtSearch.Text.Trim() : "";
            if (!string.IsNullOrEmpty(query))
            {
                visibleList = visibleList.Where(g =>
                    (g.Name != null && g.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    g.AppId.ToString().Contains(query)).ToList();
            }

            var prioSet = new HashSet<int>(config.PriorityAppIds ?? new List<int>());

            foreach (var g in visibleList)
            {
                string privText;
                Color privColor;
                if (g.IsCurrentlyPrivate)
                {
                    privText = AppLang.T("🔒 Özel", "🔒 Private");
                    privColor = Color.FromArgb(130, 210, 120);
                }
                else if (g.IsTemporarilyExposed || g.IsProtectedPrivate)
                {
                    privText = AppLang.T("⚠️ Geçici Açık", "⚠️ Temp. Public");
                    privColor = accentOrange;
                }
                else
                {
                    privText = AppLang.T("🌐 Açık", "🌐 Public");
                    privColor = Color.FromArgb(165, 180, 195);
                }

                string displayName = prioSet.Contains(g.AppId) ? ("⚡ " + g.Name) : g.Name;
                string statusPrefix = g.IsRunning
                    ? AppLang.T("[ÇALIŞIYOR] ", "[RUNNING] ")
                    : AppLang.T("[BEKLİYOR] ", "[IDLE] ");
                string cardUnit = AppLang.IsEnglish ? (g.CardsRemaining == 1 ? " card" : " cards") : " kart";
                int rowIdx = gridGames.Rows.Add(
                    g.AppId,
                    displayName,
                    privText,
                    g.HoursPlayed.ToString("0.0") + AppLang.T(" sa", " hrs"),
                    g.CardsRemaining + cardUnit,
                    statusPrefix + g.StatusText
                );

                var row = gridGames.Rows[rowIdx];
                row.Cells["Privacy"].Style.ForeColor = privColor;
                if (g.IsRunning)
                {
                    row.Cells["Status"].Style.ForeColor = Color.FromArgb(155, 235, 70);
                    row.DefaultCellStyle.BackColor = Color.FromArgb(24, 48, 34);
                }
                if (selectedIds.Contains(g.AppId))
                    row.Selected = true;
            }

            gridGames.ResumeLayout();

            if (games.Count == 0 && sessionInitialCards < 0)
            {
                lblSummaryStats.Text = AppLang.T("Hazır.", "Ready.");
            }
            else
            {
                int totalCards = visibleList.Sum(x => x.CardsRemaining);
                int runningCount = visibleList.Count(x => x.IsRunning);
                lblSummaryStats.Text = string.Format(
                    AppLang.T(
                        "Oyun: {0} | Kart: {1} | Düşen: +{2} | Aktif: {3}",
                        "Games: {0} | Cards: {1} | Dropped: +{2} | Active: {3}"),
                    visibleList.Count, totalCards, sessionDroppedCards, runningCount);
            }
        }

        private void HideToTray()
        {
            this.Hide();
            trayIcon.ShowBalloonTip(2000, "CardIdle", AppLang.T("Arka planda çalışıyor.", "Running in the background."), ToolTipIcon.Info);
        }

        private void ShowFromTray()
        {
            this.Show();
            this.WindowState = FormWindowState.Normal;
            this.Activate();
        }

        private void AppendLogSafe(string line)
        {
            if (txtLog == null || txtLog.IsDisposed) return;
            if (txtLog.InvokeRequired)
            {
                txtLog.BeginInvoke(new Action<string>(AppendLogSafe), line);
                return;
            }
            if (txtLog.TextLength > 25000)
                txtLog.Text = txtLog.Text.Substring(txtLog.TextLength - 15000);
            txtLog.AppendText(line + Environment.NewLine);
        }

        private void OnMainFormClosing(object sender, FormClosingEventArgs e)
        {
            try
            {
                refreshTimer.Stop();
                guardWatchTimer.Stop();
                storage.SaveConfig(config);
                if (config.AutoReprivateOnExit)
                    engine.EmergencyReprivateAll(config, games);
                else
                    engine.StopAllProcesses();

                if (trayIcon != null)
                {
                    trayIcon.Visible = false;
                    trayIcon.Dispose();
                }
            }
            catch { }
        }

        private static string GetRuntimeDir()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteamHayaletKart", "runtime");
        }

        private static void ExtractEmbeddedRuntime()
        {
            var asm = Assembly.GetExecutingAssembly();
            string[] resNames = asm.GetManifestResourceNames();
            if (resNames == null || resNames.Length == 0) return;

            string runtimeDir = GetRuntimeDir();
            string appDataAppDir = Path.GetDirectoryName(runtimeDir);
            if (!Directory.Exists(appDataAppDir))
                Directory.CreateDirectory(appDataAppDir);
            NativeSecurityHelper.AssertDirectoryNotReparsePoint(appDataAppDir);
            try { NativeSecurityHelper.ApplyCurrentUserDirectoryAcl(appDataAppDir); } catch { }

            if (!Directory.Exists(runtimeDir))
                Directory.CreateDirectory(runtimeDir);
            NativeSecurityHelper.AssertDirectoryNotReparsePoint(runtimeDir);
            try { NativeSecurityHelper.ApplyCurrentUserDirectoryAcl(runtimeDir); } catch { }

            // Madde 6: HtmlAgilityPack.dll artık yalnızca bellekten yüklendiği için diskte eski kopyası varsa başlangıçta temizle
            string legacyHap = Path.Combine(runtimeDir, "HtmlAgilityPack.dll");
            if (File.Exists(legacyHap))
            {
                try
                {
                    if ((File.GetAttributes(legacyHap) & FileAttributes.ReparsePoint) != 0)
                    {
                        File.Delete(legacyHap);
                    }
                    else
                    {
                        NativeSecurityHelper.CheckExistingFileNotReparsePoint(legacyHap);
                        File.SetAttributes(legacyHap, FileAttributes.Normal);
                        File.Delete(legacyHap);
                    }
                }
                catch { }
            }

            foreach (string resName in resNames)
            {
                string safeName = Path.GetFileName(resName);
                if (string.IsNullOrEmpty(safeName)) continue;
                // Yalnızca HtmlAgilityPack.dll bellekten yüklenir (Steamworks.NET.dll harici steam-idle.exe süreci için runtime'a çıkarılır ve SHA-256 ile doğrulanır)
                if (string.Equals(safeName, "HtmlAgilityPack.dll", StringComparison.OrdinalIgnoreCase))
                    continue;

                string targetPath = Path.GetFullPath(Path.Combine(runtimeDir, safeName));
                string rootPrefix = Path.GetFullPath(runtimeDir) + Path.DirectorySeparatorChar;
                if (!targetPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) continue;

                // Madde 2: Handle tabanlı ReparsePoint / Symlink doğrulaması
                bool exists = NativeSecurityHelper.CheckExistingFileNotReparsePoint(targetPath);

                using (var stream = asm.GetManifestResourceStream(resName))
                {
                    if (stream == null) continue;
                    byte[] embeddedBytes = ReadStreamFully(stream);

                    bool needWrite = !exists;
                    if (!needWrite)
                    {
                        try
                        {
                            using (var sha = System.Security.Cryptography.SHA256.Create())
                            using (var fs = NativeSecurityHelper.OpenReadLockedNoReparse(targetPath))
                            {
                                string embHash = BitConverter.ToString(sha.ComputeHash(embeddedBytes));
                                string diskHash = BitConverter.ToString(sha.ComputeHash(fs));
                                needWrite = !string.Equals(embHash, diskHash, StringComparison.Ordinal);
                            }
                        }
                        catch (InvalidOperationException)
                        {
                            throw;
                        }
                        catch
                        {
                            needWrite = true;
                        }
                    }

                    if (needWrite)
                    {
                        if (string.Equals(safeName, "steam-idle.exe", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(safeName, "steam_api.dll", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(safeName, "Steamworks.NET.dll", StringComparison.OrdinalIgnoreCase))
                        {
                            foreach (var p in Process.GetProcessesByName("steam-idle"))
                            {
                                try { p.Kill(); p.WaitForExit(1500); } catch { }
                            }
                        }
                        NativeSecurityHelper.AtomicWriteProtectedFile(runtimeDir, targetPath, embeddedBytes, true);
                    }
                    else
                    {
                        try { NativeSecurityHelper.ApplyCurrentUserFileAcl(targetPath); } catch { }
                    }
                }
            }
        }

        private static byte[] ReadStreamFully(Stream stream)
        {
            byte[] buf = new byte[stream.Length];
            int offset = 0;
            while (offset < buf.Length)
            {
                int r = stream.Read(buf, offset, buf.Length - offset);
                if (r <= 0) break;
                offset += r;
            }
            return buf;
        }

        [STAThread]
        static void Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += (s, ev) =>
            {
                try
                {
                    string name = new AssemblyName(ev.Name).Name;
                    if (string.IsNullOrEmpty(name) || name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase))
                        return null;
                    if (string.Equals(name, "HtmlAgilityPack", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(name, "Steamworks.NET", StringComparison.OrdinalIgnoreCase))
                    {
                        var asm = Assembly.GetExecutingAssembly();
                        using (var stream = asm.GetManifestResourceStream(name + ".dll"))
                        {
                            if (stream != null)
                                return Assembly.Load(ReadStreamFully(stream));
                        }
                    }
                }
                catch { }
                return null;
            };

            try
            {
                ExtractEmbeddedRuntime();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Runtime integrity error / Çalışma zamanı bütünlük hatası: " + ex.Message,
                    "Security Warning / Güvenlik Uyarısı",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }

            bool autoStart = args != null && args.Any(a => string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(autoStart));
        }
    }
}
