using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.EFRepo.Helpers;
using ITVComponents.Helpers;
using ITVComponents.Logging;
using ITVComponents.WebCoreToolkit.Backplane;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

namespace ITVComponents.WebCoreToolkit.EntityFramework.Caching
{
    /// <summary>
    /// Carries the entity writes of <typeparamref name="TContext"/> between the instances of an application: what
    /// is saved here is sent over the <see cref="IChangeBackplane"/>, what another instance saved is replayed into
    /// the local <see cref="IEntityWriteTracker{TContext}"/> - as if it had been written here. Everything hanging
    /// on the change signal (buffers, menu, permission caches, re-renders, counter refreshes) thus reacts on every
    /// instance, with the tenants of the writes intact.
    /// </summary>
    /// <typeparam name="TContext">the context whose writes travel</typeparam>
    internal sealed class EntityWriteBackplaneBridge<TContext> : IHostedService where TContext : DbContext
    {
        [ThreadStatic]
        private static bool replaying;

        private readonly IEntityWriteTracker<TContext> tracker;
        private readonly IChangeBackplane backplane;
        private readonly BackplaneNode node;
        private readonly string channel = $"itv:writes:{typeof(TContext).FullName}";
        private bool partitioned;

        public EntityWriteBackplaneBridge(IEntityWriteTracker<TContext> tracker, IChangeBackplane backplane, BackplaneNode node)
        {
            this.tracker = tracker;
            this.backplane = backplane;
            this.node = node;
        }

        /// <inheritdoc />
        public Task StartAsync(CancellationToken cancellationToken)
        {
            partitioned = tracker.SupportsPartitions;
            if (partitioned)
            {
                tracker.PartitionedTablesWritten += OnPartitionedWrites;
            }
            else
            {
                tracker.TablesWritten += OnTableWrites;
            }

            backplane.Received += OnReceived;
            backplane.Subscribe(channel);
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task StopAsync(CancellationToken cancellationToken)
        {
            if (partitioned)
            {
                tracker.PartitionedTablesWritten -= OnPartitionedWrites;
            }
            else
            {
                tracker.TablesWritten -= OnTableWrites;
            }

            backplane.Received -= OnReceived;
            return Task.CompletedTask;
        }

        private void OnTableWrites(string[] tables)
        {
            if (!replaying)
            {
                Send(tables.Select(t => new WriteMessage { Table = t }).ToArray());
            }
        }

        private void OnPartitionedWrites(IReadOnlyCollection<TableWrite> writes)
        {
            if (!replaying)
            {
                Send(writes.Select(ToMessage).ToArray());
            }
        }

        private void Send(WriteMessage[] writes)
        {
            if (writes.Length == 0)
            {
                return;
            }

            try
            {
                backplane.Publish(channel, BackplaneEnvelope.Wrap(node, writes));
            }
            catch (Exception ex)
            {
                LogEnvironment.LogEvent($"Writes of {typeof(TContext).Name} could not be sent to the other instances: {ex.OutlineException()}",
                    LogSeverity.Error);
            }
        }

        private void OnReceived(string receivedChannel, string message)
        {
            if (receivedChannel != channel
                || !BackplaneEnvelope.TryUnwrap<WriteMessage[]>(node, receivedChannel, message, out var writes)
                || writes == null || writes.Length == 0)
            {
                return;
            }

            // The tracker raises its events synchronously, so the flag covers exactly the replay's own
            // notifications - they must not be sent back out.
            replaying = true;
            try
            {
                tracker.MarkWritten(writes.Select(FromMessage).ToArray());
            }
            catch (Exception ex)
            {
                LogEnvironment.LogEvent($"Writes of {typeof(TContext).Name} from another instance could not be replayed: {ex.OutlineException()}",
                    LogSeverity.Error);
            }
            finally
            {
                replaying = false;
            }
        }

        private static WriteMessage ToMessage(TableWrite write)
        {
            if (write.IsGlobal)
            {
                return new WriteMessage { Table = write.Table };
            }

            var ids = new List<long>();
            foreach (var partition in write.Partitions)
            {
                switch (partition)
                {
                    case int i: ids.Add(i); break;
                    case long l: ids.Add(l); break;
                    case short s: ids.Add(s); break;
                    case byte b: ids.Add(b); break;
                    default:
                        // a partition that is no number cannot be told apart remotely - global is the safe side
                        return new WriteMessage { Table = write.Table };
                }
            }

            return new WriteMessage { Table = write.Table, Partitions = ids.ToArray() };
        }

        private static TableWrite FromMessage(WriteMessage message)
            => new(message.Table, message.Partitions?.Select(p => p is >= int.MinValue and <= int.MaxValue ? (object)(int)p : p).ToArray());

        /// <summary>The transport form of one table write: the table and its tenants (null = global).</summary>
        internal sealed class WriteMessage
        {
            public string Table { get; set; }

            public long[] Partitions { get; set; }
        }
    }
}
