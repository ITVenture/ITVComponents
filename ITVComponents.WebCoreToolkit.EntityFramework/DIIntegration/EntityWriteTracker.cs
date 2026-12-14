using ITVComponents.EFRepo.Helpers;
using ITVComponents.Helpers;
using ITVComponents.Logging;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ITVComponents.WebCoreToolkit.EntityFramework.DIIntegration
{
    public class EntityWriteTracker<TContext>: IEntityWriteTracker<TContext> where TContext : DbContext
    {
        private readonly ConcurrentDictionary<string, DateTime> lastWrites = new(StringComparer.OrdinalIgnoreCase);

        public event Action<string[]> TablesWritten;

        /// <inheritdoc />
        public event Action<IReadOnlyCollection<TableWrite>> PartitionedTablesWritten;

        /// <inheritdoc />
        public bool SupportsPartitions => true;

        private Microsoft.EntityFrameworkCore.Metadata.IModel model;

        /// <inheritdoc />
        public Microsoft.EntityFrameworkCore.Metadata.IModel Model => System.Threading.Volatile.Read(ref model);

        /// <inheritdoc />
        public void ReportModel(Microsoft.EntityFrameworkCore.Metadata.IModel model)
        {
            if (model != null)
            {
                System.Threading.Interlocked.CompareExchange(ref this.model, model, null);
            }
        }

        public void MarkWritten(params string[] tables)
        {
            var nw = DateTime.UtcNow;
            foreach (var table in tables)
            {
                lastWrites[table] = nw;
            }

            TablesWritten?.Invoke(tables);
        }

        /// <inheritdoc />
        public void MarkWritten(IReadOnlyCollection<TableWrite> writes)
        {
            if (writes == null || writes.Count == 0)
            {
                return;
            }

            // The global channel first and unchanged: every existing consumer keeps seeing every write.
            MarkWritten(writes.Select(w => w.Table).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
            var handler = PartitionedTablesWritten;
            if (handler == null)
            {
                return;
            }

            try
            {
                handler(writes);
            }
            catch (Exception ex)
            {
                // The save has completed; a failing receiver must not turn it into an exception for the writer.
                LogEnvironment.LogEvent($"A receiver of the partitioned write notification for {typeof(TContext).Name} failed: {ex.OutlineException()}",
                    LogSeverity.Error);
            }
        }

        public DateTime GetLastWrite(string table)
            => lastWrites.TryGetValue(table, out var ts) ? ts : DateTime.MinValue;
    }
}
