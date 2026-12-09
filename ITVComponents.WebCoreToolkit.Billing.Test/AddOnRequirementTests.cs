using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.EFRepo.DataSync;
using ITVComponents.EFRepo.DataSync.Models;
using ITVComponents.WebCoreToolkit.Billing.Payrexx.Impl;
using ITVComponents.WebCoreToolkit.Billing.Payrexx.Options;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing.Configuration;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing.Extensions;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Billing.Test
{
    /// <summary>
    /// Add-ons that presuppose a feature (Leitfaden §150): met by the plan or by ANOTHER chosen add-on, never by the
    /// add-on itself; refused at checkout before anything reaches the provider; carried through the config export.
    /// </summary>
    [TestClass]
    public class AddOnRequirementTests
    {
        private static AddOnFeatureSet Set(int id, string name, string[] grants, string[] requires) => new(id, name, grants, requires);

        // ------------------------------------------------------------------ the rule

        [TestMethod]
        public void PlanFeatureMeetsTheRequirement()
        {
            var unmet = AddOnRequirementRules.FindUnmet(new[] { "Customers" }, new[] { Set(1, "Calendar", new[] { "Calendar" }, new[] { "Customers" }) });
            Assert.AreEqual(0, unmet.Count);
        }

        [TestMethod]
        public void AnotherChosenAddOnMeetsTheRequirement()
        {
            var unmet = AddOnRequirementRules.FindUnmet(Array.Empty<string>(), new[]
            {
                Set(1, "Calendar", new[] { "Calendar" }, new[] { "Customers" }),
                Set(2, "CRM", new[] { "customers" }, Array.Empty<string>())
            });
            Assert.AreEqual(0, unmet.Count, "feature keys compare case-insensitively");
        }

        [TestMethod]
        public void AnAddOnNeverMeetsItsOwnRequirement()
        {
            var unmet = AddOnRequirementRules.FindUnmet(Array.Empty<string>(), new[] { Set(1, "Odd", new[] { "Customers" }, new[] { "Customers" }) });
            Assert.AreEqual(1, unmet.Count);
            Assert.AreEqual("Customers", unmet[0].RequiredFeatureKey);
        }

        [TestMethod]
        public void EveryUnmetRequirementIsReported()
        {
            var unmet = AddOnRequirementRules.FindUnmet(new[] { "Base" }, new[]
            {
                Set(1, "Calendar", new[] { "Calendar" }, new[] { "Customers", "Base" }),
                Set(2, "Reminders", new[] { "Reminders" }, new[] { "Calendar", "Sms" })
            });
            CollectionAssert.AreEquivalent(new[] { "1:Customers", "2:Sms" }, unmet.Select(u => $"{u.AddOnId}:{u.RequiredFeatureKey}").ToArray(),
                "Base comes from the plan, Calendar from the other add-on");
        }

        // ------------------------------------------------------------------ against the catalog

        [TestMethod]
        public async Task EnsureRefusesAnUnmetSelectionAndAcceptsAMetOne()
        {
            IDbContextFactory<CatalogContext> factory = new CatalogContextFactory(Guid.NewGuid().ToString());
            var ids = await SeedAsync(factory);
            await using var db = await factory.CreateDbContextAsync();

            var ex = await Assert.ThrowsExactlyAsync<AddOnRequirementException>(
                () => AddOnRequirementRules.EnsureRequirementsMetAsync(db, ids.PlanId, new[] { ids.CalendarId }));
            Assert.AreEqual(1, ex.Unmet.Count);
            StringAssert.Contains(ex.Message, "Customers");

            await AddOnRequirementRules.EnsureRequirementsMetAsync(db, ids.PlanId, new[] { ids.CalendarId, ids.CrmId });
            await AddOnRequirementRules.EnsureRequirementsMetAsync(db, ids.PlanId, Array.Empty<int>());
        }

        [TestMethod]
        public async Task PayrexxCheckoutRefusesBeforeCallingTheProvider()
        {
            IDbContextFactory<CatalogContext> factory = new CatalogContextFactory(Guid.NewGuid().ToString());
            var ids = await SeedAsync(factory);
            var http = new CountingHandler();
            var settings = new StaticSettings<PayrexxOptions>(new PayrexxOptions { Instance = "platform", ApiSecret = "secret" });
            var checkout = new PayrexxSubscriptionCheckoutFactory<CatalogContext>(factory, new PayrexxApiClient(new HttpClient(http), settings));

            await Assert.ThrowsExactlyAsync<AddOnRequirementException>(() =>
                checkout.CreateCheckoutSessionAsync(1, ids.PlanId, new[] { ids.CalendarId }, "https://ok.invalid", "https://cancel.invalid", "CHF"));
            Assert.AreEqual(0, http.Requests, "a refused combination must leave no trace at the provider");
        }

        // ------------------------------------------------------------------ config export

        [TestMethod]
        public async Task ConfigExportCarriesRequirementsAndComparesThem()
        {
            IDbContextFactory<CatalogContext> factory = new CatalogContextFactory(Guid.NewGuid().ToString());
            await SeedAsync(factory);
            await using var db = await factory.CreateDbContextAsync();
            var ext = new BillingConfigExtension();

            var described = (BillingConfigMarkup)ext.Describe(db);
            var calendar = described.AddOns.Single(a => a.Name == "Calendar");
            CollectionAssert.AreEqual(new[] { "Customers" }, calendar.Requires);
            Assert.AreEqual(0, described.AddOns.Single(a => a.Name == "CRM").Requires.Length);

            // Round trip: the same markup yields no requirement changes.
            Assert.IsFalse(ext.Compare(db, described, Clone(described), new FakeChangeContext()).Any(c => c.EntityName == "AddOnRequirements"));

            // Upload drops Customers and adds Sms.
            var upload = Clone(described);
            upload.AddOns.Single(a => a.Name == "Calendar").Requires = new[] { "Sms" };
            var changes = ext.Compare(db, described, upload, new FakeChangeContext()).Where(c => c.EntityName == "AddOnRequirements").ToList();
            Assert.AreEqual(2, changes.Count);
            var delete = changes.Single(c => c.ChangeType == ChangeType.Delete);
            Assert.AreEqual("Customers", delete.Key["RequiredFeatureKey"]);
            Assert.AreEqual("Calendar", delete.Key["AddOn"]);
            var insert = changes.Single(c => c.ChangeType == ChangeType.Insert);
            Assert.AreEqual("Sms", insert.Details.Single(d => d.Name == "RequiredFeatureKey").NewValue);
        }

        [TestMethod]
        public async Task OlderExportWithoutRequiresMeansNone()
        {
            IDbContextFactory<CatalogContext> factory = new CatalogContextFactory(Guid.NewGuid().ToString());
            await SeedAsync(factory);
            await using var db = await factory.CreateDbContextAsync();
            var ext = new BillingConfigExtension();
            var described = (BillingConfigMarkup)ext.Describe(db);

            var older = Clone(described);
            foreach (var a in older.AddOns)
            {
                a.Requires = null!;
            }

            var changes = ext.Compare(db, described, older, new FakeChangeContext()).Where(c => c.EntityName == "AddOnRequirements").ToList();
            Assert.AreEqual(1, changes.Count, "the missing field removes Calendar's requirement, nothing else");
            Assert.AreEqual(ChangeType.Delete, changes[0].ChangeType);
        }

        // ------------------------------------------------------------------ helpers

        private static BillingConfigMarkup Clone(BillingConfigMarkup m) => new()
        {
            SectionKey = m.SectionKey,
            Plans = m.Plans,
            AddOns = m.AddOns.Select(a => new BillingAddOnMarkup
            {
                Name = a.Name, Description = a.Description, IsActive = a.IsActive,
                Features = a.Features?.ToArray() ?? Array.Empty<string>(), Requires = a.Requires?.ToArray() ?? Array.Empty<string>()
            }).ToArray()
        };

        private static async Task<(int PlanId, int CalendarId, int CrmId)> SeedAsync(IDbContextFactory<CatalogContext> factory)
        {
            await using var db = await factory.CreateDbContextAsync();
            var plan = new Plan { Name = "Basic", BillingInterval = BillingInterval.Monthly };
            plan.Prices.Add(new PlanPrice { Currency = "CHF", Amount = 10m });
            plan.Features.Add(new PlanFeature { FeatureKey = "Base" });

            var calendar = new AddOn { Name = "Calendar" };
            calendar.Features.Add(new AddOnFeature { FeatureKey = "Calendar" });
            calendar.Requirements.Add(new AddOnRequirement { RequiredFeatureKey = "Customers" });

            var crm = new AddOn { Name = "CRM" };
            crm.Features.Add(new AddOnFeature { FeatureKey = "Customers" });

            db.Plans.Add(plan);
            db.AddOns.AddRange(calendar, crm);
            foreach (var addOn in new[] { calendar, crm })
            {
                var link = new PlanAddOn { Plan = plan, AddOn = addOn };
                link.Prices.Add(new PlanAddOnPrice { Currency = "CHF", Amount = 5m });
                db.PlanAddOns.Add(link);
            }

            await db.SaveChangesAsync();
            return (plan.PlanId, calendar.AddOnId, crm.AddOnId);
        }

        private sealed class CountingHandler : HttpMessageHandler
        {
            public int Requests { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            }
        }

        private sealed class FakeChangeContext : IConfigChangeContext
        {
            public ChangeDetail MakeDetail(string columnName, string value, string? valueExpression = null, string? currentValue = null, bool multiline = false, bool apply = true)
                => new() { Name = columnName, TargetProp = columnName, NewValue = value, CurrentValue = currentValue, ValueExpression = valueExpression, MultilineContent = multiline, Apply = apply };

            public string MakeLinqAssign(string targetProperty, string sourceEntity, string filterProperty, string? additionalWhere = null, bool ignoreFail = false, string? managedFilterType = null, string? scriptedFilterType = null)
                => $"{targetProperty}<-{sourceEntity}.{filterProperty}";

            public string MakeLinqQuery(string sourceEntity, string filterProperty, string? additionalWhere = null, bool ignoreFail = false, string? managedFilterType = null, string? scriptedFilterType = null, string filterValueVariable = "Value")
                => $"{sourceEntity}.{filterProperty}";
        }
    }

    /// <summary>Just the billing catalog, mapped like a host maps it.</summary>
    public class CatalogContext : DbContext, IBillingContext
    {
        public CatalogContext(DbContextOptions<CatalogContext> options) : base(options)
        {
        }

        public DbSet<Plan> Plans { get; set; } = null!;
        public DbSet<PlanPrice> PlanPrices { get; set; } = null!;
        public DbSet<PlanFeature> PlanFeatures { get; set; } = null!;
        public DbSet<AddOn> AddOns { get; set; } = null!;
        public DbSet<PlanAddOn> PlanAddOns { get; set; } = null!;
        public DbSet<PlanAddOnPrice> PlanAddOnPrices { get; set; } = null!;
        public DbSet<AddOnFeature> AddOnFeatures { get; set; } = null!;
        public DbSet<AddOnRequirement> AddOnRequirements { get; set; } = null!;
        public DbSet<TenantSubscription> TenantSubscriptions { get; set; } = null!;
        public DbSet<TenantSubscriptionItem> TenantSubscriptionItems { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.ConfigureBilling();
        }
    }

    public class CatalogContextFactory : IDbContextFactory<CatalogContext>
    {
        private readonly string databaseName;

        public CatalogContextFactory(string databaseName)
        {
            this.databaseName = databaseName;
        }

        public CatalogContext CreateDbContext()
            => new(new DbContextOptionsBuilder<CatalogContext>().UseInMemoryDatabase(databaseName).Options);
    }
}
