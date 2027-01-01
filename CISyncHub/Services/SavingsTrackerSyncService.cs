using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using CISyncHub.Models;

namespace CISyncHub.Services;

// Syncs monthly AMCI Project Savings Tracker Excel workbooks (from synced OneDrive/SharePoint monthly folders, local files, or SharePoint URL) into CI_SavingsProductLineMap, CI_SavingsProject, and CI_SavingsMonthly
public class SavingsTrackerSyncService
{
    private static readonly Regex CellColRegex = new(@"^([A-Z]+)", RegexOptions.Compiled);
    private static readonly Regex MonthFolderRegex = new(@"\b(0?[1-9]|1[0-2])\s*[-_]\s*([A-Za-z]+)", RegexOptions.Compiled);
    private static readonly Dictionary<string, int> MonthNameMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["january"] = 1, ["jan"] = 1,
        ["february"] = 2, ["feb"] = 2,
        ["march"] = 3, ["mar"] = 3,
        ["april"] = 4, ["apr"] = 4,
        ["may"] = 5,
        ["june"] = 6, ["jun"] = 6,
        ["july"] = 7, ["jul"] = 7,
        ["august"] = 8, ["aug"] = 8,
        ["september"] = 9, ["sep"] = 9, ["sept"] = 9,
        ["october"] = 10, ["oct"] = 10,
        ["november"] = 11, ["nov"] = 11,
        ["december"] = 12, ["dec"] = 12
    };

    private readonly string _destConnStr;
    private readonly Action<string> _logger;

    public SavingsTrackerSyncService(string destConnStr, Action<string> logger)
    {
        _destConnStr = destConnStr;
        _logger = logger;
    }

    public async Task EnsureDestinationTableExistsAsync(CancellationToken cancellationToken = default)
    {
        _logger("Checking destination tables [CI_SavingsProductLineMap], [CI_SavingsProject], [CI_SavingsMonthly] in CI_LSS...");
        const string ddl = @"
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_SavingsProductLineMap' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [dbo].[CI_SavingsProductLineMap] (
        [ProductLine]   NVARCHAR(150) NOT NULL,
        [BusinessUnit]  NVARCHAR(150) NULL,
        [Department]    NVARCHAR(150) NOT NULL,
        [LastSyncDate]  DATETIME      NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_SavingsProductLineMap] PRIMARY KEY CLUSTERED ([ProductLine] ASC)
    );
END;

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_SavingsProject' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [dbo].[CI_SavingsProject] (
        [ProjectID]            NVARCHAR(50)   NOT NULL,
        [ProjectName]          NVARCHAR(300)  NOT NULL,
        [ProjectStatus]        NVARCHAR(100)  NULL,
        [SavingStatus]         NVARCHAR(100)  NULL,
        [ProjectLead]          NVARCHAR(150)  NULL,
        [ProductLine]          NVARCHAR(150)  NULL,
        [Department]           NVARCHAR(150)  NOT NULL,
        [BusinessUnit]         NVARCHAR(150)  NULL,
        [ProductivityRule]     NVARCHAR(200)  NULL,
        [SavingsType]          NVARCHAR(100)  NULL,
        [Site]                 NVARCHAR(50)   NULL,
        [SustainEta]           NVARCHAR(50)   NULL,
        [SdaisStatus]          NVARCHAR(50)   NULL,
        [RunRateSavingsUsd]    DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [PlanTotalUsd]         DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ActualPriorYearUsd]   DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ActualYtdUsd]         DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ForecastRemainingUsd] DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ForecastFutureUsd]    DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [TotalActualUsd]       DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [TotalForecastUsd]     DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [TotalSavingsUsd]      DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [FiscalYear]           INT            NOT NULL DEFAULT (2026),
        [ReportMonth]          NVARCHAR(30)   NULL,
        [SourceFile]           NVARCHAR(300)  NULL,
        [LastSyncDate]         DATETIME       NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_SavingsProject] PRIMARY KEY CLUSTERED ([ProjectID] ASC)
    );
END;

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_CI_SavingsProject_Department' AND object_id = OBJECT_ID('dbo.CI_SavingsProject'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_SavingsProject_Department]
        ON [dbo].[CI_SavingsProject] ([Department] ASC, [ProjectStatus] ASC)
        INCLUDE ([ProductLine], [SavingStatus], [TotalActualUsd], [TotalForecastUsd], [TotalSavingsUsd]);
END;

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_SavingsMonthly' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [dbo].[CI_SavingsMonthly] (
        [ProjectID]    NVARCHAR(50)   NOT NULL,
        [PeriodDate]   DATE           NOT NULL,
        [PeriodYear]   INT            NOT NULL,
        [PeriodMonth]  INT            NOT NULL,
        [ValueType]    NVARCHAR(20)   NOT NULL,
        [AmountUsd]    DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [LastSyncDate] DATETIME       NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_SavingsMonthly] PRIMARY KEY CLUSTERED ([ProjectID] ASC, [PeriodDate] ASC)
    );
END;

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_CI_SavingsMonthly_Period' AND object_id = OBJECT_ID('dbo.CI_SavingsMonthly'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_SavingsMonthly_Period]
        ON [dbo].[CI_SavingsMonthly] ([PeriodYear] ASC, [PeriodMonth] ASC, [ValueType] ASC)
        INCLUDE ([ProjectID], [AmountUsd]);
END;";

        using var conn = new SqlConnection(_destConnStr);
        await conn.OpenAsync(cancellationToken);
        using var cmd = new SqlCommand(ddl, conn) { CommandTimeout = 120 };
        await cmd.ExecuteNonQueryAsync(cancellationToken);
        _logger("✅ Savings Tracker tables verified and ready in CI_LSS.");
    }

    // Recursively discovers all monthly Savings Tracker .xlsx files across subfolders (e.g. FY26\01 - January .. 12 - December)
    public static List<string> DiscoverMonthlyFiles(string rootFolder)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(rootFolder) || !Directory.Exists(rootFolder))
            return results;

        try
        {
            var files = Directory.EnumerateFiles(rootFolder, "*.xlsx", SearchOption.AllDirectories)
                .Where(f => !Path.GetFileName(f).StartsWith("~$", StringComparison.OrdinalIgnoreCase))
                .Where(f =>
                {
                    string name = Path.GetFileName(f);
                    return name.Contains("Savings Tracker", StringComparison.OrdinalIgnoreCase)
                        || (name.Contains("AMCI", StringComparison.OrdinalIgnoreCase) && name.Contains("Batam", StringComparison.OrdinalIgnoreCase));
                })
                .OrderByDescending(f => ComputeFilePeriodSortKey(f))
                .ThenByDescending(File.GetLastWriteTime)
                .ToList();

            results.AddRange(files);
        }
        catch { }

        return results;
    }

    public static string? FindLatestSavingsFile(string rootFolder)
    {
        var files = DiscoverMonthlyFiles(rootFolder);
        return files.FirstOrDefault();
    }

    // Attempts to locate a local OneDrive-synced SharePoint AMCI folder if no custom root exists
    public static string? AutoDetectOneDriveSavingsFolder()
    {
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(userProfile) || !Directory.Exists(userProfile))
            return null;

        string[] candidates =
        {
            Path.Combine(userProfile, "Excelitas Technologies Corp", "AM - Master AMCI Project Saving Tracker"),
            Path.Combine(userProfile, "Excelitas Technologies Corp", "AM - Master AMCI Project Saving Tracker", "FY26"),
            Path.Combine(userProfile, "OneDrive - Excelitas Technologies Corp", "Master AMCI Project Saving Tracker"),
            Path.Combine(userProfile, "OneDrive - Excelitas Technologies Corp", "Personal", "5. Project")
        };

        foreach (var path in candidates)
        {
            if (Directory.Exists(path) && DiscoverMonthlyFiles(path).Count > 0)
                return path;
        }
        return null;
    }

    public static int ComputeFilePeriodSortKey(string fullPath)
    {
        int year = 0;
        int month = 0;

        var yrMatch = Regex.Match(fullPath, @"\b(20\d{2})\b");
        if (yrMatch.Success && int.TryParse(yrMatch.Groups[1].Value, out int y4))
            year = y4;
        else
        {
            var fyMatch = Regex.Match(fullPath, @"FY(\d{2})", RegexOptions.IgnoreCase);
            if (fyMatch.Success && int.TryParse(fyMatch.Groups[1].Value, out int y2))
                year = 2000 + y2;
        }

        string fileName = Path.GetFileNameWithoutExtension(fullPath);
        foreach (var kv in MonthNameMap)
        {
            if (Regex.IsMatch(fileName, $@"\b{kv.Key}\b", RegexOptions.IgnoreCase))
            {
                month = kv.Value;
                break;
            }
        }

        if (month == 0)
        {
            var mFolder = MonthFolderRegex.Match(fullPath);
            if (mFolder.Success && int.TryParse(mFolder.Groups[1].Value, out int mNum))
                month = mNum;
        }

        return (year * 100) + month;
    }

    public async Task<SyncResult> SyncFromFolderAsync(string rootFolder, CancellationToken cancellationToken = default)
    {
        string? latest = FindLatestSavingsFile(rootFolder);
        if (string.IsNullOrWhiteSpace(latest))
        {
            var res = new SyncResult
            {
                TaskName = "AMCI Savings Tracker Sync",
                Division = "ALL",
                Success = false,
                ErrorMessage = $"No '*Savings Tracker*.xlsx' file found under folder: {rootFolder}"
            };
            _logger($"⚠️ {res.ErrorMessage}");
            return res;
        }

        return await SyncFileAsync(latest, cancellationToken);
    }

    // Flexible SharePoint URL sync: converts SharePoint sharing URL (:x:/r/sites/...) to direct download, downloads to temp file using current Windows SSO credentials, then parses & syncs
    public async Task<SyncResult> SyncFromSharePointUrlAsync(string sharePointUrl, CancellationToken cancellationToken = default)
    {
        var result = new SyncResult { TaskName = "AMCI Savings Tracker (SharePoint)", Division = "ALL" };
        if (string.IsNullOrWhiteSpace(sharePointUrl))
        {
            result.ErrorMessage = "SharePoint URL is empty.";
            return result;
        }

        string? tempFile = null;
        try
        {
            string downloadUrl = BuildSharePointDownloadUrl(sharePointUrl.Trim());
            string fileName = ExtractFileNameFromUrl(sharePointUrl.Trim());
            _logger($"Downloading AMCI Savings Tracker from SharePoint: {fileName}...");

            using var handler = new HttpClientHandler
            {
                UseDefaultCredentials = true,
                Credentials = CredentialCache.DefaultCredentials,
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("CISyncHub/1.0");

            using var resp = await client.GetAsync(downloadUrl, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                result.ErrorMessage = $"SharePoint returned HTTP {(int)resp.StatusCode} ({resp.ReasonPhrase}). SharePoint SSO/MFA often requires syncing the folder via OneDrive ('Add shortcut to OneDrive' / 'Sync') and pointing CISyncHub to the local synced FY26 folder.";
                _logger($"⚠️ {result.ErrorMessage}");
                return result;
            }

            byte[] bytes = await resp.Content.ReadAsByteArrayAsync(cancellationToken);
            // Validate ZIP/XLSX magic header ('PK') — HTML login redirects start with '<'
            if (bytes.Length < 4 || bytes[0] != 0x50 || bytes[1] != 0x4B)
            {
                result.ErrorMessage = "SharePoint returned an HTML sign-in page instead of the .xlsx file (MFA/SSO required). Tip: Click 'Sync' in SharePoint once to map the library to local OneDrive, then select that root folder in CISyncHub for zero-click monthly auto-sync!";
                _logger($"⚠️ {result.ErrorMessage}");
                return result;
            }

            tempFile = Path.Combine(Path.GetTempPath(), $"CISyncHub_{Guid.NewGuid():N}_{fileName}");
            await File.WriteAllBytesAsync(tempFile, bytes, cancellationToken);
            _logger($"✅ Downloaded {bytes.Length / 1024.0:N1} KB from SharePoint.");

            return await SyncFileAsync(tempFile, cancellationToken, displayFileName: fileName);
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = $"SharePoint download failed: {ex.Message}";
            _logger($"❌ {result.ErrorMessage}");
            return result;
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(tempFile) && File.Exists(tempFile))
            {
                try { File.Delete(tempFile); } catch { }
            }
        }
    }

    public async Task<SyncResult> SyncFileAsync(string excelFilePath, CancellationToken cancellationToken = default, string? displayFileName = null)
    {
        var sw = Stopwatch.StartNew();
        var result = new SyncResult { TaskName = "AMCI Savings Tracker Sync", Division = "ALL" };

        _logger("------------------------------------------------------------");
        _logger($"[START] Syncing AMCI Project Savings Tracker from: {displayFileName ?? Path.GetFileName(excelFilePath)}");

        try
        {
            if (!File.Exists(excelFilePath))
                throw new FileNotFoundException($"Savings Tracker Excel file not found: {excelFilePath}");

            await EnsureDestinationTableExistsAsync(cancellationToken);

            // Copy to temp so syncing works even if the workbook is currently open in Excel
            string tempCopy = Path.Combine(Path.GetTempPath(), $"CISyncHub_Savings_{Guid.NewGuid():N}.xlsx");
            File.Copy(excelFilePath, tempCopy, overwrite: true);

            ParsedWorkbook parsed;
            try
            {
                parsed = ParseWorkbook(tempCopy, displayFileName ?? Path.GetFileName(excelFilePath));
            }
            finally
            {
                try { File.Delete(tempCopy); } catch { }
            }

            result.RecordsExtracted = parsed.Projects.Count;
            _logger($"Parsed {parsed.RefMappings.Count:N0} Reference Table mappings, {parsed.Projects.Count:N0} projects, and {parsed.MonthlyRows.Count:N0} monthly Actual/FCST records (FY{parsed.FiscalYear}, {parsed.ReportMonth}).");

            if (parsed.Projects.Count == 0)
            {
                result.Success = false;
                result.ErrorMessage = "No valid project rows were found in sheet 'Projects'.";
                _logger($"⚠️ {result.ErrorMessage}");
                return result;
            }

            using var conn = new SqlConnection(_destConnStr);
            await conn.OpenAsync(cancellationToken);
            using var tx = conn.BeginTransaction();
            try
            {
                // 1. Upsert Reference Table mappings (Product Line -> BU -> Department/Division)
                foreach (var m in parsed.RefMappings.Values)
                {
                    using var cmdMap = new SqlCommand(@"
                        MERGE [dbo].[CI_SavingsProductLineMap] AS t
                        USING (SELECT @ProductLine AS ProductLine, @BusinessUnit AS BusinessUnit, @Department AS Department) AS s
                        ON t.ProductLine = s.ProductLine
                        WHEN MATCHED THEN UPDATE SET BusinessUnit = s.BusinessUnit, Department = s.Department, LastSyncDate = GETDATE()
                        WHEN NOT MATCHED THEN INSERT (ProductLine, BusinessUnit, Department, LastSyncDate)
                            VALUES (s.ProductLine, s.BusinessUnit, s.Department, GETDATE());", conn, tx);
                    cmdMap.Parameters.AddWithValue("@ProductLine", Truncate(m.ProductLine, 150));
                    cmdMap.Parameters.AddWithValue("@BusinessUnit", Truncate(m.BusinessUnit, 150));
                    cmdMap.Parameters.AddWithValue("@Department", Truncate(m.Department, 150));
                    await cmdMap.ExecuteNonQueryAsync(cancellationToken);
                }

                // 2. Replace current tracker snapshot atomically (Projects + Monthly Actual/FCST)
                using (var cmdDelM = new SqlCommand("DELETE FROM [dbo].[CI_SavingsMonthly]", conn, tx))
                    await cmdDelM.ExecuteNonQueryAsync(cancellationToken);
                using (var cmdDelP = new SqlCommand("DELETE FROM [dbo].[CI_SavingsProject]", conn, tx))
                    await cmdDelP.ExecuteNonQueryAsync(cancellationToken);

                // Bulk insert Projects
                var dtProj = BuildProjectsDataTable(parsed.Projects);
                using (var bulkP = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, tx))
                {
                    bulkP.DestinationTableName = "dbo.CI_SavingsProject";
                    bulkP.BatchSize = 2000;
                    bulkP.BulkCopyTimeout = 180;
                    foreach (DataColumn col in dtProj.Columns)
                        bulkP.ColumnMappings.Add(col.ColumnName, col.ColumnName);
                    await bulkP.WriteToServerAsync(dtProj, cancellationToken);
                }

                // Bulk insert Monthly Actual/FCST
                if (parsed.MonthlyRows.Count > 0)
                {
                    var dtMon = BuildMonthlyDataTable(parsed.MonthlyRows);
                    using var bulkM = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, tx)
                    {
                        DestinationTableName = "dbo.CI_SavingsMonthly",
                        BatchSize = 5000,
                        BulkCopyTimeout = 180
                    };
                    foreach (DataColumn col in dtMon.Columns)
                        bulkM.ColumnMappings.Add(col.ColumnName, col.ColumnName);
                    await bulkM.WriteToServerAsync(dtMon, cancellationToken);
                }

                tx.Commit();
            }
            catch
            {
                tx.Rollback();
                throw;
            }

            result.RecordsUpserted = parsed.Projects.Count;
            result.Success = true;
            _logger($"✅ Synced {parsed.Projects.Count:N0} projects & {parsed.MonthlyRows.Count:N0} monthly records into [CI_SavingsProject] & [CI_SavingsMonthly].");
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;
            _logger($"❌ Savings Tracker sync error: {ex.Message}");
        }
        finally
        {
            sw.Stop();
            result.Duration = sw.Elapsed;
            _logger($"[END] AMCI Savings Tracker sync finished in {sw.Elapsed.TotalSeconds:F2}s.");
        }

        return result;
    }

    // Pure OpenXML (.xlsx) parser — zero external NuGet packages required
    private static ParsedWorkbook ParseWorkbook(string xlsxPath, string sourceFileName)
    {
        var output = new ParsedWorkbook();
        using var zip = ZipFile.OpenRead(xlsxPath);

        var sharedStrings = ReadSharedStrings(zip);
        var sheetPaths = ResolveSheetPaths(zip);

        // 1. Parse Reference Table (Product Line -> BU, Division/Department)
        var buToDept = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? refSheetPath = sheetPaths.FirstOrDefault(kv => kv.Key.Equals("Reference Table", StringComparison.OrdinalIgnoreCase)).Value
            ?? sheetPaths.FirstOrDefault(kv => kv.Key.Contains("Reference", StringComparison.OrdinalIgnoreCase)).Value;

        if (!string.IsNullOrWhiteSpace(refSheetPath))
        {
            var refRows = ReadSheetRows(zip, refSheetPath, sharedStrings);
            if (refRows.TryGetValue(1, out var refHdr))
            {
                int colPl = FindColIndex(refHdr, "Product Line", 7);
                int colBu = FindColIndex(refHdr, "BU", 8);
                int colDiv = FindColIndex(refHdr, "Division", 9);

                foreach (var kv in refRows.Where(x => x.Key >= 2).OrderBy(x => x.Key))
                {
                    string pl = GetCell(kv.Value, colPl);
                    if (string.IsNullOrWhiteSpace(pl)) continue;
                    string bu = GetCell(kv.Value, colBu);
                    string div = GetCell(kv.Value, colDiv);
                    string dept = !string.IsNullOrWhiteSpace(div) ? div : (!string.IsNullOrWhiteSpace(bu) ? bu : "General");

                    output.RefMappings[pl] = new RefMapItem(pl, bu, dept);
                    if (!string.IsNullOrWhiteSpace(bu) && !string.IsNullOrWhiteSpace(div) && !buToDept.ContainsKey(bu))
                        buToDept[bu] = div;
                }
            }
        }

        // 2. Parse Projects sheet
        string? projSheetPath = sheetPaths.FirstOrDefault(kv => kv.Key.Equals("Projects", StringComparison.OrdinalIgnoreCase)).Value
            ?? sheetPaths.FirstOrDefault(kv => kv.Key.Contains("Project", StringComparison.OrdinalIgnoreCase)).Value;

        if (string.IsNullOrWhiteSpace(projSheetPath))
            throw new InvalidOperationException("Sheet 'Projects' not found in Excel workbook.");

        var rows = ReadSheetRows(zip, projSheetPath, sharedStrings);
        string titleCell = rows.TryGetValue(1, out var r1) ? GetCell(r1, 3) : "";
        output.ReportMonth = rows.TryGetValue(2, out var r2) ? GetCell(r2, 3) : "";
        output.FiscalYear = DetectFiscalYear(titleCell, sourceFileName);

        int headerRow = 5;
        for (int r = 1; r <= 12; r++)
        {
            if (rows.TryGetValue(r, out var hr) && hr.Values.Any(v => v.Contains("Project ID", StringComparison.OrdinalIgnoreCase)))
            {
                headerRow = r;
                break;
            }
        }

        var hdr = rows.TryGetValue(headerRow, out var hDict) ? hDict : new Dictionary<int, string>();
        var typeHdr = rows.TryGetValue(Math.Max(1, headerRow - 1), out var tDict) ? tDict : new Dictionary<int, string>();

        int colProjectId = FindColIndex(hdr, "Project ID", 3);
        int colSite = FindColIndexExact(hdr, "Site", 5);
        int colProjectName = FindColIndex(hdr, "Project Name", 6);
        int colProjectStatus = FindColIndex(hdr, "Project Status", 7);
        int colSavingStatus = FindColIndex(hdr, "Saving Status", 8);
        int colProjectLead = FindColIndex(hdr, "Project Lead", 9);
        int colProductLine = FindColIndex(hdr, "Product Line", 11);
        int colBuRef = FindColIndex(hdr, "BU (reference)", 12);
        int colProdRule = FindColIndex(hdr, "Productivity Rule", 13);
        int colSavingsType = FindColIndex(hdr, "Savings Type", 14);
        int colSustainEta = FindColIndex(hdr, "Sustain/ Complete ETA", 17);
        int colSdais = FindColIndex(hdr, "SDAIS", 18);
        int colRunRate = FindColIndex(hdr, "Run-rate Savings", 25);
        int colPlanTotal = FindColIndex(hdr, "TOTAL", 32);
        int colActualPrior = FindColIndex(hdr, "Actualized Prior Year", 34);

        // Identify all monthly columns dynamically from headerRow (Excel serial date numbers or date text)
        var monthCols = new List<(int Col, DateTime PeriodDate, string ValueType)>();
        foreach (var kv in hdr.OrderBy(x => x.Key))
        {
            if (TryParseExcelDate(kv.Value, out var dt) && dt.Year >= 2020 && dt.Year <= 2040)
            {
                string rawType = GetCell(typeHdr, kv.Key).ToUpperInvariant();
                string valueType = rawType.Contains("ACTUAL") ? "ACTUAL" : "FCST";
                monthCols.Add((kv.Key, new DateTime(dt.Year, dt.Month, 1), valueType));
            }
        }

        if (output.FiscalYear == 0 && monthCols.Count > 0)
            output.FiscalYear = monthCols.Min(x => x.PeriodDate.Year);
        if (output.FiscalYear == 0)
            output.FiscalYear = DateTime.Today.Year;

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in rows.Where(x => x.Key > headerRow).OrderBy(x => x.Key))
        {
            var row = kv.Value;
            string pid = GetCell(row, colProjectId);
            string pname = GetCell(row, colProjectName);

            if (pname.StartsWith("Total", StringComparison.OrdinalIgnoreCase) ||
                pid.StartsWith("X-MAP", StringComparison.OrdinalIgnoreCase))
                break;

            if (string.IsNullOrWhiteSpace(pid) || string.IsNullOrWhiteSpace(pname))
                continue;
            if (!seenIds.Add(pid))
                continue;

            string pl = GetCell(row, colProductLine);
            string bu = GetCell(row, colBuRef);
            string dept = ResolveDepartment(pl, bu, output.RefMappings, buToDept);

            decimal actualYtd = 0m, fcstRem = 0m, fcstFuture = 0m, totalActual = 0m, totalFcst = 0m;
            foreach (var mc in monthCols)
            {
                decimal amt = ParseDecimal(GetCell(row, mc.Col));
                if (amt == 0m) continue;
                amt = Math.Round(amt, 2);

                output.MonthlyRows.Add(new MonthlyItem(
                    Truncate(pid, 50), mc.PeriodDate, mc.PeriodDate.Year, mc.PeriodDate.Month, mc.ValueType, amt));

                if (mc.ValueType == "ACTUAL")
                {
                    totalActual += amt;
                    if (mc.PeriodDate.Year == output.FiscalYear) actualYtd += amt;
                }
                else
                {
                    totalFcst += amt;
                    if (mc.PeriodDate.Year == output.FiscalYear) fcstRem += amt;
                    else if (mc.PeriodDate.Year > output.FiscalYear) fcstFuture += amt;
                }
            }

            decimal actualPrior = Math.Round(ParseDecimal(GetCell(row, colActualPrior)), 2);

            output.Projects.Add(new ProjectItem
            {
                ProjectID = Truncate(pid, 50),
                ProjectName = Truncate(pname, 300),
                ProjectStatus = Truncate(GetCell(row, colProjectStatus), 100),
                SavingStatus = Truncate(GetCell(row, colSavingStatus), 100),
                ProjectLead = Truncate(GetCell(row, colProjectLead), 150),
                ProductLine = Truncate(pl, 150),
                Department = Truncate(dept, 150),
                BusinessUnit = Truncate(bu, 150),
                ProductivityRule = Truncate(GetCell(row, colProdRule), 200),
                SavingsType = Truncate(GetCell(row, colSavingsType), 100),
                Site = Truncate(GetCell(row, colSite), 50),
                SustainEta = Truncate(GetCell(row, colSustainEta), 50),
                SdaisStatus = Truncate(GetCell(row, colSdais), 50),
                RunRateSavingsUsd = Math.Round(ParseDecimal(GetCell(row, colRunRate)), 2),
                PlanTotalUsd = Math.Round(ParseDecimal(GetCell(row, colPlanTotal)), 2),
                ActualPriorYearUsd = actualPrior,
                ActualYtdUsd = Math.Round(actualYtd, 2),
                ForecastRemainingUsd = Math.Round(fcstRem, 2),
                ForecastFutureUsd = Math.Round(fcstFuture, 2),
                TotalActualUsd = Math.Round(totalActual, 2),
                TotalForecastUsd = Math.Round(totalFcst, 2),
                TotalSavingsUsd = Math.Round(actualPrior + totalActual + totalFcst, 2),
                FiscalYear = output.FiscalYear,
                ReportMonth = Truncate(output.ReportMonth, 30),
                SourceFile = Truncate(sourceFileName, 300)
            });
        }

        return output;
    }

    private static List<string> ReadSharedStrings(ZipArchive zip)
    {
        var list = new List<string>();
        var entry = zip.GetEntry("xl/sharedStrings.xml");
        if (entry == null) return list;

        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        foreach (var si in doc.Descendants(ns + "si"))
        {
            string text = string.Concat(si.Descendants(ns + "t").Select(t => t.Value));
            list.Add(text);
        }
        return list;
    }

    private static Dictionary<string, string> ResolveSheetPaths(ZipArchive zip)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var wbEntry = zip.GetEntry("xl/workbook.xml");
        var relEntry = zip.GetEntry("xl/_rels/workbook.xml.rels");
        if (wbEntry == null || relEntry == null) return result;

        var rels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var rs = relEntry.Open())
        {
            var rDoc = XDocument.Load(rs);
            foreach (var rel in rDoc.Descendants().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? id = rel.Attribute("Id")?.Value;
                string? target = rel.Attribute("Target")?.Value;
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                    rels[id] = target.StartsWith("/") ? target.TrimStart('/') : $"xl/{target.TrimStart('/')}";
            }
        }

        using (var ws = wbEntry.Open())
        {
            var wDoc = XDocument.Load(ws);
            XNamespace rNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            foreach (var sheet in wDoc.Descendants().Where(e => e.Name.LocalName == "sheet"))
            {
                string? name = sheet.Attribute("name")?.Value;
                string? rid = sheet.Attribute(rNs + "id")?.Value;
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(rid) && rels.TryGetValue(rid, out var path))
                    result[name] = path;
            }
        }
        return result;
    }

    private static Dictionary<int, Dictionary<int, string>> ReadSheetRows(ZipArchive zip, string sheetPath, List<string> sharedStrings)
    {
        var rows = new Dictionary<int, Dictionary<int, string>>();
        var entry = zip.GetEntry(sheetPath);
        if (entry == null) return rows;

        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        foreach (var rowEl in doc.Descendants(ns + "row"))
        {
            if (!int.TryParse(rowEl.Attribute("r")?.Value, out int rowIdx)) continue;
            var dict = new Dictionary<int, string>();

            foreach (var cEl in rowEl.Elements(ns + "c"))
            {
                string? rAttr = cEl.Attribute("r")?.Value;
                if (string.IsNullOrEmpty(rAttr)) continue;
                int colIdx = ColumnLettersToIndex(CellColRegex.Match(rAttr).Groups[1].Value);
                if (colIdx <= 0) continue;

                string cellType = cEl.Attribute("t")?.Value ?? "";
                string value = "";

                if (cellType == "s")
                {
                    string? idxStr = cEl.Element(ns + "v")?.Value;
                    if (int.TryParse(idxStr, out int sIdx) && sIdx >= 0 && sIdx < sharedStrings.Count)
                        value = sharedStrings[sIdx];
                }
                else if (cellType == "inlineStr")
                {
                    value = string.Concat(cEl.Descendants(ns + "t").Select(t => t.Value));
                }
                else
                {
                    value = cEl.Element(ns + "v")?.Value ?? "";
                }

                if (!string.IsNullOrWhiteSpace(value))
                    dict[colIdx] = value.Trim();
            }

            if (dict.Count > 0)
                rows[rowIdx] = dict;
        }
        return rows;
    }

    private static int ColumnLettersToIndex(string letters)
    {
        int sum = 0;
        foreach (char ch in letters.ToUpperInvariant())
        {
            if (ch < 'A' || ch > 'Z') break;
            sum = (sum * 26) + (ch - 'A' + 1);
        }
        return sum;
    }

    private static string ResolveDepartment(
        string productLine,
        string businessUnit,
        Dictionary<string, RefMapItem> refMap,
        Dictionary<string, string> buToDept)
    {
        if (!string.IsNullOrWhiteSpace(productLine))
        {
            if (refMap.TryGetValue(productLine, out var exact))
                return exact.Department;

            var prefix = refMap.Values
                .Where(v => productLine.StartsWith(v.ProductLine, StringComparison.OrdinalIgnoreCase)
                         || v.ProductLine.StartsWith(productLine, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(v => v.ProductLine.Length)
                .FirstOrDefault();
            if (prefix != null && !string.IsNullOrWhiteSpace(prefix.Department))
                return prefix.Department;
        }

        if (!string.IsNullOrWhiteSpace(businessUnit) && buToDept.TryGetValue(businessUnit, out var div))
            return div;

        return !string.IsNullOrWhiteSpace(businessUnit) ? businessUnit : "General";
    }

    private static string BuildSharePointDownloadUrl(string url)
    {
        if (url.Contains("download=1", StringComparison.OrdinalIgnoreCase))
            return url;
        return url.Contains('?') ? $"{url}&download=1" : $"{url}?download=1";
    }

    private static string ExtractFileNameFromUrl(string url)
    {
        try
        {
            var uri = new Uri(url);
            string seg = Uri.UnescapeDataString(uri.Segments.LastOrDefault() ?? "AMCI_Savings_Tracker.xlsx").Trim('/');
            return seg.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ? seg : "AMCI_Savings_Tracker.xlsx";
        }
        catch
        {
            return "AMCI_Savings_Tracker.xlsx";
        }
    }

    private static bool TryParseExcelDate(string raw, out DateTime dt)
    {
        if (double.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out double serial) && serial >= 43831 && serial <= 55000)
        {
            dt = new DateTime(1899, 12, 30).AddDays(serial);
            return true;
        }
        return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt);
    }

    private static int FindColIndex(Dictionary<int, string> hdr, string keyword, int fallback)
    {
        foreach (var kv in hdr)
        {
            if (kv.Value.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                return kv.Key;
        }
        return fallback;
    }

    private static int FindColIndexExact(Dictionary<int, string> hdr, string keyword, int fallback)
    {
        foreach (var kv in hdr)
        {
            if (kv.Value.Equals(keyword, StringComparison.OrdinalIgnoreCase))
                return kv.Key;
        }
        return FindColIndex(hdr, keyword, fallback);
    }

    private static string GetCell(Dictionary<int, string> row, int col)
        => row.TryGetValue(col, out var val) ? val.Trim() : string.Empty;

    private static decimal ParseDecimal(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return 0m;
        if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal d)) return d;
        if (double.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out double dbl) && !double.IsNaN(dbl) && !double.IsInfinity(dbl))
            return Convert.ToDecimal(dbl);
        return 0m;
    }

    private static int DetectFiscalYear(string titleCell, string fileName)
    {
        var m4 = Regex.Match($"{titleCell} {fileName}", @"\b(20\d{2})\b");
        if (m4.Success && int.TryParse(m4.Groups[1].Value, out int y4)) return y4;
        var mFy = Regex.Match($"{titleCell} {fileName}", @"FY(\d{2})", RegexOptions.IgnoreCase);
        if (mFy.Success && int.TryParse(mFy.Groups[1].Value, out int y2)) return 2000 + y2;
        return 0;
    }

    private static string Truncate(string s, int max)
        => string.IsNullOrEmpty(s) ? string.Empty : (s.Length <= max ? s : s[..max]);

    private static DataTable BuildProjectsDataTable(List<ProjectItem> items)
    {
        var dt = new DataTable();
        dt.Columns.Add("ProjectID", typeof(string));
        dt.Columns.Add("ProjectName", typeof(string));
        dt.Columns.Add("ProjectStatus", typeof(string));
        dt.Columns.Add("SavingStatus", typeof(string));
        dt.Columns.Add("ProjectLead", typeof(string));
        dt.Columns.Add("ProductLine", typeof(string));
        dt.Columns.Add("Department", typeof(string));
        dt.Columns.Add("BusinessUnit", typeof(string));
        dt.Columns.Add("ProductivityRule", typeof(string));
        dt.Columns.Add("SavingsType", typeof(string));
        dt.Columns.Add("Site", typeof(string));
        dt.Columns.Add("SustainEta", typeof(string));
        dt.Columns.Add("SdaisStatus", typeof(string));
        dt.Columns.Add("RunRateSavingsUsd", typeof(decimal));
        dt.Columns.Add("PlanTotalUsd", typeof(decimal));
        dt.Columns.Add("ActualPriorYearUsd", typeof(decimal));
        dt.Columns.Add("ActualYtdUsd", typeof(decimal));
        dt.Columns.Add("ForecastRemainingUsd", typeof(decimal));
        dt.Columns.Add("ForecastFutureUsd", typeof(decimal));
        dt.Columns.Add("TotalActualUsd", typeof(decimal));
        dt.Columns.Add("TotalForecastUsd", typeof(decimal));
        dt.Columns.Add("TotalSavingsUsd", typeof(decimal));
        dt.Columns.Add("FiscalYear", typeof(int));
        dt.Columns.Add("ReportMonth", typeof(string));
        dt.Columns.Add("SourceFile", typeof(string));

        foreach (var p in items)
        {
            dt.Rows.Add(
                p.ProjectID, p.ProjectName, p.ProjectStatus, p.SavingStatus, p.ProjectLead,
                p.ProductLine, p.Department, p.BusinessUnit, p.ProductivityRule, p.SavingsType,
                p.Site, p.SustainEta, p.SdaisStatus, p.RunRateSavingsUsd, p.PlanTotalUsd,
                p.ActualPriorYearUsd, p.ActualYtdUsd, p.ForecastRemainingUsd, p.ForecastFutureUsd,
                p.TotalActualUsd, p.TotalForecastUsd, p.TotalSavingsUsd, p.FiscalYear,
                p.ReportMonth, p.SourceFile);
        }
        return dt;
    }

    private static DataTable BuildMonthlyDataTable(List<MonthlyItem> items)
    {
        var dt = new DataTable();
        dt.Columns.Add("ProjectID", typeof(string));
        dt.Columns.Add("PeriodDate", typeof(DateTime));
        dt.Columns.Add("PeriodYear", typeof(int));
        dt.Columns.Add("PeriodMonth", typeof(int));
        dt.Columns.Add("ValueType", typeof(string));
        dt.Columns.Add("AmountUsd", typeof(decimal));

        foreach (var m in items)
            dt.Rows.Add(m.ProjectID, m.PeriodDate, m.PeriodYear, m.PeriodMonth, m.ValueType, m.AmountUsd);
        return dt;
    }

    private sealed record RefMapItem(string ProductLine, string BusinessUnit, string Department);
    private sealed record MonthlyItem(string ProjectID, DateTime PeriodDate, int PeriodYear, int PeriodMonth, string ValueType, decimal AmountUsd);

    private sealed class ProjectItem
    {
        public string ProjectID { get; set; } = "";
        public string ProjectName { get; set; } = "";
        public string ProjectStatus { get; set; } = "";
        public string SavingStatus { get; set; } = "";
        public string ProjectLead { get; set; } = "";
        public string ProductLine { get; set; } = "";
        public string Department { get; set; } = "";
        public string BusinessUnit { get; set; } = "";
        public string ProductivityRule { get; set; } = "";
        public string SavingsType { get; set; } = "";
        public string Site { get; set; } = "";
        public string SustainEta { get; set; } = "";
        public string SdaisStatus { get; set; } = "";
        public decimal RunRateSavingsUsd { get; set; }
        public decimal PlanTotalUsd { get; set; }
        public decimal ActualPriorYearUsd { get; set; }
        public decimal ActualYtdUsd { get; set; }
        public decimal ForecastRemainingUsd { get; set; }
        public decimal ForecastFutureUsd { get; set; }
        public decimal TotalActualUsd { get; set; }
        public decimal TotalForecastUsd { get; set; }
        public decimal TotalSavingsUsd { get; set; }
        public int FiscalYear { get; set; }
        public string ReportMonth { get; set; } = "";
        public string SourceFile { get; set; } = "";
    }

    private sealed class ParsedWorkbook
    {
        public Dictionary<string, RefMapItem> RefMappings { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<ProjectItem> Projects { get; } = new();
        public List<MonthlyItem> MonthlyRows { get; } = new();
        public int FiscalYear { get; set; }
        public string ReportMonth { get; set; } = "";
    }
}
