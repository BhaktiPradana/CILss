namespace LssTraining.Web.Models
{
    using System.Collections.Generic;
    using System.Linq;

    public class CapacitySummary
    {
        public int TotalDevices { get; set; }
        public int TotalProcesses { get; set; }
        public int TotalEmployees { get; set; }
    }

    public class ManpowerBySection
    {
        public string SectionCode { get; set; } = string.Empty;
        public int EmployeeCount { get; set; }
    }

    public class ProcessArea
    {
        public string Area { get; set; } = string.Empty;
        public int ProcessCount { get; set; }
    }

    public class DeviceGroup
    {
        public string DeviceGroupCode { get; set; } = string.Empty;
        public string DeviceGroupName { get; set; } = string.Empty;
    }

    public class Device
    {
        public string DeviceCode { get; set; } = string.Empty;
        public string DeviceGroupCode { get; set; } = string.Empty;
    }

    public class DeviceProcess
    {
        public string DeviceCode { get; set; } = string.Empty;
        public int Seq { get; set; }
        public string ProcCode { get; set; } = string.Empty;
        public decimal LaborHour { get; set; }
        public decimal LimitReject { get; set; }
    }

    public class CycleTimeData
    {
        public string DeviceCode { get; set; } = string.Empty;
        public string MachCode { get; set; } = string.Empty;
        public string ProcCode { get; set; } = string.Empty;
        public decimal UPH { get; set; }
        public decimal LaborTime { get; set; }
        public decimal MachineTime { get; set; }
    }

    public class ProductDeviceItem
    {
        public string DeviceCode { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string DeviceGroupCode { get; set; } = string.Empty;
        public string DeviceGroupName { get; set; } = string.Empty;
        public int StepCount { get; set; }
        public string DisplayText => $"{DeviceCode} - {DeviceName} ({DeviceGroupCode}) [{StepCount} steps]";
    }

    public class ProcessRoutingStep
    {
        public string DeviceCode { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string DeviceGroupCode { get; set; } = string.Empty;
        public int Seq { get; set; }
        public string ProcCode { get; set; } = string.Empty;
        public string ProcName { get; set; } = string.Empty;
        public string Area { get; set; } = string.Empty;
        public string MachCode { get; set; } = string.Empty;
        public string MachName { get; set; } = string.Empty;
        public int MachineCount { get; set; } = 1;
        public string AvailableMachines { get; set; } = string.Empty;
        public decimal UPH { get; set; }
        public decimal LaborHour { get; set; }
        public decimal LimitReject { get; set; }
        public decimal DemandUnits { get; set; }
        public int InputDemandUnits { get; set; }
        public string DemandPeriod { get; set; } = "Weekly";
        public decimal MachineHoursRequired { get; set; }
        public decimal LaborHoursRequired { get; set; }
        public bool IsMachineStep { get; set; }
    }

    public interface IShiftConfiguration
    {
        string ShiftSystem { get; set; }
        int ShiftsPerDay { get; set; }
        decimal OvertimeLimitPercent { get; set; }

        int WorkingDays { get; }
        decimal NormalHoursPerShift { get; }
        decimal AvailableHoursPerPersonZeroOt { get; }
        decimal AvailableHoursPerPersonWithOt { get; }
        decimal AvailableMachineHoursNormal { get; }
        decimal AvailableMachineHoursWithOt { get; }
    }

    public abstract class ShiftConfigurationBase : IShiftConfiguration
    {
        public string ShiftSystem { get; set; } = "5-2";
        public int ShiftsPerDay { get; set; } = 3;
        public decimal OvertimeLimitPercent { get; set; } = 10m;

        public int WorkingDays => ShiftSystem == "6-1" ? 6 : 5;
        public decimal NormalHoursPerShift => 7.25m;
        public decimal AvailableHoursPerPersonZeroOt => WorkingDays * NormalHoursPerShift;
        public decimal AvailableHoursPerPersonWithOt => AvailableHoursPerPersonZeroOt * (1m + (OvertimeLimitPercent / 100m));
        public decimal AvailableMachineHoursNormal => WorkingDays * ShiftsPerDay * NormalHoursPerShift;
        public decimal AvailableMachineHoursWithOt => AvailableMachineHoursNormal * (1m + (OvertimeLimitPercent / 100m));
    }

    public class SimulationDemand
    {
        public string SelectionType { get; set; } = "Family";
        public string? DeviceGroupCode { get; set; }
        public string? DeviceCode { get; set; }
        public int DemandQuantity { get; set; }
        public string DemandPeriod { get; set; } = "Weekly";
    }

    public class SimulationInput : ShiftConfigurationBase
    {
        public SimulationInput()
        {
            OvertimeLimitPercent = 0m;
        }

        public List<SimulationDemand> Demands { get; set; } = new List<SimulationDemand>();
        public int WorkingWeeksPerYear { get; set; } = 52;
        public string YearlyBreakdownMode { get; set; } = "CapacityFill";

        public int EffectiveWeeksPerYear => WorkingWeeksPerYear >= 1 && WorkingWeeksPerYear <= 53 ? WorkingWeeksPerYear : 52;
        public bool HasYearlyDemand => Demands != null && Demands.Any(d => d.DemandQuantity > 0 && string.Equals(d.DemandPeriod, "Yearly", System.StringComparison.OrdinalIgnoreCase));

        public decimal AvailableHoursPerPerson => AvailableHoursPerPersonZeroOt;

        public decimal AvailableMachineHours => AvailableMachineHoursNormal;
    }

    public class ProcessManpowerResult
    {
        public string ProcCode { get; set; } = string.Empty;
        public string ProcName { get; set; } = string.Empty;
        public decimal TotalLaborHoursRequired { get; set; }
        public decimal AvailableHoursPerPerson { get; set; }

        public decimal ExactHeadcount { get; set; }

        public int BaseHeadcount { get; set; }

        public decimal OvertimeEquivalent { get; set; }

        public decimal OvertimeHoursNeeded { get; set; }

        public decimal OvertimeRatePercent { get; set; }

        public int HeadcountZeroOvertime { get; set; }
        public int HeadcountWithOvertime { get; set; }
    }

    public class MachineCapacityResult
    {
        public string MachCode { get; set; } = string.Empty;
        public string MachName { get; set; } = string.Empty;
        public string Area { get; set; } = string.Empty;
        public int ActiveMachinesCount { get; set; } = 1;
        public string AvailableMachines { get; set; } = string.Empty;
        public decimal RequiredHours { get; set; }
        public decimal AvailableNormalHours { get; set; }
        public decimal AvailableOvertimeHours { get; set; }
        public decimal TotalAvailableHours => AvailableNormalHours + AvailableOvertimeHours;
        public decimal ShortageOrSurplus => TotalAvailableHours - RequiredHours;
        public bool IsCapacityMet => ShortageOrSurplus >= 0;
        public decimal UtilizationPercent => TotalAvailableHours > 0 ? (RequiredHours / TotalAvailableHours) * 100 : 0;
    }

    public class WeeklyDemandBreakdown
    {
        public int WeekNumber { get; set; }
        public long PlannedDemandUnits { get; set; }
        public long NormalCapacityUnits { get; set; }
        public long OvertimeCapacityUnits { get; set; }
        public long TotalScheduledUnits => NormalCapacityUnits + OvertimeCapacityUnits;
        public long ShortageUnits { get; set; }
        public long CumulativeUnits { get; set; }
        public long RemainingYearlyDemand { get; set; }
        public decimal BottleneckHoursUsed { get; set; }
        public decimal BottleneckNormalHours { get; set; }
        public decimal BottleneckTotalHours { get; set; }
        public decimal UtilizationPercent => BottleneckTotalHours > 0 ? (BottleneckHoursUsed / BottleneckTotalHours) * 100m : 0m;
        public int RequiredHeadcount { get; set; }
        public string Status { get; set; } = "Normal";
    }

    public class SimulationResult
    {

        public decimal RequiredHours { get; set; }
        public decimal AvailableNormalHours { get; set; }
        public decimal AvailableOvertimeHours { get; set; }
        public decimal TotalAvailableHours => AvailableNormalHours + AvailableOvertimeHours;
        public decimal ShortageOrSurplus => TotalAvailableHours - RequiredHours;
        public bool IsCapacityMet => ShortageOrSurplus >= 0 && Bottlenecks.Count == 0 && TotalYearlyShortageUnits == 0;
        public string Recommendation { get; set; } = string.Empty;

        public bool HasYearlyDemand { get; set; }
        public int WorkingWeeksPerYear { get; set; } = 52;
        public string YearlyBreakdownMode { get; set; } = "CapacityFill";
        public string BottleneckConstraintName { get; set; } = string.Empty;
        public long TotalYearlyDemandUnits { get; set; }
        public long WeeklyNormalCapacityUnits { get; set; }
        public long WeeklyOvertimeCapacityUnits { get; set; }
        public long WeeklyMaxCapacityUnits => WeeklyNormalCapacityUnits + WeeklyOvertimeCapacityUnits;
        public long TotalYearlyDeliverableUnits { get; set; }
        public long TotalYearlyShortageUnits { get; set; }
        public int ActiveProductionWeeks { get; set; }
        public int? CompletionWeek { get; set; }
        public decimal RequiredWeeksAtMaxCapacity { get; set; }
        public List<WeeklyDemandBreakdown> WeeklyBreakdowns { get; set; } = new List<WeeklyDemandBreakdown>();

        public decimal OperatorHoursPerShift { get; set; } = 7.25m;
        public decimal TotalLaborHoursRequired => ManpowerResults != null ? ManpowerResults.Sum(x => x.TotalLaborHoursRequired) : 0;

        public List<ProcessManpowerResult> ManpowerResults { get; set; } = new List<ProcessManpowerResult>();
        public decimal TotalExactHeadcount { get; set; }
        public int TotalBaseHeadcount { get; set; }
        public decimal TotalOvertimeEquivalent { get; set; }
        public decimal TotalOvertimeHours { get; set; }
        public decimal AverageOvertimeRatePercent { get; set; }
        public int TotalHeadcountZeroOvertime { get; set; }
        public int TotalHeadcountWithOvertime { get; set; }

        public List<MachineCapacityResult> MachineResults { get; set; } = new List<MachineCapacityResult>();

        public List<MachineCapacityResult> Bottlenecks { get; set; } = new List<MachineCapacityResult>();

        public List<ProcessRoutingStep> RoutingSteps { get; set; } = new List<ProcessRoutingStep>();
        public int TotalDevicesSimulated { get; set; }
        public int TotalStepsSimulated => RoutingSteps != null ? RoutingSteps.Count : 0;
    }

    public class DeviceDemandInput
    {
        public string DeviceCode { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public int StepCount { get; set; }
        public int DemandQuantity { get; set; } = 10000;
        public string DemandPeriod { get; set; } = "Weekly";
    }

    public class DeviceCapacitySimulationInput : ShiftConfigurationBase
    {
        public List<DeviceDemandInput> Devices { get; set; } = new List<DeviceDemandInput>();
        public int WorkingWeeksPerYear { get; set; } = 52;

        public int EffectiveWeeksPerYear => WorkingWeeksPerYear >= 1 && WorkingWeeksPerYear <= 53 ? WorkingWeeksPerYear : 52;

        public string HeadcountSource { get; set; } = "Database";

        public bool UseCustomHeadcount { get; set; } = false;

        public int AvailableHeadcount { get; set; } = 0;
    }

    public class DeviceMachineLoadItem
    {
        public string WorkCenter { get; set; } = string.Empty;
        public string MachineName { get; set; } = string.Empty;
        public string Area { get; set; } = "PROD";
        public int ActiveMachinesCount { get; set; } = 1;
        public string AvailableMachines { get; set; } = string.Empty;
        public decimal RequiredHours { get; set; }
        public decimal AvailableNormalHours { get; set; }
        public decimal AvailableWithOvertimeHours { get; set; }
        public decimal ShortageOrSurplus => AvailableWithOvertimeHours - RequiredHours;
        public decimal UtilizationPercent => AvailableWithOvertimeHours > 0 ? (RequiredHours / AvailableWithOvertimeHours) * 100m : 0m;
        public bool IsBottleneck => RequiredHours > AvailableWithOvertimeHours;
        public bool NeedsOvertime => RequiredHours > AvailableNormalHours && RequiredHours <= AvailableWithOvertimeHours;
        public int RecommendedMachines => AvailableWithOvertimeHours > 0 ? (int)Math.Ceiling(RequiredHours / AvailableWithOvertimeHours) : 1;
        public string Status => IsBottleneck ? "BOTTLENECK" : (NeedsOvertime ? "OT NEEDED" : "OK");
        public List<string> ContributingDevices { get; set; } = new List<string>();
        public Dictionary<string, decimal> DeviceHoursBreakdown { get; set; } = new Dictionary<string, decimal>();
    }

    public class DeviceLaborLoadItem
    {
        public string ProcessName { get; set; } = string.Empty;
        public string WorkCenter { get; set; } = string.Empty;
        public decimal TotalLaborHours { get; set; }

        public decimal ExactHeadcount { get; set; }

        public int BaseHeadcount { get; set; }

        public decimal OvertimeEquivalent { get; set; }

        public decimal OvertimeHoursNeeded { get; set; }

        public decimal OvertimeRatePercent { get; set; }

        public int HeadcountZeroOt { get; set; }
        public int HeadcountWithOt { get; set; }
        public decimal PercentOfTotalLabor { get; set; }
        public List<string> ContributingDevices { get; set; } = new List<string>();
    }

    public class DeviceRoutingStepItem
    {
        public string DeviceCode { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public int Seq { get; set; }
        public string Description { get; set; } = string.Empty;
        public string WorkCenter { get; set; } = string.Empty;
        public string MachineName { get; set; } = string.Empty;
        public int MachineCount { get; set; } = 1;
        public string AvailableMachines { get; set; } = string.Empty;
        public decimal MachineHour { get; set; }
        public decimal LaborHour { get; set; }
        public decimal DemandUnits { get; set; }
        public int InputDemand { get; set; }
        public string Period { get; set; } = "Weekly";
        public decimal RequiredMachineHours { get; set; }
        public decimal RequiredLaborHours { get; set; }
    }

    public class DeviceCapacityAnalysisResult
    {

        public string ShiftSystem { get; set; } = "5-2";
        public int ShiftsPerDay { get; set; } = 3;
        public decimal OvertimeLimitPercent { get; set; } = 10m;
        public int WorkingWeeksPerYear { get; set; } = 52;
        public decimal AvailableHoursPerPersonZeroOt { get; set; }
        public decimal AvailableHoursPerPersonWithOt { get; set; }
        public decimal AvailableMachineHoursNormal { get; set; }
        public decimal AvailableMachineHoursWithOt { get; set; }

        public int TotalDevicesCount { get; set; }
        public decimal TotalWeeklyUnits { get; set; }

        public decimal TotalRequiredMachineHours { get; set; }
        public decimal TotalAvailableMachineHours { get; set; }
        public bool IsMachineCapacityMet { get; set; }
        public int BottleneckMachineCount { get; set; }
        public List<DeviceMachineLoadItem> MachineLoads { get; set; } = new List<DeviceMachineLoadItem>();
        public List<DeviceMachineLoadItem> Bottlenecks { get; set; } = new List<DeviceMachineLoadItem>();

        public decimal TotalRequiredLaborHours { get; set; }
        public decimal TotalExactHeadcount { get; set; }
        public int TotalBaseHeadcount { get; set; }
        public decimal TotalOvertimeEquivalent { get; set; }
        public decimal TotalOvertimeHours { get; set; }
        public decimal AverageOvertimeRatePercent { get; set; }
        public int TotalHeadcountZeroOt { get; set; }
        public int TotalHeadcountWithOt { get; set; }
        public int HeadcountSavedByOt => Math.Max(0, TotalHeadcountZeroOt - TotalHeadcountWithOt);
        public List<DeviceLaborLoadItem> LaborLoads { get; set; } = new List<DeviceLaborLoadItem>();

        public string HeadcountSourceUsed { get; set; } = "Database";
        public int AvailableHeadcount { get; set; }
        public decimal TotalAvailableLaborHoursNormal { get; set; }
        public decimal TotalAvailableLaborHoursWithOt { get; set; }
        public int LaborHeadcountSurplusOrDeficit => AvailableHeadcount - TotalHeadcountWithOt;
        public decimal LaborHoursSurplusOrDeficit => TotalAvailableLaborHoursWithOt - TotalRequiredLaborHours;
        public decimal LaborUtilizationPercent => TotalAvailableLaborHoursWithOt > 0 ? Math.Round((TotalRequiredLaborHours / TotalAvailableLaborHoursWithOt) * 100m, 1) : 0m;
        public bool IsLaborCapacityMet => AvailableHeadcount >= TotalHeadcountWithOt;
        public bool NeedsLaborOvertime => IsLaborCapacityMet && (AvailableHeadcount < TotalHeadcountZeroOt || TotalRequiredLaborHours > TotalAvailableLaborHoursNormal);
        public string LaborCapacityStatus => IsLaborCapacityMet
            ? (NeedsLaborOvertime ? "OT NEEDED" : "SUFFICIENT")
            : "SHORTAGE";

        public List<DeviceRoutingStepItem> RoutingSteps { get; set; } = new List<DeviceRoutingStepItem>();

        public bool HasMultiDeviceLoad => WeeklyMultiDeviceBreakdowns.Count > 0;
        public List<MultiDeviceWeeklyBreakdown> WeeklyMultiDeviceBreakdowns { get; set; } = new List<MultiDeviceWeeklyBreakdown>();
        public List<DeviceProductionCompositionSummary> DeviceCompositionSummaries { get; set; } = new List<DeviceProductionCompositionSummary>();
        public string PrimaryBottleneckWorkCenter { get; set; } = string.Empty;
        public decimal BottleneckMaxWeeklyHours { get; set; }
        public decimal TotalYearlyProducibleUnits => DeviceCompositionSummaries.Sum(d => d.TotalYearlyProducible);
        public decimal TotalYearlyTargetDemand => DeviceCompositionSummaries.Sum(d => d.TotalYearlyDemand);
        public decimal OverallDeliveryFulfillmentPercent => TotalYearlyTargetDemand > 0 ? Math.Round((TotalYearlyProducibleUnits / TotalYearlyTargetDemand) * 100m, 1) : 100m;
    }

    public class DeviceWeeklyProductionItem
    {
        public string DeviceCode { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public long TargetDemandUnits { get; set; }
        public long ProducedUnits { get; set; }
        public long ShortageUnits => Math.Max(0, TargetDemandUnits - ProducedUnits);
        public decimal FulfillmentPercent => TargetDemandUnits > 0 ? Math.Round(((decimal)ProducedUnits / TargetDemandUnits) * 100m, 1) : 100m;
        public decimal MachineHoursUsed { get; set; }
        public decimal CompositionPercent { get; set; }
        public string ColorHex { get; set; } = "#3b82f6";
    }

    public class MultiDeviceWeeklyBreakdown
    {
        public int WeekNumber { get; set; }
        public long TotalTargetDemand { get; set; }
        public long TotalProducedUnits { get; set; }
        public long TotalShortageUnits => Math.Max(0, TotalTargetDemand - TotalProducedUnits);
        public decimal OverallFulfillmentPercent => TotalTargetDemand > 0 ? Math.Round(((decimal)TotalProducedUnits / TotalTargetDemand) * 100m, 1) : 100m;
        public long CumulativeProducedUnits { get; set; }
        public decimal BottleneckUtilizationPercent { get; set; }
        public string BottleneckWorkCenter { get; set; } = string.Empty;
        public string Status { get; set; } = "Normal";

        public List<DeviceWeeklyProductionItem> DeviceItems { get; set; } = new List<DeviceWeeklyProductionItem>();
    }

    public class DeviceProductionCompositionSummary
    {
        public string DeviceCode { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string DemandPeriod { get; set; } = "Weekly";
        public long InputDemand { get; set; }
        public long TargetWeeklyDemand { get; set; }
        public long TotalYearlyDemand { get; set; }
        public long TotalYearlyProducible { get; set; }
        public long TotalYearlyShortage => Math.Max(0, TotalYearlyDemand - TotalYearlyProducible);
        public decimal OverallFulfillmentRate => TotalYearlyDemand > 0 ? Math.Round(((decimal)TotalYearlyProducible / TotalYearlyDemand) * 100m, 1) : 100m;
        public decimal WeeklyAverageProducible { get; set; }
        public decimal ShareOfTotalMixPercent { get; set; }
        public int? TargetCompletionWeek { get; set; }
        public string PrimaryBottleneckWorkCenter { get; set; } = string.Empty;
        public string ColorHex { get; set; } = "#3b82f6";
    }

    public class LiveCapacityFilterInput : ShiftConfigurationBase
    {
        public string Timeframe { get; set; } = "Last7Days";
        public string Division { get; set; } = "All";
        public string MetricSource { get; set; } = "QtyIn";
    }

    public class LiveDeviceProductionItem
    {
        public string DeviceCode { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string Division { get; set; } = string.Empty;
        public decimal TotalQtyIn { get; set; }
        public decimal TotalQtyOut { get; set; }
        public decimal FirstPassYield { get; set; }
        public decimal OverallYield { get; set; }
        public System.DateTime? LatestDate { get; set; }
        public int ProductionDays { get; set; }
        public decimal WeeklyRunRate { get; set; }
        public int StepCount { get; set; }
        public decimal RequiredMachineHours { get; set; }
        public decimal RequiredLaborHours { get; set; }
        public bool HasRouting { get; set; }
    }

    public class LiveCapacityResult
    {
        public LiveCapacityFilterInput Filter { get; set; } = new LiveCapacityFilterInput();
        public System.DateTime EvaluatedAt { get; set; } = System.DateTime.Now;
        public System.DateTime? LastSyncDate { get; set; }
        public System.DateTime? DataWindowStart { get; set; }
        public System.DateTime? DataWindowEnd { get; set; }
        public string DataSourceNote { get; set; } = string.Empty;
        public string HeadcountScopeNote { get; set; } = string.Empty;

        public int TotalActiveDevices { get; set; }
        public decimal TotalActualUnits { get; set; }
        public decimal TotalWeeklyRunRateUnits { get; set; }
        public decimal AverageFirstPassYield { get; set; }
        public decimal AverageOverallYield { get; set; }

        public decimal TotalRequiredMachineHours { get; set; }
        public decimal TotalAvailableMachineHours { get; set; }
        public decimal MachineUtilizationPercent => TotalAvailableMachineHours > 0 ? (TotalRequiredMachineHours / TotalAvailableMachineHours) * 100m : 0m;
        public int TotalMachineWorkCenters { get; set; }
        public int BottleneckCount => BottleneckMachines != null ? BottleneckMachines.Count : 0;
        public bool IsMachineCapacityMet => BottleneckCount == 0;
        public List<DeviceMachineLoadItem> MachineLoads { get; set; } = new List<DeviceMachineLoadItem>();
        public List<DeviceMachineLoadItem> BottleneckMachines { get; set; } = new List<DeviceMachineLoadItem>();

        public decimal TotalRequiredLaborHours { get; set; }
        public decimal TotalExactHeadcount { get; set; }
        public int TotalBaseHeadcount { get; set; }
        public decimal TotalOvertimeEquivalent { get; set; }
        public decimal TotalOvertimeHours { get; set; }
        public decimal AverageOvertimeRatePercent { get; set; }
        public int RequiredHeadcountZeroOt { get; set; }
        public int RequiredHeadcountWithOt { get; set; }
        public int ActiveEmployeesAvailable { get; set; }
        public int LaborSurplusOrDeficit => ActiveEmployeesAvailable - RequiredHeadcountWithOt;
        public bool IsLaborCapacityMet => LaborSurplusOrDeficit >= 0;
        public decimal LaborUtilizationPercent => ActiveEmployeesAvailable > 0 ? ((decimal)RequiredHeadcountWithOt / ActiveEmployeesAvailable) * 100m : 0m;
        public List<DeviceLaborLoadItem> LaborLoads { get; set; } = new List<DeviceLaborLoadItem>();

        public bool IsOverallCapacitySufficient => IsMachineCapacityMet && IsLaborCapacityMet;
        private string? _customAlertSeverity;
        public string AlertSeverity
        {
            get => _customAlertSeverity ?? ((!IsMachineCapacityMet && !IsLaborCapacityMet) ? "CRITICAL_DEFICIT" :
                   (!IsMachineCapacityMet) ? "MACHINE_DEFICIT" :
                   (!IsLaborCapacityMet) ? "LABOR_DEFICIT" :
                   (MachineLoads.Any(m => m.NeedsOvertime) || RequiredHeadcountZeroOt > ActiveEmployeesAvailable) ? "WARNING_OVERTIME" :
                   "OPTIMAL");
            set => _customAlertSeverity = value;
        }

        public string AlertTitle { get; set; } = string.Empty;
        public string AlertMessage { get; set; } = string.Empty;
        public List<string> AlertPoints { get; set; } = new List<string>();

        public List<LiveDeviceProductionItem> ActiveDevices { get; set; } = new List<LiveDeviceProductionItem>();
    }
}
