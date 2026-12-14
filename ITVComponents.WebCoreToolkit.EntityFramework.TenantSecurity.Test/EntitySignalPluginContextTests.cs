using System;
using System.Collections.Concurrent;
using System.Linq;
using ITVComponents.EFRepo.Helpers;
using ITVComponents.EFRepo.Interceptors;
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
    /// Ein Kontext, der NICHT in der DI steht (wie einer aus der Plugin-Fabrik): die Topics muessen trotzdem
    /// greifen - das Modell kommt mit dem ersten Speichern ueber den Tracker, oder aus einer registrierten Quelle.
    /// Und eine leere Zuordnung darf nicht fuer immer haengen bleiben.
    /// </summary>
    [TestClass]
    public class EntitySignalPluginContextTests
    {
        private SqliteConnection connection;
        private ServiceProvider provider;
        private IEntityWriteTracker<PartitionContext> tracker;
        private IEntityChangeSignal<PartitionContext> signal;
        private DbContextOptions<PartitionContext> contextOptions;
        private BlockingCollection<TenantChange> received;

        private void Setup(bool withModelSource = false)
        {
            connection = new SqliteConnection("DataSource=:memory:");
            connection.Open();
            var services = new ServiceCollection();
            // deliberately no AddDbContext<PartitionContext>
            services.AddSingleton<IEntityWriteTracker<PartitionContext>, EntityWriteTracker<PartitionContext>>();
            services.Configure<EntitySignalOptions<PartitionContext>>(o => o.Add("Roles", typeof(TRole)));
            services.Configure<EntitySignalDebounceSettings>(o => o.DefaultMilliseconds = 0);
            services.AddEntityChangeSignal();
            if (withModelSource)
            {
                services.UseEntitySignalModel<PartitionContext>(_ =>
                {
                    using var design = new PartitionContext(new DbContextOptionsBuilder<PartitionContext>().UseSqlite("DataSource=:memory:").Options);
                    return design.Model;
                });
            }

            provider = services.BuildServiceProvider();
            tracker = provider.GetRequiredService<IEntityWriteTracker<PartitionContext>>();
            signal = provider.GetRequiredService<IEntityChangeSignal<PartitionContext>>();
            received = new BlockingCollection<TenantChange>();
            signal.TenantChanged += c => received.Add(c);
            contextOptions = new DbContextOptionsBuilder<PartitionContext>()
                .UseSqlite(connection)
                .AddInterceptors(new EntityWriteTrackerInterceptor(tracker))
                .Options;
            using var ctx = new PartitionContext(contextOptions);
            ctx.Database.EnsureCreated();
        }

        [TestCleanup]
        public void Cleanup()
        {
            provider?.Dispose();
            connection?.Dispose();
        }

        private void SaveRole(int tenantId)
        {
            using var ctx = new PartitionContext(contextOptions);
            ctx.Roles.Add(new TRole { Name = "r" + tenantId, TenantId = tenantId });
            ctx.SaveChanges();
        }

        [TestMethod]
        public void ContextNotInDi_TopicFiresWithTenants_ModelComesWithTheSave()
        {
            Setup();
            // a consumer asking first must not freeze the empty map
            Assert.AreEqual(DateTime.MinValue, signal.GetLastChange("Roles"));

            SaveRole(5);

            Assert.IsTrue(received.TryTake(out var change, 5000), "the topic did not fire for a context outside DI");
            Assert.AreEqual("Roles", change.Topic);
            CollectionAssert.AreEquivalent(new[] { 5 }, change.TenantIds.ToArray());
            Assert.IsTrue(signal.GetLastChange("Roles") > DateTime.MinValue);
        }

        [TestMethod]
        public void ReplayedWriteBeforeAnySave_NeedsAModelSource()
        {
            Setup(withModelSource: true);

            // a write that did not come through the interceptor (e.g. replayed from another instance)
            tracker.MarkWritten(new[] { new TableWrite("Roles", new object[] { 4 }) });

            Assert.IsTrue(received.TryTake(out var change, 5000), "the model source was not used");
            CollectionAssert.AreEquivalent(new[] { 4 }, change.TenantIds.ToArray());
        }

        [TestMethod]
        public void ReplayedWriteBeforeAnySave_WithoutSource_DoesNotFire_ButLaterSaveDoes()
        {
            Setup();
            tracker.MarkWritten(new[] { new TableWrite("Roles", new object[] { 4 }) });
            Assert.IsFalse(received.TryTake(out _, 300), "without a model nothing can be mapped");

            SaveRole(6);

            Assert.IsTrue(received.TryTake(out var change, 5000), "the map must be built once the model is known");
            CollectionAssert.AreEquivalent(new[] { 6 }, change.TenantIds.ToArray());
        }
    }
}
