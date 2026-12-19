using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using CISyncHub.Models;

namespace CISyncHub.Services;

// Parses SAP ZV28 weekly demand Excel files (ZV28-CSD-DDMMYY.xlsx) and upserts DemandPerWeek, DemandPerDay (/6), WipMin (30%), and WipMax (2x WipMin) into CI_WeeklyDemand
public class DemandSyncService
{
    private const decimal WorkingDaysPerWeek = 6m;
    private const decimal WipMinRatio = 0.30m;
    private const decimal WipMaxMultiplier = 2m;
    private static readonly Regex WeekHeaderRegex = new(@"^(20\d{2})(0[1-9]|[1-4]\d|5[0-3])$", RegexOptions.Compiled);
    private static readonly Regex FileDateRegex = new(@"(\d{2})(\d{2})(\d{2})", RegexOptions.Compiled);
    private static readonly Regex CellColRegex = new(@"^([A-Z]+)", RegexOptions.Compiled);

    private readonly string _destConnStr;
    private readonly Action<string> _logger;

    public DemandSyncService(string destConnStr, Action<string> logger)
    {
        _destConnStr = destConnStr;
        _logger = logger;
    }

    public async Task EnsureDestinationTableExistsAsync(CancellationToken cancellationToken = default)
    {
        _logger("Checking destination table [dbo].[CI_WeeklyDemand] in CI_LSS...");
        const string ddl = @"
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_WeeklyDemand' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [dbo].[CI_WeeklyDemand] (
        [DeviceCode]     NVARCHAR(100)  NOT NULL,
        [WeekCode]       INT            NOT NULL,
        [DemandYear]     INT            NOT NULL,
        [DemandWeek]     INT            NOT NULL,
        [DemandPerWeek]  DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [DemandPerDay]   DECIMAL(18, 4) NOT NULL DEFAULT (0),
        [WipMin]         DECIMAL(18, 4) NOT NULL DEFAULT (0),
        [WipMax]         DECIMAL(18, 4) NOT NULL DEFAULT (0),
        [MatGroup]       NVARCHAR(50)   NULL,
        [DeviceDesc]     NVARCHAR(250)  NULL,
        [MrpController]  NVARCHAR(50)   NULL,
        [UoM]            NVARCHAR(20)   NULL,
        [StockQty]       DECIMAL(18, 2) NULL,
        [SourceFile]     NVARCHAR(255)  NULL,
        [SnapshotDate]   DATE           NULL,
        [LastSyncDate]   DATETIME       NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_WeeklyDemand] PRIMARY KEY CLUSTERED ([DeviceCode] ASC, [WeekCode] ASC)
    );
END
ELSE
BEGIN
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_WeeklyDemand') AND name = 'WipMin')
        ALTER TABLE [dbo].[CI_WeeklyDemand] ADD [WipMin] DECIMAL(18, 4) NOT NULL DEFAULT (0);

    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_WeeklyDemand') AND name = 'WipMax')
        ALTER TABLE [dbo].[CI_WeeklyDemand] ADD [WipMax] DECIMAL(18, 4) NOT NULL DEFAULT (0);
END;

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_CI_WeeklyDemand_WeekCode' AND object_id = OBJECT_ID('dbo.CI_WeeklyDemand'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_WeeklyDemand_WeekCode]
        ON [dbo].[CI_WeeklyDemand] ([WeekCode] ASC)
        INCLUDE ([DeviceCode], [DemandPerWeek], [DemandPerDay]);
END;

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_CI_WeeklyDemand_SnapshotDate' AND object_id = OBJECT_ID('dbo.CI_WeeklyDemand'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_WeeklyDemand_SnapshotDate]
        ON [dbo].[CI_WeeklyDemand] ([SnapshotDate] DESC);
END;";

        using var conn = new SqlConnection(_destConnStr);
        await conn.OpenAsync(cancellationToken);
        using var cmd = new SqlCommand(ddl, conn) { CommandTimeout = 120 };
        await cmd.ExecuteNonQueryAsync(cancellationToken);
        _logger("✅ Table [dbo].[CI_WeeklyDemand] schema is verified and ready.");
    }

    public static string? FindLatestZv28File(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return null;

        var files = Directory.GetFiles(folderPath, "*.xlsx", SearchOption.TopDirectoryOnly)
            .Where(f => !Path.GetFileName(f).StartsWith("~$", StringComparison.OrdinalIgnoreCase))
            .Where(f => Path.GetFileName(f).Contains("ZV28", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (files.Count == 0)
            return null;

        return files
            .OrderByDescending(f => TryParseSnapshotDate(Path.GetFileName(f)) ?? File.GetLastWriteTime(f))
            .ThenByDescending(File.GetLastWriteTime)
            .First();
    }

    public static DateTime? TryParseSnapshotDate(string fileName)
    {
        var matches = FileDateRegex.Matches(fileName);
        for (int i = matches.Count - 1; i >= 0; i--)
        {
            var m = matches[i];
            if (int.TryParse(m.Groups[1].Value, out int dd)
                && int.TryParse(m.Groups[2].Value, out int mm)
                && int.TryParse(m.Groups[3].Value, out int yy))
            {
                int year = 2000 + yy;
                if (mm >= 1 && mm <= 12 && dd >= 1 && dd <= DateTime.DaysInMonth(year, mm))
                {
                    return new DateTime(year, mm, dd);
                }
            }
        }
        return null;
    }

    public async Task<SyncResult> SyncFromFolderAsync(string folderPath, CancellationToken cancellationToken = default)
    {
        string? latestFile = FindLatestZv28File(folderPath);
        if (string.IsNullOrWhiteSpace(latestFile))
        {
            _logger($"⚠️ No ZV28 Excel file (*.xlsx) found in folder: {folderPath}");
            return new SyncResult
            {
                TaskName = "Weekly Demand Sync (ZV28)",
                Division = "ZV28",
                Success = false,
                ErrorMessage = $"No ZV28 .xlsx file found in {folderPath}"
            };
        }

        return await SyncFileAsync(latestFile, cancellationToken);
    }

    public async Task<SyncResult> SyncFileAsync(string excelFilePath, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var result = new SyncResult { TaskName = "Weekly Demand Sync (ZV28)", Division = "ZV28" };

        _logger("------------------------------------------------------------");
        _logger($"[START] Syncing Weekly Demand (ZV28): {Path.GetFileName(excelFilePath)}");
        _logger($"Path: {excelFilePath}");

        try
        {
            if (!File.Exists(excelFilePath))
                throw new FileNotFoundException("ZV28 Excel file not found.", excelFilePath);

            await EnsureDestinationTableExistsAsync(cancellationToken);

            var (dt, weekCount, deviceCount) = ParseZv28Workbook(excelFilePath);
            result.RecordsExtracted = dt.Rows.Count;
            _logger($"Extracted {dt.Rows.Count:N0} weekly demand rows ({deviceCount:N0} devices x {weekCount} weeks; DemandPerDay=/6, WipMin=30%, WipMax=2x).");

            if (dt.Rows.Count == 0)
            {
                _logger("⚠️ No active weekly demand rows (> 0) found in ZV28 workbook.");
                result.Success = true;
                return result;
            }

            result.RecordsUpserted = await ReplaceWeeklyDemandAsync(dt, cancellationToken);
            _logger($"✅ Upserted & synced {result.RecordsUpserted:N0} rows into [dbo].[CI_WeeklyDemand].");

            var alertSvc = new WipAlertHistoryService(_destConnStr, _logger);
            await alertSvc.EvaluateAndLogBreachesAsync(null, cancellationToken);

            result.Success = true;
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;
            _logger($"❌ Error syncing Weekly Demand (ZV28): {ex.Message}");
        }
        finally
        {
            sw.Stop();
            result.Duration = sw.Elapsed;
            _logger($"[END] Weekly Demand Sync finished in {sw.Elapsed.TotalSeconds:F2}s.");
        }

        return result;
    }

    // Zero-dependency OpenXML ZIP parser supporting live Excel locks (FileShare.ReadWrite)
    private static (DataTable Table, int WeekCount, int DeviceCount) ParseZv28Workbook(string excelFilePath)
    {
        var dt = new DataTable();
        dt.Columns.Add("DeviceCode", typeof(string));
        dt.Columns.Add("WeekCode", typeof(int));
        dt.Columns.Add("DemandYear", typeof(int));
        dt.Columns.Add("DemandWeek", typeof(int));
        dt.Columns.Add("DemandPerWeek", typeof(decimal));
        dt.Columns.Add("DemandPerDay", typeof(decimal));
        dt.Columns.Add("WipMin", typeof(decimal));
        dt.Columns.Add("WipMax", typeof(decimal));
        dt.Columns.Add("MatGroup", typeof(string));
        dt.Columns.Add("DeviceDesc", typeof(string));
        dt.Columns.Add("MrpController", typeof(string));
        dt.Columns.Add("UoM", typeof(string));
        dt.Columns.Add("StockQty", typeof(decimal));
        dt.Columns.Add("SourceFile", typeof(string));
        dt.Columns.Add("SnapshotDate", typeof(DateTime));

        string fileName = Path.GetFileName(excelFilePath);
        DateTime snapshotDate = TryParseSnapshotDate(fileName) ?? File.GetLastWriteTime(excelFilePath).Date;

        using var fs = new FileStream(excelFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);

        var sharedStrings = ReadSharedStrings(zip);
        var sheetEntry = ResolveTargetWorksheetEntry(zip)
            ?? throw new InvalidDataException("No worksheet XML found inside the .xlsx archive.");

        XDocument sheetDoc;
        using (var s = sheetEntry.Open())
        {
            sheetDoc = XDocument.Load(s);
        }

        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var rows = sheetDoc.Descendants(ns + "row").ToList();
        if (rows.Count < 2)
            return (dt, 0, 0);

        int headerRowIdx = -1;
        Dictionary<int, string> headerCols = new();

        for (int i = 0; i < Math.Min(10, rows.Count); i++)
        {
            var cellMap = ReadRowCells(rows[i], ns, sharedStrings);
            bool hasMaterial = cellMap.Values.Any(v => string.Equals(v.Trim(), "Material", StringComparison.OrdinalIgnoreCase));
            bool hasWeekCol = cellMap.Values.Any(v => WeekHeaderRegex.IsMatch(v.Trim()));
            if (hasMaterial && hasWeekCol)
            {
                headerRowIdx = i;
                headerCols = cellMap;
                break;
            }
        }

        if (headerRowIdx < 0)
            throw new InvalidDataException("Could not find ZV28 header row containing 'Material' and YYYYWW week columns.");

        int colMatGrp = FindColumnIndex(headerCols, "Mat.Grp.", "MatGrp", "Mat.Group");
        int colMaterial = FindColumnIndex(headerCols, "Material", "DeviceCode", "Device");
        int colMrp = FindColumnIndex(headerCols, "MRP");
        int colUom = FindColumnIndex(headerCols, "UoM", "BUn");
        int colStock = FindColumnIndex(headerCols, "Stock(IND1)", "Stock");

        // Second "Description" column right after Material is the Device/Material description
        int colDesc = headerCols
            .Where(kv => kv.Key > colMaterial && kv.Value.Trim().Equals("Description", StringComparison.OrdinalIgnoreCase))
            .Select(kv => kv.Key)
            .DefaultIfEmpty(-1)
            .First();

        var weekColumns = new List<(int ColIdx, int WeekCode, int Year, int Week)>();
        foreach (var kv in headerCols.OrderBy(x => x.Key))
        {
            var m = WeekHeaderRegex.Match(kv.Value.Trim());
            if (m.Success)
            {
                int year = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int week = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                int weekCode = year * 100 + week;
                weekColumns.Add((kv.Key, weekCode, year, week));
            }
        }

        if (colMaterial < 0 || weekColumns.Count == 0)
            throw new InvalidDataException("Missing Material column or YYYYWW weekly columns in ZV28 file.");

        // Aggregate duplicate (DeviceCode, WeekCode) entries within the same sheet
        var aggregated = new Dictionary<(string Device, int WeekCode), (int Year, int Week, decimal Qty, string MatGrp, string Desc, string Mrp, string Uom, decimal Stock)>();
        var distinctDevices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int r = headerRowIdx + 1; r < rows.Count; r++)
        {
            var cells = ReadRowCells(rows[r], ns, sharedStrings);
            if (!cells.TryGetValue(colMaterial, out var rawMat)) continue;

            string deviceCode = NormalizeCode(rawMat);
            if (string.IsNullOrWhiteSpace(deviceCode)) continue;

            string matGrp = colMatGrp >= 0 && cells.TryGetValue(colMatGrp, out var mg) ? mg.Trim() : "";
            string desc = colDesc >= 0 && cells.TryGetValue(colDesc, out var ds) ? CleanText(ds, 250) : "";
            string mrp = colMrp >= 0 && cells.TryGetValue(colMrp, out var mp) ? mp.Trim() : "";
            string uom = colUom >= 0 && cells.TryGetValue(colUom, out var um) ? um.Trim() : "";
            decimal stock = colStock >= 0 && cells.TryGetValue(colStock, out var sk) ? ParseDecimal(sk) : 0m;

            foreach (var wc in weekColumns)
            {
                if (!cells.TryGetValue(wc.ColIdx, out var rawVal)) continue;
                decimal qty = ParseDecimal(rawVal);
                if (qty <= 0m) continue;

                distinctDevices.Add(deviceCode);
                var key = (deviceCode, wc.WeekCode);
                if (aggregated.TryGetValue(key, out var existing))
                {
                    aggregated[key] = (
                        existing.Year,
                        existing.Week,
                        existing.Qty + qty,
                        string.IsNullOrEmpty(existing.MatGrp) ? matGrp : existing.MatGrp,
                        string.IsNullOrEmpty(existing.Desc) ? desc : existing.Desc,
                        string.IsNullOrEmpty(existing.Mrp) ? mrp : existing.Mrp,
                        string.IsNullOrEmpty(existing.Uom) ? uom : existing.Uom,
                        existing.Stock > 0 ? existing.Stock : stock);
                }
                else
                {
                    aggregated[key] = (wc.Year, wc.Week, qty, matGrp, desc, mrp, uom, stock);
                }
            }
        }

        foreach (var kv in aggregated.OrderBy(x => x.Key.Device).ThenBy(x => x.Key.WeekCode))
        {
            decimal weeklyQty = Math.Round(kv.Value.Qty, 2);
            decimal dailyQty = Math.Round(weeklyQty / WorkingDaysPerWeek, 4);
            decimal wipMin = Math.Round(dailyQty * WipMinRatio, 4);
            decimal wipMax = Math.Round(wipMin * WipMaxMultiplier, 4);

            dt.Rows.Add(
                kv.Key.Device,
                kv.Key.WeekCode,
                kv.Value.Year,
                kv.Value.Week,
                weeklyQty,
                dailyQty,
                wipMin,
                wipMax,
                string.IsNullOrEmpty(kv.Value.MatGrp) ? (object)DBNull.Value : kv.Value.MatGrp,
                string.IsNullOrEmpty(kv.Value.Desc) ? (object)DBNull.Value : kv.Value.Desc,
                string.IsNullOrEmpty(kv.Value.Mrp) ? (object)DBNull.Value : kv.Value.Mrp,
                string.IsNullOrEmpty(kv.Value.Uom) ? (object)DBNull.Value : kv.Value.Uom,
                Math.Round(kv.Value.Stock, 2),
                fileName,
                snapshotDate);
        }

        return (dt, weekColumns.Count, distinctDevices.Count);
    }

    // Transactional replace-upsert so changing weekly schedules always reflect the latest ZV28 forecast
    private async Task<int> ReplaceWeeklyDemandAsync(DataTable dt, CancellationToken cancellationToken)
    {
        using var conn = new SqlConnection(_destConnStr);
        await conn.OpenAsync(cancellationToken);

        const string createStage = @"
CREATE TABLE #Stage_WeeklyDemand (
    [DeviceCode]     NVARCHAR(100)  NOT NULL,
    [WeekCode]       INT            NOT NULL,
    [DemandYear]     INT            NOT NULL,
    [DemandWeek]     INT            NOT NULL,
    [DemandPerWeek]  DECIMAL(18, 2) NOT NULL,
    [DemandPerDay]   DECIMAL(18, 4) NOT NULL,
    [WipMin]         DECIMAL(18, 4) NOT NULL,
    [WipMax]         DECIMAL(18, 4) NOT NULL,
    [MatGroup]       NVARCHAR(50)   NULL,
    [DeviceDesc]     NVARCHAR(250)  NULL,
    [MrpController]  NVARCHAR(50)   NULL,
    [UoM]            NVARCHAR(20)   NULL,
    [StockQty]       DECIMAL(18, 2) NULL,
    [SourceFile]     NVARCHAR(255)  NULL,
    [SnapshotDate]   DATE           NULL
);";

        using (var cmdCreate = new SqlCommand(createStage, conn))
        {
            await cmdCreate.ExecuteNonQueryAsync(cancellationToken);
        }

        using (var bcp = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, null))
        {
            bcp.DestinationTableName = "#Stage_WeeklyDemand";
            bcp.BulkCopyTimeout = 300;
            bcp.BatchSize = 5000;
            foreach (DataColumn col in dt.Columns)
            {
                bcp.ColumnMappings.Add(col.ColumnName, col.ColumnName);
            }
            await bcp.WriteToServerAsync(dt, cancellationToken);
        }

        const string mergeSql = @"
BEGIN TRANSACTION;
BEGIN TRY
    MERGE INTO [dbo].[CI_WeeklyDemand] AS t
    USING #Stage_WeeklyDemand AS s
    ON t.DeviceCode = s.DeviceCode AND t.WeekCode = s.WeekCode
    WHEN MATCHED THEN
        UPDATE SET
            t.DemandYear    = s.DemandYear,
            t.DemandWeek    = s.DemandWeek,
            t.DemandPerWeek = s.DemandPerWeek,
            t.DemandPerDay  = s.DemandPerDay,
            t.WipMin        = s.WipMin,
            t.WipMax        = s.WipMax,
            t.MatGroup      = s.MatGroup,
            t.DeviceDesc    = s.DeviceDesc,
            t.MrpController = s.MrpController,
            t.UoM           = s.UoM,
            t.StockQty      = s.StockQty,
            t.SourceFile    = s.SourceFile,
            t.SnapshotDate  = s.SnapshotDate,
            t.LastSyncDate  = GETDATE()
    WHEN NOT MATCHED BY TARGET THEN
        INSERT (DeviceCode, WeekCode, DemandYear, DemandWeek, DemandPerWeek, DemandPerDay, WipMin, WipMax,
                MatGroup, DeviceDesc, MrpController, UoM, StockQty, SourceFile, SnapshotDate, LastSyncDate)
        VALUES (s.DeviceCode, s.WeekCode, s.DemandYear, s.DemandWeek, s.DemandPerWeek, s.DemandPerDay, s.WipMin, s.WipMax,
                s.MatGroup, s.DeviceDesc, s.MrpController, s.UoM, s.StockQty, s.SourceFile, s.SnapshotDate, GETDATE())
    WHEN NOT MATCHED BY SOURCE THEN
        DELETE;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

DROP TABLE #Stage_WeeklyDemand;";

        using var cmdMerge = new SqlCommand(mergeSql, conn) { CommandTimeout = 300 };
        await cmdMerge.ExecuteNonQueryAsync(cancellationToken);
        return dt.Rows.Count;
    }

    private static List<string> ReadSharedStrings(ZipArchive zip)
    {
        var list = new List<string>();
        var entry = zip.GetEntry("xl/sharedStrings.xml");
        if (entry == null) return list;

        using var s = entry.Open();
        var doc = XDocument.Load(s);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        foreach (var si in doc.Descendants(ns + "si"))
        {
            list.Add(string.Concat(si.Descendants(ns + "t").Select(t => t.Value)));
        }
        return list;
    }

    private static ZipArchiveEntry? ResolveTargetWorksheetEntry(ZipArchive zip)
    {
        var wbEntry = zip.GetEntry("xl/workbook.xml");
        var relEntry = zip.GetEntry("xl/_rels/workbook.xml.rels");
        if (wbEntry != null && relEntry != null)
        {
            using var wbStream = wbEntry.Open();
            using var relStream = relEntry.Open();
            var wbDoc = XDocument.Load(wbStream);
            var relDoc = XDocument.Load(relStream);

            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XNamespace rNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            XNamespace relNs = "http://schemas.openxmlformats.org/package/2006/relationships";

            var sheets = wbDoc.Descendants(ns + "sheet").ToList();
            var targetSheet = sheets.FirstOrDefault(x =>
                string.Equals(x.Attribute("name")?.Value, "ZV28", StringComparison.OrdinalIgnoreCase))
                ?? sheets.FirstOrDefault();

            string? rId = targetSheet?.Attribute(rNs + "id")?.Value;
            if (!string.IsNullOrEmpty(rId))
            {
                string? targetPath = relDoc.Descendants(relNs + "Relationship")
                    .FirstOrDefault(x => string.Equals(x.Attribute("Id")?.Value, rId, StringComparison.OrdinalIgnoreCase))
                    ?.Attribute("Target")?.Value;
                if (!string.IsNullOrEmpty(targetPath))
                {
                    string normalized = targetPath.TrimStart('/');
                    if (!normalized.StartsWith("xl/", StringComparison.OrdinalIgnoreCase))
                        normalized = "xl/" + normalized;
                    var matched = zip.GetEntry(normalized);
                    if (matched != null) return matched;
                }
            }
        }

        return zip.GetEntry("xl/worksheets/sheet1.xml")
            ?? zip.Entries.FirstOrDefault(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase));
    }

    private static Dictionary<int, string> ReadRowCells(XElement row, XNamespace ns, List<string> sharedStrings)
    {
        var map = new Dictionary<int, string>();
        int fallbackIdx = 0;

        foreach (var c in row.Elements(ns + "c"))
        {
            string? cellRef = c.Attribute("r")?.Value;
            int colIdx = !string.IsNullOrEmpty(cellRef) ? ColumnLettersToIndex(cellRef) : fallbackIdx;
            fallbackIdx = colIdx + 1;

            string? cellType = c.Attribute("t")?.Value;
            string val = "";
            if (cellType == "s")
            {
                string? idxStr = c.Element(ns + "v")?.Value;
                if (int.TryParse(idxStr, out int sIdx) && sIdx >= 0 && sIdx < sharedStrings.Count)
                    val = sharedStrings[sIdx];
            }
            else if (cellType == "inlineStr")
            {
                val = string.Concat(c.Descendants(ns + "t").Select(t => t.Value));
            }
            else
            {
                val = c.Element(ns + "v")?.Value ?? "";
            }

            map[colIdx] = val;
        }

        return map;
    }

    private static int ColumnLettersToIndex(string cellRef)
    {
        var m = CellColRegex.Match(cellRef);
        if (!m.Success) return 0;
        int idx = 0;
        foreach (char ch in m.Groups[1].Value)
        {
            idx = idx * 26 + (ch - 'A' + 1);
        }
        return idx - 1;
    }

    private static int FindColumnIndex(Dictionary<int, string> headers, params string[] names)
    {
        foreach (var kv in headers.OrderBy(x => x.Key))
        {
            string h = kv.Value.Trim();
            foreach (var name in names)
            {
                if (string.Equals(h, name, StringComparison.OrdinalIgnoreCase))
                    return kv.Key;
            }
        }
        return -1;
    }

    private static string NormalizeCode(string raw)
    {
        string s = (raw ?? "").Trim();
        if (string.IsNullOrEmpty(s)) return "";
        if (decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var num)
            && num == Math.Truncate(num)
            && !s.Contains('-')
            && s.All(ch => char.IsDigit(ch) || ch == '.' || ch == 'E' || ch == 'e' || ch == '+'))
        {
            return ((long)num).ToString(CultureInfo.InvariantCulture);
        }
        return s;
    }

    private static decimal ParseDecimal(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return 0m;
        string cleaned = raw.Trim().Replace(",", "");
        return decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var val) ? val : 0m;
    }

    private static string CleanText(string raw, int maxLen)
    {
        string s = (raw ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        return s.Length > maxLen ? s[..maxLen] : s;
    }
}
