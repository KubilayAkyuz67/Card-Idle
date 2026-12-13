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
        private Label lblSummaryStats;
        private TextBox txtSearch;
        private Button btnStartStop;
        private Button btnRefreshMain;
        private Button btnSettings;
        private Button btnQuickPanic;
        private Button btnBlacklistAdd;
        private Button btnBlacklistManage;
        private Button btnWhitelist;
        private Button btnQrLogin;
        private Button btnCookieSettings;
        private Button btnLogoutMain;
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
            string adminTag = IsRunningAsAdmin() ? " [Yönetici]" : "";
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
                Text = "Oturum kontrol ediliyor...",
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

            var lblSearch = new Label { Text = "🔍 Ara:", Location = new Point(422, 21), AutoSize = true, ForeColor = fgText };
            txtSearch = new TextBox
            {
                Location = new Point(474, 18),
                Size = new Size(140, 26),
                BackColor = bgInput,
                ForeColor = fgText,
                BorderStyle = BorderStyle.FixedSingle
            };
            txtSearch.TextChanged += (s, e) => RenderGrid();

            lblSummaryStats = new Label
            {
                Text = "Hazır.",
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

            var btnMinimizeTray = CreateButton("Tepsiye Gizle", new Point(734, 8), new Size(120, 32), Color.FromArgb(42, 55, 70));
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
            gridMenu.Items.Add("⚡ Öncelikli Kas (Sıradaki Yap)", null, async (s, e) => await TogglePrioritySelectedAsync());
            gridMenu.Items.Add("✅ Whitelist'e Ekle / Çıkar", null, async (s, e) => await ToggleWhitelistSelectedAsync());
            gridMenu.Items.Add("🌐 Steam Rozet Sayfasını Aç", null, (s, e) => OpenSelectedBadgePage());
            gridMenu.Items.Add(new ToolStripSeparator());
            gridMenu.Items.Add("🚫 Bu Oyunu Kasma (Kara Listeye Ekle)", null, async (s, e) => await AddSelectedToBlacklistAsync());
            gridMenu.Items.Add(new ToolStripSeparator());
            gridMenu.Items.Add("🔒 Seçilileri ÖZEL Yap (Aileden Gizle)", null, async (s, e) => await ManualSetPrivacySelectedAsync(true));
            gridMenu.Items.Add("🌐 Seçilileri ÖZELDEN ÇIKAR (Açık Yap)", null, async (s, e) => await ManualSetPrivacySelectedAsync(false));
            gridMenu.Items.Add(new ToolStripSeparator());
            gridMenu.Items.Add("🔄 Rozetleri Yenile", null, async (s, e) => await RefreshBadgesAndOrchestrateAsync());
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
            trayMenu.Items.Add("Pencereyi Göster", null, (s, e) => ShowFromTray());
            trayMenu.Items.Add("🚨 Acil Gizle (Panik)", null, (s, e) => ExecutePanicHide());
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("Çıkış", null, (s, e) => this.Close());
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
                        AppendLogSafe("Sabah güvenlik saati geldi! Geçici açık özel oyunlar gizleniyor...");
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
            bool en = string.Equals(config.Language, "en", StringComparison.OrdinalIgnoreCase);
            btnStartStop.Text = isFarming ? (en ? "⏹ STOP" : "⏹ DURDUR") : (en ? "▶ START" : "▶ BAŞLAT");
            btnRefreshMain.Text = en ? "🔄 Refresh" : "🔄 Yenile";
            btnQuickPanic.Text = en ? "🚨 Panic Hide" : "🚨 Acil Gizle";
            btnSettings.Text = en ? "⚙️ Settings" : "⚙️ Ayarlar";
            if (btnLogoutMain != null) btnLogoutMain.Text = en ? "Logout" : "Oturumu Kapat";
            btnCookieSettings.Text = en ? "Cookie" : "Çerez";
            btnQrLogin.Text = en ? "📱 QR Login" : "📱 QR Giriş";
            btnBlacklistAdd.Text = en ? "🚫 Blacklist Game" : "🚫 Bu Oyunu Kasma (Blacklist)";
            if (gridGames.Columns["Name"] != null) gridGames.Columns["Name"].HeaderText = en ? "Game Name" : "Oyun Adı";
            if (gridGames.Columns["Privacy"] != null) gridGames.Columns["Privacy"].HeaderText = en ? "Privacy" : "Gizlilik";
            if (gridGames.Columns["Hours"] != null) gridGames.Columns["Hours"].HeaderText = en ? "Hours" : "Saat";
            if (gridGames.Columns["Cards"] != null) gridGames.Columns["Cards"].HeaderText = en ? "Cards Left" : "Kalan Kart";
            if (gridGames.Columns["Status"] != null) gridGames.Columns["Status"].HeaderText = en ? "Status" : "Durum";
            UpdateBlacklistButtonLabel();
            UpdateWhitelistButtonLabel();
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
                lblAuthStatus.Text = "✔ Steam Bağlı (" + sid64 + ")";
                lblAuthStatus.ForeColor = Color.FromArgb(140, 214, 62);
            }
            else
            {
                lblAuthStatus.Text = "✖ Oturum yok — '📱 QR Giriş' veya 'Çerez'e basın";
                lblAuthStatus.ForeColor = accentOrange;
            }
        }

        private async Task OnFirstShownAsync()
        {
            AppendLogSafe("Uygulama hazır.");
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
                dlg.Text = "Steam Oturum Çerezleri";
                dlg.Size = new Size(540, 240);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = bgPanel;
                dlg.ForeColor = fgText;

                var l1 = new Label { Text = "steamLoginSecure:", Location = new Point(16, 20), AutoSize = true };
                var t1 = new TextBox { Text = config.SteamLoginSecure, Location = new Point(145, 17), Size = new Size(365, 26), BackColor = bgInput, ForeColor = fgText, UseSystemPasswordChar = true };

                var l2 = new Label { Text = "sessionid (opsiyonel):", Location = new Point(16, 60), AutoSize = true };
                var t2 = new TextBox { Text = config.SessionId, Location = new Point(145, 57), Size = new Size(365, 26), BackColor = bgInput, ForeColor = fgText, UseSystemPasswordChar = true };

                var l3 = new Label { Text = "Profil URL (opsiyonel):", Location = new Point(16, 100), AutoSize = true };
                var t3 = new TextBox { Text = config.ProfileUrl, Location = new Point(145, 97), Size = new Size(365, 26), BackColor = bgInput, ForeColor = fgText };

                var btnLogout = CreateButton("Oturumu Kapat", new Point(16, 148), new Size(135, 34), accentRed);
                var btnSave = CreateButton("Kaydet", new Point(315, 148), new Size(92, 34), accentGreen);
                var btnCancel = CreateButton("İptal", new Point(418, 148), new Size(92, 34), Color.FromArgb(65, 75, 88));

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
            AppendLogSafe("Oturum kapatıldı ve yerel kasa (vault.dpapi) sıfırlanarak güvenli şekilde silindi.");
            if (dialogToClose != null) dialogToClose.Close();
            MessageBox.Show(
                this,
                "Yerel oturum bilgileri (vault.dpapi) sıfırlanarak güvenli şekilde silindi.\n\n" +
                "Bilgi: Steam oturum anahtarı 24 saatliktir; sunucu tarafında hemen sonlandırmak isterseniz Steam hesap ayarlarından diğer cihazları çıkarabilirsiniz.",
                "Oturum Kapatıldı",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private async Task OpenQrLoginDialogAsync()
        {
            using (var dlg = new Form())
            {
                dlg.Text = "Steam Mobil QR ile Giriş";
                dlg.Size = new Size(360, 420);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = bgPanel;
                dlg.ForeColor = fgText;

                var lblTop = new Label
                {
                    Text = "Telefonundaki Steam uygulamasını açıp QR kodu okut:",
                    Location = new Point(16, 14),
                    Size = new Size(315, 36),
                    TextAlign = ContentAlignment.MiddleCenter,
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
                };

                var picQr = new PictureBox
                {
                    Location = new Point(45, 56),
                    Size = new Size(256, 256),
                    SizeMode = PictureBoxSizeMode.Zoom,
                    BackColor = Color.White
                };

                var lblStatus = new Label
                {
                    Text = "QR kodu oluşturuluyor...",
                    Location = new Point(16, 322),
                    Size = new Size(315, 24),
                    TextAlign = ContentAlignment.MiddleCenter,
                    ForeColor = accentBlue
                };

                var btnCancel = CreateButton("İptal", new Point(125, 350), new Size(96, 32), Color.FromArgb(65, 75, 88));
                btnCancel.Click += (s, e) => dlg.Close();

                dlg.Controls.AddRange(new Control[] { lblTop, picQr, lblStatus, btnCancel });

                SteamClientService.QrSessionInfo qrSession = null;
                var pollTimer = new Timer { Interval = 1500 };
                bool closed = false;
                dlg.FormClosing += (s, e) => { closed = true; pollTimer.Stop(); pollTimer.Dispose(); };

                dlg.Shown += async (s, e) =>
                {
                    try
                    {
                        qrSession = await Task.Run(() => SteamClientService.BeginQrLogin());
                        if (closed) return;
                        picQr.Image = SimpleQrEncoder.GenerateBitmap(qrSession.ChallengeUrl, 6, 3);
                        lblStatus.Text = "Telefondan onay bekleniyor...";
                        pollTimer.Start();
                    }
                    catch (Exception ex)
                    {
                        if (!closed) lblStatus.Text = "QR hatası: " + SteamClientService.SanitizeErrorMessage(ex.Message);
                    }
                };

                pollTimer.Tick += async (s, e) =>
                {
                    if (qrSession == null || closed) return;
                    pollTimer.Stop();
                    try
                    {
                        string sls = "", newUrl = "", err = "";
                        bool loggedIn = await Task.Run(() => SteamClientService.PollQrLogin(qrSession, out sls, out newUrl, out err));
                        if (closed) return;

                        if (loggedIn && !string.IsNullOrEmpty(sls))
                        {
                            config.SteamLoginSecure = sls;
                            if (string.IsNullOrEmpty(config.SessionId))
                                config.SessionId = SteamClientService.GenerateRandomSessionId();
                            string sid64 = SteamClientService.ExtractSteamId64(sls);
                            config.ProfileUrl = "https://steamcommunity.com/profiles/" + sid64;
                            storage.SaveConfig(config);
                            UpdateAuthLabel();
                            AppendLogSafe("QR ile Steam girişi başarılı! (SteamID: " + sid64 + ")");
                            dlg.DialogResult = DialogResult.OK;
                            dlg.Close();
                            return;
                        }
                        if (!string.IsNullOrEmpty(err))
                        {
                            lblStatus.Text = "Hata: " + SteamClientService.SanitizeErrorMessage(err);
                            return; // Kalıcı hata durumunda sonsuz polling yapma
                        }
                        if (!string.IsNullOrEmpty(newUrl))
                        {
                            var oldImg = picQr.Image;
                            picQr.Image = SimpleQrEncoder.GenerateBitmap(newUrl, 6, 3);
                            if (oldImg != null) oldImg.Dispose();
                        }
                        pollTimer.Start();
                    }
                    catch (Exception ex)
                    {
                        if (!closed) lblStatus.Text = "QR hata: " + SteamClientService.SanitizeErrorMessage(ex.Message);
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
                dlg.Text = "Whitelist (AppID Listesi)";
                dlg.Size = new Size(440, 360);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = bgPanel;
                dlg.ForeColor = fgText;

                var lbl = new Label { Text = "Yalnızca burada seçili AppID'ler çalıştırılır (Blacklist'in tersi):", Location = new Point(14, 14), AutoSize = true };
                var txtId = new TextBox { Location = new Point(14, 40), Size = new Size(280, 26), BackColor = bgInput, ForeColor = fgText };
                var btnAdd = CreateButton("Ekle", new Point(302, 38), new Size(110, 28), accentGreen);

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

                var btnDel = CreateButton("Seçiliyi Sil", new Point(14, 276), new Size(120, 32), accentRed);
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
                var btnClose = CreateButton("Kapat", new Point(312, 276), new Size(100, 32), Color.FromArgb(65, 75, 88));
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

                var lblLang = new Label { Text = "Dil:", Location = new Point(315, 26), AutoSize = true, ForeColor = fgText, Font = new Font("Segoe UI", 9F) };
                var cmbLang = new ComboBox
                {
                    Location = new Point(345, 22),
                    Size = new Size(112, 26),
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
                    Location = new Point(58, 81),
                    Size = new Size(56, 26),
                    DecimalPlaces = 1,
                    Increment = 0.5M,
                    Minimum = 0.5M,
                    Maximum = 24.0M,
                    Value = (decimal)Math.Max(0.5, Math.Min(24.0, config.TargetHiddenHours)),
                    BackColor = bgInput,
                    ForeColor = fgText
                };

                var lblNight = new Label { Text = "Gece:", Location = new Point(122, 84), AutoSize = true, ForeColor = fgText, Font = new Font("Segoe UI", 9.5F) };
                var dtpStart = new DateTimePicker
                {
                    Location = new Point(164, 81),
                    Size = new Size(60, 26),
                    Format = DateTimePickerFormat.Custom,
                    CustomFormat = "HH:mm",
                    ShowUpDown = true,
                    Value = DateTime.Today.AddHours(config.NightStartHour).AddMinutes(config.NightStartMinute)
                };
                var lblDash = new Label { Text = "-", Location = new Point(228, 84), AutoSize = true, ForeColor = fgText };
                var dtpEnd = new DateTimePicker
                {
                    Location = new Point(239, 81),
                    Size = new Size(60, 26),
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
                AppendLogSafe("Ayarlar kaydedildi.");
                await RefreshBadgesAndOrchestrateAsync();
            }
        }

        private async Task RefreshBadgesAndOrchestrateAsync()
        {
            if (isRefreshing) return;
            if (string.IsNullOrWhiteSpace(config.SteamLoginSecure))
            {
                AppendLogSafe("Önce oturum bağlayın ('📱 QR Giriş' veya 'Çerez').");
                return;
            }

            isRefreshing = true;
            btnRefreshMain.Enabled = false;
            btnRefreshMain.Text = "⏳ Taranıyor...";

            bool authExpired = false;
            string authExpiredMsg = "";
            try
            {
                AppendLogSafe("Steam Rozetler sayfası taranıyor...");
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
                        AppendLogSafe("Tebrikler! Düşürülecek kart kalmadı.");
                        bool shouldShutdown = config.ShutdownWhenDone;
                        await StopFarmingInternalAsync();
                        if (shouldShutdown)
                        {
                            AppendLogSafe("Tüm kartlar bittiği için bilgisayar 60 saniye içinde kapatılıyor...");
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
                AppendLogSafe(string.Format("Tarama tamamlandı: {0} oyun, {1} kalan kart (Bu oturumda düşen: {2}).", games.Count, totalCards, sessionDroppedCards));
            }
            catch (UnauthorizedAccessException uex)
            {
                authExpired = true;
                authExpiredMsg = uex.Message;
                AppendLogSafe("OTURUM UYARISI: " + uex.Message);
            }
            catch (System.Net.WebException wex)
            {
                var httpResp = wex.Response as System.Net.HttpWebResponse;
                if (httpResp != null && httpResp.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    authExpired = true;
                    authExpiredMsg = "Steam oturumunun 24 saatlik süresi doldu! Üstten '📱 QR Giriş' butonuna basıp telefonundan okutarak yenileyebilirsin.";
                    AppendLogSafe("OTURUM SÜRESİ DOLDU (401): '📱 QR Giriş' ile yeniden bağlanın.");
                    lblAuthStatus.Text = "⚠ Oturum süresi doldu — QR Giriş yapın";
                    lblAuthStatus.ForeColor = accentOrange;
                }
                else
                {
                    AppendLogSafe("Ağ hatası: " + SteamClientService.SanitizeErrorMessage(wex.Message));
                }
            }
            catch (Exception ex)
            {
                AppendLogSafe("Tarama hatası: " + SteamClientService.SanitizeErrorMessage(ex.Message));
            }
            finally
            {
                btnRefreshMain.Enabled = true;
                btnRefreshMain.Text = string.Equals(config.Language, "en", StringComparison.OrdinalIgnoreCase) ? "🔄 Refresh" : "🔄 Yenile";
                isRefreshing = false;
            }

            if (authExpired)
            {
                if (isFarming) await StopFarmingInternalAsync();
                MessageBox.Show(authExpiredMsg, "Steam Oturumu Yenilenmeli", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private async Task ToggleFarmingAsync()
        {
            if (!isFarming)
            {
                if (string.IsNullOrWhiteSpace(config.SteamLoginSecure))
                {
                    MessageBox.Show("Önce Steam oturumunu bağlamalısın ('📱 QR Giriş' veya 'Çerez').", "Oturum Gerekli", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                engine.ResetFastModeCycle();
                engine.KillExternalSteamIdleProcesses();
                isFarming = true;
                if (config.PreventSleep)
                {
                    try { SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED); } catch { }
                }
                btnStartStop.Text = "⏹ DURDUR";
                btnStartStop.BackColor = accentOrange;
                refreshTimer.Start();

                AppendLogSafe("Kart kasma başlatıldı.");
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
            btnStartStop.Text = "▶ BAŞLAT";
            btnStartStop.BackColor = accentGreen;

            await Task.Run(() => engine.EmergencyReprivateAll(config, games));
            engine.ResetFastModeCycle();
            foreach (var g in games)
            {
                g.IsRunning = false;
                if (g.StatusText.Contains("Kasılıyor") || g.StatusText.Contains("Gizli Mod") || g.StatusText.Contains("Baraj") || g.StatusText.Contains("Kart Düşürülüyor"))
                    g.StatusText = "Durduruldu";
            }
            RenderGrid();
            AppendLogSafe("Durduruldu.");
        }

        private void ExecutePanicHide()
        {
            isFarming = false;
            refreshTimer.Stop();
            try { SetThreadExecutionState(ES_CONTINUOUS); } catch { }
            btnStartStop.Text = "▶ BAŞLAT";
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
                        g.StatusText = "Gizlendi (Özel)";
                    }
                    AppendLogSafe("🚨 ACİL GİZLEME: " + allToHide.Count + " oyun durduruldu ve ÖZEL yapıldı!");
                }
                else
                {
                    AppendLogSafe("GİZLEME HATASI: " + err);
                }
            }
            else
            {
                AppendLogSafe("🚨 Tüm oyun işlemleri durduruldu.");
            }
            RenderGrid();
        }

        private async Task AddSelectedToBlacklistAsync()
        {
            if (gridGames.SelectedRows.Count == 0)
            {
                MessageBox.Show("Kara listeye eklemek istediğin oyunu tablodan seç.", "Oyun Seçilmedi", MessageBoxButtons.OK, MessageBoxIcon.Information);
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

                AppendLogSafe("🚫 Kara Listeye alındı: " + gName + " (" + appId + ")");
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
                dlg.Text = "Kara Liste (Kasılmayacak Oyunlar)";
                dlg.Size = new Size(500, 380);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = bgPanel;
                dlg.ForeColor = fgText;

                var lblInfo = new Label { Text = "Kara listedeki oyunlar kart kasmada atlanır:", Location = new Point(16, 14), AutoSize = true };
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

                var btnRemoveSel = CreateButton("Seçilileri Çıkar", new Point(16, 294), new Size(165, 34), accentGreen);
                var btnClearAll = CreateButton("Tümünü Temizle", new Point(190, 294), new Size(135, 34), accentRed);
                var btnClose = CreateButton("Kapat", new Point(368, 294), new Size(100, 34), Color.FromArgb(65, 75, 88));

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
                MessageBox.Show("Tablodan en az bir oyun seçmelisin.", "Seçim Yok", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
                AppendLogSafe(selectedIds.Count + " oyun " + (makePrivate ? "🔒 ÖZEL" : "🌐 AÇIK") + " yapıldı.");
            }
            else
            {
                MessageBox.Show("Steam API hatası: " + err, "Hata", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
                    privText = "🔒 Özel";
                    privColor = Color.FromArgb(130, 210, 120);
                }
                else if (g.IsTemporarilyExposed || g.IsProtectedPrivate)
                {
                    privText = "⚠️ Geçici Açık";
                    privColor = accentOrange;
                }
                else
                {
                    privText = "🌐 Açık";
                    privColor = Color.FromArgb(165, 180, 195);
                }

                string displayName = prioSet.Contains(g.AppId) ? ("⚡ " + g.Name) : g.Name;
                string statusPrefix = g.IsRunning ? "[ÇALIŞIYOR] " : "[BEKLİYOR] ";
                int rowIdx = gridGames.Rows.Add(
                    g.AppId,
                    displayName,
                    privText,
                    g.HoursPlayed.ToString("0.0") + " sa",
                    g.CardsRemaining + " kart",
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

            int totalCards = visibleList.Sum(x => x.CardsRemaining);
            int runningCount = visibleList.Count(x => x.IsRunning);
            lblSummaryStats.Text = string.Format("Oyun: {0} | Kart: {1} | Düşen: +{2} | Aktif: {3}",
                visibleList.Count, totalCards, sessionDroppedCards, runningCount);
        }

        private void HideToTray()
        {
            this.Hide();
            trayIcon.ShowBalloonTip(2000, "CardIdle", "Arka planda çalışıyor.", ToolTipIcon.Info);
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
                MessageBox.Show("Çalışma zamanı bütünlük hatası: " + ex.Message, "Güvenlik Uyarısı", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            bool autoStart = args != null && args.Any(a => string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(autoStart));
        }
    }
}
