namespace LssTraining.Web.Models;

public class ShopfloorWipFilter
{
    public string Division { get; set; } = "All";
    public string? DeviceCode { get; set; }
    public string? SearchTerm { get; set; }
    public string StatusFilter { get; set; } = "All";
}

public class ShopfloorWipLotItem
{
    public string Division { get; set; } = string.Empty;
    public string DeviceCode { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public string PONumber { get; set; } = string.Empty;
    public string SerialPaperNo { get; set; } = string.Empty;
    public decimal WipQty { get; set; }
    public decimal InitialQty { get; set; }
    public string TransStatus { get; set; } = string.Empty;
    public string WipCategory { get; set; } = string.Empty;
    public string CurrentProcess { get; set; } = string.Empty;
    public string NextProcess { get; set; } = string.Empty;
    public string EffectiveProcess { get; set; } = string.Empty;
    public string EffectiveProcName { get; set; } = string.Empty;
    public int EffectiveProcSeq { get; set; }
    public string Area { get; set; } = "PROD";
    public DateTime? CurrentProcessDate { get; set; }
    public DateTime? StartDate { get; set; }
    public decimal AgingHours { get; set; }
    public string HoldRemark { get; set; } = string.Empty;
    public string HoldEng { get; set; } = string.Empty;
    public DateTime? HoldDate { get; set; }
    public DateTime? LastSyncDate { get; set; }
}

public class ShopfloorProcessStationDto
{
    public string ProcCode { get; set; } = string.Empty;
    public string ProcName { get; set; } = string.Empty;
    public int ProcSeq { get; set; }
    public string Area { get; set; } = "PROD";
    public string Division { get; set; } = string.Empty;
    public int MachineCount { get; set; } = 1;
    public int RunningMachinesCount { get; set; }
    public int IdleMachinesCount { get; set; }
    public int BuyoffMachinesCount { get; set; }
    public int DownMachinesCount { get; set; }
    public string MachineTypeIcon { get; set; } = "generic";

    public decimal QueueWipQty { get; set; }
    public int QueueLotCount { get; set; }

    public decimal InProcessWipQty { get; set; }
    public int InProcessLotCount { get; set; }

    public decimal HoldWipQty { get; set; }
    public int HoldLotCount { get; set; }

    public decimal TotalStationWipQty => QueueWipQty + InProcessWipQty + HoldWipQty;
    public int TotalStationLots => QueueLotCount + InProcessLotCount + HoldLotCount;
    public decimal AvgAgingHours { get; set; }
    public decimal MaxAgingHours { get; set; }
    public List<string> TopDevices { get; set; } = new();
    public List<ShopfloorWipLotItem> Lots { get; set; } = new();
}

public class StaleUnclosedPoItem
{
    public string Division { get; set; } = string.Empty;
    public string PONumber { get; set; } = string.Empty;
    public string DeviceCode { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public int LotCount { get; set; }
    public decimal TotalWipQty { get; set; }
    public string LastStatus { get; set; } = string.Empty;
    public string LastProcessCode { get; set; } = string.Empty;
    public string LastProcessName { get; set; } = string.Empty;
    public DateTime? LastActivityDate { get; set; }
    public DateTime? StartDate { get; set; }
    public int StaleDays { get; set; }
}

public class WipOverMaxAlertItem
{
    public DateTime AlertDate { get; set; }
    public int AlertHour { get; set; }
    public string Division { get; set; } = string.Empty;
    public string DeviceCode { get; set; } = string.Empty;
    public string ProcCode { get; set; } = string.Empty;
    public string ProcName { get; set; } = string.Empty;
    public string Area { get; set; } = string.Empty;
    public int WeekCode { get; set; }
    public decimal DemandPerWeek { get; set; }
    public decimal DemandPerDay { get; set; }
    public decimal WipMin { get; set; }
    public decimal WipMax { get; set; }
    public decimal ActualWipQty { get; set; }
    public decimal QueueWipQty { get; set; }
    public decimal InProcessWipQty { get; set; }
    public decimal HoldWipQty { get; set; }
    public decimal ExcessWipQty { get; set; }
    public decimal ExcessPercent { get; set; }
    public int LotCount { get; set; }
    public string AlertSeverity { get; set; } = "OVER_MAX";
    public DateTime RecordedAt { get; set; }
    public bool IsLatestSnapshot { get; set; }
}

public class ShopfloorWipDashboardResult
{
    public ShopfloorWipFilter Filter { get; set; } = new();
    public DateTime EvaluatedAt { get; set; } = DateTime.Now;
    public DateTime? LastSyncDate { get; set; }
    public bool IsPreviewMode { get; set; }

    public decimal TotalWipQty { get; set; }
    public int TotalLots { get; set; }

    public decimal InProcessQty { get; set; }
    public int InProcessLots { get; set; }

    public decimal QueueQty { get; set; }
    public int QueueLots { get; set; }

    public decimal HoldQty { get; set; }
    public int HoldLots { get; set; }

    public int ActiveStationsCount { get; set; }
    public int ActiveDevicesCount { get; set; }
    public int ActivePoCount { get; set; }
    public decimal AvgAgingHours { get; set; }
    public decimal MaxAgingHours { get; set; }

    public List<ShopfloorProcessStationDto> Stations { get; set; } = new();
    public List<ShopfloorWipLotItem> Lots { get; set; } = new();
    public List<string> AvailableDevices { get; set; } = new();
    public string MapPayloadJson { get; set; } = "{}";

    public int StalePoDefaultThresholdDays { get; set; } = 30;
    public int StalePoCount30Days { get; set; }
    public List<StaleUnclosedPoItem> StaleUnclosedPos { get; set; } = new();
    public string StalePosPayloadJson { get; set; } = "[]";

    public int ActiveWipOverMaxCount { get; set; }
    public List<WipOverMaxAlertItem> WipOverMaxAlerts { get; set; } = new();
    public string WipOverMaxPayloadJson { get; set; } = "[]";
}
