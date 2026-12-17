using ITVComponents.WebCoreToolkit.Blazor.Extensions;
using Microsoft.Extensions.DependencyInjection;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.ReportViews.Extensions;

/// <summary>
/// Registration of the report views
/// </summary>
public static class ReportViewsServiceExtensions
{
    /// <summary>
    /// Registers the scripts the report designer needs on the host page: Monaco (BlazorMonaco) for the expression editors.
    /// The host emits them with its &lt;ITVentureReferences /&gt;. Without them expressions are edited as plain text
    /// </summary>
    public static IServiceCollection AddReportViews(this IServiceCollection services)
    {
        // order matters (loader.js defines the AMD require editor.main.js needs); duplicates of other modules are ignored
        services.AddToolkitClientScript("_content/BlazorMonaco/jsInterop.js");
        services.AddToolkitClientScript("_content/BlazorMonaco/lib/monaco-editor/min/vs/loader.js");
        services.AddToolkitClientScript("_content/BlazorMonaco/lib/monaco-editor/min/vs/editor/editor.main.js");
        return services;
    }
}
