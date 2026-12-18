using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Abstractions;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Administration;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Options;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Extensions
{
    /// <summary>
    /// Registration of the report queries
    /// </summary>
    public static class ReportQueryServiceExtensions
    {
        /// <summary>
        /// Registers the catalog of the report queries. The host registers the store itself, with its provider and the matching
        /// migrations assembly, e.g. <c>services.AddDbContextFactory&lt;ReportQueryContext&gt;(o =&gt; o.UseSqlServer(cs, s =&gt; s.MigrationsAssembly("ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.SqlServer")))</c>.
        /// The tenant tree comes from ITenantHierarchy (AddTenantHierarchy)
        /// </summary>
        /// <param name="services">the services</param>
        /// <param name="configureSources">registers data sources of its own; without, the data sources of the diagnostics queries are used</param>
        public static IServiceCollection AddReportQueries(this IServiceCollection services, Action<ReportQuerySourceOptions>? configureSources = null)
        {
            services.TryAddScoped<IReportQueryAccess, ToolkitReportQueryAccess>();
            services.TryAddScoped<ReportQueryRunner>();
            services.TryAddScoped<IReportQueryCatalog, ReportQueryCatalog>();
            services.TryAddScoped<IReportQueryAdministration, ReportQueryAdministration>();
            var options = services.AddOptions<ReportQuerySourceOptions>();
            if (configureSources != null)
            {
                options.Configure(configureSources);
            }

            return services;
        }
    }
}
