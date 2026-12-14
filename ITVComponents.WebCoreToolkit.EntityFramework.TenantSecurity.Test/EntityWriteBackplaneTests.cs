using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ITVComponents.EFRepo.Helpers;
using ITVComponents.WebCoreToolkit.Backplane;
using ITVComponents.WebCoreToolkit.EntityFramework.Caching;
using ITVComponents.WebCoreToolkit.EntityFramework.DIIntegration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Test.WritePartitionTrackingTests;

namespace ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Test
{
    /// <summary>
    /// Schreibvorgaenge reisen zwischen zwei Instanzen: was A speichert, kommt bei B mit denselben Mandanten an,
    /// als waere es dort geschrieben worden - und wird von B nicht zurueckgeschickt.
    /// </summary>
    [TestClass]
    public class EntityWriteBackplaneTests
    {
        private readonly List<ServiceProvider> providers = new();

        [TestCleanup]
        public void Cleanup()
        {
            foreach (var p in providers)
            {
                foreach (var hosted in p.GetServices<IHostedService>())
                {
                    hosted.StopAsync(CancellationToken.None).GetAwaiter().GetResult();
                }

                p.Dispose();
            }
        }

        private IEntityWriteTracker<PartitionContext> Node(TestBus bus)
        {
            var services = new ServiceCollection();
            services.AddSingleton<IEntityWriteTracker<PartitionContext>, EntityWriteTracker<PartitionContext>>();
            services.AddSingleton<IChangeBackplane>(new TestBackplane(bus));
            services.UseEntityWriteBackplane<PartitionContext>();
            var provider = services.BuildServiceProvider();
            providers.Add(provider);
            foreach (var hosted in provider.GetServices<IHostedService>())
            {
                hosted.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
            }

            return provider.GetRequiredService<IEntityWriteTracker<PartitionContext>>();
        }

        [TestMethod]
        public void WritesArriveWithTenants()
        {
            var bus = new TestBus();
            var a = Node(bus);
            var b = Node(bus);
            var arrived = new BlockingCollection<IReadOnlyCollection<TableWrite>>();
            b.PartitionedTablesWritten += w => arrived.Add(w);

            a.MarkWritten(new[] { new TableWrite("Roles", new object[] { 3, 7 }), new TableWrite("Menus", null) });

            Assert.IsTrue(arrived.TryTake(out var writes, 5000), "nothing arrived on B");
            var roles = writes.Single(w => w.Table == "Roles");
            CollectionAssert.AreEquivalent(new object[] { 3, 7 }, roles.Partitions.ToArray(), "tenant ids must stay ints");
            Assert.IsTrue(writes.Single(w => w.Table == "Menus").IsGlobal);
            Assert.IsTrue(b.GetLastWrite("Roles") > DateTime.MinValue, "the replay must stamp the table like a local write");
        }

        [TestMethod]
        public void ReplayIsNotSentBack_AndOwnEchoIsDropped()
        {
            var bus = new TestBus();
            var a = Node(bus);
            var b = Node(bus);
            int seenOnA = 0;
            a.PartitionedTablesWritten += _ => Interlocked.Increment(ref seenOnA);

            a.MarkWritten(new[] { new TableWrite("Roles", new object[] { 3 }) });

            Assert.AreEqual(1, bus.Published, "only A sends; B's replay must not go out again");
            Assert.AreEqual(1, seenOnA, "A must not replay its own echo");
        }

        [TestMethod]
        public void NonNumericPartition_TravelsAsGlobal()
        {
            var bus = new TestBus();
            var a = Node(bus);
            var b = Node(bus);
            var arrived = new BlockingCollection<IReadOnlyCollection<TableWrite>>();
            b.PartitionedTablesWritten += w => arrived.Add(w);

            a.MarkWritten(new[] { new TableWrite("Roles", new object[] { "x" }) });

            Assert.IsTrue(arrived.TryTake(out var writes, 5000));
            Assert.IsTrue(writes.Single().IsGlobal);
        }

        /// <summary>Synchronous in-memory transport that delivers to every node, the sender included.</summary>
        internal sealed class TestBus
        {
            private readonly List<TestBackplane> members = new();

            public int Published;

            public void Join(TestBackplane member) => members.Add(member);

            public void Send(string channel, string message)
            {
                Interlocked.Increment(ref Published);
                foreach (var m in members.ToArray())
                {
                    m.Deliver(channel, message);
                }
            }
        }

        internal sealed class TestBackplane : IChangeBackplane
        {
            private readonly TestBus bus;

            public TestBackplane(TestBus bus)
            {
                this.bus = bus;
                bus.Join(this);
            }

            public event Action<string, string> Received;

            public void Publish(string channel, string message) => bus.Send(channel, message);

            public void Subscribe(string channel)
            {
            }

            public void Deliver(string channel, string message) => Received?.Invoke(channel, message);
        }
    }
}
