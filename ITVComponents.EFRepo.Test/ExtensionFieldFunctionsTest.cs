using System;
using System.Linq;
using ITVComponents.EFRepo.ExtensionFields;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.EFRepo.Test
{
    [TestClass]
    public class ExtensionFieldFunctionsTest
    {
        private const string Row1 = "{\"Color\":\"blue\",\"Discount\":\"7.5\",\"Vip\":\"true\",\"Since\":\"2020-05-01\",\"Seen\":\"2021-02-03T04:05:06\",\"Tags\":\"[\\\"a\\\",\\\"b \\\\\\\"q\\\\\\\"\\\"]\"}";
        private const string Row2 = "{\"Discount\":\"abc\",\"Vip\":\"maybe\",\"Since\":\"soon\",\"Tags\":\"a\"}";

        [TestMethod]
        public void InMemoryAnswers()
        {
            Assert.AreEqual("blue", ExtensionFieldFunctions.Text(Row1, "Color"));
            Assert.IsNull(ExtensionFieldFunctions.Text(Row1, "color"), "names are case-sensitive, like the JSON path");
            Assert.AreEqual(7.5m, ExtensionFieldFunctions.Number(Row1, "Discount"));
            Assert.IsTrue(ExtensionFieldFunctions.Boolean(Row1, "Vip"));
            Assert.AreEqual(new DateTime(2020, 5, 1), ExtensionFieldFunctions.Date(Row1, "Since"));
            Assert.AreEqual(new DateTime(2021, 2, 3, 4, 5, 6), ExtensionFieldFunctions.Date(Row1, "Seen"));
            Assert.IsTrue(ExtensionFieldFunctions.HasChoice(Row1, "Tags", "a"));
            Assert.IsTrue(ExtensionFieldFunctions.HasChoice(Row1, "Tags", "b \"q\""));
            Assert.IsFalse(ExtensionFieldFunctions.HasChoice(Row1, "Tags", "c"));

            Assert.IsNull(ExtensionFieldFunctions.Number(Row2, "Discount"));
            Assert.IsNull(ExtensionFieldFunctions.Boolean(Row2, "Vip"));
            Assert.IsNull(ExtensionFieldFunctions.Date(Row2, "Since"));
            Assert.IsFalse(ExtensionFieldFunctions.HasChoice(Row2, "Tags", "a"), "a single choice is no list");

            Assert.IsNull(ExtensionFieldFunctions.Text("{ broken", "Color"));
            Assert.IsNull(ExtensionFieldFunctions.Text(null, "Color"));
            Assert.IsFalse(ExtensionFieldFunctions.HasChoice(null, "Tags", "a"));
            Assert.AreEqual("[\"abc\",\"maybe\",\"soon\",\"a\"]", ExtensionFieldFunctions.ValuesText(Row2));
            Assert.IsNull(ExtensionFieldFunctions.ValuesText("[]"));
        }

        [TestMethod]
        public void PostgreSqlTranslationOfAJsonbColumn()
        {
            using var db = new PgJsonbContext();
            var sql = Query(db).ToQueryString();
            StringAssert.Contains(sql, "jsonb_extract_path_text(c.\"CustomFields\", 'Discount')");
            StringAssert.Contains(sql, "pg_input_is_valid(");
            StringAssert.Contains(sql, "::numeric");
            StringAssert.Contains(sql, "::boolean");
            StringAssert.Contains(sql, "'Since')::timestamp");
            StringAssert.Contains(sql, "jsonb_exists(");
            StringAssert.Contains(sql, "COALESCE(");
            Assert.DoesNotContain("c.\"CustomFields\"::jsonb", sql, "a jsonb column is used as it is");

            var search = db.Customers.Where(c => EF.Functions.ILike(ExtensionFieldFunctions.ValuesText(c.CustomFields), "%blue%")).ToQueryString();
            StringAssert.Contains(search, "jsonb_path_query_array(c.\"CustomFields\", '$.*')::text");
        }

        [TestMethod]
        public void PostgreSqlTranslationOfATextColumnChecksTheJsonFirst()
        {
            using var db = new PgTextContext();
            var sql = db.Customers.Select(c => ExtensionFieldFunctions.Text(c.CustomFields, "Color")).ToQueryString();
            StringAssert.Contains(sql, "pg_input_is_valid(c.\"CustomFields\", 'jsonb')");
            StringAssert.Contains(sql, "c.\"CustomFields\"::jsonb");
        }

        [TestMethod]
        public void SqlServerTranslation()
        {
            using var db = new SqlServerContext();
            var sql = Query(db).ToQueryString();
            StringAssert.Contains(sql, "ISJSON([c].[CustomFields]) = 1");
            StringAssert.Contains(sql, "JSON_VALUE([c].[CustomFields], '$.\"Discount\"')");
            StringAssert.Contains(sql, "TRY_CONVERT(decimal(38,10), ");
            StringAssert.Contains(sql, "TRY_CONVERT(bit, ");
            StringAssert.Contains(sql, "TRY_CONVERT(datetime2, ");
            StringAssert.Contains(sql, "CHARINDEX(");

            var name = "Color";
            var byParameter = db.Customers.Select(c => ExtensionFieldFunctions.Text(c.CustomFields, name)).ToQueryString();
            StringAssert.Contains(byParameter, "CONCAT('$.\"', @");

            Assert.ThrowsExactly<InvalidOperationException>(() => db.Customers.Select(c => ExtensionFieldFunctions.ValuesText(c.CustomFields)).ToQueryString());
        }

        [TestMethod]
        public void InvalidConstantNamesAreRefused()
        {
            using var db = new SqlServerContext();
            var ex = Assert.ThrowsExactly<InvalidOperationException>(() => db.Customers.Select(c => ExtensionFieldFunctions.Text(c.CustomFields, "a'; drop")).ToQueryString());
            StringAssert.Contains(ex.Message, "no valid extension field name");
        }

        /// <summary>Runs the SQL Server translation for real on LocalDB (no database is created: the rows come from a SELECT).</summary>
        [TestMethod]
        public void SqlServerExecution()
        {
            using var db = new SqlServerLiveContext();
            try
            {
                db.Database.OpenConnection();
            }
            catch (SqlException ex)
            {
                Assert.Inconclusive($"LocalDB is not available: {ex.Message}");
            }

            var rows = db.Customers.OrderBy(c => c.Id).Select(c => new
            {
                c.Id,
                Color = ExtensionFieldFunctions.Text(c.CustomFields, "Color"),
                Discount = ExtensionFieldFunctions.Number(c.CustomFields, "Discount"),
                Vip = ExtensionFieldFunctions.Boolean(c.CustomFields, "Vip"),
                Since = ExtensionFieldFunctions.Date(c.CustomFields, "Since"),
                Seen = ExtensionFieldFunctions.Date(c.CustomFields, "Seen"),
                TagA = ExtensionFieldFunctions.HasChoice(c.CustomFields, "Tags", "a"),
                TagQ = ExtensionFieldFunctions.HasChoice(c.CustomFields, "Tags", "b \"q\""),
                TagC = ExtensionFieldFunctions.HasChoice(c.CustomFields, "Tags", "c")
            }).ToList();

            Assert.HasCount(4, rows);
            Assert.AreEqual("blue", rows[0].Color);
            Assert.AreEqual(7.5m, rows[0].Discount);
            Assert.IsTrue(rows[0].Vip);
            Assert.AreEqual(new DateTime(2020, 5, 1), rows[0].Since);
            Assert.AreEqual(new DateTime(2021, 2, 3, 4, 5, 6), rows[0].Seen);
            Assert.IsTrue(rows[0].TagA);
            Assert.IsTrue(rows[0].TagQ);
            Assert.IsFalse(rows[0].TagC);
            for (var i = 1; i < 4; i++)
            {
                Assert.IsNull(rows[i].Color, $"row {i + 1}");
                Assert.IsNull(rows[i].Discount, $"row {i + 1}");
                Assert.IsNull(rows[i].Vip, $"row {i + 1}");
                Assert.IsNull(rows[i].Since, $"row {i + 1}");
                Assert.IsFalse(rows[i].TagA, $"row {i + 1}");
            }

            var filtered = db.Customers.Where(c => ExtensionFieldFunctions.Number(c.CustomFields, "Discount") > 5 && ExtensionFieldFunctions.HasChoice(c.CustomFields, "Tags", "b"))
                .Select(c => c.Id).ToList();
            Assert.IsEmpty(filtered, "\"b\" is no choice of row 1, \"b \\\"q\\\"\" is");
            filtered = db.Customers.Where(c => ExtensionFieldFunctions.Number(c.CustomFields, "Discount") > 5 && ExtensionFieldFunctions.HasChoice(c.CustomFields, "Tags", "a"))
                .Select(c => c.Id).ToList();
            CollectionAssert.AreEqual(new[] { 1 }, filtered);
        }

        private static IQueryable<object> Query(FieldsContext db)
            => db.Customers
                .Where(c => ExtensionFieldFunctions.Number(c.CustomFields, "Discount") > 5 && ExtensionFieldFunctions.HasChoice(c.CustomFields, "Tags", "a"))
                .Select(c => (object)new
                {
                    Vip = ExtensionFieldFunctions.Boolean(c.CustomFields, "Vip"),
                    Since = ExtensionFieldFunctions.Date(c.CustomFields, "Since")
                });

        public class Customer
        {
            public int Id { get; set; }

            public string CustomFields { get; set; }
        }

        public abstract class FieldsContext : DbContext
        {
            public DbSet<Customer> Customers { get; set; }

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                ConfigureCustomer(modelBuilder);
                modelBuilder.UseExtensionFieldFunctions(this);
            }

            protected virtual void ConfigureCustomer(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<Customer>().ToTable("Customers");
            }
        }

        private sealed class PgJsonbContext : FieldsContext
        {
            protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
                => optionsBuilder.UseNpgsql("Host=localhost;Database=none;Username=none;Password=none");

            protected override void ConfigureCustomer(ModelBuilder modelBuilder)
                => modelBuilder.Entity<Customer>().ToTable("Customers").Property(c => c.CustomFields).HasColumnType("jsonb");
        }

        private sealed class PgTextContext : FieldsContext
        {
            protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
                => optionsBuilder.UseNpgsql("Host=localhost;Database=none;Username=none;Password=none");
        }

        private sealed class SqlServerContext : FieldsContext
        {
            protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
                => optionsBuilder.UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=none;Integrated Security=true");
        }

        private sealed class SqlServerLiveContext : FieldsContext
        {
            protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
                => optionsBuilder.UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=master;Integrated Security=true;TrustServerCertificate=true;Connect Timeout=10");

            protected override void ConfigureCustomer(ModelBuilder modelBuilder)
            {
                // ToSqlQuery runs string.Format over the text: braces of the JSON doubled
                string Quote(string text) => text == null ? "NULL" : $"N'{text.Replace("'", "''").Replace("{", "{{").Replace("}", "}}")}'";
                modelBuilder.Entity<Customer>().ToSqlQuery(
                    $"SELECT 1 AS Id, {Quote(Row1)} AS CustomFields UNION ALL SELECT 2, {Quote(Row2)} UNION ALL SELECT 3, N'not json' UNION ALL SELECT 4, NULL");
            }
        }
    }
}
