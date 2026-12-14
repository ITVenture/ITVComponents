using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace ITVComponents.EFRepo.Helpers
{
    /// <summary>
    /// Singleton service that records the last write-time for all entities.
    /// </summary>
    public interface IEntityWriteTracker<T>:IEntityWriteTracker where T : DbContext
    {
        
    }

    /// <summary>
    /// Singleton service that records the last write-time for all entities.
    /// </summary>
    public interface IEntityWriteTracker
    {
        /// <summary>
        /// Marks the given table as written to
        /// </summary>
        /// <param name="table">the name of the table that was written to</param>
        public void MarkWritten(params string[] table);
        /// <summary>
        /// Gets the last write-time for the given table
        /// </summary>
        /// <param name="table">the name of the table to get the last write-time for</param>
        /// <returns>the last write-time for the given table</returns>
        public DateTime GetLastWrite(string table);

        /// <summary>
        /// Raised right after a table was marked as written. The argument is the name of the written table.
        /// Enables consumers to actively invalidate buffered data and trigger a refresh instead of polling.
        /// </summary>
        public event Action<string[]> TablesWritten;

        /// <summary>
        /// Marks the given tables as written, together with the partitions (tenants) of the written rows. Updates
        /// the same last-write times as <see cref="MarkWritten(string[])"/> and raises <see cref="TablesWritten"/>
        /// as before; additionally raises <see cref="PartitionedTablesWritten"/>. The default implementation
        /// (for trackers that do not know partitions) reports the tables only.
        /// </summary>
        /// <param name="writes">the written tables with their partitions</param>
        public void MarkWritten(IReadOnlyCollection<TableWrite> writes)
        {
            var tables = new List<string>();
            foreach (var write in writes)
            {
                if (!tables.Contains(write.Table, StringComparer.OrdinalIgnoreCase))
                {
                    tables.Add(write.Table);
                }
            }

            MarkWritten(tables.ToArray());
        }

        /// <summary>
        /// Raised right after <see cref="MarkWritten(IReadOnlyCollection{TableWrite})"/>, in addition to
        /// <see cref="TablesWritten"/>: the written tables with the partitions (tenants) of the written rows. A
        /// write without a known partition is reported as global. Trackers that do not know partitions never raise
        /// it (default implementation) - consumers must then fall back to <see cref="TablesWritten"/>.
        /// </summary>
        public event Action<IReadOnlyCollection<TableWrite>> PartitionedTablesWritten
        {
            add { }
            remove { }
        }

        /// <summary>
        /// True when this tracker raises <see cref="PartitionedTablesWritten"/>. Consumers that prefer the
        /// partitioned channel use it to decide whether it is available at all.
        /// </summary>
        public bool SupportsPartitions => false;
    }
}
