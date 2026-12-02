# Issue: `CookieScopeOptions.CoookieRenewalMinutes` – Tippfehler im Property-Namen, Umbenennung fehlt im Leitfaden

**Status:** umgesetzt (Future_10)
**Datum:** 2026-12-02
**Quelle:** BKB-PWPrintDirect (Konsument), Port von 3.x/net6.0 auf 5.0.0-PRE286/net10.0.
**Toolkit-Stand:** `5.0.0-PRE286`. Eingeführt mit `691f445d6` (2025-06-06, „Aktualisierung der Version und Verbesserung der Berechtigungen“).
**Betrifft:** `ITVComponents.WebCoreToolkit/Security/UserScopes/CookieScopeOptions.cs:21`, Verwendung in
`ITVComponents.WebCoreToolkit/Security/UserScopes/CookiePermissionScope.cs:69, 80`.

## Problem

Mit `691f445d6` wurde `CookieRenewalDays` durch eine minutengenaue Property ersetzt. Der neue Name hat
drei `o`:

```csharp
public int CoookieRenewalMinutes { get; set; } = 30;
```

Das ist öffentliche API. Konsumenten müssen den Tippfehler übernehmen, z.B. in BKB-PWPrintDirect:

```csharp
options.CoookieRenewalMinutes = 5 * 24 * 60;   // vorher: options.CookieRenewalDays = 5;
```

Zusätzlich wird die Umbenennung **nicht** in `Migration_4.x-5.x.md` bzw. `Migration-Future_10-MLM.md`
erwähnt. Beim Port fällt sie nur über `CS1061: 'CookieScopeOptions' does not contain a definition for
'CookieRenewalDays'` auf. Ausserdem ändert sich die Einheit (Tage → Minuten): Wer nur den Namen ersetzt
und den Wert behält, bekommt eine Erneuerung alle 5 Minuten statt alle 5 Tage.

## Vorschlag

Solange 5.0.0 noch Preview ist, korrigieren:

1. Property in `CookieScopeOptions` auf `CookieRenewalMinutes` umbenennen und `CookiePermissionScope`
   (Zeilen 69 und 80) nachziehen.
2. Übergangsweise einen Alias behalten, damit Konsumenten der bisherigen PRE-Versionen nicht brechen:

   ```csharp
   public int CookieRenewalMinutes { get; set; } = 30;

   [Obsolete("Use CookieRenewalMinutes. This misspelled alias will be removed before 5.0.0 final.")]
   public int CoookieRenewalMinutes
   {
       get => CookieRenewalMinutes;
       set => CookieRenewalMinutes = value;
   }
   ```

   Falls `CookieScopeOptions` auch über `IConfiguration` gebunden wird: Der Alias greift beim Binden
   ebenfalls, alte Konfigurationsschlüssel funktionieren also weiter.
3. Im Migrationsleitfaden einen Eintrag ergänzen: `CookieRenewalDays` → `CookieRenewalMinutes`,
   **Einheit beachten** (Wert × 1440).

## Akzeptanzkriterien

- `CookieScopeOptions.CookieRenewalMinutes` existiert und steuert Erneuerung und Cookie-Ablauf wie bisher.
- Code mit `CoookieRenewalMinutes` kompiliert weiter (mit Obsolete-Warnung).
- Der Migrationsleitfaden nennt die Umbenennung inkl. Einheitenwechsel.

## Nacharbeit im Konsumenten

BKB-PWPrintDirect `Program.cs`: `CoookieRenewalMinutes` → `CookieRenewalMinutes`, sobald das korrigierte
Paket verfügbar ist.

## Umsetzung

- `CoookieRenewalMinutes` direkt in `CookieRenewalMinutes` umbenannt, **ohne Alias**: Die 4.x-Linie war ein nie
  veröffentlichtes Übergangsrelease, 5.0 wird der neue Stable; frühe 5.0-PRE-Konsumenten korrigieren den Namen.
- `CookiePermissionScope` (Erneuerung und Cookie-Ablauf) nachgezogen; die Property hat eine XML-Doku mit Einheit
  und Hinweis auf `CookieRenewalDays`.
- `CookieScopeOptions` wird nur über `UseCookiePermissionScope(Action<CookieScopeOptions>)` gesetzt, nicht über
  `IConfiguration`. Alte Konfigurationsschlüssel gibt es also nicht.
- `Migration_4.x-5.x.md` §8: Umbenennung `CookieRenewalDays` → `CookieRenewalMinutes`, Einheit ×1440.
