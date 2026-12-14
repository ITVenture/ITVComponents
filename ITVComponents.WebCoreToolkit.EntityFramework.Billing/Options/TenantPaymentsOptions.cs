using System.Collections.Generic;
using ITVComponents.WebCoreToolkit.Configuration;

namespace ITVComponents.WebCoreToolkit.EntityFramework.Billing.Options
{
    /// <summary>
    /// Everything axis B needs, in ONE global setting (<c>TenantPayments</c>), read through
    /// <c>IGlobalSettings&lt;TenantPaymentsOptions&gt;</c>.
    /// <para>
    /// Deliberately GLOBAL and not tenant-scoped: scoped settings are writable through the tenant settings page
    /// (<c>Tenants.WriteSettings</c>), so a tenant could set its own commission to zero. Should per-tenant rates
    /// ever be needed they belong in a table only the platform admin can write — not in the hierarchy settings.
    /// </para>
    /// The provider API key is NOT repeated here: it keeps coming from <c>Billing:Stripe</c>, both axes share
    /// one platform account.
    /// <para>
    /// Everything ABOVE <see cref="Stripe"/> is the platform's own decision - commission, waiver, currency,
    /// how long a payment page lives. What belongs to one provider sits in its own sub-object, so a second
    /// provider adds its block next to it instead of widening this one.
    /// </para>
    /// </summary>
    [SettingName("TenantPayments")]
    public class TenantPaymentsOptions
    {
        /// <summary>
        /// Master switch. With this off, service and views refuse to work even when the feature is active for the
        /// tenant — the deployment always wins over the entitlement.
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>ISO-4217 currency used when the caller does not name one.</summary>
        public string DefaultCurrency { get; set; } = "CHF";

        /// <summary>
        /// Country for new connected accounts when it cannot be derived from the tenant's billing profile.
        /// Careful: the provider fixes the country at creation and never lets it change again.
        /// </summary>
        public string DefaultCountry { get; set; } = "CH";

        /// <summary>How the platform's commission per sale is computed.</summary>
        public ApplicationFeeOptions ApplicationFee { get; set; } = new();

        /// <summary>
        /// When true a sale needs the payout capability, not just the card-payments one. Stricter, but keeps
        /// money from piling up on an account that has no way to pay it out.
        /// <para>
        /// Mind the v2 asymmetry before switching this on: the payout capability cannot be REQUESTED when the
        /// account is created - only <c>stripe_transfers</c> can - so whether it ever reads <c>active</c> is the
        /// provider's call. On a deployment where it stays dormant, this option keeps every shop from selling.
        /// </para>
        /// </summary>
        public bool RequirePayoutsEnabled { get; set; }

        /// <summary>
        /// Give the commission back proportionally when a sale is refunded. Default true: with false the tenant
        /// refunds the full amount to the end customer while the platform keeps its cut of a reversed deal — the
        /// tenant pays for cancelling. Keeping the fee must be a decision, not the fallout of a default.
        /// </summary>
        public bool RefundApplicationFeeByDefault { get; set; } = true;

        /// <summary>
        /// Take the e-mail the end customer entered on the provider's payment page into
        /// <c>TenantSale.CustomerEmail</c> once the sale is paid. Off unless explicitly switched on.
        /// <para>
        /// Off by default because it is a question of PURPOSE, not of convenience: the customer gave that
        /// address to the PROVIDER so the provider would send a payment confirmation. Copying it into the
        /// host's database serves a different purpose, and a host that does not need it should not receive it.
        /// Switching this on makes that a decision somebody took.
        /// </para>
        /// <para>
        /// Only ever FILLS an empty field — an address the host set itself stays untouched, because a
        /// correction typed on the payment page cannot know what the host's value is attached to.
        /// </para>
        /// </summary>
        public bool CaptureCustomerEmail { get; set; }

        /// <summary>Suffix on the end customer's statement, max. 22 characters.</summary>
        public string? StatementDescriptorSuffix { get; set; }

        /// <summary>Lifetime of a hosted payment page in minutes (the provider allows 30..1440).</summary>
        public int CheckoutExpiryMinutes { get; set; } = 60;

        /// <summary>Volume-based waiver of the subscription base fee. Off unless explicitly switched on.</summary>
        public VolumeWaiverOptions VolumeWaiver { get; set; } = new();

        /// <summary>
        /// What only Stripe Connect needs. Its own object so the neutral settings above stay readable - and so a
        /// second provider can sit beside it rather than inside it.
        /// </summary>
        public StripeConnectOptions Stripe { get; set; } = new();

        /// <summary>
        /// How long a paid terminal sale waits for its card receipt before the observers are told without it,
        /// in seconds. Default 60.
        /// </summary>
        /// <remarks>
        /// Only matters when a provider webhook reports the payment before the terminal answers. The terminal
        /// usually answers within seconds; the deadline covers a till that restarted mid-payment and never asks
        /// again — without it, the sale would be paid but never booked.
        /// </remarks>
        public int ReceiptWaitSeconds { get; set; } = 60;

        /// <summary>
        /// How often the background sweep looks for terminal sales still waiting for their receipt, in seconds.
        /// Default 5.
        /// </summary>
        public int ReceiptPollSeconds { get; set; } = 5;

        /// <summary>
        /// After how many seconds without anyone asking an open terminal sale is asked about in the background,
        /// through the same router the till uses. Default 120; 0 or less switches the background reconciliation off.
        /// </summary>
        /// <remarks>
        /// The case: the payment was started at the terminal and then the till was gone (browser closed, PC
        /// crashed, network down). Paths without a back channel (agent, Stripe Terminal, Payrexx ECR) would
        /// otherwise stay <c>Pending</c> for good, although the customer has paid. While the till keeps asking,
        /// the sale's <c>Updated</c> stays fresh and the background leaves it alone.
        /// </remarks>
        public int TerminalReconcileAfterSeconds { get; set; } = 120;

        /// <summary>How often the background asks about one open terminal sale, in seconds. Default 60.</summary>
        public int TerminalReconcileIntervalSeconds { get; set; } = 60;

        /// <summary>
        /// How long the background keeps asking about an open terminal sale, in hours, counted from its start.
        /// Default 24.
        /// </summary>
        /// <remarks>
        /// Afterwards the sale stays <c>Pending</c> — it is still not known whether the card was charged, so it is
        /// neither cancelled nor failed — and an error is logged once. It stays visible in the sales overview.
        /// </remarks>
        public int TerminalReconcileMaxAgeHours { get; set; } = 24;
    }

    /// <summary>
    /// Commission model: <c>fee = amount * bp / 10000 + fixed</c>, rounded to whole minor units, then clamped to
    /// [<see cref="MinMinor"/>, <see cref="MaxMinor"/>] and hard-clamped to [0, amount].
    /// </summary>
    public class ApplicationFeeOptions
    {
        /// <summary>Share in basis points (250 = 2.5 %). Integer on purpose — no floating-point surprises.</summary>
        public int PercentBasisPoints { get; set; }

        /// <summary>Fixed surcharge in minor units, added on top of the percentage.</summary>
        public long FixedMinor { get; set; }

        /// <summary>Lower bound in minor units (0 = none).</summary>
        public long MinMinor { get; set; }

        /// <summary>Upper bound in minor units (0 = none).</summary>
        public long MaxMinor { get; set; }

        /// <summary>
        /// Deviating rates per currency, key = ISO-4217. A match replaces the base values COMPLETELY, not field
        /// by field — a half-overridden rate is the kind of thing nobody notices until the invoice.
        /// </summary>
        public Dictionary<string, ApplicationFeeOptions>? PerCurrency { get; set; }
    }

    /// <summary>How the base fee is waived once the tenant's turnover reaches the threshold.</summary>
    public enum WaiverMode
    {
        /// <summary>Full waiver from the threshold upwards. Simple to explain; accepts the earnings dent below it.</summary>
        Hard = 0,

        /// <summary>Proportional waiver, linear over a band below the threshold. No dent — if the band is wide enough.</summary>
        Sliding = 1
    }

    /// <summary>
    /// Volume-based waiver of the subscription base fee (axis B feeding back into axis A). Measured exactly ONCE
    /// per invoice, over the period that has closed.
    /// </summary>
    public class VolumeWaiverOptions
    {
        /// <summary>Off unless set.</summary>
        public bool Enabled { get; set; }

        /// <summary>
        /// <see cref="WaiverMode.Hard"/> (default) or <see cref="WaiverMode.Sliding"/>.
        /// </summary>
        public WaiverMode Mode { get; set; } = WaiverMode.Hard;

        /// <summary>Net turnover of the closed period in minor units at which the fee is waived in full.</summary>
        public long ThresholdMinor { get; set; }

        /// <summary>
        /// Start of the sliding band. Only read for <see cref="WaiverMode.Sliding"/> and then it must lie between
        /// 0 and <see cref="ThresholdMinor"/>. An invalid value falls back to <see cref="WaiverMode.Hard"/> with a
        /// warning in the log — a visibly conservative waiver beats a quietly wrong one.
        /// </summary>
        public long WaiverRampStartMinor { get; set; }

        /// <summary>
        /// Keys of the plans/add-ons whose invoice position may be waived. Empty = nothing: fail-closed, so a
        /// whole plan is never given away by omission.
        /// </summary>
        public string[] WaivablePlanKeys { get; set; } = [];

        /// <summary>Deviating thresholds per currency, key = ISO-4217.</summary>
        public Dictionary<string, VolumeWaiverOptions>? PerCurrency { get; set; }
    }

    /// <summary>The connection details of Stripe Connect - meaningless to any other provider.</summary>
    public class StripeConnectOptions
    {
        /// <summary>
        /// Which provider dashboard new connected accounts get: <c>express</c>, <c>full</c> or <c>none</c>.
        /// <para>
        /// This replaces the old account type. Connected accounts are created through the provider's v2 API,
        /// where an account is described by the configurations applied to it rather than by a type chosen up
        /// front - the platform says "this account is a merchant and a recipient", and the dashboard follows.
        /// The v1 creation path is not offered any more: the provider refuses it for every integration set up
        /// after its cut-off, so keeping it would work on the deployments that need it least.
        /// </para>
        /// </summary>
        public string DashboardType { get; set; } = "express";

        /// <summary>
        /// <c>direct</c> or <c>destination</c>. Only <c>direct</c> is implemented — with destination charges the
        /// PLATFORM becomes merchant of record, which is a tax decision and not a configuration switch.
        /// </summary>
        public string ChargeType { get; set; } = "direct";

        /// <summary>
        /// Who collects the provider's fees from a connected account: <c>stripe</c> (default),
        /// <c>application</c>, <c>application_custom</c> or <c>application_express</c>.
        /// <para>
        /// In v1 this followed silently from the account type; v2 makes it an explicit decision, and it is a
        /// decision about money: with <c>application</c> the PLATFORM is billed the provider's fees and has to
        /// get them back from the tenant itself. The default keeps the behaviour an express account had.
        /// </para>
        /// </summary>
        public string FeesCollector { get; set; } = "stripe";

        /// <summary>
        /// Who carries the losses from disputes and negative balances: <c>stripe</c> (default) or
        /// <c>application</c>. See <see cref="FeesCollector"/> - with <c>application</c> a chargeback against a
        /// tenant lands on the platform's balance.
        /// <para>
        /// Whoever prices the account carries its losses: <see cref="FeesCollector"/> <c>stripe</c> requires
        /// <c>stripe</c> here, and account creation refuses the other combination before calling the provider.
        /// Fixed per account once created - changing it affects new accounts only.
        /// </para>
        /// </summary>
        public string LossesCollector { get; set; } = "stripe";

        /// <summary>
        /// Signing secret of the CONNECT webhook endpoint (<c>whsec_...</c>). A separate endpoint with its own
        /// secret — mixing connect events into the platform endpoint would mean trying both secrets blindly.
        /// </summary>
        public string ConnectWebhookSecret { get; set; } = string.Empty;

        /// <summary>
        /// Signing secret of the v2 EVENT DESTINATION (<c>whsec_...</c>). Empty falls back to
        /// <see cref="ConnectWebhookSecret"/>.
        /// <para>
        /// A second secret because v2 is a second subscription: connected accounts are created through the v2
        /// API and report themselves through v2 event notifications, which the provider delivers to an event
        /// destination of its own with its own secret. Without this, the account mirror never learns that a shop
        /// was restricted - and a shop that may no longer take money would keep selling until someone opens its
        /// page. The fallback covers the setup where both point at the same endpoint with the same secret.
        /// </para>
        /// </summary>
        public string ConnectV2WebhookSecret { get; set; } = string.Empty;

    }
}
