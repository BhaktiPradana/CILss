using ClosedXML.Excel;
using LssTraining.Web.Data;
using LssTraining.Web.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace LssTraining.Web.Pages.SavingsTracker;

public class IndexModel : PageModel
{
    private readonly SavingsTrackerRepository _repository;

    public IndexModel(SavingsTrackerRepository repository)
    {
        _repository = repository;
    }

    [BindProperty(SupportsGet = true)]
    public SavingsTrackerFilter Filter { get; set; } = new();

    public SavingsTrackerDashboardResult Data { get; set; } = new();

    [TempData]
    public string? StatusMessage { get; set; }

    [TempData]
    public bool StatusIsError { get; set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Data = await _repository.GetDashboardAsync(Filter, ct);
        Filter.Year = Data.SelectedYear;
        Filter.ProductLine = Data.EffectiveProductLine;
    }

    public async Task<IActionResult> OnPostUploadExcelAsync(IFormFile? excelFile, CancellationToken ct)
    {
        if (excelFile == null || excelFile.Length == 0)
        {
            StatusIsError = true;
            StatusMessage = "Pilih file Excel (.xlsx) AMCI Project Savings Tracker terlebih dahulu.";
            return RedirectToPage(new { Filter.Year, Filter.Department });
        }

        if (!Path.GetExtension(excelFile.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            StatusIsError = true;
            StatusMessage = "Format file harus .xlsx (Master AMCI Project Savings Tracker).";
            return RedirectToPage(new { Filter.Year, Filter.Department });
        }

        using var stream = excelFile.OpenReadStream();
        var summary = await _repository.ImportFromExcelStreamAsync(stream, excelFile.FileName, ct);
        StatusIsError = !summary.Success;
        StatusMessage = summary.Message;

        return RedirectToPage(new { Year = summary.FiscalYear > 0 ? summary.FiscalYear : Filter.Year });
    }

    public async Task<IActionResult> OnGetExportExcelAsync(CancellationToken ct)
    {
        var data = await _repository.GetDashboardAsync(Filter, ct);

        using var wb = new XLWorkbook();

        // Sheet 1: Department Summary
        var wsDept = wb.Worksheets.Add("Department Summary");
        string yrLabel = data.SelectedYear == 0 ? "All Years" : $"FY{data.SelectedYear}";
        wsDept.Cell(1, 1).Value = $"AMCI Project Savings Summary by Department ({yrLabel})";
        wsDept.Cell(1, 1).Style.Font.Bold = true;
        wsDept.Cell(1, 1).Style.Font.FontSize = 14;
        wsDept.Cell(2, 1).Value = $"Report Month: {data.ReportMonth} | Source: {data.SourceFile} | Synced: {data.LastSyncDate:dd MMM yyyy HH:mm}";

        string[] deptHeaders = { "Department", "Projects", "WIP", "Completed", "Actual ($)", "Forecast ($)", "Total ($)", "Share (%)" };
        for (int c = 0; c < deptHeaders.Length; c++)
        {
            var cell = wsDept.Cell(4, c + 1);
            cell.Value = deptHeaders[c];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0f172a");
        }

        int r = 5;
        foreach (var d in data.DepartmentSummaries)
        {
            wsDept.Cell(r, 1).Value = d.Department;
            wsDept.Cell(r, 2).Value = d.ProjectCount;
            wsDept.Cell(r, 3).Value = d.ActiveProjects;
            wsDept.Cell(r, 4).Value = d.CompletedProjects;
            wsDept.Cell(r, 5).Value = d.ActualUsd;
            wsDept.Cell(r, 5).Style.NumberFormat.Format = "$#,##0.00";
            wsDept.Cell(r, 6).Value = d.ForecastUsd;
            wsDept.Cell(r, 6).Style.NumberFormat.Format = "$#,##0.00";
            wsDept.Cell(r, 7).Value = d.TotalUsd;
            wsDept.Cell(r, 7).Style.NumberFormat.Format = "$#,##0.00";
            wsDept.Cell(r, 8).Value = d.SharePercent / 100m;
            wsDept.Cell(r, 8).Style.NumberFormat.Format = "0.0%";
            r++;
        }
        wsDept.SheetView.FreezeRows(4);
        wsDept.Columns(1, deptHeaders.Length).AdjustToContents(1, 40);

        // Sheet 2: Project Detail
        var wsProj = wb.Worksheets.Add("Projects");
        string[] projHeaders =
        {
            "Project ID", "Project Name", "Department", "Product Line", "Business Unit",
            "Project Lead", "Project Status", "Saving Status", "Productivity Rule", "CI Bucket",
            "Sustain ETA", "SDAIS",
            "Initial Commitment Month", "Initial Savings ($/mo)", "Initial 12M Total ($)",
            "Actual Months", "Forecast Months", "Total Tracked Months",
            $"Actual ({yrLabel}) $", $"Forecast ({yrLabel}) $", $"Total ({yrLabel}) $",
            "Run-Rate (12M) $", "Total All-Time $"
        };

        for (int c = 0; c < projHeaders.Length; c++)
        {
            var cell = wsProj.Cell(1, c + 1);
            cell.Value = projHeaders[c];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1e40af");
        }

        int pr = 2;
        foreach (var p in data.Projects)
        {
            wsProj.Cell(pr, 1).Value = p.ProjectID;
            wsProj.Cell(pr, 2).Value = p.ProjectName;
            wsProj.Cell(pr, 3).Value = p.Department;
            wsProj.Cell(pr, 4).Value = p.ProductLine;
            wsProj.Cell(pr, 5).Value = p.BusinessUnit;
            wsProj.Cell(pr, 6).Value = p.ProjectLead;
            wsProj.Cell(pr, 7).Value = p.ProjectStatus;
            wsProj.Cell(pr, 8).Value = p.SavingStatus;
            wsProj.Cell(pr, 9).Value = p.ProductivityRule;
            wsProj.Cell(pr, 10).Value = p.SavingsType;
            wsProj.Cell(pr, 11).Value = p.SustainEta;
            wsProj.Cell(pr, 12).Value = p.SdaisStatus;
            wsProj.Cell(pr, 13).Value = p.InitialCommitmentLabel;
            wsProj.Cell(pr, 14).Value = p.InitialSavingsUsd;
            wsProj.Cell(pr, 14).Style.NumberFormat.Format = "$#,##0.00";
            wsProj.Cell(pr, 15).Value = p.InitialTotal12MUsd;
            wsProj.Cell(pr, 15).Style.NumberFormat.Format = "$#,##0.00";
            wsProj.Cell(pr, 16).Value = p.ActualMonthsCount;
            wsProj.Cell(pr, 17).Value = p.ForecastMonthsCount;
            wsProj.Cell(pr, 18).Value = p.TotalTrackedMonths;
            wsProj.Cell(pr, 19).Value = p.SelectedActualUsd;
            wsProj.Cell(pr, 19).Style.NumberFormat.Format = "$#,##0.00";
            wsProj.Cell(pr, 20).Value = p.SelectedForecastUsd;
            wsProj.Cell(pr, 20).Style.NumberFormat.Format = "$#,##0.00";
            wsProj.Cell(pr, 21).Value = p.SelectedTotalUsd;
            wsProj.Cell(pr, 21).Style.NumberFormat.Format = "$#,##0.00";
            wsProj.Cell(pr, 22).Value = p.RunRateSavingsUsd;
            wsProj.Cell(pr, 22).Style.NumberFormat.Format = "$#,##0.00";
            wsProj.Cell(pr, 23).Value = p.TotalSavingsUsd;
            wsProj.Cell(pr, 23).Style.NumberFormat.Format = "$#,##0.00";
            pr++;
        }
        wsProj.SheetView.FreezeRows(1);
        wsProj.Columns(1, projHeaders.Length).AdjustToContents(1, 45);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        string fileName = $"AMCI_Savings_Tracker_{yrLabel}_{DateTime.Now:yyyyMMdd_HHmm}.xlsx";
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
    }
}
