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

// Syncs monthly AMCI Project Savings Tracker Excel workbooks into CI_LSS with immutable Initial Savings baseline lock & 12-month rolling forecast normalization
public class SavingsTrackerSyncService
{
    private const int StandardRollingMonths = 12;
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
        [ProjectID]              NVARCHAR(50)   NOT NULL,
        [ProjectName]            NVARCHAR(300)  NOT NULL,
        [ProjectStatus]          NVARCHAR(100)  NULL,
        [SavingStatus]           NVARCHAR(100)  NULL,
        [ProjectLead]            NVARCHAR(150)  NULL,
        [ProductLine]            NVARCHAR(150)  NULL,
        [Department]             NVARCHAR(150)  NOT NULL,
        [BusinessUnit]           NVARCHAR(150)  NULL,
        [ProductivityRule]       NVARCHAR(200)  NULL,
        [SavingsType]            NVARCHAR(100)  NULL,
        [Site]                   NVARCHAR(50)   NULL,
        [SustainEta]             NVARCHAR(50)   NULL,
        [SdaisStatus]            NVARCHAR(50)   NULL,
        [InitialCommitmentMonth] DATE           NULL,
        [InitialSavingsUsd]      DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [InitialTotal12MUsd]     DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [InitialSourceFile]      NVARCHAR(300)  NULL,
        [ActualMonthsCount]      INT            NOT NULL DEFAULT (0),
        [ForecastMonthsCount]    INT            NOT NULL DEFAULT (0),
        [RunRateSavingsUsd]      DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [PlanTotalUsd]           DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ActualPriorYearUsd]     DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ActualYtdUsd]           DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ForecastRemainingUsd]   DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ForecastFutureUsd]      DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [TotalActualUsd]         DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [TotalForecastUsd]       DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [TotalSavingsUsd]        DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [FiscalYear]             INT            NOT NULL DEFAULT (2026),
        [ReportMonth]            NVARCHAR(30)   NULL,
        [SourceFile]             NVARCHAR(300)  NULL,
        [LastSyncDate]           DATETIME       NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_SavingsProject] PRIMARY KEY CLUSTERED ([ProjectID] ASC)
    );
END
ELSE
BEGIN
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'InitialCommitmentMonth')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [InitialCommitmentMonth] DATE NULL;
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'InitialSavingsUsd')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [InitialSavingsUsd] DECIMAL(18, 2) NOT NULL DEFAULT (0);
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'InitialTotal12MUsd')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [InitialTotal12MUsd] DECIMAL(18, 2) NOT NULL DEFAULT (0);
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'InitialSourceFile')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [InitialSourceFile] NVARCHAR(300) NULL;
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'ActualMonthsCount')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [ActualMonthsCount] INT NOT NULL DEFAULT (0);
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'ForecastMonthsCount')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [ForecastMonthsCount] INT NOT NULL DEFAULT (0);
END;

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_CI_SavingsProject_Department' AND object_id = OBJECT_ID('dbo.CI_SavingsProject'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_SavingsProject_Department]
        ON [dbo].[CI_SavingsProject] ([Department] ASC, [ProjectStatus] ASC)
        INCLUDE ([ProductLine], [SavingStatus], [InitialCommitmentMonth], [InitialSavingsUsd], [TotalActualUsd], [TotalForecastUsd], [TotalSavingsUsd]);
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
        [IsAutoRolled] BIT            NOT NULL DEFAULT (0),
        [LastSyncDate] DATETIME       NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_SavingsMonthly] PRIMARY KEY CLUSTERED ([ProjectID] ASC, [PeriodDate] ASC)
    );
END
ELSE
BEGIN
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsMonthly') AND name = 'IsAutoRolled')
        ALTER TABLE [dbo].[CI_SavingsMonthly] ADD [IsAutoRolled] BIT NOT NULL DEFAULT (0);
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
        _logger("✅ Savings Tracker tables & columns verified in CI_LSS.");
    }

    public static List<string> DiscoverMonthlyFiles(string rootFolder)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(rootFolder) || !Directory.Exists(rootFolder))
            return results;

        try
        {
            // IgnoreInaccessible + MaxRecursionDepth prevents UI hangs/errors on large or protected roots
            var opts = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                MaxRecursionDepth = 3,
                AttributesToSkip = FileAttributes.System | FileAttributes.Hidden
            };

            var files = Directory.EnumerateFiles(rootFolder, "*.xlsx", opts)
                .Where(f => !Path.GetFileName(f).StartsWith("~$", StringComparison.OrdinalIgnoreCase))
                .Where(f =>
                {
                    string name = Path.GetFileName(f);
                    return name.Contains("Savings Tracker", StringComparison.OrdinalIgnoreCase)
                        || (name.Contains("AMCI", StringComparison.OrdinalIgnoreCase) && name.Contains("Batam", StringComparison.OrdinalIgnoreCase));
                })
                .Take(200)
                .OrderByDescending(f => ComputeFilePeriodSortKey(f))
                .ThenByDescending(File.GetLastWriteTime)
                .ToList();

            results.AddRange(files);
        }
        catch { }

        return results;
    }

    public static string? FindLatestSavingsFile(string rootFolder) => DiscoverMonthlyFiles(rootFolder).FirstOrDefault();

    public static string? AutoDetectOneDriveSavingsFolder()
    {
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(userProfile) || !Directory.Exists(userProfile))
            return null;

        var candidates = new List<string>
        {
            Path.Combine(userProfile, "Excelitas Technologies Corp", "AM - Master AMCI Project Saving Tracker", "FY26"),
            Path.Combine(userProfile, "Excelitas Technologies Corp", "AM - Master AMCI Project Saving Tracker"),
            Path.Combine(userProfile, "OneDrive - Excelitas Technologies Corp", "Master AMCI Project Saving Tracker")
        };

        string? odComm = Environment.GetEnvironmentVariable("OneDriveCommercial");
        if (!string.IsNullOrWhiteSpace(odComm))
        {
            candidates.Add(Path.Combine(odComm, "AM - Master AMCI Project Saving Tracker", "FY26"));
            candidates.Add(Path.Combine(odComm, "Master AMCI Project Saving Tracker"));
        }

        foreach (var path in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (Directory.Exists(path) && DiscoverMonthlyFiles(path).Count > 0)
                    return path;
            }
            catch { }
        }
        return null;
    }

    public static int ComputeFilePeriodSortKey(string fullPath)
    {
        int year = 0, month = 0;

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

    public async Task<SyncResult> SyncFromSharePointUrlAsync(string sharePointUrl, CancellationToken cancellationToken = default)
    {
        var result = new SyncResult { TaskName = "AMCI Savings Tracker (SharePoint)", Division = "ALL" };
        if (string.IsNullOrWhiteSpace(sharePointUrl))
        {
            result.ErrorMessage = "SharePoint URL is empty.";
            return result;
        }

        string cleanUrl = sharePointUrl.Trim();
        bool isFolderUrl = cleanUrl.Contains("/:f:/", StringComparison.OrdinalIgnoreCase)
            || !ExtractFileNameFromUrl(cleanUrl).EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase);

        // 1. Resolve SharePoint URL directly to local OneDrive-synced path when available (avoids HTTP 403 SSO)
        string? localMatch = TryResolveSharePointToLocalPath(cleanUrl);
        if (!string.IsNullOrWhiteSpace(localMatch))
        {
            if (Directory.Exists(localMatch))
            {
                _logger($"✅ SharePoint folder mapped locally via OneDrive: {localMatch}");
                return await SyncFromFolderAsync(localMatch, cancellationToken);
            }
            if (File.Exists(localMatch))
            {
                _logger($"✅ SharePoint file mapped locally via OneDrive: {localMatch}");
                return await SyncFileAsync(localMatch, cancellationToken);
            }
        }

        string? tempFile = null;
        try
        {
            string fileName = ExtractFileNameFromUrl(cleanUrl);
            if (!isFolderUrl)
            {
                string downloadUrl = BuildSharePointDownloadUrl(cleanUrl);
                _logger($"Downloading AMCI Savings Tracker from SharePoint: {fileName}...");

                using var handler = new HttpClientHandler
                {
                    UseDefaultCredentials = true,
                    Credentials = CredentialCache.DefaultCredentials,
                    AllowAutoRedirect = true,
                    AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
                };
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(5) };
                client.DefaultRequestHeaders.UserAgent.ParseAdd("CISyncHub/1.0");

                using var resp = await client.GetAsync(downloadUrl, cancellationToken);
                if (resp.IsSuccessStatusCode)
                {
                    byte[] bytes = await resp.Content.ReadAsByteArrayAsync(cancellationToken);
                    if (bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B)
                    {
                        tempFile = Path.Combine(Path.GetTempPath(), $"CISyncHub_{Guid.NewGuid():N}_{fileName}");
                        await File.WriteAllBytesAsync(tempFile, bytes, cancellationToken);
                        _logger($"✅ Downloaded {bytes.Length / 1024.0:N1} KB from SharePoint.");
                        return await SyncFileAsync(tempFile, cancellationToken, displayFileName: fileName);
                    }
                }

                // 2. Fallback: Windows WebDAV UNC path (uses cached Windows/Office session if WebClient is active)
                string? webDavPath = TryBuildWebDavPath(cleanUrl);
                if (!string.IsNullOrWhiteSpace(webDavPath) && File.Exists(webDavPath))
                {
                    _logger($"✅ Reading via SharePoint WebDAV: {fileName}");
                    return await SyncFileAsync(webDavPath, cancellationToken, displayFileName: fileName);
                }

                // 3. Fallback: Open direct download in signed-in browser (Edge/Chrome) and auto-import from Downloads
                _logger("⚠️ SharePoint requires Microsoft 365 browser sign-in (HTTP 403). Opening download in your signed-in browser...");
                string? browserDownloaded = await DownloadViaBrowserAndWatchAsync(downloadUrl, fileName, cancellationToken);
                if (!string.IsNullOrWhiteSpace(browserDownloaded))
                {
                    _logger($"✅ Detected downloaded file in Downloads: {Path.GetFileName(browserDownloaded)}");
                    return await SyncFileAsync(browserDownloaded, cancellationToken);
                }

                result.ErrorMessage = "SharePoint requires Microsoft 365 SSO (HTTP 403). File did not arrive in Downloads within 5 minutes. Tip: Click 'Sync' once in SharePoint to map via OneDrive, or pick the downloaded .xlsx file in Option 1.";
                _logger($"⚠️ {result.ErrorMessage}");
                return result;
            }
            else
            {
                // Folder URL (/:f:/) not synced to OneDrive yet — check WebDAV or open in browser & watch Downloads
                string? webDavFolder = TryBuildWebDavPath(cleanUrl);
                if (!string.IsNullOrWhiteSpace(webDavFolder) && Directory.Exists(webDavFolder))
                {
                    _logger($"✅ Reading SharePoint folder via WebDAV: {webDavFolder}");
                    return await SyncFromFolderAsync(webDavFolder, cancellationToken);
                }

                _logger("ℹ️ SharePoint folder URL detected (not synced locally). Opening folder in browser — download the .xlsx or click 'Sync' to OneDrive...");
                string? downloaded = await DownloadViaBrowserAndWatchAsync(cleanUrl, "Savings Tracker", cancellationToken);
                if (!string.IsNullOrWhiteSpace(downloaded))
                {
                    _logger($"✅ Detected downloaded file in Downloads: {Path.GetFileName(downloaded)}");
                    return await SyncFileAsync(downloaded, cancellationToken);
                }

                result.ErrorMessage = "SharePoint folder URL requires OneDrive Sync (HTTP 403 on direct API). Click 'Sync' in the opened SharePoint folder once so CISyncHub auto-reads every monthly folder locally.";
                _logger($"⚠️ {result.ErrorMessage}");
                return result;
            }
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

    // Maps https://tenant.sharepoint.com/:f:/r/sites/Site/Lib/SubPath to local OneDrive synced folder/file
    private static string? TryResolveSharePointToLocalPath(string url)
    {
        try
        {
            var uri = new Uri(url);
            string decodedPath = Uri.UnescapeDataString(uri.AbsolutePath);
            int sitesIdx = decodedPath.IndexOf("/sites/", StringComparison.OrdinalIgnoreCase);
            if (sitesIdx < 0) return null;

            string[] parts = decodedPath[(sitesIdx + 7)..].Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) return null;

            string siteName = parts[0];
            string libraryName = parts[1];
            string subPath = parts.Length > 2 ? Path.Combine(parts.Skip(2).ToArray()) : "";

            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var roots = new List<string>();
            foreach (var env in new[] { "OneDriveCommercial", "OneDrive" })
            {
                string? val = Environment.GetEnvironmentVariable(env);
                if (!string.IsNullOrWhiteSpace(val) && Directory.Exists(val)) roots.Add(val);
            }
            string corpRoot = Path.Combine(userProfile, "Excelitas Technologies Corp");
            if (Directory.Exists(corpRoot)) roots.Add(corpRoot);

            foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string direct = Path.Combine(root, $"{siteName} - {libraryName}", subPath);
                if (File.Exists(direct) || Directory.Exists(direct)) return direct;

                string directLib = Path.Combine(root, libraryName, subPath);
                if (File.Exists(directLib) || Directory.Exists(directLib)) return directLib;

                string parentLib = Path.Combine(root, $"{siteName} - {libraryName}");
                if (Directory.Exists(parentLib) && DiscoverMonthlyFiles(parentLib).Count > 0) return parentLib;
            }
        }
        catch { }
        return null;
    }

    private static string? TryBuildWebDavPath(string url)
    {
        try
        {
            var uri = new Uri(url);
            string decoded = Uri.UnescapeDataString(uri.AbsolutePath);
            int sitesIdx = decoded.IndexOf("/sites/", StringComparison.OrdinalIgnoreCase);
            if (sitesIdx < 0) return null;
            string rel = decoded[sitesIdx..].Trim('/').Replace('/', '\\');
            return $@"\\{uri.Host}@SSL\DavWWWRoot\{rel}";
        }
        catch { return null; }
    }

    private async Task<string?> DownloadViaBrowserAndWatchAsync(string url, string hintName, CancellationToken ct)
    {
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (!Directory.Exists(downloads)) return null;

        DateTime startedAt = DateTime.Now.AddSeconds(-2);
        var before = new HashSet<string>(Directory.EnumerateFiles(downloads, "*.xlsx"), StringComparer.OrdinalIgnoreCase);

        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger($"⚠️ Could not launch browser: {ex.Message}");
            return null;
        }

        // Watch Downloads up to 5 minutes (300s) for browser-authenticated SharePoint download
        for (int i = 0; i < 300; i++)
        {
            await Task.Delay(1000, ct);
            if (i > 0 && i % 30 == 0)
                _logger($"⏳ Waiting for SharePoint download in Downloads... ({i}s / 300s)");
            var candidate = Directory.EnumerateFiles(downloads, "*.xlsx")
                .Where(f => !Path.GetFileName(f).StartsWith("~$", StringComparison.OrdinalIgnoreCase))
                .Where(f => !before.Contains(f) || File.GetLastWriteTime(f) >= startedAt)
                .Where(f =>
                {
                    string n = Path.GetFileName(f);
                    return n.Contains("Savings", StringComparison.OrdinalIgnoreCase)
                        || n.Contains("AMCI", StringComparison.OrdinalIgnoreCase)
                        || n.Equals(hintName, StringComparison.OrdinalIgnoreCase);
                })
                .OrderByDescending(File.GetLastWriteTime)
                .FirstOrDefault();

            if (candidate != null)
            {
                await Task.Delay(800, ct);
                return candidate;
            }
        }
        return null;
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
            int autoRolledCount = parsed.MonthlyRows.Count(m => m.IsAutoRolled);
            _logger($"Parsed {parsed.RefMappings.Count:N0} Reference mappings, {parsed.Projects.Count:N0} projects, {parsed.MonthlyRows.Count:N0} monthly rows ({autoRolledCount:N0} auto-rolled to keep 12M forecast) [FY{parsed.FiscalYear} {parsed.ReportMonth}].");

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
                // 1. Upsert Reference Table mappings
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

                // 2. Stage + MERGE CI_SavingsProject so locked InitialCommitmentMonth & InitialSavingsUsd are NEVER overwritten
                using (var cmdStage = new SqlCommand(@"
                    CREATE TABLE #Stage_SavingsProject (
                        [ProjectID]              NVARCHAR(50)   NOT NULL,
                        [ProjectName]            NVARCHAR(300)  NOT NULL,
                        [ProjectStatus]          NVARCHAR(100)  NULL,
                        [SavingStatus]           NVARCHAR(100)  NULL,
                        [ProjectLead]            NVARCHAR(150)  NULL,
                        [ProductLine]            NVARCHAR(150)  NULL,
                        [Department]             NVARCHAR(150)  NOT NULL,
                        [BusinessUnit]           NVARCHAR(150)  NULL,
                        [ProductivityRule]       NVARCHAR(200)  NULL,
                        [SavingsType]            NVARCHAR(100)  NULL,
                        [Site]                   NVARCHAR(50)   NULL,
                        [SustainEta]             NVARCHAR(50)   NULL,
                        [SdaisStatus]            NVARCHAR(50)   NULL,
                        [InitialCommitmentMonth] DATE           NULL,
                        [InitialSavingsUsd]      DECIMAL(18, 2) NOT NULL,
                        [InitialTotal12MUsd]     DECIMAL(18, 2) NOT NULL,
                        [InitialSourceFile]      NVARCHAR(300)  NULL,
                        [ActualMonthsCount]      INT            NOT NULL,
                        [ForecastMonthsCount]    INT            NOT NULL,
                        [RunRateSavingsUsd]      DECIMAL(18, 2) NOT NULL,
                        [PlanTotalUsd]           DECIMAL(18, 2) NOT NULL,
                        [ActualPriorYearUsd]     DECIMAL(18, 2) NOT NULL,
                        [ActualYtdUsd]           DECIMAL(18, 2) NOT NULL,
                        [ForecastRemainingUsd]   DECIMAL(18, 2) NOT NULL,
                        [ForecastFutureUsd]      DECIMAL(18, 2) NOT NULL,
                        [TotalActualUsd]         DECIMAL(18, 2) NOT NULL,
                        [TotalForecastUsd]       DECIMAL(18, 2) NOT NULL,
                        [TotalSavingsUsd]        DECIMAL(18, 2) NOT NULL,
                        [FiscalYear]             INT            NOT NULL,
                        [ReportMonth]            NVARCHAR(30)   NULL,
                        [SourceFile]             NVARCHAR(300)  NULL
                    );", conn, tx))
                {
                    await cmdStage.ExecuteNonQueryAsync(cancellationToken);
                }

                var dtProj = BuildProjectsDataTable(parsed.Projects);
                using (var bulkP = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, tx))
                {
                    bulkP.DestinationTableName = "#Stage_SavingsProject";
                    bulkP.BatchSize = 2000;
                    bulkP.BulkCopyTimeout = 180;
                    foreach (DataColumn col in dtProj.Columns)
                        bulkP.ColumnMappings.Add(col.ColumnName, col.ColumnName);
                    await bulkP.WriteToServerAsync(dtProj, cancellationToken);
                }

                using (var cmdMerge = new SqlCommand(@"
                    MERGE [dbo].[CI_SavingsProject] AS t
                    USING #Stage_SavingsProject AS s
                    ON t.ProjectID = s.ProjectID
                    WHEN MATCHED THEN
                        UPDATE SET
                            t.ProjectName            = s.ProjectName,
                            t.ProjectStatus          = s.ProjectStatus,
                            t.SavingStatus           = s.SavingStatus,
                            t.ProjectLead            = s.ProjectLead,
                            t.ProductLine            = s.ProductLine,
                            t.Department             = s.Department,
                            t.BusinessUnit           = s.BusinessUnit,
                            t.ProductivityRule       = s.ProductivityRule,
                            t.SavingsType            = s.SavingsType,
                            t.Site                   = s.Site,
                            t.SustainEta             = s.SustainEta,
                            t.SdaisStatus            = s.SdaisStatus,
                            t.InitialCommitmentMonth = CASE WHEN t.InitialCommitmentMonth IS NOT NULL THEN t.InitialCommitmentMonth ELSE s.InitialCommitmentMonth END,
                            t.InitialSavingsUsd      = CASE WHEN t.InitialCommitmentMonth IS NOT NULL THEN t.InitialSavingsUsd ELSE s.InitialSavingsUsd END,
                            t.InitialTotal12MUsd     = CASE WHEN t.InitialCommitmentMonth IS NOT NULL THEN t.InitialTotal12MUsd ELSE s.InitialTotal12MUsd END,
                            t.InitialSourceFile      = CASE WHEN t.InitialCommitmentMonth IS NOT NULL THEN t.InitialSourceFile ELSE s.InitialSourceFile END,
                            t.ActualMonthsCount      = s.ActualMonthsCount,
                            t.ForecastMonthsCount    = s.ForecastMonthsCount,
                            t.RunRateSavingsUsd      = s.RunRateSavingsUsd,
                            t.PlanTotalUsd           = s.PlanTotalUsd,
                            t.ActualPriorYearUsd     = s.ActualPriorYearUsd,
                            t.ActualYtdUsd           = s.ActualYtdUsd,
                            t.ForecastRemainingUsd   = s.ForecastRemainingUsd,
                            t.ForecastFutureUsd      = s.ForecastFutureUsd,
                            t.TotalActualUsd         = s.TotalActualUsd,
                            t.TotalForecastUsd       = s.TotalForecastUsd,
                            t.TotalSavingsUsd        = s.TotalSavingsUsd,
                            t.FiscalYear             = s.FiscalYear,
                            t.ReportMonth            = s.ReportMonth,
                            t.SourceFile             = s.SourceFile,
                            t.LastSyncDate           = GETDATE()
                    WHEN NOT MATCHED THEN
                        INSERT (ProjectID, ProjectName, ProjectStatus, SavingStatus, ProjectLead, ProductLine, Department, BusinessUnit,
                                ProductivityRule, SavingsType, Site, SustainEta, SdaisStatus,
                                InitialCommitmentMonth, InitialSavingsUsd, InitialTotal12MUsd, InitialSourceFile,
                                ActualMonthsCount, ForecastMonthsCount,
                                RunRateSavingsUsd, PlanTotalUsd, ActualPriorYearUsd, ActualYtdUsd, ForecastRemainingUsd, ForecastFutureUsd,
                                TotalActualUsd, TotalForecastUsd, TotalSavingsUsd, FiscalYear, ReportMonth, SourceFile, LastSyncDate)
                        VALUES (s.ProjectID, s.ProjectName, s.ProjectStatus, s.SavingStatus, s.ProjectLead, s.ProductLine, s.Department, s.BusinessUnit,
                                s.ProductivityRule, s.SavingsType, s.Site, s.SustainEta, s.SdaisStatus,
                                s.InitialCommitmentMonth, s.InitialSavingsUsd, s.InitialTotal12MUsd, s.InitialSourceFile,
                                s.ActualMonthsCount, s.ForecastMonthsCount,
                                s.RunRateSavingsUsd, s.PlanTotalUsd, s.ActualPriorYearUsd, s.ActualYtdUsd, s.ForecastRemainingUsd, s.ForecastFutureUsd,
                                s.TotalActualUsd, s.TotalForecastUsd, s.TotalSavingsUsd, s.FiscalYear, s.ReportMonth, s.SourceFile, GETDATE());
                    DROP TABLE #Stage_SavingsProject;", conn, tx))
                {
                    await cmdMerge.ExecuteNonQueryAsync(cancellationToken);
                }

                // 3. Refresh Monthly Actual + 12M Rolling Forecast table
                using (var cmdDelM = new SqlCommand("DELETE FROM [dbo].[CI_SavingsMonthly]", conn, tx))
                    await cmdDelM.ExecuteNonQueryAsync(cancellationToken);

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
            _logger($"✅ Merged {parsed.Projects.Count:N0} projects (Initial Savings locked) & {parsed.MonthlyRows.Count:N0} 12M rolling monthly records into CI_LSS.");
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

    private static ParsedWorkbook ParseWorkbook(string xlsxPath, string sourceFileName)
    {
        var output = new ParsedWorkbook();
        using var zip = ZipFile.OpenRead(xlsxPath);

        var sharedStrings = ReadSharedStrings(zip);
        var sheetPaths = ResolveSheetPaths(zip);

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
                    string dept = NormalizeDivisionName(!string.IsNullOrWhiteSpace(div) ? div : bu, pl);

                    output.RefMappings[pl] = new RefMapItem(pl, bu, dept);
                    if (!string.IsNullOrWhiteSpace(bu) && !string.IsNullOrWhiteSpace(div) && !buToDept.ContainsKey(bu))
                        buToDept[bu] = div;
                }
            }
        }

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
        monthCols = monthCols.OrderBy(x => x.PeriodDate).ToList();

        if (output.FiscalYear == 0 && monthCols.Count > 0)
            output.FiscalYear = monthCols.Min(x => x.PeriodDate.Year);
        if (output.FiscalYear == 0)
            output.FiscalYear = DateTime.Today.Year;

        string safeSourceFile = Truncate(sourceFileName, 300);
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var kv in rows.Where(x => x.Key > headerRow).OrderBy(x => x.Key))
        {
            var row = kv.Value;
            string pid = GetCell(row, colProjectId);
            string pname = GetCell(row, colProjectName);

            if (pname.StartsWith("Total", StringComparison.OrdinalIgnoreCase) ||
                pid.StartsWith("X-MAP", StringComparison.OrdinalIgnoreCase))
                break;

            if (string.IsNullOrWhiteSpace(pid) || string.IsNullOrWhiteSpace(pname)) continue;
            if (!seenIds.Add(pid)) continue;

            string pStatus = Truncate(GetCell(row, colProjectStatus), 100);
            string sStatus = Truncate(GetCell(row, colSavingStatus), 100);
            string pl = GetCell(row, colProductLine);
            string bu = GetCell(row, colBuRef);
            string dept = ResolveDepartment(pl, bu, output.RefMappings, buToDept);
            decimal runRate = Math.Round(ParseDecimal(GetCell(row, colRunRate)), 2);

            var rawActuals = new List<MonthlyItem>();
            var rawFcsts = new List<MonthlyItem>();

            foreach (var mc in monthCols)
            {
                decimal amt = Math.Round(ParseDecimal(GetCell(row, mc.Col)), 2);
                if (amt == 0m) continue;

                var item = new MonthlyItem(Truncate(pid, 50), mc.PeriodDate, mc.PeriodDate.Year, mc.PeriodDate.Month, mc.ValueType, amt, false);
                if (mc.ValueType == "ACTUAL") rawActuals.Add(item);
                else rawFcsts.Add(item);
            }

            // Normalize rolling 12-month forecast window (Actual + Forecast = 12 months; shifts forward if Actual = 0)
            var normalized = NormalizeRolling12Months(rawActuals, rawFcsts, pStatus, sStatus, runRate);
            output.MonthlyRows.AddRange(normalized);

            var firstNonZero = normalized.OrderBy(m => m.PeriodDate).FirstOrDefault();
            DateTime? initMonth = firstNonZero?.PeriodDate;
            decimal initUsd = firstNonZero?.AmountUsd ?? 0m;
            decimal initTotal12M = Math.Round(normalized.Sum(m => m.AmountUsd), 2);

            decimal actualYtd = normalized.Where(m => m.ValueType == "ACTUAL" && m.PeriodYear == output.FiscalYear).Sum(m => m.AmountUsd);
            decimal fcstRem = normalized.Where(m => m.ValueType != "ACTUAL" && m.PeriodYear == output.FiscalYear).Sum(m => m.AmountUsd);
            decimal fcstFuture = normalized.Where(m => m.ValueType != "ACTUAL" && m.PeriodYear > output.FiscalYear).Sum(m => m.AmountUsd);
            decimal totalActual = normalized.Where(m => m.ValueType == "ACTUAL").Sum(m => m.AmountUsd);
            decimal totalFcst = normalized.Where(m => m.ValueType != "ACTUAL").Sum(m => m.AmountUsd);
            decimal actualPrior = Math.Round(ParseDecimal(GetCell(row, colActualPrior)), 2);

            output.Projects.Add(new ProjectItem
            {
                ProjectID = Truncate(pid, 50),
                ProjectName = Truncate(pname, 300),
                ProjectStatus = pStatus,
                SavingStatus = sStatus,
                ProjectLead = Truncate(GetCell(row, colProjectLead), 150),
                ProductLine = Truncate(pl, 150),
                Department = Truncate(dept, 150),
                BusinessUnit = Truncate(bu, 150),
                ProductivityRule = Truncate(GetCell(row, colProdRule), 200),
                SavingsType = Truncate(GetCell(row, colSavingsType), 100),
                Site = Truncate(GetCell(row, colSite), 50),
                SustainEta = Truncate(GetCell(row, colSustainEta), 50),
                SdaisStatus = Truncate(GetCell(row, colSdais), 50),
                InitialCommitmentMonth = initMonth,
                InitialSavingsUsd = initUsd,
                InitialTotal12MUsd = initTotal12M,
                InitialSourceFile = initMonth.HasValue ? safeSourceFile : "",
                ActualMonthsCount = normalized.Count(m => m.ValueType == "ACTUAL"),
                ForecastMonthsCount = normalized.Count(m => m.ValueType != "ACTUAL"),
                RunRateSavingsUsd = runRate,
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
                SourceFile = safeSourceFile
            });
        }

        return output;
    }

    private static List<MonthlyItem> NormalizeRolling12Months(
        List<MonthlyItem> rawActuals,
        List<MonthlyItem> rawFcsts,
        string projectStatus,
        string savingStatus,
        decimal runRateSavingsUsd)
    {
        var result = new List<MonthlyItem>(rawActuals);
        bool isClosed = projectStatus.Contains("Cancel", StringComparison.OrdinalIgnoreCase)
            || savingStatus.Equals("Expired", StringComparison.OrdinalIgnoreCase);

        if (isClosed || rawFcsts.Count == 0)
            return result;

        int targetFcstCount = Math.Max(0, StandardRollingMonths - rawActuals.Count);
        if (targetFcstCount == 0)
            return result;

        var orderedFcst = rawFcsts.OrderBy(f => f.PeriodDate).ToList();
        if (orderedFcst.Count >= targetFcstCount)
        {
            result.AddRange(orderedFcst.Take(targetFcstCount));
            return result;
        }

        result.AddRange(orderedFcst);
        var lastFcst = orderedFcst[^1];
        decimal rollRate = lastFcst.AmountUsd != 0m
            ? lastFcst.AmountUsd
            : (runRateSavingsUsd > 0m ? Math.Round(runRateSavingsUsd / StandardRollingMonths, 2) : 0m);

        var existingDates = new HashSet<DateTime>(result.Select(x => x.PeriodDate));
        DateTime nextDate = lastFcst.PeriodDate.AddMonths(1);
        int needed = targetFcstCount - orderedFcst.Count;

        for (int i = 0; i < needed; i++)
        {
            while (existingDates.Contains(nextDate))
                nextDate = nextDate.AddMonths(1);

            result.Add(new MonthlyItem(
                lastFcst.ProjectID, nextDate, nextDate.Year, nextDate.Month, "FCST", Math.Round(rollRate, 2), true));
            existingDates.Add(nextDate);
            nextDate = nextDate.AddMonths(1);
        }

        return result;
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
            list.Add(string.Concat(si.Descendants(ns + "t").Select(t => t.Value)));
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
            return NormalizeDivisionName(div, productLine);

        return NormalizeDivisionName(businessUnit, productLine);
    }

    private static string NormalizeDivisionName(string? divisionOrBu, string? productLine)
    {
        string d = (divisionOrBu ?? string.Empty).Trim();
        string pl = (productLine ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(d)
            || d.Equals("Total Product Lines", StringComparison.OrdinalIgnoreCase)
            || pl.Equals("General", StringComparison.OrdinalIgnoreCase))
        {
            return "General";
        }
        return d;
    }

    private static string BuildSharePointDownloadUrl(string url)
        => url.Contains("download=1", StringComparison.OrdinalIgnoreCase) ? url : (url.Contains('?') ? $"{url}&download=1" : $"{url}?download=1");

    private static string ExtractFileNameFromUrl(string url)
    {
        try
        {
            var uri = new Uri(url);
            string seg = Uri.UnescapeDataString(uri.Segments.LastOrDefault() ?? "AMCI_Savings_Tracker.xlsx").Trim('/');
            return seg.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ? seg : "AMCI_Savings_Tracker.xlsx";
        }
        catch { return "AMCI_Savings_Tracker.xlsx"; }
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
            if (kv.Value.Contains(keyword, StringComparison.OrdinalIgnoreCase)) return kv.Key;
        return fallback;
    }

    private static int FindColIndexExact(Dictionary<int, string> hdr, string keyword, int fallback)
    {
        foreach (var kv in hdr)
            if (kv.Value.Equals(keyword, StringComparison.OrdinalIgnoreCase)) return kv.Key;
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
        dt.Columns.Add("InitialCommitmentMonth", typeof(DateTime));
        dt.Columns.Add("InitialSavingsUsd", typeof(decimal));
        dt.Columns.Add("InitialTotal12MUsd", typeof(decimal));
        dt.Columns.Add("InitialSourceFile", typeof(string));
        dt.Columns.Add("ActualMonthsCount", typeof(int));
        dt.Columns.Add("ForecastMonthsCount", typeof(int));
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
                p.Site, p.SustainEta, p.SdaisStatus,
                p.InitialCommitmentMonth.HasValue ? p.InitialCommitmentMonth.Value : DBNull.Value,
                p.InitialSavingsUsd, p.InitialTotal12MUsd, p.InitialSourceFile,
                p.ActualMonthsCount, p.ForecastMonthsCount,
                p.RunRateSavingsUsd, p.PlanTotalUsd, p.ActualPriorYearUsd, p.ActualYtdUsd,
                p.ForecastRemainingUsd, p.ForecastFutureUsd, p.TotalActualUsd, p.TotalForecastUsd,
                p.TotalSavingsUsd, p.FiscalYear, p.ReportMonth, p.SourceFile);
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
        dt.Columns.Add("IsAutoRolled", typeof(bool));

        foreach (var m in items)
            dt.Rows.Add(m.ProjectID, m.PeriodDate, m.PeriodYear, m.PeriodMonth, m.ValueType, m.AmountUsd, m.IsAutoRolled);
        return dt;
    }

    private sealed record RefMapItem(string ProductLine, string BusinessUnit, string Department);
    private sealed record MonthlyItem(string ProjectID, DateTime PeriodDate, int PeriodYear, int PeriodMonth, string ValueType, decimal AmountUsd, bool IsAutoRolled);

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
        public DateTime? InitialCommitmentMonth { get; set; }
        public decimal InitialSavingsUsd { get; set; }
        public decimal InitialTotal12MUsd { get; set; }
        public string InitialSourceFile { get; set; } = "";
        public int ActualMonthsCount { get; set; }
        public int ForecastMonthsCount { get; set; }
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
