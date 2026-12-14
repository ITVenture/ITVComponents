using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ITVComponents.Helpers;
using ITVComponents.Logging;
using ITVComponents.WebCoreToolkit.Caching;
using Microsoft.Extensions.DependencyInjection;

namespace ITVComponents.WebCoreToolkit.Security.Impl
{
    /// <summary>
    /// Buffers all tenants (<see cref="IAllTenantsReader"/>) in memory and answers <see cref="ITenantHierarchy"/>
    /// from there. Read again when the <see cref="EntityChangeTopics.Security"/> topic changed since the last read
    /// (the tenants belong to it), or - without a change signal - after <see cref="FallbackLifetime"/>.
    /// </summary>
    internal sealed class TenantHierarchy : ITenantHierarchy
    {
        /// <summary>How long a snapshot is trusted when no change signal tells when it is stale.</summary>
        internal static readonly TimeSpan FallbackLifetime = TimeSpan.FromMinutes(5);

        private readonly IServiceScopeFactory scopeFactory;
        private readonly IEntityChangeSignal signal;
        private readonly object loadLock = new();
        private Snapshot current;

        /// <summary>
        /// Initializes a new instance of the <see cref="TenantHierarchy"/> class.
        /// </summary>
        /// <param name="scopeFactory">used to read the tenants in a scope of their own</param>
        /// <param name="services">resolves the optional change signal</param>
        public TenantHierarchy(IServiceScopeFactory scopeFactory, IServiceProvider services)
        {
            this.scopeFactory = scopeFactory;
            signal = services.GetService<IEntityChangeSignal>();
        }

        /// <inheritdoc />
        public int? IdOf(string tenantName)
        {
            if (string.IsNullOrEmpty(tenantName))
            {
                return null;
            }

            return Current().Ids.TryGetValue(tenantName, out var id) ? id : null;
        }

        /// <inheritdoc />
        public string NameOf(int tenantId)
            => Current().Names.TryGetValue(tenantId, out var name) ? name : null;

        /// <inheritdoc />
        public IReadOnlyList<int> AncestorsOf(int tenantId)
        {
            var snapshot = Current();
            var result = new List<int>();
            var seen = new HashSet<int> { tenantId };
            var id = tenantId;
            while (snapshot.Parents.TryGetValue(id, out var parent) && parent != null && seen.Add(parent.Value))
            {
                result.Add(parent.Value);
                id = parent.Value;
            }

            return result;
        }

        private Snapshot Current()
        {
            var snapshot = Volatile.Read(ref current);
            if (snapshot != null && !IsStale(snapshot))
            {
                return snapshot;
            }

            lock (loadLock)
            {
                snapshot = current;
                if (snapshot != null && !IsStale(snapshot))
                {
                    return snapshot;
                }

                var loaded = Load(snapshot);
                Volatile.Write(ref current, loaded);
                return loaded;
            }
        }

        private bool IsStale(Snapshot snapshot)
            => signal != null
                ? signal.GetLastChange(EntityChangeTopics.Security) > snapshot.LoadedUtc
                : DateTime.UtcNow - snapshot.LoadedUtc > FallbackLifetime;

        private Snapshot Load(Snapshot previous)
        {
            var loadedUtc = DateTime.UtcNow;
            try
            {
                using var scope = scopeFactory.CreateScope();
                var reader = scope.ServiceProvider.GetService<IAllTenantsReader>();
                if (reader == null)
                {
                    LogEnvironment.LogEvent("No IAllTenantsReader is registered - tenant-scoped notifications cannot be routed and are treated as concerning every tenant.",
                        LogSeverity.Warning);
                    return Snapshot.Empty(loadedUtc);
                }

                var tenants = reader.ReadAllTenants();
                return new Snapshot(
                    tenants.GroupBy(t => t.TenantName, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.First().TenantId, StringComparer.OrdinalIgnoreCase),
                    tenants.GroupBy(t => t.TenantId).ToDictionary(g => g.Key, g => g.First().ParentTenantId),
                    tenants.GroupBy(t => t.TenantId).ToDictionary(g => g.Key, g => g.First().TenantName),
                    loadedUtc);
            }
            catch (Exception ex)
            {
                // Keep the last good snapshot (but stamp it, so the next attempt is not on every call): an unknown
                // tenant makes every notification "concerning", so this degrades to the global behaviour, never to
                // a missed refresh.
                LogEnvironment.LogEvent($"Could not read the tenants for routing tenant-scoped notifications: {ex.OutlineException()}",
                    LogSeverity.Error);
                return previous == null ? Snapshot.Empty(loadedUtc) : new Snapshot(previous.Ids, previous.Parents, previous.Names, loadedUtc);
            }
        }

        private sealed class Snapshot
        {
            public Snapshot(Dictionary<string, int> ids, Dictionary<int, int?> parents, Dictionary<int, string> names, DateTime loadedUtc)
            {
                Ids = ids;
                Parents = parents;
                Names = names;
                LoadedUtc = loadedUtc;
            }

            public Dictionary<string, int> Ids { get; }

            public Dictionary<int, int?> Parents { get; }

            public Dictionary<int, string> Names { get; }

            public DateTime LoadedUtc { get; }

            public static Snapshot Empty(DateTime loadedUtc)
                => new(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase), new Dictionary<int, int?>(), new Dictionary<int, string>(), loadedUtc);
        }
    }
}
