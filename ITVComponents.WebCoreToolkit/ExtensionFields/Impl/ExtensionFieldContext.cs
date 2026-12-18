using System;
using ITVComponents.WebCoreToolkit.Extensions;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.Extensions.DependencyInjection;

namespace ITVComponents.WebCoreToolkit.ExtensionFields.Impl
{
    /// <summary>The current tenant and the permission check of the extension field services (a seam for tests).</summary>
    internal interface IExtensionFieldContext
    {
        /// <summary>The name of the current tenant, or null.</summary>
        string CurrentTenantName { get; }

        /// <summary>Does the current user have all the permissions?</summary>
        bool HasAll(string[] permissions);
    }

    internal sealed class ToolkitExtensionFieldContext : IExtensionFieldContext
    {
        private readonly IServiceProvider services;

        public ToolkitExtensionFieldContext(IServiceProvider services)
        {
            this.services = services;
        }

        public string CurrentTenantName => services.GetService<IPermissionScope>()?.PermissionPrefix;

        public bool HasAll(string[] permissions) => services.VerifyUserPermissions(permissions);
    }
}
