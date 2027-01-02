using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using CISyncHub.Models;
using CISyncHub.Services;

namespace CISyncHub;

internal static class Program
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);
    private const int ATTACH_PARENT_PROCESS = -1;

    [DllImport("kernel32.dll")]
    private static extern bool AllocConsole();

    // Synchronous STA Main is required for WinForms COM dialogs (FolderBrowserDialog / OpenFileDialog)
    [STAThread]
    static int Main(string[] args)
    {
        bool runAll = args.Any(a => a.Equals("--sync-all", StringComparison.OrdinalIgnoreCase) || a.Equals("-all", StringComparison.OrdinalIgnoreCase));
        bool runYield = args.Any(a => a.Equals("--sync-yield", StringComparison.OrdinalIgnoreCase) || a.Equals("-yield", StringComparison.OrdinalIgnoreCase));
        bool runEmployee = args.Any(a => a.Equals("--sync-employee", StringComparison.OrdinalIgnoreCase) || a.Equals("-employee", StringComparison.OrdinalIgnoreCase));
        bool runDemand = args.Any(a => a.Equals("--sync-demand", StringComparison.OrdinalIgnoreCase) || a.Equals("-demand", StringComparison.OrdinalIgnoreCase));
        bool runWip = args.Any(a => a.Equals("--sync-wip", StringComparison.OrdinalIgnoreCase) || a.Equals("-wip", StringComparison.OrdinalIgnoreCase));
        bool runSavings = args.Any(a => a.Equals("--sync-savings", StringComparison.OrdinalIgnoreCase) || a.Equals("-savings", StringComparison.OrdinalIgnoreCase));
        bool runQuality = args.Any(a => a.Equals("--sync-quality", StringComparison.OrdinalIgnoreCase) || a.Equals("-quality", StringComparison.OrdinalIgnoreCase));
        bool runTest = args.Any(a => a.Equals("--test-conn", StringComparison.OrdinalIgnoreCase) || a.Equals("-test", StringComparison.OrdinalIgnoreCase));
        runYield |= runQuality;

        if (runAll || runYield || runEmployee || runDemand || runWip || runSavings || runTest)
        {
            if (!AttachConsole(ATTACH_PARENT_PROCESS))
                AllocConsole();

            Console.WriteLine();
            Console.WriteLine("============================================================");
            Console.WriteLine("   CI Sync Hub - Automated Headless Synchronization Runner");
            Console.WriteLine("============================================================");

            return RunHeadlessAsync(runAll, runYield, runEmployee, runDemand, runWip, runSavings, runTest, args)
                .GetAwaiter().GetResult();
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
    }

    private static async Task<int> RunHeadlessAsync(
        bool runAll, bool runYield, bool runEmployee, bool runDemand, bool runWip, bool runSavings, bool runTest, string[] args)
    {
        try
        {
            string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "appsettings.json");
            if (!File.Exists(configPath))
                configPath = Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json");

            string destConnStr = "Server=BTMSQL01\\DIGITMONT_DEV;Database=CI_LSS;User Id=CI_Hub_User;Password=CiHubB4tam@excelitas;TrustServerCertificate=True;";
            string sourceMLS = "Server=ETCBTMA03\\DIGITMONT;Database=digimon_lighting;Integrated Security=SSPI;TrustServerCertificate=True;";
            string sourceOptic = "Server=ETCBTMA03\\DIGITMONT;Database=digimon_vision;Integrated Security=SSPI;TrustServerCertificate=True;";
            string sourceAIS = "Server=ETCBTMSQL01\\DIGITMONT;Database=dbDigitmontDetection;Integrated Security=SSPI;TrustServerCertificate=True;";
            string sourceBTMTime = "Server=ETCRESSQL02;Database=BTMTime;User Id=BTM_IT_RO;Password=ITreadonly!;TrustServerCertificate=True;";
            string zv28Folder = @"C:\Users\Bhakti.Roesyadi\OneDrive - Excelitas Technologies Corp\Personal\5. Project\Capacity Planning\ZV28";
            string savingsFolder = @"C:\Users\Bhakti.Roesyadi\Excelitas Technologies Corp\AM - Master AMCI Project Saving Tracker\FY26";
            string savingsUrl = "";
            int daysBack = 7;

            if (File.Exists(configPath))
            {
                string json = File.ReadAllText(configPath);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.TryGetProperty("ConnectionStrings", out var conns))
                {
                    if (conns.TryGetProperty("Destination", out var pDest)) destConnStr = pDest.GetString() ?? destConnStr;
                    if (conns.TryGetProperty("Source_MLS", out var pMls)) sourceMLS = pMls.GetString() ?? sourceMLS;
                    if (conns.TryGetProperty("Source_OPTIC", out var pOpt)) sourceOptic = pOpt.GetString() ?? sourceOptic;
                    if (conns.TryGetProperty("Source_AIS", out var pAis)) sourceAIS = pAis.GetString() ?? sourceAIS;
                    if (conns.TryGetProperty("Source_BTMTime", out var pHr)) sourceBTMTime = pHr.GetString() ?? sourceBTMTime;
                }

                if (root.TryGetProperty("SyncSettings", out var sync))
                {
                    if (sync.TryGetProperty("DefaultDaysBack", out var pDays)) daysBack = pDays.GetInt32();
                    if (sync.TryGetProperty("Zv28FolderPath", out var pZv) && !string.IsNullOrWhiteSpace(pZv.GetString()))
                        zv28Folder = pZv.GetString()!;
                    if (sync.TryGetProperty("SavingsTrackerRootFolder", out var pSav) && !string.IsNullOrWhiteSpace(pSav.GetString()))
                        savingsFolder = pSav.GetString()!;
                    if (sync.TryGetProperty("SavingsTrackerSharePointUrl", out var pUrl) && !string.IsNullOrWhiteSpace(pUrl.GetString()))
                        savingsUrl = pUrl.GetString()!;
                }
            }

            string? customDest = args.FirstOrDefault(a => a.StartsWith("--dest=", StringComparison.OrdinalIgnoreCase))?[7..];
            if (!string.IsNullOrWhiteSpace(customDest)) destConnStr = customDest;

            void Logger(string msg) => Console.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {msg}");

            if (runTest)
            {
                var diag = new ConnectionDiagnosticService(Logger);
                Logger("Testing all connections...");
                bool okDest = await diag.TestConnectionAsync(destConnStr, "Destination (CI_LSS)");
                bool okMls = await diag.TestConnectionAsync(sourceMLS, "Source MLS");
                bool okOptic = await diag.TestConnectionAsync(sourceOptic, "Source OPTIC");
                bool okAis = await diag.TestConnectionAsync(sourceAIS, "Source AIS");
                bool okHr = await diag.TestConnectionAsync(sourceBTMTime, "Source HR BTMTime");
                return (okDest && okMls && okOptic && okAis && okHr) ? 0 : 1;
            }

            bool overallSuccess = true;

            var sources = new List<SyncSourceConfig>
            {
                new SyncSourceConfig { Key = "MLS", Name = "Digitmont MLS", Division = "MLS", ConnectionString = sourceMLS, ServerName = @"ETCBTMA03\DIGITMONT", DatabaseName = "digimon_lighting" },
                new SyncSourceConfig { Key = "OPTIC", Name = "Digitmont OPTIC", Division = "OPTIC", ConnectionString = sourceOptic, ServerName = @"ETCBTMA03\DIGITMONT", DatabaseName = "digimon_vision" },
                new SyncSourceConfig { Key = "AIS", Name = "Digitmont AIS", Division = "AIS", ConnectionString = sourceAIS, ServerName = @"ETCBTMSQL01\DIGITMONT", DatabaseName = "dbDigitmontDetection" }
            };

            if (runAll || runEmployee)
            {
                var empService = new EmployeeSyncService(destConnStr, Logger);
                await empService.EnsureDestinationTableExistsAsync();
                var empRes = await empService.SyncEmployeesAsync(sourceBTMTime);
                if (!empRes.Success) overallSuccess = false;
            }

            if (runAll)
            {
                var masterService = new MasterDataSyncService(destConnStr, Logger);
                var ieCycleService = new IECycleTimeSyncService(destConnStr, Logger);
                var machProcService = new MachinesProcessSyncService(destConnStr, Logger);
                await ieCycleService.EnsureDestinationTableExistsAsync();
                await machProcService.EnsureDestinationTableExistsAsync();

                foreach (var src in sources)
                {
                    var mRes = await masterService.SyncSourceAsync(src);
                    if (!mRes.Success) overallSuccess = false;
                    var ieRes = await ieCycleService.SyncSourceAsync(src);
                    if (!ieRes.Success) overallSuccess = false;
                    var mpRes = await machProcService.SyncSourceAsync(src);
                    if (!mpRes.Success) overallSuccess = false;
                }
            }

            if (runAll || runYield)
            {
                var yieldService = new YieldSyncService(destConnStr, Logger);
                await yieldService.EnsureDestinationTableExistsAsync();

                DateTime startDate = DateTime.Today.AddDays(-daysBack);
                DateTime endDate = DateTime.Today;

                foreach (var src in sources)
                {
                    var res = await yieldService.SyncSourceAsync(src, startDate, endDate);
                    if (!res.Success) overallSuccess = false;
                }

                // --quality-from=2026-01 forces rebuild from that month; default auto (backfill when empty)
                DateTime? qualityFrom = null;
                string? qFromArg = args.FirstOrDefault(a => a.StartsWith("--quality-from=", StringComparison.OrdinalIgnoreCase))?[15..];
                if (!string.IsNullOrWhiteSpace(qFromArg) && DateTime.TryParse(qFromArg + "-01", out var qf)) qualityFrom = qf;

                var qualityService = new QualityMonthlySyncService(destConnStr, Logger);
                await qualityService.EnsureDestinationTableExistsAsync();
                foreach (var src in sources)
                {
                    var qRes = await qualityService.SyncSourceAsync(src, qualityFrom);
                    if (!qRes.Success) overallSuccess = false;
                }
            }

            if (runAll)
            {
                var pqService = new ProcessQuantitySyncService(destConnStr, Logger);
                await pqService.EnsureDestinationTableExistsAsync();
                DateTime startDate = DateTime.Today.AddDays(-daysBack);
                DateTime endDate = DateTime.Today;
                foreach (var src in sources)
                {
                    var pqRes = await pqService.SyncSourceAsync(src, startDate, endDate);
                    if (!pqRes.Success) overallSuccess = false;
                }
            }

            if (runAll || runWip)
            {
                var wipService = new LiveWipSyncService(destConnStr, Logger);
                await wipService.EnsureDestinationTableExistsAsync();
                foreach (var src in sources)
                {
                    var wRes = await wipService.SyncSourceAsync(src);
                    if (!wRes.Success) overallSuccess = false;
                }
            }

            if (runAll || runDemand)
            {
                string? customFile = args.FirstOrDefault(a => a.StartsWith("--file=", StringComparison.OrdinalIgnoreCase))?[7..];
                var demandService = new DemandSyncService(destConnStr, Logger);
                var demRes = !string.IsNullOrWhiteSpace(customFile)
                    ? await demandService.SyncFileAsync(customFile)
                    : await demandService.SyncFromFolderAsync(zv28Folder);
                if (!demRes.Success && runDemand) overallSuccess = false;
            }

            if (runAll || runSavings)
            {
                string? customSavFile = args.FirstOrDefault(a => a.StartsWith("--savings-file=", StringComparison.OrdinalIgnoreCase))?[15..];
                string? customSavUrl = args.FirstOrDefault(a => a.StartsWith("--savings-url=", StringComparison.OrdinalIgnoreCase))?[14..];
                var savService = new SavingsTrackerSyncService(destConnStr, Logger);

                SyncResult? savRes = null;
                if (!string.IsNullOrWhiteSpace(customSavFile))
                    savRes = await savService.SyncFileAsync(customSavFile);
                else if (!string.IsNullOrWhiteSpace(customSavUrl))
                    savRes = await savService.SyncFromSharePointUrlAsync(customSavUrl);
                else if (!string.IsNullOrWhiteSpace(SavingsTrackerSyncService.FindLatestSavingsFile(savingsFolder)))
                    savRes = await savService.SyncFromFolderAsync(savingsFolder);
                else if (runSavings && !string.IsNullOrWhiteSpace(savingsUrl))
                    savRes = await savService.SyncFromSharePointUrlAsync(savingsUrl);

                if (savRes != null && !savRes.Success && runSavings)
                    overallSuccess = false;
            }

            Console.WriteLine(overallSuccess
                ? "✅ [HEADLESS SYNC SUCCESS] All requested synchronization tasks completed."
                : "❌ [HEADLESS SYNC WARNING] Some synchronization tasks reported errors.");

            return overallSuccess ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ Fatal error during headless execution: {ex.Message}");
            return 1;
        }
    }
}
