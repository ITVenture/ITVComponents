using System;

namespace ITVComponents.WebCoreToolkit.EntityFramework.Billing.Payments
{
    /// <summary>
    /// Refusal of a payments operation, carrying a resource KEY rather than a finished sentence.
    /// <para>
    /// The tenant reads these in the user interface, in its own language — so the service names the reason and
    /// the view translates it. A German string thrown from the service layer would be untranslatable by the time
    /// it reaches the page.
    /// </para>
    /// Every precondition gets its OWN code. A single "not possible" would be worthless in support, which is
    /// exactly the situation these codes exist to avoid.
    /// </summary>
    public class TenantPaymentException : Exception
    {
        public TenantPaymentException(string code, string message) : base(message)
        {
            Code = code;
        }

        public TenantPaymentException(string code, string message, Exception innerException) : base(message, innerException)
        {
            Code = code;
        }

        /// <summary>Resource key of the reason; see <see cref="PaymentErrorCodes"/>.</summary>
        public string Code { get; }
    }

    /// <summary>Reasons a payments operation can be refused. Each is a resource key in the payment views.</summary>
    public static class PaymentErrorCodes
    {
        /// <summary>The module is switched off for the whole deployment.</summary>
        public const string Disabled = "Payments_Error_Disabled";

        /// <summary>The tenant does not hold the payments feature.</summary>
        public const string FeatureMissing = "Payments_Error_FeatureMissing";

        /// <summary>
        /// The acting user is not allowed to do this.
        /// </summary>
        /// <remarks>
        /// Eigener Code und nicht <see cref="ProviderError"/>: eine Absage aus Rechtegruenden ist keine
        /// Stoerung. Wer sie als Anbieterfehler ausgibt, schickt die Fehlersuche zum Anbieter, waehrend
        /// in Wahrheit eine Berechtigung fehlt.
        /// </remarks>
        public const string NotPermitted = "Payments_Error_NotPermitted";

        /// <summary>No connected account exists for the tenant yet.</summary>
        public const string NoAccount = "Payments_Error_NoAccount";

        /// <summary>
        /// The tenant has not supplied what the provider needs before an account can be created at all - country,
        /// contact address, legal form. Its own code because it is the only one of these the tenant can fix
        /// alone, and the view sends them to the right tab instead of showing a provider message about an API.
        /// </summary>
        public const string ProfileIncomplete = "Payments_Error_ProfileIncomplete";

        /// <summary>The connected account may not accept payments (yet).</summary>
        public const string ChargesDisabled = "Payments_Error_ChargesDisabled";

        /// <summary>Payouts are not enabled and the configuration insists on them before selling.</summary>
        public const string PayoutsDisabled = "Payments_Error_PayoutsDisabled";

        /// <summary>The tenant severed the connection between platform and account.</summary>
        public const string Disconnected = "Payments_Error_Disconnected";

        /// <summary>Amount is zero or negative, or the currency is missing.</summary>
        public const string InvalidAmount = "Payments_Error_InvalidAmount";

        /// <summary>No such sale.</summary>
        public const string SaleNotFound = "Payments_Error_SaleNotFound";

        /// <summary>The sale was never paid, so there is nothing to refund.</summary>
        public const string SaleNotRefundable = "Payments_Error_SaleNotRefundable";

        /// <summary>The requested refund exceeds what is left of the sale.</summary>
        public const string RefundExceedsAmount = "Payments_Error_RefundExceedsAmount";

        /// <summary>The sale has no charge on record — the payment never reached that stage.</summary>
        public const string MissingCharge = "Payments_Error_MissingCharge";

        /// <summary>The provider refused the call. The provider's own message travels in the exception message.</summary>
        public const string ProviderError = "Payments_Error_ProviderError";

        /// <summary>
        /// A sale is settled by hand without a reason. The reason is the only record of why money was booked (or
        /// written off) without the provider saying so - it is mandatory.
        /// </summary>
        public const string ReasonRequired = "Payments_Error_ReasonRequired";

        /// <summary>A configured charge type other than direct charges, which is not implemented.</summary>
        public const string UnsupportedChargeType = "Payments_Error_UnsupportedChargeType";

        /// <summary>
        /// The configured combination of fees and liability is one the provider does not serve: it prices the
        /// account (fees collected by the provider) while the platform is to carry the losses. Its own code
        /// because the remedy is a configuration decision with money attached - not something a retry or a
        /// support ticket fixes.
        /// </summary>
        public const string UnsupportedAccountConfiguration = "Payments_Error_UnsupportedAccountConfiguration";

        /// <summary>
        /// Der eigene Zugang des Mandanten bei diesem Anbieter laesst sich nicht verwenden: die Anbindung kann ihn
        /// (noch) nicht, die Zugangsdaten fehlen, oder die Anmeldung muss erneuert werden.
        /// </summary>
        /// <remarks>
        /// Eigener Code, weil die Abhilfe beim Mandanten liegt (Zugang neu verbinden) und nicht beim Anbieter.
        /// Und weil die naheliegende "Abhilfe" im Code - auf den Plattform-Zugang ausweichen - genau das ist,
        /// was nie passieren darf: das Geld ginge auf ein Konto, das der Mandant nicht gewaehlt hat.
        /// </remarks>
        public const string OwnAccessUnavailable = "Payments_Error_OwnAccessUnavailable";

        /// <summary>Angaben in einer Maske fehlen oder passen nicht (eigener Zugang, Gerät).</summary>
        public const string InvalidSettings = "Payments_Error_InvalidSettings";
    }
}
