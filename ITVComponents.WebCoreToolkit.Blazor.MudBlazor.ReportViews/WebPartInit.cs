using ITVComponents.WebCoreToolkit.AspExtensions;
using ITVComponents.WebCoreToolkit.AspExtensions.Impl;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.ReportViews.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.ReportViews;

/// <summary>
/// WebPart of the report views: registers the scripts of the designer (<see cref="ReportViewsServiceExtensions.AddReportViews"/>)
/// </summary>
[WebPart]
public static class WebPartInit
{
    /// <summary>The module has no configuration</summary>
    [LoadWebPartConfig]
    public static object? LoadOptions(IConfiguration config, string path) => null;

    /// <summary>Registers the scripts</summary>
    [ServiceRegistrationMethod]
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddReportViews();
    }
}
