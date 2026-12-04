# ISSUE: Modul `TenantSettings` – Mandanten-Einstellungen auf einer Seite mit Reitern

**Status:** Schritte 1–4 umgesetzt (Leitfaden §130–§133), Schritt 5 offen · **Datum:** 2026-12-04 · **Version:** 5.0.0-PRE288 · **Umfang:** nur Blazor (MVC unverändert)

## Worum es geht

Die Einstellungen, die ein Mandant für sich selbst pflegt, sind über viele Seiten und Module verteilt:
`/Onboarding/BillingProfile`, `/Account/Manage/Subscription`, `/Account/Manage/Payments/*`,
`/Account/Shares`, `/Connectivity/*` usw. Die Anwendungen auf dem Toolkit bringen weitere eigene
Einstellungsseiten mit (z.B. MiniStore `/Settings/Store`).

Ziel ist **eine** Seite für die Mandanten-Administration. Jedes Modul, ob aus dem Toolkit oder aus der
Anwendung, steuert dort Reiter bei. Ein Reiter ist eine gekapselte Blazor-Komponente mit eigenen
Abhängigkeiten, eigenen Rechten und eigenem Speichern. Die Seite kennt nur ihren Typ.

Abgrenzung: `/Security/*`, `/Util/*`, `/Billing/{Plans,AddOns,Subscriptions}`, `/Administration/Payments`
und `GlobalSettings` gehören zur **Portal**-Administration und bleiben, wo sie sind.

Vorbild ist `/Onboarding/BillingProfile` (AdminViews). Diese Seite ist schon eine Mandanten-Seite mit
Reitern (Adresse, Benutzer, Rollen-Zuordnungen, Zustimmungen, Unter-Mandanten), jeder Reiter eine eigene
Komponente mit eigenem `SecureView`. Allerdings sind die Reiter dort fest eingetragen. MiniStore macht
in `StoreSettings.razor` dasselbe noch einmal von Hand.

## Vorschlag

### 1. Vertrag (`ITVComponents.WebCoreToolkit.Blazor`, ohne MudBlazor-Bezug)

```csharp
services.RegisterSettingsModule<StoreReceiptSettings>(m =>
{
    m.Key = "store.receipt";                 // stabil, Deep-Link /TenantSettings/store.receipt
    m.TitleResource = typeof(StoreMessages); // resx (§108); alternativ m.Title als Klartext
    m.TitleKey = "Settings_Receipt";
    m.Icon = Icons.Material.Filled.Receipt;  // SVG-String
    m.Order = 500;
    m.RequiredPermissions = "Store.Settings.Write";
    m.RequiredFeatures = "MiniStore.Core";
    m.LegacyRoute = "/Settings/Store";       // optional, siehe 3.
});
```

- Jeder Aufruf legt einen `SettingsModuleDescriptor` als Singleton ins DI. Die Seite und die Umleitung
  lesen sie über einen `ISettingsModuleRegistry`. Dieser fasst die Descriptoren, die Abschaltliste (2.) und
  den Aktiv-Schalter der Seite zusammen.
- **Doppelter Key:** Der erste gewinnt, der zweite wird als Fehler protokolliert. Nichts wird still
  überschrieben.
- **Abhängigkeiten:** Die Komponente injiziert sie selbst. Die Registrierungs-Erweiterung des Moduls legt
  sie ins DI, wie bisher (`AddMudBlazorBillingViews` usw.).
- **Kontext:** Jeder Reiter bekommt den Kontext als `CascadingValue<TenantSettingsContext>`. Darin stehen
  der Key des Reiters, ob das Gerät schmal ist (xs) und der aktuelle Mandant (`PermissionPrefix`). Den Baum-Modus
  enthält er nicht: Ein Modul meldet Baum-Reiter nur im Baum-Modus an. Die Reiter müssen den
  Mandanten nicht mehr selbst auflösen.
- **Speichern:** Jeder Reiter speichert selbst. Es gibt kein gemeinsames Speichern und keine Transaktion
  über mehrere Module.
- **Toolkit-Module registrieren ihre Reiter selbst, sobald ihre Views aktiv sind.** Ein Descriptor kostet
  nichts, auch wenn die Seite aus ist. So bleibt die Frage „welche Reiter gibt es?“ beim Modul, und die
  Frage „welche zeige ich?“ beim Host.

### 2. Seite und Schalter (AdminViews)

Die Seite ist eine Basis-View und gehört deshalb zu AdminViews. Eingeschaltet wird sie im WebPart von
AdminViews über einen neuen Abschnitt neben `Onboarding` und `Help`:

```json
"TenantSettings": {
  "Activate": true,
  "DisabledModules": [ "payments.terminals", "connectivity.clientapps", "connectivity.devicepairing" ]
}
```

- **Einzeln abschalten:** `DisabledModules` blendet Reiter über ihren Key aus. Gedacht für Hosts, die
  Systemansichten in eigenen, zusammengefassten Seiten anbieten. Beispiel MiniStore: Die Kasse fasst
  Zahlterminals, Agent und Geräte zusammen, deshalb werden die Systemansichten dafür ausgeblendet.
  - Ein Eintrag darf auf `.*` enden (`payments.*`).
  - Ein Eintrag, der beim Start auf keinen registrierten Key passt, wird als **Warnung** protokolliert,
    damit Tippfehler auffallen.
  - Im Code gibt es zusätzlich `services.DisableSettingsModule("key")` für Hosts, die das nicht in der
    Konfiguration haben wollen.
- **Route:** `/TenantSettings/{Section?}`, InteractiveServer.
- **Reiter ohne Recht oder Feature werden ausgeblendet** (dieselbe Prüfung wie `SecureView`). Bleibt kein
  Reiter übrig, zeigt die Seite einen Hinweis.
- **Deep-Link:** Ein unbekannter oder ausgeblendeter Key führt auf den ersten sichtbaren Reiter. Der
  Reiterwechsel ersetzt die URL (`replace`, ohne Neuladen).
- **Laden:** `KeepPanelsAlive=false`, nur der offene Reiter wird gebaut und lädt seine Handler.
- **Darstellung:** Ab `md` stehen die Reiter senkrecht links. Auf `xs` zeigen sie nur ihr Icon, mit Tooltip
  und `aria-label`, wie heute im Onboarding-Admin.
- **Menü:** Der Host legt einen Navigationseintrag `/TenantSettings` an. Die bisherigen Einträge kann er
  entfernen.

### 3. Alte Routen bleiben

Jede bisherige Seite behält ihre `@page`-Route. Sie wird zu einer dünnen Hülle um die Reiter-Komponente.
Beim Aufruf wird **umgeleitet**, wenn alle drei Bedingungen zutreffen:

1. TenantSettings ist aktiv,
2. der zugehörige Reiter ist registriert und nicht abgeschaltet,
3. der Benutzer darf den Reiter sehen.

Dann geht es per `NavigateTo(…, replace: true)` auf `/TenantSettings/<key>`. **Sonst** zeigt die Hülle die
Komponente direkt, wie bisher.

Das ist technisch ohne Weiteres möglich, denn die Prüfung läuft in `OnInitialized(Async)`. Auf einer
statisch gerenderten Seite wird daraus ein HTTP-Redirect, auf einer interaktiven eine Client-Navigation.
Bedingung 2 sorgt dafür, dass ein vom Host abgeschalteter Reiter über seine alte Route erreichbar bleibt.
MiniStore kann `/Connectivity/ClientApps` also weiter direkt verlinken. Bedingung 3 lässt Benutzer, die die
Seite über ein anderes Recht nutzen (etwa die Portal-Administration bei ClientApps), auf der alten Seite.

Dafür gibt es eine gemeinsame Komponente `<SettingsModuleRedirect Key="…">` mit `ChildContent` für den
Direktaufruf, damit nicht jede Hülle die Logik wiederholt. **Nicht breaking:** Ein Host ohne den neuen
Schalter merkt nichts.

### 4. Reiter aus dem Toolkit

| Heute | Modul | Key | Bemerkung |
|---|---|---|---|
| `/Onboarding/BillingProfile`, Reiter Adresse | AdminViews/Onboarding | `tenant.address` | Muss aus der Seite herausgelöst werden; die anderen Reiter sind schon Komponenten. |
| … Reiter Benutzer | AdminViews/Onboarding | `tenant.users` | `EmployeesTab` |
| … Reiter Rollen-Zuordnungen | AdminViews/Onboarding | `tenant.rolemappings` | `RoleMappingsTab` |
| … Reiter Zustimmungen | AdminViews/Onboarding | `tenant.consents` | `ConsentsTab` |
| … Reiter Unter-Mandanten | AdminViews/Onboarding | `tenant.subtenants` | nur im Baum-Modus registriert |
| Sprache und Zeitzone des Mandanten | AdminViews/Onboarding | `tenant.locale` | **neu**, auf Basis von `TenantLocaleFields`; ersetzt den eigenen Teil in MiniStore `StoreSettings` |
| `/Account/Manage/Subscription` | BillingViews | `billing.subscription` | |
| `/Account/Manage/Payments` | BillingViews | `payments.account` | nur mit `PaymentViews:ActivatePaymentViews` |
| `/Account/Manage/Payments/OwnAccess` | BillingViews | `payments.ownaccess` | dto. |
| `/Account/Manage/Payments/Terminals` | BillingViews | `payments.terminals` | nur mit `ActivateTerminalViews` |
| `/Account/Shares` | AdminViews/TSV | `sharing.shares` | |
| `/Connectivity/ClientApps` | AdminViews/TSV | `connectivity.clientapps` | wird auch von der Portal-Administration genutzt, siehe 3. |
| `/Connectivity/DevicePairing` | AdminViews/TSV | `connectivity.devicepairing` | dto. |
| `/Connectivity/Services`, nur Zugangsdaten | AdminViews/TSV | `connectivity.credentials` | Eigene Komponente mit Seite `/Connectivity/Credentials` und neuem Recht `Services.Connections.ManageCredentials`; `/Connectivity/Services` bleibt Portal-Administration (§133.1). |

**Rücksprung-URLs:** Die Stripe-Kontoeinrichtung und der Zugangs-Assistent springen per
`NavigateTo(forceLoad)` auf die alte Route zurück. Dank 3. landet man trotzdem richtig. Sauberer ist es,
den Rücksprung direkt auf den Deep-Link zu setzen, wenn der Reiter aktiv ist.

**Bleiben eigenständig:**
- `Account/Manage/*` (Profil, 2FA, Passkeys): Einstellungen der Person, nicht des Mandanten, und statisch
  gerendert.
- `Payments/Sales`: ein Bericht.
- `Workflow/Retention`: Betrieb.
- die Portal-Administration (siehe oben).

### 5. MiniStore

- `StoreSettings` wird in Reiter aufgeteilt: `store.general`, `store.receipt`, `store.accounting`. Der
  letzte bettet VatRates und AccountingGroups ein.
- Sprache und Zeitzone fallen in `StoreSettings` weg, das übernimmt `tenant.locale`.
- `/Settings/Store` wird zur Hülle mit Umleitung.
- MiniStore schaltet TenantSettings ein und blendet die Systemansichten aus, die die Kasse
  zusammenfasst: `payments.terminals`, `connectivity.clientapps`, `connectivity.devicepairing`.

## Reihenfolge

1. Vertrag, Registry, Seite, WebPart-Abschnitt, `SettingsModuleRedirect`, Leitfaden §130. Tests (bUnit):
   - Filtern nach Rechten und Features
   - Abschaltliste inkl. `.*`
   - Deep-Link und unbekannter Key
   - doppelter Key (geloggt)
   - Abschalteintrag ohne Treffer (Warnung)
   - Umleitung nur unter allen drei Bedingungen
2. Onboarding-Admin in Reiter aufteilen, `tenant.locale` neu, `/Onboarding/BillingProfile` als Hülle.
3. BillingViews: Abo und Zahlungen samt Rücksprung-URLs.
4. TSV: Freigaben, ClientApps, DevicePairing; Zugangsdaten als eigener Reiter (§133.1).
5. MiniStore stellt um (Host).

## Offen

- ~~`connectivity.credentials`: Mandanten-Teil von `/Connectivity/Services` trennbar?~~ Entschieden: eigene, schmale
  Komponente samt Recht `Services.Connections.ManageCredentials` (§133.1).
- Bewusst zurückgestellt (Entscheid 2026-12-04): Die Ansicht unterscheidet bei einem Login „von oben" nicht zwischen
  übergeordnetem Mandanten und Plattform. Dienst-Definitionen, die ein übergeordneter Mandant vererbt, erscheinen im
  Reiter `connectivity.credentials` nicht und lassen kein eigenes Login zu. Beides erst bauen, wenn es gebraucht wird.
