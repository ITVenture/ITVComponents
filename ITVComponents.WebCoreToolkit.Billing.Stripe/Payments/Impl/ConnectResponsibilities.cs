using System;
using ITVComponents.Logging;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing.Options;
using ITVComponents.WebCoreToolkit.EntityFramework.Billing.Payments;

namespace ITVComponents.WebCoreToolkit.Billing.Stripe.Payments.Impl
{
    /// <summary>
    /// Who is billed the provider's fees and who carries the losses of a connected account
    /// (<c>defaults.responsibilities</c> in Accounts v2): the value that is sent, and the check that refuses a
    /// combination the provider does not serve before the call goes out.
    /// </summary>
    internal static class ConnectResponsibilities
    {
        /// <summary>The provider collects the fees / carries the losses.</summary>
        internal const string Provider = "stripe";

        /// <summary>
        /// The configured responsibility, as it goes to the provider: trimmed, lower case, <c>stripe</c> when
        /// empty. One place, so <see cref="EnsureServable"/> judges exactly the value that is sent.
        /// </summary>
        internal static string Normalize(string? configured)
            => string.IsNullOrWhiteSpace(configured) ? Provider : configured.Trim().ToLowerInvariant();

        /// <summary>
        /// Refuses the combination of responsibilities the provider does not serve: the provider pricing the
        /// account (<c>FeesCollector = stripe</c>) while the platform carries its losses
        /// (<c>LossesCollector = application</c>). Whoever sets the price carries the risk - so stripe fees
        /// require stripe losses, and application losses require application fees (the same rule, read from
        /// the other end).
        /// <para>
        /// The dashboard no longer matters here. Up to API version <c>2026-10-28.endive</c> an express dashboard
        /// with the provider carrying the losses was preview-only and refused at this point;
        /// <c>2026-11-18.endive</c> (Stripe.net 53.2.0) serves it generally, both with the provider's pricing
        /// (stripe/stripe) and with the platform's (application/stripe).
        /// </para>
        /// <para>
        /// Caught BEFORE the call, because the provider answers it with "This account configuration is not
        /// supported" - a sentence that names neither which of the two settings is at fault nor how to fix it,
        /// and that would travel all the way to the shop owner.
        /// </para>
        /// </summary>
        /// <param name="tenantId">the tenant the account is created for (log only)</param>
        /// <param name="dashboard">the dashboard type the account gets (log only)</param>
        /// <param name="options">the configured connect options</param>
        /// <exception cref="TenantPaymentException">with <see cref="PaymentErrorCodes.UnsupportedAccountConfiguration"/>
        /// when the combination is not served</exception>
        internal static void EnsureServable(int tenantId, string dashboard, StripeConnectOptions options)
        {
            var fees = Normalize(options.FeesCollector);
            var losses = Normalize(options.LossesCollector);
            if (!string.Equals(fees, Provider, StringComparison.Ordinal)
                || string.Equals(losses, Provider, StringComparison.Ordinal))
            {
                return;
            }

            LogEnvironment.LogEvent(
                $"Refusing to create a connected account for tenant {tenantId} (dashboard '{dashboard}'): FeesCollector 'stripe' together with LossesCollector '{losses}' is not served by the provider - whoever prices the account carries its losses. Either set LossesCollector to 'stripe' (the provider carries negative balances), or set FeesCollector to 'application' (the PLATFORM is billed the provider's fees and recovers them itself). See Migration-Future_10-MLM.md 64.7.",
                LogSeverity.Error, "StripeConnect");

            throw new TenantPaymentException(PaymentErrorCodes.UnsupportedAccountConfiguration,
                "Die eingestellte Kombination wird vom Anbieter nicht angeboten: Er stellt die Gebuehren in "
                + "Rechnung (FeesCollector = stripe), die Haftung soll aber die Plattform tragen "
                + "(LossesCollector = application). Wer die Preise macht, traegt auch die Haftung. Entweder "
                + "haftet der Anbieter (LossesCollector = stripe) oder die Plattform uebernimmt auch die "
                + "Gebuehren (FeesCollector = application). Beides ist eine Entscheidung, keine Panne.");
        }
    }
}
