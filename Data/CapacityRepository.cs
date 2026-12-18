using Dapper;
using LssTraining.Web.Models;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;

namespace LssTraining.Web.Data
{
    public class CapacityRepository
    {
        private readonly IDbConnectionFactory _connectionFactory;

        public CapacityRepository(IDbConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        public async Task<CapacitySummary> GetSummaryAsync()
        {
            using var connection = _connectionFactory.CreateConnection();
            var summary = new CapacitySummary();

            try
            {

                summary.TotalDevices = await connection.ExecuteScalarAsync<int>("SELECT COUNT(DISTINCT DeviceCode) FROM CI_SQ01");
                summary.TotalProcesses = await connection.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM CI_SQ01");
                summary.TotalEmployees = await connection.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM CI_Employee");
            }
            catch
            {

                try
                {
                    summary.TotalDevices = await connection.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM CI_Product");
                    summary.TotalProcesses = await connection.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM CI_Process");
                    summary.TotalEmployees = await connection.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM CI_Employee");
                }
                catch { }
            }
            return summary;
        }

        public async Task<IEnumerable<ManpowerBySection>> GetManpowerBySectionAsync()
        {
            using var connection = _connectionFactory.CreateConnection();
            try
            {
                var sql = @"
                    SELECT
                        ISNULL(NULLIF(LTRIM(RTRIM(SECTION_CODE)), ''), 'UNASSIGNED') AS SectionCode,
                        COUNT(1) AS EmployeeCount
                    FROM CI_Employee
                    GROUP BY SECTION_CODE
                    ORDER BY EmployeeCount DESC";
                return await connection.QueryAsync<ManpowerBySection>(sql);
            }
            catch
            {
                return new List<ManpowerBySection>();
            }
        }

        public async Task<IEnumerable<ProcessArea>> GetProcessAreasAsync()
        {
            using var connection = _connectionFactory.CreateConnection();
            try
            {
                var sql = @"
                    SELECT
                        ISNULL(NULLIF(LTRIM(RTRIM(Area)), ''), 'UNASSIGNED') AS Area,
                        COUNT(1) AS ProcessCount
                    FROM CI_Process
                    GROUP BY Area
                    ORDER BY ProcessCount DESC";
                return await connection.QueryAsync<ProcessArea>(sql);
            }
            catch
            {
                return new List<ProcessArea>();
            }
        }

        public async Task<IEnumerable<DeviceGroup>> GetDeviceGroupsAsync()
        {
            using var connection = _connectionFactory.CreateConnection();
            try
            {
                var sql = @"
                    SELECT pg.DeviceGroupCode, pg.DeviceGroupName
                    FROM CI_ProductGroup pg
                    ORDER BY pg.DeviceGroupName";
                return await connection.QueryAsync<DeviceGroup>(sql);
            }
            catch
            {
                return new List<DeviceGroup> { new DeviceGroup { DeviceGroupCode = "DEMO", DeviceGroupName = "Demo Product" } };
            }
        }

        public async Task<IEnumerable<ProductDeviceItem>> GetDevicesAsync(string? deviceGroupCode = null)
        {
            using var connection = _connectionFactory.CreateConnection();
            try
            {
                var sql = @"
                    SELECT
                        p.DeviceCode,
                        ISNULL(p.DeviceName, p.DeviceCode) AS DeviceName,
                        p.DeviceGroupCode,
                        ISNULL(pg.DeviceGroupName, p.DeviceGroupCode) AS DeviceGroupName,
                        COUNT(sq.Seq) AS StepCount
                    FROM CI_Product p
                    LEFT JOIN CI_ProductGroup pg ON p.DeviceGroupCode = pg.DeviceGroupCode
                    LEFT JOIN CI_SQ01 sq ON p.DeviceCode = sq.DeviceCode
                    WHERE (@DeviceGroupCode IS NULL OR @DeviceGroupCode = '' OR p.DeviceGroupCode = @DeviceGroupCode)
                    GROUP BY p.DeviceCode, p.DeviceName, p.DeviceGroupCode, pg.DeviceGroupName
                    HAVING COUNT(sq.Seq) > 0
                    ORDER BY p.DeviceGroupCode, p.DeviceCode";
                return await connection.QueryAsync<ProductDeviceItem>(sql, new { DeviceGroupCode = deviceGroupCode });
            }
            catch
            {
                return new List<ProductDeviceItem>();
            }
        }

        public async Task<SimulationResult> RunSimulationAsync(SimulationInput input, int totalEmployees)
        {
            using var connection = _connectionFactory.CreateConnection();
            var result = new SimulationResult();

            int weeksPerYear = input.EffectiveWeeksPerYear;
            string breakdownMode = string.Equals(input.YearlyBreakdownMode, "Levelized", StringComparison.OrdinalIgnoreCase)
                ? "Levelized"
                : "CapacityFill";
            result.WorkingWeeksPerYear = weeksPerYear;
            result.YearlyBreakdownMode = breakdownMode;

            var machineRequiredHours = new Dictionary<string, decimal>();
            var machineCounts = new Dictionary<string, int>();
            var machineAvailableList = new Dictionary<string, string>();
            var processLaborHours = new Dictionary<string, decimal>();
            var processNames = new Dictionary<string, string>();

            long totalYearlyUnits = 0L;
            var fixedWeeklyMachineHours = new Dictionary<string, decimal>();
            var yearlyDemandMachineHoursTotal = new Dictionary<string, decimal>();
            var fixedWeeklyProcessLabor = new Dictionary<string, decimal>();
            var yearlyProcessLaborTotal = new Dictionary<string, decimal>();

            var avgProcessUph = new Dictionary<string, decimal>();
            var processDefaultMachine = new Dictionary<string, string>();
            var machineNames = new Dictionary<string, (string Name, string Area)>();

            try
            {
                var uphRows = await connection.QueryAsync<dynamic>(@"
                    SELECT ProcCode, AVG(UPH) AS AvgUPH, MAX(MachCode) AS SampleMach
                    FROM CI_IECycleTime_Header
                    WHERE UPH > 0
                    GROUP BY ProcCode");
                foreach (var r in uphRows)
                {
                    string p = (string)r.ProcCode;
                    if (!string.IsNullOrEmpty(p))
                    {
                        avgProcessUph[p] = (decimal)r.AvgUPH;
                        if (r.SampleMach != null)
                            processDefaultMachine[p] = (string)r.SampleMach;
                    }
                }

                var machRows = await connection.QueryAsync<dynamic>("SELECT MachCode, MachName, ISNULL(Area, 'PROD') AS Area FROM MasterMachines");
                foreach (var m in machRows)
                {
                    string mc = (string)m.MachCode;
                    if (!string.IsNullOrEmpty(mc))
                    {
                        machineNames[mc] = ((string)(m.MachName ?? mc), (string)m.Area);
                    }
                }
            }
            catch { }

            foreach (var demandInput in input.Demands)
            {
                if (demandInput.DemandQuantity <= 0)
                    continue;

                string targetDevice = demandInput.DeviceCode ?? string.Empty;
                string targetGroup = demandInput.DeviceGroupCode ?? string.Empty;

                if (string.IsNullOrWhiteSpace(targetDevice))
                {

                    try
                    {
                        var sqlFindMaster = @"
                            SELECT TOP 1 p.DeviceCode
                            FROM CI_Product p
                            JOIN CI_SQ01 sq ON p.DeviceCode = sq.DeviceCode
                            WHERE (@DeviceGroupCode IS NULL OR @DeviceGroupCode = '' OR p.DeviceGroupCode = @DeviceGroupCode)
                            GROUP BY p.DeviceCode
                            ORDER BY COUNT(sq.Seq) DESC, p.DeviceCode";
                        targetDevice = await connection.ExecuteScalarAsync<string>(sqlFindMaster, new { DeviceGroupCode = targetGroup }) ?? string.Empty;
                    }
                    catch { }
                }

                if (string.IsNullOrWhiteSpace(targetDevice))
                {

                    targetDevice = !string.IsNullOrWhiteSpace(targetGroup) ? targetGroup + "-01" : "DEMO-DEVICE";
                }

                List<dynamic> routingSteps = new List<dynamic>();
                try
                {
                    routingSteps = await LoadDeviceRoutingStepsAsync(connection, targetDevice, targetGroup);
                }
                catch { }

                if (routingSteps.Count == 0)
                {

                    routingSteps = new List<dynamic>
                    {
                        new { DeviceCode = targetDevice, DeviceName = "Demo " + targetDevice, DeviceGroupCode = targetGroup, Seq = 5, ProcCode = "LOAD", ProcName = "LOADING PO", ProcessArea = "FL-PREP", LaborHour = 1.0, MachineHour = 0.0 },
                        new { DeviceCode = targetDevice, DeviceName = "Demo " + targetDevice, DeviceGroupCode = targetGroup, Seq = 10, ProcCode = "AA", ProcName = "ASIC ATTACH", ProcessArea = "FL-TPS", LaborHour = 1.0, MachineHour = 0.00048 },
                        new { DeviceCode = targetDevice, DeviceName = "Demo " + targetDevice, DeviceGroupCode = targetGroup, Seq = 30, ProcCode = "WBT", ProcName = "WIRE BOND TPS", ProcessArea = "FL-TPS", LaborHour = 1.0, MachineHour = 0.00067 },
                        new { DeviceCode = targetDevice, DeviceName = "Demo " + targetDevice, DeviceGroupCode = targetGroup, Seq = 50, ProcCode = "PWT", ProcName = "PREWELD TPS", ProcessArea = "FL-TPS", LaborHour = 1.0, MachineHour = 0.00028 },
                        new { DeviceCode = targetDevice, DeviceName = "Demo " + targetDevice, DeviceGroupCode = targetGroup, Seq = 60, ProcCode = "WDT", ProcName = "WELDING TPS", ProcessArea = "FL-TPS", LaborHour = 1.0, MachineHour = 0.00057 },
                        new { DeviceCode = targetDevice, DeviceName = "Demo " + targetDevice, DeviceGroupCode = targetGroup, Seq = 80, ProcCode = "LTT", ProcName = "LEAK TEST TPS", ProcessArea = "BL-TPS", LaborHour = 1.0, MachineHour = 0.00022 },
                        new { DeviceCode = targetDevice, DeviceName = "Demo " + targetDevice, DeviceGroupCode = targetGroup, Seq = 120, ProcCode = "PKS", ProcName = "PACKING TPS SENSOR", ProcessArea = "BL-TPS", LaborHour = 1.0, MachineHour = 0.0 }
                    };
                }

                result.TotalDevicesSimulated++;

                int demandQty = demandInput.DemandQuantity;
                bool isYearlyDemand = string.Equals(demandInput.DemandPeriod, "Yearly", StringComparison.OrdinalIgnoreCase);
                string normalizedPeriod = isYearlyDemand ? "Yearly" : "Weekly";
                decimal weeklyEquivalentUnits = isYearlyDemand
                    ? Math.Round((decimal)demandQty / weeksPerYear, 2)
                    : demandQty;
                decimal exactWeeklyUnits = isYearlyDemand
                    ? (decimal)demandQty / weeksPerYear
                    : demandQty;

                if (isYearlyDemand)
                {
                    totalYearlyUnits += demandQty;
                }

                foreach (var step in routingSteps)
                {
                    int seq = (int)step.Seq;
                    string procCode = "SEQ-" + seq;
                    string procName = (string)(step.ProcName ?? ("Process Step " + seq));
                    string procArea = (string)(step.ProcessArea ?? "PROD");

                    decimal machineHourPerPcs = step.MachineHour != null ? Convert.ToDecimal(step.MachineHour) : 0m;
                    decimal laborHourPerPcs = step.LaborHour != null ? Convert.ToDecimal(step.LaborHour) : 0m;

                    bool isMachineStep = machineHourPerPcs > 0m;
                    decimal reqMachHours = machineHourPerPcs * exactWeeklyUnits;
                    decimal reqLaborHours = laborHourPerPcs * exactWeeklyUnits;

                    decimal stepUph = machineHourPerPcs > 0m
                        ? Math.Round(1.0m / machineHourPerPcs, 1)
                        : (laborHourPerPcs > 0m ? Math.Round(1.0m / laborHourPerPcs, 1) : 0m);

                    int machCount = step.MachineCount != null ? Convert.ToInt32(step.MachineCount) : 1;
                    if (machCount <= 0) machCount = 1;
                    string availMachs = step.AvailableMachines != null ? (string)step.AvailableMachines : "";

                    string machCode;
                    string machName;

                    if (isMachineStep)
                    {
                        machCode = (string)(step.MachCode ?? ("MC-SEQ" + seq));
                        machName = (string)(step.MachName ?? (procName + " (Machine)"));

                        if (!machineNames.ContainsKey(machCode))
                            machineNames[machCode] = (machName, procArea);

                        if (!machineCounts.ContainsKey(machCode) || machCount > machineCounts[machCode])
                            machineCounts[machCode] = machCount;
                        if (!string.IsNullOrEmpty(availMachs))
                            machineAvailableList[machCode] = availMachs;

                        if (!machineRequiredHours.ContainsKey(machCode))
                            machineRequiredHours[machCode] = 0m;
                        machineRequiredHours[machCode] += reqMachHours;

                        if (isYearlyDemand)
                        {
                            yearlyDemandMachineHoursTotal[machCode] = yearlyDemandMachineHoursTotal.GetValueOrDefault(machCode, 0m) + (machineHourPerPcs * demandQty);
                        }
                        else
                        {
                            fixedWeeklyMachineHours[machCode] = fixedWeeklyMachineHours.GetValueOrDefault(machCode, 0m) + (machineHourPerPcs * demandQty);
                        }
                    }
                    else
                    {
                        machCode = "MANUAL-SEQ" + seq;
                        machName = "Manual Station: " + procName;
                    }

                    string processKey = procName;
                    if (!processLaborHours.ContainsKey(processKey))
                    {
                        processLaborHours[processKey] = 0m;
                        processNames[processKey] = procName;
                    }
                    processLaborHours[processKey] += reqLaborHours;

                    if (isYearlyDemand)
                    {
                        yearlyProcessLaborTotal[processKey] = yearlyProcessLaborTotal.GetValueOrDefault(processKey, 0m) + (laborHourPerPcs * demandQty);
                    }
                    else
                    {
                        fixedWeeklyProcessLabor[processKey] = fixedWeeklyProcessLabor.GetValueOrDefault(processKey, 0m) + (laborHourPerPcs * demandQty);
                    }

                    result.RoutingSteps.Add(new ProcessRoutingStep
                    {
                        DeviceCode = (string)(step.DeviceCode ?? targetDevice),
                        DeviceName = (string)(step.DeviceName ?? targetDevice),
                        DeviceGroupCode = (string)(step.DeviceGroupCode ?? targetGroup ?? string.Empty),
                        Seq = seq,
                        ProcCode = procCode,
                        ProcName = procName,
                        Area = procArea,
                        MachCode = machCode,
                        MachName = machName,
                        MachineCount = machCount,
                        AvailableMachines = availMachs,
                        UPH = stepUph,
                        LaborHour = laborHourPerPcs,
                        LimitReject = 1.0m,
                        DemandUnits = weeklyEquivalentUnits,
                        InputDemandUnits = demandQty,
                        DemandPeriod = normalizedPeriod,
                        MachineHoursRequired = reqMachHours,
                        LaborHoursRequired = reqLaborHours,
                        IsMachineStep = isMachineStep
                    });
                }
            }

            foreach (var kvp in machineRequiredHours)
            {
                string machCode = kvp.Key;
                decimal required = kvp.Value;

                var machResult = new MachineCapacityResult
                {
                    MachCode = machCode,
                    RequiredHours = required,
                    ActiveMachinesCount = machineCounts.GetValueOrDefault(machCode, 1),
                    AvailableMachines = machineAvailableList.GetValueOrDefault(machCode, machCode)
                };

                if (machineNames.ContainsKey(machCode))
                {
                    machResult.MachName = machineNames[machCode].Name;
                    machResult.Area = machineNames[machCode].Area;
                }
                else
                {
                    machResult.MachName = machCode;
                    machResult.Area = machCode.Contains("-") ? machCode.Split('-')[1] : "PROD";
                }

                machResult.AvailableNormalHours = input.NormalHoursPerShift * input.WorkingDays * input.ShiftsPerDay * machResult.ActiveMachinesCount;
                machResult.AvailableOvertimeHours = machResult.AvailableNormalHours * (input.OvertimeLimitPercent / 100m);

                result.MachineResults.Add(machResult);

                result.RequiredHours += machResult.RequiredHours;
                result.AvailableNormalHours += machResult.AvailableNormalHours;
                result.AvailableOvertimeHours += machResult.AvailableOvertimeHours;

                if (!machResult.IsCapacityMet)
                {
                    result.Bottlenecks.Add(machResult);
                }
            }

            result.OperatorHoursPerShift = input.NormalHoursPerShift;
            decimal availablePerPersonZeroOT = input.AvailableHoursPerPerson > 0 ? input.AvailableHoursPerPerson : 36.25m;
            decimal availablePerPersonWithOT = availablePerPersonZeroOT * (1m + input.OvertimeLimitPercent / 100m);

            foreach (var kvp in processLaborHours)
            {
                var mp = new ProcessManpowerResult
                {
                    ProcCode = kvp.Key,
                    ProcName = processNames.ContainsKey(kvp.Key) ? processNames[kvp.Key] : kvp.Key,
                    TotalLaborHoursRequired = kvp.Value,
                    AvailableHoursPerPerson = availablePerPersonZeroOT
                };

                decimal exactHeadcount = availablePerPersonZeroOT > 0
                    ? (mp.TotalLaborHoursRequired / availablePerPersonZeroOT)
                    : 0m;

                mp.ExactHeadcount = Math.Round(exactHeadcount, 2);
                mp.BaseHeadcount = (int)Math.Floor(exactHeadcount);
                mp.OvertimeEquivalent = Math.Round(exactHeadcount - mp.BaseHeadcount, 2);
                mp.OvertimeHoursNeeded = Math.Round(mp.OvertimeEquivalent * availablePerPersonZeroOT, 1);
                mp.OvertimeRatePercent = mp.BaseHeadcount > 0
                    ? Math.Round((mp.OvertimeEquivalent / mp.BaseHeadcount) * 100m, 1)
                    : (mp.OvertimeEquivalent > 0 ? 100m : 0m);

                mp.HeadcountZeroOvertime = (int)Math.Ceiling(exactHeadcount);
                mp.HeadcountWithOvertime = mp.BaseHeadcount;

                result.ManpowerResults.Add(mp);
            }

            decimal totalExactHc = availablePerPersonZeroOT > 0
                ? (result.ManpowerResults.Sum(x => x.TotalLaborHoursRequired) / availablePerPersonZeroOT)
                : 0m;

            result.TotalExactHeadcount = Math.Round(totalExactHc, 2);
            result.TotalBaseHeadcount = result.ManpowerResults.Sum(x => x.BaseHeadcount);
            result.TotalOvertimeEquivalent = Math.Round(result.ManpowerResults.Sum(x => x.OvertimeEquivalent), 2);
            result.TotalOvertimeHours = Math.Round(result.ManpowerResults.Sum(x => x.OvertimeHoursNeeded), 1);
            result.AverageOvertimeRatePercent = result.TotalBaseHeadcount > 0
                ? Math.Round((result.TotalOvertimeEquivalent / result.TotalBaseHeadcount) * 100m, 1)
                : 0m;

            result.TotalHeadcountZeroOvertime = (int)Math.Ceiling(totalExactHc);
            result.TotalHeadcountWithOvertime = result.TotalBaseHeadcount;

            if (totalYearlyUnits > 0)
            {
                result.HasYearlyDemand = true;
                result.TotalYearlyDemandUnits = totalYearlyUnits;

                decimal weeklyNormalAvailPerMachine = input.NormalHoursPerShift * input.WorkingDays * input.ShiftsPerDay;
                decimal weeklyOvertimeAvailPerMachine = weeklyNormalAvailPerMachine * (input.OvertimeLimitPercent / 100m);
                decimal weeklyTotalAvailPerMachine = weeklyNormalAvailPerMachine + weeklyOvertimeAvailPerMachine;

                string? constraintMach = null;
                decimal constraintUnitHours = 0m;
                decimal constraintFixedWeeklyHours = 0m;
                long minMaxUnits = long.MaxValue;
                long minNormalUnits = long.MaxValue;

                foreach (var kvp in yearlyDemandMachineHoursTotal)
                {
                    if (kvp.Value <= 0m) continue;
                    decimal unitHours = kvp.Value / totalYearlyUnits;
                    decimal fixedHrs = fixedWeeklyMachineHours.GetValueOrDefault(kvp.Key, 0m);
                    decimal remNormHrs = Math.Max(0m, weeklyNormalAvailPerMachine - fixedHrs);
                    decimal remTotalHrs = Math.Max(0m, weeklyTotalAvailPerMachine - fixedHrs);

                    long normCapUnits = (long)Math.Floor(remNormHrs / unitHours);
                    long maxCapUnits = (long)Math.Floor(remTotalHrs / unitHours);

                    if (maxCapUnits < minMaxUnits || (maxCapUnits == minMaxUnits && normCapUnits < minNormalUnits))
                    {
                        minMaxUnits = maxCapUnits;
                        minNormalUnits = normCapUnits;
                        constraintMach = kvp.Key;
                        constraintUnitHours = unitHours;
                        constraintFixedWeeklyHours = fixedHrs;
                    }
                }

                decimal bottleneckNormalHours = weeklyNormalAvailPerMachine;
                decimal bottleneckTotalHours = weeklyTotalAvailPerMachine;

                if (constraintMach != null)
                {
                    string mName = machineNames.ContainsKey(constraintMach) ? machineNames[constraintMach].Name : constraintMach;
                    result.BottleneckConstraintName = $"{constraintMach} - {mName}";
                    result.WeeklyNormalCapacityUnits = minNormalUnits;
                    result.WeeklyOvertimeCapacityUnits = Math.Max(0L, minMaxUnits - minNormalUnits);
                }
                else
                {
                    decimal totalYearlyLabor = yearlyProcessLaborTotal.Values.Sum();
                    decimal laborPerUnit = totalYearlyLabor / totalYearlyUnits;
                    if (totalEmployees > 0 && laborPerUnit > 0m)
                    {
                        decimal fixedLabor = fixedWeeklyProcessLabor.Values.Sum();
                        bottleneckNormalHours = totalEmployees * input.AvailableHoursPerPerson;
                        bottleneckTotalHours = bottleneckNormalHours * (1m + input.OvertimeLimitPercent / 100m);
                        decimal remNormLabor = Math.Max(0m, bottleneckNormalHours - fixedLabor);
                        decimal remTotalLabor = Math.Max(0m, bottleneckTotalHours - fixedLabor);

                        long normUnits = (long)Math.Floor(remNormLabor / laborPerUnit);
                        long maxUnits = (long)Math.Floor(remTotalLabor / laborPerUnit);
                        result.BottleneckConstraintName = $"Manual Labor ({totalEmployees} Active Operators)";
                        result.WeeklyNormalCapacityUnits = normUnits;
                        result.WeeklyOvertimeCapacityUnits = Math.Max(0L, maxUnits - normUnits);
                        constraintUnitHours = laborPerUnit;
                        constraintFixedWeeklyHours = fixedLabor;
                    }
                    else
                    {
                        long avgWeekly = (totalYearlyUnits + weeksPerYear - 1) / weeksPerYear;
                        result.BottleneckConstraintName = "Manual Station (Unconstrained)";
                        result.WeeklyNormalCapacityUnits = avgWeekly;
                        result.WeeklyOvertimeCapacityUnits = (long)Math.Floor(avgWeekly * (input.OvertimeLimitPercent / 100m));
                        bottleneckNormalHours = input.AvailableHoursPerPerson;
                        bottleneckTotalHours = bottleneckNormalHours * (1m + input.OvertimeLimitPercent / 100m);
                    }
                }

                long cNorm = result.WeeklyNormalCapacityUnits;
                long cOt = result.WeeklyOvertimeCapacityUnits;
                long cMax = cNorm + cOt;

                result.RequiredWeeksAtMaxCapacity = cMax > 0
                    ? Math.Round((decimal)totalYearlyUnits / cMax, 1)
                    : 0m;

                long remaining = totalYearlyUnits;
                long cumulative = 0L;
                long baseLevelTarget = totalYearlyUnits / weeksPerYear;
                long levelRemainder = totalYearlyUnits % weeksPerYear;

                decimal availPersonZeroOT = input.AvailableHoursPerPerson;
                decimal availPersonWithOT = input.AvailableHoursPerPerson * (1m + input.OvertimeLimitPercent / 100m);
                var allProcKeys = fixedWeeklyProcessLabor.Keys.Union(yearlyProcessLaborTotal.Keys).ToList();

                for (int w = 1; w <= weeksPerYear; w++)
                {
                    long plannedTarget;
                    long normalUnits;
                    long otUnits;
                    long shortageUnits = 0L;

                    if (breakdownMode == "Levelized")
                    {
                        plannedTarget = baseLevelTarget + (w <= levelRemainder ? 1L : 0L);
                        normalUnits = Math.Min(plannedTarget, cNorm);
                        otUnits = Math.Min(Math.Max(0L, plannedTarget - normalUnits), cOt);
                        long actual = normalUnits + otUnits;
                        shortageUnits = Math.Max(0L, plannedTarget - actual);
                        cumulative += actual;
                        remaining = Math.Max(0L, totalYearlyUnits - cumulative);
                    }
                    else
                    {
                        long weeksAfter = weeksPerYear - w;
                        long futureNormalCap = weeksAfter * cNorm;
                        normalUnits = Math.Min(remaining, cNorm);
                        long remAfterNorm = remaining - normalUnits;
                        long otNeededNow = Math.Max(0L, remAfterNorm - futureNormalCap);
                        otUnits = Math.Min(otNeededNow, cOt);
                        long actual = normalUnits + otUnits;
                        plannedTarget = remaining > 0 ? Math.Min(remaining, Math.Max(actual, cNorm)) : 0L;
                        remaining -= actual;
                        cumulative += actual;
                        if (w == weeksPerYear && remaining > 0)
                        {
                            shortageUnits = remaining;
                            plannedTarget = actual + remaining;
                        }
                    }

                    long scheduled = normalUnits + otUnits;
                    if (scheduled > 0)
                        result.ActiveProductionWeeks++;
                    if (result.CompletionWeek == null && cumulative >= totalYearlyUnits)
                        result.CompletionWeek = w;

                    decimal hoursUsed = constraintUnitHours > 0m
                        ? constraintFixedWeeklyHours + (scheduled * constraintUnitHours)
                        : 0m;

                    int weekHeadcount = 0;
                    if (scheduled > 0 || fixedWeeklyProcessLabor.Count > 0)
                    {
                        decimal personCap = otUnits > 0 ? availPersonWithOT : availPersonZeroOT;
                        if (personCap > 0m)
                        {
                            foreach (var pk in allProcKeys)
                            {
                                decimal pHrs = fixedWeeklyProcessLabor.GetValueOrDefault(pk, 0m)
                                    + (yearlyProcessLaborTotal.TryGetValue(pk, out var yTot) ? scheduled * (yTot / totalYearlyUnits) : 0m);
                                if (pHrs > 0m)
                                    weekHeadcount += (int)Math.Ceiling(pHrs / personCap);
                            }
                        }
                    }

                    string status = shortageUnits > 0 || (scheduled == 0 && remaining > 0)
                        ? "Shortage"
                        : scheduled == 0
                            ? "Completed"
                            : otUnits > 0
                                ? "Overtime"
                                : "Normal";

                    result.WeeklyBreakdowns.Add(new WeeklyDemandBreakdown
                    {
                        WeekNumber = w,
                        PlannedDemandUnits = plannedTarget,
                        NormalCapacityUnits = normalUnits,
                        OvertimeCapacityUnits = otUnits,
                        ShortageUnits = shortageUnits,
                        CumulativeUnits = cumulative,
                        RemainingYearlyDemand = remaining,
                        BottleneckHoursUsed = hoursUsed,
                        BottleneckNormalHours = bottleneckNormalHours,
                        BottleneckTotalHours = bottleneckTotalHours,
                        RequiredHeadcount = weekHeadcount,
                        Status = status
                    });
                }

                result.TotalYearlyDeliverableUnits = cumulative;
                result.TotalYearlyShortageUnits = Math.Max(0L, totalYearlyUnits - cumulative);
            }

            if (result.IsCapacityMet)
            {
                string headcountInfo = (result.TotalHeadcountZeroOvertime == result.TotalHeadcountWithOvertime || input.OvertimeLimitPercent == 0)
                    ? $"{result.TotalHeadcountZeroOvertime} operators (Standard 7.25h/shift, No Overtime)"
                    : $"{result.TotalHeadcountWithOvertime} operators (with {input.OvertimeLimitPercent}% Overtime) or {result.TotalHeadcountZeroOvertime} operators (Zero OT)";

                if (result.HasYearlyDemand)
                {
                    string finishNote = breakdownMode == "CapacityFill" && result.CompletionWeek.HasValue
                        ? $"Target completed by Week {result.CompletionWeek} of {weeksPerYear} working weeks."
                        : $"Evenly distributed across {weeksPerYear} working weeks.";
                    result.Recommendation = $"✅ Capacity is SUFFICIENT for Yearly Demand ({result.TotalYearlyDemandUnits:N0} units). Weekly Capacity Owned: {result.WeeklyNormalCapacityUnits:N0} units/wk Normal ({result.WeeklyMaxCapacityUnits:N0} units/wk inc. OT). {finishNote} Avg Headcount: {headcountInfo}.";
                }
                else
                {
                    result.Recommendation = $"✅ Capacity is SUFFICIENT across all {result.RoutingSteps.Count} sequence steps. Required Headcount: {headcountInfo}.";
                }
            }
            else
            {
                var topBottlenecks = result.Bottlenecks.Count > 0
                    ? string.Join(", ", result.Bottlenecks.OrderByDescending(b => b.UtilizationPercent).Take(3).Select(b => $"{b.MachCode} ({b.UtilizationPercent:N0}%)"))
                    : result.BottleneckConstraintName;

                if (result.HasYearlyDemand && result.TotalYearlyShortageUnits > 0)
                {
                    string weeksNeeded = result.RequiredWeeksAtMaxCapacity > 0
                        ? $" (requires ~{result.RequiredWeeksAtMaxCapacity:N1} weeks at max capacity)"
                        : "";
                    result.Recommendation = $"⚠️ CAPACITY SHORTAGE for Yearly Demand ({result.TotalYearlyDemandUnits:N0} units): Max deliverable in {weeksPerYear} weeks is {result.TotalYearlyDeliverableUnits:N0} units — Shortage of {result.TotalYearlyShortageUnits:N0} units{weeksNeeded}. Bottleneck: {topBottlenecks}. Avg Headcount: {result.TotalHeadcountZeroOvertime} (No OT) / {result.TotalHeadcountWithOvertime} ({input.OvertimeLimitPercent}% OT).";
                }
                else
                {
                    result.Recommendation = $"⚠️ CAPACITY SHORTAGE detected on {result.Bottlenecks.Count} bottleneck machines: {topBottlenecks}. Required Headcount: {result.TotalHeadcountZeroOvertime} operators (No OT) or {result.TotalHeadcountWithOvertime} operators (with {input.OvertimeLimitPercent}% OT).";
                }
            }

            return result;
        }

        public async Task<List<ProductDeviceItem>> GetAllDevicesQuickListAsync()
        {
            using var connection = _connectionFactory.CreateConnection();
            try
            {
                var sql = @"
                    SELECT
                        sq.DeviceCode,
                        ISNULL(p.DeviceName, sq.DeviceCode) AS DeviceName,
                        ISNULL(p.DeviceGroupCode, '') AS DeviceGroupCode,
                        COUNT(sq.Seq) AS StepCount
                    FROM CI_SQ01 sq
                    LEFT JOIN CI_Product p ON sq.DeviceCode = p.DeviceCode
                    GROUP BY sq.DeviceCode, p.DeviceName, p.DeviceGroupCode
                    ORDER BY sq.DeviceCode";
                return (await connection.QueryAsync<ProductDeviceItem>(sql)).AsList();
            }
            catch
            {
                return new List<ProductDeviceItem>();
            }
        }

        public async Task<DeviceCapacityAnalysisResult> AnalyzeDeviceCapacityAsync(DeviceCapacitySimulationInput input)
        {
            using var connection = _connectionFactory.CreateConnection();
            var result = new DeviceCapacityAnalysisResult
            {
                ShiftSystem = input.ShiftSystem,
                ShiftsPerDay = input.ShiftsPerDay,
                OvertimeLimitPercent = input.OvertimeLimitPercent,
                WorkingWeeksPerYear = input.EffectiveWeeksPerYear,
                AvailableHoursPerPersonZeroOt = input.AvailableHoursPerPersonZeroOt,
                AvailableHoursPerPersonWithOt = input.AvailableHoursPerPersonWithOt,
                AvailableMachineHoursNormal = input.AvailableMachineHoursNormal,
                AvailableMachineHoursWithOt = input.AvailableMachineHoursWithOt
            };

            var validDevices = input.Devices?
                .Where(d => !string.IsNullOrWhiteSpace(d.DeviceCode) && d.DemandQuantity > 0)
                .ToList() ?? new List<DeviceDemandInput>();

            if (validDevices.Count == 0)
                return result;

            result.TotalDevicesCount = validDevices.Count;

            var deviceCodes = validDevices.Select(d => d.DeviceCode.Trim()).Distinct().ToList();

            List<dynamic> allSteps = new List<dynamic>();

            bool hasWorkCenterCol = false;
            try
            {
                hasWorkCenterCol = await connection.ExecuteScalarAsync<int>(
                    "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SQ01') AND name = 'WorkCenter'") > 0;
            }
            catch { }

            string wcExpr = hasWorkCenterCol
                ? "COALESCE(NULLIF(LTRIM(RTRIM(sq.WorkCenter)), ''), NULLIF(LTRIM(RTRIM(sq.Description)), ''), 'Process ' + CAST(sq.Seq AS NVARCHAR(10)))"
                : "COALESCE(NULLIF(LTRIM(RTRIM(sq.Description)), ''), 'Process ' + CAST(sq.Seq AS NVARCHAR(10)))";

            string sqSql = $@"
                SELECT
                    sq.DeviceCode,
                    ISNULL(p.DeviceName, sq.DeviceCode) AS DeviceName,
                    sq.Seq,
                    CAST(sq.Seq AS NVARCHAR(50)) AS ProcCode,
                    ISNULL(sq.Description, 'Process ' + CAST(sq.Seq AS NVARCHAR(10))) AS Description,
                    {wcExpr} AS WorkCenter,
                    ISNULL(sq.Description, 'Process ' + CAST(sq.Seq AS NVARCHAR(10))) AS MachineName,
                    'PROD' AS Area,
                    1 AS MachineCount,
                    {wcExpr} AS AvailableMachines,
                    ISNULL(sq.MachineHour, 0) AS MachineHour,
                    ISNULL(sq.LaborHour, 0) AS LaborHour
                FROM CI_SQ01 sq
                LEFT JOIN CI_Product p ON sq.DeviceCode = p.DeviceCode
                WHERE sq.DeviceCode IN @DeviceCodes
                ORDER BY sq.DeviceCode, sq.Seq ASC";

            try
            {
                allSteps = (await connection.QueryAsync<dynamic>(sqSql, new { DeviceCodes = deviceCodes })).AsList();
            }
            catch { }

            var coveredDevices = allSteps.Select(s => ((string)s.DeviceCode).Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToHashSet();
            var missingDevices = deviceCodes.Where(d => !coveredDevices.Contains(d)).ToList();

            if (missingDevices.Count > 0)
            {

                try
                {
                    string fallbackSql = @"
                        SELECT
                            dp.DeviceCode,
                            ISNULL(p.DeviceName, dp.DeviceCode) AS DeviceName,
                            dp.Seq,
                            dp.ProcCode,
                            ISNULL(pr.ProcName, dp.ProcCode) AS Description,
                            dp.ProcCode AS WorkCenter,
                            ISNULL(pr.ProcName, dp.ProcCode) AS MachineName,
                            'PROD' AS Area,
                            1 AS MachineCount,
                            dp.ProcCode AS AvailableMachines,
                            CASE
                                WHEN ISNULL(dp.TAKTTime, 0) > 0 THEN (CASE WHEN dp.TAKTTime > 5 THEN dp.TAKTTime / 3600.0 ELSE dp.TAKTTime END)
                                ELSE 0.005
                            END AS MachineHour,
                            dp.LaborHour
                        FROM CI_DeviceProcess dp
                        LEFT JOIN CI_Product p ON dp.DeviceCode = p.DeviceCode
                        LEFT JOIN CI_Process pr ON dp.ProcCode = pr.ProcCode
                        WHERE dp.DeviceCode IN @MissingCodes
                        ORDER BY dp.DeviceCode, dp.Seq ASC";
                    var fallbackSteps = (await connection.QueryAsync<dynamic>(fallbackSql, new { MissingCodes = missingDevices })).AsList();
                    allSteps.AddRange(fallbackSteps);
                }
                catch { }
            }

            var stepsByDevice = allSteps
                .GroupBy(s => (string)s.DeviceCode)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            var machineLoadsDict = new Dictionary<string, DeviceMachineLoadItem>(StringComparer.OrdinalIgnoreCase);
            var laborLoadsDict = new Dictionary<string, DeviceLaborLoadItem>(StringComparer.OrdinalIgnoreCase);

            foreach (var devInput in validDevices)
            {
                string code = devInput.DeviceCode.Trim();
                int demandQty = devInput.DemandQuantity;
                bool isYearly = string.Equals(devInput.DemandPeriod, "Yearly", StringComparison.OrdinalIgnoreCase);
                decimal exactWeeklyUnits = isYearly
                    ? (decimal)demandQty / input.EffectiveWeeksPerYear
                    : demandQty;

                result.TotalWeeklyUnits += exactWeeklyUnits;

                if (!stepsByDevice.TryGetValue(code, out var devSteps) || devSteps.Count == 0)
                {
                    continue;
                }

                foreach (var step in devSteps)
                {
                    int seq = (int)step.Seq;
                    string desc = (string)(step.Description ?? ("Process " + seq));
                    string? rawWc = step.WorkCenter != null ? (string)step.WorkCenter : null;
                    string workCenter = ResolveWorkCenter(rawWc, desc);
                    string machName = step.MachineName != null && !string.IsNullOrWhiteSpace((string)step.MachineName)
                        ? (string)step.MachineName
                        : ResolveMachineName(workCenter, desc);
                    string machArea = step.Area != null && !string.IsNullOrWhiteSpace((string)step.Area) ? (string)step.Area : "PROD";
                    int machCount = step.MachineCount != null ? Convert.ToInt32(step.MachineCount) : 1;
                    if (machCount <= 0) machCount = 1;
                    string availMachs = step.AvailableMachines != null ? (string)step.AvailableMachines : workCenter;

                    decimal machHour = step.MachineHour != null ? Convert.ToDecimal(step.MachineHour) : 0m;
                    decimal laborHour = step.LaborHour != null ? Convert.ToDecimal(step.LaborHour) : 0m;

                    decimal stepReqMachHrs = machHour * exactWeeklyUnits;
                    decimal stepReqLaborHrs = laborHour * exactWeeklyUnits;

                    result.RoutingSteps.Add(new DeviceRoutingStepItem
                    {
                        DeviceCode = code,
                        DeviceName = (string)(step.DeviceName ?? code),
                        Seq = seq,
                        Description = desc,
                        WorkCenter = workCenter,
                        MachineName = machName,
                        MachineCount = machCount,
                        AvailableMachines = availMachs,
                        MachineHour = machHour,
                        LaborHour = laborHour,
                        DemandUnits = exactWeeklyUnits,
                        InputDemand = demandQty,
                        Period = isYearly ? "Yearly" : "Weekly",
                        RequiredMachineHours = stepReqMachHrs,
                        RequiredLaborHours = stepReqLaborHrs
                    });

                    if (machHour > 0m)
                    {
                        if (!machineLoadsDict.TryGetValue(workCenter, out var machItem))
                        {
                            machItem = new DeviceMachineLoadItem
                            {
                                WorkCenter = workCenter,
                                MachineName = machName,
                                Area = machArea,
                                ActiveMachinesCount = machCount,
                                AvailableMachines = availMachs,
                                AvailableNormalHours = input.AvailableMachineHoursNormal * machCount,
                                AvailableWithOvertimeHours = input.AvailableMachineHoursWithOt * machCount
                            };
                            machineLoadsDict[workCenter] = machItem;
                        }
                        else
                        {
                            if (machCount > machItem.ActiveMachinesCount)
                            {
                                machItem.ActiveMachinesCount = machCount;
                                machItem.AvailableMachines = availMachs;
                                machItem.AvailableNormalHours = input.AvailableMachineHoursNormal * machCount;
                                machItem.AvailableWithOvertimeHours = input.AvailableMachineHoursWithOt * machCount;
                            }
                        }

                        machItem.RequiredHours += stepReqMachHrs;
                        if (!machItem.ContributingDevices.Contains(code))
                            machItem.ContributingDevices.Add(code);

                        if (!machItem.DeviceHoursBreakdown.ContainsKey(code))
                            machItem.DeviceHoursBreakdown[code] = 0m;
                        machItem.DeviceHoursBreakdown[code] += stepReqMachHrs;
                    }

                    if (laborHour > 0m)
                    {
                        string laborKey = workCenter;
                        if (!laborLoadsDict.TryGetValue(laborKey, out var laborItem))
                        {
                            laborItem = new DeviceLaborLoadItem
                            {
                                WorkCenter = workCenter,
                                ProcessName = desc
                            };
                            laborLoadsDict[laborKey] = laborItem;
                        }

                        laborItem.TotalLaborHours += stepReqLaborHrs;
                        if (!laborItem.ContributingDevices.Contains(code))
                            laborItem.ContributingDevices.Add(code);
                    }
                }
            }

            result.MachineLoads = machineLoadsDict.Values
                .OrderByDescending(m => m.UtilizationPercent)
                .ThenByDescending(m => m.RequiredHours)
                .ToList();

            result.Bottlenecks = result.MachineLoads.Where(m => m.IsBottleneck).ToList();
            result.BottleneckMachineCount = result.Bottlenecks.Count;
            result.IsMachineCapacityMet = result.BottleneckMachineCount == 0;
            result.TotalRequiredMachineHours = result.MachineLoads.Sum(m => m.RequiredHours);
            result.TotalAvailableMachineHours = result.MachineLoads.Sum(m => m.AvailableWithOvertimeHours);

            decimal totalLabor = laborLoadsDict.Values.Sum(l => l.TotalLaborHours);
            result.TotalRequiredLaborHours = totalLabor;

            decimal availLabor0Ot = input.AvailableHoursPerPersonZeroOt > 0 ? input.AvailableHoursPerPersonZeroOt : 36.25m;
            decimal availLaborWithOt = input.AvailableHoursPerPersonWithOt > 0 ? input.AvailableHoursPerPersonWithOt : 39.875m;

            decimal totalExact = availLabor0Ot > 0 ? (totalLabor / availLabor0Ot) : 0m;
            result.TotalExactHeadcount = Math.Round(totalExact, 2);
            result.TotalBaseHeadcount = (int)Math.Floor(totalExact);
            result.TotalOvertimeEquivalent = Math.Round(totalExact - result.TotalBaseHeadcount, 2);
            result.TotalOvertimeHours = Math.Round(result.TotalOvertimeEquivalent * availLabor0Ot, 1);
            result.AverageOvertimeRatePercent = result.TotalBaseHeadcount > 0
                ? Math.Round((result.TotalOvertimeEquivalent / result.TotalBaseHeadcount) * 100m, 1)
                : 0m;

            result.TotalHeadcountZeroOt = (int)Math.Ceiling(totalExact);
            result.TotalHeadcountWithOt = result.TotalBaseHeadcount;

            int availableHeadcount = 0;
            string headcountSourceUsed = "Database (CI_Employee)";

            bool useCustomHc = input.UseCustomHeadcount || string.Equals(input.HeadcountSource, "Manual", StringComparison.OrdinalIgnoreCase);

            if (useCustomHc && input.AvailableHeadcount > 0)
            {
                availableHeadcount = input.AvailableHeadcount;
                headcountSourceUsed = "Manual Input";
            }
            else
            {
                try
                {
                    availableHeadcount = await connection.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM CI_Employee");
                    headcountSourceUsed = "Database (CI_Employee)";
                }
                catch { }

                if (availableHeadcount == 0 && input.AvailableHeadcount > 0)
                {
                    availableHeadcount = input.AvailableHeadcount;
                    headcountSourceUsed = "Manual Input (Fallback)";
                }
            }

            result.AvailableHeadcount = availableHeadcount;
            result.HeadcountSourceUsed = headcountSourceUsed;
            result.TotalAvailableLaborHoursNormal = availableHeadcount * availLabor0Ot;
            result.TotalAvailableLaborHoursWithOt = availableHeadcount * availLaborWithOt;

            foreach (var l in laborLoadsDict.Values)
            {
                decimal exactHc = availLabor0Ot > 0 ? (l.TotalLaborHours / availLabor0Ot) : 0m;
                l.ExactHeadcount = Math.Round(exactHc, 2);
                l.BaseHeadcount = (int)Math.Floor(exactHc);
                l.OvertimeEquivalent = Math.Round(exactHc - l.BaseHeadcount, 2);
                l.OvertimeHoursNeeded = Math.Round(l.OvertimeEquivalent * availLabor0Ot, 1);
                l.OvertimeRatePercent = l.BaseHeadcount > 0
                    ? Math.Round((l.OvertimeEquivalent / l.BaseHeadcount) * 100m, 1)
                    : (l.OvertimeEquivalent > 0 ? 100m : 0m);

                l.HeadcountZeroOt = (int)Math.Ceiling(exactHc);
                l.HeadcountWithOt = l.BaseHeadcount;
                l.PercentOfTotalLabor = totalLabor > 0 ? (l.TotalLaborHours / totalLabor) * 100m : 0m;
            }

            result.LaborLoads = laborLoadsDict.Values
                .OrderByDescending(l => l.TotalLaborHours)
                .ToList();

            // Generate weekly load chart breakdown for single or concurrent multi-device simulation
            if (validDevices.Count >= 1)
            {
                var palette = new[]
                {
                    "#3b82f6",
                    "#10b981",
                    "#f59e0b",
                    "#8b5cf6",
                    "#ec4899",
                    "#06b6d4",
                    "#6366f1",
                    "#14b8a6",
                    "#f97316",
                    "#84cc16",
                    "#a855f7",
                    "#e11d48"
                };

                int weeksCount = input.EffectiveWeeksPerYear;
                if (weeksCount <= 0) weeksCount = 52;

                var primaryBottleneck = result.MachineLoads
                    .OrderByDescending(m => m.UtilizationPercent)
                    .ThenByDescending(m => m.RequiredHours)
                    .FirstOrDefault();

                string bottleneckWc = primaryBottleneck?.WorkCenter ?? "Primary Machine";
                decimal bottleneckAvailWeeklyHours = primaryBottleneck?.AvailableWithOvertimeHours ?? input.AvailableMachineHoursWithOt;
                result.PrimaryBottleneckWorkCenter = bottleneckWc;
                result.BottleneckMaxWeeklyHours = bottleneckAvailWeeklyHours;

                var devProfiles = new List<(DeviceDemandInput Input, string Code, string Name, long InputQty, bool IsYearly, long TargetWeekly, long TotalYearly, decimal UnitMachHours, string Color)>();
                for (int i = 0; i < validDevices.Count; i++)
                {
                    var d = validDevices[i];
                    string code = d.DeviceCode.Trim();
                    string name = !string.IsNullOrWhiteSpace(d.DeviceName) ? d.DeviceName : code;
                    long inputQty = d.DemandQuantity;
                    bool isYearly = string.Equals(d.DemandPeriod, "Yearly", StringComparison.OrdinalIgnoreCase);
                    long targetWeekly = isYearly ? (long)Math.Max(1, Math.Round((decimal)inputQty / weeksCount)) : inputQty;
                    long totalYearly = isYearly ? inputQty : (inputQty * weeksCount);

                    decimal unitMachHours = 0m;
                    if (primaryBottleneck != null && primaryBottleneck.DeviceHoursBreakdown.TryGetValue(code, out var totalDevHrs))
                    {
                        decimal devWeeklyUnits = isYearly ? ((decimal)inputQty / weeksCount) : inputQty;
                        if (devWeeklyUnits > 0m)
                            unitMachHours = totalDevHrs / devWeeklyUnits;
                    }

                    string color = palette[i % palette.Length];
                    devProfiles.Add((d, code, name, inputQty, isYearly, targetWeekly, totalYearly, unitMachHours, color));
                }

                var remainingYearly = devProfiles.ToDictionary(p => p.Code, p => p.TotalYearly);
                var totalProducedMap = devProfiles.ToDictionary(p => p.Code, p => 0L);
                var completionWeekMap = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);

                long cumulativeAll = 0L;

                for (int w = 1; w <= weeksCount; w++)
                {
                    var weekRow = new MultiDeviceWeeklyBreakdown
                    {
                        WeekNumber = w,
                        BottleneckWorkCenter = bottleneckWc
                    };

                    var activeDevs = devProfiles
                        .Where(p => !p.IsYearly || remainingYearly[p.Code] > 0)
                        .ToList();

                    if (activeDevs.Count == 0)
                    {

                        weekRow.Status = "Completed";
                        weekRow.CumulativeProducedUnits = cumulativeAll;
                        foreach (var p in devProfiles)
                        {
                            weekRow.DeviceItems.Add(new DeviceWeeklyProductionItem
                            {
                                DeviceCode = p.Code,
                                DeviceName = p.Name,
                                TargetDemandUnits = 0,
                                ProducedUnits = 0,
                                CompositionPercent = 0m,
                                MachineHoursUsed = 0m,
                                ColorHex = p.Color
                            });
                        }
                        result.WeeklyMultiDeviceBreakdowns.Add(weekRow);
                        continue;
                    }

                    var weekTargets = new Dictionary<string, long>();
                    decimal totalWeekRequiredHours = 0m;
                    foreach (var p in activeDevs)
                    {
                        long desired = p.IsYearly ? Math.Min(p.TargetWeekly, remainingYearly[p.Code]) : p.TargetWeekly;
                        weekTargets[p.Code] = desired;
                        totalWeekRequiredHours += (desired * p.UnitMachHours);
                    }

                    decimal capacityRatio = 1.0m;
                    if (bottleneckAvailWeeklyHours > 0m && totalWeekRequiredHours > bottleneckAvailWeeklyHours)
                    {
                        capacityRatio = bottleneckAvailWeeklyHours / totalWeekRequiredHours;
                    }

                    weekRow.BottleneckUtilizationPercent = bottleneckAvailWeeklyHours > 0m
                        ? Math.Round((totalWeekRequiredHours / bottleneckAvailWeeklyHours) * 100m, 1)
                        : 0m;

                    long weekTotalProduced = 0L;
                    long weekTotalTarget = 0L;

                    foreach (var p in devProfiles)
                    {
                        if (weekTargets.TryGetValue(p.Code, out long targetQty) && targetQty > 0)
                        {
                            long producible = (capacityRatio >= 1.0m)
                                ? targetQty
                                : (long)Math.Max(1, Math.Floor(targetQty * capacityRatio));

                            if (p.IsYearly)
                                producible = Math.Min(producible, remainingYearly[p.Code]);

                            remainingYearly[p.Code] = Math.Max(0L, remainingYearly[p.Code] - producible);
                            totalProducedMap[p.Code] += producible;

                            if (p.IsYearly && remainingYearly[p.Code] == 0 && !completionWeekMap.ContainsKey(p.Code))
                            {
                                completionWeekMap[p.Code] = w;
                            }

                            decimal devHoursUsed = Math.Round(producible * p.UnitMachHours, 2);

                            weekRow.DeviceItems.Add(new DeviceWeeklyProductionItem
                            {
                                DeviceCode = p.Code,
                                DeviceName = p.Name,
                                TargetDemandUnits = targetQty,
                                ProducedUnits = producible,
                                MachineHoursUsed = devHoursUsed,
                                ColorHex = p.Color
                            });

                            weekTotalProduced += producible;
                            weekTotalTarget += targetQty;
                        }
                        else
                        {
                            weekRow.DeviceItems.Add(new DeviceWeeklyProductionItem
                            {
                                DeviceCode = p.Code,
                                DeviceName = p.Name,
                                TargetDemandUnits = 0,
                                ProducedUnits = 0,
                                MachineHoursUsed = 0m,
                                ColorHex = p.Color
                            });
                        }
                    }

                    if (weekTotalProduced > 0)
                    {
                        foreach (var item in weekRow.DeviceItems)
                        {
                            item.CompositionPercent = Math.Round(((decimal)item.ProducedUnits / weekTotalProduced) * 100m, 1);
                        }
                    }

                    weekRow.TotalTargetDemand = weekTotalTarget;
                    weekRow.TotalProducedUnits = weekTotalProduced;
                    cumulativeAll += weekTotalProduced;
                    weekRow.CumulativeProducedUnits = cumulativeAll;

                    if (weekRow.TotalShortageUnits > 0)
                        weekRow.Status = "Bottleneck / Deficit";
                    else if (weekRow.BottleneckUtilizationPercent > 100m)
                        weekRow.Status = "Overtime Needed";
                    else if (weekTotalProduced == 0)
                        weekRow.Status = "Completed";
                    else
                        weekRow.Status = "Optimal";

                    result.WeeklyMultiDeviceBreakdowns.Add(weekRow);
                }

                long totalProducibleAll = totalProducedMap.Values.Sum();

                foreach (var p in devProfiles)
                {
                    long totalProducible = totalProducedMap[p.Code];
                    decimal sharePercent = totalProducibleAll > 0
                        ? Math.Round(((decimal)totalProducible / totalProducibleAll) * 100m, 1)
                        : 0m;

                    int? completionWeek = completionWeekMap.TryGetValue(p.Code, out var cw) ? cw : null;
                    if (p.IsYearly && completionWeek == null && totalProducible >= p.TotalYearly)
                        completionWeek = weeksCount;

                    result.DeviceCompositionSummaries.Add(new DeviceProductionCompositionSummary
                    {
                        DeviceCode = p.Code,
                        DeviceName = p.Name,
                        DemandPeriod = p.IsYearly ? "Yearly" : "Weekly",
                        InputDemand = p.InputQty,
                        TargetWeeklyDemand = p.TargetWeekly,
                        TotalYearlyDemand = p.TotalYearly,
                        TotalYearlyProducible = totalProducible,
                        WeeklyAverageProducible = Math.Round((decimal)totalProducible / weeksCount, 1),
                        ShareOfTotalMixPercent = sharePercent,
                        TargetCompletionWeek = completionWeek,
                        PrimaryBottleneckWorkCenter = bottleneckWc,
                        ColorHex = p.Color
                    });
                }
            }

            return result;
        }

        private sealed record LiveMachinePoolInfo(string WorkCellCode, string WorkCellName, int MachineCount, string SampleMachines);

        public async Task<LiveCapacityResult> GetLiveCapacityAnalysisAsync(LiveCapacityFilterInput filter)
        {
            using var connection = _connectionFactory.CreateConnection();
            var result = new LiveCapacityResult
            {
                Filter = filter,
                EvaluatedAt = DateTime.Now
            };

            var (activeEmployees, hcNote) = await GetLiveDirectLaborHeadcountAsync(connection, filter.Division);
            result.ActiveEmployeesAvailable = activeEmployees;
            result.HeadcountScopeNote = hcNote;

            var (rawDevices, dataMeta) = await LoadLiveProductionDevicesAsync(connection, filter);
            result.LastSyncDate = dataMeta.LastSyncDate;
            result.DataWindowStart = dataMeta.WindowStart;
            result.DataWindowEnd = dataMeta.WindowEnd;
            result.DataSourceNote = dataMeta.SourceNote;

            if (rawDevices.Count == 0)
            {
                result.AlertSeverity = "OPTIMAL";
                result.AlertTitle = "ℹ️ NO LIVE PRODUCTION RUN DETECTED";
                result.AlertMessage = dataMeta.LastSyncDate.HasValue
                    ? $"No active production records found for division '{filter.Division}' in the selected timeframe. Latest database sync: {dataMeta.LastSyncDate.Value:dd MMM yyyy HH:mm}."
                    : "There are currently no active production records matching the selected timeframe and division.";
                return result;
            }

            var (workCellPools, procNamePools) = await LoadLiveMachinePoolLookupAsync(connection, filter.Division);

            var deviceCodes = rawDevices.Select(d => ((string)d.DeviceCode).Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            List<dynamic> allSteps = new List<dynamic>();

            bool hasSq01Table = false;
            try
            {
                hasSq01Table = await connection.ExecuteScalarAsync<int>(
                    "SELECT COUNT(1) FROM sys.tables WHERE name = 'CI_SQ01' AND schema_id = SCHEMA_ID('dbo')") > 0;
            }
            catch { }

            if (hasSq01Table && deviceCodes.Count > 0)
            {
                bool hasWorkCenterCol = false;
                try
                {
                    hasWorkCenterCol = await connection.ExecuteScalarAsync<int>(
                        "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SQ01') AND name = 'WorkCenter'") > 0;
                }
                catch { }

                string wcExpr = hasWorkCenterCol
                    ? "COALESCE(NULLIF(LTRIM(RTRIM(sq.WorkCenter)), ''), NULLIF(LTRIM(RTRIM(sq.Description)), ''), 'Process ' + CAST(sq.Seq AS NVARCHAR(10)))"
                    : "COALESCE(NULLIF(LTRIM(RTRIM(sq.Description)), ''), 'Process ' + CAST(sq.Seq AS NVARCHAR(10)))";

                string sqSql = $@"
                    SELECT
                        LTRIM(RTRIM(sq.DeviceCode)) AS DeviceCode,
                        sq.Seq,
                        CAST(sq.Seq AS NVARCHAR(50)) AS ProcCode,
                        ISNULL(LTRIM(RTRIM(sq.Description)), 'Process ' + CAST(sq.Seq AS NVARCHAR(10))) AS Description,
                        {wcExpr} AS WorkCenter,
                        {wcExpr} AS MachineName,
                        'PROD' AS Area,
                        0 AS MachineCount,
                        '' AS AvailableMachines,
                        ISNULL(sq.MachineHour, 0) AS MachineHour,
                        ISNULL(sq.LaborHour, 0) AS LaborHour
                    FROM CI_SQ01 sq
                    WHERE LTRIM(RTRIM(sq.DeviceCode)) IN @DeviceCodes
                    ORDER BY sq.DeviceCode, sq.Seq ASC";

                try
                {

                    foreach (var chunk in deviceCodes.Chunk(1000))
                    {
                        var batchSteps = (await connection.QueryAsync<dynamic>(sqSql, new { DeviceCodes = chunk })).AsList();
                        allSteps.AddRange(batchSteps);
                    }
                }
                catch { }
            }

            var coveredDevices = allSteps.Select(s => ((string)s.DeviceCode).Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missingDevices = deviceCodes.Where(d => !coveredDevices.Contains(d)).ToList();

            if (missingDevices.Count > 0)
            {
                bool hasDeviceProcessTable = false;
                try
                {
                    hasDeviceProcessTable = await connection.ExecuteScalarAsync<int>(
                        "SELECT COUNT(1) FROM sys.tables WHERE name = 'CI_DeviceProcess' AND schema_id = SCHEMA_ID('dbo')") > 0;
                }
                catch { }

                if (hasDeviceProcessTable)
                {

                    const string deviceProcessSql = @"
                        WITH MachPool AS (
                            SELECT
                                mp.ProcCode,
                                COUNT(DISTINCT mp.MachCode) AS MachineCount,
                                MIN(mp.MachCode) AS SampleMachCode,
                                MIN(NULLIF(LTRIM(RTRIM(mp.WorkCellCode)), '')) AS WorkCellCode
                            FROM CI_MachinesProcess mp
                            GROUP BY mp.ProcCode
                        ),
                        CycleAgg AS (
                            SELECT
                                LTRIM(RTRIM(DeviceCode)) AS DeviceCode,
                                LTRIM(RTRIM(ProcCode)) AS ProcCode,
                                MIN(MachCode) AS SampleMachCode,
                                AVG(NULLIF(UPH, 0)) AS AvgUPH,
                                AVG(NULLIF(MachineTime, 0)) AS AvgMachineTime,
                                AVG(NULLIF(LaborTime, 0)) AS AvgLaborTime,
                                AVG(NULLIF(LMRatio, 0)) AS AvgLMRatio
                            FROM CI_IECycleTime_Header
                            GROUP BY LTRIM(RTRIM(DeviceCode)), LTRIM(RTRIM(ProcCode))
                        ),
                        WorkCellDim AS (
                            SELECT WorkCellCode, MIN(WorkCellName) AS WorkCellName
                            FROM CI_MachineWorkCell
                            GROUP BY WorkCellCode
                        )
                        SELECT
                            LTRIM(RTRIM(dp.DeviceCode)) AS DeviceCode,
                            dp.Seq,
                            dp.ProcCode,
                            ISNULL(pr.ProcName, dp.ProcCode) AS Description,
                            COALESCE(wc.WorkCellName, h.SampleMachCode, pool.SampleMachCode, dp.ProcCode) AS WorkCenter,
                            CASE
                                WHEN wc.WorkCellName IS NOT NULL THEN wc.WorkCellName
                                WHEN h.SampleMachCode IS NOT NULL THEN ISNULL(mh.MachName, h.SampleMachCode)
                                WHEN pool.SampleMachCode IS NOT NULL THEN ISNULL(mpool.MachName, pool.SampleMachCode)
                                ELSE ISNULL(pr.ProcName, dp.ProcCode)
                            END AS MachineName,
                            COALESCE(mh.Area, mpool.Area, pr.Area, 'PROD') AS Area,
                            ISNULL(pool.MachineCount, 1) AS MachineCount,
                            COALESCE(wc.WorkCellCode, h.SampleMachCode, pool.SampleMachCode, dp.ProcCode) AS AvailableMachines,
                            CASE
                                WHEN ISNULL(h.AvgUPH, 0) > 0 THEN (1.0 / h.AvgUPH)
                                WHEN ISNULL(h.AvgMachineTime, 0) > 0 THEN (CASE WHEN h.AvgMachineTime > 5 THEN h.AvgMachineTime / 3600.0 ELSE h.AvgMachineTime END)
                                WHEN ISNULL(dp.TAKTTime, 0) > 0 THEN (CASE WHEN dp.TAKTTime > 5 THEN dp.TAKTTime / 3600.0 ELSE dp.TAKTTime END)
                                ELSE 0.005
                            END AS MachineHour,
                            CASE
                                WHEN ISNULL(dp.LaborHour, 0) > 0 THEN dp.LaborHour
                                WHEN ISNULL(h.AvgLaborTime, 0) > 0 THEN (CASE WHEN h.AvgLaborTime > 5 THEN h.AvgLaborTime / 3600.0 ELSE h.AvgLaborTime END)
                                WHEN ISNULL(h.AvgUPH, 0) > 0 THEN (1.0 / h.AvgUPH) * ISNULL(h.AvgLMRatio, 1.0)
                                ELSE 0.005
                            END AS LaborHour
                        FROM CI_DeviceProcess dp
                        LEFT JOIN CI_Process pr ON dp.ProcCode = pr.ProcCode
                        LEFT JOIN CycleAgg h ON LTRIM(RTRIM(dp.DeviceCode)) = h.DeviceCode AND LTRIM(RTRIM(dp.ProcCode)) = h.ProcCode
                        LEFT JOIN MasterMachines mh ON h.SampleMachCode = mh.MachCode
                        LEFT JOIN MachPool pool ON dp.ProcCode = pool.ProcCode
                        LEFT JOIN MasterMachines mpool ON pool.SampleMachCode = mpool.MachCode
                        LEFT JOIN WorkCellDim wc ON COALESCE(NULLIF(LTRIM(RTRIM(pool.WorkCellCode)), ''), NULLIF(LTRIM(RTRIM(mh.WorkCellCode)), ''), NULLIF(LTRIM(RTRIM(mpool.WorkCellCode)), '')) = wc.WorkCellCode
                        WHERE LTRIM(RTRIM(dp.DeviceCode)) IN @MissingCodes
                        ORDER BY dp.DeviceCode, dp.Seq ASC";

                    try
                    {
                        foreach (var chunk in missingDevices.Chunk(1000))
                        {
                            var fallbackSteps = (await connection.QueryAsync<dynamic>(deviceProcessSql, new { MissingCodes = chunk })).AsList();
                            allSteps.AddRange(fallbackSteps);
                        }
                    }
                    catch { }
                }
            }

            var stepsByDevice = allSteps
                .GroupBy(s => ((string)s.DeviceCode).Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            var machineLoadsDict = new Dictionary<string, DeviceMachineLoadItem>(StringComparer.OrdinalIgnoreCase);
            var laborLoadsDict = new Dictionary<string, DeviceLaborLoadItem>(StringComparer.OrdinalIgnoreCase);

            decimal sumFpy = 0m;
            decimal sumOverallYield = 0m;
            int validYieldCount = 0;

            foreach (var raw in rawDevices)
            {
                string code = ((string)raw.DeviceCode).Trim();
                string devName = (string)(raw.DeviceName ?? code);
                string division = (string)(raw.Division ?? "PROD");
                decimal qtyIn = raw.TotalQtyIn != null ? Convert.ToDecimal(raw.TotalQtyIn) : 0m;
                decimal qtyOut = raw.TotalQtyOut != null ? Convert.ToDecimal(raw.TotalQtyOut) : 0m;
                decimal fpy = raw.FirstPassYield != null ? Convert.ToDecimal(raw.FirstPassYield) : 0m;
                decimal oay = raw.OverallYield != null ? Convert.ToDecimal(raw.OverallYield) : 0m;
                DateTime? latestDate = raw.LatestDate != null ? Convert.ToDateTime(raw.LatestDate) : null;
                int prodDays = raw.ProductionDays != null ? Convert.ToInt32(raw.ProductionDays) : 1;

                decimal actualUnits = string.Equals(filter.MetricSource, "QtyOut", StringComparison.OrdinalIgnoreCase) ? qtyOut : qtyIn;

                decimal weeklyRunRate = filter.Timeframe switch
                {
                    "Today" => actualUnits * filter.WorkingDays,
                    "Yesterday" => actualUnits * filter.WorkingDays,
                    "Last7Days" => actualUnits,
                    "Last30Days" => (actualUnits / 30m) * 7m,
                    _ => prodDays > 0 ? (actualUnits / prodDays) * filter.WorkingDays : actualUnits
                };

                result.TotalActualUnits += actualUnits;
                result.TotalWeeklyRunRateUnits += weeklyRunRate;

                if (fpy > 0)
                {
                    sumFpy += fpy;
                    sumOverallYield += oay > 0 ? oay : fpy;
                    validYieldCount++;
                }

                var devItem = new LiveDeviceProductionItem
                {
                    DeviceCode = code,
                    DeviceName = devName,
                    Division = division,
                    TotalQtyIn = qtyIn,
                    TotalQtyOut = qtyOut,
                    FirstPassYield = fpy,
                    OverallYield = oay,
                    LatestDate = latestDate,
                    ProductionDays = prodDays,
                    WeeklyRunRate = weeklyRunRate,
                    HasRouting = stepsByDevice.ContainsKey(code)
                };

                decimal devReqMach = 0m;
                decimal devReqLabor = 0m;

                if (stepsByDevice.TryGetValue(code, out var devSteps) && devSteps.Count > 0)
                {
                    devItem.StepCount = devSteps.Count;

                    foreach (var step in devSteps)
                    {
                        int seq = (int)step.Seq;
                        string desc = (string)(step.Description ?? ("Process " + seq));
                        string? rawWc = step.WorkCenter != null ? (string)step.WorkCenter : null;
                        string workCenter = ResolveWorkCenter(rawWc, desc);
                        string machName = step.MachineName != null && !string.IsNullOrWhiteSpace((string)step.MachineName)
                            ? (string)step.MachineName
                            : ResolveMachineName(workCenter, desc);
                        string machArea = step.Area != null && !string.IsNullOrWhiteSpace((string)step.Area)
                            ? (string)step.Area
                            : division;

                        int machCount = step.MachineCount != null ? Convert.ToInt32(step.MachineCount) : 0;
                        string availMachs = step.AvailableMachines != null ? (string)step.AvailableMachines : string.Empty;

                        if (machCount <= 0)
                        {
                            var resolvedPool = ResolveLiveMachinePool(workCenter, desc, workCellPools, procNamePools);
                            if (resolvedPool != null && resolvedPool.MachineCount > 0)
                            {
                                machCount = resolvedPool.MachineCount;
                                if (!string.IsNullOrWhiteSpace(resolvedPool.WorkCellCode))
                                {
                                    workCenter = resolvedPool.WorkCellCode;
                                    machName = resolvedPool.WorkCellName;
                                }
                                availMachs = resolvedPool.SampleMachines;
                            }
                            else
                            {
                                machCount = 1;
                                availMachs = workCenter;
                            }
                        }

                        decimal machHour = step.MachineHour != null ? Convert.ToDecimal(step.MachineHour) : 0m;
                        decimal laborHour = step.LaborHour != null ? Convert.ToDecimal(step.LaborHour) : 0m;

                        decimal stepReqMachHrs = machHour * weeklyRunRate;
                        decimal stepReqLaborHrs = laborHour * weeklyRunRate;

                        devReqMach += stepReqMachHrs;
                        devReqLabor += stepReqLaborHrs;

                        if (machHour > 0m)
                        {
                            if (!machineLoadsDict.TryGetValue(workCenter, out var machItem))
                            {
                                machItem = new DeviceMachineLoadItem
                                {
                                    WorkCenter = workCenter,
                                    MachineName = machName,
                                    AvailableNormalHours = filter.AvailableMachineHoursNormal * machCount,
                                    AvailableWithOvertimeHours = filter.AvailableMachineHoursWithOt * machCount,
                                    Area = machArea,
                                    ActiveMachinesCount = machCount,
                                    AvailableMachines = availMachs
                                };
                                machineLoadsDict[workCenter] = machItem;
                            }
                            else if (machCount > machItem.ActiveMachinesCount)
                            {
                                machItem.ActiveMachinesCount = machCount;
                                machItem.AvailableMachines = availMachs;
                                machItem.AvailableNormalHours = filter.AvailableMachineHoursNormal * machCount;
                                machItem.AvailableWithOvertimeHours = filter.AvailableMachineHoursWithOt * machCount;
                            }

                            machItem.RequiredHours += stepReqMachHrs;
                            if (!machItem.ContributingDevices.Contains(code))
                                machItem.ContributingDevices.Add(code);

                            if (!machItem.DeviceHoursBreakdown.ContainsKey(code))
                                machItem.DeviceHoursBreakdown[code] = 0m;
                            machItem.DeviceHoursBreakdown[code] += stepReqMachHrs;
                        }

                        if (laborHour > 0m)
                        {
                            string laborKey = workCenter;
                            if (!laborLoadsDict.TryGetValue(laborKey, out var laborItem))
                            {
                                laborItem = new DeviceLaborLoadItem
                                {
                                    WorkCenter = workCenter,
                                    ProcessName = desc
                                };
                                laborLoadsDict[laborKey] = laborItem;
                            }

                            laborItem.TotalLaborHours += stepReqLaborHrs;
                            if (!laborItem.ContributingDevices.Contains(code))
                                laborItem.ContributingDevices.Add(code);
                        }
                    }
                }

                devItem.RequiredMachineHours = devReqMach;
                devItem.RequiredLaborHours = devReqLabor;
                result.ActiveDevices.Add(devItem);
            }

            result.TotalActiveDevices = result.ActiveDevices.Count;
            result.AverageFirstPassYield = validYieldCount > 0 ? sumFpy / validYieldCount : 0m;
            result.AverageOverallYield = validYieldCount > 0 ? sumOverallYield / validYieldCount : 0m;

            result.MachineLoads = machineLoadsDict.Values
                .OrderByDescending(m => m.UtilizationPercent)
                .ThenByDescending(m => m.RequiredHours)
                .ToList();

            result.BottleneckMachines = result.MachineLoads.Where(m => m.IsBottleneck).ToList();
            result.TotalMachineWorkCenters = result.MachineLoads.Count;
            result.TotalRequiredMachineHours = result.MachineLoads.Sum(m => m.RequiredHours);
            result.TotalAvailableMachineHours = result.MachineLoads.Sum(m => m.AvailableWithOvertimeHours);

            decimal totalLabor = laborLoadsDict.Values.Sum(l => l.TotalLaborHours);
            result.TotalRequiredLaborHours = totalLabor;

            decimal availLabor0Ot = filter.AvailableHoursPerPersonZeroOt > 0 ? filter.AvailableHoursPerPersonZeroOt : 36.25m;

            decimal totalExactHc = availLabor0Ot > 0 ? (totalLabor / availLabor0Ot) : 0m;
            result.TotalExactHeadcount = Math.Round(totalExactHc, 2);
            result.TotalBaseHeadcount = (int)Math.Floor(totalExactHc);
            result.TotalOvertimeEquivalent = Math.Round(totalExactHc - result.TotalBaseHeadcount, 2);
            result.TotalOvertimeHours = Math.Round(result.TotalOvertimeEquivalent * availLabor0Ot, 1);
            result.AverageOvertimeRatePercent = result.TotalBaseHeadcount > 0
                ? Math.Round((result.TotalOvertimeEquivalent / result.TotalBaseHeadcount) * 100m, 1)
                : 0m;

            result.RequiredHeadcountZeroOt = (int)Math.Ceiling(totalExactHc);
            result.RequiredHeadcountWithOt = result.TotalBaseHeadcount;

            foreach (var l in laborLoadsDict.Values)
            {
                decimal exactHc = availLabor0Ot > 0 ? (l.TotalLaborHours / availLabor0Ot) : 0m;
                l.ExactHeadcount = Math.Round(exactHc, 2);
                l.BaseHeadcount = (int)Math.Floor(exactHc);
                l.OvertimeEquivalent = Math.Round(exactHc - l.BaseHeadcount, 2);
                l.OvertimeHoursNeeded = Math.Round(l.OvertimeEquivalent * availLabor0Ot, 1);
                l.OvertimeRatePercent = l.BaseHeadcount > 0
                    ? Math.Round((l.OvertimeEquivalent / l.BaseHeadcount) * 100m, 1)
                    : (l.OvertimeEquivalent > 0 ? 100m : 0m);

                l.HeadcountZeroOt = (int)Math.Ceiling(exactHc);
                l.HeadcountWithOt = l.BaseHeadcount;
                l.PercentOfTotalLabor = totalLabor > 0 ? (l.TotalLaborHours / totalLabor) * 100m : 0m;
            }

            result.LaborLoads = laborLoadsDict.Values
                .OrderByDescending(l => l.TotalLaborHours)
                .ToList();

            BuildLiveCapacityAlert(result, filter);

            return result;
        }

        private static async Task<(int Count, string ScopeNote)> GetLiveDirectLaborHeadcountAsync(IDbConnection connection, string division)
        {
            string divUpper = (division ?? "All").Trim().ToUpperInvariant();
            string deptFilter = divUpper switch
            {
                "AIS" => "AND LTRIM(RTRIM(ISNULL(DEPARTMENT_CODE, ''))) = 'AIS'",
                "MLS" => "AND LTRIM(RTRIM(ISNULL(DEPARTMENT_CODE, ''))) IN ('MLS', 'LSM')",
                "OPTIC" => "AND LTRIM(RTRIM(ISNULL(DEPARTMENT_CODE, ''))) IN ('VISION', 'OPTIC')",
                _ => ""
            };

            try
            {
                string dlSql = $@"
                    SELECT COUNT(1)
                    FROM CI_Employee
                    WHERE LTRIM(RTRIM(ISNULL(WORKGROUP, ''))) LIKE 'PROD%'
                    {deptFilter}";

                int dlCount = await connection.ExecuteScalarAsync<int>(dlSql);
                if (dlCount > 0)
                {
                    string note = divUpper == "ALL"
                        ? "Direct Labor Production Shifts (All Plant)"
                        : $"Direct Labor Production Shifts ({divUpper})";
                    return (dlCount, note);
                }
            }
            catch { }

            try
            {
                int totalEmp = await connection.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM CI_Employee");
                if (totalEmp > 0)
                {
                    return (totalEmp, "All Active Employees (CI_Employee)");
                }
            }
            catch { }

            return (145, "Default Plant Headcount Fallback");
        }

        private static async Task<(List<dynamic> Devices, (DateTime? LastSyncDate, DateTime? WindowStart, DateTime? WindowEnd, string SourceNote) Meta)>
            LoadLiveProductionDevicesAsync(IDbConnection connection, LiveCapacityFilterInput filter)
        {
            var divParam = new DynamicParameters();
            bool hasDivFilter = !string.Equals(filter.Division, "All", StringComparison.OrdinalIgnoreCase);
            string pqDivClause = string.Empty;
            string yieldDivClause = string.Empty;
            if (hasDivFilter)
            {
                pqDivClause = "AND pq.Division = @Division";
                yieldDivClause = "AND y.Division = @Division";
                divParam.Add("@Division", filter.Division);
            }

            DateTime? latestPqDate = null;
            DateTime? lastPqSync = null;
            try
            {
                string metaSql = $@"
                    SELECT
                        MAX(pq.ProdDate) AS MaxProdDate,
                        MAX(pq.LastSyncDate) AS MaxSyncDate
                    FROM ProcessQuantity pq
                    WHERE pq.DeviceCode IS NOT NULL
                      AND LTRIM(RTRIM(pq.DeviceCode)) <> ''
                      AND pq.ProdDate >= '2020-01-01'
                      AND pq.ProdDate <= CAST(GETDATE() AS DATE)
                      {pqDivClause}";

                var metaRow = await connection.QueryFirstOrDefaultAsync<dynamic>(metaSql, divParam);
                if (metaRow != null)
                {
                    if (metaRow.MaxProdDate != null) latestPqDate = Convert.ToDateTime(metaRow.MaxProdDate).Date;
                    if (metaRow.MaxSyncDate != null) lastPqSync = Convert.ToDateTime(metaRow.MaxSyncDate);
                }
            }
            catch { }

            static (DateTime Start, DateTime End) ResolveWindow(string timeframe, DateTime anchorDate) => timeframe switch
            {
                "Today" => (anchorDate.Date, anchorDate.Date),
                "Yesterday" => (anchorDate.Date.AddDays(-1), anchorDate.Date.AddDays(-1)),
                "Last7Days" => (anchorDate.Date.AddDays(-6), anchorDate.Date),
                "Last30Days" => (anchorDate.Date.AddDays(-29), anchorDate.Date),
                _ => (new DateTime(2020, 1, 1), anchorDate.Date)
            };

            async Task<List<dynamic>> QueryProcessQuantityWindowAsync(DateTime start, DateTime end)
            {
                var p = new DynamicParameters();
                p.Add("@WinStart", start.Date);
                p.Add("@WinEnd", end.Date);
                if (hasDivFilter) p.Add("@Division", filter.Division);

                string pqSql = $@"
                    WITH DailyProcTotals AS (
                        SELECT
                            LTRIM(RTRIM(pq.DeviceCode)) AS DeviceCode,
                            ISNULL(pq.Division, 'PROD') AS Division,
                            pq.ProdDate,
                            ISNULL(LTRIM(RTRIM(pq.ProcCode)), '') AS ProcCode,
                            SUM(ISNULL(pq.QuantityIn, 0)) AS ProcQtyIn,
                            SUM(ISNULL(pq.QuantityOut, 0)) AS ProcQtyOut
                        FROM ProcessQuantity pq
                        WHERE pq.DeviceCode IS NOT NULL
                          AND LTRIM(RTRIM(pq.DeviceCode)) <> ''
                          AND pq.ProdDate >= @WinStart
                          AND pq.ProdDate <= @WinEnd
                          {pqDivClause}
                        GROUP BY LTRIM(RTRIM(pq.DeviceCode)), ISNULL(pq.Division, 'PROD'), pq.ProdDate, ISNULL(LTRIM(RTRIM(pq.ProcCode)), '')
                    ),
                    DailyDeviceTotals AS (
                        SELECT
                            DeviceCode,
                            Division,
                            ProdDate,
                            MAX(ProcQtyIn) AS DailyQtyIn,
                            MAX(ProcQtyOut) AS DailyQtyOut
                        FROM DailyProcTotals
                        GROUP BY DeviceCode, Division, ProdDate
                    )
                    SELECT
                        d.DeviceCode,
                        ISNULL(p.DeviceName, d.DeviceCode) AS DeviceName,
                        d.Division,
                        CAST(SUM(d.DailyQtyIn) AS FLOAT) AS TotalQtyIn,
                        CAST(SUM(d.DailyQtyOut) AS FLOAT) AS TotalQtyOut,
                        CAST(COALESCE(AVG(NULLIF(y.FirstPassYield, 0)), 98.5) AS FLOAT) AS FirstPassYield,
                        CAST(COALESCE(AVG(NULLIF(y.OverallYield, 0)), 98.8) AS FLOAT) AS OverallYield,
                        MAX(d.ProdDate) AS LatestDate,
                        COUNT(DISTINCT d.ProdDate) AS ProductionDays
                    FROM DailyDeviceTotals d
                    LEFT JOIN CI_Product p ON d.DeviceCode = p.DeviceCode
                    LEFT JOIN CI_Yield y ON d.DeviceCode = y.DeviceCode AND d.ProdDate = y.[Date] AND y.Division = d.Division
                    GROUP BY d.DeviceCode, p.DeviceName, d.Division
                    HAVING SUM(d.DailyQtyIn) > 0 OR SUM(d.DailyQtyOut) > 0
                    ORDER BY SUM(d.DailyQtyIn) DESC";

                try
                {
                    return (await connection.QueryAsync<dynamic>(pqSql, p)).AsList();
                }
                catch
                {
                    return new List<dynamic>();
                }
            }

            var (winStart, winEnd) = ResolveWindow(filter.Timeframe, DateTime.Today);
            var devices = await QueryProcessQuantityWindowAsync(winStart, winEnd);
            if (devices.Count > 0)
            {
                string note = $"ProcessQuantity ({winStart:dd MMM} – {winEnd:dd MMM yyyy})";
                return (devices, (lastPqSync, winStart, winEnd, note));
            }

            if (latestPqDate.HasValue && latestPqDate.Value < DateTime.Today)
            {
                var (ancStart, ancEnd) = ResolveWindow(filter.Timeframe, latestPqDate.Value);
                devices = await QueryProcessQuantityWindowAsync(ancStart, ancEnd);
                if (devices.Count > 0)
                {
                    string note = $"ProcessQuantity (Anchored to latest sync: {ancStart:dd MMM} – {ancEnd:dd MMM yyyy})";
                    return (devices, (lastPqSync, ancStart, ancEnd, note));
                }
            }

            DateTime? latestYieldDate = null;
            DateTime? lastYieldSync = null;
            try
            {
                string yMetaSql = $@"
                    SELECT MAX(y.[Date]) AS MaxDt, MAX(y.LastSyncDate) AS MaxSync
                    FROM CI_Yield y
                    WHERE y.[Date] >= '2020-01-01' AND y.[Date] <= CAST(GETDATE() AS DATE) {yieldDivClause}";
                var yMeta = await connection.QueryFirstOrDefaultAsync<dynamic>(yMetaSql, divParam);
                if (yMeta != null)
                {
                    if (yMeta.MaxDt != null) latestYieldDate = Convert.ToDateTime(yMeta.MaxDt).Date;
                    if (yMeta.MaxSync != null) lastYieldSync = Convert.ToDateTime(yMeta.MaxSync);
                }
            }
            catch { }

            DateTime yieldAnchor = latestYieldDate.HasValue && latestYieldDate.Value < DateTime.Today ? latestYieldDate.Value : DateTime.Today;
            var (yStart, yEnd) = ResolveWindow(filter.Timeframe, yieldAnchor);
            var yp = new DynamicParameters();
            yp.Add("@WinStart", yStart.Date);
            yp.Add("@WinEnd", yEnd.Date);
            if (hasDivFilter) yp.Add("@Division", filter.Division);

            string yieldSql = $@"
                SELECT
                    LTRIM(RTRIM(y.DeviceCode)) AS DeviceCode,
                    ISNULL(p.DeviceName, y.DeviceCode) AS DeviceName,
                    ISNULL(y.Division, 'PROD') AS Division,
                    CAST(SUM(ISNULL(y.TotalQtyIn, 0)) AS FLOAT) AS TotalQtyIn,
                    CAST(SUM(ISNULL(y.TotalQtyOut, 0)) AS FLOAT) AS TotalQtyOut,
                    CAST(AVG(ISNULL(y.FirstPassYield, 0)) AS FLOAT) AS FirstPassYield,
                    CAST(AVG(ISNULL(y.OverallYield, 0)) AS FLOAT) AS OverallYield,
                    MAX(y.[Date]) AS LatestDate,
                    COUNT(DISTINCT y.[Date]) AS ProductionDays
                FROM CI_Yield y
                LEFT JOIN CI_Product p ON y.DeviceCode = p.DeviceCode
                WHERE y.[Date] >= @WinStart AND y.[Date] <= @WinEnd {yieldDivClause}
                GROUP BY LTRIM(RTRIM(y.DeviceCode)), p.DeviceName, y.Division
                HAVING SUM(ISNULL(y.TotalQtyIn, 0)) > 0 OR SUM(ISNULL(y.TotalQtyOut, 0)) > 0
                ORDER BY SUM(ISNULL(y.TotalQtyIn, 0)) DESC";

            try
            {
                devices = (await connection.QueryAsync<dynamic>(yieldSql, yp)).AsList();
                if (devices.Count > 0)
                {
                    string note = $"CI_Yield Fallback ({yStart:dd MMM} – {yEnd:dd MMM yyyy})";
                    return (devices, (lastYieldSync ?? lastPqSync, yStart, yEnd, note));
                }
            }
            catch { }

            return (new List<dynamic>(), (lastPqSync ?? lastYieldSync, winStart, winEnd, "No active data"));
        }

        private static async Task<(Dictionary<string, LiveMachinePoolInfo> ByWorkCell, Dictionary<string, LiveMachinePoolInfo> ByProcName)>
            LoadLiveMachinePoolLookupAsync(IDbConnection connection, string division)
        {
            var byWorkCell = new Dictionary<string, LiveMachinePoolInfo>(StringComparer.OrdinalIgnoreCase);
            var byProcName = new Dictionary<string, LiveMachinePoolInfo>(StringComparer.OrdinalIgnoreCase);

            bool hasDiv = !string.Equals(division, "All", StringComparison.OrdinalIgnoreCase);
            var p = new DynamicParameters();
            string divWhere = string.Empty;
            if (hasDiv)
            {
                divWhere = "WHERE mp.Division = @Division";
                p.Add("@Division", division);
            }

            try
            {
                string wcPoolSql = $@"
                    SELECT
                        LTRIM(RTRIM(mp.WorkCellCode)) AS WorkCellCode,
                        COALESCE(MIN(wc.WorkCellName), LTRIM(RTRIM(mp.WorkCellCode))) AS WorkCellName,
                        COUNT(DISTINCT mp.MachCode) AS MachineCount,
                        MIN(mp.MachCode) AS SampleMach
                    FROM CI_MachinesProcess mp
                    LEFT JOIN CI_MachineWorkCell wc ON mp.WorkCellCode = wc.WorkCellCode
                    {divWhere}
                    {(hasDiv ? "AND" : "WHERE")} ISNULL(LTRIM(RTRIM(mp.WorkCellCode)), '') <> ''
                    GROUP BY LTRIM(RTRIM(mp.WorkCellCode))";

                var wcRows = await connection.QueryAsync<dynamic>(wcPoolSql, p);
                foreach (var r in wcRows)
                {
                    string code = ((string)r.WorkCellCode).Trim();
                    string name = ((string)(r.WorkCellName ?? code)).Trim();
                    int cnt = Convert.ToInt32(r.MachineCount);
                    string sample = $"{(string)(r.SampleMach ?? code)} ({cnt} units)";
                    var info = new LiveMachinePoolInfo(code, name, cnt, sample);
                    byWorkCell[code] = info;
                    if (!byWorkCell.ContainsKey(name))
                        byWorkCell[name] = info;
                }
            }
            catch { }

            try
            {
                string procPoolSql = $@"
                    SELECT
                        UPPER(LTRIM(RTRIM(pr.ProcName))) AS ProcName,
                        COALESCE(MIN(NULLIF(LTRIM(RTRIM(mp.WorkCellCode)), '')), MIN(mp.ProcCode)) AS WorkCellCode,
                        COALESCE(MIN(wc.WorkCellName), MIN(pr.ProcName)) AS WorkCellName,
                        COUNT(DISTINCT mp.MachCode) AS MachineCount,
                        MIN(mp.MachCode) AS SampleMach
                    FROM CI_MachinesProcess mp
                    INNER JOIN CI_Process pr ON mp.ProcCode = pr.ProcCode
                    LEFT JOIN CI_MachineWorkCell wc ON mp.WorkCellCode = wc.WorkCellCode
                    {divWhere}
                    {(hasDiv ? "AND" : "WHERE")} ISNULL(LTRIM(RTRIM(pr.ProcName)), '') <> ''
                    GROUP BY UPPER(LTRIM(RTRIM(pr.ProcName)))";

                var procRows = await connection.QueryAsync<dynamic>(procPoolSql, p);
                foreach (var r in procRows)
                {
                    string pName = ((string)r.ProcName).Trim();
                    string wcCode = ((string)(r.WorkCellCode ?? pName)).Trim();
                    string wcName = ((string)(r.WorkCellName ?? pName)).Trim();
                    int cnt = Convert.ToInt32(r.MachineCount);
                    string sample = $"{(string)(r.SampleMach ?? wcCode)} ({cnt} units)";
                    if (!byProcName.ContainsKey(pName) || cnt > byProcName[pName].MachineCount)
                    {
                        byProcName[pName] = new LiveMachinePoolInfo(wcCode, wcName, cnt, sample);
                    }
                }
            }
            catch { }

            return (byWorkCell, byProcName);
        }

        private static LiveMachinePoolInfo? ResolveLiveMachinePool(
            string workCenter,
            string description,
            Dictionary<string, LiveMachinePoolInfo> workCellPools,
            Dictionary<string, LiveMachinePoolInfo> procNamePools)
        {
            string descUpper = (description ?? string.Empty).Trim().ToUpperInvariant();
            if (!string.IsNullOrEmpty(descUpper) && procNamePools.TryGetValue(descUpper, out var exactProc))
                return exactProc;

            if (!string.IsNullOrEmpty(workCenter) && workCellPools.TryGetValue(workCenter, out var exactWc))
                return exactWc;

            string? targetWcCode = null;
            if (descUpper.Contains("WIRE BOND")) targetWcCode = "WB";
            else if (descUpper.Contains("DIE ATTACH") || descUpper.Contains("CHIP ATTACH") || descUpper.Contains("ASIC")) targetWcCode = "DA";
            else if (descUpper.Contains("WELD") || descUpper.Contains("SEAL") || descUpper.Contains("CAP ASS")) targetWcCode = "SL";
            else if (descUpper.Contains("SMT") || descUpper.Contains("REFLOW") || descUpper.Contains("SOLDER")) targetWcCode = "SMT";
            else if (descUpper.Contains("INSPECT") || descUpper.Contains("VISUAL")) targetWcCode = "IE_INSPECT";
            else if (descUpper.Contains("SMD") && descUpper.Contains("TEST")) targetWcCode = "T-SMD";
            else if (descUpper.Contains("TPMI")) targetWcCode = "T-TPMI";
            else if (descUpper.Contains("TPS")) targetWcCode = "T-TPS";
            else if (descUpper.Contains("TEST") || descUpper.Contains("BUBBLE") || descUpper.Contains("LEAK")) targetWcCode = "T-IRD";
            else if (descUpper.Contains("LITHO")) targetWcCode = "C238-LT";
            else if (descUpper.Contains("LED")) targetWcCode = "LED";

            if (targetWcCode != null && workCellPools.TryGetValue(targetWcCode, out var mappedWc))
                return mappedWc;

            return null;
        }

        private static void BuildLiveCapacityAlert(LiveCapacityResult result, LiveCapacityFilterInput filter)
        {
            var points = new List<string>();

            if (result.BottleneckCount > 0)
            {
                foreach (var b in result.BottleneckMachines.Take(3))
                {
                    decimal singleMachMaxHrs = b.AvailableWithOvertimeHours / Math.Max(1, b.ActiveMachinesCount);
                    int totalMachNeeded = singleMachMaxHrs > 0
                        ? (int)Math.Ceiling(b.RequiredHours / singleMachMaxHrs)
                        : b.ActiveMachinesCount + 1;
                    int additionalNeeded = Math.Max(1, totalMachNeeded - b.ActiveMachinesCount);

                    points.Add($"Machine Bottleneck: {b.MachineName} ({b.ActiveMachinesCount} unit pool) loaded at {b.UtilizationPercent:N1}% ({b.RequiredHours:N1}h required vs {b.AvailableWithOvertimeHours:N1}h max available). Recommend +{additionalNeeded} machine(s).");
                }
                if (result.BottleneckCount > 3)
                {
                    points.Add($"... plus {result.BottleneckCount - 3} other machine work centers operating beyond maximum threshold.");
                }
            }

            if (!result.IsLaborCapacityMet)
            {
                int deficit = Math.Abs(result.LaborSurplusOrDeficit);
                points.Add($"Direct Labor Shortage: Requires {result.RequiredHeadcountWithOt} base operators with {result.TotalOvertimeEquivalent:N1} operator overtime equivalent ({result.TotalOvertimeHours:N1} OT hrs), but only {result.ActiveEmployeesAvailable} direct labor operators are available. Deficit: -{deficit} operators.");
            }
            else if (result.RequiredHeadcountZeroOt > result.ActiveEmployeesAvailable)
            {
                points.Add($"Normal Hours Overtime Dependent: Requires {result.RequiredHeadcountZeroOt} operators under 0% OT vs {result.ActiveEmployeesAvailable} available. Continuous overtime scheduling is necessary.");
            }
            else if (result.TotalOvertimeEquivalent > 0)
            {
                points.Add($"Fractional Overtime Balance: Requires {result.RequiredHeadcountWithOt} base operators plus {result.TotalOvertimeEquivalent:N1} operator overtime equivalent ({result.TotalOvertimeHours:N1} OT hrs, avg {result.AverageOvertimeRatePercent:N1}% OT).");
            }

            result.AlertPoints = points;

            if (!result.IsMachineCapacityMet && !result.IsLaborCapacityMet)
            {
                result.AlertTitle = "🚨 CRITICAL DEFICIT: INSUFFICIENT LIVE MACHINE & LABOR CAPACITY";
                result.AlertMessage = $"Live production exceeds capacity limits! {result.BottleneckCount} machine work center(s) are overloaded and direct labor faces a deficit of -{Math.Abs(result.LaborSurplusOrDeficit)} operators.";
            }
            else if (!result.IsMachineCapacityMet)
            {
                result.AlertTitle = "⚠️ MACHINE CAPACITY DEFICIT: BOTTLENECKS DETECTED";
                result.AlertMessage = $"Live production run rates exceed machine capacity limits on {result.BottleneckCount} work center(s). Immediate equipment re-allocation or line balancing required.";
            }
            else if (!result.IsLaborCapacityMet)
            {
                result.AlertTitle = "⚠️ LABOR CAPACITY DEFICIT: OPERATOR SHORTAGE DETECTED";
                result.AlertMessage = $"Current active direct labor ({result.ActiveEmployeesAvailable} operators) cannot sustain live demand. An additional {Math.Abs(result.LaborSurplusOrDeficit)} operators are required.";
            }
            else if (result.MachineLoads.Any(m => m.NeedsOvertime) || result.RequiredHeadcountZeroOt > result.ActiveEmployeesAvailable)
            {
                int otCount = result.MachineLoads.Count(m => m.NeedsOvertime);
                result.AlertTitle = "⚡ CAPACITY AT RISK: OVERTIME SCHEDULE REQUIRED";
                result.AlertMessage = $"Normal operating capacity is exceeded. {otCount} machine work center(s) and {result.RequiredHeadcountWithOt} operators require active overtime scheduling ({filter.OvertimeLimitPercent}% OT) to meet demand.";
            }
            else
            {
                result.AlertTitle = "✅ LIVE CAPACITY SUFFICIENT (ALL PARAMETERS MET)";
                result.AlertMessage = $"Machine matrix and direct labor capacity are fully sufficient to satisfy current live run rates ({result.TotalActiveDevices} active devices, {result.TotalWeeklyRunRateUnits:N0} pcs/wk).";
            }
        }

        private static string ResolveWorkCenter(string? rawWorkCenter, string description)
        {
            if (!string.IsNullOrWhiteSpace(rawWorkCenter))
                return rawWorkCenter.Trim();

            string d = (description ?? string.Empty).ToUpperInvariant();
            if (d.Contains("WIRE BOND")) return "P_WB";
            if (d.Contains("DIE ATTACH") || d.Contains("CHIP ATTACH") || d.Contains("ASIC")) return "P_ASMDA";
            if (d.Contains("PREWELD")) return "P_PWELD";
            if (d.Contains("WELD")) return "P_WELD";
            if (d.Contains("GLASS SAW") || d.Contains("SAWING GLASS")) return "Q_GLSAW";
            if (d.Contains("SAW")) return "R_WFSAW";
            if (d.Contains("LASER") || d.Contains("MARK")) return "T_MARK";
            if (d.Contains("PIN CUT") || d.Contains("CUT PIN")) return "Q_PIN";
            if (d.Contains("PRESSURE CHAMBER")) return "R_PCHAM";
            if (d.Contains("BUBBLE") || d.Contains("LEAK TEST")) return "R_BTEST";
            if (d.Contains("TRIM")) return "T_LTRIM";
            if (d.Contains("FINAL") && d.Contains("TEST")) return "T_FTEST";
            if (d.Contains("TEST")) return "Q_TEST";
            if (d.Contains("CVD")) return "PF_CVD";
            if (d.Contains("SANDBLAST")) return "PF_SBM";
            if (d.Contains("TIN")) return "PF_TINM";
            if (d.Contains("WASH") || d.Contains("CLEAN")) return "PF_PCWSH";
            if (d.Contains("MOUNT")) return "UV_MOUNT";
            if (d.Contains("GLAZE")) return "Q_GLAZE";
            if (d.Contains("INSPECT") || d.Contains("VISUAL") || d.Contains("QA")) return "P_QA";
            if (d.Contains("PACK")) return "Q_PACK";

            return "WC_" + (description?.Length > 15 ? description.Substring(0, 15).Trim() : description?.Trim() ?? "GEN");
        }

        private static string ResolveMachineName(string workCenter, string description)
        {
            string wc = (workCenter ?? string.Empty).ToUpperInvariant();
            if (wc.Contains("WB")) return "Wire Bonder (" + workCenter + ")";
            if (wc.Contains("ASMDA") || wc.Contains("ADA") || wc.Contains("DA")) return "Die Attach Machine (" + workCenter + ")";
            if (wc.Contains("PWELD")) return "Prewelding Station (" + workCenter + ")";
            if (wc.Contains("WELD")) return "Welding Machine (" + workCenter + ")";
            if (wc.Contains("GLSAW") || wc.Contains("WFSAW") || wc.Contains("SAW")) return "Precision Sawing System (" + workCenter + ")";
            if (wc.Contains("MARK")) return "Laser Marker (" + workCenter + ")";
            if (wc.Contains("PIN")) return "Pin Cutting / Polish Machine (" + workCenter + ")";
            if (wc.Contains("PCHAM")) return "Pressure Chamber (" + workCenter + ")";
            if (wc.Contains("BTEST")) return "Bubble / Leak Tester (" + workCenter + ")";
            if (wc.Contains("LTRIM")) return "Laser Trimming System (" + workCenter + ")";
            if (wc.Contains("FTEST") || wc.Contains("TEST")) return "Electrical Test Station (" + workCenter + ")";
            if (wc.Contains("CVD")) return "CVD Coating Chamber (" + workCenter + ")";
            if (wc.Contains("SBM")) return "Sandblasting Machine (" + workCenter + ")";
            if (wc.Contains("TIN")) return "Tinning Station (" + workCenter + ")";
            if (wc.Contains("WSH") || wc.Contains("WASH")) return "Ultrasonic Washing Unit (" + workCenter + ")";
            if (wc.Contains("MOUNT")) return "Mounting Station (" + workCenter + ")";

            return description + " (" + workCenter + ")";
        }

        private static async Task<List<dynamic>> LoadDeviceRoutingStepsAsync(IDbConnection connection, string targetDevice, string targetGroup)
        {

            var steps = (await connection.QueryAsync<dynamic>(BuildDeviceProcessQuery("dp.DeviceCode = @DeviceCode"),
                new { DeviceCode = targetDevice, FallbackGroup = targetGroup })).AsList();

            if (steps.Count == 0)
            {
                steps = (await connection.QueryAsync<dynamic>(BuildSq01Query("sq.DeviceCode = @DeviceCode"),
                    new { DeviceCode = targetDevice, FallbackGroup = targetGroup })).AsList();
            }

            if (steps.Count == 0 && !string.IsNullOrWhiteSpace(targetGroup))
            {
                const string groupDeviceSubquery = @"(SELECT TOP 1 p2.DeviceCode FROM CI_Product p2 JOIN CI_DeviceProcess dp2 ON p2.DeviceCode = dp2.DeviceCode WHERE p2.DeviceGroupCode = @DeviceGroupCode GROUP BY p2.DeviceCode ORDER BY COUNT(dp2.Seq) DESC, p2.DeviceCode)";
                steps = (await connection.QueryAsync<dynamic>(BuildDeviceProcessQuery($"dp.DeviceCode = {groupDeviceSubquery}"),
                    new { DeviceGroupCode = targetGroup, FallbackGroup = targetGroup })).AsList();

                if (steps.Count == 0)
                {
                    const string groupSq01Subquery = @"(SELECT TOP 1 p2.DeviceCode FROM CI_Product p2 JOIN CI_SQ01 sq2 ON p2.DeviceCode = sq2.DeviceCode WHERE p2.DeviceGroupCode = @DeviceGroupCode GROUP BY p2.DeviceCode ORDER BY COUNT(sq2.Seq) DESC, p2.DeviceCode)";
                    steps = (await connection.QueryAsync<dynamic>(BuildSq01Query($"sq.DeviceCode = {groupSq01Subquery}"),
                        new { DeviceGroupCode = targetGroup, FallbackGroup = targetGroup })).AsList();
                }
            }

            return steps;
        }

        private static string BuildDeviceProcessQuery(string whereClause) => $@"
            WITH MachPool AS (
                SELECT
                    mp.ProcCode,
                    COUNT(DISTINCT mp.MachCode) AS MachineCount,
                    MIN(mp.MachCode) AS SampleMachCode,
                    STRING_AGG(mp.MachCode, ', ') WITHIN GROUP (ORDER BY mp.MachCode) AS AvailableMachines
                FROM CI_MachinesProcess mp
                GROUP BY mp.ProcCode
            )
            SELECT
                dp.DeviceCode,
                ISNULL(p.DeviceName, dp.DeviceCode) AS DeviceName,
                ISNULL(p.DeviceGroupCode, @FallbackGroup) AS DeviceGroupCode,
                dp.Seq,
                dp.ProcCode,
                ISNULL(pr.ProcName, dp.ProcCode) AS ProcName,
                COALESCE(mh.Area, mpool.Area, pr.Area, 'PROD') AS ProcessArea,
                dp.LaborHour,
                CASE
                    WHEN ISNULL(h.UPH, 0) > 0 THEN (1.0 / h.UPH)
                    WHEN ISNULL(h.MachineTime, 0) > 0 THEN (CASE WHEN h.MachineTime > 5 THEN h.MachineTime / 3600.0 ELSE h.MachineTime END)
                    WHEN ISNULL(dp.TAKTTime, 0) > 0 THEN (CASE WHEN dp.TAKTTime > 5 THEN dp.TAKTTime / 3600.0 ELSE dp.TAKTTime END)
                    ELSE 0.005
                END AS MachineHour,
                COALESCE(h.MachCode, pool.SampleMachCode, dp.ProcCode) AS MachCode,
                CASE
                    WHEN h.MachCode IS NOT NULL THEN ISNULL(mh.MachName, h.MachCode)
                    WHEN pool.SampleMachCode IS NOT NULL THEN ISNULL(mpool.MachName, pool.SampleMachCode)
                    ELSE ISNULL(pr.ProcName, dp.ProcCode)
                END AS MachName,
                ISNULL(pool.MachineCount, 1) AS MachineCount,
                COALESCE(pool.AvailableMachines, h.MachCode, dp.ProcCode) AS AvailableMachines,
                ISNULL(h.UPH, 0) AS UPH
            FROM CI_DeviceProcess dp
            LEFT JOIN CI_Product p ON dp.DeviceCode = p.DeviceCode
            LEFT JOIN CI_Process pr ON dp.ProcCode = pr.ProcCode
            LEFT JOIN CI_IECycleTime_Header h ON dp.DeviceCode = h.DeviceCode AND dp.ProcCode = h.ProcCode
            LEFT JOIN MasterMachines mh ON h.MachCode = mh.MachCode
            LEFT JOIN MachPool pool ON dp.ProcCode = pool.ProcCode
            LEFT JOIN MasterMachines mpool ON pool.SampleMachCode = mpool.MachCode
            WHERE {whereClause}
            ORDER BY dp.Seq ASC";

        private static string BuildSq01Query(string whereClause) => $@"
            SELECT
                sq.DeviceCode,
                ISNULL(p.DeviceName, sq.DeviceCode) AS DeviceName,
                ISNULL(p.DeviceGroupCode, @FallbackGroup) AS DeviceGroupCode,
                sq.Seq,
                CAST(sq.Seq AS NVARCHAR(50)) AS ProcCode,
                ISNULL(sq.Description, 'Seq ' + CAST(sq.Seq AS NVARCHAR(10))) AS ProcName,
                'PROD' AS ProcessArea,
                ISNULL(sq.LaborHour, 0) AS LaborHour,
                ISNULL(sq.MachineHour, 0) AS MachineHour
            FROM CI_SQ01 sq
            LEFT JOIN CI_Product p ON sq.DeviceCode = p.DeviceCode
            WHERE {whereClause}
            ORDER BY sq.Seq ASC";
    }
}
