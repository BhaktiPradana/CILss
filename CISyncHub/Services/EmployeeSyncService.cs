using System;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using CISyncHub.Models;

namespace CISyncHub.Services;

public class EmployeeSyncService
{
    private readonly string _destConnStr;
    private readonly Action<string> _logger;

    public EmployeeSyncService(string destConnStr, Action<string> logger)
    {
        _destConnStr = destConnStr;
        _logger = logger;
    }

    public async Task EnsureDestinationTableExistsAsync(CancellationToken cancellationToken = default)
    {
        _logger("Checking destination table [dbo].[CI_Employee] in CI_LSS...");
        const string ddl = @"
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_Employee' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [dbo].[CI_Employee] (
        [EMP_NO]           VARCHAR(20)   NOT NULL,
        [EMP_NAME]         VARCHAR(100)  NOT NULL,
        [DEPARTMENT_CODE]  VARCHAR(50)   NULL,
        [COST_CENTRE_CODE] VARCHAR(50)   NULL,
        [SECTION_CODE]     VARCHAR(50)   NULL,
        [WORKGROUP]        VARCHAR(50)   NULL,
        [PATTERN_CODE]     VARCHAR(50)   NULL,
        [LastSyncDate]     DATETIME      NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_Employee] PRIMARY KEY CLUSTERED ([EMP_NO] ASC)
    );

    IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_CI_Employee_Section' AND object_id = OBJECT_ID('dbo.CI_Employee'))
    BEGIN
        CREATE NONCLUSTERED INDEX [IX_CI_Employee_Section] ON [dbo].[CI_Employee] ([SECTION_CODE] ASC);
    END;
END;";

        using var conn = new SqlConnection(_destConnStr);
        await conn.OpenAsync(cancellationToken);
        using var cmd = new SqlCommand(ddl, conn);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
        _logger("✅ Table [dbo].[CI_Employee] is verified.");
    }

    public async Task<EmployeeSyncResult> SyncEmployeesAsync(string sourceConnStr, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var result = new EmployeeSyncResult();

        _logger("------------------------------------------------------------");
        _logger("[START] Syncing Active Employees from BTMTime (ETCRESSQL02)...");

        try
        {

            await EnsureDestinationTableExistsAsync(cancellationToken);

            var dtEmployee = new DataTable();
            _logger("Connecting to source [ETCRESSQL02.BTMTime]...");

            using (var sourceConn = new SqlConnection(sourceConnStr))
            {
                await sourceConn.OpenAsync(cancellationToken);
                // Timesoft/BTMTime active employee query: trims nchar/char columns, handles 1900-01-01 sentinel date, and deduplicates EMP_NO
                const string query = @"
                    ;WITH ActiveEmp AS (
                        SELECT
                            LTRIM(RTRIM(CAST(EMP_NO AS NVARCHAR(20)))) AS EMP_NO,
                            COALESCE(NULLIF(LTRIM(RTRIM(CAST(EMP_NAME AS NVARCHAR(100)))), ''), LTRIM(RTRIM(CAST(EMP_NO AS NVARCHAR(20))))) AS EMP_NAME,
                            NULLIF(LTRIM(RTRIM(CAST(DEPARTMENT_CODE AS NVARCHAR(50)))), '') AS DEPARTMENT_CODE,
                            NULLIF(LTRIM(RTRIM(CAST(COST_CENTRE_CODE AS NVARCHAR(50)))), '') AS COST_CENTRE_CODE,
                            NULLIF(LTRIM(RTRIM(CAST(SECTION_CODE AS NVARCHAR(50)))), '') AS SECTION_CODE,
                            NULLIF(LTRIM(RTRIM(CAST(WORKGROUP AS NVARCHAR(50)))), '') AS WORKGROUP,
                            NULLIF(LTRIM(RTRIM(CAST(PATTERN_CODE AS NVARCHAR(50)))), '') AS PATTERN_CODE,
                            ROW_NUMBER() OVER (PARTITION BY LTRIM(RTRIM(CAST(EMP_NO AS NVARCHAR(20)))) ORDER BY EMP_NO) AS rn
                        FROM EMPLOYEE WITH (NOLOCK)
                        WHERE EMP_NO IS NOT NULL
                          AND LTRIM(RTRIM(CAST(EMP_NO AS NVARCHAR(20)))) <> ''
                          AND UPPER(LTRIM(RTRIM(ISNULL(TERMINATION_STATUS, '')))) IN ('AC', '', 'A', 'N', '0')
                          AND (
                              TERMINATION_DATE IS NULL
                              OR TERMINATION_DATE <= '1901-01-01'
                              OR TERMINATION_DATE > GETDATE()
                          )
                    )
                    SELECT EMP_NO, EMP_NAME, DEPARTMENT_CODE, COST_CENTRE_CODE, SECTION_CODE, WORKGROUP, PATTERN_CODE
                    FROM ActiveEmp
                    WHERE rn = 1";

                using var cmd = new SqlCommand(query, sourceConn);
                cmd.CommandTimeout = 120;
                using var da = new SqlDataAdapter(cmd);
                da.Fill(dtEmployee);

                if (dtEmployee.Rows.Count == 0)
                {
                    using var diagCmd = new SqlCommand(
                        "SELECT TOP 10 ISNULL(LTRIM(RTRIM(TERMINATION_STATUS)), '<NULL>') AS St, COUNT(*) AS Cnt FROM EMPLOYEE WITH (NOLOCK) GROUP BY TERMINATION_STATUS ORDER BY COUNT(*) DESC",
                        sourceConn);
                    using var diagRdr = await diagCmd.ExecuteReaderAsync(cancellationToken);
                    var statuses = new System.Collections.Generic.List<string>();
                    while (await diagRdr.ReadAsync(cancellationToken))
                    {
                        statuses.Add($"{diagRdr.GetString(0)}={diagRdr.GetInt32(1)}");
                    }
                    if (statuses.Count > 0)
                    {
                        _logger($"ℹ️ Diagnostic BTMTime TERMINATION_STATUS distribution: {string.Join(", ", statuses)}");
                    }
                }
            }

            result.TotalEmployeesSynced = dtEmployee.Rows.Count;
            _logger($"Found {result.TotalEmployeesSynced:N0} active employees in BTMTime.");

            if (result.TotalEmployeesSynced == 0)
            {
                _logger("⚠️ No employee records found to transfer. Aborting.");
                result.Success = true;
                return result;
            }

            _logger("Connecting to destination [CI_LSS] to update CI_Employee...");
            using (var destConn = new SqlConnection(_destConnStr))
            {
                await destConn.OpenAsync(cancellationToken);

                using var tx = destConn.BeginTransaction();
                try
                {
                    _logger("Refreshing records in CI_Employee table...");
                    using (var cmdClear = new SqlCommand("DELETE FROM [dbo].[CI_Employee]", destConn, tx))
                    {
                        await cmdClear.ExecuteNonQueryAsync(cancellationToken);
                    }

                    using (var bulkCopy = new SqlBulkCopy(destConn, SqlBulkCopyOptions.Default, tx))
                    {
                        bulkCopy.DestinationTableName = "CI_Employee";
                        bulkCopy.BulkCopyTimeout = 600;
                        bulkCopy.BatchSize = 5000;

                        bulkCopy.ColumnMappings.Add("EMP_NO", "EMP_NO");
                        bulkCopy.ColumnMappings.Add("EMP_NAME", "EMP_NAME");
                        bulkCopy.ColumnMappings.Add("DEPARTMENT_CODE", "DEPARTMENT_CODE");
                        bulkCopy.ColumnMappings.Add("COST_CENTRE_CODE", "COST_CENTRE_CODE");
                        bulkCopy.ColumnMappings.Add("SECTION_CODE", "SECTION_CODE");
                        bulkCopy.ColumnMappings.Add("WORKGROUP", "WORKGROUP");
                        bulkCopy.ColumnMappings.Add("PATTERN_CODE", "PATTERN_CODE");

                        await bulkCopy.WriteToServerAsync(dtEmployee, cancellationToken);
                    }

                    tx.Commit();
                    _logger($"✅ Successfully transferred {result.TotalEmployeesSynced:N0} employees to [dbo].[CI_Employee].");
                    result.Success = true;
                }
                catch
                {
                    tx.Rollback();
                    throw;
                }
            }
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;
            _logger($"❌ Error syncing Employees: {ex.Message}");
        }
        finally
        {
            sw.Stop();
            result.Duration = sw.Elapsed;
            _logger($"[END] Employee sync finished in {sw.Elapsed.TotalSeconds:F2}s.");
        }

        return result;
    }
}
