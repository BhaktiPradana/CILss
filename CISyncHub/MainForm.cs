using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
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

    private bool _liveWipAutoEnabled = true;
    private int _liveWipIntervalMinutes = 60;
    private DateTime _nextLiveWipRun = DateTime.Now.AddHours(1);
    private DateTime? _lastLiveWipRun = null;

    private string _zv28FolderPath = @"C:\Users\Bhakti.Roesyadi\OneDrive - Excelitas Technologies Corp\Personal\5. Project\Capacity Planning\ZV28";
    private string? _selectedZv28File;

    private string _savingsRootFolder = @"C:\Users\Bhakti.Roesyadi\Excelitas Technologies Corp\AM - Master AMCI Project Saving Tracker\FY26";
    private string _savingsSharePointUrl = "https://excelitas.sharepoint.com/:x:/r/sites/AM/Master%20AMCI%20Project%20Saving%20Tracker/FY26/12%20-%20December/2026%20Master%20AMCI%20Project%20Savings%20Tracker%20December_Batam.xlsx";
    private string? _selectedSavingsFile;
    private List<string> _discoveredSavingsFiles = new();

    private NotifyIcon? _trayIcon;
    private ContextMenuStrip? _trayMenu;
    private bool _isSyncing = false;
    private bool _loadingSettings = false;

    private YieldSyncService? _yieldService;
    private EmployeeSyncService? _empService;
    private MasterDataSyncService? _masterDataService;
    private IECycleTimeSyncService? _ieCycleService;
    private MachinesProcessSyncService? _machProcessService;
    private ProcessQuantitySyncService? _processQtyService;
    private LiveWipSyncService? _liveWipService;
    private DemandSyncService? _demandService;
    private SavingsTrackerSyncService? _savingsService;
    private QualityMonthlySyncService? _qualityService;
    private ConnectionDiagnosticService? _diagService;

    public MainForm()
    {
        InitializeComponent();
        InitializeTrayAndTimer();
        LoadSettings();
        WireEvents();
        Shown += async (s, e) => await InitializeStartupScansAsync();
    }

    // Run filesystem/OneDrive scans asynchronously after window is shown so UI never freezes
    private async Task InitializeStartupScansAsync()
    {
        await RefreshZv28DetectedFileLabelAsync();

        bool rootExists = await Task.Run(() => Directory.Exists(_savingsRootFolder));
        if (!rootExists)
        {
            string? detected = await Task.Run(SavingsTrackerSyncService.AutoDetectOneDriveSavingsFolder);
            if (!string.IsNullOrWhiteSpace(detected))
            {
                _savingsRootFolder = detected;
                txtSavingsRootFolder.Text = detected;
            }
        }
        await RefreshSavingsFilesListAsync();
    }

    private void InitializeTrayAndTimer()
    {
        _trayMenu = new ContextMenuStrip();
        _trayMenu.Items.Add("Open CI Sync Hub", null, (s, e) => RestoreFromTray());
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add("▶ Run Full Sync (All 8 Modules)", null, async (s, e) => await RunSyncAllAsync());
        _trayMenu.Items.Add("Sync Employees (BTMTime)", null, async (s, e) => await RunEmployeeSyncAsync());
        _trayMenu.Items.Add("Sync Master Data", null, async (s, e) => await RunMasterDataSyncAsync());
        _trayMenu.Items.Add("Sync Daily Yield + Monthly Yield/Rework/Reclaim", null, async (s, e) => await RunYieldSyncAsync());
        _trayMenu.Items.Add("Rebuild Yield/Rework/Reclaim (Jan 2026 → Now)", null, async (s, e) => await RunQualityBackfillAsync());
        _trayMenu.Items.Add("Sync IE Cycle & Machines", null, async (s, e) => await RunIECycleSyncAsync());
        _trayMenu.Items.Add("Sync Process Qty (QtyIn)", null, async (s, e) => await RunProcessQuantitySyncAsync());
        _trayMenu.Items.Add("Sync Live WIP (Hourly)", null, async (s, e) => await RunLiveWipSyncAsync());
        _trayMenu.Items.Add("Sync Weekly Demand (ZV28)", null, async (s, e) => await RunWeeklyDemandSyncAsync());
        _trayMenu.Items.Add("Sync AMCI Savings Tracker", null, async (s, e) => await RunSavingsTrackerSyncAsync(fromUrl: false));
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add("Exit", null, (s, e) => ForceExit());

        _trayIcon = new NotifyIcon(components!)
        {
            Icon = SystemIcons.Application,
            Text = "CI Sync Hub (Excelitas Batam)",
            ContextMenuStrip = _trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (s, e) => RestoreFromTray();

        _scheduleTimer = new System.Windows.Forms.Timer(components!) { Interval = 30000 };
        _scheduleTimer.Tick += OnScheduleTimerTick;
        _scheduleTimer.Start();
    }

    private string ResolveConfigPath()
    {
        string basePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "appsettings.json");
        if (File.Exists(basePath)) return basePath;
        return Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json");
    }

    private void LoadSettings()
    {
        _loadingSettings = true;
        try
        {
            string configPath = ResolveConfigPath();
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
                    if (sync.TryGetProperty("SavingsTrackerRootFolder", out var pSav) && !string.IsNullOrWhiteSpace(pSav.GetString()))
                        _savingsRootFolder = pSav.GetString()!;
                    if (sync.TryGetProperty("SavingsTrackerSharePointUrl", out var pUrl) && !string.IsNullOrWhiteSpace(pUrl.GetString()))
                        _savingsSharePointUrl = pUrl.GetString()!;
                }

                LogMessage("Configuration loaded from appsettings.json.");
            }
            else
            {
                LogMessage("⚠️ appsettings.json not found — using default endpoints.");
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
            _savingsService = new SavingsTrackerSyncService(_destConnStr, LogMessage);
            _qualityService = new QualityMonthlySyncService(_destConnStr, LogMessage);
            _diagService = new ConnectionDiagnosticService(LogMessage);

            txtZv28Folder.Text = _zv28FolderPath;
            txtSavingsRootFolder.Text = _savingsRootFolder;
            txtSavingsSharePointUrl.Text = _savingsSharePointUrl;

            nudHour.Value = Math.Clamp(_scheduleHour, 0, 23);
            nudMinute.Value = Math.Clamp(_scheduleMinute, 0, 59);
            chkScheduleEnabled.Checked = _scheduleEnabled;
            chkAutoScheduleDash.Checked = _scheduleEnabled;
            chkLiveWipAuto.Checked = _liveWipAutoEnabled;
            chkAutoWipDash.Checked = _liveWipAutoEnabled;
            UpdateScheduleSummaryLabels();

            dtpFrom.Value = DateTime.Today.AddDays(-7);
            dtpTo.Value = DateTime.Today;
            dtpFromPQ.Value = DateTime.Today.AddDays(-7);
            dtpToPQ.Value = DateTime.Today;
        }
        catch (Exception ex)
        {
            LogMessage($"❌ Error loading settings: {ex.Message}");
        }
        finally
        {
            _loadingSettings = false;
        }
    }

    private void SaveSettingsToDisk(bool showConfirmation = true)
    {
        try
        {
            _scheduleEnabled = chkScheduleEnabled.Checked;
            _scheduleHour = (int)nudHour.Value;
            _scheduleMinute = (int)nudMinute.Value;
            _zv28FolderPath = txtZv28Folder.Text.Trim();
            _savingsRootFolder = txtSavingsRootFolder.Text.Trim();
            _savingsSharePointUrl = txtSavingsSharePointUrl.Text.Trim();

            string configPath = ResolveConfigPath();
            JsonObject rootObj = File.Exists(configPath)
                ? (JsonNode.Parse(File.ReadAllText(configPath))?.AsObject() ?? new JsonObject())
                : new JsonObject();

            var syncObj = rootObj["SyncSettings"]?.AsObject() ?? new JsonObject();
            syncObj["EnableDailySchedule"] = _scheduleEnabled;
            syncObj["DailyScheduleHour"] = _scheduleHour;
            syncObj["DailyScheduleMinute"] = _scheduleMinute;
            syncObj["Zv28FolderPath"] = _zv28FolderPath;
            syncObj["SavingsTrackerRootFolder"] = _savingsRootFolder;
            syncObj["SavingsTrackerSharePointUrl"] = _savingsSharePointUrl;
            rootObj["SyncSettings"] = syncObj;

            var opts = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(configPath, rootObj.ToJsonString(opts));
            LogMessage($"💾 Settings saved to {Path.GetFileName(configPath)}.");

            if (showConfirmation)
                MessageBox.Show("Settings & folder/URL paths saved to appsettings.json.", "Settings Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            LogMessage($"❌ Failed saving settings: {ex.Message}");
            if (showConfirmation)
                MessageBox.Show($"Could not save settings: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void WireEvents()
    {
        // Header & Control Center
        btnHeaderSyncAll.Click += async (s, e) => await RunSyncAllAsync();
        btnHeaderTestConn.Click += async (s, e) => await RunDiagnosticsAsync();

        btnDashSyncEmployee.Click += async (s, e) => await RunEmployeeSyncAsync();
        btnDashSyncMaster.Click += async (s, e) => await RunMasterDataSyncAsync();
        btnDashSyncYield.Click += async (s, e) => await RunYieldSyncAsync();
        btnDashSyncIECycle.Click += async (s, e) => await RunIECycleSyncAsync();
        btnDashSyncProcessQty.Click += async (s, e) => await RunProcessQuantitySyncAsync();
        btnDashSyncLiveWip.Click += async (s, e) => await RunLiveWipSyncAsync();
        btnDashSyncDemand.Click += async (s, e) => await RunWeeklyDemandSyncAsync();
        btnDashSyncSavings.Click += async (s, e) => await RunSavingsTrackerSyncAsync(fromUrl: false);

        chkAutoScheduleDash.CheckedChanged += (s, e) =>
        {
            if (_loadingSettings) return;
            _scheduleEnabled = chkAutoScheduleDash.Checked;
            chkScheduleEnabled.Checked = _scheduleEnabled;
            UpdateScheduleSummaryLabels();
        };

        chkAutoWipDash.CheckedChanged += (s, e) =>
        {
            if (_loadingSettings) return;
            _liveWipAutoEnabled = chkAutoWipDash.Checked;
            chkLiveWipAuto.Checked = _liveWipAutoEnabled;
            UpdateScheduleSummaryLabels();
        };

        // Yield Tab
        btnSyncYield.Click += async (s, e) => await RunYieldSyncAsync();
        btnRebuildQuality.Click += async (s, e) => await RunQualityBackfillAsync();
        btnVerifyYieldTable.Click += async (s, e) => await VerifyTableAsync(() => _yieldService!.EnsureDestinationTableExistsAsync(), "CI_Yield");
        rbToday.CheckedChanged += (s, e) => OnDatePresetChanged();
        rbYesterday.CheckedChanged += (s, e) => OnDatePresetChanged();
        rbLast7Days.CheckedChanged += (s, e) => OnDatePresetChanged();
        rbLast30Days.CheckedChanged += (s, e) => OnDatePresetChanged();
        rbAllTime.CheckedChanged += (s, e) => OnDatePresetChanged();
        rbCustom.CheckedChanged += (s, e) => OnDatePresetChanged();

        // Employee Tab
        btnSyncEmployee.Click += async (s, e) => await RunEmployeeSyncAsync();
        btnVerifyEmpTable.Click += async (s, e) => await VerifyTableAsync(() => _empService!.EnsureDestinationTableExistsAsync(), "CI_Employee");

        // IE Cycle & Master Tab
        btnSyncMasterOnly.Click += async (s, e) => await RunMasterDataSyncAsync();
        btnSyncIECycle.Click += async (s, e) => await RunIECycleSyncAsync();
        btnVerifyIECycleTable.Click += async (s, e) => await VerifyTableAsync(async () =>
        {
            await _ieCycleService!.EnsureDestinationTableExistsAsync();
            await _machProcessService!.EnsureDestinationTableExistsAsync();
        }, "CI_IECycleTime_Header & CI_MachinesProcess");

        // Process Qty Tab
        btnSyncProcessQty.Click += async (s, e) => await RunProcessQuantitySyncAsync();
        btnVerifyProcessQtyTable.Click += async (s, e) => await VerifyTableAsync(() => _processQtyService!.EnsureDestinationTableExistsAsync(), "ProcessQuantity");
        rbTodayPQ.CheckedChanged += (s, e) => OnDatePresetPQChanged();
        rbYesterdayPQ.CheckedChanged += (s, e) => OnDatePresetPQChanged();
        rbLast7DaysPQ.CheckedChanged += (s, e) => OnDatePresetPQChanged();
        rbLast30DaysPQ.CheckedChanged += (s, e) => OnDatePresetPQChanged();
        rbAllTimePQ.CheckedChanged += (s, e) => OnDatePresetPQChanged();
        rbCustomPQ.CheckedChanged += (s, e) => OnDatePresetPQChanged();

        // Live WIP Tab
        btnSyncLiveWip.Click += async (s, e) => await RunLiveWipSyncAsync();
        btnVerifyLiveWipTable.Click += async (s, e) => await VerifyTableAsync(() => _liveWipService!.EnsureDestinationTableExistsAsync(), "CI_LiveWIP");
        chkLiveWipAuto.CheckedChanged += (s, e) =>
        {
            if (_loadingSettings) return;
            _liveWipAutoEnabled = chkLiveWipAuto.Checked;
            chkAutoWipDash.Checked = _liveWipAutoEnabled;
            if (_liveWipAutoEnabled) _nextLiveWipRun = DateTime.Now.AddMinutes(_liveWipIntervalMinutes);
            UpdateScheduleSummaryLabels();
        };
        nudLiveWipInterval.ValueChanged += (s, e) =>
        {
            _liveWipIntervalMinutes = (int)nudLiveWipInterval.Value;
            _nextLiveWipRun = DateTime.Now.AddMinutes(_liveWipIntervalMinutes);
            UpdateScheduleSummaryLabels();
        };

        // Weekly Demand Tab
        btnBrowseZv28Folder.Click += async (s, e) =>
        {
            try
            {
                string initial = await SafeInitialDirAsync(_zv28FolderPath);
                using var fbd = new FolderBrowserDialog
                {
                    Description = "Select ZV28 Weekly Demand Folder",
                    UseDescriptionForTitle = true,
                    InitialDirectory = initial
                };
                if (fbd.ShowDialog(this) == DialogResult.OK)
                {
                    _zv28FolderPath = fbd.SelectedPath;
                    _selectedZv28File = null;
                    txtZv28Folder.Text = _zv28FolderPath;
                    await RefreshZv28DetectedFileLabelAsync();
                }
            }
            catch (Exception ex) { LogMessage($"❌ Browse ZV28 folder failed: {ex.Message}"); }
        };
        btnBrowseZv28File.Click += async (s, e) =>
        {
            try
            {
                string initial = await SafeInitialDirAsync(_zv28FolderPath);
                using var ofd = new OpenFileDialog
                {
                    Title = "Select ZV28 Excel File",
                    Filter = "Excel Files (*.xlsx)|*.xlsx",
                    InitialDirectory = initial
                };
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    _selectedZv28File = ofd.FileName;
                    _zv28FolderPath = Path.GetDirectoryName(ofd.FileName) ?? _zv28FolderPath;
                    txtZv28Folder.Text = _zv28FolderPath;
                    await RefreshZv28DetectedFileLabelAsync();
                }
            }
            catch (Exception ex) { LogMessage($"❌ Browse ZV28 file failed: {ex.Message}"); }
        };
        txtZv28Folder.Leave += async (s, e) => { _zv28FolderPath = txtZv28Folder.Text.Trim(); await RefreshZv28DetectedFileLabelAsync(); };
        btnSyncWeeklyDemand.Click += async (s, e) => await RunWeeklyDemandSyncAsync();
        btnVerifyWeeklyDemandTable.Click += async (s, e) => await VerifyTableAsync(() => _demandService!.EnsureDestinationTableExistsAsync(), "CI_WeeklyDemand");

        // AMCI Savings Tracker Tab
        btnBrowseSavingsFolder.Click += async (s, e) =>
        {
            try
            {
                string initial = await SafeInitialDirAsync(_savingsRootFolder);
                using var fbd = new FolderBrowserDialog
                {
                    Description = "Select Root Folder containing monthly subfolders (e.g. FY26 / 01 - January .. 12 - December)",
                    UseDescriptionForTitle = true,
                    InitialDirectory = initial
                };
                if (fbd.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(fbd.SelectedPath))
                {
                    _savingsRootFolder = fbd.SelectedPath;
                    _selectedSavingsFile = null;
                    txtSavingsRootFolder.Text = _savingsRootFolder;
                    await RefreshSavingsFilesListAsync();
                }
            }
            catch (Exception ex)
            {
                LogMessage($"❌ Browse Root failed: {ex.Message}");
                MessageBox.Show($"Could not open folder browser: {ex.Message}", "Browse Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        btnAutoDetectSavings.Click += async (s, e) =>
        {
            try
            {
                lblSavingsDetectedInfo.Text = "Scanning OneDrive folders...";
                lblSavingsDetectedInfo.ForeColor = Color.FromArgb(37, 99, 235);
                string? found = await Task.Run(SavingsTrackerSyncService.AutoDetectOneDriveSavingsFolder);
                if (!string.IsNullOrWhiteSpace(found))
                {
                    _savingsRootFolder = found;
                    _selectedSavingsFile = null;
                    txtSavingsRootFolder.Text = found;
                    await RefreshSavingsFilesListAsync();
                    LogMessage($"✅ Auto-detected OneDrive AMCI folder: {found}");
                }
                else
                {
                    lblSavingsDetectedInfo.Text = "No synced OneDrive AMCI folder found. Use 'Browse Root...' or 'Pick Any .xlsx...'.";
                    lblSavingsDetectedInfo.ForeColor = Color.FromArgb(180, 83, 9);
                    MessageBox.Show("Could not find a synced OneDrive AMCI folder automatically. Use 'Browse Root...' or 'Pick Any .xlsx...'.", "Auto-Detect", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex) { LogMessage($"❌ Auto-Detect failed: {ex.Message}"); }
        };
        btnScanSavingsFiles.Click += async (s, e) =>
        {
            _savingsRootFolder = txtSavingsRootFolder.Text.Trim();
            _selectedSavingsFile = null;
            bool exists = await Task.Run(() => Directory.Exists(_savingsRootFolder));
            if (!exists)
            {
                MessageBox.Show($"Folder does not exist:\n{_savingsRootFolder}", "Folder Not Found", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            await RefreshSavingsFilesListAsync();
        };
        btnPickSavingsFile.Click += async (s, e) =>
        {
            try
            {
                string initial = await SafeInitialDirAsync(_savingsRootFolder);
                using var ofd = new OpenFileDialog
                {
                    Title = "Select Monthly AMCI Project Savings Tracker (.xlsx)",
                    Filter = "Excel Workbook (*.xlsx)|*.xlsx",
                    InitialDirectory = initial
                };
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    _selectedSavingsFile = ofd.FileName;
                    _discoveredSavingsFiles = new List<string> { _selectedSavingsFile };
                    cboSavingsMonthlyFiles.Items.Clear();
                    cboSavingsMonthlyFiles.Items.Add($"[Manual] {Path.GetFileName(_selectedSavingsFile)}");
                    cboSavingsMonthlyFiles.SelectedIndex = 0;
                    lblSavingsDetectedInfo.Text = $"Manual file selected: {Path.GetFileName(_selectedSavingsFile)}";
                    lblSavingsDetectedInfo.ForeColor = Color.FromArgb(37, 99, 235);
                    UpdateCardStatus(lblCardSavingsStatus, $"File: {Path.GetFileName(_selectedSavingsFile)}", Color.FromArgb(37, 99, 235));
                }
            }
            catch (Exception ex) { LogMessage($"❌ Pick file failed: {ex.Message}"); }
        };
        cboSavingsMonthlyFiles.SelectedIndexChanged += (s, e) =>
        {
            if (cboSavingsMonthlyFiles.SelectedIndex >= 0 && cboSavingsMonthlyFiles.SelectedIndex < _discoveredSavingsFiles.Count)
            {
                _selectedSavingsFile = _discoveredSavingsFiles[cboSavingsMonthlyFiles.SelectedIndex];
                lblSavingsDetectedInfo.Text = $"Selected: {Path.GetFileName(_selectedSavingsFile)} ({Directory.GetParent(_selectedSavingsFile)?.Name})";
                lblSavingsDetectedInfo.ForeColor = Color.FromArgb(5, 150, 105);
            }
        };
        btnSyncSavingsExcel.Click += async (s, e) => await RunSavingsTrackerSyncAsync(fromUrl: false);
        btnSyncSavingsUrl.Click += async (s, e) => await RunSavingsTrackerSyncAsync(fromUrl: true);
        btnSaveSavingsConfig.Click += (s, e) => SaveSettingsToDisk(showConfirmation: true);
        btnVerifySavingsTables.Click += async (s, e) => await VerifyTableAsync(() => _savingsService!.EnsureDestinationTableExistsAsync(), "CI_SavingsProject, CI_SavingsMonthly & CI_SavingsProductLineMap");

        // Connections & Schedule Tab
        btnTestConnections.Click += async (s, e) => await RunDiagnosticsAsync();
        btnSaveSettings.Click += (s, e) => SaveSettingsToDisk(showConfirmation: true);
        chkScheduleEnabled.CheckedChanged += (s, e) =>
        {
            if (_loadingSettings) return;
            _scheduleEnabled = chkScheduleEnabled.Checked;
            chkAutoScheduleDash.Checked = _scheduleEnabled;
            UpdateScheduleSummaryLabels();
        };
        nudHour.ValueChanged += (s, e) => { _scheduleHour = (int)nudHour.Value; UpdateScheduleSummaryLabels(); };
        nudMinute.ValueChanged += (s, e) => { _scheduleMinute = (int)nudMinute.Value; UpdateScheduleSummaryLabels(); };

        // Log Panel
        btnClearLog.Click += (s, e) => txtLog.Clear();
        btnCopyLog.Click += (s, e) =>
        {
            if (!string.IsNullOrEmpty(txtLog.Text))
            {
                Clipboard.SetText(txtLog.Text);
                statusLabel.Text = "Execution log copied to clipboard.";
            }
        };
        btnSaveLog.Click += (s, e) => SaveLogToFile();
    }

    private void OnDatePresetChanged()
    {
        bool custom = rbCustom.Checked;
        dtpFrom.Enabled = custom;
        dtpTo.Enabled = custom;
    }

    private void OnDatePresetPQChanged()
    {
        bool custom = rbCustomPQ.Checked;
        dtpFromPQ.Enabled = custom;
        dtpToPQ.Enabled = custom;
    }

    private void UpdateScheduleSummaryLabels()
    {
        string dailyTxt = _scheduleEnabled ? $"Daily {_scheduleHour:D2}:{_scheduleMinute:D2}" : "Daily OFF";
        string wipTxt = _liveWipAutoEnabled ? $"WIP every {_liveWipIntervalMinutes}m (next {_nextLiveWipRun:HH:mm})" : "WIP Auto OFF";
        lblDashScheduleSummary.Text = $"{dailyTxt}  |  {wipTxt}";
        lblLiveWipStatus.Text = _liveWipAutoEnabled
            ? $"Next auto-run: {_nextLiveWipRun:HH:mm:ss} ({(_lastLiveWipRun.HasValue ? $"Last: {_lastLiveWipRun:HH:mm}" : "Pending")})"
            : "Hourly Live WIP auto-sync is paused.";
        lblLiveWipStatus.ForeColor = _liveWipAutoEnabled ? Color.FromArgb(13, 148, 136) : Color.FromArgb(100, 116, 139);
    }

    private async void OnScheduleTimerTick(object? sender, EventArgs e)
    {
        try
        {
            if (_isSyncing) return;
            var now = DateTime.Now;

            if (_scheduleEnabled && now.Hour == _scheduleHour && now.Minute == _scheduleMinute)
            {
                if (!_lastScheduledRunDate.HasValue || _lastScheduledRunDate.Value.Date != now.Date)
                {
                    _lastScheduledRunDate = now;
                    LogMessage($"⏰ Daily schedule fired at {now:yyyy-MM-dd HH:mm:ss}.");
                    _trayIcon?.ShowBalloonTip(3000, "CI Sync Hub", "Daily full sync started...", ToolTipIcon.Info);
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
        catch (Exception ex)
        {
            LogMessage($"❌ Scheduler error: {ex.Message}");
        }
    }

    private List<SyncSourceConfig> BuildSources(bool mls, bool optic, bool ais)
    {
        var list = new List<SyncSourceConfig>();
        if (mls && !string.IsNullOrWhiteSpace(_sourceMLS))
            list.Add(new SyncSourceConfig { Key = "MLS", Name = "MLS Lighting", Division = "MLS", ConnectionString = _sourceMLS, ServerName = @"ETCBTMA03\DIGITMONT", DatabaseName = "digimon_lighting" });
        if (optic && !string.IsNullOrWhiteSpace(_sourceOptic))
            list.Add(new SyncSourceConfig { Key = "OPTIC", Name = "OPTIC / VISION", Division = "OPTIC", ConnectionString = _sourceOptic, ServerName = @"ETCBTMA03\DIGITMONT", DatabaseName = "digimon_vision" });
        if (ais && !string.IsNullOrWhiteSpace(_sourceAIS))
            list.Add(new SyncSourceConfig { Key = "AIS", Name = "AIS Detection", Division = "AIS", ConnectionString = _sourceAIS, ServerName = @"ETCBTMSQL01\DIGITMONT", DatabaseName = "dbDigitmontDetection" });
        return list;
    }

    // Full master sync pipeline — runs all 8 modules with per-step error isolation
    public async Task RunSyncAllAsync()
    {
        if (_isSyncing)
        {
            MessageBox.Show("A synchronization process is already running.", "Operation In Progress", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SetSyncingState(true, "Running Full Sync (All Modules)...");
        int okSteps = 0;
        const int totalSteps = 8;

        async Task RunStep(int idx, string label, Func<Task> action)
        {
            UpdateGlobalStatus($"Step {idx}/{totalSteps}: {label}...");
            try
            {
                await action();
                okSteps++;
            }
            catch (Exception ex)
            {
                LogMessage($"❌ Step {idx} ({label}) failed: {ex.Message}");
            }
        }

        try
        {
            LogMessage("============================================================");
            LogMessage($"[START FULL SYNC — ALL {totalSteps} MODULES] {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            LogMessage("============================================================");

            await RunStep(1, "Active Employees (BTMTime)", RunEmployeeSyncInternalAsync);
            await RunStep(2, "Master Data (Product/Process/Device)", () => RunMasterDataSyncInternalAsync(true, true, true));
            await RunStep(3, "Daily Yield + Monthly Yield/Rework/Reclaim", () => RunYieldSyncInternalAsync(DateTime.Today.AddDays(-7), DateTime.Today, true, true, true));
            await RunStep(4, "IE Cycle Time & Machine Matrix", () => RunIECycleSyncInternalAsync(true, true, true));
            await RunStep(5, "Process Quantity (Last 7 Days)", () => RunProcessQuantitySyncInternalAsync(DateTime.Today.AddDays(-7), DateTime.Today, true, true, true));
            await RunStep(6, "Live Shopfloor WIP & Alerts", async () =>
            {
                await RunLiveWipSyncInternalAsync(true, true, true);
                _lastLiveWipRun = DateTime.Now;
                _nextLiveWipRun = DateTime.Now.AddMinutes(_liveWipIntervalMinutes);
                UpdateScheduleSummaryLabels();
            });
            await RunStep(7, "Weekly Demand (ZV28)", async () =>
            {
                string? zvFile = await Task.Run(() =>
                    (!string.IsNullOrWhiteSpace(_selectedZv28File) && File.Exists(_selectedZv28File))
                        ? _selectedZv28File
                        : DemandSyncService.FindLatestZv28File(_zv28FolderPath));
                if (!string.IsNullOrWhiteSpace(zvFile))
                    await RunWeeklyDemandSyncInternalAsync();
                else
                    LogMessage("ℹ️ Step 7 skipped: ZV28 file not found in configured folder.");
            });
            await RunStep(8, "AMCI Savings Tracker", async () =>
            {
                string? savFile = await ResolveTargetSavingsFileAsync();
                if (!string.IsNullOrWhiteSpace(savFile))
                    await RunSavingsTrackerSyncInternalAsync(fromUrl: false);
                else if (!string.IsNullOrWhiteSpace(txtSavingsSharePointUrl.Text))
                    await RunSavingsTrackerSyncInternalAsync(fromUrl: true);
                else
                    LogMessage("ℹ️ Step 8 skipped: Savings Tracker folder/URL not configured.");
            });

            LogMessage("============================================================");
            LogMessage($"🎉 [FULL SYNC COMPLETE] {okSteps}/{totalSteps} modules finished at {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            LogMessage("============================================================");
            _trayIcon?.ShowBalloonTip(3000, "CI Sync Hub", $"Full Sync completed ({okSteps}/{totalSteps} modules)!", ToolTipIcon.Info);
        }
        finally
        {
            SetSyncingState(false, $"Ready. Full sync finished ({okSteps}/{totalSteps} modules).");
        }
    }

    public async Task RunEmployeeSyncAsync()
    {
        if (!TryAcquireSyncLock("Synchronizing Active Employees (BTMTime)...")) return;
        try { await RunEmployeeSyncInternalAsync(); }
        finally { SetSyncingState(false, "Ready. Employee sync finished."); }
    }

    private async Task RunEmployeeSyncInternalAsync()
    {
        if (_empService == null) return;
        UpdateCardStatus(lblCardEmpStatus, "Syncing...", Color.FromArgb(37, 99, 235));
        await _empService.EnsureDestinationTableExistsAsync();
        var res = await _empService.SyncEmployeesAsync(_sourceBTMTime);
        UpdateCardStatus(lblCardEmpStatus,
            res.Success ? $"OK · {res.TotalEmployeesSynced:N0} emps ({DateTime.Now:HH:mm})" : "Failed (see log)",
            res.Success ? Color.FromArgb(5, 150, 105) : Color.FromArgb(220, 38, 38));
    }

    public async Task RunMasterDataSyncAsync()
    {
        if (!chkMlsIE.Checked && !chkOpticIE.Checked && !chkAisIE.Checked)
        {
            MessageBox.Show("Select at least one division in IE Cycle & Master tab.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!TryAcquireSyncLock("Synchronizing Master Data...")) return;
        try { await RunMasterDataSyncInternalAsync(chkMlsIE.Checked, chkOpticIE.Checked, chkAisIE.Checked); }
        finally { SetSyncingState(false, "Ready. Master Data sync finished."); }
    }

    private async Task RunMasterDataSyncInternalAsync(bool mls, bool optic, bool ais)
    {
        _masterDataService ??= new MasterDataSyncService(_destConnStr, LogMessage);
        UpdateCardStatus(lblCardMasterStatus, "Syncing...", Color.FromArgb(124, 58, 237));
        var sources = BuildSources(mls, optic, ais);
        int total = 0, ok = 0;
        foreach (var src in sources)
        {
            var res = await _masterDataService.SyncSourceAsync(src);
            if (res.Success) { ok++; total += res.RecordsUpserted; }
        }
        LogMessage($"[SUMMARY] Master Data Sync: {total:N0} records across {ok}/{sources.Count} divisions.");
        UpdateCardStatus(lblCardMasterStatus,
            $"OK ({ok}/{sources.Count}) · {total:N0} rows ({DateTime.Now:HH:mm})",
            ok == sources.Count ? Color.FromArgb(5, 150, 105) : Color.FromArgb(217, 119, 6));
    }

    public async Task RunYieldSyncAsync()
    {
        if (!chkMLS.Checked && !chkOptic.Checked && !chkAIS.Checked)
        {
            MessageBox.Show("Select at least one division in Daily Yield tab.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var (start, end) = GetDateRange(rbToday, rbYesterday, rbLast7Days, rbLast30Days, rbCustom, dtpFrom, dtpTo);
        if (!TryAcquireSyncLock("Synchronizing Daily Yield...")) return;
        try { await RunYieldSyncInternalAsync(start, end, chkMLS.Checked, chkOptic.Checked, chkAIS.Checked); }
        finally { SetSyncingState(false, "Ready. Daily Yield sync finished."); }
    }

    private async Task RunYieldSyncInternalAsync(DateTime? start, DateTime? end, bool mls, bool optic, bool ais)
    {
        if (_yieldService == null) return;
        UpdateCardStatus(lblCardYieldStatus, "Syncing...", Color.FromArgb(8, 145, 178));
        var sources = BuildSources(mls, optic, ais);
        await _yieldService.EnsureDestinationTableExistsAsync();
        int totalUpserted = 0, ok = 0;
        foreach (var src in sources)
        {
            var res = await _yieldService.SyncSourceAsync(src, start, end);
            if (res.Success) { ok++; totalUpserted += res.RecordsUpserted; }
        }
        int qualityOk = await RunQualitySyncInternalAsync(sources, null);
        UpdateCardStatus(lblCardYieldStatus,
            $"OK ({ok}/{sources.Count}) · {totalUpserted:N0} rows · Quality {qualityOk}/{sources.Count} ({DateTime.Now:HH:mm})",
            ok == sources.Count && qualityOk == sources.Count ? Color.FromArgb(5, 150, 105) : Color.FromArgb(217, 119, 6));
    }

    // Monthly Yield/Rework/Reclaim -> CI_QualityMonthly (auto backfill from Jan 2026 when empty)
    private async Task<int> RunQualitySyncInternalAsync(List<SyncSourceConfig> sources, DateTime? fromMonth)
    {
        _qualityService ??= new QualityMonthlySyncService(_destConnStr, LogMessage);
        await _qualityService.EnsureDestinationTableExistsAsync();
        int ok = 0;
        foreach (var src in sources)
        {
            var res = await _qualityService.SyncSourceAsync(src, fromMonth);
            if (res.Success) ok++;
        }
        return ok;
    }

    public async Task RunQualityBackfillAsync()
    {
        if (!TryAcquireSyncLock("Rebuilding Yield/Rework/Reclaim (Jan 2026 → Now)...")) return;
        try
        {
            UpdateCardStatus(lblCardYieldStatus, "Rebuilding quality...", Color.FromArgb(8, 145, 178));
            var sources = BuildSources(true, true, true);
            int ok = await RunQualitySyncInternalAsync(sources, QualityMonthlySyncService.MonitoringStart);
            UpdateCardStatus(lblCardYieldStatus, $"Quality rebuilt {ok}/{sources.Count} ({DateTime.Now:HH:mm})",
                ok == sources.Count ? Color.FromArgb(5, 150, 105) : Color.FromArgb(217, 119, 6));
        }
        finally { SetSyncingState(false, "Ready. Quality rebuild finished."); }
    }

    public async Task RunIECycleSyncAsync()
    {
        if (!chkMlsIE.Checked && !chkOpticIE.Checked && !chkAisIE.Checked)
        {
            MessageBox.Show("Select at least one division in IE Cycle & Master tab.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!TryAcquireSyncLock("Synchronizing Master Data, IE Cycle & Machines...")) return;
        try
        {
            await RunMasterDataSyncInternalAsync(chkMlsIE.Checked, chkOpticIE.Checked, chkAisIE.Checked);
            await RunIECycleSyncInternalAsync(chkMlsIE.Checked, chkOpticIE.Checked, chkAisIE.Checked);
        }
        finally { SetSyncingState(false, "Ready. IE Cycle & Machines sync finished."); }
    }

    private async Task RunIECycleSyncInternalAsync(bool mls, bool optic, bool ais)
    {
        _ieCycleService ??= new IECycleTimeSyncService(_destConnStr, LogMessage);
        _machProcessService ??= new MachinesProcessSyncService(_destConnStr, LogMessage);
        UpdateCardStatus(lblCardIEStatus, "Syncing...", Color.FromArgb(79, 70, 229));

        await _ieCycleService.EnsureDestinationTableExistsAsync();
        await _machProcessService.EnsureDestinationTableExistsAsync();

        var sources = BuildSources(mls, optic, ais);
        int totCycle = 0, totMach = 0;
        foreach (var src in sources)
        {
            var r1 = await _ieCycleService.SyncSourceAsync(src);
            if (r1.Success) totCycle += r1.RecordsUpserted;
            var r2 = await _machProcessService.SyncSourceAsync(src);
            if (r2.Success) totMach += r2.RecordsUpserted;
        }
        UpdateCardStatus(lblCardIEStatus, $"OK · {totCycle:N0} CT / {totMach:N0} Mach ({DateTime.Now:HH:mm})", Color.FromArgb(5, 150, 105));
    }

    public async Task RunProcessQuantitySyncAsync()
    {
        if (!chkMlsPQ.Checked && !chkOpticPQ.Checked && !chkAisPQ.Checked)
        {
            MessageBox.Show("Select at least one division in Process Qty tab.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var (start, end) = GetDateRange(rbTodayPQ, rbYesterdayPQ, rbLast7DaysPQ, rbLast30DaysPQ, rbCustomPQ, dtpFromPQ, dtpToPQ);
        if (!TryAcquireSyncLock("Synchronizing Process Quantity (QtyIn)...")) return;
        try { await RunProcessQuantitySyncInternalAsync(start, end, chkMlsPQ.Checked, chkOpticPQ.Checked, chkAisPQ.Checked); }
        finally { SetSyncingState(false, "Ready. Process Quantity sync finished."); }
    }

    private async Task RunProcessQuantitySyncInternalAsync(DateTime? start, DateTime? end, bool mls, bool optic, bool ais)
    {
        _processQtyService ??= new ProcessQuantitySyncService(_destConnStr, LogMessage);
        UpdateCardStatus(lblCardPQStatus, "Syncing...", Color.FromArgb(217, 119, 6));
        await _processQtyService.EnsureDestinationTableExistsAsync();
        var sources = BuildSources(mls, optic, ais);
        int total = 0, ok = 0;
        foreach (var src in sources)
        {
            var res = await _processQtyService.SyncSourceAsync(src, start, end);
            if (res.Success) { ok++; total += res.RecordsUpserted; }
        }
        UpdateCardStatus(lblCardPQStatus,
            $"OK ({ok}/{sources.Count}) · {total:N0} rows ({DateTime.Now:HH:mm})",
            ok == sources.Count ? Color.FromArgb(5, 150, 105) : Color.FromArgb(217, 119, 6));
    }

    public async Task RunLiveWipSyncAsync(bool silent = false)
    {
        if (_isSyncing)
        {
            if (!silent) MessageBox.Show("A synchronization process is already running.", "Operation In Progress", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!chkMlsWip.Checked && !chkOpticWip.Checked && !chkAisWip.Checked)
        {
            if (!silent) MessageBox.Show("Select at least one division in Live WIP tab.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SetSyncingState(true, "Synchronizing Live Shopfloor WIP...");
        try
        {
            await RunLiveWipSyncInternalAsync(chkMlsWip.Checked, chkOpticWip.Checked, chkAisWip.Checked);
            _lastLiveWipRun = DateTime.Now;
            _nextLiveWipRun = DateTime.Now.AddMinutes(_liveWipIntervalMinutes);
            UpdateScheduleSummaryLabels();
        }
        finally { SetSyncingState(false, "Ready. Live WIP sync finished."); }
    }

    private async Task RunLiveWipSyncInternalAsync(bool mls, bool optic, bool ais)
    {
        _liveWipService ??= new LiveWipSyncService(_destConnStr, LogMessage);
        UpdateCardStatus(lblCardWipStatus, "Syncing...", Color.FromArgb(13, 148, 136));
        await _liveWipService.EnsureDestinationTableExistsAsync();
        var sources = BuildSources(mls, optic, ais);
        int totalLots = 0, ok = 0;
        foreach (var src in sources)
        {
            var res = await _liveWipService.SyncSourceAsync(src);
            if (res.Success) { ok++; totalLots += res.RecordsUpserted; }
        }
        UpdateCardStatus(lblCardWipStatus,
            $"OK ({ok}/{sources.Count}) · {totalLots:N0} lots ({DateTime.Now:HH:mm})",
            ok == sources.Count ? Color.FromArgb(5, 150, 105) : Color.FromArgb(217, 119, 6));
    }

    public async Task RunWeeklyDemandSyncAsync()
    {
        if (!TryAcquireSyncLock("Synchronizing Weekly Demand (ZV28)...")) return;
        try
        {
            var res = await RunWeeklyDemandSyncInternalAsync();
            if (res.Success)
                MessageBox.Show($"Weekly Demand synced: {res.RecordsUpserted:N0} rows (DemandPerDay, WipMin & WipMax updated).", "Sync Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            else
                MessageBox.Show($"Weekly Demand sync warning:\n{res.ErrorMessage}", "Sync Notice", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { SetSyncingState(false, "Ready. Weekly Demand sync finished."); }
    }

    private async Task<SyncResult> RunWeeklyDemandSyncInternalAsync()
    {
        _demandService ??= new DemandSyncService(_destConnStr, LogMessage);
        UpdateCardStatus(lblCardDemandStatus, "Syncing...", Color.FromArgb(234, 88, 12));
        string? file = await Task.Run(() =>
            !string.IsNullOrWhiteSpace(_selectedZv28File) && File.Exists(_selectedZv28File)
                ? _selectedZv28File
                : DemandSyncService.FindLatestZv28File(_zv28FolderPath));

        var res = !string.IsNullOrWhiteSpace(file)
            ? await _demandService.SyncFileAsync(file)
            : await _demandService.SyncFromFolderAsync(_zv28FolderPath);

        UpdateCardStatus(lblCardDemandStatus,
            res.Success ? $"OK · {res.RecordsUpserted:N0} rows ({DateTime.Now:HH:mm})" : "Not found / Error",
            res.Success ? Color.FromArgb(5, 150, 105) : Color.FromArgb(220, 38, 38));
        return res;
    }

    public async Task RunSavingsTrackerSyncAsync(bool fromUrl)
    {
        if (!TryAcquireSyncLock(fromUrl ? "Downloading & Syncing AMCI Savings from SharePoint..." : "Synchronizing AMCI Savings Tracker Excel..."))
            return;
        try
        {
            var res = await RunSavingsTrackerSyncInternalAsync(fromUrl);
            if (res.Success)
            {
                _trayIcon?.ShowBalloonTip(3000, "CI Sync Hub", $"AMCI Savings synced: {res.RecordsUpserted:N0} projects!", ToolTipIcon.Info);
                MessageBox.Show($"AMCI Savings Tracker synchronized successfully!\nUpserted {res.RecordsUpserted:N0} projects + monthly Actual & FCST breakdown into CI_LSS.", "Sync Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show(res.ErrorMessage, "Savings Tracker Sync Notice", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally { SetSyncingState(false, "Ready. AMCI Savings Tracker sync finished."); }
    }

    private async Task<SyncResult> RunSavingsTrackerSyncInternalAsync(bool fromUrl)
    {
        _savingsService ??= new SavingsTrackerSyncService(_destConnStr, LogMessage);
        UpdateCardStatus(lblCardSavingsStatus, "Syncing...", Color.FromArgb(5, 150, 105));

        SyncResult res;
        if (fromUrl)
        {
            _savingsSharePointUrl = txtSavingsSharePointUrl.Text.Trim();
            res = await _savingsService.SyncFromSharePointUrlAsync(_savingsSharePointUrl);
        }
        else
        {
            string? targetFile = await ResolveTargetSavingsFileAsync();
            if (!string.IsNullOrWhiteSpace(targetFile))
                res = await _savingsService.SyncFileAsync(targetFile);
            else
                res = await _savingsService.SyncFromFolderAsync(_savingsRootFolder);
        }

        UpdateCardStatus(lblCardSavingsStatus,
            res.Success ? $"OK · {res.RecordsUpserted:N0} projects ({DateTime.Now:HH:mm})" : "Check Path / URL",
            res.Success ? Color.FromArgb(5, 150, 105) : Color.FromArgb(220, 38, 38));
        return res;
    }

    private Task<string?> ResolveTargetSavingsFileAsync() => Task.Run(() =>
    {
        if (!string.IsNullOrWhiteSpace(_selectedSavingsFile) && File.Exists(_selectedSavingsFile))
            return _selectedSavingsFile;
        return SavingsTrackerSyncService.FindLatestSavingsFile(_savingsRootFolder);
    });

    private static Task<string> SafeInitialDirAsync(string? path) => Task.Run(() =>
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path)) return path;
        }
        catch { }
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    });

    private void RefreshSavingsFilesList() => _ = RefreshSavingsFilesListAsync();

    private async Task RefreshSavingsFilesListAsync()
    {
        string folder = _savingsRootFolder;
        lblSavingsDetectedInfo.Text = "Scanning folder...";
        lblSavingsDetectedInfo.ForeColor = Color.FromArgb(37, 99, 235);
        btnBrowseSavingsFolder.Enabled = btnScanSavingsFiles.Enabled = btnAutoDetectSavings.Enabled = false;

        try
        {
            var found = await Task.Run(() => SavingsTrackerSyncService.DiscoverMonthlyFiles(folder));
            _discoveredSavingsFiles = found;
            cboSavingsMonthlyFiles.Items.Clear();

            foreach (var path in _discoveredSavingsFiles)
            {
                string parentName = Directory.GetParent(path)?.Name ?? "";
                cboSavingsMonthlyFiles.Items.Add($"[{parentName}] {Path.GetFileName(path)}");
            }

            if (_discoveredSavingsFiles.Count > 0)
            {
                cboSavingsMonthlyFiles.SelectedIndex = 0;
                _selectedSavingsFile = _discoveredSavingsFiles[0];
                lblSavingsDetectedInfo.Text = $"✅ Found {_discoveredSavingsFiles.Count} monthly file(s). Latest: {Path.GetFileName(_selectedSavingsFile)}";
                lblSavingsDetectedInfo.ForeColor = Color.FromArgb(5, 150, 105);
                UpdateCardStatus(lblCardSavingsStatus, $"Ready · {Path.GetFileName(_selectedSavingsFile)}", Color.FromArgb(5, 150, 105));
            }
            else
            {
                lblSavingsDetectedInfo.Text = "No '*Savings Tracker*.xlsx' found in root folder. Browse Root Folder, Pick .xlsx File, or use Option 2 SharePoint URL.";
                lblSavingsDetectedInfo.ForeColor = Color.FromArgb(180, 83, 9);
                UpdateCardStatus(lblCardSavingsStatus, "Ready (Pick folder/file/URL)", Color.FromArgb(100, 116, 139));
            }
        }
        finally
        {
            btnBrowseSavingsFolder.Enabled = btnScanSavingsFiles.Enabled = btnAutoDetectSavings.Enabled = true;
        }
    }

    private async Task RefreshZv28DetectedFileLabelAsync()
    {
        if (!string.IsNullOrWhiteSpace(_selectedZv28File) && File.Exists(_selectedZv28File))
        {
            lblZv28DetectedFile.Text = $"Selected file: {Path.GetFileName(_selectedZv28File)} (Manual Pick)";
            lblZv28DetectedFile.ForeColor = Color.FromArgb(5, 150, 105);
            UpdateCardStatus(lblCardDemandStatus, $"Ready · {Path.GetFileName(_selectedZv28File)}", Color.FromArgb(5, 150, 105));
            return;
        }

        string folder = _zv28FolderPath;
        string? latest = await Task.Run(() => DemandSyncService.FindLatestZv28File(folder));
        if (!string.IsNullOrWhiteSpace(latest))
        {
            var snap = DemandSyncService.TryParseSnapshotDate(Path.GetFileName(latest));
            lblZv28DetectedFile.Text = $"Auto-detected latest: {Path.GetFileName(latest)}{(snap.HasValue ? $" | Snapshot: {snap.Value:dd MMM yyyy}" : "")}";
            lblZv28DetectedFile.ForeColor = Color.FromArgb(5, 150, 105);
            UpdateCardStatus(lblCardDemandStatus, $"Ready · {Path.GetFileName(latest)}", Color.FromArgb(5, 150, 105));
        }
        else
        {
            lblZv28DetectedFile.Text = "No ZV28*.xlsx found in folder (use Browse Folder or Pick .xlsx File).";
            lblZv28DetectedFile.ForeColor = Color.FromArgb(180, 83, 9);
            UpdateCardStatus(lblCardDemandStatus, "Ready (No local ZV28 found)", Color.FromArgb(100, 116, 139));
        }
    }

    public async Task RunDiagnosticsAsync()
    {
        if (_diagService == null) return;
        if (!TryAcquireSyncLock("Testing all 5 SQL Server connections...")) return;
        try
        {
            LogMessage("============================================================");
            LogMessage("[DIAGNOSTIC] Testing all 5 SQL Server endpoints...");
            bool dest = await _diagService.TestConnectionAsync(_destConnStr, "Destination (CI_LSS)");
            bool mls = await _diagService.TestConnectionAsync(_sourceMLS, "Source MLS (digimon_lighting)");
            bool optic = await _diagService.TestConnectionAsync(_sourceOptic, "Source OPTIC (digimon_vision)");
            bool ais = await _diagService.TestConnectionAsync(_sourceAIS, "Source AIS (dbDigitmontDetection)");
            bool hr = await _diagService.TestConnectionAsync(_sourceBTMTime, "Source HR (BTMTime)");
            LogMessage($"[DIAGNOSTIC RESULT] Dest={dest}, MLS={mls}, OPTIC={optic}, AIS={ais}, BTMTime={hr}");
            LogMessage("============================================================");
        }
        finally { SetSyncingState(false, "Ready. Connection diagnostics complete."); }
    }

    private async Task VerifyTableAsync(Func<Task> ensureAction, string tableNames)
    {
        try
        {
            await ensureAction();
            MessageBox.Show($"Verified and ready in CI_LSS: {tableNames}.", "Schema Verified", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            LogMessage($"❌ Verification failed ({tableNames}): {ex.Message}");
            MessageBox.Show($"Verification failed: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static (DateTime? Start, DateTime? End) GetDateRange(
        RadioButton rbT, RadioButton rbY, RadioButton rb7, RadioButton rb30, RadioButton rbCust, DateTimePicker from, DateTimePicker to)
    {
        if (rbT.Checked) return (DateTime.Today, DateTime.Today);
        if (rbY.Checked) return (DateTime.Today.AddDays(-1), DateTime.Today.AddDays(-1));
        if (rb7.Checked) return (DateTime.Today.AddDays(-7), DateTime.Today);
        if (rb30.Checked) return (DateTime.Today.AddDays(-30), DateTime.Today);
        if (rbCust.Checked) return (from.Value.Date, to.Value.Date);
        return (null, null);
    }

    private bool TryAcquireSyncLock(string statusText)
    {
        if (_isSyncing)
        {
            MessageBox.Show("A synchronization process is already running.", "Operation In Progress", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        SetSyncingState(true, statusText);
        return true;
    }

    private void UpdateGlobalStatus(string text)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => UpdateGlobalStatus(text))); return; }
        statusLabel.Text = text;
    }

    private void UpdateCardStatus(Label label, string text, Color color)
    {
        if (label.IsDisposed) return;
        if (label.InvokeRequired) { label.BeginInvoke(new Action(() => UpdateCardStatus(label, text, color))); return; }
        label.Text = text;
        label.ForeColor = color;
    }

    private void SetSyncingState(bool syncing, string statusText)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => SetSyncingState(syncing, statusText))); return; }

        _isSyncing = syncing;
        statusLabel.Text = statusText;
        statusProgressBar.Visible = syncing;
        lblGlobalBadge.Text = syncing ? "● SYNCING..." : "● READY";
        lblGlobalBadge.ForeColor = syncing ? Color.FromArgb(251, 191, 36) : Color.FromArgb(52, 211, 153);

        Control[] buttons =
        {
            btnHeaderSyncAll, btnHeaderTestConn,
            btnDashSyncEmployee, btnDashSyncMaster, btnDashSyncYield, btnDashSyncIECycle,
            btnDashSyncProcessQty, btnDashSyncLiveWip, btnDashSyncDemand, btnDashSyncSavings,
            btnSyncYield, btnRebuildQuality, btnVerifyYieldTable, btnSyncEmployee, btnVerifyEmpTable,
            btnSyncMasterOnly, btnSyncIECycle, btnVerifyIECycleTable,
            btnSyncProcessQty, btnVerifyProcessQtyTable, btnSyncLiveWip, btnVerifyLiveWipTable,
            btnSyncWeeklyDemand, btnVerifyWeeklyDemandTable,
            btnSyncSavingsExcel, btnSyncSavingsUrl, btnVerifySavingsTables, btnTestConnections
        };
        foreach (var b in buttons) b.Enabled = !syncing;

        Cursor = syncing ? Cursors.WaitCursor : Cursors.Default;
    }

    private void LogMessage(string message)
    {
        if (txtLog.IsDisposed) return;
        string formatted = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}";
        if (txtLog.InvokeRequired)
        {
            try { txtLog.BeginInvoke(new Action(() => AppendLog(formatted))); } catch { }
        }
        else AppendLog(formatted);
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
            Filter = "Log Files (*.log;*.txt)|*.log;*.txt|All Files (*.*)|*.*",
            FileName = $"CISyncHub_Log_{DateTime.Now:yyyyMMdd_HHmmss}.log"
        };
        if (sfd.ShowDialog() == DialogResult.OK)
        {
            File.WriteAllText(sfd.FileName, txtLog.Text);
            MessageBox.Show("Log saved successfully.", "Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        BringToFront();
        Activate();
    }

    private void ForceExit()
    {
        _scheduleTimer?.Stop();
        if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); }
        Application.Exit();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            var res = MessageBox.Show(
                "Minimize CI Sync Hub to system tray to keep scheduled sync tasks running?\n\n• Yes: Minimize to tray\n• No: Exit completely\n• Cancel: Return to app",
                "CI Sync Hub",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question);

            if (res == DialogResult.Yes)
            {
                e.Cancel = true;
                Hide();
                _trayIcon?.ShowBalloonTip(2000, "CI Sync Hub", "Minimized to system tray.", ToolTipIcon.Info);
                return;
            }
            if (res == DialogResult.Cancel)
            {
                e.Cancel = true;
                return;
            }
        }

        _scheduleTimer?.Stop();
        if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); }
        base.OnFormClosing(e);
    }
}
