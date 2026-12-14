using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using ITVComponents.EFRepo.DataAnnotations;
using ITVComponents.EFRepo.Helpers;
using ITVComponents.EFRepo.Interceptors;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Test
{
    /// <summary>
    /// Der Schreib-Verfolger meldet neben den Tabellen den Mandanten der geschriebenen Zeilen: aus der eigenen
    /// Spalte, ueber eine markierte Navigation, oder - wenn es sich nicht bestimmen laesst - global.
    /// </summary>
    [TestClass]
    public class WritePartitionTrackingTests
    {
        private SqliteConnection connection;
        private RecordingTracker tracker;
        private DbContextOptions<PartitionContext> options;

        [TestInitialize]
        public void Setup()
        {
            connection = new SqliteConnection("DataSource=:memory:");
            connection.Open();
            tracker = new RecordingTracker();
            options = new DbContextOptionsBuilder<PartitionContext>()
                .UseSqlite(connection)
                .AddInterceptors(new EntityWriteTrackerInterceptor(tracker))
                .Options;
            using var ctx = new PartitionContext(options);
            ctx.Database.EnsureCreated();
        }

        [TestCleanup]
        public void Cleanup()
        {
            connection.Dispose();
        }

        private PartitionContext Context() => new PartitionContext(options);

        private TableWrite Single(string table)
        {
            var hits = tracker.Writes.SelectMany(w => w).Where(w => w.Table == table).ToArray();
            Assert.AreEqual(1, hits.Length, $"expected exactly one report for {table}");
            return hits[0];
        }

        private static int[] Ids(TableWrite write) => write.Partitions.Cast<int>().OrderBy(n => n).ToArray();

        [TestMethod]
        public void OwnColumnIsTheTenant()
        {
            using (var ctx = Context())
            {
                ctx.Roles.Add(new TRole { Name = "a", TenantId = 5 });
                ctx.SaveChanges();
            }

            var write = Single("Roles");
            Assert.IsFalse(write.IsGlobal);
            CollectionAssert.AreEqual(new[] { 5 }, Ids(write));
        }

        [TestMethod]
        public void NullTenantIsGlobal()
        {
            using (var ctx = Context())
            {
                ctx.Permissions.Add(new TPermission { Name = "p", TenantId = null });
                ctx.SaveChanges();
            }

            Assert.IsTrue(Single("Permissions").IsGlobal);
        }

        [TestMethod]
        public void EntityWithoutTenantIsGlobal()
        {
            using (var ctx = Context())
            {
                ctx.Menus.Add(new TMenu { Name = "m" });
                ctx.SaveChanges();
            }

            Assert.IsTrue(Single("Menus").IsGlobal);
        }

        [TestMethod]
        public void MarkedNavigationToRowOfSameSave()
        {
            using (var ctx = Context())
            {
                var role = new TRole { Name = "a", TenantId = 7 };
                ctx.Links.Add(new TLink { Role = role, Menu = new TMenu { Name = "m" } });
                ctx.SaveChanges();
            }

            CollectionAssert.AreEqual(new[] { 7 }, Ids(Single("Links")));
        }

        [TestMethod]
        public void MarkedNavigationToStoredRowIsLookedUp()
        {
            int roleId, menuId;
            using (var ctx = Context())
            {
                var role = new TRole { Name = "a", TenantId = 9 };
                var menu = new TMenu { Name = "m" };
                ctx.AddRange(role, menu);
                ctx.SaveChanges();
                roleId = role.Id;
                menuId = menu.Id;
            }

            tracker.Writes.Clear();
            using (var ctx = Context())
            {
                // only the key - the role is not in this context's change tracker
                ctx.Links.Add(new TLink { RoleId = roleId, MenuId = menuId });
                ctx.SaveChanges();
            }

            CollectionAssert.AreEqual(new[] { 9 }, Ids(Single("Links")));
        }

        [TestMethod]
        public void DeletedRowReportsTheTenantItHad()
        {
            int linkId;
            using (var ctx = Context())
            {
                var link = new TLink { Role = new TRole { Name = "a", TenantId = 3 }, Menu = new TMenu { Name = "m" } };
                ctx.Links.Add(link);
                ctx.SaveChanges();
                linkId = link.Id;
            }

            tracker.Writes.Clear();
            using (var ctx = Context())
            {
                ctx.Links.Remove(ctx.Links.Single(n => n.Id == linkId));
                ctx.SaveChanges();
            }

            CollectionAssert.AreEqual(new[] { 3 }, Ids(Single("Links")));
        }

        [TestMethod]
        public void MovedRowReportsBothTenants()
        {
            int roleId;
            using (var ctx = Context())
            {
                var role = new TRole { Name = "a", TenantId = 1 };
                ctx.Roles.Add(role);
                ctx.SaveChanges();
                roleId = role.Id;
            }

            tracker.Writes.Clear();
            using (var ctx = Context())
            {
                ctx.Roles.Single(n => n.Id == roleId).TenantId = 2;
                ctx.SaveChanges();
            }

            CollectionAssert.AreEqual(new[] { 1, 2 }, Ids(Single("Roles")));
        }

        [TestMethod]
        public void TwoMarkedNavigationsReportTheUnion()
        {
            using (var ctx = Context())
            {
                ctx.RoleLinks.Add(new TRoleLink
                {
                    Permitted = new TRole { Name = "a", TenantId = 4 },
                    Permissive = new TRole { Name = "b", TenantId = 6 }
                });
                ctx.SaveChanges();
            }

            CollectionAssert.AreEqual(new[] { 4, 6 }, Ids(Single("RoleLinks")));
        }

        [TestMethod]
        public void RowsOfOneTableAreMerged()
        {
            using (var ctx = Context())
            {
                ctx.Roles.Add(new TRole { Name = "a", TenantId = 1 });
                ctx.Roles.Add(new TRole { Name = "b", TenantId = 2 });
                ctx.SaveChanges();
            }

            CollectionAssert.AreEqual(new[] { 1, 2 }, Ids(Single("Roles")));
        }

        [TestMethod]
        public void OneGlobalRowMakesTheTableGlobal()
        {
            using (var ctx = Context())
            {
                ctx.Permissions.Add(new TPermission { Name = "a", TenantId = 1 });
                ctx.Permissions.Add(new TPermission { Name = "b", TenantId = null });
                ctx.SaveChanges();
            }

            Assert.IsTrue(Single("Permissions").IsGlobal);
        }

        [TestMethod]
        public void UnchangedRowsAreNotReported()
        {
            using (var ctx = Context())
            {
                ctx.Menus.Add(new TMenu { Name = "m" });
                ctx.SaveChanges();
            }

            tracker.Writes.Clear();
            using (var ctx = Context())
            {
                _ = ctx.Menus.ToList();
                ctx.Roles.Add(new TRole { Name = "a", TenantId = 1 });
                ctx.SaveChanges();
            }

            Assert.IsFalse(tracker.Writes.SelectMany(w => w).Any(w => w.Table == "Menus"));
            Assert.AreEqual(1, tracker.Writes.SelectMany(w => w).Count(w => w.Table == "Roles"));
        }

        [TestMethod]
        public void SuppressedSavesAreNotReported()
        {
            using (EntityWriteTrackerInterceptor.SuppressTracking())
            using (var ctx = Context())
            {
                ctx.Roles.Add(new TRole { Name = "a", TenantId = 1 });
                ctx.SaveChanges();
            }

            Assert.AreEqual(0, tracker.Writes.Count);
        }

        [TestMethod]
        public void GlobalChannelStillSeesEveryTable()
        {
            using (var ctx = Context())
            {
                ctx.Roles.Add(new TRole { Name = "a", TenantId = 1 });
                ctx.Menus.Add(new TMenu { Name = "m" });
                ctx.SaveChanges();
            }

            CollectionAssert.AreEquivalent(new[] { "Roles", "Menus" }, tracker.Tables.SelectMany(t => t).ToArray());
        }

        private sealed class RecordingTracker : IEntityWriteTracker
        {
            public List<IReadOnlyCollection<TableWrite>> Writes { get; } = new();

            public List<string[]> Tables { get; } = new();

            public bool SupportsPartitions => true;

            public event Action<string[]> TablesWritten;

            public event Action<IReadOnlyCollection<TableWrite>> PartitionedTablesWritten;

            public void MarkWritten(params string[] table)
            {
                Tables.Add(table);
                TablesWritten?.Invoke(table);
            }

            public void MarkWritten(IReadOnlyCollection<TableWrite> writes)
            {
                Writes.Add(writes);
                MarkWritten(writes.Select(w => w.Table).ToArray());
                PartitionedTablesWritten?.Invoke(writes);
            }

            public DateTime GetLastWrite(string table) => DateTime.MinValue;
        }

        public class PartitionContext : DbContext
        {
            public PartitionContext(DbContextOptions<PartitionContext> options) : base(options)
            {
            }

            public DbSet<TRole> Roles { get; set; }

            public DbSet<TPermission> Permissions { get; set; }

            public DbSet<TMenu> Menus { get; set; }

            public DbSet<TLink> Links { get; set; }

            public DbSet<TRoleLink> RoleLinks { get; set; }

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<TRoleLink>().HasOne(n => n.Permitted).WithMany().HasForeignKey(n => n.PermittedId).OnDelete(DeleteBehavior.Restrict);
                modelBuilder.Entity<TRoleLink>().HasOne(n => n.Permissive).WithMany().HasForeignKey(n => n.PermissiveId).OnDelete(DeleteBehavior.Restrict);
            }
        }

        public class TRole
        {
            [Key] public int Id { get; set; }
            public string Name { get; set; }
            public int TenantId { get; set; }
        }

        public class TPermission
        {
            [Key] public int Id { get; set; }
            public string Name { get; set; }
            public int? TenantId { get; set; }
        }

        public class TMenu
        {
            [Key] public int Id { get; set; }
            public string Name { get; set; }
        }

        /// <summary>
        /// Like a global menu entry pointing to a role: only the MARKED navigation counts, the menu (global) does
        /// not make the link global.
        /// </summary>
        public class TLink
        {
            [Key] public int Id { get; set; }
            public int RoleId { get; set; }
            [ForeignKey(nameof(RoleId)), WritePartitionSource] public virtual TRole Role { get; set; }
            public int MenuId { get; set; }
            [ForeignKey(nameof(MenuId))] public virtual TMenu Menu { get; set; }
        }

        public class TRoleLink
        {
            [Key] public int Id { get; set; }
            public int PermittedId { get; set; }
            [WritePartitionSource] public virtual TRole Permitted { get; set; }
            public int PermissiveId { get; set; }
            [WritePartitionSource] public virtual TRole Permissive { get; set; }
        }
    }
}
