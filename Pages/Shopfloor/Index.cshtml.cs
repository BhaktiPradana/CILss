using ClosedXML.Excel;
using LssTraining.Web.Data;
using LssTraining.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace LssTraining.Web.Pages.Shopfloor;

public class IndexModel : PageModel
{
    private readonly ShopfloorWipRepository _repository;

    public IndexModel(ShopfloorWipRepository repository)
    {
        _repository = repository;
    }

    [BindProperty(SupportsGet = true)]
    public ShopfloorWipFilter Filter { get; set; } = new();

    public ShopfloorWipDashboardResult Result { get; set; } = new();

    public async Task OnGetAsync()
    {
        Result = await _repository.GetLiveWipDashboardAsync(Filter);
    }

    public async Task<IActionResult> OnGetExportExcelAsync()
    {
        var data = await _repository.GetLiveWipDashboardAsync(Filter);

        using var wb = new XLWorkbook();

        var wsStations = wb.Worksheets.Add("WIP by Station");
        wsStations.Cell(1, 1).Value = $"Shopfloor Live WIP Map Summary — Division: {Filter.Division}";
        wsStations.Cell(1, 1).Style.Font.Bold = true;
        wsStations.Cell(1, 1).Style.Font.FontSize = 14;
        wsStations.Cell(2, 1).Value = $"Evaluated: {data.EvaluatedAt:dd MMM yyyy HH:mm} | Last DB Sync: {(data.LastSyncDate?.ToString("dd MMM yyyy HH:mm") ?? "Preview Mode")}";

        string[] stHeaders = { "Seq", "Process Code", "Process Name", "Area", "Division", "Machines", "WIP Rack Queue (TROT)", "Queue Lots", "In-Process (TRIN)", "TRIN Lots", "Blocked (HOLD)", "HOLD Lots", "Total WIP Qty", "Avg Aging (Hrs)", "Max Aging (Hrs)" };
        for (int c = 0; c < stHeaders.Length; c++)
        {
            var cell = wsStations.Cell(4, c + 1);
            cell.Value = stHeaders[c];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0f172a");
        }

        int r = 5;
        foreach (var st in data.Stations)
        {
            wsStations.Cell(r, 1).Value = st.ProcSeq;
            wsStations.Cell(r, 2).Value = st.ProcCode;
            wsStations.Cell(r, 3).Value = st.ProcName;
            wsStations.Cell(r, 4).Value = st.Area;
            wsStations.Cell(r, 5).Value = st.Division;
            wsStations.Cell(r, 6).Value = st.MachineCount;
            wsStations.Cell(r, 7).Value = st.QueueWipQty;
            wsStations.Cell(r, 7).Style.NumberFormat.Format = "#,##0";
            wsStations.Cell(r, 8).Value = st.QueueLotCount;
            wsStations.Cell(r, 9).Value = st.InProcessWipQty;
            wsStations.Cell(r, 9).Style.NumberFormat.Format = "#,##0";
            wsStations.Cell(r, 10).Value = st.InProcessLotCount;
            wsStations.Cell(r, 11).Value = st.HoldWipQty;
            wsStations.Cell(r, 11).Style.NumberFormat.Format = "#,##0";
            wsStations.Cell(r, 12).Value = st.HoldLotCount;
            wsStations.Cell(r, 13).Value = st.TotalStationWipQty;
            wsStations.Cell(r, 13).Style.NumberFormat.Format = "#,##0";
            wsStations.Cell(r, 14).Value = st.AvgAgingHours;
            wsStations.Cell(r, 15).Value = st.MaxAgingHours;
            r++;
        }
        wsStations.SheetView.FreezeRows(4);
        wsStations.Columns(1, stHeaders.Length).AdjustToContents(1, 40);

        var wsLots = wb.Worksheets.Add("Live WIP Lots");
        string[] lotHeaders = { "Division", "PO Number", "Serial Paper No", "Device Code", "Device Name", "Status", "WIP Category", "WIP Qty", "Effective Process", "Process Name", "Current Process", "Next Process", "Last Move Time", "Aging (Hrs)", "Hold Remark", "Hold Eng" };
        for (int c = 0; c < lotHeaders.Length; c++)
        {
            var cell = wsLots.Cell(1, c + 1);
            cell.Value = lotHeaders[c];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0e7490");
        }

        int lr = 2;
        foreach (var l in data.Lots)
        {
            wsLots.Cell(lr, 1).Value = l.Division;
            wsLots.Cell(lr, 2).Value = l.PONumber;
            wsLots.Cell(lr, 3).Value = l.SerialPaperNo;
            wsLots.Cell(lr, 4).Value = l.DeviceCode;
            wsLots.Cell(lr, 5).Value = l.DeviceName;
            wsLots.Cell(lr, 6).Value = l.TransStatus;
            wsLots.Cell(lr, 7).Value = l.WipCategory;
            wsLots.Cell(lr, 8).Value = l.WipQty;
            wsLots.Cell(lr, 8).Style.NumberFormat.Format = "#,##0";
            wsLots.Cell(lr, 9).Value = l.EffectiveProcess;
            wsLots.Cell(lr, 10).Value = l.EffectiveProcName;
            wsLots.Cell(lr, 11).Value = l.CurrentProcess;
            wsLots.Cell(lr, 12).Value = l.NextProcess;
            if (l.CurrentProcessDate.HasValue)
            {
                wsLots.Cell(lr, 13).Value = l.CurrentProcessDate.Value;
                wsLots.Cell(lr, 13).Style.DateFormat.Format = "yyyy-MM-dd HH:mm";
            }
            wsLots.Cell(lr, 14).Value = l.AgingHours;
            wsLots.Cell(lr, 15).Value = l.HoldRemark;
            wsLots.Cell(lr, 16).Value = l.HoldEng;
            lr++;
        }
        wsLots.SheetView.FreezeRows(1);
        wsLots.Columns(1, lotHeaders.Length).AdjustToContents(1, 40);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        string fileName = $"Shopfloor_Live_WIP_{Filter.Division}_{DateTime.Now:yyyyMMdd_HHmm}.xlsx";
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
    }
}
