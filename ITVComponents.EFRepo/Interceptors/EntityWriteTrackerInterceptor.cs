using ITVComponents.EFRepo.DataAnnotations;
using ITVComponents.EFRepo.Helpers;
using ITVComponents.Helpers;
using ITVComponents.Logging;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace ITVComponents.EFRepo.Interceptors
{
    /// <summary>
    /// Records — per <see cref="IEntityWriteTracker"/> — which tables were written. The affected tables are
    /// collected while the entries still carry their pending states (SavingChanges) but the tracker is only
    /// marked AFTER the save actually completed (SavedChanges). Marking on save-completion is essential: the
    /// <see cref="IEntityWriteTracker.TablesWritten"/> event drives buffer invalidation, and a receiver that
    /// re-selected during SavingChanges would read the still-unpersisted (old) data.
    /// </summary>
    public class EntityWriteTrackerInterceptor : ISaveChangesInterceptor
    {
        private readonly IServiceProvider services;
        private readonly IEntityWriteTracker localTracker;

        // A single interceptor instance can be shared by concurrently-saving context instances, so the
        // collected writes are keyed by the saving context rather than held in an instance field.
        private readonly ConditionalWeakTable<DbContext, PendingSave> pendingSaves = new();

        /// <summary>
        /// The navigations marked with <see cref="WritePartitionSourceAttribute"/> per entity type and partition
        /// property - read from the model once.
        /// </summary>
        private static readonly ConcurrentDictionary<(IEntityType, string), INavigation[]> partitionSources = new();

        /// <summary>Context types for which a lookup context could not be created - logged once each.</summary>
        private static readonly ConcurrentDictionary<Type, byte> lookupContextFailures = new();

        private readonly string partitionProperty;

        // Per-async-flow tracking-suppression. A save that runs inside a SuppressTracking() scope still persists
        // normally but is NOT reported to the write-tracker, so it raises no change-signal. Used by bootstrap-style
        // writes (e.g. auto-permission-registration) whose rows no active session is waiting on: reporting them
        // would force every circuit to drop its memoized permission scope and re-resolve inline on the render
        // thread, turning a single background seed into a synchronous permission-read storm.
        private static readonly AsyncLocal<bool> suppressed = new();

        /// <summary>
        /// Suppresses write-tracking (and thereby the derived change-signals) for the writes saved within the
        /// returned scope on the current async flow. Dispose to restore the previous state. Nesting-safe.
        /// </summary>
        public static IDisposable SuppressTracking()
        {
            var previous = suppressed.Value;
            suppressed.Value = true;
            return new SuppressionScope(previous);
        }

        private sealed class SuppressionScope : IDisposable
        {
            private readonly bool previous;
            private bool disposed;

            public SuppressionScope(bool previous)
            {
                this.previous = previous;
            }

            public void Dispose()
            {
                if (!disposed)
                {
                    disposed = true;
                    suppressed.Value = previous;
                }
            }
        }

        /// <summary>
        /// Initializes a new instance that resolves the write-tracker from the given (scoped) services.
        /// </summary>
        /// <param name="services">the services of the writing scope</param>
        /// <param name="partitionProperty">the property that holds a row's partition (tenant)</param>
        public EntityWriteTrackerInterceptor(IServiceProvider services, string partitionProperty = DefaultPartitionProperty)
        {
            this.services = services;
            this.partitionProperty = string.IsNullOrEmpty(partitionProperty) ? DefaultPartitionProperty : partitionProperty;
        }

        /// <summary>
        /// Initializes a new instance that reports to a fixed write-tracker.
        /// </summary>
        /// <param name="tracker">the tracker to report to</param>
        /// <param name="partitionProperty">the property that holds a row's partition (tenant)</param>
        public EntityWriteTrackerInterceptor(IEntityWriteTracker tracker, string partitionProperty = DefaultPartitionProperty)
        {
            this.localTracker = tracker;
            this.partitionProperty = string.IsNullOrEmpty(partitionProperty) ? DefaultPartitionProperty : partitionProperty;
        }

        /// <summary>
        /// The property that holds a row's partition unless configured otherwise: the tenant id.
        /// </summary>
        public const string DefaultPartitionProperty = "TenantId";

        public InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            CollectPending(eventData.Context);
            return result;
        }

        public ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = new CancellationToken())
        {
            CollectPending(eventData.Context);
            return ValueTask.FromResult(result);
        }

        public int SavedChanges(SaveChangesCompletedEventData eventData, int result)
        {
            FlushPending(eventData.Context);
            return result;
        }

        public ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = new CancellationToken())
        {
            FlushPending(eventData.Context);
            return ValueTask.FromResult(result);
        }

        public void SaveChangesFailed(DbContextErrorEventData eventData)
        {
            DiscardPending(eventData.Context);
        }

        public Task SaveChangesFailedAsync(DbContextErrorEventData eventData,
            CancellationToken cancellationToken = new CancellationToken())
        {
            DiscardPending(eventData.Context);
            return Task.CompletedTask;
        }

        /// <summary>
        /// Collects the written rows. Must run while the change-tracker entries still carry their
        /// Added/Modified/Deleted states (i.e. before the save accepts the changes). The partition a row belonged
        /// to BEFORE the save (deleted and modified rows) is read here, because a deleted row is gone afterwards;
        /// the partition AFTER the save (added and modified rows) is read in <see cref="FlushPending"/>, when the
        /// keys of rows added in the same save are final.
        /// </summary>
        private void CollectPending(DbContext context)
        {
            if (context == null || suppressed.Value)
            {
                return;
            }

            // The model travels with the write: consumers mapping tables to entity types need it, and the context
            // may not be resolvable anywhere else (plugin factory). Only the first report is kept - cheap after that.
            var modelTracker = localTracker ?? ResolveTracker(context);
            if (modelTracker != null && modelTracker.Model == null)
            {
                modelTracker.ReportModel(context.Model);
            }

            var changed = context.ChangeTracker.Entries()
                .Where(n => n.State == EntityState.Added || n.State == EntityState.Modified || n.State == EntityState.Deleted)
                .ToArray();
            if (changed.Length == 0)
            {
                return;
            }

            // Reading partitions costs lookups; only spend them when the tracker can pass them on at all.
            bool partitioned = modelTracker?.SupportsPartitions == true;
            var save = pendingSaves.GetValue(context, _ => new PendingSave());
            using var lookup = new PartitionLookup(this, context);
            foreach (var entry in changed)
            {
                var table = entry.Metadata.GetTableName();
                if (string.IsNullOrEmpty(table))
                {
                    continue;
                }

                var write = new PendingWrite(table, entry, entry.State);
                if (partitioned && entry.State != EntityState.Added)
                {
                    ResolvePartitions(entry, true, write.Partitions, lookup);
                }

                lock (save)
                {
                    save.Writes.Add(write);
                }
            }
        }

        /// <summary>
        /// Reports the collected writes — invoked after the save completed, so the persisted data is already
        /// visible when receivers of <see cref="IEntityWriteTracker.TablesWritten"/> re-select.
        /// </summary>
        private void FlushPending(DbContext context)
        {
            if (context == null || !pendingSaves.TryGetValue(context, out var save))
            {
                return;
            }

            pendingSaves.Remove(context);

            // A save that ran inside a SuppressTracking() scope is persisted but deliberately not reported, so it
            // raises no change-signal (the pending set is still cleared above to avoid leaking it).
            if (suppressed.Value)
            {
                return;
            }

            var tracker = localTracker ?? ResolveTracker(context);
            if (tracker == null)
            {
                LogEnvironment.LogEvent($"No EntityWriteTracker service was found for {context.GetType()}.",
                    LogSeverity.Error);
                return;
            }

            PendingWrite[] writes;
            lock (save)
            {
                writes = save.Writes.ToArray();
            }

            if (writes.Length == 0)
            {
                return;
            }

            if (tracker.SupportsPartitions)
            {
                using var lookup = new PartitionLookup(this, context);
                foreach (var write in writes.Where(w => w.State != EntityState.Deleted))
                {
                    ResolvePartitions(write.Entry, false, write.Partitions, lookup);
                }
            }

            var perTable = writes
                .GroupBy(w => w.Table, StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    var merged = new PartitionSet();
                    foreach (var w in g)
                    {
                        merged.Merge(w.Partitions);
                    }

                    return new TableWrite(g.Key, merged.IsGlobal ? null : merged.Values.ToArray());
                })
                .ToArray();
            tracker.MarkWritten(perTable);
        }

        private void DiscardPending(DbContext context)
        {
            if (context != null)
            {
                pendingSaves.Remove(context);
            }
        }

        private IEntityWriteTracker ResolveTracker(DbContext context)
        {
            var trackerType = typeof(IEntityWriteTracker<>).MakeGenericType(context.GetType());
            return (IEntityWriteTracker)services?.GetService(trackerType);
        }

        /// <summary>
        /// Adds the partition(s) of one row to <paramref name="target"/>: the row's own partition column, or - for
        /// an entity without one - the partition of every row a <see cref="WritePartitionSourceAttribute"/>
        /// navigation points to. Whatever cannot be determined makes the write global; it is never guessed.
        /// </summary>
        /// <param name="entry">the written row</param>
        /// <param name="original">true for the values before the save, false for the values after it</param>
        /// <param name="target">the set to add to</param>
        /// <param name="lookup">reads rows that are not in the change tracker</param>
        private void ResolvePartitions(EntityEntry entry, bool original, PartitionSet target, PartitionLookup lookup)
        {
            try
            {
                var own = entry.Metadata.FindProperty(partitionProperty);
                if (own != null)
                {
                    var property = entry.Property(partitionProperty);
                    target.Add(original ? property.OriginalValue : property.CurrentValue);
                    return;
                }

                var sources = partitionSources.GetOrAdd((entry.Metadata, partitionProperty), k => FindPartitionSources(k.Item1, k.Item2));
                bool anySource = false;
                foreach (var navigation in sources)
                {
                    var foreignKey = navigation.ForeignKey;
                    var keyValues = foreignKey.Properties
                        .Select(p => original ? entry.Property(p.Name).OriginalValue : entry.Property(p.Name).CurrentValue)
                        .ToArray();
                    if (keyValues.Any(k => k == null))
                    {
                        // an optional link that is not set - says nothing about the partition
                        continue;
                    }

                    anySource = true;
                    if (lookup.TryRead(navigation.TargetEntityType, foreignKey.PrincipalKey, keyValues, original, out var partition))
                    {
                        target.Add(partition);
                    }
                    else
                    {
                        target.SetGlobal();
                    }
                }

                if (!anySource)
                {
                    target.SetGlobal();
                }
            }
            catch (Exception ex)
            {
                // Never break the save over a notification detail - report the write as global instead, which
                // reaches every receiver and is therefore never wrong, only more expensive.
                LogEnvironment.LogEvent($"Could not determine the partition of a written {entry.Metadata.ClrType.Name} row; it is reported as a global write: {ex.OutlineException()}",
                    LogSeverity.Warning);
                target.SetGlobal();
            }
        }

        /// <summary>
        /// The reference navigations of an entity type that are marked as its partition source and lead to an
        /// entity that has the partition property itself.
        /// </summary>
        private static INavigation[] FindPartitionSources(IEntityType entityType, string partitionProperty)
        {
            var result = new List<INavigation>();
            foreach (var navigation in entityType.GetNavigations())
            {
                if (navigation.IsCollection || !navigation.IsOnDependent)
                {
                    continue;
                }

                var member = navigation.PropertyInfo;
                if (member == null || member.GetCustomAttribute<WritePartitionSourceAttribute>(true) == null)
                {
                    continue;
                }

                if (navigation.TargetEntityType.FindProperty(partitionProperty) == null)
                {
                    LogEnvironment.LogEvent($"{entityType.ClrType.Name}.{navigation.Name} is marked as partition source, but {navigation.TargetEntityType.ClrType.Name} has no property '{partitionProperty}'. Writes of {entityType.ClrType.Name} are reported as global.",
                        LogSeverity.Warning);
                    continue;
                }

                result.Add(navigation);
            }

            return result.ToArray();
        }

        /// <summary>The collected writes of one save.</summary>
        private sealed class PendingSave
        {
            public List<PendingWrite> Writes { get; } = new();
        }

        /// <summary>One written row.</summary>
        private sealed class PendingWrite
        {
            public PendingWrite(string table, EntityEntry entry, EntityState state)
            {
                Table = table;
                Entry = entry;
                State = state;
            }

            public string Table { get; }

            public EntityEntry Entry { get; }

            public EntityState State { get; }

            public PartitionSet Partitions { get; } = new();
        }

        /// <summary>A set of partitions that turns global as soon as one global value enters it.</summary>
        private sealed class PartitionSet
        {
            public HashSet<object> Values { get; } = new();

            public bool IsGlobal { get; private set; }

            public void Add(object partition)
            {
                if (partition == null)
                {
                    SetGlobal();
                }
                else if (!IsGlobal)
                {
                    Values.Add(partition);
                }
            }

            public void SetGlobal()
            {
                IsGlobal = true;
                Values.Clear();
            }

            public void Merge(PartitionSet other)
            {
                if (other.IsGlobal)
                {
                    SetGlobal();
                    return;
                }

                // A row without any partition information never reached Add - treat it as global.
                if (other.Values.Count == 0)
                {
                    SetGlobal();
                    return;
                }

                foreach (var value in other.Values)
                {
                    Add(value);
                }
            }
        }

        /// <summary>
        /// Reads the partition of a referenced row: from the change tracker of the writing context when the row is
        /// tracked there, otherwise from a separate, short-lived instance of the same context type. The writing
        /// context itself must not be queried here - it is in the middle of its own save, and a query on it would
        /// be a second operation on the same instance.
        /// </summary>
        private sealed class PartitionLookup : IDisposable
        {
            private readonly EntityWriteTrackerInterceptor owner;
            private readonly DbContext writer;
            private readonly Dictionary<string, object> found = new(StringComparer.Ordinal);
            private EntityEntry[] tracked;
            private DbContext reader;
            private bool readerFailed;

            public PartitionLookup(EntityWriteTrackerInterceptor owner, DbContext writer)
            {
                this.owner = owner;
                this.writer = writer;
            }

            public bool TryRead(IEntityType principalType, IKey principalKey, object[] keyValues, bool original, out object partition)
            {
                var cacheKey = $"{principalType.Name}|{original}|{string.Join("|", keyValues)}";
                if (found.TryGetValue(cacheKey, out partition))
                {
                    return true;
                }

                if (TryReadTracked(principalType, principalKey, keyValues, original, out partition)
                    || TryReadStored(principalType, principalKey, keyValues, out partition))
                {
                    found[cacheKey] = partition;
                    return true;
                }

                return false;
            }

            private bool TryReadTracked(IEntityType principalType, IKey principalKey, object[] keyValues, bool original, out object partition)
            {
                tracked ??= writer.ChangeTracker.Entries().ToArray();
                foreach (var candidate in tracked)
                {
                    if (!principalType.ClrType.IsAssignableFrom(candidate.Metadata.ClrType))
                    {
                        continue;
                    }

                    bool match = true;
                    for (int i = 0; i < principalKey.Properties.Count && match; i++)
                    {
                        var property = candidate.Property(principalKey.Properties[i].Name);
                        var value = original ? property.OriginalValue : property.CurrentValue;
                        match = Equals(value, keyValues[i]);
                    }

                    if (match)
                    {
                        var partitionValue = candidate.Property(owner.partitionProperty);
                        partition = original ? partitionValue.OriginalValue : partitionValue.CurrentValue;
                        return true;
                    }
                }

                partition = null;
                return false;
            }

            private bool TryReadStored(IEntityType principalType, IKey principalKey, object[] keyValues, out object partition)
            {
                partition = null;
                if (!principalKey.IsPrimaryKey())
                {
                    return false;
                }

                var context = Reader();
                if (context == null)
                {
                    return false;
                }

                var row = context.Find(principalType.ClrType, keyValues);
                if (row == null)
                {
                    return false;
                }

                partition = context.Entry(row).Property(owner.partitionProperty).CurrentValue;
                return true;
            }

            private DbContext Reader()
            {
                if (reader != null || readerFailed)
                {
                    return reader;
                }

                var contextType = writer.GetType();
                try
                {
                    var options = writer.GetService<IDbContextOptions>();
                    reader = owner.services != null
                        ? (DbContext)ActivatorUtilities.CreateInstance(owner.services, contextType, options)
                        : (DbContext)Activator.CreateInstance(contextType, options);
                }
                catch (Exception ex)
                {
                    readerFailed = true;
                    if (lookupContextFailures.TryAdd(contextType, 0))
                    {
                        LogEnvironment.LogEvent($"Could not create a lookup instance of {contextType.Name} to read the partition of referenced rows; such writes are reported as global. Logged once per context type: {ex.OutlineException()}",
                            LogSeverity.Warning);
                    }
                }

                return reader;
            }

            public void Dispose()
            {
                reader?.Dispose();
            }
        }
    }
}
