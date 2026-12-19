using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CISyncHub.Models;
using CISyncHub.Services;

namespace CISyncHub;

public partial class MainForm : Form
{
    private string _destConnStr = "";
    private string _sourceMLS = "";
    private string _sourceOptic = "";
    private string _sourceAIS = "";
    private string _sourceBTMTime = "";

    private bool _scheduleEnabled = true;
    private int _scheduleHour = 6;
    private int _scheduleMinute = 0;
    private DateTime? _lastScheduledRunDate = null;
    private System.Windows.Forms.Timer? _scheduleTimer;

    private NotifyIcon? _trayIcon;
    private ContextMenuStrip? _trayMenu;
    private bool _isSyncing = false;

    private YieldSyncService? _yieldService;
    private EmployeeSyncService? _empService;
    private MasterDataSyncService? _masterDataService;
    private IECycleTimeSyncService? _ieCycleService;
    private MachinesProcessSyncService? _machProcessService;
    private ProcessQuantitySyncService? _processQtyService;
    private LiveWipSyncService? _liveWipService;
    private DemandSyncService? _demandService;
    private ConnectionDiagnosticService? _diagService;

    private string _zv28FolderPath = @"C:\Users\Bhakti.Roesyadi\OneDrive - Excelitas Technologies Corp\Personal\5. Project\Capacity Planning\ZV28";
    private string? _selectedZv28File;
    private TabPage? _tabWeeklyDemand;
    private TextBox? _txtZv28Folder;
    private Label? _lblZv28DetectedFile;
    private Button? _btnBrowseZv28Folder;
    private Button? _btnBrowseZv28File;
    private Button? _btnSyncWeeklyDemand;
    private Button? _btnVerifyWeeklyDemandTable;

    private bool _liveWipAutoEnabled = true;
    private int _liveWipIntervalMinutes = 60;
    private DateTime _nextLiveWipRun = DateTime.Now.AddHours(1);
    private DateTime? _lastLiveWipRun = null;
    private TabPage? _tabLiveWip;
    private CheckBox? _chkMlsWip;
    private CheckBox? _chkOpticWip;
    private CheckBox? _chkAisWip;
    private CheckBox? _chkLiveWipAuto;
    private NumericUpDown? _nudLiveWipInterval;
    private Label? _lblLiveWipStatus;
    private Button? _btnSyncLiveWip;
    private Button? _btnVerifyLiveWipTable;

    public MainForm()
    {
        InitializeComponent();
        InitializeCustomComponents();
        LoadSettings();
        WireEvents();
    }

    private void InitializeCustomComponents()
    {

        _trayMenu = new ContextMenuStrip();
        _trayMenu.Items.Add("Open CI Sync Hub", null, (s, e) => RestoreFromTray());
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add("Sync All Now (Master, Yield, Employee, Cycle Time, Qty & WIP)", null, async (s, e) => await RunSyncAllAsync());
        _trayMenu.Items.Add("Sync Master Data Only (Product/Process/DeviceProcess/EmpGroup)", null, async (s, e) => await RunMasterDataSyncAsync());
        _trayMenu.Items.Add("Sync Yield Only", null, async (s, e) => await RunYieldSyncAsync());
        _trayMenu.Items.Add("Sync Employees Only", null, async (s, e) => await RunEmployeeSyncAsync());
        _trayMenu.Items.Add("Sync IE Cycle Time Only", null, async (s, e) => await RunIECycleSyncAsync());
        _trayMenu.Items.Add("Sync Process Quantity (QtyIn) Only", null, async (s, e) => await RunProcessQuantitySyncAsync());
        _trayMenu.Items.Add("Sync Live WIP Only (Hourly Replace)", null, async (s, e) => await RunLiveWipSyncAsync());
        _trayMenu.Items.Add("Sync Weekly Demand Only (ZV28 Excel)", null, async (s, e) => await RunWeeklyDemandSyncAsync());
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add("Exit", null, (s, e) => ForceExit());

        _trayIcon = new NotifyIcon(this.components)
        {
            Icon = SystemIcons.Application,
            Text = "CI Sync Hub (Excelitas Batam)",
            ContextMenuStrip = _trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (s, e) => RestoreFromTray();

        _scheduleTimer = new System.Windows.Forms.Timer(this.components)
        {
            Interval = 30000
        };
        _scheduleTimer.Tick += OnScheduleTimerTick;
        _scheduleTimer.Start();

        InitializeLiveWipTab();
        InitializeWeeklyDemandTab();
    }

    private void InitializeLiveWipTab()
    {
        _tabLiveWip = new TabPage("Live WIP (Hourly)")
        {
            BackColor = Color.White,
            Padding = new Padding(16)
        };

        var grpSrc = new GroupBox
        {
            Text = "Source Divisions (dmPChartDetail + dmHoldTransaction)",
            Location = new Point(20, 16),
            Size = new Size(420, 95),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
        };

        _chkMlsWip = new CheckBox { Text = "MLS (digimon_lighting)", Checked = true, Location = new Point(16, 28), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        _chkOpticWip = new CheckBox { Text = "OPTIC (digimon_vision)", Checked = true, Location = new Point(210, 28), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        _chkAisWip = new CheckBox { Text = "AIS (dbDigitmontDetection)", Checked = true, Location = new Point(16, 58), AutoSize = true, Font = new Font("Segoe UI", 9F) };

        grpSrc.Controls.Add(_chkMlsWip);
        grpSrc.Controls.Add(_chkOpticWip);
        grpSrc.Controls.Add(_chkAisWip);

        var grpHourly = new GroupBox
        {
            Text = "Hourly Live Auto-Sync Schedule",
            Location = new Point(456, 16),
            Size = new Size(440, 95),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
        };

        _chkLiveWipAuto = new CheckBox
        {
            Text = "Enable Live Auto-Sync every:",
            Checked = _liveWipAutoEnabled,
            Location = new Point(16, 28),
            AutoSize = true,
            Font = new Font("Segoe UI", 9F)
        };
        _nudLiveWipInterval = new NumericUpDown
        {
            Minimum = 5,
            Maximum = 240,
            Value = _liveWipIntervalMinutes,
            Location = new Point(215, 25),
            Size = new Size(65, 24),
            Font = new Font("Segoe UI", 9F)
        };
        var lblMins = new Label
        {
            Text = "minutes (default: 60 = 1 hour)",
            Location = new Point(286, 29),
            AutoSize = true,
            Font = new Font("Segoe UI", 8.5F),
            ForeColor = Color.DimGray
        };
        _lblLiveWipStatus = new Label
        {
            Text = $"Next hourly live sync: {_nextLiveWipRun:HH:mm:ss}",
            Location = new Point(16, 60),
            AutoSize = true,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(22, 163, 74)
        };

        grpHourly.Controls.Add(_chkLiveWipAuto);
        grpHourly.Controls.Add(_nudLiveWipInterval);
        grpHourly.Controls.Add(lblMins);
        grpHourly.Controls.Add(_lblLiveWipStatus);

        var grpInfo = new GroupBox
        {
            Text = "WIP State Mapping & Replace Rules (Target: CI_LSS.dbo.CI_LiveWIP)",
            Location = new Point(20, 122),
            Size = new Size(876, 108),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
        };

        var lblRules = new Label
        {
            Location = new Point(16, 26),
            Size = new Size(844, 72),
            Font = new Font("Segoe UI", 9F),
            ForeColor = Color.FromArgb(51, 65, 85),
            Text = "• TRIN  → WIP placed at CurrentProcess (In-Process / Running on Machine)\n" +
                   "• TROT  → WIP placed at NextProcess (Queue / Waiting on WIP Rack before next station; excludes finished FG lots)\n" +
                   "• HOLD  → WIP placed at CurrentProcess (Blocked / Quarantine + joined with dmHoldTransaction for Remark & PIC Engineer)\n" +
                   "• Replace Mode: Matching (Division, DeviceCode, PONumber, SerialPaperNo) are updated/replaced in-place; completed lots are automatically removed."
        };
        grpInfo.Controls.Add(lblRules);

        _btnSyncLiveWip = new Button
        {
            Text = "🔄 Sync Live WIP Now (Replace Snapshot)",
            Location = new Point(20, 244),
            Size = new Size(280, 42),
            BackColor = Color.FromArgb(14, 116, 144),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnSyncLiveWip.FlatAppearance.BorderSize = 0;

        _btnVerifyLiveWipTable = new Button
        {
            Text = "Verify CI_LiveWIP Table",
            Location = new Point(316, 244),
            Size = new Size(190, 42),
            BackColor = Color.FromArgb(241, 245, 249),
            ForeColor = Color.FromArgb(30, 41, 59),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };

        _tabLiveWip.Controls.Add(grpSrc);
        _tabLiveWip.Controls.Add(grpHourly);
        _tabLiveWip.Controls.Add(grpInfo);
        _tabLiveWip.Controls.Add(_btnSyncLiveWip);
        _tabLiveWip.Controls.Add(_btnVerifyLiveWipTable);

        int insertIndex = Math.Max(0, tabControl.TabPages.Count - 1);
        tabControl.TabPages.Insert(insertIndex, _tabLiveWip);
    }

    private void InitializeWeeklyDemandTab()
    {
        _tabWeeklyDemand = new TabPage("Weekly Demand (ZV28)")
        {
            BackColor = Color.White,
            Padding = new Padding(16)
        };

        var grpSource = new GroupBox
        {
            Text = "ZV28 Weekly Demand Source Folder / File (ZV28-CSD-DDMMYY.xlsx)",
            Location = new Point(20, 16),
            Size = new Size(876, 118),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
        };

        var lblPath = new Label
        {
            Text = "ZV28 Folder Path:",
            Location = new Point(16, 30),
            AutoSize = true,
            Font = new Font("Segoe UI", 9F)
        };

        _txtZv28Folder = new TextBox
        {
            Location = new Point(135, 27),
            Size = new Size(515, 24),
            Font = new Font("Segoe UI", 9F),
            Text = _zv28FolderPath
        };

        _btnBrowseZv28Folder = new Button
        {
            Text = "Browse Folder...",
            Location = new Point(658, 25),
            Size = new Size(102, 28),
            Font = new Font("Segoe UI", 8.5F),
            Cursor = Cursors.Hand
        };

        _btnBrowseZv28File = new Button
        {
            Text = "Pick .xlsx File...",
            Location = new Point(766, 25),
            Size = new Size(96, 28),
            Font = new Font("Segoe UI", 8.5F),
            Cursor = Cursors.Hand
        };

        _lblZv28DetectedFile = new Label
        {
            Text = "Latest detected file: (checking...)",
            Location = new Point(16, 68),
            Size = new Size(844, 38),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(14, 116, 144)
        };

        grpSource.Controls.Add(lblPath);
        grpSource.Controls.Add(_txtZv28Folder);
        grpSource.Controls.Add(_btnBrowseZv28Folder);
        grpSource.Controls.Add(_btnBrowseZv28File);
        grpSource.Controls.Add(_lblZv28DetectedFile);

        var grpRules = new GroupBox
        {
            Text = "Flexible Weekly Demand Rules (Target: CI_LSS.dbo.CI_WeeklyDemand)",
            Location = new Point(20, 144),
            Size = new Size(876, 98),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
        };

        var lblInfo = new Label
        {
            Location = new Point(16, 26),
            Size = new Size(844, 62),
            Font = new Font("Segoe UI", 9F),
            ForeColor = Color.FromArgb(51, 65, 85),
            Text = "• Dynamically reads all YYYYWW week columns (e.g. 202650..202722) per Material (DeviceCode) from sheet ZV28.\n" +
                   "• Automatically calculates DemandPerDay = DemandPerWeek / 6, WipMin = DemandPerDay × 30%, and WipMax = WipMin × 2.\n" +
                   "• Flexible replace-upsert on (DeviceCode, WeekCode): updates values whenever demand changes across weekly files."
        };
        grpRules.Controls.Add(lblInfo);

        _btnSyncWeeklyDemand = new Button
        {
            Text = "📊 Sync Weekly Demand (ZV28) Now",
            Location = new Point(20, 256),
            Size = new Size(280, 42),
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnSyncWeeklyDemand.FlatAppearance.BorderSize = 0;

        _btnVerifyWeeklyDemandTable = new Button
        {
            Text = "Verify CI_WeeklyDemand Table",
            Location = new Point(316, 256),
            Size = new Size(210, 42),
            BackColor = Color.FromArgb(241, 245, 249),
            ForeColor = Color.FromArgb(30, 41, 59),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };

        _tabWeeklyDemand.Controls.Add(grpSource);
        _tabWeeklyDemand.Controls.Add(grpRules);
        _tabWeeklyDemand.Controls.Add(_btnSyncWeeklyDemand);
        _tabWeeklyDemand.Controls.Add(_btnVerifyWeeklyDemandTable);

        int insertIndex = Math.Max(0, tabControl.TabPages.Count - 1);
        tabControl.TabPages.Insert(insertIndex, _tabWeeklyDemand);
    }

    private void LoadSettings()
    {
        try
        {
            string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "appsettings.json");
            if (!File.Exists(configPath))
            {
                configPath = Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json");
            }

            if (File.Exists(configPath))
            {
                string json = File.ReadAllText(configPath);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.TryGetProperty("ConnectionStrings", out var conns))
                {
                    if (conns.TryGetProperty("Destination", out var pDest)) _destConnStr = pDest.GetString() ?? "";
                    if (conns.TryGetProperty("Source_MLS", out var pMls)) _sourceMLS = pMls.GetString() ?? "";
                    if (conns.TryGetProperty("Source_OPTIC", out var pOpt)) _sourceOptic = pOpt.GetString() ?? "";
                    if (conns.TryGetProperty("Source_AIS", out var pAis)) _sourceAIS = pAis.GetString() ?? "";
                    if (conns.TryGetProperty("Source_BTMTime", out var pHr)) _sourceBTMTime = pHr.GetString() ?? "";
                }

                if (root.TryGetProperty("SyncSettings", out var sync))
                {
                    if (sync.TryGetProperty("EnableDailySchedule", out var pEn)) _scheduleEnabled = pEn.GetBoolean();
                    if (sync.TryGetProperty("DailyScheduleHour", out var pHr)) _scheduleHour = pHr.GetInt32();
                    if (sync.TryGetProperty("DailyScheduleMinute", out var pMin)) _scheduleMinute = pMin.GetInt32();
                    if (sync.TryGetProperty("Zv28FolderPath", out var pZv) && !string.IsNullOrWhiteSpace(pZv.GetString()))
                        _zv28FolderPath = pZv.GetString()!;
                }

                LogMessage("Configuration loaded successfully from appsettings.json.");
            }
            else
            {
                LogMessage("⚠️ appsettings.json not found! Using hardcoded fallback connection strings.");
                _destConnStr = "Server=BTMSQL01\\DIGITMONT_DEV;Database=CI_LSS;User Id=CI_Hub_User;Password=CiHubB4tam@excelitas;TrustServerCertificate=True;";
                _sourceMLS = "Server=ETCBTMA03\\DIGITMONT;Database=digimon_lighting;Integrated Security=SSPI;TrustServerCertificate=True;";
                _sourceOptic = "Server=ETCBTMA03\\DIGITMONT;Database=digimon_vision;Integrated Security=SSPI;TrustServerCertificate=True;";
                _sourceAIS = "Server=ETCBTMSQL01\\DIGITMONT;Database=dbDigitmontDetection;Integrated Security=SSPI;TrustServerCertificate=True;";
                _sourceBTMTime = "Server=ETCRESSQL02;Database=BTMTime;User Id=BTM_IT_RO;Password=ITreadonly!;TrustServerCertificate=True;";
            }

            _yieldService = new YieldSyncService(_destConnStr, LogMessage);
            _empService = new EmployeeSyncService(_destConnStr, LogMessage);
            _masterDataService = new MasterDataSyncService(_destConnStr, LogMessage);
            _ieCycleService = new IECycleTimeSyncService(_destConnStr, LogMessage);
            _machProcessService = new MachinesProcessSyncService(_destConnStr, LogMessage);
            _processQtyService = new ProcessQuantitySyncService(_destConnStr, LogMessage);
            _liveWipService = new LiveWipSyncService(_destConnStr, LogMessage);
            _demandService = new DemandSyncService(_destConnStr, LogMessage);
            _diagService = new ConnectionDiagnosticService(LogMessage);

            if (_txtZv28Folder != null) _txtZv28Folder.Text = _zv28FolderPath;
            RefreshZv28DetectedFileLabel();

            nudHour.Value = Math.Clamp(_scheduleHour, 0, 23);
            nudMinute.Value = Math.Clamp(_scheduleMinute, 0, 59);
            chkScheduleEnabled.Checked = _scheduleEnabled;
            chkAutoScheduleDash.Checked = _scheduleEnabled;
            UpdateScheduleCardStatus();

            dtpFrom.Value = DateTime.Today.AddDays(-7);
            dtpTo.Value = DateTime.Today;
            dtpFromPQ.Value = DateTime.Today.AddDays(-7);
            dtpToPQ.Value = DateTime.Today;
        }
        catch (Exception ex)
        {
            LogMessage($"❌ Error loading settings: {ex.Message}");
        }
    }

    private void WireEvents()
    {

        btnSyncAll.Click += async (s, e) => await RunSyncAllAsync();
        btnDashSyncYield.Click += async (s, e) => await RunYieldSyncAsync();
        btnDashSyncEmployee.Click += async (s, e) => await RunEmployeeSyncAsync();
        btnDashSyncIECycle.Click += async (s, e) => await RunIECycleSyncAsync();
        btnDashSyncProcessQty.Click += async (s, e) => await RunProcessQuantitySyncAsync();
        chkAutoScheduleDash.CheckedChanged += (s, e) =>
        {
            chkScheduleEnabled.Checked = chkAutoScheduleDash.Checked;
            _scheduleEnabled = chkAutoScheduleDash.Checked;
            UpdateScheduleCardStatus();
        };

        btnSyncYield.Click += async (s, e) => await RunYieldSyncAsync();
        btnVerifyYieldTable.Click += async (s, e) => await VerifyYieldTableAsync();
        rbToday.CheckedChanged += (s, e) => OnDatePresetChanged();
        rbYesterday.CheckedChanged += (s, e) => OnDatePresetChanged();
        rbLast7Days.CheckedChanged += (s, e) => OnDatePresetChanged();
        rbLast30Days.CheckedChanged += (s, e) => OnDatePresetChanged();
        rbAllTime.CheckedChanged += (s, e) => OnDatePresetChanged();
        rbCustom.CheckedChanged += (s, e) => OnDatePresetChanged();

        btnSyncEmployee.Click += async (s, e) => await RunEmployeeSyncAsync();

        btnSyncIECycle.Click += async (s, e) => await RunIECycleSyncAsync();
        btnVerifyIECycleTable.Click += async (s, e) => await VerifyIECycleTableAsync();

        btnSyncProcessQty.Click += async (s, e) => await RunProcessQuantitySyncAsync();
        btnVerifyProcessQtyTable.Click += async (s, e) => await VerifyProcessQuantityTableAsync();
        rbTodayPQ.CheckedChanged += (s, e) => OnDatePresetPQChanged();
        rbYesterdayPQ.CheckedChanged += (s, e) => OnDatePresetPQChanged();
        rbLast7DaysPQ.CheckedChanged += (s, e) => OnDatePresetPQChanged();
        rbLast30DaysPQ.CheckedChanged += (s, e) => OnDatePresetPQChanged();
        rbAllTimePQ.CheckedChanged += (s, e) => OnDatePresetPQChanged();
        rbCustomPQ.CheckedChanged += (s, e) => OnDatePresetPQChanged();

        if (_btnSyncLiveWip != null) _btnSyncLiveWip.Click += async (s, e) => await RunLiveWipSyncAsync();
        if (_btnVerifyLiveWipTable != null) _btnVerifyLiveWipTable.Click += async (s, e) => await VerifyLiveWipTableAsync();
        if (_chkLiveWipAuto != null)
        {
            _chkLiveWipAuto.CheckedChanged += (s, e) =>
            {
                _liveWipAutoEnabled = _chkLiveWipAuto.Checked;
                if (_liveWipAutoEnabled)
                {
                    _nextLiveWipRun = DateTime.Now.AddMinutes(_liveWipIntervalMinutes);
                }
                UpdateLiveWipScheduleLabel();
            };
        }
        if (_nudLiveWipInterval != null)
        {
            _nudLiveWipInterval.ValueChanged += (s, e) =>
            {
                _liveWipIntervalMinutes = (int)_nudLiveWipInterval.Value;
                _nextLiveWipRun = DateTime.Now.AddMinutes(_liveWipIntervalMinutes);
                UpdateLiveWipScheduleLabel();
            };
        }

        if (_btnBrowseZv28Folder != null)
        {
            _btnBrowseZv28Folder.Click += (s, e) =>
            {
                using var fbd = new FolderBrowserDialog { SelectedPath = _txtZv28Folder?.Text ?? _zv28FolderPath };
                if (fbd.ShowDialog() == DialogResult.OK)
                {
                    _zv28FolderPath = fbd.SelectedPath;
                    _selectedZv28File = null;
                    if (_txtZv28Folder != null) _txtZv28Folder.Text = _zv28FolderPath;
                    RefreshZv28DetectedFileLabel();
                }
            };
        }
        if (_btnBrowseZv28File != null)
        {
            _btnBrowseZv28File.Click += (s, e) =>
            {
                using var ofd = new OpenFileDialog
                {
                    Filter = "Excel Files (*.xlsx)|*.xlsx",
                    InitialDirectory = Directory.Exists(_zv28FolderPath) ? _zv28FolderPath : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                };
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    _selectedZv28File = ofd.FileName;
                    _zv28FolderPath = Path.GetDirectoryName(ofd.FileName) ?? _zv28FolderPath;
                    if (_txtZv28Folder != null) _txtZv28Folder.Text = _zv28FolderPath;
                    RefreshZv28DetectedFileLabel();
                }
            };
        }
        if (_txtZv28Folder != null)
        {
            _txtZv28Folder.TextChanged += (s, e) =>
            {
                _zv28FolderPath = _txtZv28Folder.Text.Trim();
                _selectedZv28File = null;
                RefreshZv28DetectedFileLabel();
            };
        }
        if (_btnSyncWeeklyDemand != null) _btnSyncWeeklyDemand.Click += async (s, e) => await RunWeeklyDemandSyncAsync();
        if (_btnVerifyWeeklyDemandTable != null) _btnVerifyWeeklyDemandTable.Click += async (s, e) => await VerifyWeeklyDemandTableAsync();

        btnTestConnections.Click += async (s, e) => await RunDiagnosticsAsync();
        chkScheduleEnabled.CheckedChanged += (s, e) =>
        {
            chkAutoScheduleDash.Checked = chkScheduleEnabled.Checked;
            _scheduleEnabled = chkScheduleEnabled.Checked;
            UpdateScheduleCardStatus();
        };
        nudHour.ValueChanged += (s, e) => { _scheduleHour = (int)nudHour.Value; UpdateScheduleCardStatus(); };
        nudMinute.ValueChanged += (s, e) => { _scheduleMinute = (int)nudMinute.Value; UpdateScheduleCardStatus(); };

        btnClearLog.Click += (s, e) => txtLog.Clear();
        btnCopyLog.Click += (s, e) =>
        {
            if (!string.IsNullOrEmpty(txtLog.Text))
            {
                Clipboard.SetText(txtLog.Text);
                MessageBox.Show("Execution logs copied to clipboard.", "CI Sync Hub", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        };
        btnSaveLog.Click += (s, e) => SaveLogToFile();

        this.Resize += (s, e) =>
        {
            if (this.WindowState == FormWindowState.Minimized)
            {
                this.Hide();
                _trayIcon?.ShowBalloonTip(2000, "CI Sync Hub", "Application is running in the background tray.", ToolTipIcon.Info);
            }
        };
    }

    private void OnDatePresetChanged()
    {
        if (rbToday.Checked)
        {
            dtpFrom.Value = DateTime.Today;
            dtpTo.Value = DateTime.Today;
            dtpFrom.Enabled = false;
            dtpTo.Enabled = false;
        }
        else if (rbYesterday.Checked)
        {
            dtpFrom.Value = DateTime.Today.AddDays(-1);
            dtpTo.Value = DateTime.Today.AddDays(-1);
            dtpFrom.Enabled = false;
            dtpTo.Enabled = false;
        }
        else if (rbLast7Days.Checked)
        {
            dtpFrom.Value = DateTime.Today.AddDays(-7);
            dtpTo.Value = DateTime.Today;
            dtpFrom.Enabled = false;
            dtpTo.Enabled = false;
        }
        else if (rbLast30Days.Checked)
        {
            dtpFrom.Value = DateTime.Today.AddDays(-30);
            dtpTo.Value = DateTime.Today;
            dtpFrom.Enabled = false;
            dtpTo.Enabled = false;
        }
        else if (rbAllTime.Checked)
        {
            dtpFrom.Enabled = false;
            dtpTo.Enabled = false;
        }
        else if (rbCustom.Checked)
        {
            dtpFrom.Enabled = true;
            dtpTo.Enabled = true;
        }
    }

    private void OnDatePresetPQChanged()
    {
        if (rbTodayPQ.Checked)
        {
            dtpFromPQ.Value = DateTime.Today;
            dtpToPQ.Value = DateTime.Today;
            dtpFromPQ.Enabled = false;
            dtpToPQ.Enabled = false;
        }
        else if (rbYesterdayPQ.Checked)
        {
            dtpFromPQ.Value = DateTime.Today.AddDays(-1);
            dtpToPQ.Value = DateTime.Today.AddDays(-1);
            dtpFromPQ.Enabled = false;
            dtpToPQ.Enabled = false;
        }
        else if (rbLast7DaysPQ.Checked)
        {
            dtpFromPQ.Value = DateTime.Today.AddDays(-7);
            dtpToPQ.Value = DateTime.Today;
            dtpFromPQ.Enabled = false;
            dtpToPQ.Enabled = false;
        }
        else if (rbLast30DaysPQ.Checked)
        {
            dtpFromPQ.Value = DateTime.Today.AddDays(-30);
            dtpToPQ.Value = DateTime.Today;
            dtpFromPQ.Enabled = false;
            dtpToPQ.Enabled = false;
        }
        else if (rbAllTimePQ.Checked)
        {
            dtpFromPQ.Enabled = false;
            dtpToPQ.Enabled = false;
        }
        else if (rbCustomPQ.Checked)
        {
            dtpFromPQ.Enabled = true;
            dtpToPQ.Enabled = true;
        }
    }

    private void UpdateScheduleCardStatus()
    {
        if (_scheduleEnabled)
        {
            lblCardScheduleStatus.Text = $"Active (Daily @ {_scheduleHour:D2}:{_scheduleMinute:D2})";
            lblCardScheduleStatus.ForeColor = Color.FromArgb(46, 204, 113);
        }
        else
        {
            lblCardScheduleStatus.Text = "Disabled";
            lblCardScheduleStatus.ForeColor = Color.FromArgb(231, 76, 60);
        }
    }

    private void UpdateLiveWipScheduleLabel()
    {
        if (_lblLiveWipStatus == null) return;
        if (_liveWipAutoEnabled)
        {
            string lastInfo = _lastLiveWipRun.HasValue ? $" | Last: {_lastLiveWipRun.Value:HH:mm:ss}" : "";
            _lblLiveWipStatus.Text = $"Active — Next run: {_nextLiveWipRun:HH:mm:ss}{lastInfo}";
            _lblLiveWipStatus.ForeColor = Color.FromArgb(22, 163, 74);
        }
        else
        {
            _lblLiveWipStatus.Text = "Hourly Auto-Sync Disabled";
            _lblLiveWipStatus.ForeColor = Color.FromArgb(220, 38, 38);
        }
    }

    // Daily full schedule & hourly Live WIP auto-sync dispatcher
    private async void OnScheduleTimerTick(object? sender, EventArgs e)
    {
        if (_isSyncing) return;

        var now = DateTime.Now;

        if (_scheduleEnabled && now.Hour == _scheduleHour && now.Minute == _scheduleMinute)
        {
            if (!_lastScheduledRunDate.HasValue || _lastScheduledRunDate.Value.Date != now.Date)
            {
                _lastScheduledRunDate = now;
                LogMessage($"⏰ Daily schedule trigger fired at {now:yyyy-MM-dd HH:mm:ss}!");
                _trayIcon?.ShowBalloonTip(3000, "CI Sync Hub", "Daily scheduled sync is executing...", ToolTipIcon.Info);

                await RunSyncAllAsync();
                return;
            }
        }

        if (_liveWipAutoEnabled && now >= _nextLiveWipRun)
        {
            _nextLiveWipRun = now.AddMinutes(_liveWipIntervalMinutes);
            LogMessage($"🔄 Hourly Live WIP Auto-Sync triggered at {now:yyyy-MM-dd HH:mm:ss}...");
            await RunLiveWipSyncAsync(silent: true);
        }
    }

    // Full sync sequence: Employee -> Master Data -> Yield -> IE Cycle/Machines -> QtyIn -> Live WIP
    public async Task RunSyncAllAsync()
    {
        if (_isSyncing)
        {
            MessageBox.Show("A synchronization process is already running.", "Operation In Progress", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SetSyncingState(true, "Synchronizing All Data (Employees + Daily Yield)...");

        try
        {
            LogMessage("============================================================");
            LogMessage($"[START FULL SYNC] Triggered at {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            LogMessage("============================================================");

            await RunEmployeeSyncInternalAsync();

            await RunMasterDataSyncInternalAsync(true, true, true);

            await RunYieldSyncInternalAsync(DateTime.Today.AddDays(-7), DateTime.Today, true, true, true);

            await RunIECycleSyncInternalAsync(true, true, true);

            await RunProcessQuantitySyncInternalAsync(DateTime.Today.AddDays(-7), DateTime.Today, true, true, true);

            await RunLiveWipSyncInternalAsync(true, true, true);
            _lastLiveWipRun = DateTime.Now;
            _nextLiveWipRun = DateTime.Now.AddMinutes(_liveWipIntervalMinutes);
            UpdateLiveWipScheduleLabel();

            if (!string.IsNullOrWhiteSpace(DemandSyncService.FindLatestZv28File(_zv28FolderPath)))
            {
                await RunWeeklyDemandSyncInternalAsync();
            }

            LogMessage("============================================================");
            LogMessage($"🎉 [FULL SYNC COMPLETE] All operations finished at {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            LogMessage("============================================================");

            _trayIcon?.ShowBalloonTip(3000, "CI Sync Hub", "Full synchronization completed successfully!", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            LogMessage($"❌ Full Sync failed: {ex.Message}");
        }
        finally
        {
            SetSyncingState(false, "Ready. Full synchronization finished.");
        }
    }

    public async Task RunYieldSyncAsync()
    {
        if (_isSyncing)
        {
            MessageBox.Show("A synchronization process is already running.", "Operation In Progress", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        DateTime? start = null;
        DateTime? end = null;

        if (rbToday.Checked)
        {
            start = DateTime.Today;
            end = DateTime.Today;
        }
        else if (rbYesterday.Checked)
        {
            start = DateTime.Today.AddDays(-1);
            end = DateTime.Today.AddDays(-1);
        }
        else if (rbLast7Days.Checked)
        {
            start = DateTime.Today.AddDays(-7);
            end = DateTime.Today;
        }
        else if (rbLast30Days.Checked)
        {
            start = DateTime.Today.AddDays(-30);
            end = DateTime.Today;
        }
        else if (rbCustom.Checked)
        {
            start = dtpFrom.Value.Date;
            end = dtpTo.Value.Date;
        }

        bool syncMls = chkMLS.Checked;
        bool syncOptic = chkOptic.Checked;
        bool syncAis = chkAIS.Checked;

        if (!syncMls && !syncOptic && !syncAis)
        {
            MessageBox.Show("Please select at least one source division (MLS, OPTIC, or AIS).", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SetSyncingState(true, "Synchronizing Daily Yield...");
        try
        {
            await RunYieldSyncInternalAsync(start, end, syncMls, syncOptic, syncAis);
        }
        finally
        {
            SetSyncingState(false, "Ready. Yield sync finished.");
        }
    }

    private async Task RunYieldSyncInternalAsync(DateTime? start, DateTime? end, bool syncMls, bool syncOptic, bool syncAis)
    {
        if (_yieldService == null) return;

        var sources = new List<SyncSourceConfig>();

        if (syncMls)
        {
            sources.Add(new SyncSourceConfig
            {
                Key = "MLS",
                Name = "Digitmont MLS",
                Division = "MLS",
                ConnectionString = _sourceMLS,
                ServerName = @"ETCBTMA03\DIGITMONT",
                DatabaseName = "digimon_lighting"
            });
        }

        if (syncOptic)
        {
            sources.Add(new SyncSourceConfig
            {
                Key = "OPTIC",
                Name = "Digitmont OPTIC",
                Division = "OPTIC",
                ConnectionString = _sourceOptic,
                ServerName = @"ETCBTMA03\DIGITMONT",
                DatabaseName = "digimon_vision"
            });
        }

        if (syncAis)
        {
            sources.Add(new SyncSourceConfig
            {
                Key = "AIS",
                Name = "Digitmont AIS",
                Division = "AIS",
                ConnectionString = _sourceAIS,
                ServerName = @"ETCBTMSQL01\DIGITMONT",
                DatabaseName = "dbDigitmontDetection"
            });
        }

        int totalExtracted = 0;
        int totalUpserted = 0;
        int successCount = 0;

        await _yieldService.EnsureDestinationTableExistsAsync();

        foreach (var source in sources)
        {
            var res = await _yieldService.SyncSourceAsync(source, start, end);
            if (res.Success)
            {
                successCount++;
                totalExtracted += res.RecordsExtracted;
                totalUpserted += res.RecordsUpserted;
            }
        }

        lblCardYieldStatus.Text = $"Last Sync: {DateTime.Now:HH:mm:ss} ({totalUpserted:N0} records)";
        lblCardYieldStatus.ForeColor = successCount == sources.Count ? Color.FromArgb(46, 204, 113) : Color.FromArgb(230, 126, 34);

        LogMessage($"Yield Sync Summary: {successCount}/{sources.Count} divisions completed. Extracted {totalExtracted:N0}, Upserted {totalUpserted:N0}.");
    }

    public async Task RunEmployeeSyncAsync()
    {
        if (_isSyncing)
        {
            MessageBox.Show("A synchronization process is already running.", "Operation In Progress", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SetSyncingState(true, "Synchronizing Employee Master...");
        try
        {
            await RunEmployeeSyncInternalAsync();
        }
        finally
        {
            SetSyncingState(false, "Ready. Employee sync finished.");
        }
    }

    private async Task RunEmployeeSyncInternalAsync()
    {
        if (_empService == null) return;

        await _empService.EnsureDestinationTableExistsAsync();
        var res = await _empService.SyncEmployeesAsync(_sourceBTMTime);

        if (res.Success)
        {
            lblCardEmpStatus.Text = $"Last Sync: {DateTime.Now:HH:mm:ss} ({res.TotalEmployeesSynced:N0} emps)";
            lblCardEmpStatus.ForeColor = Color.FromArgb(46, 204, 113);
        }
        else
        {
            lblCardEmpStatus.Text = "Last Sync: Failed";
            lblCardEmpStatus.ForeColor = Color.FromArgb(231, 76, 60);
        }
    }

    public async Task RunIECycleSyncAsync()
    {
        if (_isSyncing)
        {
            MessageBox.Show("A synchronization process is already running.", "Operation In Progress", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool syncMls = chkMlsIE.Checked;
        bool syncOptic = chkOpticIE.Checked;
        bool syncAis = chkAisIE.Checked;

        if (!syncMls && !syncOptic && !syncAis)
        {
            MessageBox.Show("Please select at least one division (MLS, OPTIC, or AIS) to sync IE Cycle Time.", "Selection Required", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        SetSyncingState(true, "Synchronizing Master Data, IE Cycle Time & Machine Matrix...");
        try
        {
            await RunMasterDataSyncInternalAsync(syncMls, syncOptic, syncAis);
            await RunIECycleSyncInternalAsync(syncMls, syncOptic, syncAis);
            _trayIcon?.ShowBalloonTip(3000, "CI Sync Hub", "Master Data & IE Cycle Time sync finished successfully!", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            LogMessage($"❌ IE Cycle Time Sync failed: {ex.Message}");
        }
        finally
        {
            SetSyncingState(false, "Ready. IE Cycle Time synchronization finished.");
        }
    }

    private async Task RunIECycleSyncInternalAsync(bool syncMls, bool syncOptic, bool syncAis)
    {
        if (_ieCycleService == null)
            _ieCycleService = new IECycleTimeSyncService(_destConnStr, LogMessage);
        if (_machProcessService == null)
            _machProcessService = new MachinesProcessSyncService(_destConnStr, LogMessage);

        LogMessage("------------------------------------------------------------");
        LogMessage($"[START] IE Cycle Time & Machine Matrix Sync starting at {DateTime.Now:yyyy-MM-dd HH:mm:ss}...");
        LogMessage("------------------------------------------------------------");

        await _ieCycleService.EnsureDestinationTableExistsAsync();
        await _machProcessService.EnsureDestinationTableExistsAsync();

        var sources = new List<SyncSourceConfig>();

        if (syncMls && !string.IsNullOrWhiteSpace(_sourceMLS))
        {
            sources.Add(new SyncSourceConfig
            {
                Key = "MLS",
                Name = "MLS Lighting",
                Division = "MLS",
                ConnectionString = _sourceMLS,
                ServerName = "ETCBTMA03\\DIGITMONT",
                DatabaseName = "digimon_lighting"
            });
        }

        if (syncOptic && !string.IsNullOrWhiteSpace(_sourceOptic))
        {
            sources.Add(new SyncSourceConfig
            {
                Key = "OPTIC",
                Name = "OPTIC / VISION",
                Division = "OPTIC",
                ConnectionString = _sourceOptic,
                ServerName = "ETCBTMA03\\DIGITMONT",
                DatabaseName = "digimon_vision"
            });
        }

        if (syncAis && !string.IsNullOrWhiteSpace(_sourceAIS))
        {
            sources.Add(new SyncSourceConfig
            {
                Key = "AIS",
                Name = "AIS Detection",
                Division = "AIS",
                ConnectionString = _sourceAIS,
                ServerName = "ETCBTMSQL01\\DIGITMONT",
                DatabaseName = "dbDigitmontDetection"
            });
        }

        int totalExtractedCycle = 0;
        int totalUpsertedCycle = 0;
        int totalExtractedMach = 0;
        int totalUpsertedMach = 0;

        foreach (var src in sources)
        {
            var resCycle = await _ieCycleService.SyncSourceAsync(src);
            if (resCycle.Success)
            {
                totalExtractedCycle += resCycle.RecordsExtracted;
                totalUpsertedCycle += resCycle.RecordsUpserted;
            }

            var resMach = await _machProcessService.SyncSourceAsync(src);
            if (resMach.Success)
            {
                totalExtractedMach += resMach.RecordsExtracted;
                totalUpsertedMach += resMach.RecordsUpserted;
            }
        }

        LogMessage("------------------------------------------------------------");
        LogMessage($"[SUMMARY] IE Cycle Time Sync: {totalExtractedCycle:N0} extracted, {totalUpsertedCycle:N0} upserted.");
        LogMessage($"[SUMMARY] Machine Matrix (dmMachinesProcess): {totalExtractedMach:N0} extracted, {totalUpsertedMach:N0} upserted.");
        LogMessage("------------------------------------------------------------");
    }

    public async Task RunMasterDataSyncAsync()
    {
        if (_isSyncing)
        {
            MessageBox.Show("A synchronization process is already running.", "Operation In Progress", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SetSyncingState(true, "Synchronizing Master Data (Product, Process, DeviceProcess, EmployeeGroup)...");
        try
        {
            await RunMasterDataSyncInternalAsync(true, true, true);
            _trayIcon?.ShowBalloonTip(3000, "CI Sync Hub", "Master Data synchronization finished!", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            LogMessage($"❌ Master Data Sync failed: {ex.Message}");
        }
        finally
        {
            SetSyncingState(false, "Ready. Master Data synchronization finished.");
        }
    }

    private async Task RunMasterDataSyncInternalAsync(bool syncMls, bool syncOptic, bool syncAis)
    {
        if (_masterDataService == null)
            _masterDataService = new MasterDataSyncService(_destConnStr, LogMessage);

        var sources = new List<SyncSourceConfig>();
        if (syncMls && !string.IsNullOrWhiteSpace(_sourceMLS))
        {
            sources.Add(new SyncSourceConfig
            {
                Key = "MLS",
                Name = "MLS Lighting",
                Division = "MLS",
                ConnectionString = _sourceMLS,
                ServerName = "ETCBTMA03\\DIGITMONT",
                DatabaseName = "digimon_lighting"
            });
        }
        if (syncOptic && !string.IsNullOrWhiteSpace(_sourceOptic))
        {
            sources.Add(new SyncSourceConfig
            {
                Key = "OPTIC",
                Name = "OPTIC / VISION",
                Division = "OPTIC",
                ConnectionString = _sourceOptic,
                ServerName = "ETCBTMA03\\DIGITMONT",
                DatabaseName = "digimon_vision"
            });
        }
        if (syncAis && !string.IsNullOrWhiteSpace(_sourceAIS))
        {
            sources.Add(new SyncSourceConfig
            {
                Key = "AIS",
                Name = "AIS Detection",
                Division = "AIS",
                ConnectionString = _sourceAIS,
                ServerName = "ETCBTMSQL01\\DIGITMONT",
                DatabaseName = "dbDigitmontDetection"
            });
        }

        int totalMaster = 0;
        foreach (var src in sources)
        {
            var res = await _masterDataService.SyncSourceAsync(src);
            if (res.Success)
            {
                totalMaster += res.RecordsUpserted;
            }
        }

        LogMessage($"[SUMMARY] Master Data Sync Complete: {totalMaster:N0} total master records synced across {sources.Count} division(s).");
    }

    public async Task VerifyIECycleTableAsync()
    {
        try
        {
            if (_ieCycleService == null)
                _ieCycleService = new IECycleTimeSyncService(_destConnStr, LogMessage);
            if (_machProcessService == null)
                _machProcessService = new MachinesProcessSyncService(_destConnStr, LogMessage);

            await _ieCycleService.EnsureDestinationTableExistsAsync();
            await _machProcessService.EnsureDestinationTableExistsAsync();
            MessageBox.Show("Tables [dbo].[CI_IECycleTime_Header] and [dbo].[CI_MachinesProcess] in destination database CI_LSS are verified and ready.", "Tables Verified", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            LogMessage($"❌ Table verification failed: {ex.Message}");
            MessageBox.Show($"Verification failed: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    public async Task VerifyYieldTableAsync()
    {
        if (_yieldService == null) return;
        try
        {
            await _yieldService.EnsureDestinationTableExistsAsync();
            MessageBox.Show("Table [dbo].[CI_Yield] and associated indexes are verified successfully.", "Verification", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Verification failed: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    public async Task RunProcessQuantitySyncAsync()
    {
        if (_isSyncing)
        {
            MessageBox.Show("A synchronization process is already running.", "Operation In Progress", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        DateTime? start = null;
        DateTime? end = null;

        if (rbTodayPQ.Checked)
        {
            start = DateTime.Today;
            end = DateTime.Today;
        }
        else if (rbYesterdayPQ.Checked)
        {
            start = DateTime.Today.AddDays(-1);
            end = DateTime.Today.AddDays(-1);
        }
        else if (rbLast7DaysPQ.Checked)
        {
            start = DateTime.Today.AddDays(-7);
            end = DateTime.Today;
        }
        else if (rbLast30DaysPQ.Checked)
        {
            start = DateTime.Today.AddDays(-30);
            end = DateTime.Today;
        }
        else if (rbAllTimePQ.Checked)
        {
            start = null;
            end = null;
        }
        else if (rbCustomPQ.Checked)
        {
            start = dtpFromPQ.Value.Date;
            end = dtpToPQ.Value.Date;
        }

        bool syncMls = chkMlsPQ.Checked;
        bool syncOptic = chkOpticPQ.Checked;
        bool syncAis = chkAisPQ.Checked;

        if (!syncMls && !syncOptic && !syncAis)
        {
            MessageBox.Show("Please select at least one source division (MLS, OPTIC, or AIS).", "No Source Selected", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SetSyncingState(true, "Synchronizing Process Quantity (Machine QtyIn)...");

        try
        {
            await RunProcessQuantitySyncInternalAsync(start, end, syncMls, syncOptic, syncAis);
            MessageBox.Show("Process Quantity (Machine QtyIn) synchronization completed successfully!", "Sync Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            LogMessage($"❌ Process Quantity synchronization failed: {ex.Message}");
            MessageBox.Show($"Synchronization error: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetSyncingState(false, "Ready. Process Quantity sync finished.");
        }
    }

    private async Task RunProcessQuantitySyncInternalAsync(DateTime? start, DateTime? end, bool syncMls, bool syncOptic, bool syncAis)
    {
        if (_processQtyService == null)
            _processQtyService = new ProcessQuantitySyncService(_destConnStr, LogMessage);

        await _processQtyService.EnsureDestinationTableExistsAsync();

        var sources = new List<SyncSourceConfig>();

        if (syncMls && !string.IsNullOrWhiteSpace(_sourceMLS))
        {
            sources.Add(new SyncSourceConfig
            {
                Key = "MLS",
                Name = "MLS Lighting",
                Division = "MLS",
                ConnectionString = _sourceMLS,
                ServerName = "ETCBTMA03\\DIGITMONT",
                DatabaseName = "digimon_lighting"
            });
        }

        if (syncOptic && !string.IsNullOrWhiteSpace(_sourceOptic))
        {
            sources.Add(new SyncSourceConfig
            {
                Key = "OPTIC",
                Name = "OPTIC / VISION",
                Division = "OPTIC",
                ConnectionString = _sourceOptic,
                ServerName = "ETCBTMA03\\DIGITMONT",
                DatabaseName = "digimon_vision"
            });
        }

        if (syncAis && !string.IsNullOrWhiteSpace(_sourceAIS))
        {
            sources.Add(new SyncSourceConfig
            {
                Key = "AIS",
                Name = "AIS Detection",
                Division = "AIS",
                ConnectionString = _sourceAIS,
                ServerName = "ETCBTMSQL01\\DIGITMONT",
                DatabaseName = "dbDigitmontDetection"
            });
        }

        int totalExtracted = 0;
        int totalUpserted = 0;

        foreach (var src in sources)
        {
            var res = await _processQtyService.SyncSourceAsync(src, start, end);
            if (res.Success)
            {
                totalExtracted += res.RecordsExtracted;
                totalUpserted += res.RecordsUpserted;
            }
        }

        LogMessage("------------------------------------------------------------");
        LogMessage($"[SUMMARY] Process Quantity (Machine QtyIn) Sync: {totalExtracted:N0} extracted, {totalUpserted:N0} upserted across all selected sources.");
        LogMessage("------------------------------------------------------------");
    }

    public async Task VerifyProcessQuantityTableAsync()
    {
        try
        {
            if (_processQtyService == null)
                _processQtyService = new ProcessQuantitySyncService(_destConnStr, LogMessage);

            await _processQtyService.EnsureDestinationTableExistsAsync();
            MessageBox.Show("Table [dbo].[ProcessQuantity] and associated indexes in destination database CI_LSS are verified and ready.", "Table Verified", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            LogMessage($"❌ ProcessQuantity table verification failed: {ex.Message}");
            MessageBox.Show($"Verification failed: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    public async Task RunLiveWipSyncAsync(bool silent = false)
    {
        if (_isSyncing)
        {
            if (!silent)
                MessageBox.Show("A synchronization process is already running.", "Operation In Progress", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool syncMls = _chkMlsWip?.Checked ?? true;
        bool syncOptic = _chkOpticWip?.Checked ?? true;
        bool syncAis = _chkAisWip?.Checked ?? true;

        if (!syncMls && !syncOptic && !syncAis)
        {
            if (!silent)
                MessageBox.Show("Please select at least one division source for Live WIP Sync.", "No Source Selected", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SetSyncingState(true, "Synchronizing Live Shopfloor WIP (TRIN / TROT / HOLD)...");
        try
        {
            await RunLiveWipSyncInternalAsync(syncMls, syncOptic, syncAis);
            _lastLiveWipRun = DateTime.Now;
            _nextLiveWipRun = DateTime.Now.AddMinutes(_liveWipIntervalMinutes);
            UpdateLiveWipScheduleLabel();
            if (!silent)
                _trayIcon?.ShowBalloonTip(2500, "CI Sync Hub", "Live WIP synchronization completed!", ToolTipIcon.Info);
        }
        finally
        {
            SetSyncingState(false, "Ready. Live WIP synchronization finished.");
        }
    }

    private async Task RunLiveWipSyncInternalAsync(bool syncMls, bool syncOptic, bool syncAis)
    {
        if (_liveWipService == null)
            _liveWipService = new LiveWipSyncService(_destConnStr, LogMessage);

        LogMessage("------------------------------------------------------------");
        LogMessage($"[START] Live Shopfloor WIP Sync (Replace Mode) at {DateTime.Now:yyyy-MM-dd HH:mm:ss}...");
        LogMessage("------------------------------------------------------------");

        await _liveWipService.EnsureDestinationTableExistsAsync();

        var sources = new List<SyncSourceConfig>();
        if (syncMls && !string.IsNullOrWhiteSpace(_sourceMLS))
        {
            sources.Add(new SyncSourceConfig
            {
                Key = "MLS",
                Name = "MLS Lighting",
                Division = "MLS",
                ConnectionString = _sourceMLS,
                ServerName = "ETCBTMA03\\DIGITMONT",
                DatabaseName = "digimon_lighting"
            });
        }
        if (syncOptic && !string.IsNullOrWhiteSpace(_sourceOptic))
        {
            sources.Add(new SyncSourceConfig
            {
                Key = "OPTIC",
                Name = "OPTIC / VISION",
                Division = "OPTIC",
                ConnectionString = _sourceOptic,
                ServerName = "ETCBTMA03\\DIGITMONT",
                DatabaseName = "digimon_vision"
            });
        }
        if (syncAis && !string.IsNullOrWhiteSpace(_sourceAIS))
        {
            sources.Add(new SyncSourceConfig
            {
                Key = "AIS",
                Name = "AIS Detection",
                Division = "AIS",
                ConnectionString = _sourceAIS,
                ServerName = "ETCBTMSQL01\\DIGITMONT",
                DatabaseName = "dbDigitmontDetection"
            });
        }

        int totalLots = 0;
        foreach (var src in sources)
        {
            var res = await _liveWipService.SyncSourceAsync(src);
            if (res.Success)
            {
                totalLots += res.RecordsUpserted;
            }
        }

        LogMessage("------------------------------------------------------------");
        LogMessage($"[SUMMARY] Live WIP Sync Complete: {totalLots:N0} active WIP lots synced & replaced in [dbo].[CI_LiveWIP].");
        LogMessage("------------------------------------------------------------");
    }

    public async Task VerifyLiveWipTableAsync()
    {
        try
        {
            if (_liveWipService == null)
                _liveWipService = new LiveWipSyncService(_destConnStr, LogMessage);

            await _liveWipService.EnsureDestinationTableExistsAsync();
            MessageBox.Show("Table [dbo].[CI_LiveWIP] and associated indexes in destination database CI_LSS are verified and ready.", "Table Verified", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            LogMessage($"❌ CI_LiveWIP table verification failed: {ex.Message}");
            MessageBox.Show($"Verification failed: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    public async Task RunWeeklyDemandSyncAsync()
    {
        if (_isSyncing)
        {
            MessageBox.Show("A synchronization process is already running.", "Operation In Progress", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SetSyncingState(true, "Synchronizing Weekly Demand (ZV28 Excel -> CI_WeeklyDemand)...");
        try
        {
            var res = await RunWeeklyDemandSyncInternalAsync();
            if (res.Success)
            {
                _trayIcon?.ShowBalloonTip(3000, "CI Sync Hub", $"Weekly Demand synced: {res.RecordsUpserted:N0} rows!", ToolTipIcon.Info);
                MessageBox.Show($"Weekly Demand (ZV28) synchronized successfully!\nUpserted {res.RecordsUpserted:N0} rows with DemandPerDay (/6), WipMin (30%), and WipMax (2x WipMin).", "Sync Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show($"Weekly Demand sync error: {res.ErrorMessage}", "Sync Failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            SetSyncingState(false, "Ready. Weekly Demand synchronization finished.");
        }
    }

    private async Task<SyncResult> RunWeeklyDemandSyncInternalAsync()
    {
        if (_demandService == null)
            _demandService = new DemandSyncService(_destConnStr, LogMessage);

        string? targetFile = !string.IsNullOrWhiteSpace(_selectedZv28File) && File.Exists(_selectedZv28File)
            ? _selectedZv28File
            : DemandSyncService.FindLatestZv28File(_zv28FolderPath);

        if (string.IsNullOrWhiteSpace(targetFile))
        {
            return await _demandService.SyncFromFolderAsync(_zv28FolderPath);
        }

        return await _demandService.SyncFileAsync(targetFile);
    }

    public async Task VerifyWeeklyDemandTableAsync()
    {
        try
        {
            if (_demandService == null)
                _demandService = new DemandSyncService(_destConnStr, LogMessage);

            await _demandService.EnsureDestinationTableExistsAsync();
            MessageBox.Show("Table [dbo].[CI_WeeklyDemand] and indexes in CI_LSS are verified and ready.", "Table Verified", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            LogMessage($"❌ CI_WeeklyDemand verification failed: {ex.Message}");
            MessageBox.Show($"Verification failed: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RefreshZv28DetectedFileLabel()
    {
        if (_lblZv28DetectedFile == null) return;
        if (!string.IsNullOrWhiteSpace(_selectedZv28File) && File.Exists(_selectedZv28File))
        {
            _lblZv28DetectedFile.Text = $"Selected file: {Path.GetFileName(_selectedZv28File)} (Manual Pick)";
            _lblZv28DetectedFile.ForeColor = Color.FromArgb(22, 163, 74);
            return;
        }

        string? latest = DemandSyncService.FindLatestZv28File(_zv28FolderPath);
        if (!string.IsNullOrWhiteSpace(latest))
        {
            var snap = DemandSyncService.TryParseSnapshotDate(Path.GetFileName(latest));
            string snapTxt = snap.HasValue ? $" | Snapshot: {snap.Value:dd MMM yyyy}" : "";
            _lblZv28DetectedFile.Text = $"Auto-detected latest file: {Path.GetFileName(latest)}{snapTxt}";
            _lblZv28DetectedFile.ForeColor = Color.FromArgb(22, 163, 74);
        }
        else
        {
            _lblZv28DetectedFile.Text = "No ZV28*.xlsx file found in current folder (use Browse Folder or Pick .xlsx File).";
            _lblZv28DetectedFile.ForeColor = Color.FromArgb(180, 83, 9);
        }
    }

    public async Task RunDiagnosticsAsync()
    {
        if (_diagService == null) return;

        SetSyncingState(true, "Running Database Endpoint Diagnostics...");
        try
        {
            LogMessage("============================================================");
            LogMessage("[DIAGNOSTIC TEST] Testing connectivity to all 5 database endpoints...");
            LogMessage("============================================================");

            bool dest = await _diagService.TestConnectionAsync(_destConnStr, "Destination (CI_LSS)");
            bool mls = await _diagService.TestConnectionAsync(_sourceMLS, "Source MLS (digimon_lighting)");
            bool optic = await _diagService.TestConnectionAsync(_sourceOptic, "Source OPTIC (digimon_vision)");
            bool ais = await _diagService.TestConnectionAsync(_sourceAIS, "Source AIS (dbDigitmontDetection)");
            bool hr = await _diagService.TestConnectionAsync(_sourceBTMTime, "Source HR (BTMTime)");

            LogMessage("------------------------------------------------------------");
            LogMessage($"Connectivity Diagnostic Results: Destination={dest}, MLS={mls}, OPTIC={optic}, AIS={ais}, HR={hr}");
            LogMessage("============================================================");
        }
        finally
        {
            SetSyncingState(false, "Ready. Diagnostics complete.");
        }
    }

    private void SetSyncingState(bool syncing, string statusText)
    {
        _isSyncing = syncing;
        statusLabel.Text = statusText;

        btnSyncAll.Enabled = !syncing;
        btnDashSyncYield.Enabled = !syncing;
        btnDashSyncEmployee.Enabled = !syncing;
        btnDashSyncIECycle.Enabled = !syncing;
        btnDashSyncProcessQty.Enabled = !syncing;
        btnSyncYield.Enabled = !syncing;
        btnSyncEmployee.Enabled = !syncing;
        btnSyncIECycle.Enabled = !syncing;
        btnSyncProcessQty.Enabled = !syncing;
        btnTestConnections.Enabled = !syncing;
        btnVerifyYieldTable.Enabled = !syncing;
        btnVerifyIECycleTable.Enabled = !syncing;
        btnVerifyProcessQtyTable.Enabled = !syncing;
        if (_btnSyncLiveWip != null) _btnSyncLiveWip.Enabled = !syncing;
        if (_btnVerifyLiveWipTable != null) _btnVerifyLiveWipTable.Enabled = !syncing;
        if (_btnSyncWeeklyDemand != null) _btnSyncWeeklyDemand.Enabled = !syncing;
        if (_btnVerifyWeeklyDemandTable != null) _btnVerifyWeeklyDemandTable.Enabled = !syncing;

        this.Cursor = syncing ? Cursors.WaitCursor : Cursors.Default;
    }

    private void LogMessage(string message)
    {
        if (txtLog.IsDisposed) return;

        string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        string formatted = $"[{timestamp}] {message}";

        if (txtLog.InvokeRequired)
        {
            try
            {
                txtLog.BeginInvoke(new Action(() => AppendLog(formatted)));
            }
            catch { }
        }
        else
        {
            AppendLog(formatted);
        }
    }

    private void AppendLog(string line)
    {
        txtLog.AppendText(line + Environment.NewLine);
        txtLog.SelectionStart = txtLog.Text.Length;
        txtLog.ScrollToCaret();
    }

    private void SaveLogToFile()
    {
        using var sfd = new SaveFileDialog
        {
            Filter = "Text Files (*.log;*.txt)|*.log;*.txt|All Files (*.*)|*.*",
            FileName = $"CISyncHub_Log_{DateTime.Now:yyyyMMdd_HHmmss}.log"
        };
        if (sfd.ShowDialog() == DialogResult.OK)
        {
            File.WriteAllText(sfd.FileName, txtLog.Text);
            MessageBox.Show("Log successfully saved.", "Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void RestoreFromTray()
    {
        this.Show();
        this.WindowState = FormWindowState.Normal;
        this.BringToFront();
        this.Activate();
    }

    private void ForceExit()
    {
        _scheduleTimer?.Stop();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        Application.Exit();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {

            var res = MessageBox.Show(
                "Do you want to minimize CI Sync Hub to the system tray to keep scheduled tasks running?\n\n• Yes: Minimize to background tray\n• No: Exit application completely\n• Cancel: Return to app",
                "CI Sync Hub",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question);

            if (res == DialogResult.Yes)
            {
                e.Cancel = true;
                this.Hide();
                _trayIcon?.ShowBalloonTip(2000, "CI Sync Hub", "Application is minimized to tray.", ToolTipIcon.Info);
                return;
            }
            else if (res == DialogResult.Cancel)
            {
                e.Cancel = true;
                return;
            }
        }

        _scheduleTimer?.Stop();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        base.OnFormClosing(e);
    }
}
