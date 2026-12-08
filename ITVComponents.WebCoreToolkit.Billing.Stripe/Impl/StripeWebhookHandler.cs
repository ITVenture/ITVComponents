using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.Helpers;
using ITVComponents.Logging;
using ITVComponents.WebCoreToolkit.Billing.Stripe.Abstractions;
using ITVComponents.WebCoreToolkit.Billing.Stripe.Options;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing.Abstractions;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Stripe;

namespace ITVComponents.WebCoreToolkit.Billing.Stripe.Impl
{
    /// <summary>
    /// Verifies Stripe webhook events and reconciles the local subscription mirror + feature entitlements through
    /// <see cref="StripeSubscriptionMirror{TContext}"/>. The tenant id travels in subscription metadata (stamped at checkout).
    /// </summary>
    public class StripeWebhookHandler<TContext> : IStripeWebhookHandler
        where TContext : DbContext, IBillingContext
    {
        private readonly IDbContextFactory<TContext> dbFactory;
        private readonly StripeSubscriptionMirror<TContext> mirror;
        private readonly StripeOptions options;
        private readonly IEnumerable<IVolumeWaiverProcessor> waiverProcessors;

        public StripeWebhookHandler(IDbContextFactory<TContext> dbFactory, StripeSubscriptionMirror<TContext> mirror, IOptions<StripeOptions> options,
            IEnumerable<IVolumeWaiverProcessor> waiverProcessors)
        {
            this.dbFactory = dbFactory;
            this.mirror = mirror;
            this.options = options.Value;
            // Resolved as a collection on purpose: the payments branch is opt-in, and its absence must not turn
            // subscription webhooks into a container resolution failure.
            this.waiverProcessors = waiverProcessors;
        }

        public async Task HandleAsync(string payload, string signatureHeader, CancellationToken cancellationToken = default)
        {
            var stripeEvent = StripeWebhookEvents.Construct(payload, signatureHeader, options.WebhookSecret);

            switch (stripeEvent.Type)
            {
                case EventTypes.CustomerSubscriptionCreated:
                case EventTypes.CustomerSubscriptionUpdated:
                    if (stripeEvent.Data.Object is Subscription sub)
                    {
                        await mirror.ApplyAsync(sub, cancellationToken);
                    }

                    break;
                case EventTypes.CustomerSubscriptionDeleted:
                    if (stripeEvent.Data.Object is Subscription deleted)
                    {
                        await mirror.CancelAsync(deleted, cancellationToken);
                    }

                    break;
                case EventTypes.InvoicePaymentFailed:
                    if (stripeEvent.Data.Object is Invoice invoice)
                    {
                        await MarkPastDueAsync(invoice, cancellationToken);
                    }

                    break;
                case EventTypes.InvoiceCreated:
                    // The volume-based waiver of the base fee. It hangs on the PLATFORM webhook, not the connect
                    // one: what is being discounted is the tenant's own subscription invoice. The window before
                    // the invoice finalizes is roughly an hour, so this must not be deferred.
                    if (stripeEvent.Data.Object is Invoice created && !string.IsNullOrEmpty(created.Id))
                    {
                        foreach (var processor in waiverProcessors)
                        {
                            await processor.ProcessInvoiceCreatedAsync(created.Id, cancellationToken);
                        }
                    }

                    break;
            }
        }

        private async Task MarkPastDueAsync(Invoice invoice, CancellationToken ct)
        {
            // The invoice→subscription link moved around across API versions; key off the stable customer id.
            if (string.IsNullOrEmpty(invoice.CustomerId))
            {
                LogEnvironment.LogEvent($"Failed invoice {invoice.Id} carries no customer id; no subscription was marked past due.", LogSeverity.Warning, "StripeBilling");
                return;
            }

            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var subs = await db.TenantSubscriptions
                .Where(s => s.ProviderCustomerId == invoice.CustomerId).ToListAsync(ct);
            foreach (var sub in subs)
            {
                sub.Status = SubscriptionStatus.PastDue;
                sub.Updated = DateTime.UtcNow;
            }

            if (subs.Count > 0)
            {
                await db.SaveChangesAsync(ct);
            }
        }
    }
}
