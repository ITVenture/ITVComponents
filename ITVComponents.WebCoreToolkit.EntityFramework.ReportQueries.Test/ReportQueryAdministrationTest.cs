using ITVComponents.WebCoreToolkit.EntityFramework.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Administration;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Test
{
    /// <summary>
    /// The administration of the stored queries and the ad hoc queries
    /// </summary>
    [TestClass]
    public class ReportQueryAdministrationTest
    {
        [TestMethod]
        public async Task EverythingNeedsItsPermission()
        {
            using var host = new Host(currentTenant: 1);
            var admin = host.Admin;
            Assert.IsFalse(admin.CanView);
            Assert.IsFalse(admin.CanWrite);
            Assert.IsFalse(admin.CanRunAdHoc);
            await Assert.ThrowsExactlyAsync<UnauthorizedAccessException>(() => admin.ListAsync(null, 0, 10));
            await Assert.ThrowsExactlyAsync<UnauthorizedAccessException>(() => admin.SaveAsync(Valid("Q")));
            await Assert.ThrowsExactlyAsync<UnauthorizedAccessException>(() => admin.RunAsync(new AdHocQuery { DataSource = "Shop", QueryText = "db.Customers.ToList()" }));

            host.Access.Permissions.Add(ReportQueryPermissions.View);
            Assert.IsTrue(admin.CanView);
            Assert.AreEqual(0, (await admin.ListAsync(null, 0, 10)).TotalCount);
            await Assert.ThrowsExactlyAsync<UnauthorizedAccessException>(() => admin.SaveAsync(Valid("Q")), "view is not write");
        }

        [TestMethod]
        public async Task QueriesAreSavedListedChangedAndDeleted()
        {
            using var host = new Host(currentTenant: 1);
            host.Access.Permissions.Add(ReportQueryPermissions.Write);
            var admin = host.Admin;
            var query = Valid("Customers by age");
            query.Description = "  ";
            query.Parameters.Add(new ReportQueryEditParameter { Name = "MinAge", Type = QueryParameterTypes.Int32 });
            query.Parameters.Add(new ReportQueryEditParameter { Name = "MaxAge", Type = QueryParameterTypes.Int32, Optional = true, DefaultValue = "200" });
            query.Assignments.Add(new ReportQueryEditAssignment { TenantId = 1 });
            query.Assignments.Add(new ReportQueryEditAssignment { TenantId = 9, Inheritable = false });
            var id = await admin.SaveAsync(query);

            var page = await admin.ListAsync("age", 0, 10);
            Assert.AreEqual(1, page.TotalCount);
            Assert.AreEqual(2, page.Items[0].ParameterCount);
            Assert.AreEqual(2, page.Items[0].AssignmentCount);

            var loaded = await admin.GetAsync(id);
            Assert.IsNotNull(loaded);
            Assert.IsNull(loaded.Description, "blank becomes null");
            CollectionAssert.AreEqual(new[] { "MinAge", "MaxAge" }, loaded.Parameters.Select(n => n.Name).ToArray());
            Assert.IsFalse(loaded.Assignments.Single(n => n.TenantId == 9).Inheritable);

            // the stored query is visible to the catalog in the tree
            host.Access.CurrentTenantId = 3;
            Assert.AreEqual("Customers by age", (await host.Catalog.GetAvailableAsync()).Single().Name);

            loaded.Parameters.RemoveAt(0);
            loaded.Assignments.RemoveAll(n => n.TenantId == 1);
            loaded.Name = "Renamed";
            Assert.AreEqual(id, await admin.SaveAsync(loaded));
            var changed = await admin.GetByNameAsync("Renamed");
            Assert.IsNotNull(changed);
            Assert.AreEqual("MaxAge", changed.Parameters.Single().Name);
            Assert.AreEqual(9, changed.Assignments.Single().TenantId);
            Assert.AreEqual(0, (await host.Catalog.GetAvailableAsync()).Count, "tenant 3 lost the query with the assignment of 1");

            Assert.IsTrue(await admin.DeleteAsync(id));
            Assert.IsFalse(await admin.DeleteAsync(id));
            Assert.AreEqual(0, (await admin.ListAsync(null, 0, 10)).TotalCount);
        }

        [TestMethod]
        public async Task InvalidQueriesAreRejected()
        {
            using var host = new Host(currentTenant: 1);
            host.Access.Permissions.Add(ReportQueryPermissions.Write);
            var admin = host.Admin;
            await admin.SaveAsync(Valid("Taken"));

            await AssertRejected(admin, Valid("Taken"), "already");
            var unknown = Valid("A");
            unknown.DataSource = "Nowhere";
            await AssertRejected(admin, unknown, "Nowhere");
            var noText = Valid("B");
            noText.QueryText = " ";
            await AssertRejected(admin, noText, "empty");
            var twice = Valid("C");
            twice.Parameters.Add(new ReportQueryEditParameter { Name = "X" });
            twice.Parameters.Add(new ReportQueryEditParameter { Name = "X" });
            await AssertRejected(admin, twice, "twice");
            var badSample = Valid("D");
            badSample.SampleResult = "{ nope";
            await AssertRejected(admin, badSample, "JSON");
            var tenantTwice = Valid("E");
            tenantTwice.Assignments.Add(new ReportQueryEditAssignment { TenantId = 1 });
            tenantTwice.Assignments.Add(new ReportQueryEditAssignment { TenantId = 1 });
            await AssertRejected(admin, tenantTwice, "twice");
        }

        [TestMethod]
        public async Task AdHocQueryGivesATableAndASample()
        {
            using var host = new Host(currentTenant: 1);
            host.Access.Permissions.Add(ReportQueryPermissions.AdHoc);
            await host.SeedShopAsync();
            var result = await host.Admin.RunAsync(new AdHocQuery
            {
                DataSource = "Shop",
                QueryText = "db.Customers.Where(c => c.Age >= MinAge).OrderBy(c => c.Name).Select(c => new { c.Name, c.Age, Tags = new[] { 1, 2 } }).ToList()",
                Parameters = { new ReportQueryEditParameter { Name = "MinAge", Type = QueryParameterTypes.Int32 } },
                Arguments = { ["MinAge"] = "30" }
            });

            CollectionAssert.AreEqual(new[] { "Name", "Age", "Tags" }, result.Columns.ToArray());
            CollectionAssert.AreEqual(new[] { "Beat", "Cora" }, result.Rows.Select(n => (string)n["Name"]!).ToArray());
            Assert.AreEqual(41, result.Rows[0]["Age"]);
            Assert.AreEqual("[2]", result.Rows[0]["Tags"]);
            Assert.IsFalse(result.Truncated);
            StringAssert.Contains(result.SampleResult, "\"Beat\"");
        }

        [TestMethod]
        public async Task AdHocQueryStopsAtMaxRows()
        {
            using var host = new Host(currentTenant: 1);
            host.Access.Permissions.Add(ReportQueryPermissions.AdHoc);
            await host.SeedShopAsync();
            var result = await host.Admin.RunAsync(new AdHocQuery { DataSource = "Shop", QueryText = "db.Customers.OrderBy(c => c.Name).ToList()", MaxRows = 2 });

            Assert.AreEqual(2, result.Rows.Count);
            Assert.IsTrue(result.Truncated);
            CollectionAssert.AreEqual(new[] { "CustomerId", "Name", "Age" }, result.Columns.ToArray());
        }

        [TestMethod]
        public async Task AdHocErrorsAreReported()
        {
            using var host = new Host(currentTenant: 1);
            host.Access.Permissions.Add(ReportQueryPermissions.AdHoc);
            await Assert.ThrowsExactlyAsync<ReportQueryException>(() => host.Admin.RunAsync(new AdHocQuery { DataSource = "Nowhere", QueryText = "1" }));
            await Assert.ThrowsExactlyAsync<ReportQueryException>(() => host.Admin.RunAsync(new AdHocQuery { DataSource = "Shop", QueryText = " " }));
        }

        [TestMethod]
        public void DataSourcesAndTenantsAreListed()
        {
            using var host = new Host(currentTenant: 1, services => services.AddSingleton<IAllTenantsReader>(new FakeTenants()));
            host.Access.Permissions.Add(ReportQueryPermissions.View);
            CollectionAssert.AreEqual(new[] { "Shop" }, host.Admin.GetDataSources().ToArray());
            Assert.IsFalse(host.Admin.AcceptsAnyDataSource);
            CollectionAssert.AreEqual(new[] { "alpha", "Beta" }, host.Admin.GetTenants().Select(n => n.Name).ToArray());

            using var withoutReader = new Host(currentTenant: 1);
            withoutReader.Access.Permissions.Add(ReportQueryPermissions.View);
            Assert.AreEqual(0, withoutReader.Admin.GetTenants().Count);
        }

        private static async Task AssertRejected(IReportQueryAdministration admin, ReportQueryEdit query, string part)
        {
            var ex = await Assert.ThrowsExactlyAsync<ReportQueryException>(() => admin.SaveAsync(query));
            StringAssert.Contains(ex.Message, part);
        }

        private static ReportQueryEdit Valid(string name) => new() { Name = name, DataSource = "Shop", QueryText = "db.Customers.ToList()" };

        private sealed class FakeTenants : IAllTenantsReader
        {
            public IReadOnlyList<TenantIdentity> ReadAllTenants() => new[] { new TenantIdentity(2, "Beta"), new TenantIdentity(1, "alpha", 2) };
        }
    }
}
