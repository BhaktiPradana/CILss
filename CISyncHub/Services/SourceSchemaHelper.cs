using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Threading;
using System.Threading.Tasks;

namespace CISyncHub.Services;

// Runtime column inspection against live source DBs to prevent schema-drift SQL errors
internal static class SourceSchemaHelper
{
    public static async Task<HashSet<string>> GetTableColumnsAsync(
        SqlConnection conn,
        string tableName,
        CancellationToken ct)
    {
        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        const string sql = @"
SELECT COLUMN_NAME
FROM INFORMATION_SCHEMA.COLUMNS WITH (NOLOCK)
WHERE TABLE_NAME = @TableName";
        using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 60 };
        cmd.Parameters.AddWithValue("@TableName", tableName);
        using var rdr = await cmd.ExecuteReaderAsync(ct);
        while (await rdr.ReadAsync(ct))
        {
            if (!rdr.IsDBNull(0)) cols.Add(rdr.GetString(0).Trim());
        }
        return cols;
    }

    public static string CoalesceStringCols(
        HashSet<string> cols,
        string aliasPrefix,
        string? fallbackLiteral,
        params string[] candidateCols)
    {
        var parts = new List<string>();
        foreach (var c in candidateCols)
        {
            if (cols.Contains(c))
            {
                string colRef = string.IsNullOrEmpty(aliasPrefix) ? $"[{c}]" : $"{aliasPrefix}.[{c}]";
                parts.Add($"NULLIF(LTRIM(RTRIM({colRef})), '')");
            }
        }
        if (fallbackLiteral != null)
        {
            parts.Add($"'{fallbackLiteral.Replace("'", "''")}'");
        }
        if (parts.Count == 0) return "CAST(NULL AS NVARCHAR(100))";
        return parts.Count == 1 ? parts[0] : $"COALESCE({string.Join(", ", parts)})";
    }
}
