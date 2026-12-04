# ISSUE: `/TenantSettings` – CSS der linken Reiterleiste trifft auch Reiter innerhalb eines Reiters

**Status:** umgesetzt in 5.0.0-PRE291 (Leitfaden §139; Ausnahme über `:not(.itv-tenant-settings-section *)`) · **Datum:** 2026-12-04 · **Version:** 5.0.0-PRE290 ·
**Quelle:** MiniStore, Reiter „Kassen“ (`store.tills`) unter `/TenantSettings`, Detail einer Kasse mit eigenen Reitern

## Worum es geht

Seit PRE290 (Leitfaden §134/§137) formt `TenantSettingsView.razor.css` die Reiter links. Die Selektoren sind aber
Nachfahren-Selektoren über `::deep`:

```css
.itv-tenant-settings-vertical ::deep .mud-tabs        { height: 100%; }
.itv-tenant-settings-vertical ::deep .mud-tabs-tabbar { flex: 0 0 auto; max-width: 18rem; overflow-y: auto; }
.itv-tenant-settings-vertical ::deep .mud-tabs-panels { overflow-y: auto; }
.itv-tenant-settings-vertical ::deep .mud-tabs-tabbar-content { white-space: normal; }
.itv-tenant-settings-vertical ::deep .mud-tab { justify-content: flex-start; text-align: start; padding: 10px 16px; }
.itv-tenant-settings-vertical ::deep .mud-tab:not(:has(.mud-icon-root)) { padding-inline-start: calc(16px + 1.5rem + 8px); }
```

Sie treffen damit **jedes** `MudTabs` im Inhalt eines Reiters, nicht nur die eigene Leiste.

## Fehlerbild

Die Kasse in MiniStore hat eigene Reiter oben (Kopplung, Geräte, Zahlungsterminals, Selbstbedienung, Übergabe vom
Handy). Unter `/TenantSettings` ist deren Leiste nur noch 18rem breit. Man sieht „Kopplung“ und den Anfang des
nächsten Reiters und muss mit den Blätter-Pfeilen von MudTabs durchklicken. Auf der eigenen Route
(`/MasterData/Tills/{id}`) sieht dieselbe Komponente richtig aus.

Betroffen ist jede Reiter-Komponente mit eigenen `MudTabs`, auch solche aus dem Toolkit (z. B. Reiter in den
Zusatzangaben des Rechnungsprofils), sobald sie unter `/TenantSettings` mit Reitern links stehen.

## Vorschlag

Die Regeln auf die eigene Ebene beschränken. Der äussere `MudTabs` bekommt eine eigene Klasse (z. B.
`itv-tenant-settings-tabs`), und die Selektoren gehen über Kind-Kombinatoren oder diese Klasse:

```css
.itv-tenant-settings-vertical ::deep .itv-tenant-settings-tabs { height: 100%; }
.itv-tenant-settings-vertical ::deep .itv-tenant-settings-tabs > .mud-tabs-tabbar { … }
.itv-tenant-settings-vertical ::deep .itv-tenant-settings-tabs > .mud-tabs-tabbar .mud-tab { … }
.itv-tenant-settings-vertical ::deep .itv-tenant-settings-tabs > .mud-tabs-panels { … }
```

Die genaue DOM-Struktur von MudTabs 9 (welches Element direktes Kind von `.mud-tabs` ist) bitte im Browser prüfen.
Wichtig ist nur, dass `.mud-tab` und `.mud-tabs-tabbar-content` eines inneren `MudTabs` nicht mehr getroffen werden.
Das geht z. B. so: `.mud-tab` nur unterhalb von `> .mud-tabs-tabbar` der äusseren Leiste, und die Panels der
äusseren Ebene über `> .mud-tabs-panels`.

## Umgehung in MiniStore (fällt nach der Behebung weg)

`wwwroot/app.css` setzt für `MudTabs` mit `Class="ms-nested-tabs"` die Werte auf den MudBlazor-Standard zurück, mit
höherer Spezifität (`.itv-tenant-settings-vertical .mud-tabs.ms-nested-tabs …`).

## Prüfen

- Ein Reiter mit eigenen `MudTabs` (oben) zeigt unter `/TenantSettings` die volle Breite, zentrierte Titel und keine
  eigene Höhe.
- Die Leiste links und das getrennte Scrollen (§137) bleiben unverändert.
