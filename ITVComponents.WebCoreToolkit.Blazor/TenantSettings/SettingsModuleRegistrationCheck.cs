using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;

namespace ITVComponents.WebCoreToolkit.Blazor.TenantSettings
{
    /// <summary>
    /// Builds the <see cref="ISettingsModuleRegistry"/> at application start, so duplicate keys and disable entries
    /// matching nothing show up in the start log rather than with the first visitor of the page.
    /// </summary>
    internal sealed class SettingsModuleRegistrationCheck : IHostedService
    {
        private readonly IServiceProvider services;

        public SettingsModuleRegistrationCheck(IServiceProvider services)
        {
            this.services = services;
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            services.GetRequiredService<ISettingsModuleRegistry>();
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
