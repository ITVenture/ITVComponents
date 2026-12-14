using ITVComponents.WebCoreToolkit.Billing.Stripe.Payments.Impl;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing.Options;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing.Payments;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Stripe;

namespace ITVComponents.WebCoreToolkit.Billing.Test
{
    /// <summary>
    /// Wer die Gebuehren bezahlt und wer haftet: welche Kombination vor dem Aufruf abgewiesen wird.
    /// </summary>
    /// <remarks>
    /// Seit <c>2026-11-18.endive</c> bedient Stripe Express auch mit Haftung beim Anbieter. Abgewiesen wird nur
    /// noch: Anbieter macht die Preise, Plattform haftet.
    /// </remarks>
    [TestClass]
    public class ConnectResponsibilitiesTests
    {
        private static StripeConnectOptions Options(string? fees, string? losses)
            => new StripeConnectOptions { FeesCollector = fees!, LossesCollector = losses! };

        [TestMethod]
        [DataRow("express", "stripe", "stripe")]
        [DataRow("express", "application", "stripe")]
        [DataRow("express", "application", "application")]
        [DataRow("full", "stripe", "stripe")]
        [DataRow("express", null, null)]
        [DataRow("express", " Stripe ", "STRIPE")]
        public void ServedCombinationsPass(string dashboard, string? fees, string? losses)
        {
            ConnectResponsibilities.EnsureServable(1, dashboard, Options(fees, losses));
        }

        [TestMethod]
        [DataRow("express", "stripe", "application")]
        [DataRow("full", "stripe", "application")]
        [DataRow("express", null, "Application")]
        public void ProviderPricingWithPlatformLiabilityIsRefused(string dashboard, string? fees, string? losses)
        {
            var ex = Assert.ThrowsExactly<TenantPaymentException>(
                () => ConnectResponsibilities.EnsureServable(1, dashboard, Options(fees, losses)));
            Assert.AreEqual(PaymentErrorCodes.UnsupportedAccountConfiguration, ex.Code);
        }

        [TestMethod]
        [DataRow(null, "stripe")]
        [DataRow("  ", "stripe")]
        [DataRow(" Application ", "application")]
        public void NormalizeSendsWhatIsChecked(string? configured, string expected)
        {
            Assert.AreEqual(expected, ConnectResponsibilities.Normalize(configured));
        }

        /// <summary>
        /// Die Freigabe von Express mit Haftung beim Anbieter haengt an der API-Version, die das Paket pinnt. Faellt
        /// das Paket je hinter <c>2026-11-18</c> zurueck, muss die Sperre wieder her.
        /// </summary>
        [TestMethod]
        public void PinnedApiVersionServesExpressWithProviderLiability()
        {
            var date = StripeConfiguration.ApiVersion.Split('.')[0];
            Assert.IsTrue(string.CompareOrdinal(date, "2026-11-18") >= 0, $"API-Version {StripeConfiguration.ApiVersion} ist aelter als 2026-11-18.endive.");
        }
    }
}
