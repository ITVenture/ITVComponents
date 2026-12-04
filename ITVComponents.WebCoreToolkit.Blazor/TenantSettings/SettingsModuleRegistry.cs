using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ITVComponents.WebCoreToolkit.Blazor.TenantSettings
{
    /// <summary>
    /// Default <see cref="ISettingsModuleRegistry"/>. Built once (singleton); reports duplicate keys and disable
    /// entries that match nothing, so a typo in the configuration does not silently leave a section visible.
    /// </summary>
    internal sealed class SettingsModuleRegistry : ISettingsModuleRegistry
    {
        private readonly Dictionary<string, SettingsModuleDescriptor> enabled = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> registered = new(StringComparer.OrdinalIgnoreCase);

        public SettingsModuleRegistry(IEnumerable<SettingsModuleDescriptor> descriptors, IOptions<TenantSettingsOptions> options,
            ILogger<SettingsModuleRegistry> logger)
        {
            var settings = options.Value;
            IsActive = settings.Activate;

            var unique = new List<SettingsModuleDescriptor>();
            foreach (var descriptor in descriptors)
            {
                if (registered.Add(descriptor.Key))
                {
                    unique.Add(descriptor);
                    continue;
                }

                var first = unique.First(n => n.Key.Equals(descriptor.Key, StringComparison.OrdinalIgnoreCase));
                logger.LogError("Settings module key '{Key}' is registered twice ({FirstComponent} and {SecondComponent}); the second registration is ignored.",
                    descriptor.Key, first.ComponentType.FullName, descriptor.ComponentType.FullName);
            }

            var disabled = (settings.DisabledModules ?? new List<string>())
                .Select(n => n?.Trim() ?? string.Empty)
                .ToList();
            foreach (var entry in disabled.Where(n => n.Length == 0))
            {
                logger.LogWarning("An empty entry in TenantSettings:DisabledModules is ignored.");
            }

            var patterns = disabled.Where(n => n.Length != 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var pattern in patterns.Where(p => !unique.Any(d => Matches(p, d.Key))))
            {
                logger.LogWarning("TenantSettings:DisabledModules entry '{Entry}' matches no registered settings module; registered are: {Keys}.",
                    pattern, string.Join(", ", unique.Select(d => d.Key)));
            }

            Modules = unique
                .Where(d => !patterns.Any(p => Matches(p, d.Key)))
                .OrderBy(d => d.Order)
                .ThenBy(d => d.Key, StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var module in Modules)
            {
                enabled[module.Key] = module;
            }

            logger.LogDebug("Tenant settings page {State}; sections: {Keys}.", IsActive ? "active" : "inactive",
                string.Join(", ", Modules.Select(d => d.Key)));
        }

        public bool IsActive { get; }

        public IReadOnlyList<SettingsModuleDescriptor> Modules { get; }

        public SettingsModuleDescriptor? Find(string key)
            => !string.IsNullOrEmpty(key) && enabled.TryGetValue(key, out var retVal) ? retVal : null;

        public bool IsRegistered(string key) => !string.IsNullOrEmpty(key) && registered.Contains(key);

        /// <summary>Exact key, or a <c>prefix.*</c> entry that covers every key below the prefix.</summary>
        internal static bool Matches(string pattern, string key)
        {
            if (pattern.EndsWith(".*", StringComparison.Ordinal))
            {
                return key.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase);
            }

            return key.Equals(pattern, StringComparison.OrdinalIgnoreCase);
        }
    }
}
