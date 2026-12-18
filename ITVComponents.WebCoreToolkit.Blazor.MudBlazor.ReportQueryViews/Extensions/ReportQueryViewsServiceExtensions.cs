using ITVComponents.WebCoreToolkit.AspExtensions.Options;
using ITVComponents.WebCoreToolkit.Blazor.Extensions;
using Microsoft.Extensions.DependencyInjection;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.ReportQueryViews.Extensions;

/// <summary>
/// Registration of the report query views
/// </summary>
public static class ReportQueryViewsServiceExtensions
{
    /// <summary>
    /// Makes the page /Util/ReportQueries known to the router and registers the scripts of the query editor (Monaco). The
    /// services of the report queries come from <c>AddReportQueries()</c> of the host
    /// </summary>
    public static IServiceCollection AddReportQueryViews(this IServiceCollection services, AssemblyPartTypeLoadBehaviorOptions? partTypeLoadBehavior = null)
    {
        services.AddBlazorRoutingAssembly(typeof(ReportQueryViewsServiceExtensions).Assembly, partTypeLoadBehavior);

        // order matters (loader.js defines the AMD require editor.main.js needs); duplicates of other modules are ignored
        services.AddToolkitClientScript("_content/BlazorMonaco/jsInterop.js");
        services.AddToolkitClientScript("_content/BlazorMonaco/lib/monaco-editor/min/vs/loader.js");
        services.AddToolkitClientScript("_content/BlazorMonaco/lib/monaco-editor/min/vs/editor/editor.main.js");
        return services;
    }
}
