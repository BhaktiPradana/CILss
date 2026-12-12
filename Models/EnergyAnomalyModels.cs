using System;
using System.Collections.Generic;
using Microsoft.ML.Data;

namespace LssTraining.Web.Models
{

    public class EnergyAnomalyData
    {
        public DateTime Timestamp { get; set; }
        public float Value { get; set; }
    }

    public class EnergyAnomalyPrediction
    {

        [VectorType(3)]
        public double[] Prediction { get; set; } = new double[3];
    }

    public class EnergyAnomalyResult
    {
        public string MeterName { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string Building { get; set; } = string.Empty;
        public string Floor { get; set; } = string.Empty;
        public DateTime Timestamp { get; set; }
        public decimal ActualKwh { get; set; }
        public decimal ExpectedKwh { get; set; }
        public decimal DeviationKwh => ActualKwh - ExpectedKwh;
        public decimal DeviationPercent => ExpectedKwh > 0 ? ((ActualKwh - ExpectedKwh) / ExpectedKwh) * 100m : 0m;
        public double AnomalyScore { get; set; }
        public double PValue { get; set; }
        public double ConfidencePercent => Math.Clamp(Math.Round((1.0 - PValue) * 100.0, 1), 50.0, 99.9);
        public string AnomalyType { get; set; } = "SpikeSurge";
        public string Severity { get; set; } = "WARNING";
        public string Explanation { get; set; } = string.Empty;
        public string Recommendation { get; set; } = string.Empty;
        public bool IsOffHours { get; set; }
    }

    public class EnergyAnomalySummary
    {
        public int TotalAnomaliesDetected { get; set; }
        public int CriticalAnomaliesCount { get; set; }
        public int WarningAnomaliesCount { get; set; }
        public int OffHoursLeakagesCount { get; set; }
        public decimal TotalEstimatedWastedKwh { get; set; }
        public DateTime AnalysisTimestamp { get; set; } = DateTime.Now;
        public List<EnergyAnomalyResult> TopAnomalies { get; set; } = new();
        public HashSet<string> AnomalousMeterNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
