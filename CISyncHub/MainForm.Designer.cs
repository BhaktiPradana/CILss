#nullable enable
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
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

    // Palette
    private static readonly Color BgCanvas = Color.FromArgb(244, 247, 251);
    private static readonly Color BgDark = Color.FromArgb(15, 23, 42);
    private static readonly Color BgCardDark = Color.FromArgb(30, 41, 59);
    private static readonly Color BorderLight = Color.FromArgb(226, 232, 240);
    private static readonly Color TextPrimary = Color.FromArgb(15, 23, 42);
    private static readonly Color TextMuted = Color.FromArgb(100, 116, 139);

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

    // Yield & Quality Tab Controls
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
    private Button btnRebuildQuality = null!;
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
    private ComboBox cboSavingsMonthlyFiles = null!;
    private Label lblSavingsDetectedInfo = null!;
    private Button btnBrowseSavingsFolder = null!;
    private Button btnAutoDetectSavings = null!;
    private Button btnScanSavingsFiles = null!;
    private Button btnPickSavingsFile = null!;
    private TextBox txtSavingsSharePointUrl = null!;
    private Button btnSyncSavingsExcel = null!;
    private Button btnSyncSavingsUrl = null!;
    private Button btnSaveSavingsConfig = null!;
    private Button btnVerifySavingsTables = null!;

    // Connections & Schedule Tab Controls
    private CheckBox chkScheduleEnabled = null!;
    private NumericUpDown nudHour = null!;
    private NumericUpDown nudMinute = null!;
    private Button btnTestConnections = null!;
    private Button btnSaveSettings = null!;

    // Bottom Console & Status Controls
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

        Text = "CI Sync Hub · Excelitas Batam";
        ClientSize = new Size(1200, 820);
        MinimumSize = new Size(1060, 720);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = BgCanvas;
        Font = new Font("Segoe UI", 9F, FontStyle.Regular);
        DoubleBuffered = true;

        BuildHeader();
        BuildBottomConsole();
        BuildStatusStrip();
        BuildTabs();

        // Dock order: Fill first, then Bottom & Top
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
            BackColor = BgDark
        };

        // Gradient accent line under header
        headerAccentBar = new Panel { Dock = DockStyle.Bottom, Height = 3 };
        headerAccentBar.Paint += (s, e) =>
        {
            using var br = new LinearGradientBrush(headerAccentBar.ClientRectangle,
                Color.FromArgb(56, 189, 248), Color.FromArgb(16, 185, 129), 0f);
            e.Graphics.FillRectangle(br, headerAccentBar.ClientRectangle);
        };

        lblAppTitle = new Label
        {
            Text = "⚡ CI SYNC HUB",
            Font = new Font("Segoe UI", 15F, FontStyle.Bold),
            ForeColor = Color.White,
            AutoSize = true,
            Location = new Point(22, 13)
        };

        lblAppSubtitle = new Label
        {
            Text = "Live Data Pipelines · Digitmont · BTMTime · Demand · AMCI Savings",
            Font = new Font("Segoe UI", 8.8F, FontStyle.Regular),
            ForeColor = Color.FromArgb(148, 163, 184),
            AutoSize = true,
            Location = new Point(25, 43)
        };

        var headerRight = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 18, 18, 0)
        };

        lblGlobalBadge = new Label
        {
            Text = "● READY",
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(52, 211, 153),
            BackColor = BgCardDark,
            TextAlign = ContentAlignment.MiddleCenter,
            Size = new Size(106, 36),
            Margin = new Padding(0, 0, 10, 0)
        };
        ApplyRoundedRegion(lblGlobalBadge, 10);

        btnHeaderTestConn = CreatePillButton("⚡ Test DB", Color.FromArgb(37, 99, 235), Color.White, new Size(118, 36));
        btnHeaderTestConn.Margin = new Padding(0, 0, 10, 0);

        btnHeaderSyncAll = CreatePillButton("🚀 SYNC ALL MODULES", Color.FromArgb(16, 185, 129), Color.White, new Size(188, 36));
        btnHeaderSyncAll.Margin = new Padding(0);

        headerRight.Controls.AddRange(new Control[] { lblGlobalBadge, btnHeaderTestConn, btnHeaderSyncAll });
        topHeaderPanel.Controls.AddRange(new Control[] { headerRight, lblAppTitle, lblAppSubtitle, headerAccentBar });
    }

    private void BuildBottomConsole()
    {
        bottomPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 195,
            BackColor = BgDark
        };

        var logHeader = new Panel
        {
            Dock = DockStyle.Top,
            Height = 36,
            BackColor = BgCardDark
        };

        var lblLogTitle = new Label
        {
            Text = "🖥  LIVE ACTIVITY LOG",
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(148, 163, 184),
            AutoSize = true,
            Location = new Point(16, 10)
        };

        var logRight = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 6, 14, 0)
        };

        btnClearLog = CreatePillButton("Clear", Color.FromArgb(51, 65, 85), Color.White, new Size(66, 24), 7);
        btnClearLog.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
        btnClearLog.Margin = new Padding(0, 0, 6, 0);

        btnCopyLog = CreatePillButton("Copy", Color.FromArgb(51, 65, 85), Color.White, new Size(66, 24), 7);
        btnCopyLog.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
        btnCopyLog.Margin = new Padding(0, 0, 6, 0);

        btnSaveLog = CreatePillButton("Save Log", Color.FromArgb(59, 130, 246), Color.White, new Size(82, 24), 7);
        btnSaveLog.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
        btnSaveLog.Margin = new Padding(0);

        logRight.Controls.AddRange(new Control[] { btnClearLog, btnCopyLog, btnSaveLog });
        logHeader.Controls.AddRange(new Control[] { logRight, lblLogTitle });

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

        var logBody = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 8, 12, 8), BackColor = Color.FromArgb(11, 17, 32) };
        logBody.Controls.Add(txtLog);

        bottomPanel.Controls.Add(logBody);
        bottomPanel.Controls.Add(logHeader);
    }

    private void BuildStatusStrip()
    {
        statusStrip = new StatusStrip
        {
            BackColor = Color.White,
            SizingGrip = false,
            Padding = new Padding(12, 2, 12, 2)
        };
        statusLabel = new ToolStripStatusLabel
        {
            Text = "Ready · All 8 sync pipelines standing by",
            Spring = true,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.FromArgb(71, 85, 105),
            Font = new Font("Segoe UI", 8.6F)
        };
        statusProgressBar = new ToolStripProgressBar
        {
            Style = ProgressBarStyle.Marquee,
            MarqueeAnimationSpeed = 28,
            Visible = false,
            Width = 170
        };
        statusStrip.Items.AddRange(new ToolStripItem[] { statusLabel, statusProgressBar });
    }

    private void BuildTabs()
    {
        tabControl = new TabControl
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 9.2F, FontStyle.Regular),
            Padding = new Point(12, 7),
            ItemSize = new Size(0, 34)
        };

        tabDashboard = CreateTabPage("🚀 Control Center");
        tabYield = CreateTabPage("📈 Yield & Quality");
        tabEmployee = CreateTabPage("👥 Employees");
        tabIECycleTime = CreateTabPage("⚙️ IE & Machines");
        tabProcessQuantity = CreateTabPage("📦 Process Qty");
        tabLiveWip = CreateTabPage("🏭 Live WIP");
        tabWeeklyDemand = CreateTabPage("📅 Demand ZV28");
        tabSavingsTracker = CreateTabPage("💰 Savings");
        tabConnections = CreateTabPage("🔌 Connections");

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

    private static TabPage CreateTabPage(string title) => new(title)
    {
        BackColor = BgCanvas,
        Padding = new Padding(14, 12, 14, 10),
        AutoScroll = true
    };

    private void BuildDashboardTab()
    {
        // Modern Hero Banner (single Sync All CTA lives in the top header bar)
        var banner = CreateRoundedCard(BgCardDark, Color.FromArgb(51, 65, 85), 14);
        banner.Dock = DockStyle.Top;
        banner.Height = 92;
        banner.Padding = new Padding(18, 12, 16, 12);

        var lblBannerTitle = new Label
        {
            Text = "⚡ Automation & Pipeline Control Center",
            Font = new Font("Segoe UI", 11.5F, FontStyle.Bold),
            ForeColor = Color.White,
            AutoSize = true,
            Location = new Point(20, 12)
        };

        var lblBannerDesc = new Label
        {
            Text = "Use 🚀 SYNC ALL MODULES in the top bar for a full 8-module run, or trigger individual pipelines below.",
            Font = new Font("Segoe UI", 8.6F, FontStyle.Regular),
            ForeColor = Color.FromArgb(148, 163, 184),
            AutoSize = true,
            Location = new Point(20, 36)
        };

        chkAutoScheduleDash = new CheckBox
        {
            Text = "⏰ Daily Auto-Sync (06:00)",
            Checked = true,
            AutoSize = true,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(125, 211, 252),
            Location = new Point(20, 60)
        };

        chkAutoWipDash = new CheckBox
        {
            Text = "🔄 Live WIP (60m)",
            Checked = true,
            AutoSize = true,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(94, 234, 212),
            Location = new Point(215, 60)
        };

        lblDashScheduleSummary = new Label
        {
            Text = "Next Daily: 06:00 | Next WIP: +60m",
            Font = new Font("Segoe UI", 8.2F, FontStyle.Regular),
            ForeColor = Color.FromArgb(203, 213, 225),
            AutoSize = true,
            Location = new Point(365, 62)
        };

        banner.Controls.AddRange(new Control[]
        {
            lblBannerTitle, lblBannerDesc, chkAutoScheduleDash, chkAutoWipDash, lblDashScheduleSummary
        });

        // 4x2 Module Cards Grid
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 2,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 10, 0, 0)
        };
        for (int c = 0; c < 4; c++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        for (int r = 0; r < 2; r++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));

        grid.Controls.Add(CreateModuleCard("01", "👥 Employee Master", "Active HR workforce roster", Color.FromArgb(59, 130, 246), out lblCardEmpStatus, out btnDashSyncEmployee, () => tabControl.SelectedTab = tabEmployee), 0, 0);
        grid.Controls.Add(CreateModuleCard("02", "🗂 Master Data", "Products, processes & devices", Color.FromArgb(139, 92, 246), out lblCardMasterStatus, out btnDashSyncMaster, () => tabControl.SelectedTab = tabIECycleTime), 1, 0);
        grid.Controls.Add(CreateModuleCard("03", "📈 Yield & Quality", "Daily yield + 2026 monthly quality", Color.FromArgb(6, 182, 212), out lblCardYieldStatus, out btnDashSyncYield, () => tabControl.SelectedTab = tabYield), 2, 0);
        grid.Controls.Add(CreateModuleCard("04", "⚙️ IE & Machines", "Cycle times & machine matrix", Color.FromArgb(99, 102, 241), out lblCardIEStatus, out btnDashSyncIECycle, () => tabControl.SelectedTab = tabIECycleTime), 3, 0);

        grid.Controls.Add(CreateModuleCard("05", "📦 Process Qty", "Daily production output (QtyIn)", Color.FromArgb(245, 158, 11), out lblCardPQStatus, out btnDashSyncProcessQty, () => tabControl.SelectedTab = tabProcessQuantity), 0, 1);
        grid.Controls.Add(CreateModuleCard("06", "🏭 Live WIP", "Shopfloor lots & WIP Max alerts", Color.FromArgb(20, 184, 166), out lblCardWipStatus, out btnDashSyncLiveWip, () => tabControl.SelectedTab = tabLiveWip), 1, 1);
        grid.Controls.Add(CreateModuleCard("07", "📅 Demand ZV28", "Weekly demand & WIP bounds", Color.FromArgb(249, 115, 22), out lblCardDemandStatus, out btnDashSyncDemand, () => tabControl.SelectedTab = tabWeeklyDemand), 2, 1);
        grid.Controls.Add(CreateModuleCard("08", "💰 AMCI Savings", "Monthly Excel / SharePoint tracker", Color.FromArgb(16, 185, 129), out lblCardSavingsStatus, out btnDashSyncSavings, () => tabControl.SelectedTab = tabSavingsTracker), 3, 1);

        tabDashboard.Controls.Add(grid);
        tabDashboard.Controls.Add(banner);
    }

    private Panel CreateModuleCard(string num, string title, string subtitle, Color accent, out Label statusLbl, out Button syncBtn, Action openTabAction)
    {
        var card = CreateRoundedCard(Color.White, BorderLight, 14);
        card.Dock = DockStyle.Fill;
        card.Margin = new Padding(6);
        card.Padding = new Padding(14, 12, 14, 10);

        var topAccent = new Panel { Dock = DockStyle.Top, Height = 4, BackColor = accent };

        var badge = new Label
        {
            Text = num,
            Font = new Font("Segoe UI", 7.8F, FontStyle.Bold),
            ForeColor = accent,
            BackColor = Color.FromArgb(241, 245, 249),
            TextAlign = ContentAlignment.MiddleCenter,
            Size = new Size(30, 20),
            Location = new Point(14, 14)
        };
        ApplyRoundedRegion(badge, 6);

        var lblTitle = new Label
        {
            Text = title,
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            ForeColor = TextPrimary,
            Location = new Point(50, 14),
            AutoSize = true
        };

        var lblSub = new Label
        {
            Text = subtitle,
            Font = new Font("Segoe UI", 8.2F, FontStyle.Regular),
            ForeColor = TextMuted,
            Location = new Point(14, 42),
            AutoSize = true
        };

        statusLbl = new Label
        {
            Text = "● Ready",
            Font = new Font("Segoe UI", 8.3F, FontStyle.Bold),
            ForeColor = Color.FromArgb(71, 85, 105),
            Location = new Point(14, 68),
            Size = new Size(240, 32),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };

        // Responsive footer bar using TableLayoutPanel so buttons never clip
        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 38,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 4, 0, 0)
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55F));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45F));

        syncBtn = CreatePillButton("▶ Sync", accent, Color.White, new Size(100, 30), 8);
        syncBtn.Font = new Font("Segoe UI", 8.6F, FontStyle.Bold);
        syncBtn.Dock = DockStyle.Fill;
        syncBtn.Margin = new Padding(0, 0, 5, 0);

        var openBtn = CreatePillButton("⚙ Setup", Color.FromArgb(241, 245, 249), TextPrimary, new Size(90, 30), 8);
        openBtn.Font = new Font("Segoe UI Semibold", 8.3F, FontStyle.Regular);
        openBtn.Dock = DockStyle.Fill;
        openBtn.Margin = new Padding(5, 0, 0, 0);
        openBtn.Click += (s, e) => openTabAction();

        footer.Controls.Add(syncBtn, 0, 0);
        footer.Controls.Add(openBtn, 1, 0);

        card.Controls.AddRange(new Control[] { badge, lblTitle, lblSub, statusLbl, footer, topAccent });
        return card;
    }

    private void BuildYieldTab()
    {
        var secSrc = CreateSectionCard("Source Divisions", "Select production divisions to include in Yield & Quality sync.", 16, 12, 480, 108);
        chkMLS = new CheckBox { Text = "MLS (Lighting)", Checked = true, Location = new Point(18, 56), AutoSize = true };
        chkOptic = new CheckBox { Text = "OPTIC (Vision)", Checked = true, Location = new Point(170, 56), AutoSize = true };
        chkAIS = new CheckBox { Text = "AIS (Detection)", Checked = true, Location = new Point(320, 56), AutoSize = true };
        secSrc.Controls.AddRange(new Control[] { chkMLS, chkOptic, chkAIS });

        var secDate = CreateSectionCard("Daily Yield Date Window", "Monthly Quality (Yield/Rework/Reclaim) automatically syncs 2026 → current month.", 16, 134, 920, 134);
        rbToday = new RadioButton { Text = "Today", Location = new Point(18, 54), AutoSize = true };
        rbYesterday = new RadioButton { Text = "Yesterday", Location = new Point(110, 54), AutoSize = true };
        rbLast7Days = new RadioButton { Text = "Last 7 Days", Checked = true, Location = new Point(215, 54), AutoSize = true };
        rbLast30Days = new RadioButton { Text = "Last 30 Days", Location = new Point(335, 54), AutoSize = true };
        rbAllTime = new RadioButton { Text = "All Time", Location = new Point(460, 54), AutoSize = true };
        rbCustom = new RadioButton { Text = "Custom:", Location = new Point(18, 90), AutoSize = true };
        dtpFrom = new DateTimePicker { Location = new Point(110, 88), Width = 140, Format = DateTimePickerFormat.Short, Enabled = false };
        var lblTo = new Label { Text = "→", Location = new Point(260, 91), AutoSize = true };
        dtpTo = new DateTimePicker { Location = new Point(284, 88), Width = 140, Format = DateTimePickerFormat.Short, Enabled = false };
        secDate.Controls.AddRange(new Control[] { rbToday, rbYesterday, rbLast7Days, rbLast30Days, rbAllTime, rbCustom, dtpFrom, lblTo, dtpTo });

        btnSyncYield = CreatePillButton("▶  Sync Yield & Monthly Quality", Color.FromArgb(6, 182, 212), Color.White, new Size(245, 42));
        btnSyncYield.Location = new Point(16, 286);
        btnRebuildQuality = CreatePillButton("🔄 Rebuild Quality (2026 → Now)", Color.FromArgb(79, 70, 229), Color.White, new Size(240, 42));
        btnRebuildQuality.Location = new Point(274, 286);
        btnVerifyYieldTable = CreatePillButton("🔍 Verify Tables", Color.FromArgb(71, 85, 105), Color.White, new Size(155, 42));
        btnVerifyYieldTable.Location = new Point(528, 286);

        tabYield.Controls.AddRange(new Control[] { secSrc, secDate, btnSyncYield, btnRebuildQuality, btnVerifyYieldTable });
    }

    private void BuildEmployeeTab()
    {
        var sec = CreateSectionCard("Active Employee Roster Sync", "Synchronizes active workforce from BTMTime HR system.", 16, 12, 920, 152);
        var lblInfo = new Label
        {
            Text = "• Filters active employees only (TERMINATION_STATUS = AC / active).\n" +
                   "• Automatically trims whitespace and deduplicates employee IDs.\n" +
                   "• Used by Live Capacity & Capacity Device Simulator for headcount calculations.",
            Location = new Point(18, 56),
            Size = new Size(880, 78),
            ForeColor = Color.FromArgb(51, 65, 85)
        };
        sec.Controls.Add(lblInfo);

        btnSyncEmployee = CreatePillButton("▶  Sync Active Employees", Color.FromArgb(59, 130, 246), Color.White, new Size(230, 42));
        btnSyncEmployee.Location = new Point(16, 182);
        btnVerifyEmpTable = CreatePillButton("🔍 Verify Table", Color.FromArgb(71, 85, 105), Color.White, new Size(165, 42));
        btnVerifyEmpTable.Location = new Point(260, 182);

        tabEmployee.Controls.AddRange(new Control[] { sec, btnSyncEmployee, btnVerifyEmpTable });
    }

    private void BuildIECycleTab()
    {
        var secSrc = CreateSectionCard("Source Divisions", "Master Data, IE Cycle Time & Machine Matrix across divisions.", 16, 12, 480, 108);
        chkMlsIE = new CheckBox { Text = "MLS (Lighting)", Checked = true, Location = new Point(18, 56), AutoSize = true };
        chkOpticIE = new CheckBox { Text = "OPTIC (Vision)", Checked = true, Location = new Point(170, 56), AutoSize = true };
        chkAisIE = new CheckBox { Text = "AIS (Detection)", Checked = true, Location = new Point(320, 56), AutoSize = true };
        secSrc.Controls.AddRange(new Control[] { chkMlsIE, chkOpticIE, chkAisIE });

        var secInfo = CreateSectionCard("Included Datasets", "Auto-detects schema differences across AIS, MLS & OPTIC.", 16, 134, 920, 118);
        var lbl = new Label
        {
            Text = "• Master Data: Products, Process Groups, Processes, Device Routings & Workgroups\n" +
                   "• IE Cycle Time: Standard cycle time headers per device & process\n" +
                   "• Machine Matrix: Workcell mappings, active machines & machine-process assignments",
            Location = new Point(18, 54),
            Size = new Size(880, 56),
            ForeColor = Color.FromArgb(51, 65, 85)
        };
        secInfo.Controls.Add(lbl);

        btnSyncMasterOnly = CreatePillButton("▶  Sync Master Only", Color.FromArgb(139, 92, 246), Color.White, new Size(195, 42));
        btnSyncMasterOnly.Location = new Point(16, 270);
        btnSyncIECycle = CreatePillButton("▶  Sync Master + IE & Machines", Color.FromArgb(99, 102, 241), Color.White, new Size(255, 42));
        btnSyncIECycle.Location = new Point(224, 270);
        btnVerifyIECycleTable = CreatePillButton("🔍 Verify Tables", Color.FromArgb(71, 85, 105), Color.White, new Size(155, 42));
        btnVerifyIECycleTable.Location = new Point(492, 270);

        tabIECycleTime.Controls.AddRange(new Control[] { secSrc, secInfo, btnSyncMasterOnly, btnSyncIECycle, btnVerifyIECycleTable });
    }

    private void BuildProcessQtyTab()
    {
        var secSrc = CreateSectionCard("Source Divisions", "Daily accumulated production throughput (QtyIn & QtyOut).", 16, 12, 480, 108);
        chkMlsPQ = new CheckBox { Text = "MLS (Lighting)", Checked = true, Location = new Point(18, 56), AutoSize = true };
        chkOpticPQ = new CheckBox { Text = "OPTIC (Vision)", Checked = true, Location = new Point(170, 56), AutoSize = true };
        chkAisPQ = new CheckBox { Text = "AIS (Detection)", Checked = true, Location = new Point(320, 56), AutoSize = true };
        secSrc.Controls.AddRange(new Control[] { chkMlsPQ, chkOpticPQ, chkAisPQ });

        var secDate = CreateSectionCard("Production Date Range", "Aggregates daily machine output per DeviceCode & ProcCode.", 16, 134, 920, 134);
        rbTodayPQ = new RadioButton { Text = "Today", Location = new Point(18, 54), AutoSize = true };
        rbYesterdayPQ = new RadioButton { Text = "Yesterday", Location = new Point(110, 54), AutoSize = true };
        rbLast7DaysPQ = new RadioButton { Text = "Last 7 Days", Checked = true, Location = new Point(215, 54), AutoSize = true };
        rbLast30DaysPQ = new RadioButton { Text = "Last 30 Days", Location = new Point(335, 54), AutoSize = true };
        rbAllTimePQ = new RadioButton { Text = "All Time (Mass Copy)", Location = new Point(460, 54), AutoSize = true };
        rbCustomPQ = new RadioButton { Text = "Custom:", Location = new Point(18, 90), AutoSize = true };
        dtpFromPQ = new DateTimePicker { Location = new Point(110, 88), Width = 140, Format = DateTimePickerFormat.Short, Enabled = false };
        var lblTo = new Label { Text = "→", Location = new Point(260, 91), AutoSize = true };
        dtpToPQ = new DateTimePicker { Location = new Point(284, 88), Width = 140, Format = DateTimePickerFormat.Short, Enabled = false };
        secDate.Controls.AddRange(new Control[] { rbTodayPQ, rbYesterdayPQ, rbLast7DaysPQ, rbLast30DaysPQ, rbAllTimePQ, rbCustomPQ, dtpFromPQ, lblTo, dtpToPQ });

        btnSyncProcessQty = CreatePillButton("▶  Sync Process Quantity", Color.FromArgb(245, 158, 11), Color.White, new Size(230, 42));
        btnSyncProcessQty.Location = new Point(16, 286);
        btnVerifyProcessQtyTable = CreatePillButton("🔍 Verify Table", Color.FromArgb(71, 85, 105), Color.White, new Size(165, 42));
        btnVerifyProcessQtyTable.Location = new Point(260, 286);

        tabProcessQuantity.Controls.AddRange(new Control[] { secSrc, secDate, btnSyncProcessQty, btnVerifyProcessQtyTable });
    }

    private void BuildLiveWipTab()
    {
        var secSrc = CreateSectionCard("Source Divisions", "Live shopfloor WIP tracking (TRIN / TROT / HOLD).", 16, 12, 460, 114);
        chkMlsWip = new CheckBox { Text = "MLS", Checked = true, Location = new Point(18, 60), AutoSize = true };
        chkOpticWip = new CheckBox { Text = "OPTIC", Checked = true, Location = new Point(130, 60), AutoSize = true };
        chkAisWip = new CheckBox { Text = "AIS", Checked = true, Location = new Point(250, 60), AutoSize = true };
        secSrc.Controls.AddRange(new Control[] { chkMlsWip, chkOpticWip, chkAisWip });

        var secAuto = CreateSectionCard("Hourly Auto-Sync", "Keeps 3D Shopfloor & WIP Max alerts fresh automatically.", 492, 12, 444, 114);
        chkLiveWipAuto = new CheckBox { Text = "Auto-sync every", Checked = true, Location = new Point(18, 56), AutoSize = true };
        nudLiveWipInterval = new NumericUpDown { Minimum = 5, Maximum = 240, Value = 60, Location = new Point(150, 54), Width = 62 };
        var lblMin = new Label { Text = "min", Location = new Point(218, 57), AutoSize = true };
        lblLiveWipStatus = new Label { Text = "Next auto-run: scheduled", Location = new Point(18, 84), AutoSize = true, Font = new Font("Segoe UI", 8.3F, FontStyle.Bold), ForeColor = Color.FromArgb(13, 148, 136) };
        secAuto.Controls.AddRange(new Control[] { chkLiveWipAuto, nudLiveWipInterval, lblMin, lblLiveWipStatus });

        var secInfo = CreateSectionCard("WIP Rules & Alert Engine", "Replace-mode per lot with permanent WIP Max alert logging.", 16, 140, 920, 110);
        var lblInfo = new Label
        {
            Text = "• TRIN = Running in machine (CurrentProcess) · TROT = Waiting on rack (NextProcess) · HOLD = Blocked\n" +
                   "• Automatically evaluates WIP Actual > WIP Max and archives alert history every cycle.",
            Location = new Point(18, 54),
            Size = new Size(880, 48),
            ForeColor = Color.FromArgb(51, 65, 85)
        };
        secInfo.Controls.Add(lblInfo);

        btnSyncLiveWip = CreatePillButton("▶  Sync Live WIP Now", Color.FromArgb(20, 184, 166), Color.White, new Size(215, 42));
        btnSyncLiveWip.Location = new Point(16, 268);
        btnVerifyLiveWipTable = CreatePillButton("🔍 Verify Tables", Color.FromArgb(71, 85, 105), Color.White, new Size(165, 42));
        btnVerifyLiveWipTable.Location = new Point(244, 268);

        tabLiveWip.Controls.AddRange(new Control[] { secSrc, secAuto, secInfo, btnSyncLiveWip, btnVerifyLiveWipTable });
    }

    private void BuildWeeklyDemandTab()
    {
        var sec = CreateSectionCard("ZV28 Weekly Demand Source", "Auto-detects the latest ZV28*.xlsx snapshot in the configured folder.", 16, 12, 960, 142);
        var lblF = new Label { Text = "Folder:", Location = new Point(18, 58), AutoSize = true };
        txtZv28Folder = new TextBox { Location = new Point(82, 54), Size = new Size(575, 25) };
        btnBrowseZv28Folder = CreatePillButton("Browse Folder", Color.FromArgb(59, 130, 246), Color.White, new Size(125, 29), 7);
        btnBrowseZv28Folder.Location = new Point(668, 52);
        btnBrowseZv28File = CreatePillButton("Pick .xlsx File", Color.FromArgb(71, 85, 105), Color.White, new Size(125, 29), 7);
        btnBrowseZv28File.Location = new Point(802, 52);
        lblZv28DetectedFile = new Label
        {
            Text = "Scanning folder...",
            Location = new Point(18, 96),
            Size = new Size(910, 28),
            Font = new Font("Segoe UI", 8.8F, FontStyle.Bold),
            ForeColor = Color.FromArgb(14, 116, 144)
        };
        sec.Controls.AddRange(new Control[] { lblF, txtZv28Folder, btnBrowseZv28Folder, btnBrowseZv28File, lblZv28DetectedFile });

        var secInfo = CreateSectionCard("Auto Calculations", "Updates weekly demand, daily rate & dynamic WIP thresholds.", 16, 168, 960, 98);
        var lblInfo = new Label
        {
            Text = "• DemandPerDay = DemandPerWeek / 6   ·   WipMin = DemandPerDay × 30%   ·   WipMax = WipMin × 2",
            Location = new Point(18, 54),
            Size = new Size(910, 30),
            ForeColor = Color.FromArgb(51, 65, 85)
        };
        secInfo.Controls.Add(lblInfo);

        btnSyncWeeklyDemand = CreatePillButton("▶  Sync Weekly Demand", Color.FromArgb(249, 115, 22), Color.White, new Size(225, 42));
        btnSyncWeeklyDemand.Location = new Point(16, 284);
        btnVerifyWeeklyDemandTable = CreatePillButton("🔍 Verify Table", Color.FromArgb(71, 85, 105), Color.White, new Size(165, 42));
        btnVerifyWeeklyDemandTable.Location = new Point(254, 284);

        tabWeeklyDemand.Controls.AddRange(new Control[] { sec, secInfo, btnSyncWeeklyDemand, btnVerifyWeeklyDemandTable });
    }

    private void BuildSavingsTrackerTab()
    {
        var secFolder = CreateSectionCard("Option 1 · Local / OneDrive Monthly Folder (Recommended)", "Fast async scan for monthly Batam Savings Tracker workbooks.", 16, 12, 1040, 158);
        var lblRoot = new Label { Text = "Root Folder:", Location = new Point(18, 56), AutoSize = true };
        txtSavingsRootFolder = new TextBox { Location = new Point(110, 52), Size = new Size(555, 25) };
        btnBrowseSavingsFolder = CreatePillButton("Browse Root", Color.FromArgb(59, 130, 246), Color.White, new Size(112, 29), 7);
        btnBrowseSavingsFolder.Location = new Point(675, 50);
        btnAutoDetectSavings = CreatePillButton("Auto-Detect", Color.FromArgb(20, 184, 166), Color.White, new Size(108, 29), 7);
        btnAutoDetectSavings.Location = new Point(795, 50);
        btnScanSavingsFiles = CreatePillButton("Scan Months", Color.FromArgb(71, 85, 105), Color.White, new Size(112, 29), 7);
        btnScanSavingsFiles.Location = new Point(911, 50);

        var lblFile = new Label { Text = "Monthly File:", Location = new Point(18, 92), AutoSize = true };
        cboSavingsMonthlyFiles = new ComboBox
        {
            Location = new Point(110, 88),
            Size = new Size(760, 25),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        btnPickSavingsFile = CreatePillButton("Pick Any .xlsx", Color.FromArgb(71, 85, 105), Color.White, new Size(143, 29), 7);
        btnPickSavingsFile.Location = new Point(880, 86);

        lblSavingsDetectedInfo = new Label
        {
            Text = "Ready · Pick a folder, auto-detect OneDrive, or choose a specific .xlsx file.",
            Location = new Point(18, 124),
            Size = new Size(1000, 24),
            Font = new Font("Segoe UI", 8.6F, FontStyle.Bold),
            ForeColor = Color.FromArgb(5, 150, 105)
        };

        secFolder.Controls.AddRange(new Control[]
        {
            lblRoot, txtSavingsRootFolder, btnBrowseSavingsFolder, btnAutoDetectSavings,
            btnScanSavingsFiles, lblFile, cboSavingsMonthlyFiles, btnPickSavingsFile, lblSavingsDetectedInfo
        });

        var secUrl = CreateSectionCard("Option 2 · SharePoint URL (Folder or File · 5-min timeout)", "Auto-maps synced OneDrive first; falls back to browser SSO download watcher (5 min).", 16, 182, 1040, 104);
        var lblUrl = new Label { Text = "SharePoint URL:", Location = new Point(18, 58), AutoSize = true };
        txtSavingsSharePointUrl = new TextBox { Location = new Point(126, 54), Size = new Size(896, 25) };
        secUrl.Controls.AddRange(new Control[] { lblUrl, txtSavingsSharePointUrl });

        btnSyncSavingsExcel = CreatePillButton("▶  Sync Selected Excel", Color.FromArgb(16, 185, 129), Color.White, new Size(215, 42));
        btnSyncSavingsExcel.Location = new Point(16, 302);
        btnSyncSavingsUrl = CreatePillButton("🌐  Sync from SharePoint URL", Color.FromArgb(59, 130, 246), Color.White, new Size(235, 42));
        btnSyncSavingsUrl.Location = new Point(244, 302);
        btnSaveSavingsConfig = CreatePillButton("💾  Save Paths", BgDark, Color.White, new Size(140, 42));
        btnSaveSavingsConfig.Location = new Point(492, 302);
        btnVerifySavingsTables = CreatePillButton("🔍 Verify Tables", Color.FromArgb(71, 85, 105), Color.White, new Size(155, 42));
        btnVerifySavingsTables.Location = new Point(646, 302);

        tabSavingsTracker.Controls.AddRange(new Control[]
        {
            secFolder, secUrl, btnSyncSavingsExcel, btnSyncSavingsUrl, btnSaveSavingsConfig, btnVerifySavingsTables
        });
    }

    private void BuildConnectionsTab()
    {
        var secConn = CreateSectionCard("Configured SQL Endpoints", "Loaded from appsettings.json.", 16, 12, 540, 224);
        var lblEndpoints = new Label
        {
            Text = "1. Destination (CI_LSS):  BTMSQL01\\DIGITMONT_DEV\n\n" +
                   "2. Source MLS:            ETCBTMA03\\DIGITMONT → digimon_lighting\n\n" +
                   "3. Source OPTIC:          ETCBTMA03\\DIGITMONT → digimon_vision\n\n" +
                   "4. Source AIS:            ETCBTMSQL01\\DIGITMONT → dbDigitmontDetection\n\n" +
                   "5. Source HR BTMTime:     ETCRESSQL02 → BTMTime",
            Location = new Point(18, 56),
            Size = new Size(500, 152),
            Font = new Font("Consolas", 8.8F),
            ForeColor = Color.FromArgb(30, 41, 59)
        };
        secConn.Controls.Add(lblEndpoints);

        var secSched = CreateSectionCard("Daily Automation Schedule", "Runs Full Sync automatically while minimized to tray.", 574, 12, 410, 224);
        chkScheduleEnabled = new CheckBox { Text = "Enable Daily Full Sync", Checked = true, Location = new Point(18, 58), AutoSize = true, Font = new Font("Segoe UI", 9.2F, FontStyle.Bold) };
        var lblTime = new Label { Text = "Run time (24h):", Location = new Point(18, 96), AutoSize = true };
        nudHour = new NumericUpDown { Minimum = 0, Maximum = 23, Value = 6, Location = new Point(132, 93), Width = 58 };
        var lblColon = new Label { Text = ":", Location = new Point(195, 96), AutoSize = true, Font = new Font("Segoe UI", 10F, FontStyle.Bold) };
        nudMinute = new NumericUpDown { Minimum = 0, Maximum = 59, Value = 0, Location = new Point(208, 93), Width = 58 };
        var lblHint = new Label
        {
            Text = "Tip: Closing the window minimizes CI Sync Hub to the system tray so daily & hourly WIP syncs keep running quietly.",
            Location = new Point(18, 134),
            Size = new Size(370, 68),
            Font = new Font("Segoe UI", 8.4F, FontStyle.Italic),
            ForeColor = TextMuted
        };
        secSched.Controls.AddRange(new Control[] { chkScheduleEnabled, lblTime, nudHour, lblColon, nudMinute, lblHint });

        btnTestConnections = CreatePillButton("⚡  Test All 5 Connections", Color.FromArgb(59, 130, 246), Color.White, new Size(220, 42));
        btnTestConnections.Location = new Point(16, 254);
        btnSaveSettings = CreatePillButton("💾  Save Settings", Color.FromArgb(16, 185, 129), Color.White, new Size(195, 42));
        btnSaveSettings.Location = new Point(250, 254);

        tabConnections.Controls.AddRange(new Control[] { secConn, secSched, btnTestConnections, btnSaveSettings });
    }

    // Modern rounded white section card (replaces legacy GroupBox)
    private static Panel CreateSectionCard(string title, string subtitle, int x, int y, int w, int h)
    {
        var p = CreateRoundedCard(Color.White, BorderLight, 14);
        p.Location = new Point(x, y);
        p.Size = new Size(w, h);

        var lblT = new Label
        {
            Text = title,
            Font = new Font("Segoe UI", 9.8F, FontStyle.Bold),
            ForeColor = TextPrimary,
            AutoSize = true,
            Location = new Point(18, 12)
        };
        var lblS = new Label
        {
            Text = subtitle,
            Font = new Font("Segoe UI", 8.2F, FontStyle.Regular),
            ForeColor = TextMuted,
            AutoSize = true,
            Location = new Point(18, 32)
        };
        p.Controls.AddRange(new Control[] { lblT, lblS });
        return p;
    }

    private static Panel CreateRoundedCard(Color fill, Color border, int radius)
    {
        var p = new Panel { BackColor = fill };
        p.Paint += (s, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, p.Width - 1, p.Height - 1);
            using var path = BuildRoundPath(rect, radius);
            using var pen = new Pen(border, 1f);
            e.Graphics.DrawPath(pen, path);
        };
        p.Resize += (s, e) => ApplyRoundedRegion(p, radius);
        return p;
    }

    private static Button CreatePillButton(string text, Color backColor, Color foreColor, Size size, int radius = 10)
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
        btn.FlatAppearance.MouseOverBackColor = ControlPaint.Dark(backColor, 0.08f);
        btn.Resize += (s, e) => ApplyRoundedRegion(btn, radius);
        ApplyRoundedRegion(btn, radius);
        return btn;
    }

    private static void ApplyRoundedRegion(Control c, int radius)
    {
        if (c.Width <= 2 || c.Height <= 2) return;
        using var path = BuildRoundPath(new Rectangle(0, 0, c.Width, c.Height), radius);
        c.Region = new Region(path);
    }

    private static GraphicsPath BuildRoundPath(Rectangle r, int radius)
    {
        int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
