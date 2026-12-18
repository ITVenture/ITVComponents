using ITVComponents.WebCoreToolkit.Blazor.SharedComponents;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Administration;
using global::MudBlazor;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.ReportQueryViews.Components;

/// <summary>
/// Opens the editor of a stored query
/// </summary>
internal static class QueryDialogs
{
    /// <summary>
    /// Shows <see cref="ReportQueryDialog"/> for a query (id 0: new) and reports the outcome
    /// </summary>
    /// <returns>the id of the saved query; null when the dialog was cancelled</returns>
    public static async Task<int?> EditAsync(IDialogService dialogs, IReportQueryAdministration admin, ReportQueryEdit query, ISnackbar snackbar, Func<Task>? saved = null)
    {
        var parameters = new DialogParameters<ReportQueryDialog>
        {
            { d => d.Model, query },
            { d => d.DataSources, admin.GetDataSources() },
            { d => d.AcceptsAny, admin.AcceptsAnyDataSource },
            { d => d.Tenants, admin.GetTenants() }
        };
        var dialog = await dialogs.ShowAsync<ReportQueryDialog>(query.ReportQueryId == 0 ? "Create query" : $"Edit query {query.Name}", parameters,
            EditDialogDefaults.Edit);
        var result = await dialog.Result;
        if (result is { Canceled: false, Data: int id })
        {
            snackbar.Add(query.ReportQueryId == 0 ? "Query created." : "Query saved.", Severity.Success);
            if (saved != null)
            {
                await saved();
            }

            return id;
        }

        return null;
    }
}
