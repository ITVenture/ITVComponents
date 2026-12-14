using System;
using System.Collections.Generic;

namespace ITVComponents.EFRepo.Helpers
{
    /// <summary>
    /// A written table together with the partitions (by default: tenant ids) the written rows belong to.
    /// </summary>
    /// <remarks>
    /// <see cref="Partitions"/> null means GLOBAL: rows without a partition (global entities, a <c>null</c>
    /// tenant id), or rows whose partition could not be determined. A receiver must treat a global write as
    /// relevant for every partition.
    /// </remarks>
    public sealed class TableWrite
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TableWrite"/> class.
        /// </summary>
        /// <param name="table">the written table</param>
        /// <param name="partitions">the partitions of the written rows, or null for global</param>
        public TableWrite(string table, IReadOnlyCollection<object> partitions)
        {
            Table = table;
            Partitions = partitions;
        }

        /// <summary>The name of the written table.</summary>
        public string Table { get; }

        /// <summary>The partitions of the written rows (never empty), or null when the write is global.</summary>
        public IReadOnlyCollection<object> Partitions { get; }

        /// <summary>True when the write concerns every partition.</summary>
        public bool IsGlobal => Partitions == null;
    }
}
