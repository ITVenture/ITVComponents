using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ITVComponents.EFRepo.Helpers;
using ITVComponents.WebCoreToolkit.Caching;
using ITVComponents.WebCoreToolkit.EntityFramework.Caching;
using ITVComponents.WebCoreToolkit.EntityFramework.DIIntegration;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Test.WritePartitionTrackingTests;

namespace ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Test
{
    /// <summary>
    /// Die Mandanten-Schiene des Change-Signals: Tabellen werden Themen zugeordnet, die Mandanten kommen mit, und
    /// ein Sammelfenster meldet die Vereinigung aller Mandanten, die hineingefallen sind.
    /// </summary>
    [TestClass]
    public class TenantChangeSignalTests
    {
        private SqliteConnection connection;
        private ServiceProvider provider;
        private IEntityWriteTracker<PartitionContext> tracker;
        private IEntityChangeSignal<PartitionContext> signal;
        private BlockingCollection<TenantChange> received;
        private BlockingCollection<string> receivedGlobal;

        private void Setup(int windowMs = 0)
        {
            connection = new SqliteConnection("DataSource=:memory:");
            connection.Open();
            var services = new ServiceCollection();
            services.AddDbContext<PartitionContext>(o => o.UseSqlite(connection));
            services.AddSingleton<IEntityWriteTracker<PartitionContext>, EntityWriteTracker<PartitionContext>>();
            services.Configure<EntitySignalOptions<PartitionContext>>(o =>
            {
                o.Add("Roles", typeof(TRole));
                o.Add("Menus", typeof(TMenu));
                o.InheritsDownwards("Roles");
            });
            services.Configure<EntitySignalDebounceSettings>(o => o.DefaultMilliseconds = windowMs);
            services.AddEntityChangeSignal();
            provider = services.BuildServiceProvider();
            tracker = provider.GetRequiredService<IEntityWriteTracker<PartitionContext>>();
            signal = provider.GetRequiredService<IEntityChangeSignal<PartitionContext>>();
            received = new BlockingCollection<TenantChange>();
            receivedGlobal = new BlockingCollection<string>();
            signal.TenantChanged += c => received.Add(c);
            signal.Changed += t => receivedGlobal.Add(t);
        }

        [TestCleanup]
        public void Cleanup()
        {
            provider?.Dispose();
            connection?.Dispose();
        }

        private TenantChange Next()
        {
            Assert.IsTrue(received.TryTake(out var change, TimeSpan.FromSeconds(5)), "no tenant-scoped change arrived");
            return change;
        }

        [TestMethod]
        public void SignalSupportsTenantChangesWithPartitionTracker()
        {
            Setup();
            Assert.IsTrue(signal.SupportsTenantChanges);
        }

        [TestMethod]
        public void TenantsTravelWithTheTopic()
        {
            Setup();
            tracker.MarkWritten(new[] { new TableWrite("Roles", new object[] { 5 }) });

            var change = Next();
            Assert.AreEqual("Roles", change.Topic);
            CollectionAssert.AreEqual(new[] { 5 }, change.TenantIds.ToArray());
            Assert.IsTrue(change.InheritsDownwards);
        }

        [TestMethod]
        public void GlobalWriteStaysGlobal()
        {
            Setup();
            tracker.MarkWritten(new[] { new TableWrite("Menus", null) });

            var change = Next();
            Assert.IsTrue(change.IsGlobal);
            Assert.IsFalse(change.InheritsDownwards);
        }

        [TestMethod]
        public void GlobalChannelIsUnchanged()
        {
            Setup();
            tracker.MarkWritten(new[] { new TableWrite("Roles", new object[] { 5 }) });

            Assert.IsTrue(receivedGlobal.TryTake(out var topic, TimeSpan.FromSeconds(5)));
            Assert.AreEqual("Roles", topic);
        }

        [TestMethod]
        public void WindowReportsTheUnionOnce()
        {
            Setup(windowMs: 300);
            tracker.MarkWritten(new[] { new TableWrite("Roles", new object[] { 5 }) });
            tracker.MarkWritten(new[] { new TableWrite("Roles", new object[] { 6 }) });

            var change = Next();
            CollectionAssert.AreEquivalent(new[] { 5, 6 }, change.TenantIds.ToArray());
            Assert.IsFalse(received.TryTake(out _, TimeSpan.FromMilliseconds(600)), "the window must report once");
        }

        [TestMethod]
        public void GlobalWriteInTheWindowMakesItGlobal()
        {
            Setup(windowMs: 300);
            tracker.MarkWritten(new[] { new TableWrite("Roles", new object[] { 5 }) });
            tracker.MarkWritten(new[] { new TableWrite("Roles", null) });

            Assert.IsTrue(Next().IsGlobal);
        }

        [TestMethod]
        public void UnmappedTableRaisesNothing()
        {
            Setup();
            tracker.MarkWritten(new[] { new TableWrite("Links", new object[] { 5 }) });

            Assert.IsFalse(received.TryTake(out _, TimeSpan.FromMilliseconds(300)));
        }
    }
}
