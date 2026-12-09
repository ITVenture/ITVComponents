using ITVComponents.WebCoreToolkit.EntityFramework.Billing.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Billing.Stripe.Abstractions;
using ITVComponents.WebCoreToolkit.BillingViews.Blazor.ViewModels;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Helpers;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Models;
using ITVComponents.WebCoreToolkit.Extensions;
using ITVComponents.Helpers;
using ITVComponents.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ITVComponents.WebCoreToolkit.BillingViews.Blazor.Handlers.Impl
{
    /// <summary>
    /// Default <see cref="IBillingHandler"/> over a context that hosts the billing tables and exposes the active
    /// tenant.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Every method checks its own permission.</b> The pages guard the display; this class is registered in DI
    /// and reachable from any component, so a check that lives only in the view holds exactly as long as nobody
    /// writes a second caller. Plan authoring writes PRICES and pushes them to the payment provider — that is not
    /// a place to rely on a hidden button.
    /// </para>
    /// <para>
    /// Two brackets, and the split matters: the self-service paths (own subscription, the bookable catalog,
    /// checkout, portal) run on <see cref="CanManage()"/>, which a customer tenant holds through
    /// <c>ManageSubscription</c> or <c>TenantAdmin</c>. A customer must be able to read the plans and
    /// subscribe.
    /// </para>
    /// <para>
    /// Die Plattform-Seite ist nach BEREICH und nach Lesen/Schreiben geteilt: <see cref="CanView"/> und
    /// <see cref="CanWrite"/> auf <see cref="BillingArea"/>. Vorher pruefte hier alles auf <c>Sysadmin</c>,
    /// und die <c>Billing.*</c>-Rechte waren tote Buchstaben - sie liessen auf die Seite, dahinter war zu.
    /// Schreibrecht schliesst Lesen ein; <c>TenantAdmin</c> zaehlt hier NICHT: der Katalog gehoert der
    /// Plattform, nicht einem Mandanten.
    /// </para>
    /// </remarks>
    public class BillingHandler<TContext> : IBillingHandler
        where TContext : DbContext, IBillingContext, ITenantScopeContext
    {
        /// <summary>Permission that grants access to the self-service subscription page.</summary>
        public const string ManageSubscriptionPermission = "ManageSubscription";

        /// <summary>Die Plaene sehen, zurueckgezogene eingeschlossen.</summary>
        public const string PlansViewPermission = "Billing.Plans.View";

        /// <summary>Plaene anlegen, aendern und zum Zahlungsanbieter schieben.</summary>
        public const string PlansWritePermission = "Billing.Plans.Write";

        /// <summary>Die Zusatzleistungen sehen.</summary>
        public const string AddOnsViewPermission = "Billing.AddOns.View";

        /// <summary>Zusatzleistungen anlegen, aendern und schieben.</summary>
        public const string AddOnsWritePermission = "Billing.AddOns.Write";

        /// <summary>Die Abos aller Mandanten sehen.</summary>
        public const string SubscriptionsViewPermission = "Billing.Subscriptions.View";

        /// <summary>
        /// Reserviert. Die Abo-Liste ist heute nur lesend; das Recht oeffnet die Seite und zaehlt als
        /// Lesen mit, damit ein Konsument, der es schon vergeben hat, nicht ploetzlich aussen vor steht.
        /// </summary>
        public const string SubscriptionsWritePermission = "Billing.Subscriptions.Write";

        private readonly IDbContextFactory<TContext> dbFactory;
        private readonly IServiceProvider services;
        private readonly ISubscriptionCheckoutFactory checkout;
        private readonly IBillingPortalFactory portal;
        private readonly IPlanSynchronizer planSynchronizer;

        public BillingHandler(IDbContextFactory<TContext> dbFactory, IServiceProvider services, ISubscriptionCheckoutFactory checkout, IBillingPortalFactory portal, IPlanSynchronizer planSynchronizer)
        {
            this.dbFactory = dbFactory;
            this.services = services;
            this.checkout = checkout;
            this.portal = portal;
            this.planSynchronizer = planSynchronizer;
        }

        public bool HasPermission(params string[] permissions) => services.VerifyUserPermissions(permissions);

        public bool CanManage(ClaimsPrincipal user) => CanManage();

        /// <inheritdoc />
        public bool CanView(BillingArea area) => area switch
        {
            BillingArea.Plans => Any(PlansViewPermission, PlansWritePermission),
            BillingArea.AddOns => Any(AddOnsViewPermission, AddOnsWritePermission),
            BillingArea.Subscriptions => Any(SubscriptionsViewPermission, SubscriptionsWritePermission),
            _ => false
        };

        /// <inheritdoc />
        public bool CanWrite(BillingArea area) => area switch
        {
            BillingArea.Plans => Any(PlansWritePermission),
            BillingArea.AddOns => Any(AddOnsWritePermission),
            // Die Abo-Liste kennt keinen Schreibvorgang. Das Recht bleibt trotzdem beantwortbar, damit
            // eine Maske es abfragen kann, ohne hier einen Sonderfall zu brauchen.
            BillingArea.Subscriptions => Any(SubscriptionsWritePermission),
            _ => false
        };

        /// <summary>
        /// The self-service bracket. Overload without the principal because the answer never depended on it: the
        /// rights are read from the security scope, not from the passed-in claims.
        /// </summary>
        private bool CanManage()
            => services.VerifyUserPermissions(new[] { ManageSubscriptionPermission, ToolkitPermission.Sysadmin, ToolkitPermission.TenantAdmin });

        /// <summary>
        /// Eines der genannten Rechte - oder Sysadmin, der immer dabei ist.
        /// </summary>
        /// <remarks>
        /// <c>TenantAdmin</c> steht bewusst NICHT in der Liste. Er verwaltet seinen Mandanten; der Katalog,
        /// aus dem alle Mandanten buchen, gehoert ihm nicht.
        /// </remarks>
        private bool Any(params string[] permissions)
            => services.VerifyUserPermissions([.. permissions, ToolkitPermission.Sysadmin]);

        /// <summary>
        /// Refuses instead of returning something harmless-looking. An empty plan list for a caller that may not
        /// read it is indistinguishable from "there are no plans" — and that is the reading somebody acts on.
        /// </summary>
        private static void EnsurePermitted(bool permitted, string what)
        {
            if (!permitted)
            {
                throw new UnauthorizedAccessException($"The acting user may not {what}.");
            }
        }

        public async Task<SubscriptionOverviewViewModel> GetOverviewAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
        {
            EnsurePermitted(CanManage(), "see the subscription of this tenant");
            using var db = dbFactory.CreateDbContext();
            var vm = new SubscriptionOverviewViewModel();
            var tenantId = db.CurrentTenantId;
            if (tenantId == null)
            {
                return vm;
            }

            var sub = await db.TenantSubscriptions.AsNoTracking().Include(s => s.Items)
                .FirstOrDefaultAsync(s => s.TenantId == tenantId.Value, cancellationToken);
            if (sub == null)
            {
                return vm;
            }

            // Not "a row exists" but "the row mirrors a binding subscription" — see TenantSubscriptionExtensions.IsLive.
            // A started-but-aborted checkout and a canceled subscription both leave a row behind; both must fall back
            // to the plan list, or the tenant can never (re-)subscribe from the UI.
            vm.HasSubscription = sub.IsLive();
            vm.Status = sub.Status;
            vm.Currency = sub.Currency;
            vm.CurrentPeriodEnd = sub.CurrentPeriodEnd;
            vm.CancelAtPeriodEnd = sub.CancelAtPeriodEnd;

            var planIds = sub.Items.Where(i => i.PlanId != null).Select(i => i.PlanId!.Value).ToList();
            var addOnIds = sub.Items.Where(i => i.AddOnId != null).Select(i => i.AddOnId!.Value).ToList();
            var planNames = await db.Plans.Where(p => planIds.Contains(p.PlanId)).ToDictionaryAsync(p => p.PlanId, p => p.Name, cancellationToken);
            var addOnNames = await db.AddOns.Where(a => addOnIds.Contains(a.AddOnId)).ToDictionaryAsync(a => a.AddOnId, a => a.Name, cancellationToken);

            foreach (var item in sub.Items)
            {
                if (item.PlanId != null && planNames.TryGetValue(item.PlanId.Value, out var planName))
                {
                    vm.Items.Add(new SubscriptionItemViewModel { Name = planName, IsAddOn = false });
                }
                else if (item.AddOnId != null && addOnNames.TryGetValue(item.AddOnId.Value, out var addOnName))
                {
                    vm.Items.Add(new SubscriptionItemViewModel { Name = addOnName, IsAddOn = true });
                }
            }

            return vm;
        }

        public async Task<SubscriptionOverviewViewModel> RefreshOverviewFromProviderAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
        {
            EnsurePermitted(CanManage(), "see the subscription of this tenant");
            var reconciler = services.GetService<ISubscriptionReconciler>();
            int? tenantId;
            using (var db = dbFactory.CreateDbContext())
            {
                tenantId = db.CurrentTenantId;
            }

            if (reconciler == null)
            {
                LogEnvironment.LogEvent("The payment provider offers no subscription reconciliation; the overview relies on its webhook.", LogSeverity.Report);
            }
            else if (tenantId != null)
            {
                try
                {
                    await reconciler.ReconcileTenantAsync(tenantId.Value, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // The page still shows what the mirror knows; the webhook (or the next refresh) catches up.
                    LogEnvironment.LogEvent($"Could not reconcile the subscription of tenant {tenantId} with the payment provider: {ex.OutlineException()}", LogSeverity.Error);
                }
            }

            return await GetOverviewAsync(user, cancellationToken);
        }

        public async Task<IReadOnlyList<FeatureCatalogItemViewModel>> GetFeatureCatalogAsync(CancellationToken cancellationToken = default)
        {
            // Beide Autoring-Masken brauchen ihn fuer die Feature-Auswahl, darum die ODER-Verknuepfung.
            EnsurePermitted(CanWrite(BillingArea.Plans) || CanWrite(BillingArea.AddOns),
                "read the feature catalog");
            using var db = dbFactory.CreateDbContext();
            var features = await db.Set<Feature>().AsNoTracking().OrderBy(f => f.FeatureName).ToListAsync(cancellationToken);
            return features.Select(f => new FeatureCatalogItemViewModel
            {
                Name = f.FeatureName,
                Description = f.FeatureDescription,
                Enabled = f.Enabled
            }).ToList();
        }

        /// <remarks>The bookable catalog — a customer tenant must be able to read this in order to subscribe.</remarks>
        public async Task<IReadOnlyList<PlanViewModel>> GetActivePlansAsync(CancellationToken cancellationToken = default)
        {
            EnsurePermitted(CanManage(), "read the bookable plans");
            using var db = dbFactory.CreateDbContext();
            return await QueryPlans(db.Plans.Where(p => p.IsActive), cancellationToken);
        }

        /// <remarks>
        /// Unlike <see cref="GetActivePlansAsync"/> this also returns RETIRED plans, which is authoring data: what
        /// was withdrawn, and at what price it once sold.
        /// </remarks>
        public async Task<IReadOnlyList<PlanViewModel>> GetAllPlansAsync(CancellationToken cancellationToken = default)
        {
            EnsurePermitted(CanView(BillingArea.Plans), "read the full plan list");
            using var db = dbFactory.CreateDbContext();
            return await QueryPlans(db.Plans, cancellationToken);
        }

        private static async Task<IReadOnlyList<PlanViewModel>> QueryPlans(IQueryable<Plan> source, CancellationToken cancellationToken)
        {
            var plans = await source.AsNoTracking()
                .Include(p => p.Features)
                .Include(p => p.Prices)
                .Include(p => p.PlanAddOns).ThenInclude(pa => pa.Prices)
                .Include(p => p.PlanAddOns).ThenInclude(pa => pa.AddOn).ThenInclude(a => a!.Features)
                .Include(p => p.PlanAddOns).ThenInclude(pa => pa.AddOn).ThenInclude(a => a!.Requirements)
                .AsSplitQuery()
                .OrderBy(p => p.Name).ToListAsync(cancellationToken);
            return plans.Select(p => new PlanViewModel
            {
                PlanId = p.PlanId,
                Name = p.Name,
                Description = p.Description,
                BillingInterval = p.BillingInterval,
                TrialDays = p.TrialDays,
                IsActive = p.IsActive,
                Prices = p.Prices.Select(pr => new PriceViewModel { Currency = pr.Currency, Amount = pr.Amount, ProviderPriceId = pr.ProviderPriceId }).ToList(),
                FeatureKeys = p.Features.Select(f => f.FeatureKey).ToList(),
                AddOns = p.PlanAddOns.Where(pa => pa.AddOn != null).Select(pa => new PlanAddOnViewModel
                {
                    AddOnId = pa.AddOnId,
                    Name = pa.AddOn!.Name,
                    Description = pa.AddOn.Description,
                    Selected = true,
                    FeatureKeys = pa.AddOn.Features.Select(f => f.FeatureKey).ToList(),
                    RequiredFeatureKeys = pa.AddOn.Requirements.Select(r => r.RequiredFeatureKey).ToList(),
                    Prices = pa.Prices.Select(pr => new PriceViewModel { Currency = pr.Currency, Amount = pr.Amount, ProviderPriceId = pr.ProviderPriceId }).ToList()
                }).OrderBy(a => a.Name).ToList()
            }).ToList();
        }

        /// <remarks>
        /// Drei Anlaesse, dieselbe Liste: der Kunde sieht die buchbaren Zusaetze; wer den Zusatz-Bereich
        /// lesen darf, sowieso; und der PLAN-Autor braucht sie, um Zusaetze einem Plan zuzuordnen - diese
        /// Zuordnung ist Teil des Plan-Autorings, nicht des Zusatz-Bereichs. Ohne den dritten Fall stuende
        /// ein Benutzer mit <c>Billing.Plans.Write</c> im Plan-Editor vor einer leeren Auswahl.
        /// </remarks>
        public async Task<IReadOnlyList<AddOnViewModel>> GetActiveAddOnsAsync(CancellationToken cancellationToken = default)
        {
            EnsurePermitted(CanManage() || CanView(BillingArea.AddOns) || CanWrite(BillingArea.Plans),
                "read the bookable add-ons");
            using var db = dbFactory.CreateDbContext();
            return await QueryAddOns(db.AddOns.Where(a => a.IsActive), cancellationToken);
        }

        private static async Task<IReadOnlyList<AddOnViewModel>> QueryAddOns(IQueryable<AddOn> source, CancellationToken cancellationToken)
        {
            var addOns = await source.AsNoTracking().Include(a => a.Features).Include(a => a.Requirements).OrderBy(a => a.Name).ToListAsync(cancellationToken);
            return addOns.Select(a => new AddOnViewModel
            {
                AddOnId = a.AddOnId,
                Name = a.Name,
                Description = a.Description,
                IsActive = a.IsActive,
                FeatureKeys = a.Features.Select(f => f.FeatureKey).ToList(),
                RequiredFeatureKeys = a.Requirements.Select(r => r.RequiredFeatureKey).ToList()
            }).ToList();
        }

        public Task<string> StartCheckoutAsync(ClaimsPrincipal user, int planId, IReadOnlyCollection<int> addOnIds, string successUrl, string cancelUrl, string? currency = null, CancellationToken cancellationToken = default)
        {
            EnsurePermitted(CanManage(), "start a checkout for this tenant");
            using var db = dbFactory.CreateDbContext();
            var tenantId = db.CurrentTenantId ?? throw new InvalidOperationException("No active tenant scope for checkout.");
            return checkout.CreateCheckoutSessionAsync(tenantId, planId, addOnIds, successUrl, cancelUrl, currency, cancellationToken);
        }

        public Task<string?> OpenPortalAsync(ClaimsPrincipal user, string returnUrl, CancellationToken cancellationToken = default)
        {
            EnsurePermitted(CanManage(), "open the billing portal of this tenant");
            using var db = dbFactory.CreateDbContext();
            var tenantId = db.CurrentTenantId;
            return tenantId == null ? Task.FromResult<string?>(null) : portal.CreatePortalSessionAsync(tenantId.Value, returnUrl, cancellationToken);
        }

        public async Task<int> SavePlanAsync(PlanViewModel model, CancellationToken cancellationToken = default)
        {
            EnsurePermitted(CanWrite(BillingArea.Plans), "author plans");
            using var db = dbFactory.CreateDbContext();
            Plan plan;
            if (model.PlanId != 0)
            {
                plan = await db.Plans
                           .Include(p => p.Features)
                           .Include(p => p.Prices)
                           .Include(p => p.PlanAddOns).ThenInclude(pa => pa.Prices)
                           .FirstOrDefaultAsync(p => p.PlanId == model.PlanId, cancellationToken)
                       ?? throw new InvalidOperationException($"Plan {model.PlanId} not found.");
            }
            else
            {
                plan = new Plan();
                db.Plans.Add(plan);
            }

            plan.Name = model.Name;
            plan.Description = model.Description;
            plan.BillingInterval = model.BillingInterval;
            plan.TrialDays = model.TrialDays;
            plan.IsActive = model.IsActive;

            // Reconcile feature keys.
            var desired = new HashSet<string>(model.FeatureKeys.Where(k => !string.IsNullOrWhiteSpace(k)), StringComparer.OrdinalIgnoreCase);
            foreach (var stale in plan.Features.Where(f => !desired.Contains(f.FeatureKey)).ToList())
            {
                plan.Features.Remove(stale);
            }

            var existing = new HashSet<string>(plan.Features.Select(f => f.FeatureKey), StringComparer.OrdinalIgnoreCase);
            foreach (var key in desired.Where(k => !existing.Contains(k)))
            {
                plan.Features.Add(new PlanFeature { FeatureKey = key });
            }

            // Reconcile per-currency prices (keyed by currency). Editing an amount keeps the row so the pushed
            // ProviderPriceId is preserved; the synchronizer re-points it only if the amount actually changed.
            var desiredPrices = model.Prices
                .Where(p => !string.IsNullOrWhiteSpace(p.Currency))
                .GroupBy(p => p.Currency.Trim().ToUpperInvariant())
                .ToDictionary(g => g.Key, g => g.Last().Amount);

            foreach (var stalePrice in plan.Prices.Where(p => !desiredPrices.ContainsKey(p.Currency.ToUpperInvariant())).ToList())
            {
                plan.Prices.Remove(stalePrice);
            }

            foreach (var (cur, amount) in desiredPrices)
            {
                var row = plan.Prices.FirstOrDefault(p => string.Equals(p.Currency, cur, StringComparison.OrdinalIgnoreCase));
                if (row == null)
                {
                    plan.Prices.Add(new PlanPrice { Currency = cur, Amount = amount });
                }
                else
                {
                    row.Amount = amount;
                }
            }

            ReconcilePlanAddOns(plan, model);

            await db.SaveChangesAsync(cancellationToken);
            return plan.PlanId;
        }

        /// <summary>
        /// Reconciles the plan's add-on links and their per-currency prices to <paramref name="model"/>. Only
        /// selected add-ons are kept; editing a price amount keeps the row so a pushed ProviderPriceId survives
        /// (the synchronizer re-points it only if the amount actually changed).
        /// </summary>
        private static void ReconcilePlanAddOns(Plan plan, PlanViewModel model)
        {
            var desired = model.AddOns
                .Where(a => a.Selected && a.AddOnId != 0)
                .GroupBy(a => a.AddOnId)
                .ToDictionary(g => g.Key, g => g.Last());

            foreach (var staleLink in plan.PlanAddOns.Where(pa => !desired.ContainsKey(pa.AddOnId)).ToList())
            {
                plan.PlanAddOns.Remove(staleLink);
            }

            foreach (var (addOnId, vm) in desired)
            {
                var link = plan.PlanAddOns.FirstOrDefault(pa => pa.AddOnId == addOnId);
                if (link == null)
                {
                    link = new PlanAddOn { AddOnId = addOnId };
                    plan.PlanAddOns.Add(link);
                }

                var desiredPrices = vm.Prices
                    .Where(p => !string.IsNullOrWhiteSpace(p.Currency))
                    .GroupBy(p => p.Currency.Trim().ToUpperInvariant())
                    .ToDictionary(g => g.Key, g => g.Last().Amount);

                foreach (var stalePrice in link.Prices.Where(p => !desiredPrices.ContainsKey(p.Currency.ToUpperInvariant())).ToList())
                {
                    link.Prices.Remove(stalePrice);
                }

                foreach (var (cur, amount) in desiredPrices)
                {
                    var row = link.Prices.FirstOrDefault(p => string.Equals(p.Currency, cur, StringComparison.OrdinalIgnoreCase));
                    if (row == null)
                    {
                        link.Prices.Add(new PlanAddOnPrice { Currency = cur, Amount = amount });
                    }
                    else
                    {
                        row.Amount = amount;
                    }
                }
            }
        }

        public Task PushPlanAsync(int planId, CancellationToken cancellationToken = default)
        {
            EnsurePermitted(CanWrite(BillingArea.Plans), "push plans to the payment provider");
            return planSynchronizer.SyncPlanAsync(planId, cancellationToken);
        }

        public async Task<IReadOnlyList<AddOnViewModel>> GetAllAddOnsAsync(CancellationToken cancellationToken = default)
        {
            EnsurePermitted(CanView(BillingArea.AddOns), "read the full add-on list");
            using var db = dbFactory.CreateDbContext();
            return await QueryAddOns(db.AddOns, cancellationToken);
        }

        public async Task<int> SaveAddOnAsync(AddOnViewModel model, CancellationToken cancellationToken = default)
        {
            EnsurePermitted(CanWrite(BillingArea.AddOns), "author add-ons");
            using var db = dbFactory.CreateDbContext();
            AddOn addOn;
            if (model.AddOnId != 0)
            {
                addOn = await db.AddOns.Include(a => a.Features).Include(a => a.Requirements).FirstOrDefaultAsync(a => a.AddOnId == model.AddOnId, cancellationToken)
                        ?? throw new InvalidOperationException($"Add-on {model.AddOnId} not found.");
            }
            else
            {
                addOn = new AddOn();
                db.AddOns.Add(addOn);
            }

            addOn.Name = model.Name;
            addOn.Description = model.Description;
            addOn.IsActive = model.IsActive;

            // Reconcile feature keys. Pricing and plan bookability live on the plan link (see SavePlanAsync),
            // so an add-on is just its identity + features here.
            var desired = new HashSet<string>(model.FeatureKeys.Where(k => !string.IsNullOrWhiteSpace(k)), StringComparer.OrdinalIgnoreCase);

            // An add-on can't presuppose what it grants itself: such a requirement would always count as unmet
            // (the rule never lets an add-on satisfy its own requirement) and make the add-on unbookable.
            var required = new HashSet<string>(model.RequiredFeatureKeys.Where(k => !string.IsNullOrWhiteSpace(k)), StringComparer.OrdinalIgnoreCase);
            var selfRequired = required.Where(desired.Contains).OrderBy(k => k).ToList();
            if (selfRequired.Count != 0)
            {
                throw new InvalidOperationException($"Add-on '{model.Name}' can't require feature(s) it grants itself: {string.Join(", ", selfRequired)}.");
            }

            foreach (var stale in addOn.Features.Where(f => !desired.Contains(f.FeatureKey)).ToList())
            {
                addOn.Features.Remove(stale);
            }

            var existing = new HashSet<string>(addOn.Features.Select(f => f.FeatureKey), StringComparer.OrdinalIgnoreCase);
            foreach (var key in desired.Where(k => !existing.Contains(k)))
            {
                addOn.Features.Add(new AddOnFeature { FeatureKey = key });
            }

            foreach (var stale in addOn.Requirements.Where(r => !required.Contains(r.RequiredFeatureKey)).ToList())
            {
                addOn.Requirements.Remove(stale);
            }

            var existingRequired = new HashSet<string>(addOn.Requirements.Select(r => r.RequiredFeatureKey), StringComparer.OrdinalIgnoreCase);
            foreach (var key in required.Where(k => !existingRequired.Contains(k)))
            {
                addOn.Requirements.Add(new AddOnRequirement { RequiredFeatureKey = key });
            }

            await db.SaveChangesAsync(cancellationToken);
            return addOn.AddOnId;
        }

        public Task PushAddOnAsync(int addOnId, CancellationToken cancellationToken = default)
        {
            EnsurePermitted(CanWrite(BillingArea.AddOns), "push add-ons to the payment provider");
            return planSynchronizer.SyncAddOnAsync(addOnId, cancellationToken);
        }

        /// <remarks>
        /// This is NOT the customer's own subscription (that is <see cref="GetOverviewAsync"/>) but the list across
        /// every tenant — hence the platform permission.
        /// </remarks>
        public async Task<IReadOnlyList<SubscriptionAdminViewModel>> GetAllSubscriptionsAsync(CancellationToken cancellationToken = default)
        {
            EnsurePermitted(CanView(BillingArea.Subscriptions), "see the subscriptions of all tenants");
            using var db = dbFactory.CreateDbContext();
            var subs = await db.TenantSubscriptions.AsNoTracking().Include(s => s.Items)
                .OrderBy(s => s.TenantId).ToListAsync(cancellationToken);
            if (subs.Count == 0)
            {
                return Array.Empty<SubscriptionAdminViewModel>();
            }

            var planIds = subs.SelectMany(s => s.Items).Where(i => i.PlanId != null).Select(i => i.PlanId!.Value).Distinct().ToList();
            var addOnIds = subs.SelectMany(s => s.Items).Where(i => i.AddOnId != null).Select(i => i.AddOnId!.Value).Distinct().ToList();
            var planNames = await db.Plans.Where(p => planIds.Contains(p.PlanId)).ToDictionaryAsync(p => p.PlanId, p => p.Name, cancellationToken);
            var addOnNames = await db.AddOns.Where(a => addOnIds.Contains(a.AddOnId)).ToDictionaryAsync(a => a.AddOnId, a => a.Name, cancellationToken);

            // Add-on requirements left unmet by changes made in the provider's portal (the checkout refuses them,
            // the portal can't). Loaded once for all subscriptions, evaluated per subscription below.
            var planFeatures = (await db.PlanFeatures.AsNoTracking().Where(f => planIds.Contains(f.PlanId))
                    .Select(f => new { f.PlanId, f.FeatureKey }).ToListAsync(cancellationToken))
                .ToLookup(f => f.PlanId, f => f.FeatureKey);
            var addOnSets = (await AddOnRequirementRules.LoadFeatureSetsAsync(db, addOnIds, cancellationToken)).ToDictionary(a => a.AddOnId);

            var result = new List<SubscriptionAdminViewModel>(subs.Count);
            foreach (var sub in subs)
            {
                var vm = new SubscriptionAdminViewModel
                {
                    TenantId = sub.TenantId,
                    Status = sub.Status,
                    Currency = sub.Currency,
                    CurrentPeriodStart = sub.CurrentPeriodStart,
                    CurrentPeriodEnd = sub.CurrentPeriodEnd,
                    CancelAtPeriodEnd = sub.CancelAtPeriodEnd
                };

                foreach (var item in sub.Items)
                {
                    if (item.PlanId != null && planNames.TryGetValue(item.PlanId.Value, out var planName))
                    {
                        vm.Items.Add(new SubscriptionItemViewModel { Name = planName, IsAddOn = false });
                    }
                    else if (item.AddOnId != null && addOnNames.TryGetValue(item.AddOnId.Value, out var addOnName))
                    {
                        vm.Items.Add(new SubscriptionItemViewModel { Name = addOnName, IsAddOn = true });
                    }
                }

                var subPlanFeatures = sub.Items.Where(i => i.PlanId != null).SelectMany(i => planFeatures[i.PlanId!.Value]);
                var subAddOns = sub.Items.Where(i => i.AddOnId != null && addOnSets.ContainsKey(i.AddOnId.Value))
                    .Select(i => addOnSets[i.AddOnId!.Value]).DistinctBy(a => a.AddOnId).ToList();
                vm.UnmetRequirements = AddOnRequirementRules.FindUnmet(subPlanFeatures, subAddOns)
                    .Select(u => $"{u.AddOnName} requires {u.RequiredFeatureKey}")
                    .ToList();

                result.Add(vm);
            }

            return result;
        }
    }
}
