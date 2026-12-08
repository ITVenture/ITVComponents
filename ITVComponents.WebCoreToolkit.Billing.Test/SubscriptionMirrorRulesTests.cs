using System;
using System.Collections.Generic;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Billing.Test
{
    /// <summary>
    /// The mirror holds one subscription per tenant, the provider can hold several (a late webhook plus a retried
    /// checkout). These rules decide which one the mirror follows — and that deleting a duplicate does not lock
    /// the shop (Issue MiniStore-Subscription-DuplicateCheckout).
    /// </summary>
    [TestClass]
    public class SubscriptionMirrorRulesTests
    {
        private static TenantSubscription Row(string? subscriptionId, SubscriptionStatus status)
            => new() { TenantId = 8, ProviderCustomerId = "cus_1", ProviderSubscriptionId = subscriptionId, Status = status };

        [TestMethod]
        public void UpdateAppliesToAMissingOrEmptyOrOwnRow()
        {
            Assert.AreEqual(MirrorUpdateDecision.Apply, SubscriptionMirrorRules.DecideUpdate(null, "sub_a", SubscriptionStatus.Trialing));
            Assert.AreEqual(MirrorUpdateDecision.Apply, SubscriptionMirrorRules.DecideUpdate(Row(null, SubscriptionStatus.None), "sub_a", SubscriptionStatus.Trialing),
                "the customer-only row left by a started checkout");
            Assert.AreEqual(MirrorUpdateDecision.Apply, SubscriptionMirrorRules.DecideUpdate(Row("sub_a", SubscriptionStatus.Active), "sub_a", SubscriptionStatus.Canceled),
                "the mirrored subscription itself may always change, also to canceled");
        }

        [TestMethod]
        public void AnEndedDuplicateNeverTakesTheRowOver()
        {
            Assert.AreEqual(MirrorUpdateDecision.Ignore,
                SubscriptionMirrorRules.DecideUpdate(Row("sub_kept", SubscriptionStatus.Trialing), "sub_dup", SubscriptionStatus.Canceled));
            Assert.AreEqual(MirrorUpdateDecision.Ignore,
                SubscriptionMirrorRules.DecideUpdate(Row("sub_old", SubscriptionStatus.Canceled), "sub_dup", SubscriptionStatus.Canceled),
                "an ended subscription has nothing to mirror over another ended one");
        }

        [TestMethod]
        public void ALiveSubscriptionReplacesAnEndedOneButMustVerifyALiveOne()
        {
            Assert.AreEqual(MirrorUpdateDecision.Apply,
                SubscriptionMirrorRules.DecideUpdate(Row("sub_old", SubscriptionStatus.Canceled), "sub_new", SubscriptionStatus.Active),
                "re-subscription after cancellation");
            Assert.AreEqual(MirrorUpdateDecision.VerifyMirroredFirst,
                SubscriptionMirrorRules.DecideUpdate(Row("sub_kept", SubscriptionStatus.Trialing), "sub_dup", SubscriptionStatus.Trialing),
                "a parallel live subscription: only the provider knows whether the mirrored one still runs");
        }

        [TestMethod]
        public void DeletingAParallelDuplicateLeavesTheFeatures()
        {
            Assert.AreEqual(MirrorCancelDecision.Ignore, SubscriptionMirrorRules.DecideCancel(Row("sub_kept", SubscriptionStatus.Trialing), "sub_dup"));
            Assert.AreEqual(MirrorCancelDecision.Ignore, SubscriptionMirrorRules.DecideCancel(Row("sub_kept", SubscriptionStatus.Canceled), "sub_dup"),
                "also when the mirrored one has ended: revoking is its own deletion's business");
        }

        [TestMethod]
        public void DeletingTheMirroredOrAnUnmirroredSubscriptionRevokes()
        {
            Assert.AreEqual(MirrorCancelDecision.CancelMirrored, SubscriptionMirrorRules.DecideCancel(Row("sub_a", SubscriptionStatus.Active), "sub_a"));
            Assert.AreEqual(MirrorCancelDecision.RevokeUnmirrored, SubscriptionMirrorRules.DecideCancel(null, "sub_a"));
            Assert.AreEqual(MirrorCancelDecision.RevokeUnmirrored, SubscriptionMirrorRules.DecideCancel(Row(null, SubscriptionStatus.None), "sub_a"));
        }

        private sealed record Candidate(string Id, SubscriptionStatus Status, DateTime Created);

        [TestMethod]
        public void PickCurrentPrefersTheMirroredThenTheNewestLiveOne()
        {
            var list = new List<Candidate>
            {
                new("sub_1", SubscriptionStatus.Trialing, new DateTime(2026, 12, 1)),
                new("sub_2", SubscriptionStatus.Trialing, new DateTime(2026, 12, 3)),
                new("sub_3", SubscriptionStatus.Canceled, new DateTime(2026, 12, 5))
            };

            Assert.AreEqual("sub_1", Pick(list, "sub_1")?.Id, "the mirrored one stays while it is live");
            Assert.AreEqual("sub_2", Pick(list, null)?.Id, "otherwise the newest LIVE one");
            Assert.AreEqual("sub_2", Pick(list, "sub_3")?.Id, "an ended mirrored one is not kept");
            Assert.IsNull(Pick(new List<Candidate> { new("sub_x", SubscriptionStatus.Canceled, DateTime.UtcNow) }, null));
        }

        private static Candidate? Pick(IEnumerable<Candidate> list, string? mirrored)
            => SubscriptionMirrorRules.PickCurrent(list, c => c.Id, c => c.Status, c => c.Created, mirrored);
    }
}
