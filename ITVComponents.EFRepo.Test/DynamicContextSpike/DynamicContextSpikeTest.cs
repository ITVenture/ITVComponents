using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using ITVComponents.EFRepo.DynamicData;
using ITVComponents.EFRepo.PostgreSql;
using ITVComponents.EFRepo.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.Conventions;

namespace ITVComponents.EFRepo.Test.DynamicContextSpike
{
    /// <summary>
    /// Spike: property-bag entities in a model built outside of the context (UseModel), read + write, tenant filter, read-only bound tables,
    /// and whether discarded models are released again.
    /// Reference for the planned dynamic context (see plan: dynamic tables in the query module). Needs SQL Server LocalDB; the
    /// PostgreSQL roundtrip needs a server on localhost:5434 (user/password test), e.g.
    /// <c>docker run -d --name itv-dynctx-spike-pg -e POSTGRES_USER=test -e POSTGRES_PASSWORD=test -e POSTGRES_DB=DynamicContextSpike -p 5434:5432 postgres:17-alpine</c>
    /// </summary>
    [TestClass]
    [TestCategory("DatabaseSpike")]
    public class DynamicContextSpikeTest
    {
        private const string ConnectionString = "Server=(localdb)\\mssqllocaldb;Database=DynamicContextSpike;Trusted_Connection=True;";
        // translation only, no connection is opened
        private const string PgConnectionString = "Host=localhost;Database=DynamicContextSpike;Username=test;Password=test";

        private static List<SpikeTableMap> tables;

        [ClassInitialize]
        public static void Setup(TestContext ctx)
        {
            using var admin = new DbContext(new DbContextOptionsBuilder().UseSqlServer(ConnectionString).Options);
            admin.Database.EnsureDeleted();
            admin.Database.EnsureCreated();
            admin.Database.ExecuteSqlRaw("CREATE SCHEMA dyn");
            admin.Database.ExecuteSqlRaw(@"CREATE TABLE dbo.Workflows (Id int identity primary key, Title nvarchar(100) not null, TenantId nvarchar(50) not null);
CREATE TABLE dyn.TA_kunden_1a2b3c4d (Id int identity primary key, Name nvarchar(100) not null, Age int null, WorkflowId int null, Created datetime2 not null);
CREATE TABLE dyn.T_notizen_9f8e7d6c (Id int identity primary key, TenantId nvarchar(50) not null, Note nvarchar(200) null);
INSERT INTO dbo.Workflows (Title, TenantId) VALUES ('WF-A', 'A'), ('WF-B', 'B');");

            var adapter = new SqlDynamicDataAdapter(admin);
            tables = new List<SpikeTableMap>
            {
                Describe(adapter, "Kunden", "dyn", "TA_kunden_1a2b3c4d"),
                Describe(adapter, "Notizen", "dyn", "T_notizen_9f8e7d6c", tenantColumn: "TenantId"),
                Describe(adapter, "Workflows", "dbo", "Workflows", readOnly: true, tenantColumn: "TenantId")
            };
        }

        [TestMethod]
        public void OwnTableReadWriteRoundtrip()
        {
            var model = SpikeDynamicModel.Build(SqlServerConventionSetBuilder.CreateModelBuilder(), tables);
            using (var ctx = CreateContext(model, "A"))
            {
                var rows = ctx.Rows("Kunden");
                var a = new Dictionary<string, object> { ["Name"] = "Anna", ["Age"] = 25, ["Created"] = DateTime.UtcNow };
                var b = new Dictionary<string, object> { ["Name"] = "Beat", ["Age"] = 41, ["Created"] = DateTime.UtcNow };
                var c = new Dictionary<string, object> { ["Name"] = "Cora", ["Age"] = null, ["Created"] = DateTime.UtcNow };
                rows.AddRange(a, b, c);
                ctx.SaveChanges();
                Assert.IsTrue((int)a["Id"] > 0, "identity came back");
                Assert.AreNotEqual(a["Id"], b["Id"]);
            }

            using (var ctx = CreateContext(model, "A"))
            {
                var query = ctx.Table("Kunden").Where(r => (int?)r["Age"] > 30);
                Console.WriteLine(query.ToQueryString());
                Assert.AreEqual("Beat", (string)query.Single()["Name"]);
                Assert.AreEqual(2, ctx.Table("Kunden").Count(r => EF.Property<int?>(r, "Age") != null));

                var beat = ctx.Rows("Kunden").Single(r => EF.Property<string>(r, "Name") == "Beat");
                beat["Age"] = 42;
                var cora = ctx.Rows("Kunden").Single(r => EF.Property<string>(r, "Name") == "Cora");
                ctx.Rows("Kunden").Remove(cora);
                ctx.SaveChanges();
            }

            using (var ctx = CreateContext(model, "A"))
            {
                Assert.AreEqual(42, ctx.Table("Kunden").Where(r => (string)r["Name"] == "Beat").Select(r => (int?)r["Age"]).Single());
                Assert.IsFalse(ctx.Table("Kunden").Any(r => (string)r["Name"] == "Cora"));
            }
        }

        [TestMethod]
        public void BoundTableIsFilteredJoinableAndReadOnly()
        {
            var model = SpikeDynamicModel.Build(SqlServerConventionSetBuilder.CreateModelBuilder(), tables);
            using (var ctx = CreateContext(model, "A"))
            {
                var wf = ctx.Table("Workflows").Single();
                Assert.AreEqual("WF-A", wf["Title"]);
                ctx.Rows("Kunden").Add(new Dictionary<string, object> { ["Name"] = "Dora", ["Created"] = DateTime.UtcNow, ["WorkflowId"] = wf["Id"] });
                ctx.SaveChanges();
                var join = from k in ctx.Table("Kunden")
                    join w in ctx.Table("Workflows") on EF.Property<int?>(k, "WorkflowId") equals EF.Property<int?>(w, "Id")
                    select new { Name = EF.Property<string>(k, "Name"), Workflow = EF.Property<string>(w, "Title") };
                Console.WriteLine(join.ToQueryString());
                var hit = join.Single();
                Assert.AreEqual("Dora", hit.Name);
                Assert.AreEqual("WF-A", hit.Workflow);

                wf["Title"] = "changed";
                Assert.ThrowsExactly<InvalidOperationException>(() => ctx.SaveChanges());
            }

            using (var ctx = CreateContext(model, "B"))
            {
                Assert.AreEqual("WF-B", ctx.Table("Workflows").Single()["Title"]);
                // tenant B can not see A's workflow, so the join is empty although the row of Kunden exists (Kunden is not tenant-filtered here)
                Assert.AreEqual(0, (from k in ctx.Table("Kunden")
                    join w in ctx.Table("Workflows") on EF.Property<int?>(k, "WorkflowId") equals EF.Property<int?>(w, "Id")
                    select k).Count());
            }
        }

        [TestMethod]
        public void SharedTableSetsAndFiltersTenant()
        {
            var model = SpikeDynamicModel.Build(SqlServerConventionSetBuilder.CreateModelBuilder(), tables);
            using (var ctx = CreateContext(model, "A"))
            {
                ctx.Rows("Notizen").Add(new Dictionary<string, object> { ["Note"] = "von A", ["TenantId"] = "B" });
                ctx.SaveChanges();
            }

            using (var ctx = CreateContext(model, "B"))
            {
                ctx.Rows("Notizen").Add(new Dictionary<string, object> { ["Note"] = "von B" });
                ctx.SaveChanges();
                Assert.AreEqual("von B", ctx.Table("Notizen").Single()["Note"]);
            }

            using (var ctx = CreateContext(model, "A"))
            {
                var mine = ctx.Rows("Notizen").Single(r => (string)r["Note"] == "von A");
                Assert.AreEqual("von A", mine["Note"]);
                Assert.AreEqual("A", mine["TenantId"], "tenant is set by the context, not by the caller");
                mine["TenantId"] = "B";
                Assert.ThrowsExactly<InvalidOperationException>(() => ctx.SaveChanges());
            }
        }

        [TestMethod]
        public void DiscardedModelsAreReleasedWithDefaultCaches()
        {
            var alive = RunModels(40, null);
            Console.WriteLine($"default caches: {alive} of 40 models still alive");
            Assert.AreEqual(0, alive, $"{alive} of 40 models were kept alive");
        }

        [TestMethod]
        public void DiscardedModelsAreReleasedWithOwnMemoryCache()
        {
            using var cache = new MemoryCache(new MemoryCacheOptions());
            var alive = RunModels(40, cache);
            Console.WriteLine($"own cache before compact: {alive} of 40 models still alive");
            cache.Compact(1.0);
            var afterCompact = CountAlive();
            Console.WriteLine($"own cache after compact: {afterCompact} of 40 models still alive");
            Assert.IsTrue(afterCompact <= 1, $"{afterCompact} models alive");
        }

        [TestMethod]
        public void ManyModelsOnOwnCacheKeepOnlyTheFirst()
        {
            using var cache = new MemoryCache(new MemoryCacheOptions());
            var alive = RunModels(40, cache);
            var second = RunModels(40, cache);
            Console.WriteLine($"own cache, second batch on the same cache: {second} of 40 alive");
            Assert.AreEqual(0, second, "a second batch on an existing service provider must not pin any model");
        }

        [TestMethod]
        public void ModelBuildTiming()
        {
            var synthetic = Enumerable.Range(0, 50).Select(t => new SpikeTableMap
            {
                LogicalName = $"Table{t}", Schema = "dyn", PhysicalName = $"T_table{t}",
                Columns = Enumerable.Range(0, 15).Select(c => Col($"Col{c}", c == 0 ? typeof(int) : c % 2 == 0 ? typeof(string) : typeof(decimal), c, c == 0, c == 0, c != 0)).ToList()
            }).ToList();
            SpikeDynamicModel.Build(SqlServerConventionSetBuilder.CreateModelBuilder(), synthetic.Take(1));
            var sw = Stopwatch.StartNew();
            var model = SpikeDynamicModel.Build(SqlServerConventionSetBuilder.CreateModelBuilder(), synthetic);
            sw.Stop();
            var swCtx = Stopwatch.StartNew();
            using (var ctx = CreateContext(model, "A"))
            {
                Console.WriteLine(ctx.Table("Table7").Where(r => (decimal?)r["Col3"] > 1).ToQueryString());
            }

            swCtx.Stop();
            Console.WriteLine($"build 50x15: {sw.ElapsedMilliseconds} ms, first context + query translation: {swCtx.ElapsedMilliseconds} ms");
        }

        [TestMethod]
        public void PostgreSqlTranslatesTheSameModel()
        {
            var pgTables = new List<SpikeTableMap>
            {
                new() { LogicalName = "Kunden", Schema = "dyn", PhysicalName = "ta_kunden_1a2b3c4d", Columns = new List<TableColumnDefinition>
                {
                    Col("Id", typeof(int), 0, true, true, false), Col("Name", typeof(string), 1, false, false, false), Col("Age", typeof(int), 2, false, false, true), Col("WorkflowId", typeof(int), 3, false, false, true)
                } },
                new() { LogicalName = "Workflows", Schema = "public", PhysicalName = "Workflows", ReadOnly = true, TenantColumn = "TenantId", Columns = new List<TableColumnDefinition>
                {
                    Col("Id", typeof(int), 0, true, true, false), Col("Title", typeof(string), 1, false, false, false), Col("TenantId", typeof(string), 2, false, false, false)
                } }
            };
            var model = SpikeDynamicModel.Build(NpgsqlConventionSetBuilder.CreateModelBuilder(), pgTables);
            var options = new DbContextOptionsBuilder().UseNpgsql(PgConnectionString).UseModel(model).Options;
            using var ctx = new SpikeDynamicContext(options, "A");
            var join = from k in ctx.Table("Kunden")
                join w in ctx.Table("Workflows") on EF.Property<int?>(k, "WorkflowId") equals EF.Property<int?>(w, "Id")
                where (int?)k["Age"] > 30
                select new { Name = EF.Property<string>(k, "Name"), Workflow = EF.Property<string>(w, "Title") };
            var sql = join.ToQueryString();
            Console.WriteLine(sql);
            StringAssert.Contains(sql, "dyn.ta_kunden_1a2b3c4d");
            StringAssert.Contains(sql, "\"TenantId\"");
        }

        [TestMethod]
        public void PostgreSqlRoundtrip()
        {
            const string cs = "Host=localhost;Port=5434;Database=DynamicContextSpike;Username=test;Password=test";
            if (!PgReachable())
            {
                Assert.Inconclusive("PostgreSQL on localhost:5434 is not reachable, roundtrip skipped.");
            }

            using var admin = new DbContext(new DbContextOptionsBuilder().UseNpgsql(cs).Options);
            admin.Database.ExecuteSqlRaw(@"DROP SCHEMA IF EXISTS dyn CASCADE; DROP TABLE IF EXISTS public.""Workflows"";
CREATE SCHEMA dyn;
CREATE TABLE public.""Workflows"" (""Id"" int generated by default as identity primary key, ""Title"" varchar(100) not null, ""TenantId"" varchar(50) not null);
CREATE TABLE dyn.ta_kunden_1a2b3c4d (""Id"" int generated by default as identity primary key, ""Name"" varchar(100) not null, ""Age"" int null, ""WorkflowId"" int null, ""Created"" timestamptz not null);
CREATE TABLE dyn.t_notizen_9f8e7d6c (""Id"" int generated by default as identity primary key, ""TenantId"" varchar(50) not null, ""Note"" varchar(200) null);
INSERT INTO public.""Workflows"" (""Title"", ""TenantId"") VALUES ('WF-A', 'A'), ('WF-B', 'B');");
            var adapter = new PostgreSqlDynamicDataAdapter(admin);
            var pgTables = new List<SpikeTableMap>
            {
                new() { LogicalName = "Kunden", Schema = "dyn", PhysicalName = "ta_kunden_1a2b3c4d", Columns = adapter.DescribeTable("dyn.ta_kunden_1a2b3c4d", false, out _) },
                new() { LogicalName = "Notizen", Schema = "dyn", PhysicalName = "t_notizen_9f8e7d6c", TenantColumn = "TenantId", Columns = adapter.DescribeTable("dyn.t_notizen_9f8e7d6c", false, out _) },
                new() { LogicalName = "Workflows", Schema = "public", PhysicalName = "Workflows", ReadOnly = true, TenantColumn = "TenantId", Columns = adapter.DescribeTable("public.Workflows", false, out _) }
            };
            foreach (var t in pgTables)
            {
                Console.WriteLine($"{t.LogicalName}: {string.Join(", ", t.Columns.Select(c => $"{c.ColumnName} {c.DataType}({c.DataLength}) {c.Type?.ManagedType?.Name} pk={c.IsPrimaryKey} id={c.IsIdentity} null={c.Nullable}"))}");
            }

            var model = SpikeDynamicModel.Build(NpgsqlConventionSetBuilder.CreateModelBuilder(), pgTables);
            SpikeDynamicContext Ctx(string tenant) => new(new DbContextOptionsBuilder().UseNpgsql(cs).UseModel(model).Options, tenant);
            using (var ctx = Ctx("A"))
            {
                var wf = ctx.Table("Workflows").Single();
                Assert.AreEqual("WF-A", wf["Title"]);
                var a = new Dictionary<string, object> { ["Name"] = "Anna", ["Age"] = 25, ["Created"] = DateTime.UtcNow, ["WorkflowId"] = wf["Id"] };
                var b = new Dictionary<string, object> { ["Name"] = "Beat", ["Age"] = 41, ["Created"] = DateTime.UtcNow };
                ctx.Rows("Kunden").AddRange(a, b);
                ctx.Rows("Notizen").Add(new Dictionary<string, object> { ["Note"] = "von A", ["TenantId"] = "B" });
                ctx.SaveChanges();
                Assert.IsTrue((int)a["Id"] > 0 && !Equals(a["Id"], b["Id"]), "identity came back");
            }

            using (var ctx = Ctx("A"))
            {
                Assert.AreEqual("Beat", (string)ctx.Table("Kunden").Single(r => (int?)r["Age"] > 30)["Name"]);
                var join = from k in ctx.Table("Kunden")
                    join w in ctx.Table("Workflows") on EF.Property<int?>(k, "WorkflowId") equals EF.Property<int?>(w, "Id")
                    select new { Name = EF.Property<string>(k, "Name"), Workflow = EF.Property<string>(w, "Title") };
                Console.WriteLine(join.ToQueryString());
                var hit = join.Single();
                Assert.AreEqual("Anna", hit.Name);
                Assert.AreEqual("WF-A", hit.Workflow);
                var beat = ctx.Rows("Kunden").Single(r => EF.Property<string>(r, "Name") == "Beat");
                beat["Age"] = 42;
                var note = ctx.Rows("Notizen").Single();
                Assert.AreEqual("A", note["TenantId"]);
                ctx.SaveChanges();
                ctx.Rows("Kunden").Remove(beat);
                ctx.SaveChanges();
                Assert.AreEqual(1, ctx.Table("Kunden").Count());
            }

            using (var ctx = Ctx("B"))
            {
                Assert.AreEqual(0, ctx.Table("Notizen").Count());
                Assert.AreEqual("WF-B", ctx.Table("Workflows").Single()["Title"]);
                var wf = ctx.Rows("Workflows").Single();
                wf["Title"] = "changed";
                Assert.ThrowsExactly<InvalidOperationException>(() => ctx.SaveChanges());
            }
        }

        private static int RunModels(int count, IMemoryCache cache)
        {
            weakModels.Clear();
            for (var i = 0; i < count; i++)
            {
                RunOneModel(i, cache);
            }

            return CountAlive();
        }

        private static readonly List<WeakReference> weakModels = new();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunOneModel(int i, IMemoryCache cache)
        {
            var model = SpikeDynamicModel.Build(SqlServerConventionSetBuilder.CreateModelBuilder(), tables);
            weakModels.Add(new WeakReference(model));
            var builder = new DbContextOptionsBuilder().UseSqlServer(ConnectionString).UseModel(model)
                .ConfigureWarnings(w => w.Throw(CoreEventId.ManyServiceProvidersCreatedWarning));
            if (cache != null)
            {
                builder.UseMemoryCache(cache);
            }

            using var ctx = new SpikeDynamicContext(builder.Options, "A");
            // a query per model so the compiled-query cache gets an entry that references the model
            ctx.Table("Kunden").Where(r => (int?)r["Age"] > i).ToList();
            ctx.Table("Workflows").Count();
            ctx.Rows("Notizen").Add(new Dictionary<string, object> { ["Note"] = $"loop {i}" });
            ctx.SaveChanges();
        }

        private static int CountAlive()
        {
            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            var alive = weakModels.Select((n, i) => (n, i)).Where(n => n.n.IsAlive).Select(n => n.i).ToArray();
            Console.WriteLine($"alive model indexes: [{string.Join(", ", alive)}]");
            return alive.Length;
        }

        private static SpikeDynamicContext CreateContext(IModel model, string tenant)
        {
            var options = new DbContextOptionsBuilder().UseSqlServer(ConnectionString).UseModel(model).Options;
            return new SpikeDynamicContext(options, tenant);
        }

        private static SpikeTableMap Describe(SqlDynamicDataAdapter adapter, string logical, string schema, string physical, bool readOnly = false, string tenantColumn = null)
        {
            return new SpikeTableMap
            {
                LogicalName = logical, Schema = schema, PhysicalName = physical, ReadOnly = readOnly, TenantColumn = tenantColumn,
                Columns = adapter.DescribeTable($"{schema}.{physical}", false, out _)
            };
        }

        private static bool PgReachable()
        {
            using var client = new TcpClient();
            var connect = client.ConnectAsync("localhost", 5434);
            return Task.WhenAny(connect, Task.Delay(500)).Result == connect && connect.IsCompletedSuccessfully;
        }

        private static TableColumnDefinition Col(string name, Type type, int position, bool pk, bool identity, bool nullable)
        {
            return new TableColumnDefinition
            {
                ColumnName = name, Position = position, IsPrimaryKey = pk, IsIdentity = identity, Nullable = nullable,
                Type = new DynamicDataColumnType { ManagedType = type }
            };
        }
    }
}
