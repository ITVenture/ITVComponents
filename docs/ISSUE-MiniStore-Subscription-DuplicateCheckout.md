# ISSUE: Abo – ein ausbleibender Webhook führt zu parallelen Abos, und deren Kündigung entzieht dem Mandanten die Features

**Status:** behoben (Leitfaden §140, ab 5.0.0-PRE292) · **Datum:** 2026-12-07 · **Version:** 5.0.0-PRE291 ·
**Quelle:** MiniStore, Abo-Abschluss eines neuen Ladens (Achse A, `SubscriptionSettings` → `StripeCheckoutSessionFactory`)

## Was passiert ist

Lokal kam `/billing/webhook` nicht an (die Weiterleitung von `stripe listen` fehlte, Fehler auf unserer Seite). Die
Kasse bei Stripe lief jedes Mal sauber durch, die Abo-Seite blieb aber auf „ausstehend“ und bot erneut die Kasse an.
Nach vier Versuchen hatte derselbe Mandant (8) **vier** Stripe-Abos (`trialing`), alle mit `metadata.tenantId = 8` und
auf denselben Kunden.

Produktiv passiert dasselbe, sobald ein Webhook verspätet kommt oder ausfällt (Abonnement deaktiviert, Geheimnis
falsch, Ausfall) und der Ladeninhaber es nochmals versucht.

## Befund 1: die Sperre gegen ein zweites Abo prüft nur den lokalen Spiegel

`StripeCheckoutSessionFactory.CreateCheckoutSessionAsync` sperrt mit `existing.IsLive()` auf `TenantSubscriptions`.
Solange kein Webhook da war, ist die Zeile dort nicht live (oder enthält nur die `ProviderCustomerId` aus
`EnsureTenantCustomerAsync`), und die nächste `subscription`-Kasse wird angelegt.

**Vorschlag:** Vor dem Anlegen bei Stripe nachfragen, ob der Kunde (`ProviderCustomerId` ist ja schon gesetzt) ein Abo
in `active`/`trialing`/`past_due`/`incomplete` hat (`SubscriptionService.ListAsync(Customer = …, Status = "all")`).
Gibt es eins, den lokalen Spiegel daraus nachziehen (`UpsertAndProvisionAsync`) und keine neue Kasse anlegen. Das macht
den Webhook für diesen Fall zur Beschleunigung statt zur Voraussetzung. Ebenso nützlich: die Rückkehrseite
(`successUrl`) holt sich das Abo über die Session-Id (`checkout.session` → `subscription`), statt nur auf den Webhook
zu warten.

## Befund 2: die Kündigung eines PARALLELEN Abos entzieht dem Mandanten alle Features

`StripeWebhookHandler.CancelAsync` sucht die Zeile über `ProviderSubscriptionId == sub.Id`. Findet es keine, nimmt es
den Mandanten aus `metadata.tenantId` und ruft

```csharp
await provisioner.SyncAsync(tenantId.Value, Array.Empty<string>(), null, null, ct);
```

Bei einem parallelen Abo ist das genau der falsche Mandant-Treffer: Der Spiegel zeigt auf das behaltene Abo, das
gekündigte Duplikat findet keine Zeile, und der Mandant verliert alle Features, obwohl sein echtes Abo weiterläuft.
Wer die Duplikate aus Befund 1 aufräumt (oder Stripe sie nach der Testphase wegen fehlender Zahlung beendet), sperrt
damit den Laden.

Bemerkt haben wir das beim Aufräumen. Die Duplikate wurden deshalb gekündigt, während die Weiterleitung aus war.

**Vorschlag:** Den Rückfall auf `metadata.tenantId` nur nehmen, wenn der Mandant **kein** anderes Abo im Spiegel hat
(oder dessen `ProviderSubscriptionId` gleich `sub.Id` bzw. leer ist). Sonst nur protokollieren
(„Deleted subscription {sub} is not the tenant's current subscription {current}; features left unchanged.“).

## Umgehung in MiniStore

Keine im Code. `scripts/Start-StripeWebhookProxy.ps1` leitet jetzt auch `/billing/webhook` weiter. Die drei Duplikate
sind bei Stripe von Hand gekündigt.
