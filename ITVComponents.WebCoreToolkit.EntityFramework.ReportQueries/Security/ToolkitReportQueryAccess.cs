using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Abstractions;
using ITVComponents.WebCoreToolkit.Extensions;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Security
{
    /// <summary>
    /// <see cref="IReportQueryAccess"/> over the toolkit: the tenant from <see cref="IPermissionScope"/>, the tree from
    /// <see cref="ITenantHierarchy"/>, permissions and features through VerifyUserPermissions and VerifyActivatedFeatures
    /// </summary>
    internal sealed class ToolkitReportQueryAccess : IReportQueryAccess
    {
        private readonly IServiceProvider services;
        private readonly ILogger<ToolkitReportQueryAccess> logger;

        public ToolkitReportQueryAccess(IServiceProvider services, ILogger<ToolkitReportQueryAccess> logger)
        {
            this.services = services;
            this.logger = logger;
        }

        /// <inheritdoc />
        public int? CurrentTenantId
        {
            get
            {
                var tenantName = services.GetService<IPermissionScope>()?.PermissionPrefix;
                if (string.IsNullOrEmpty(tenantName))
                {
                    logger.LogDebug("No current tenant, no report query is available.");
                    return null;
                }

                var hierarchy = services.GetService<ITenantHierarchy>();
                if (hierarchy == null)
                {
                    logger.LogError("ITenantHierarchy is not registered (AddTenantHierarchy), report queries can not resolve the tenant {Tenant}.", tenantName);
                    return null;
                }

                var retVal = hierarchy.IdOf(tenantName);
                if (retVal == null)
                {
                    logger.LogWarning("The tenant {Tenant} is unknown to the tenant hierarchy, no report query is available.", tenantName);
                }

                return retVal;
            }
        }

        /// <inheritdoc />
        public IReadOnlyList<int> AncestorsOf(int tenantId)
        {
            return services.GetService<ITenantHierarchy>()?.AncestorsOf(tenantId) ?? Array.Empty<int>();
        }

        /// <inheritdoc />
        public bool HasPermission(string permission)
        {
            return services.VerifyUserPermissions(new[] { permission });
        }

        /// <inheritdoc />
        public bool HasFeature(string feature)
        {
            return services.VerifyActivatedFeatures(new[] { feature }, out _);
        }
    }
}
