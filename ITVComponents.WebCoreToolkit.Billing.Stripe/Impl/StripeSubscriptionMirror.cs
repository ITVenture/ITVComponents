using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.Helpers;
using ITVComponents.Logging;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing.Abstractions;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing.Models;
using Microsoft.EntityFrameworkCore;
using Stripe;

namespace ITVComponents.WebCoreToolkit.Billing.Stripe.Impl
{
    /// <summary>
    /// Keeps the local subscription mirror (<see cref="TenantSubscription"/>) and the tenant's feature entitlements
    /// in step with Stripe. Shared by the webhook (events), the checkout guard and the return page (direct
    /// reconciliation), so all three apply the same rules from <see cref="SubscriptionMirrorRules"/>.
    /// </summary>
    /// <remarks>
    /// The mirror holds ONE subscription per tenant, Stripe can hold several (a late webhook plus a retried
    /// checkout). Without the rules, a duplicate's events took the row over, and its deletion revoked every
    /// feature while the real subscription kept running.
    /// </remarks>
    public class StripeSubscriptionMirror<TContext> : ISubscriptionReconciler
        where TContext : DbContext, IBillingContext
    {
        private readonly IDbContextFactory<TContext> dbFactory;
        private readonly IFeatureProvisioner provisioner;
        private readonly IStripeClient client;

        public StripeSubscriptionMirror(IDbContextFactory<TContext> dbFactory, IFeatureProvisioner provisioner, IStripeClient client)
        {
            this.dbFactory = dbFactory;
            this.provisioner = provisioner;
            this.client = client;
        }

        /// <inheritdoc />
        public async Task<bool> ReconcileTenantAsync(int tenantId, CancellationToken cancellationToken = default)
        {
            string? customerId;
            string? mirroredId;
            await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
            {
                var row = await db.TenantSubscriptions.AsNoTracking()
                    .FirstOrDefaultAsync(s => s.TenantId == tenantId, cancellationToken);
                customerId = row?.ProviderCustomerId;
                mirroredId = row?.ProviderSubscriptionId;
            }

            if (string.IsNullOrEmpty(customerId))
            {
                // No checkout was ever started for the tenant, so Stripe cannot hold a subscription for it.
                LogEnvironment.LogEvent($"Tenant {tenantId} has no Stripe customer yet; there is no subscription to reconcile.", LogSeverity.Report, "StripeBilling");
                return false;
            }

            return await ReconcileCustomerAsync(tenantId, customerId, mirroredId, cancellationToken);
        }

        /// <summary>
        /// Reads all subscriptions of the tenant's dedicated customer and mirrors the current live one. Returns
        /// true when one is live. Several live ones are reported, because each of them is billed.
        /// </summary>
        internal async Task<bool> ReconcileCustomerAsync(int tenantId, string customerId, string? mirroredId, CancellationToken ct)
        {
            var subscriptions = await new SubscriptionService(client).ListAsync(new SubscriptionListOptions
            {
                Customer = customerId,
                Status = "all",
                Limit = 100
            }, cancellationToken: ct);

            var all = subscriptions.Data ?? new List<Subscription>();
            var current = SubscriptionMirrorRules.PickCurrent(all, s => s.Id, s => StripeMapping.ToSubscriptionStatus(s.Status),
                s => s.Created, mirroredId);
            if (current == null)
            {
                LogEnvironment.LogEvent($"Stripe customer {customerId} of tenant {tenantId} holds no live subscription.", LogSeverity.Report, "StripeBilling");
                return false;
            }

            var parallel = all.Where(s => s.Id != current.Id && StripeMapping.ToSubscriptionStatus(s.Status).IsLive()).Select(s => s.Id).ToList();
            if (parallel.Count > 0)
            {
                LogEnvironment.LogEvent($"Tenant {tenantId} holds {parallel.Count + 1} live Stripe subscriptions on customer {customerId}; mirroring {current.Id}, the parallel ones ({string.Join(", ", parallel)}) are billed as well and should be canceled at Stripe.", LogSeverity.Warning, "StripeBilling");
            }

            var owner = ParseTenantId(current.Metadata);
            if (owner != tenantId)
            {
                // The customer is dedicated to the tenant, so this is a subscription created outside our checkout.
                // It still binds the tenant — reporting "none" would open the checkout for another one.
                LogEnvironment.LogEvent($"Live subscription {current.Id} on the customer of tenant {tenantId} carries tenantId metadata '{owner?.ToString(CultureInfo.InvariantCulture) ?? "(none)"}'; it was not mirrored.", LogSeverity.Warning, "StripeBilling");
                return true;
            }

            await ApplyAsync(current, ct);
            return true;
        }

        /// <summary>Mirrors <paramref name="sub"/> into the tenant's row and provisions its features — unless the rules say it is not the tenant's current subscription.</summary>
        public async Task ApplyAsync(Subscription sub, CancellationToken ct)
        {
            var tenantId = ParseTenantId(sub.Metadata);
            if (tenantId == null)
            {
                // Cannot attribute without the tenant marker.
                LogEnvironment.LogEvent($"Subscription {sub.Id} carries no tenantId metadata; the local subscription mirror was not updated.", LogSeverity.Warning, "StripeBilling");
                return;
            }

            // Stripe delivers events at-least-once and NOT strictly ordered, so the event payload can be a
            // stale snapshot. Re-read the authoritative current state to keep an older event from regressing a
            // newer one (e.g. a late "updated" overwriting "canceled").
            try
            {
                sub = await new SubscriptionService(client).GetAsync(
                    sub.Id,
                    new SubscriptionGetOptions { Expand = new List<string> { "items.data.price" } },
                    cancellationToken: ct);
            }
            catch (StripeException ex)
            {
                // No longer retrievable (e.g. removed between event and handling) — fall back to the payload.
                LogEnvironment.LogEvent($"Could not re-read subscription {sub.Id} from Stripe; falling back to the event payload: {ex.OutlineException()}", LogSeverity.Warning, "StripeBilling");
            }

            var incomingStatus = StripeMapping.ToSubscriptionStatus(sub.Status);

            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var local = await db.TenantSubscriptions.Include(s => s.Items)
                            .FirstOrDefaultAsync(s => s.ProviderSubscriptionId == sub.Id, ct)
                        ?? await db.TenantSubscriptions.Include(s => s.Items)
                            .FirstOrDefaultAsync(s => s.TenantId == tenantId.Value, ct);

            switch (SubscriptionMirrorRules.DecideUpdate(local, sub.Id, incomingStatus))
            {
                case MirrorUpdateDecision.Ignore:
                    LogEnvironment.LogEvent($"Subscription {sub.Id} ({sub.Status}) of tenant {tenantId} is not the mirrored subscription {local!.ProviderSubscriptionId}; mirror and features left unchanged.", LogSeverity.Warning, "StripeBilling");
                    return;
                case MirrorUpdateDecision.VerifyMirroredFirst:
                    if (await IsLiveAtStripeAsync(local!.ProviderSubscriptionId!, ct))
                    {
                        LogEnvironment.LogEvent($"Tenant {tenantId} has a parallel live subscription {sub.Id} besides the mirrored {local.ProviderSubscriptionId}; mirror and features left unchanged. Cancel the duplicate at Stripe.", LogSeverity.Warning, "StripeBilling");
                        return;
                    }

                    LogEnvironment.LogEvent($"Mirrored subscription {local.ProviderSubscriptionId} of tenant {tenantId} is no longer live at Stripe; subscription {sub.Id} takes over the mirror.", LogSeverity.Report, "StripeBilling");
                    break;
            }

            if (local == null)
            {
                local = new TenantSubscription { TenantId = tenantId.Value, Created = DateTime.UtcNow };
                db.TenantSubscriptions.Add(local);
            }

            local.ProviderSubscriptionId = sub.Id;
            local.ProviderCustomerId = sub.CustomerId;
            local.Status = incomingStatus;
            local.CancelAtPeriodEnd = sub.CancelAtPeriodEnd;
            var firstItem = sub.Items?.Data?.FirstOrDefault();
            local.CurrentPeriodStart = firstItem?.CurrentPeriodStart;
            local.CurrentPeriodEnd = firstItem?.CurrentPeriodEnd;
            local.Currency = firstItem?.Price?.Currency?.ToUpperInvariant();
            local.Updated = DateTime.UtcNow;

            // Rebuild the line-items and collect the union of entitled feature keys.
            if (local.Items.Count > 0)
            {
                db.TenantSubscriptionItems.RemoveRange(local.Items);
                local.Items.Clear();
            }

            // Provider prices are per-currency rows; map each back to its owning plan/add-on (currency-agnostic).
            // Add-on prices live on the plan link, so resolve them via PlanAddOnPrice → PlanAddOn → AddOn.
            var priceIds = (sub.Items?.Data ?? new List<SubscriptionItem>()).Select(i => i.Price.Id).ToList();
            var planPrices = await db.PlanPrices.Include(pp => pp.Plan).ThenInclude(p => p!.Features)
                .Where(pp => pp.ProviderPriceId != null && priceIds.Contains(pp.ProviderPriceId)).ToListAsync(ct);
            var addOnPrices = await db.PlanAddOnPrices
                .Include(ap => ap.PlanAddOn).ThenInclude(pa => pa!.AddOn).ThenInclude(a => a!.Features)
                .Where(ap => ap.ProviderPriceId != null && priceIds.Contains(ap.ProviderPriceId)).ToListAsync(ct);

            var featureKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in sub.Items?.Data ?? new List<SubscriptionItem>())
            {
                var priceId = item.Price.Id;
                var line = new TenantSubscriptionItem
                {
                    ProviderSubscriptionItemId = item.Id,
                    Quantity = (int)item.Quantity
                };

                var plan = planPrices.FirstOrDefault(pp => pp.ProviderPriceId == priceId)?.Plan;
                var addOn = addOnPrices.FirstOrDefault(ap => ap.ProviderPriceId == priceId)?.PlanAddOn?.AddOn;
                if (plan != null)
                {
                    line.PlanId = plan.PlanId;
                    foreach (var f in plan.Features)
                    {
                        featureKeys.Add(f.FeatureKey);
                    }
                }
                else if (addOn != null)
                {
                    line.AddOnId = addOn.AddOnId;
                    foreach (var f in addOn.Features)
                    {
                        featureKeys.Add(f.FeatureKey);
                    }
                }
                else
                {
                    // Price isn't in our catalog (e.g. created directly in Stripe, or an archived/re-pointed
                    // price). Don't mirror an unattributable line with neither PlanId nor AddOnId.
                    LogEnvironment.LogEvent($"Price {priceId} of subscription {sub.Id} is not in the plan/add-on catalog; the line was not mirrored and grants no features.", LogSeverity.Warning, "StripeBilling");
                    continue;
                }

                local.Items.Add(line);
            }

            await db.SaveChangesAsync(ct);

            // Entitled while the subscription is live; PastDue keeps features until period end (grace).
            var isEntitled = local.Status is SubscriptionStatus.Active or SubscriptionStatus.Trialing or SubscriptionStatus.PastDue;
            if (isEntitled)
            {
                await ReportUnmetRequirementsAsync(db, tenantId.Value, sub.Id, local, ct);
            }

            var entitled = isEntitled
                ? (IReadOnlyCollection<string>)featureKeys.ToList()
                : Array.Empty<string>();
            await provisioner.SyncAsync(tenantId.Value, entitled, local.CurrentPeriodStart, local.CurrentPeriodEnd, ct);
        }

        /// <summary>
        /// Handles the deletion of <paramref name="sub"/> at Stripe. Revokes the features only when it was the
        /// tenant's current subscription — and even then hands the mirror to a parallel live subscription first,
        /// if the tenant still has one.
        /// </summary>
        public async Task CancelAsync(Subscription sub, CancellationToken ct)
        {
            int? tenantId;
            string? customerId = null;
            MirrorCancelDecision decision;
            string? mirroredId = null;
            await using (var db = await dbFactory.CreateDbContextAsync(ct))
            {
                var metadataTenant = ParseTenantId(sub.Metadata);
                var local = await db.TenantSubscriptions.FirstOrDefaultAsync(s => s.ProviderSubscriptionId == sub.Id, ct)
                            ?? (metadataTenant == null
                                ? null
                                : await db.TenantSubscriptions.FirstOrDefaultAsync(s => s.TenantId == metadataTenant.Value, ct));
                tenantId = local?.TenantId ?? metadataTenant;
                decision = SubscriptionMirrorRules.DecideCancel(local, sub.Id);
                mirroredId = local?.ProviderSubscriptionId;
                if (decision == MirrorCancelDecision.CancelMirrored)
                {
                    local!.Status = SubscriptionStatus.Canceled;
                    local.Updated = DateTime.UtcNow;
                    customerId = local.ProviderCustomerId;
                    await db.SaveChangesAsync(ct);
                }
            }

            if (tenantId == null)
            {
                LogEnvironment.LogEvent($"Deleted subscription {sub.Id} could not be attributed to a tenant; no features were revoked.", LogSeverity.Warning, "StripeBilling");
                return;
            }

            if (decision == MirrorCancelDecision.Ignore)
            {
                LogEnvironment.LogEvent($"Deleted subscription {sub.Id} is not the current subscription {mirroredId} of tenant {tenantId}; features left unchanged.", LogSeverity.Warning, "StripeBilling");
                return;
            }

            if (decision == MirrorCancelDecision.CancelMirrored && !string.IsNullOrEmpty(customerId))
            {
                // The mirrored subscription ended, but a parallel one may still run (the duplicate that was kept).
                // Revoking first and re-granting on its next event would lock the shop in between.
                if (await ReconcileCustomerAsync(tenantId.Value, customerId, null, ct))
                {
                    LogEnvironment.LogEvent($"Mirrored subscription {sub.Id} of tenant {tenantId} was deleted; another live subscription took over, features kept.", LogSeverity.Report, "StripeBilling");
                    return;
                }
            }

            await provisioner.SyncAsync(tenantId.Value, Array.Empty<string>(), null, null, ct);
        }

        /// <summary>
        /// Whether <paramref name="subscriptionId"/> still binds the tenant at Stripe. A subscription Stripe no
        /// longer knows does not; any other failure propagates, so the webhook is answered with an error and retried
        /// instead of deciding blind.
        /// </summary>
        /// <summary>
        /// Changes made in the Stripe portal (dropping the add-on another one depends on) can't be blocked like a
        /// checkout. They are reported here, after mirroring; the features stay provisioned as booked — switching
        /// them off would punish the tenant for a catalog rule they never saw.
        /// </summary>
        private static async Task ReportUnmetRequirementsAsync(TContext db, int tenantId, string subscriptionId, TenantSubscription local, CancellationToken ct)
        {
            try
            {
                var planIds = local.Items.Where(i => i.PlanId != null).Select(i => i.PlanId!.Value).Distinct().ToList();
                var addOnIds = local.Items.Where(i => i.AddOnId != null).Select(i => i.AddOnId!.Value).Distinct().ToList();
                foreach (var u in await AddOnRequirementRules.FindUnmetAsync(db, planIds, addOnIds, ct))
                {
                    LogEnvironment.LogEvent($"Subscription {subscriptionId} of tenant {tenantId}: add-on {u.AddOnId} ('{u.AddOnName}') requires feature '{u.RequiredFeatureKey}', which neither the plan nor another booked add-on grants. Features stay provisioned as booked.", LogSeverity.Warning, "StripeBilling");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Only a report: it must never keep the mirror from provisioning the features.
                LogEnvironment.LogEvent($"Could not check the add-on requirements of subscription {subscriptionId} (tenant {tenantId}): {ex.OutlineException()}", LogSeverity.Error, "StripeBilling");
            }
        }

        private async Task<bool> IsLiveAtStripeAsync(string subscriptionId, CancellationToken ct)
        {
            try
            {
                var mirrored = await new SubscriptionService(client).GetAsync(subscriptionId, cancellationToken: ct);
                return StripeMapping.ToSubscriptionStatus(mirrored.Status).IsLive();
            }
            catch (StripeException ex) when (ex.HttpStatusCode == HttpStatusCode.NotFound)
            {
                LogEnvironment.LogEvent($"Mirrored subscription {subscriptionId} is unknown to Stripe; treating it as ended: {ex.OutlineException()}", LogSeverity.Warning, "StripeBilling");
                return false;
            }
        }

        internal static int? ParseTenantId(IDictionary<string, string>? metadata)
        {
            if (metadata != null
                && metadata.TryGetValue("tenantId", out var raw)
                && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                return id;
            }

            return null;
        }
    }
}
