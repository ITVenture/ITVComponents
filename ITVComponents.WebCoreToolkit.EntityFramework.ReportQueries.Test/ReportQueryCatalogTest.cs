using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Globalization;
using ITVComponents.Reporting.Execution;
using ITVComponents.Reporting.Layout;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Model.Elements;
using ITVComponents.WebCoreToolkit.EntityFramework.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Abstractions;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Extensions;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Reporting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Test
{
    /// <summary>
    /// Tree: 1 (root) -> 2 (child) -> 3 (grandchild); 9 stands alone
    /// </summary>
    [TestClass]
    public class ReportQueryCatalogTest
    {
        [TestMethod]
        public async Task DirectAssignmentIsVisible()
        {
            using var host = new Host(currentTenant: 9);
            await host.AddQueryAsync("Own", assignTo: (9, false));
            await host.AddQueryAsync("Foreign", assignTo: (1, true));

            CollectionAssert.AreEqual(new[] { "Own" }, await host.AvailableAsync());
        }

        [TestMethod]
        public async Task InheritableAssignmentReachesAllDescendants()
        {
            using var host = new Host(currentTenant: 3);
            await host.AddQueryAsync("FromRoot", assignTo: (1, true));
            await host.AddQueryAsync("FromRootNotInherited", assignTo: (1, false));
            await host.AddQueryAsync("FromChild", assignTo: (2, true));

            CollectionAssert.AreEqual(new[] { "FromChild", "FromRoot" }, await host.AvailableAsync());
        }

        [TestMethod]
        public async Task FeatureIsCheckedForTheUsingTenant()
        {
            using var host = new Host(currentTenant: 3);
            await host.AddQueryAsync("Gated", assignTo: (1, true), feature: "Reporting.Pro");
            Assert.AreEqual(0, (await host.AvailableAsync()).Length, "the grandchild lacks the feature");
            Assert.IsNull(await host.Catalog.GetAsync("Gated"));
            await Assert.ThrowsExactlyAsync<ReportQueryException>(() => host.Catalog.ExecuteAsync("Gated", new Dictionary<string, object?>()));

            host.Access.Features.Add("Reporting.Pro");
            CollectionAssert.AreEqual(new[] { "Gated" }, await host.AvailableAsync());
        }

        [TestMethod]
        public async Task PermissionIsCheckedForTheUser()
        {
            using var host = new Host(currentTenant: 1);
            await host.AddQueryAsync("Secret", assignTo: (1, true), permission: "Reports.Secret");
            await host.AddQueryAsync("Open", assignTo: (1, true));
            CollectionAssert.AreEqual(new[] { "Open" }, await host.AvailableAsync());

            host.Access.Permissions.Add("Reports.Secret");
            CollectionAssert.AreEqual(new[] { "Open", "Secret" }, await host.AvailableAsync());
        }

        [TestMethod]
        public async Task WithoutTenantNothingIsAvailable()
        {
            using var host = new Host(currentTenant: null);
            await host.AddQueryAsync("Any", assignTo: (1, true));
            Assert.AreEqual(0, (await host.AvailableAsync()).Length);
        }

        [TestMethod]
        public async Task ParametersComeInTheirOrder()
        {
            using var host = new Host(currentTenant: 1);
            await host.AddQueryAsync("WithParams", assignTo: (1, true), parameters: new[]
            {
                new ReportQueryParameter { ParameterName = "To", ParameterType = QueryParameterTypes.DateTime, SortOrder = 2, Optional = true },
                new ReportQueryParameter { ParameterName = "From", ParameterType = QueryParameterTypes.DateTime, SortOrder = 1 }
            });
            var info = await host.Catalog.GetAsync("WithParams");
            Assert.IsNotNull(info);
            CollectionAssert.AreEqual(new[] { "From", "To" }, info.Parameters.Select(n => n.Name).ToArray());
            Assert.IsTrue(info.Parameters[1].Optional);
        }

        [TestMethod]
        public async Task LinqQueryRunsWithConvertedArguments()
        {
            using var host = new Host(currentTenant: 2);
            await host.SeedShopAsync();
            await host.AddQueryAsync("Customers", assignTo: (1, true), text: "db.Customers.Where(c => c.Age >= MinAge).OrderBy(c => c.Name).ToList()",
                parameters: new[] { new ReportQueryParameter { ParameterName = "MinAge", ParameterType = QueryParameterTypes.Int32 } });

            // a double from an expression is converted to the Int32 of the parameter
            var rows = await host.Catalog.ExecuteAsync("Customers", new Dictionary<string, object?> { ["MinAge"] = 30.0 });

            CollectionAssert.AreEqual(new[] { "Beat", "Cora" }, rows.Cast<Customer>().Select(n => n.Name).ToArray());
        }

        [TestMethod]
        public async Task MissingRequiredArgumentIsReported()
        {
            using var host = new Host(currentTenant: 1);
            await host.SeedShopAsync();
            await host.AddQueryAsync("Customers", assignTo: (1, true), text: "db.Customers.Where(c => c.Age >= MinAge).ToList()",
                parameters: new[] { new ReportQueryParameter { ParameterName = "MinAge", ParameterType = QueryParameterTypes.Int32 } });

            var ex = await Assert.ThrowsExactlyAsync<ReportQueryException>(() => host.Catalog.ExecuteAsync("Customers", new Dictionary<string, object?>()));
            StringAssert.Contains(ex.Message, "MinAge");
        }

        [TestMethod]
        public async Task StoredQuerySourceFeedsALoop()
        {
            using var host = new Host(currentTenant: 3);
            await host.SeedShopAsync();
            await host.AddQueryAsync("Customers", assignTo: (1, true), text: "db.Customers.Where(c => c.Age >= MinAge).OrderBy(c => c.Name).ToList()",
                parameters: new[] { new ReportQueryParameter { ParameterName = "MinAge", ParameterType = QueryParameterTypes.Int32 } });
            var report = new ReportDefinition
            {
                Page = new PageSettings { Width = 100, Height = 100, Margins = new Margins { Left = 10, Top = 10, Right = 10, Bottom = 10 } },
                Body =
                {
                    new StoredQuerySource { VariableName = "Rows", QueryName = "Customers", Arguments = { new StoredQueryArgument { Name = "MinAge", Value = "Limit" } } },
                    new LoopElement
                    {
                        Source = "Rows",
                        Body = { new BandElement { Height = 5, Elements = { new TextElement { Text = "{Item.Name}", Width = 80, Height = 4, Font = new FontSpec { Size = 10 } } } } }
                    }
                }
            };
            using var scope = host.Services.CreateScope();
            var context = new ReportExecutionContext(scope.ServiceProvider) { TextMeasurer = new FixedMeasurer(), Culture = CultureInfo.InvariantCulture };
            context.Parameters["Limit"] = 40;

            var layout = await new ReportLayoutEngine().LayoutAsync(report, context);

            CollectionAssert.AreEqual(new[] { "Beat" }, layout.Pages.Single().Primitives.OfType<TextPrimitive>().Select(n => n.Text).ToArray());
        }

        private sealed class FixedMeasurer : ITextMeasurer
        {
            public float MeasureWidth(string line, FontSpec font) => (line ?? string.Empty).Length * font.Size * 0.2F;

            public float LineHeight(FontSpec font) => font.Size * 0.4F;
        }
    }

    internal sealed class FakeAccess : IReportQueryAccess
    {
        private static readonly Dictionary<int, int[]> Ancestors = new() { [1] = Array.Empty<int>(), [2] = new[] { 1 }, [3] = new[] { 2, 1 }, [9] = Array.Empty<int>() };

        public int? CurrentTenantId { get; set; }

        public HashSet<string> Permissions { get; } = new();

        public HashSet<string> Features { get; } = new();

        public IReadOnlyList<int> AncestorsOf(int tenantId) => Ancestors.TryGetValue(tenantId, out var retVal) ? retVal : Array.Empty<int>();

        public bool HasPermission(string permission) => Permissions.Contains(permission);

        public bool HasFeature(string feature) => Features.Contains(feature);
    }

    public sealed class Customer
    {
        public int CustomerId { get; set; }

        public string Name { get; set; } = null!;

        public int Age { get; set; }
    }

    public sealed class ShopContext : DbContext
    {
        public ShopContext(DbContextOptions<ShopContext> options) : base(options)
        {
        }

        public DbSet<Customer> Customers => Set<Customer>();
    }

    internal sealed class Host : IDisposable
    {
        private readonly ServiceProvider services;

        public Host(int? currentTenant, Action<IServiceCollection>? configure = null)
        {
            var db = Guid.NewGuid().ToString("N");
            Access = new FakeAccess { CurrentTenantId = currentTenant };
            var collection = new ServiceCollection();
            collection.AddLogging();
            collection.AddDbContextFactory<ReportQueryContext>(o => o.UseInMemoryDatabase($"q{db}"));
            collection.AddDbContext<ShopContext>(o => o.UseInMemoryDatabase($"s{db}"));
            collection.AddSingleton<IReportQueryAccess>(Access);
            collection.AddReportQueries(o => o.RegisterService("Shop", (sp, key, area) => sp.GetRequiredService<ShopContext>()));
            configure?.Invoke(collection);
            services = collection.BuildServiceProvider();
            Scope = services.CreateScope();
        }

        public FakeAccess Access { get; }

        public IServiceProvider Services => services;

        public IServiceScope Scope { get; }

        public IReportQueryCatalog Catalog => Scope.ServiceProvider.GetRequiredService<IReportQueryCatalog>();

        public Administration.IReportQueryAdministration Admin => Scope.ServiceProvider.GetRequiredService<Administration.IReportQueryAdministration>();

        public async Task<string[]> AvailableAsync() => (await Catalog.GetAvailableAsync()).Select(n => n.Name).ToArray();

        public async Task AddQueryAsync(string name, (int Tenant, bool Inheritable) assignTo, string text = "db.Customers.ToList()", string? feature = null, string? permission = null,
            ReportQueryParameter[]? parameters = null, string? sample = null, string? description = null)
        {
            await using var db = await services.GetRequiredService<IDbContextFactory<ReportQueryContext>>().CreateDbContextAsync();
            var query = new ReportQuery
            {
                Name = name, DataSource = "Shop", QueryText = text, AutoReturn = true, RequiredFeature = feature, RequiredPermission = permission,
                SampleResult = sample, Description = description,
                Assignments = { new ReportQueryAssignment { TenantId = assignTo.Tenant, Inheritable = assignTo.Inheritable } }
            };
            query.Parameters.AddRange(parameters ?? Array.Empty<ReportQueryParameter>());
            db.ReportQueries.Add(query);
            await db.SaveChangesAsync();
        }

        public async Task SeedShopAsync()
        {
            using var scope = services.CreateScope();
            var shop = scope.ServiceProvider.GetRequiredService<ShopContext>();
            shop.Customers.AddRange(new Customer { Name = "Anna", Age = 25 }, new Customer { Name = "Beat", Age = 41 }, new Customer { Name = "Cora", Age = 33 });
            await shop.SaveChangesAsync();
        }

        public void Dispose()
        {
            Scope.Dispose();
            services.Dispose();
        }
    }
}
