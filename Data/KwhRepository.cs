using LssTraining.Web.Models;
using Microsoft.Data.SqlClient;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;

namespace LssTraining.Web.Data
{
    public class KwhRepository
    {
        private readonly IDbConnectionFactory _connectionFactory;

        public KwhRepository(IDbConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        public async Task<List<KwhRecord>> GetHourlyDataAsync(DateTime startDate, DateTime endDate, string? meterName = "")
        {
            var result = new List<KwhRecord>();
            var (meterFilter, altName) = BuildMeterFilter(meterName);
            string query = $@"
                SELECT LogTime, MeterName, kWh_Usage
                FROM Hourly_kWh_Data
                WHERE LogTime >= @StartDate AND LogTime <= @EndDate{meterFilter}
                ORDER BY LogTime DESC, MeterName ASC";

            try
            {
                using var conn = (SqlConnection)_connectionFactory.CreateConnection();
                using var cmd = new SqlCommand(query, conn);
                cmd.Parameters.AddWithValue("@StartDate", startDate);
                cmd.Parameters.AddWithValue("@EndDate", endDate);
                ApplyMeterParameters(cmd, meterName, altName);

                await conn.OpenAsync();
                using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    result.Add(new KwhRecord
                    {
                        Timestamp = reader.GetDateTime(0),
                        MeterName = reader.GetString(1).Trim(),
                        Usage_kWh = reader.GetDecimal(2)
                    });
                }
            }
            catch
            {
                return new List<KwhRecord>();
            }

            return result;
        }

        public async Task<List<KwhRecord>> GetDailyDataAsync(DateTime startDate, DateTime endDate, string? meterName = "")
        {
            var result = new List<KwhRecord>();
            var (meterFilter, altName) = BuildMeterFilter(meterName);
            string query = $@"
                SELECT LogDate, MeterName, Total_kWh
                FROM Daily_kWh_Data
                WHERE LogDate >= CAST(@StartDate AS DATE) AND LogDate <= CAST(@EndDate AS DATE){meterFilter}
                ORDER BY LogDate DESC, MeterName ASC";

            try
            {
                using var conn = (SqlConnection)_connectionFactory.CreateConnection();
                using var cmd = new SqlCommand(query, conn);
                cmd.Parameters.AddWithValue("@StartDate", startDate);
                cmd.Parameters.AddWithValue("@EndDate", endDate);
                ApplyMeterParameters(cmd, meterName, altName);

                await conn.OpenAsync();
                using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    result.Add(new KwhRecord
                    {
                        Timestamp = reader.GetDateTime(0),
                        MeterName = reader.GetString(1).Trim(),
                        Usage_kWh = reader.GetDecimal(2)
                    });
                }
            }
            catch
            {
                return new List<KwhRecord>();
            }

            return result;
        }

        private static (string FilterClause, string? AltName) BuildMeterFilter(string? meterName)
        {
            if (string.IsNullOrWhiteSpace(meterName))
                return (string.Empty, null);

            var cardItem = ElectricityCardCatalog.FindItem(meterName);
            string? altName = null;
            if (cardItem != null)
            {
                if (!string.Equals(meterName, cardItem.MeterName, StringComparison.OrdinalIgnoreCase))
                    altName = cardItem.MeterName;
                else if (!string.Equals(meterName, cardItem.DisplayName, StringComparison.OrdinalIgnoreCase))
                    altName = cardItem.DisplayName;
            }

            string clause = !string.IsNullOrEmpty(altName)
                ? " AND (MeterName = @MeterName OR LTRIM(RTRIM(MeterName)) = @MeterNameTrimmed OR MeterName = @AltName OR LTRIM(RTRIM(MeterName)) = @AltNameTrimmed)"
                : " AND (MeterName = @MeterName OR LTRIM(RTRIM(MeterName)) = @MeterNameTrimmed)";

            return (clause, altName);
        }

        private static void ApplyMeterParameters(SqlCommand cmd, string? meterName, string? altName)
        {
            if (string.IsNullOrWhiteSpace(meterName)) return;

            cmd.Parameters.AddWithValue("@MeterName", meterName);
            cmd.Parameters.AddWithValue("@MeterNameTrimmed", meterName.Trim());
            if (!string.IsNullOrEmpty(altName))
            {
                cmd.Parameters.AddWithValue("@AltName", altName);
                cmd.Parameters.AddWithValue("@AltNameTrimmed", altName.Trim());
            }
        }

        public async Task<Dictionary<string, decimal>> GetBaselineDailyAveragesAsync(DateTime startDate, DateTime endDate)
        {
            var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            const string query = @"
                SELECT
                    LTRIM(RTRIM(MeterName)) AS MeterName,
                    CASE
                        WHEN COUNT(DISTINCT LogDate) > 0
                            THEN SUM(CAST(Total_kWh AS DECIMAL(18,4))) / COUNT(DISTINCT LogDate)
                        ELSE 0
                    END AS AvgDailyKwh
                FROM Daily_kWh_Data
                WHERE LogDate >= CAST(@StartDate AS DATE) AND LogDate <= CAST(@EndDate AS DATE)
                GROUP BY LTRIM(RTRIM(MeterName))";

            try
            {
                using var conn = (SqlConnection)_connectionFactory.CreateConnection();
                using var cmd = new SqlCommand(query, conn);
                cmd.Parameters.AddWithValue("@StartDate", startDate);
                cmd.Parameters.AddWithValue("@EndDate", endDate);

                await conn.OpenAsync();
                using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    var meter = reader.GetString(0).Trim();
                    var avg = reader.IsDBNull(1) ? 0m : reader.GetDecimal(1);
                    result[meter] = avg;
                }
            }
            catch
            {
                return new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            }

            return result;
        }

        public static Dictionary<string, decimal> GeneratePreviewBaselineAverages()
        {
            var previewRecords = GeneratePreviewData(new DateTime(2026, 1, 1), new DateTime(2026, 1, 30), "Daily");
            return previewRecords
                .GroupBy(r => r.MeterName.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    g => g.Key,
                    g => Math.Round(g.Average(x => x.Usage_kWh) * 0.96m, 2),
                    StringComparer.OrdinalIgnoreCase);
        }

        public async Task<List<string>> GetMeterNamesAsync()
        {
            var meters = new List<string>();
            string query = "SELECT DISTINCT MeterName FROM Daily_kWh_Data ORDER BY MeterName";

            try
            {
                using var conn = (SqlConnection)_connectionFactory.CreateConnection();
                using var cmd = new SqlCommand(query, conn);
                await conn.OpenAsync();
                using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    meters.Add(reader.GetString(0).Trim());
                }
            }
            catch
            {

                return ElectricityCardCatalog.GetAllItems().Select(m => m.MeterName).Distinct().ToList();
            }

            if (meters.Count == 0)
            {
                return ElectricityCardCatalog.GetAllItems().Select(m => m.MeterName).Distinct().ToList();
            }

            return meters;
        }

        public static List<KwhRecord> GeneratePreviewData(DateTime startDate, DateTime endDate, string viewMode = "Daily")
        {
            var list = new List<KwhRecord>();
            var rnd = new Random(42);
            var meters = ElectricityCardCatalog.GetAllItems();

            if (viewMode == "Hourly")
            {
                var current = startDate.Date.AddHours(8);
                var max = endDate.Date.AddDays(1).AddSeconds(-1);
                if (max > current.AddDays(2)) max = current.AddDays(2);

                while (current <= max)
                {
                    foreach (var m in meters)
                    {
                        decimal baseVal = m.Unit == "V" ? 380m + (decimal)(rnd.NextDouble() * 5 - 2.5) : (decimal)(rnd.NextDouble() * 45 + 5);
                        if (m.PanelType == "SSB" || m.PanelType == "MDB") baseVal *= 3.5m;

                        list.Add(new KwhRecord
                        {
                            Timestamp = current,
                            MeterName = m.MeterName,
                            Usage_kWh = Math.Round(baseVal, 2),
                            Floor = m.Floor
                        });
                    }
                    current = current.AddHours(2);
                }
            }
            else
            {
                var cur = startDate.Date;
                var max = endDate.Date;
                while (cur <= max)
                {
                    foreach (var m in meters)
                    {
                        decimal baseVal = m.Unit == "V" ? 380.2m + (decimal)(rnd.NextDouble() * 2 - 1) : (decimal)(rnd.NextDouble() * 320 + 80);
                        if (m.PanelType == "SSB" || m.PanelType == "MDB") baseVal *= 3.2m;

                        list.Add(new KwhRecord
                        {
                            Timestamp = cur,
                            MeterName = m.MeterName,
                            Usage_kWh = Math.Round(baseVal, 2),
                            Floor = m.Floor
                        });
                    }
                    cur = cur.AddDays(1);
                }
            }

            return list;
        }
    }
}
