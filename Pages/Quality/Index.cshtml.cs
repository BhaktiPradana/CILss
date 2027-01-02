using LssTraining.Web.Data;
using LssTraining.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace LssTraining.Web.Pages.Quality;

public class IndexModel(QualityRepository repository, ILogger<IndexModel> logger) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public QualityFilter Filter { get; set; } = new();

    public QualityDashboard Data { get; private set; } = new();

    public async Task OnGetAsync(CancellationToken ct)
    {
        try
        {
            Data = await repository.GetDashboardAsync(Filter, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to load quality dashboard");
            Data = new QualityDashboard { Filter = Filter, TableExists = true, ErrorMessage = ex.Message };
        }
    }
}
