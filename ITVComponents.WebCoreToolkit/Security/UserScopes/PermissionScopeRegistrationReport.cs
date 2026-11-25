using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ITVComponents.WebCoreToolkit.Security.UserScopes
{
    /// <summary>
    /// Says at startup which <see cref="IPermissionScope"/> strategy the host runs with, and warns when more
    /// than one was registered.
    /// <para>
    /// <c>UseCookiePermissionScope</c> and <c>AddBlazorPermissionScope</c> both register the service. A host
    /// running MVC and Blazor side by side calls both easily - often from web parts, so the order is not
    /// visible in code - and the container simply serves the last one. Without this line, the only trace of
    /// which strategy is active is the behaviour, and a mismatch shows up somewhere far away (a tenant that
    /// follows the cookie instead of the tab, a default tenant from the "wrong" options class).
    /// </para>
    /// </summary>
    public sealed class PermissionScopeRegistrationReport : IHostedService
    {
        private readonly IServiceCollection services;
        private readonly ILogger<PermissionScopeRegistrationReport> logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="PermissionScopeRegistrationReport"/> class.
        /// </summary>
        /// <param name="services">the host's service collection, read once at startup</param>
        /// <param name="logger">where the report goes</param>
        public PermissionScopeRegistrationReport(IServiceCollection services, ILogger<PermissionScopeRegistrationReport> logger)
        {
            this.services = services;
            this.logger = logger;
        }

        /// <summary>
        /// Registers the report once, no matter how many strategy registrations call it.
        /// </summary>
        /// <param name="services">the host's service collection</param>
        /// <returns>the same collection for chaining</returns>
        public static IServiceCollection Register(IServiceCollection services)
        {
            if (services.Any(d => d.ServiceType == typeof(PermissionScopeRegistrationReport)))
            {
                return services;
            }

            services.AddSingleton(sp => new PermissionScopeRegistrationReport(services, sp.GetRequiredService<ILogger<PermissionScopeRegistrationReport>>()));
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, PermissionScopeRegistrationReportHost>());
            return services;
        }

        /// <inheritdoc/>
        public Task StartAsync(CancellationToken cancellationToken)
        {
            var registrations = services.Where(d => d.ServiceType == typeof(IPermissionScope)).ToArray();
            if (registrations.Length == 0)
            {
                logger.LogWarning("No IPermissionScope is registered. Permission checks run without a tenant.");
                return Task.CompletedTask;
            }

            var active = Describe(registrations[^1]);
            if (registrations.Length == 1)
            {
                logger.LogInformation("IPermissionScope strategy: {Strategy}.", active);
                return Task.CompletedTask;
            }

            logger.LogWarning(
                "IPermissionScope is registered {Count} times ({Registrations}); the container serves the LAST one, {Strategy}. Register a single strategy - in a host running MVC and Blazor side by side, AddBlazorPermissionScope serves both (see the MLM section on mixed hosts).",
                registrations.Length,
                string.Join(", ", registrations.Select(Describe)),
                active);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        private static string Describe(ServiceDescriptor descriptor)
            => descriptor.ImplementationType?.Name
               ?? descriptor.ImplementationInstance?.GetType().Name
               ?? (descriptor.ImplementationFactory != null ? "factory registration" : "unknown");

        /// <summary>
        /// The hosted-service registration. A type of its own, so <c>TryAddEnumerable</c> can tell it apart
        /// from every other hosted service and keep it single.
        /// </summary>
        private sealed class PermissionScopeRegistrationReportHost : IHostedService
        {
            private readonly PermissionScopeRegistrationReport report;

            public PermissionScopeRegistrationReportHost(PermissionScopeRegistrationReport report)
            {
                this.report = report;
            }

            public Task StartAsync(CancellationToken cancellationToken) => report.StartAsync(cancellationToken);

            public Task StopAsync(CancellationToken cancellationToken) => report.StopAsync(cancellationToken);
        }
    }
}
