#nullable enable
using System;
using System.Drawing;
using System.Windows.Forms;

namespace CISyncHub;

partial class MainForm
{
    private System.ComponentModel.IContainer? components = null;

    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null))
            components.Dispose();
        base.Dispose(disposing);
    }

    // Header & Global Chrome
    private Panel topHeaderPanel = null!;
    private Panel headerAccentBar = null!;
    private Label lblAppTitle = null!;
    private Label lblAppSubtitle = null!;
    private Label lblGlobalBadge = null!;
    private Button btnHeaderTestConn = null!;
    private Button btnHeaderSyncAll = null!;

    // Tabs
    private TabControl tabControl = null!;
    private TabPage tabDashboard = null!;
    private TabPage tabYield = null!;
    private TabPage tabEmployee = null!;
    private TabPage tabIECycleTime = null!;
    private TabPage tabProcessQuantity = null!;
    private TabPage tabLiveWip = null!;
    private TabPage tabWeeklyDemand = null!;
    private TabPage tabSavingsTracker = null!;
    private TabPage tabConnections = null!;

    // Dashboard (Control Center) Controls
    private Button btnSyncAll = null!;
    private CheckBox chkAutoScheduleDash = null!;
    private CheckBox chkAutoWipDash = null!;
    private Label lblDashScheduleSummary = null!;

    private Label lblCardEmpStatus = null!;
    private Label lblCardMasterStatus = null!;
    private Label lblCardYieldStatus = null!;
    private Label lblCardIEStatus = null!;
    private Label lblCardPQStatus = null!;
    private Label lblCardWipStatus = null!;
    private Label lblCardDemandStatus = null!;
    private Label lblCardSavingsStatus = null!;

    private Button btnDashSyncEmployee = null!;
    private Button btnDashSyncMaster = null!;
    private Button btnDashSyncYield = null!;
    private Button btnDashSyncIECycle = null!;
    private Button btnDashSyncProcessQty = null!;
    private Button btnDashSyncLiveWip = null!;
    private Button btnDashSyncDemand = null!;
    private Button btnDashSyncSavings = null!;

    // Yield Tab Controls
    private CheckBox chkMLS = null!;
    private CheckBox chkOptic = null!;
    private CheckBox chkAIS = null!;
    private RadioButton rbToday = null!;
    private RadioButton rbYesterday = null!;
    private RadioButton rbLast7Days = null!;
    private RadioButton rbLast30Days = null!;
    private RadioButton rbAllTime = null!;
    private RadioButton rbCustom = null!;
    private DateTimePicker dtpFrom = null!;
    private DateTimePicker dtpTo = null!;
    private Button btnSyncYield = null!;
    private Button btnVerifyYieldTable = null!;

    // Employee Tab Controls
    private Button btnSyncEmployee = null!;
    private Button btnVerifyEmpTable = null!;

    // IE Cycle & Master Tab Controls
    private CheckBox chkMlsIE = null!;
    private CheckBox chkOpticIE = null!;
    private CheckBox chkAisIE = null!;
    private Button btnSyncMasterOnly = null!;
    private Button btnSyncIECycle = null!;
    private Button btnVerifyIECycleTable = null!;

    // Process Quantity Tab Controls
    private CheckBox chkMlsPQ = null!;
    private CheckBox chkOpticPQ = null!;
    private CheckBox chkAisPQ = null!;
    private RadioButton rbTodayPQ = null!;
    private RadioButton rbYesterdayPQ = null!;
    private RadioButton rbLast7DaysPQ = null!;
    private RadioButton rbLast30DaysPQ = null!;
    private RadioButton rbAllTimePQ = null!;
    private RadioButton rbCustomPQ = null!;
    private DateTimePicker dtpFromPQ = null!;
    private DateTimePicker dtpToPQ = null!;
    private Button btnSyncProcessQty = null!;
    private Button btnVerifyProcessQtyTable = null!;

    // Live WIP Tab Controls
    private CheckBox chkMlsWip = null!;
    private CheckBox chkOpticWip = null!;
    private CheckBox chkAisWip = null!;
    private CheckBox chkLiveWipAuto = null!;
    private NumericUpDown nudLiveWipInterval = null!;
    private Label lblLiveWipStatus = null!;
    private Button btnSyncLiveWip = null!;
    private Button btnVerifyLiveWipTable = null!;

    // Weekly Demand Tab Controls
    private TextBox txtZv28Folder = null!;
    private Label lblZv28DetectedFile = null!;
    private Button btnBrowseZv28Folder = null!;
    private Button btnBrowseZv28File = null!;
    private Button btnSyncWeeklyDemand = null!;
    private Button btnVerifyWeeklyDemandTable = null!;

    // AMCI Savings Tracker Tab Controls
    private TextBox txtSavingsRootFolder = null!;
    private Button btnBrowseSavingsFolder = null!;
    private Button btnAutoDetectSavings = null!;
    private Button btnScanSavingsFiles = null!;
    private ComboBox cboSavingsMonthlyFiles = null!;
    private Button btnPickSavingsFile = null!;
    private Label lblSavingsDetectedInfo = null!;
    private TextBox txtSavingsSharePointUrl = null!;
    private Button btnSyncSavingsExcel = null!;
    private Button btnSyncSavingsUrl = null!;
    private Button btnSaveSavingsConfig = null!;
    private Button btnVerifySavingsTables = null!;

    // Connections & Schedule Tab Controls
    private Button btnTestConnections = null!;
    private Button btnSaveSettings = null!;
    private CheckBox chkScheduleEnabled = null!;
    private NumericUpDown nudHour = null!;
    private NumericUpDown nudMinute = null!;

    // Bottom Console Log & Status Bar
    private Panel bottomPanel = null!;
    private TextBox txtLog = null!;
    private Button btnClearLog = null!;
    private Button btnCopyLog = null!;
    private Button btnSaveLog = null!;
    private StatusStrip statusStrip = null!;
    private ToolStripStatusLabel statusLabel = null!;
    private ToolStripProgressBar statusProgressBar = null!;

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        SuspendLayout();

        // Main Window
        Text = "CI Sync Hub — Enterprise Data & Savings Synchronization Center (Excelitas Batam)";
        ClientSize = new Size(1160, 800);
        MinimumSize = new Size(1060, 720);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(241, 245, 249);
        Font = new Font("Segoe UI", 9F, FontStyle.Regular);

        BuildHeader();
        BuildBottomConsole();
        BuildStatusStrip();
        BuildTabs();

        // Add in Dock order: Fill first, then Top/Bottom
        Controls.Add(tabControl);
        Controls.Add(bottomPanel);
        Controls.Add(topHeaderPanel);
        Controls.Add(statusStrip);

        ResumeLayout(false);
        PerformLayout();
    }

    private void BuildHeader()
    {
        topHeaderPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 76,
            BackColor = Color.FromArgb(15, 23, 42)
        };

        headerAccentBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 3,
            BackColor = Color.FromArgb(16, 185, 129)
        };

        lblAppTitle = new Label
        {
            Text = "CI SYNC HUB",
            Font = new Font("Segoe UI", 15.5F, FontStyle.Bold),
            ForeColor = Color.White,
            AutoSize = true,
            Location = new Point(22, 12)
        };

        lblAppSubtitle = new Label
        {
            Text = "Enterprise Synchronization Engine · Digitmont, BTMTime, ZV28 & AMCI Savings → CI_LSS",
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            ForeColor = Color.FromArgb(148, 163, 184),
            AutoSize = true,
            Location = new Point(23, 43)
        };

        lblGlobalBadge = new Label
        {
            Text = "● READY",
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(52, 211, 153),
            BackColor = Color.FromArgb(30, 41, 59),
            TextAlign = ContentAlignment.MiddleCenter,
            Size = new Size(108, 30),
            Location = new Point(695, 22),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };

        btnHeaderTestConn = CreateFlatButton("⚡ Test Connections", Color.FromArgb(37, 99, 235), Color.White, new Size(148, 36));
        btnHeaderTestConn.Location = new Point(815, 19);
        btnHeaderTestConn.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        btnHeaderSyncAll = CreateFlatButton("▶ Run Full Sync", Color.FromArgb(5, 150, 105), Color.White, new Size(165, 36));
        btnHeaderSyncAll.Location = new Point(973, 19);
        btnHeaderSyncAll.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        topHeaderPanel.Controls.AddRange(new Control[]
        {
            lblAppTitle, lblAppSubtitle, lblGlobalBadge, btnHeaderTestConn, btnHeaderSyncAll, headerAccentBar
        });
    }

    private void BuildBottomConsole()
    {
        bottomPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 205,
            BackColor = Color.FromArgb(15, 23, 42),
            Padding = new Padding(0)
        };

        var logHeader = new Panel
        {
            Dock = DockStyle.Top,
            Height = 34,
            BackColor = Color.FromArgb(30, 41, 59)
        };

        var lblLogTitle = new Label
        {
            Text = "LIVE EXECUTION CONSOLE & DIAGNOSTICS",
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(203, 213, 225),
            AutoSize = true,
            Location = new Point(16, 9)
        };

        btnClearLog = CreateFlatButton("Clear", Color.FromArgb(51, 65, 85), Color.White, new Size(68, 24));
        btnClearLog.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
        btnClearLog.Location = new Point(912, 5);
        btnClearLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        btnCopyLog = CreateFlatButton("Copy", Color.FromArgb(51, 65, 85), Color.White, new Size(68, 24));
        btnCopyLog.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
        btnCopyLog.Location = new Point(986, 5);
        btnCopyLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        btnSaveLog = CreateFlatButton("Save Log", Color.FromArgb(37, 99, 235), Color.White, new Size(84, 24));
        btnSaveLog.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
        btnSaveLog.Location = new Point(1060, 5);
        btnSaveLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        logHeader.Controls.AddRange(new Control[] { lblLogTitle, btnClearLog, btnCopyLog, btnSaveLog });

        txtLog = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Color.FromArgb(11, 17, 32),
            ForeColor = Color.FromArgb(226, 232, 240),
            BorderStyle = BorderStyle.None,
            Font = new Font("Consolas", 9F, FontStyle.Regular)
        };

        bottomPanel.Controls.Add(txtLog);
        bottomPanel.Controls.Add(logHeader);
    }

    private void BuildStatusStrip()
    {
        statusStrip = new StatusStrip
        {
            BackColor = Color.White,
            SizingGrip = true
        };

        statusLabel = new ToolStripStatusLabel
        {
            Text = "Ready. All 8 synchronization modules initialized.",
            Spring = true,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.FromArgb(51, 65, 85)
        };

        statusProgressBar = new ToolStripProgressBar
        {
            Style = ProgressBarStyle.Marquee,
            MarqueeAnimationSpeed = 28,
            Size = new Size(160, 16),
            Visible = false
        };

        statusStrip.Items.Add(statusLabel);
        statusStrip.Items.Add(statusProgressBar);
    }

    private void BuildTabs()
    {
        tabControl = new TabControl
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI Semibold", 9F, FontStyle.Regular),
            Padding = new Point(12, 6)
        };

        tabDashboard = new TabPage("Control Center") { BackColor = Color.FromArgb(241, 245, 249), Padding = new Padding(14, 10, 14, 10) };
        tabYield = new TabPage("Daily Yield") { BackColor = Color.White, Padding = new Padding(18) };
        tabEmployee = new TabPage("Employee (BTMTime)") { BackColor = Color.White, Padding = new Padding(18) };
        tabIECycleTime = new TabPage("IE Cycle & Master") { BackColor = Color.White, Padding = new Padding(18) };
        tabProcessQuantity = new TabPage("Process Qty") { BackColor = Color.White, Padding = new Padding(18) };
        tabLiveWip = new TabPage("Live WIP (Hourly)") { BackColor = Color.White, Padding = new Padding(18) };
        tabWeeklyDemand = new TabPage("Weekly Demand (ZV28)") { BackColor = Color.White, Padding = new Padding(18) };
        tabSavingsTracker = new TabPage("Savings Tracker (AMCI)") { BackColor = Color.White, Padding = new Padding(18) };
        tabConnections = new TabPage("Connections & Schedule") { BackColor = Color.White, Padding = new Padding(18) };

        BuildDashboardTab();
        BuildYieldTab();
        BuildEmployeeTab();
        BuildIECycleTab();
        BuildProcessQtyTab();
        BuildLiveWipTab();
        BuildWeeklyDemandTab();
        BuildSavingsTrackerTab();
        BuildConnectionsTab();

        tabControl.TabPages.AddRange(new[]
        {
            tabDashboard, tabYield, tabEmployee, tabIECycleTime,
            tabProcessQuantity, tabLiveWip, tabWeeklyDemand, tabSavingsTracker, tabConnections
        });
    }

    private void BuildDashboardTab()
    {
        // Top Master Pipeline Banner
        var banner = new Panel
        {
            Dock = DockStyle.Top,
            Height = 92,
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        var bannerAccent = new Panel
        {
            Dock = DockStyle.Left,
            Width = 6,
            BackColor = Color.FromArgb(5, 150, 105)
        };

        var lblBannerTitle = new Label
        {
            Text = "Master Synchronization Pipeline — All 8 Modules",
            Font = new Font("Segoe UI", 11.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            AutoSize = true,
            Location = new Point(20, 12)
        };

        var lblBannerDesc = new Label
        {
            Text = "Employee (BTMTime) → Master Data → Daily Yield → IE Cycle & Machines → Process Qty → Live WIP → ZV28 Demand → AMCI Savings",
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            ForeColor = Color.FromArgb(100, 116, 139),
            AutoSize = true,
            Location = new Point(20, 36)
        };

        chkAutoScheduleDash = new CheckBox
        {
            Text = "Daily Auto-Sync (06:00)",
            Checked = true,
            AutoSize = true,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 64, 175),
            Location = new Point(20, 60)
        };

        chkAutoWipDash = new CheckBox
        {
            Text = "Live WIP Auto-Sync (60m)",
            Checked = true,
            AutoSize = true,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(13, 148, 136),
            Location = new Point(195, 60)
        };

        lblDashScheduleSummary = new Label
        {
            Text = "Next Daily: 06:00 | Next WIP: +60m",
            Font = new Font("Segoe UI", 8.2F, FontStyle.Regular),
            ForeColor = Color.FromArgb(71, 85, 105),
            AutoSize = true,
            Location = new Point(385, 62)
        };

        btnSyncAll = CreateFlatButton("▶  RUN FULL SYNC (ALL 8 MODULES)", Color.FromArgb(5, 150, 105), Color.White, new Size(270, 46));
        btnSyncAll.Font = new Font("Segoe UI", 9.8F, FontStyle.Bold);
        btnSyncAll.Location = new Point(825, 22);
        btnSyncAll.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        banner.Controls.AddRange(new Control[]
        {
            bannerAccent, lblBannerTitle, lblBannerDesc, chkAutoScheduleDash, chkAutoWipDash, lblDashScheduleSummary, btnSyncAll
        });

        // 4x2 Responsive Module Grid
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 2,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 10, 0, 0)
        };

        for (int c = 0; c < 4; c++)
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        for (int r = 0; r < 2; r++)
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));

        grid.Controls.Add(CreateModuleCard("1. Employee Master", "BTMTime (AC Active) → CI_Employee", Color.FromArgb(37, 99, 235), out lblCardEmpStatus, out btnDashSyncEmployee, () => tabControl.SelectedTab = tabEmployee), 0, 0);
        grid.Controls.Add(CreateModuleCard("2. Master Data", "MLS/OPTIC/AIS → Product/Process/Device", Color.FromArgb(124, 58, 237), out lblCardMasterStatus, out btnDashSyncMaster, () => tabControl.SelectedTab = tabIECycleTime), 1, 0);
        grid.Controls.Add(CreateModuleCard("3. Yield / Rework / Reclaim", "CI_Yield (7d) + CI_QualityMonthly (2026→)", Color.FromArgb(8, 145, 178), out lblCardYieldStatus, out btnDashSyncYield, () => tabControl.SelectedTab = tabYield), 2, 0);
        grid.Controls.Add(CreateModuleCard("4. IE Cycle & Machines", "CI_IECycleTime + MachinesProcess", Color.FromArgb(79, 70, 229), out lblCardIEStatus, out btnDashSyncIECycle, () => tabControl.SelectedTab = tabIECycleTime), 3, 0);

        grid.Controls.Add(CreateModuleCard("5. Process Qty (QtyIn)", "dmPChart → ProcessQuantity (Daily)", Color.FromArgb(217, 119, 6), out lblCardPQStatus, out btnDashSyncProcessQty, () => tabControl.SelectedTab = tabProcessQuantity), 0, 1);
        grid.Controls.Add(CreateModuleCard("6. Live Shopfloor WIP", "dmPChartDetail → CI_LiveWIP + Alerts", Color.FromArgb(13, 148, 136), out lblCardWipStatus, out btnDashSyncLiveWip, () => tabControl.SelectedTab = tabLiveWip), 1, 1);
        grid.Controls.Add(CreateModuleCard("7. Weekly Demand (ZV28)", "ZV28 Excel → CI_WeeklyDemand + WipMax", Color.FromArgb(234, 88, 12), out lblCardDemandStatus, out btnDashSyncDemand, () => tabControl.SelectedTab = tabWeeklyDemand), 2, 1);
        grid.Controls.Add(CreateModuleCard("8. AMCI Savings Tracker", "Monthly Excel / SharePoint → CI_Savings*", Color.FromArgb(5, 150, 105), out lblCardSavingsStatus, out btnDashSyncSavings, () => tabControl.SelectedTab = tabSavingsTracker), 3, 1);

        tabDashboard.Controls.Add(grid);
        tabDashboard.Controls.Add(banner);
    }

    private Panel CreateModuleCard(string title, string subtitle, Color accent, out Label statusLbl, out Button syncBtn, Action openTabAction)
    {
        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(5)
        };

        var topBar = new Panel { Dock = DockStyle.Top, Height = 4, BackColor = accent };

        var lblTitle = new Label
        {
            Text = title,
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            Location = new Point(12, 12),
            AutoSize = true
        };

        var lblSub = new Label
        {
            Text = subtitle,
            Font = new Font("Segoe UI", 8F, FontStyle.Regular),
            ForeColor = Color.FromArgb(100, 116, 139),
            Location = new Point(12, 34),
            Size = new Size(235, 30)
        };

        statusLbl = new Label
        {
            Text = "Status: Ready",
            Font = new Font("Segoe UI", 8.4F, FontStyle.Bold),
            ForeColor = Color.FromArgb(71, 85, 105),
            Location = new Point(12, 68),
            Size = new Size(235, 34)
        };

        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 42,
            BackColor = Color.FromArgb(248, 250, 252),
            Padding = new Padding(10, 6, 10, 6)
        };

        syncBtn = CreateFlatButton("▶ Sync Now", accent, Color.White, new Size(106, 29));
        syncBtn.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
        syncBtn.Location = new Point(10, 6);

        var openBtn = CreateFlatButton("Configure →", Color.FromArgb(226, 232, 240), Color.FromArgb(30, 41, 59), new Size(92, 29));
        openBtn.Font = new Font("Segoe UI Semibold", 8.2F, FontStyle.Regular);
        openBtn.Location = new Point(122, 6);
        openBtn.Click += (s, e) => openTabAction();

        footer.Controls.Add(syncBtn);
        footer.Controls.Add(openBtn);

        card.Controls.AddRange(new Control[] { lblTitle, lblSub, statusLbl, footer, topBar });
        return card;
    }

    private void BuildYieldTab()
    {
        var grpSrc = new GroupBox { Text = "Source Divisions (dmPChart)", Location = new Point(20, 16), Size = new Size(460, 105), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
        chkMLS = new CheckBox { Text = "MLS (digimon_lighting)", Checked = true, Location = new Point(18, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        chkOptic = new CheckBox { Text = "OPTIC (digimon_vision)", Checked = true, Location = new Point(225, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        chkAIS = new CheckBox { Text = "AIS (dbDigitmontDetection)", Checked = true, Location = new Point(18, 62), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        grpSrc.Controls.AddRange(new Control[] { chkMLS, chkOptic, chkAIS });

        var grpDate = new GroupBox { Text = "Date Range Filter", Location = new Point(20, 134), Size = new Size(880, 130), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
        rbToday = new RadioButton { Text = "Today", Location = new Point(18, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        rbYesterday = new RadioButton { Text = "Yesterday", Location = new Point(115, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        rbLast7Days = new RadioButton { Text = "Last 7 Days", Checked = true, Location = new Point(225, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        rbLast30Days = new RadioButton { Text = "Last 30 Days", Location = new Point(350, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        rbAllTime = new RadioButton { Text = "All Time (Full History)", Location = new Point(485, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        rbCustom = new RadioButton { Text = "Custom Range:", Location = new Point(18, 72), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        dtpFrom = new DateTimePicker { Location = new Point(145, 70), Width = 145, Format = DateTimePickerFormat.Short, Enabled = false, Font = new Font("Segoe UI", 9F) };
        var lblTo = new Label { Text = "to", Location = new Point(300, 74), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        dtpTo = new DateTimePicker { Location = new Point(328, 70), Width = 145, Format = DateTimePickerFormat.Short, Enabled = false, Font = new Font("Segoe UI", 9F) };
        grpDate.Controls.AddRange(new Control[] { rbToday, rbYesterday, rbLast7Days, rbLast30Days, rbAllTime, rbCustom, dtpFrom, lblTo, dtpTo });

        btnSyncYield = CreateFlatButton("▶  Sync Daily Yield to CI_Yield", Color.FromArgb(8, 145, 178), Color.White, new Size(250, 42));
        btnSyncYield.Location = new Point(20, 282);
        btnVerifyYieldTable = CreateFlatButton("🔍 Verify CI_Yield Schema", Color.FromArgb(71, 85, 105), Color.White, new Size(200, 42));
        btnVerifyYieldTable.Location = new Point(284, 282);

        tabYield.Controls.AddRange(new Control[] { grpSrc, grpDate, btnSyncYield, btnVerifyYieldTable });
    }

    private void BuildEmployeeTab()
    {
        var grp = new GroupBox { Text = "BTMTime Active Employee Synchronization (ETCRESSQL02 → CI_Employee)", Location = new Point(20, 16), Size = new Size(920, 160), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
        var lblInfo = new Label
        {
            Text = "• Source: ETCRESSQL02 → Database: BTMTime → Table: [dbo].[EMPLOYEE]\n" +
                   "• Target: CI_LSS → Table: [dbo].[CI_Employee]\n" +
                   "• Active Filter: TERMINATION_STATUS IN ('AC', '', 'A', 'N', '0') AND (TERMINATION_DATE IS NULL OR <= '1901-01-01' OR > GETDATE())\n" +
                   "• Clean-up: Auto-trims nchar/char trailing spaces (EMP_NO, EMP_NAME, WORKGROUP, PATTERN_CODE) and deduplicates EMP_NO.",
            Location = new Point(18, 32),
            Size = new Size(880, 110),
            Font = new Font("Segoe UI", 9.2F, FontStyle.Regular),
            ForeColor = Color.FromArgb(51, 65, 85)
        };
        grp.Controls.Add(lblInfo);

        btnSyncEmployee = CreateFlatButton("▶  Sync Active Employees Now", Color.FromArgb(37, 99, 235), Color.White, new Size(250, 42));
        btnSyncEmployee.Location = new Point(20, 196);
        btnVerifyEmpTable = CreateFlatButton("🔍 Verify CI_Employee Table", Color.FromArgb(71, 85, 105), Color.White, new Size(210, 42));
        btnVerifyEmpTable.Location = new Point(284, 196);

        tabEmployee.Controls.AddRange(new Control[] { grp, btnSyncEmployee, btnVerifyEmpTable });
    }

    private void BuildIECycleTab()
    {
        var grpSrc = new GroupBox { Text = "Source Divisions (Master Data, IE Cycle Time & Machine Matrix)", Location = new Point(20, 16), Size = new Size(460, 105), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
        chkMlsIE = new CheckBox { Text = "MLS (digimon_lighting)", Checked = true, Location = new Point(18, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        chkOpticIE = new CheckBox { Text = "OPTIC (digimon_vision)", Checked = true, Location = new Point(225, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        chkAisIE = new CheckBox { Text = "AIS (dbDigitmontDetection)", Checked = true, Location = new Point(18, 62), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        grpSrc.Controls.AddRange(new Control[] { chkMlsIE, chkOpticIE, chkAisIE });

        var grpInfo = new GroupBox { Text = "Synchronized Tables", Location = new Point(20, 134), Size = new Size(920, 115), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
        var lbl = new Label
        {
            Text = "• Master Data: CI_Product, CI_ProcessGroup, CI_Process, CI_DeviceProcess, CI_EmployeeGroup\n" +
                   "• IE Cycle Time: CI_IECycleTime_Header (auto-detects schema across AIS / MLS / OPTIC)\n" +
                   "• Machine Matrix: CI_MachineWorkCell, MasterMachines, CI_MachinesProcess (auto-updated every run)",
            Location = new Point(18, 30),
            Size = new Size(880, 72),
            Font = new Font("Segoe UI", 9.2F),
            ForeColor = Color.FromArgb(51, 65, 85)
        };
        grpInfo.Controls.Add(lbl);

        btnSyncMasterOnly = CreateFlatButton("▶  Sync Master Data Only", Color.FromArgb(124, 58, 237), Color.White, new Size(215, 42));
        btnSyncMasterOnly.Location = new Point(20, 268);
        btnSyncIECycle = CreateFlatButton("▶  Sync Master + IE Cycle & Machines", Color.FromArgb(79, 70, 229), Color.White, new Size(275, 42));
        btnSyncIECycle.Location = new Point(248, 268);
        btnVerifyIECycleTable = CreateFlatButton("🔍 Verify Tables", Color.FromArgb(71, 85, 105), Color.White, new Size(165, 42));
        btnVerifyIECycleTable.Location = new Point(536, 268);

        tabIECycleTime.Controls.AddRange(new Control[] { grpSrc, grpInfo, btnSyncMasterOnly, btnSyncIECycle, btnVerifyIECycleTable });
    }

    private void BuildProcessQtyTab()
    {
        var grpSrc = new GroupBox { Text = "Source Divisions (dmPChart → ProcessQuantity Daily Accumulation)", Location = new Point(20, 16), Size = new Size(520, 105), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
        chkMlsPQ = new CheckBox { Text = "MLS (digimon_lighting)", Checked = true, Location = new Point(18, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        chkOpticPQ = new CheckBox { Text = "OPTIC (digimon_vision)", Checked = true, Location = new Point(225, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        chkAisPQ = new CheckBox { Text = "AIS (dbDigitmontDetection)", Checked = true, Location = new Point(18, 62), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        grpSrc.Controls.AddRange(new Control[] { chkMlsPQ, chkOpticPQ, chkAisPQ });

        var grpDate = new GroupBox { Text = "Production Date Range", Location = new Point(20, 134), Size = new Size(880, 130), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
        rbTodayPQ = new RadioButton { Text = "Today", Location = new Point(18, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        rbYesterdayPQ = new RadioButton { Text = "Yesterday", Location = new Point(115, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        rbLast7DaysPQ = new RadioButton { Text = "Last 7 Days", Checked = true, Location = new Point(225, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        rbLast30DaysPQ = new RadioButton { Text = "Last 30 Days", Location = new Point(350, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        rbAllTimePQ = new RadioButton { Text = "All Time (Mass Copy)", Location = new Point(485, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        rbCustomPQ = new RadioButton { Text = "Custom Range:", Location = new Point(18, 72), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        dtpFromPQ = new DateTimePicker { Location = new Point(145, 70), Width = 145, Format = DateTimePickerFormat.Short, Enabled = false, Font = new Font("Segoe UI", 9F) };
        var lblTo = new Label { Text = "to", Location = new Point(300, 74), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        dtpToPQ = new DateTimePicker { Location = new Point(328, 70), Width = 145, Format = DateTimePickerFormat.Short, Enabled = false, Font = new Font("Segoe UI", 9F) };
        grpDate.Controls.AddRange(new Control[] { rbTodayPQ, rbYesterdayPQ, rbLast7DaysPQ, rbLast30DaysPQ, rbAllTimePQ, rbCustomPQ, dtpFromPQ, lblTo, dtpToPQ });

        btnSyncProcessQty = CreateFlatButton("▶  Sync Process Quantity (QtyIn)", Color.FromArgb(217, 119, 6), Color.White, new Size(255, 42));
        btnSyncProcessQty.Location = new Point(20, 282);
        btnVerifyProcessQtyTable = CreateFlatButton("🔍 Verify ProcessQuantity Table", Color.FromArgb(71, 85, 105), Color.White, new Size(225, 42));
        btnVerifyProcessQtyTable.Location = new Point(288, 282);

        tabProcessQuantity.Controls.AddRange(new Control[] { grpSrc, grpDate, btnSyncProcessQty, btnVerifyProcessQtyTable });
    }

    private void BuildLiveWipTab()
    {
        var grpSrc = new GroupBox { Text = "Source Divisions (dmPChartDetail + dmHoldTransaction)", Location = new Point(20, 16), Size = new Size(460, 105), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
        chkMlsWip = new CheckBox { Text = "MLS (digimon_lighting)", Checked = true, Location = new Point(18, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        chkOpticWip = new CheckBox { Text = "OPTIC (digimon_vision)", Checked = true, Location = new Point(225, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        chkAisWip = new CheckBox { Text = "AIS (dbDigitmontDetection)", Checked = true, Location = new Point(18, 62), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        grpSrc.Controls.AddRange(new Control[] { chkMlsWip, chkOpticWip, chkAisWip });

        var grpAuto = new GroupBox { Text = "Hourly Live Auto-Sync Schedule", Location = new Point(496, 16), Size = new Size(460, 105), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
        chkLiveWipAuto = new CheckBox { Text = "Auto-sync every:", Checked = true, Location = new Point(18, 30), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        nudLiveWipInterval = new NumericUpDown { Minimum = 5, Maximum = 240, Value = 60, Location = new Point(160, 27), Width = 65, Font = new Font("Segoe UI", 9F) };
        var lblMin = new Label { Text = "minutes", Location = new Point(232, 31), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        lblLiveWipStatus = new Label { Text = "Next auto-run: scheduled", Location = new Point(18, 64), AutoSize = true, Font = new Font("Segoe UI", 8.5F, FontStyle.Bold), ForeColor = Color.FromArgb(13, 148, 136) };
        grpAuto.Controls.AddRange(new Control[] { chkLiveWipAuto, nudLiveWipInterval, lblMin, lblLiveWipStatus });

        var grpInfo = new GroupBox { Text = "Live WIP Replace Mode & Alert Engine", Location = new Point(20, 134), Size = new Size(936, 110), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
        var lblInfo = new Label
        {
            Text = "• TRIN = Running in machine (WIP at CurrentProcess) | TROT = Waiting on WIP rack (WIP at NextProcess) | HOLD = Blocked at CurrentProcess\n" +
                   "• Upsert/Replace per Division + DeviceCode + SerialPaperNo/PONumber + cleans closed/FNSH lots.\n" +
                   "• Automatically evaluates WIP > WIP MAX against CI_WeeklyDemand and logs alerts to [dbo].[CI_WipAlertHistory].",
            Location = new Point(18, 30),
            Size = new Size(895, 68),
            Font = new Font("Segoe UI", 9.1F),
            ForeColor = Color.FromArgb(51, 65, 85)
        };
        grpInfo.Controls.Add(lblInfo);

        btnSyncLiveWip = CreateFlatButton("▶  Sync Live WIP Now (Replace)", Color.FromArgb(13, 148, 136), Color.White, new Size(255, 42));
        btnSyncLiveWip.Location = new Point(20, 264);
        btnVerifyLiveWipTable = CreateFlatButton("🔍 Verify CI_LiveWIP Table", Color.FromArgb(71, 85, 105), Color.White, new Size(215, 42));
        btnVerifyLiveWipTable.Location = new Point(288, 264);

        tabLiveWip.Controls.AddRange(new Control[] { grpSrc, grpAuto, grpInfo, btnSyncLiveWip, btnVerifyLiveWipTable });
    }

    private void BuildWeeklyDemandTab()
    {
        var grp = new GroupBox { Text = "SAP ZV28 Weekly Demand Folder / File Source", Location = new Point(20, 16), Size = new Size(960, 125), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
        var lblF = new Label { Text = "ZV28 Folder:", Location = new Point(18, 34), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        txtZv28Folder = new TextBox { Location = new Point(112, 30), Size = new Size(575, 25), Font = new Font("Segoe UI", 9F) };
        btnBrowseZv28Folder = CreateFlatButton("Browse Folder...", Color.FromArgb(37, 99, 235), Color.White, new Size(122, 27));
        btnBrowseZv28Folder.Location = new Point(696, 29);
        btnBrowseZv28File = CreateFlatButton("Pick .xlsx File...", Color.FromArgb(71, 85, 105), Color.White, new Size(120, 27));
        btnBrowseZv28File.Location = new Point(824, 29);

        lblZv28DetectedFile = new Label
        {
            Text = "Auto-detected file: checking...",
            Location = new Point(18, 74),
            Size = new Size(920, 32),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(14, 116, 144)
        };
        grp.Controls.AddRange(new Control[] { lblF, txtZv28Folder, btnBrowseZv28Folder, btnBrowseZv28File, lblZv28DetectedFile });

        var grpInfo = new GroupBox { Text = "Auto Calculations → [dbo].[CI_WeeklyDemand]", Location = new Point(20, 154), Size = new Size(960, 96), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
        var lblInfo = new Label
        {
            Text = "• DemandPerDay = DemandPerWeek / 6   |   WipMin = DemandPerDay × 30%   |   WipMax = WipMin × 2\n" +
                   "• Flexible weekly schema (YYYYWW columns auto-detected) — upserts/replaces matching (DeviceCode, WeekCode) & refreshes WIP alerts.",
            Location = new Point(18, 30),
            Size = new Size(920, 52),
            Font = new Font("Segoe UI", 9.1F),
            ForeColor = Color.FromArgb(51, 65, 85)
        };
        grpInfo.Controls.Add(lblInfo);

        btnSyncWeeklyDemand = CreateFlatButton("▶  Sync Weekly Demand (ZV28)", Color.FromArgb(234, 88, 12), Color.White, new Size(255, 42));
        btnSyncWeeklyDemand.Location = new Point(20, 268);
        btnVerifyWeeklyDemandTable = CreateFlatButton("🔍 Verify CI_WeeklyDemand Table", Color.FromArgb(71, 85, 105), Color.White, new Size(235, 42));
        btnVerifyWeeklyDemandTable.Location = new Point(288, 268);

        tabWeeklyDemand.Controls.AddRange(new Control[] { grp, grpInfo, btnSyncWeeklyDemand, btnVerifyWeeklyDemandTable });
    }

    private void BuildSavingsTrackerTab()
    {
        // Group 1: Flexible Monthly Folder Auto-Scan (01 - January .. 12 - December) or Direct File
        var grpFolder = new GroupBox
        {
            Text = "Option 1 (Recommended): Monthly Root Folder Auto-Scan (OneDrive Sync / Network / Local)",
            Location = new Point(20, 12),
            Size = new Size(1050, 148),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
        };

        var lblRoot = new Label { Text = "Root Folder:", Location = new Point(16, 33), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        txtSavingsRootFolder = new TextBox { Location = new Point(108, 29), Size = new Size(575, 25), Font = new Font("Segoe UI", 9F) };
        btnBrowseSavingsFolder = CreateFlatButton("Browse Root...", Color.FromArgb(37, 99, 235), Color.White, new Size(112, 27));
        btnBrowseSavingsFolder.Location = new Point(690, 28);
        btnAutoDetectSavings = CreateFlatButton("Auto-Detect", Color.FromArgb(13, 148, 136), Color.White, new Size(104, 27));
        btnAutoDetectSavings.Location = new Point(808, 28);
        btnScanSavingsFiles = CreateFlatButton("Scan Months", Color.FromArgb(71, 85, 105), Color.White, new Size(110, 27));
        btnScanSavingsFiles.Location = new Point(918, 28);

        var lblFile = new Label { Text = "Monthly File:", Location = new Point(16, 70), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        cboSavingsMonthlyFiles = new ComboBox
        {
            Location = new Point(108, 67),
            Size = new Size(765, 25),
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = new Font("Segoe UI", 9F)
        };
        btnPickSavingsFile = CreateFlatButton("Pick Any .xlsx...", Color.FromArgb(71, 85, 105), Color.White, new Size(146, 27));
        btnPickSavingsFile.Location = new Point(882, 66);

        lblSavingsDetectedInfo = new Label
        {
            Text = "Scans subfolders (01 - January .. 12 - December) automatically and selects the newest monthly Batam tracker.",
            Location = new Point(16, 106),
            Size = new Size(1010, 30),
            Font = new Font("Segoe UI", 8.6F, FontStyle.Bold),
            ForeColor = Color.FromArgb(5, 150, 105)
        };

        grpFolder.Controls.AddRange(new Control[]
        {
            lblRoot, txtSavingsRootFolder, btnBrowseSavingsFolder, btnAutoDetectSavings,
            btnScanSavingsFiles, lblFile, cboSavingsMonthlyFiles, btnPickSavingsFile, lblSavingsDetectedInfo
        });

        // Group 2: Direct SharePoint URL (Changes Monthly)
        var grpUrl = new GroupBox
        {
            Text = "Option 2: Direct Monthly SharePoint Link (Paste January / February / ... / December URL)",
            Location = new Point(20, 170),
            Size = new Size(1050, 92),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
        };

        var lblUrl = new Label { Text = "SharePoint URL:", Location = new Point(16, 33), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        txtSavingsSharePointUrl = new TextBox { Location = new Point(125, 29), Size = new Size(904, 25), Font = new Font("Segoe UI", 8.8F) };
        var lblUrlHint = new Label
        {
            Text = "Note: Uses Windows SSO download (?download=1). If SharePoint MFA blocks non-browser download, click 'Sync' once in SharePoint and use Option 1 above.",
            Location = new Point(16, 62),
            Size = new Size(1010, 22),
            Font = new Font("Segoe UI", 8.2F, FontStyle.Italic),
            ForeColor = Color.FromArgb(100, 116, 139)
        };
        grpUrl.Controls.AddRange(new Control[] { lblUrl, txtSavingsSharePointUrl, lblUrlHint });

        // Action Bar
        btnSyncSavingsExcel = CreateFlatButton("▶  Sync Selected / Latest Excel", Color.FromArgb(5, 150, 105), Color.White, new Size(255, 42));
        btnSyncSavingsExcel.Location = new Point(20, 278);

        btnSyncSavingsUrl = CreateFlatButton("🌐  Sync from SharePoint URL", Color.FromArgb(37, 99, 235), Color.White, new Size(235, 42));
        btnSyncSavingsUrl.Location = new Point(288, 278);

        btnSaveSavingsConfig = CreateFlatButton("💾  Save Paths", Color.FromArgb(15, 23, 42), Color.White, new Size(145, 42));
        btnSaveSavingsConfig.Location = new Point(536, 278);

        btnVerifySavingsTables = CreateFlatButton("🔍  Verify Savings Tables", Color.FromArgb(71, 85, 105), Color.White, new Size(205, 42));
        btnVerifySavingsTables.Location = new Point(694, 278);

        tabSavingsTracker.Controls.AddRange(new Control[]
        {
            grpFolder, grpUrl, btnSyncSavingsExcel, btnSyncSavingsUrl, btnSaveSavingsConfig, btnVerifySavingsTables
        });
    }

    private void BuildConnectionsTab()
    {
        var grpConn = new GroupBox { Text = "Configured Database Endpoints (appsettings.json)", Location = new Point(20, 16), Size = new Size(560, 210), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
        var lblEndpoints = new Label
        {
            Text = "1. Destination (CI_LSS):  BTMSQL01\\DIGITMONT_DEV  (CI_Hub_User)\n\n" +
                   "2. Source MLS:            ETCBTMA03\\DIGITMONT → digimon_lighting\n\n" +
                   "3. Source OPTIC:          ETCBTMA03\\DIGITMONT → digimon_vision\n\n" +
                   "4. Source AIS:            ETCBTMSQL01\\DIGITMONT → dbDigitmontDetection\n\n" +
                   "5. Source HR BTMTime:     ETCRESSQL02 → BTMTime (BTM_IT_RO)",
            Location = new Point(18, 30),
            Size = new Size(525, 165),
            Font = new Font("Consolas", 8.8F),
            ForeColor = Color.FromArgb(30, 41, 59)
        };
        grpConn.Controls.Add(lblEndpoints);

        var grpSched = new GroupBox { Text = "Daily Automated Full Sync Schedule", Location = new Point(600, 16), Size = new Size(380, 210), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
        chkScheduleEnabled = new CheckBox { Text = "Enable Daily Full Sync Schedule", Checked = true, Location = new Point(18, 36), AutoSize = true, Font = new Font("Segoe UI", 9.2F) };
        var lblRunAt = new Label { Text = "Run daily at (24h):", Location = new Point(18, 78), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        nudHour = new NumericUpDown { Minimum = 0, Maximum = 23, Value = 6, Location = new Point(145, 74), Width = 58, Font = new Font("Segoe UI", 9F) };
        var lblColon = new Label { Text = ":", Location = new Point(208, 78), AutoSize = true, Font = new Font("Segoe UI", 10F, FontStyle.Bold) };
        nudMinute = new NumericUpDown { Minimum = 0, Maximum = 59, Value = 0, Location = new Point(222, 74), Width = 58, Font = new Font("Segoe UI", 9F) };
        var lblTip = new Label
        {
            Text = "Tip: Minimize to System Tray to keep daily & hourly schedules running in the background. Click 'Save Settings' to persist changes.",
            Location = new Point(18, 120),
            Size = new Size(342, 70),
            Font = new Font("Segoe UI", 8.5F),
            ForeColor = Color.FromArgb(100, 116, 139)
        };
        grpSched.Controls.AddRange(new Control[] { chkScheduleEnabled, lblRunAt, nudHour, lblColon, nudMinute, lblTip });

        btnTestConnections = CreateFlatButton("⚡  Test All 5 SQL Connections", Color.FromArgb(37, 99, 235), Color.White, new Size(245, 42));
        btnTestConnections.Location = new Point(20, 244);

        btnSaveSettings = CreateFlatButton("💾  Save Settings to appsettings.json", Color.FromArgb(5, 150, 105), Color.White, new Size(265, 42));
        btnSaveSettings.Location = new Point(280, 244);

        tabConnections.Controls.AddRange(new Control[] { grpConn, grpSched, btnTestConnections, btnSaveSettings });
    }

    private static Button CreateFlatButton(string text, Color backColor, Color foreColor, Size size)
    {
        var btn = new Button
        {
            Text = text,
            BackColor = backColor,
            ForeColor = foreColor,
            Size = size,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }
}
