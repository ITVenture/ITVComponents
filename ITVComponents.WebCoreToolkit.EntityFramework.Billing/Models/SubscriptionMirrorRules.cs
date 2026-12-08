using System;
using System.Collections.Generic;
using System.Linq;

namespace ITVComponents.WebCoreToolkit.EntityFramework.Billing.Models
{
    /// <summary>What to do with a provider subscription that reaches the tenant's single mirror row.</summary>
    public enum MirrorUpdateDecision
    {
        /// <summary>Write the subscription into the row and provision its features.</summary>
        Apply,

        /// <summary>
        /// The row mirrors a different subscription that still counts as live locally. Ask the provider whether
        /// that one is really still live before handing the row over.
        /// </summary>
        VerifyMirroredFirst,

        /// <summary>Leave the row and the features alone: the incoming subscription is not the tenant's current one.</summary>
        Ignore
    }

    /// <summary>What a provider-side deletion does to the tenant.</summary>
    public enum MirrorCancelDecision
    {
        /// <summary>The deleted subscription is the mirrored one: mark the row canceled and revoke the features.</summary>
        CancelMirrored,

        /// <summary>
        /// No row mirrors any subscription of the tenant: revoke by tenant id (from the provider metadata). Nothing
        /// that is still running can be affected.
        /// </summary>
        RevokeUnmirrored,

        /// <summary>
        /// The tenant's row mirrors ANOTHER subscription: the deleted one was a parallel duplicate. Features stay.
        /// </summary>
        Ignore
    }

    /// <summary>
    /// Rules for keeping the single-subscription-per-tenant mirror (<see cref="TenantSubscription"/>) consistent
    /// when the provider holds more than one subscription for the tenant — which happens as soon as a webhook is
    /// late or lost and the tenant runs the checkout again.
    /// </summary>
    /// <remarks>
    /// Provider-neutral on purpose and free of I/O, so the decisions can be tested without the provider. The
    /// provider adapters do the reading and writing around them.
    /// </remarks>
    public static class SubscriptionMirrorRules
    {
        /// <summary>
        /// Decides whether <paramref name="incomingSubscriptionId"/> may be written into the tenant's row.
        /// </summary>
        /// <param name="row">The tenant's mirror row, or null if there is none yet.</param>
        /// <param name="incomingSubscriptionId">The provider subscription that arrived (webhook or reconciliation).</param>
        /// <param name="incomingStatus">Its current status at the provider.</param>
        public static MirrorUpdateDecision DecideUpdate(TenantSubscription? row, string incomingSubscriptionId, SubscriptionStatus incomingStatus)
        {
            if (row == null
                || string.IsNullOrEmpty(row.ProviderSubscriptionId)
                || string.Equals(row.ProviderSubscriptionId, incomingSubscriptionId, StringComparison.Ordinal))
            {
                return MirrorUpdateDecision.Apply;
            }

            // The row belongs to another subscription. A subscription that does not bind the tenant must never
            // take the row over: the late "updated" of a canceled duplicate would otherwise overwrite the live one.
            if (!incomingStatus.IsLive())
            {
                return MirrorUpdateDecision.Ignore;
            }

            // A live subscription may replace a mirrored one that has ended (a re-subscription after
            // cancellation). Whether the mirrored one has really ended is only certain at the provider when the
            // local row still says live — its deletion event may be the one that never came.
            return row.Status.IsLive() ? MirrorUpdateDecision.VerifyMirroredFirst : MirrorUpdateDecision.Apply;
        }

        /// <summary>Decides what the deletion of <paramref name="deletedSubscriptionId"/> means for the tenant.</summary>
        /// <param name="row">The tenant's mirror row (looked up by subscription id first, then by tenant id), or null.</param>
        /// <param name="deletedSubscriptionId">The subscription the provider reports as deleted.</param>
        public static MirrorCancelDecision DecideCancel(TenantSubscription? row, string deletedSubscriptionId)
        {
            if (row != null && string.Equals(row.ProviderSubscriptionId, deletedSubscriptionId, StringComparison.Ordinal))
            {
                return MirrorCancelDecision.CancelMirrored;
            }

            if (row == null || string.IsNullOrEmpty(row.ProviderSubscriptionId))
            {
                return MirrorCancelDecision.RevokeUnmirrored;
            }

            return MirrorCancelDecision.Ignore;
        }

        /// <summary>
        /// Picks the subscription the mirror should follow among the tenant's live subscriptions at the provider:
        /// the one already mirrored if it is among them, else the most recently created one. Null when none is live.
        /// </summary>
        public static T? PickCurrent<T>(IEnumerable<T> candidates, Func<T, string> id, Func<T, SubscriptionStatus> status,
            Func<T, DateTime> created, string? mirroredSubscriptionId) where T : class
        {
            var live = candidates.Where(c => status(c).IsLive()).ToList();
            return live.FirstOrDefault(c => !string.IsNullOrEmpty(mirroredSubscriptionId)
                                            && string.Equals(id(c), mirroredSubscriptionId, StringComparison.Ordinal))
                   ?? live.OrderByDescending(created).FirstOrDefault();
        }
    }
}
