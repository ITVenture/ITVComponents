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

            var patterns = Patterns(settings.DisabledModules, "DisabledModules", logger);
            foreach (var pattern in patterns.Where(p => !unique.Any(d => Matches(p, d.Key))))
            {
                logger.LogWarning("TenantSettings:DisabledModules entry '{Entry}' matches no registered settings module; registered are: {Keys}.",
                    pattern, string.Join(", ", unique.Select(d => d.Key)));
            }

            // Opt-in sections are off unless named here; for every other section an entry changes nothing.
            var optIn = Patterns(settings.EnabledModules, "EnabledModules", logger);
            foreach (var pattern in optIn.Where(p => !unique.Any(d => d.OptIn && Matches(p, d.Key))))
            {
                logger.LogWarning("TenantSettings:EnabledModules entry '{Entry}' matches no opt-in settings module; opt-in are: {Keys}.",
                    pattern, string.Join(", ", unique.Where(d => d.OptIn).Select(d => d.Key)));
            }

            // The configured order wins over the one the module asked for (§138). A new dictionary: the options may
            // have been filled through a binder that dropped the case-insensitive comparer.
            var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in settings.ModuleOrder ?? new Dictionary<string, int>())
            {
                var key = entry.Key?.Trim() ?? string.Empty;
                if (key.Length == 0)
                {
                    logger.LogWarning("An empty key in TenantSettings:ModuleOrder is ignored.");
                    continue;
                }

                if (!registered.Contains(key))
                {
                    logger.LogWarning("TenantSettings:ModuleOrder entry '{Entry}' matches no registered settings module; registered are: {Keys}.",
                        key, string.Join(", ", unique.Select(d => d.Key)));
                }

                order[key] = entry.Value;
            }

            Modules = unique
                .Where(d => !d.OptIn || optIn.Any(p => Matches(p, d.Key)))
                .Where(d => !patterns.Any(p => Matches(p, d.Key)))
                .OrderBy(d => order.TryGetValue(d.Key, out var configured) ? configured : d.Order)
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

        /// <summary>The trimmed, distinct, non-empty entries of a key list; empty entries are reported.</summary>
        private static List<string> Patterns(List<string>? entries, string name, ILogger logger)
        {
            var trimmed = (entries ?? new List<string>()).Select(n => n?.Trim() ?? string.Empty).ToList();
            if (trimmed.Any(n => n.Length == 0))
            {
                logger.LogWarning("An empty entry in TenantSettings:{Option} is ignored.", name);
            }

            return trimmed.Where(n => n.Length != 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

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
