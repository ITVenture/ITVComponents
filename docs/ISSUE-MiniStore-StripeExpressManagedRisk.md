# ISSUE: Stripe Connect v2 — Express-Dashboard mit Haftung bei Stripe ist jetzt GA

**Status:** offen · **Datum:** 2026-12-14 · **Quelle:** MiniStore (Achse B, Stripe Connect) · **Betrifft:**
`ITVComponents.WebCoreToolkit.Billing.Stripe` (Stand im Quellbaum: `Stripe.net` 53.1.0 = `2026-10-28.endive`)

## Der Fall

`TenantPaymentAccountService.EnsureConfigurationServable` lehnt die Kombination `DashboardType = express` und
`LossesCollector = stripe` vor dem Aufruf ab. Begründung im Code und im Leitfaden §64.7: Stripe bedient sie nur auf einer
Preview-API-Version, und Stripe.net kann keine Preview-Version anfordern.

Stripe hat die Kombination inzwischen in eine **stabile** Version übernommen, **`2026-11-18.endive`**. Laut Changelog
bringt **Stripe.net v53.2.0** diese Version mit.

- Changelog-Eintrag:
  https://docs.stripe.com/changelog/endive/2026-11-18/express-accounts-v2-stripe-owned-pricing-negative-balance-liability
  > „You can now create Express connected accounts where Stripe manages credit and fraud risk and assumes losses from
  > unrecoverable negative balances, with either Stripe handles pricing or platform handles pricing.“
  >
  > „When you set dashboard to express, you can use either of the following combinations in defaults.responsibilities:
  > Stripe-owned pricing … fees_collector to stripe and losses_collector to stripe. Platform-owned pricing …
  > fees_collector to application and losses_collector to stripe.“
  >
  > „You set responsibilities when you add the merchant configuration to an account, and you can't update them later.“
- Changelog-Übersicht, Abschnitt „2026-11-18.endive → Connect and Accounts v2“: „Create Express accounts with Stripe
  pricing and negative balance liability in Accounts v2“.
- Managed Risk: https://docs.stripe.com/connect/risk-management/connected-accounts-with-managed-risk. Die Haftung gilt
  nur für **Direct Charges**, die das Toolkit verwendet.
- Express Dashboard: https://docs.stripe.com/connect/express-dashboard. Haftet Stripe, sind „View payments, Issue
  refunds, Manage disputes, Top up …“ im Express-Dashboard Pflicht und lassen sich nicht abschalten.

**Ein Widerspruch in Stripes eigener Doku:** Die API-Referenz zu `POST /v2/core/accounts` führt in ihrer Fehlertabelle
weiterhin `account_controller_express_dash_without_application_losses_or_fees` mit „If dashboard is express,
fees_collector must be application and losses_collector must be application.“ Vermutlich gilt das nur für ältere
Versionen. Das ist aber nur gelesen, nicht getestet.

## Betroffene Stellen

| Stelle | Heute | Gewünscht |
|---|---|---|
| `ITVComponents.WebCoreToolkit.Billing.Stripe.csproj` | `Stripe.net` 53.1.0 (`2026-10-28.endive`) | ≥ 53.2.0 (`2026-11-18.endive`). Prüfen, ob `StripeConfiguration.ApiVersion` dort wirklich `2026-11-18.endive` ist |
| `TenantPaymentAccountService.EnsureConfigurationServable` | lehnt `express` + `stripe` ab | Kombination zulassen. Stattdessen die Regeln des Changelogs prüfen: `fees_collector = stripe` verlangt `losses_collector = stripe`, `losses_collector = application` verlangt `fees_collector = application`. Eine verbotene Kombination weiterhin **vor** dem Aufruf abweisen, mit verständlichem Satz (der Grund aus dem bestehenden Kommentar gilt weiter) |
| `TenantPaymentAccountService.CreateAccountAsync` | Vorgabe `express`, wenn leer | unverändert |
| Leitfaden §64.7 | „geht derzeit nicht“ | ab welcher Toolkit-Version es geht, und dass bestehende `full`-Konten bleiben, wie sie sind |

## Vorschlag

1. Stripe.net auf die erste Version mit `2026-11-18.endive` (oder neuer auf der Linie `endive`) heben.
2. **In einer Sandbox ein Test-Konto anlegen** mit `dashboard = express`, `fees_collector = stripe`,
   `losses_collector = stripe`, Land **CH**. Dazu die Variante `fees_collector = application`. Damit ist der Widerspruch
   in der API-Referenz geklärt. Erst danach die Sperre lockern. Scheitert der Test, bitte den genauen Fehlercode
   zurückmelden (in Frage kommen auch `account_controller_unsupported_configuration_private_preview` und
   `account_creation_losses_collector_unavailable`, also eine fehlende Freischaltung der Plattform).
3. Der Dashboard-Link (`CreateDashboardLinkAsync`, `AccountLoginLinkService`) ist für ein so angelegtes Express-Konto
   einmal durchzuspielen.
4. **Webhooks:** 53.1.0 und 53.2.0 liegen beide auf der Linie `endive`. Nach §64.9 sollte deshalb **kein** Wechsel der
   Endpunkte nötig sein. Bitte im Leitfaden ausdrücklich so bestätigen oder korrigieren.
5. Leitfaden-Abschnitt mit der Mindestversion des Toolkits und dem Hinweis: Ein bestehendes Konto behält seinen Typ,
   die Responsibilities lassen sich nicht ändern. Ein Mischbestand aus `full` und `express` ist also normal, und jede
   Stelle, die den Typ braucht, liest ihn vom Konto (`TenantPaymentAccount.DashboardType`), nicht aus den Einstellungen.

## Was MiniStore danach tut

MiniStore stellt im GlobalSetting `StripePayments` `DashboardType` auf `express` um und lässt `LossesCollector` und
`FeesCollector` auf `stripe` (bei 0.1 % Kommission kann die Plattform keine Haftung tragen). Das geschieht vor dem
Produktivstart, damit möglichst keine `full`-Konten entstehen.

## Umgehung

Bis dahin bleibt MiniStore auf `DashboardType = full`. Das ist betriebsfähig, nur bekommt der Laden ein vollwertiges
Stripe-Konto, und unser Dashboard-Link liefert für ihn nichts.
