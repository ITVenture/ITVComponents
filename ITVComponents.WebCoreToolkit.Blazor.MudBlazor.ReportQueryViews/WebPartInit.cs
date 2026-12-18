using ITVComponents.WebCoreToolkit.AspExtensions;
using ITVComponents.WebCoreToolkit.AspExtensions.Impl;
using ITVComponents.WebCoreToolkit.AspExtensions.Options;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.ReportQueryViews.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.ReportQueryViews;

/// <summary>
/// WebPart of the report query views: makes the page known and registers the editor scripts
/// (<see cref="ReportQueryViewsServiceExtensions.AddReportQueryViews"/>)
/// </summary>
[WebPart]
public static class WebPartInit
{
    /// <summary>The module has no configuration</summary>
    [LoadWebPartConfig]
    public static object? LoadOptions(IConfiguration config, string path) => null;

    /// <summary>Registers routing and scripts</summary>
    [ServiceRegistrationMethod]
    public static void RegisterServices(IServiceCollection services,
        [WebPartConfig(Global.PartTypeLoadBehaviorOption)] AssemblyPartTypeLoadBehaviorOptions? partTypeLoadBehavior)
    {
        services.AddReportQueryViews(partTypeLoadBehavior);
    }
}
