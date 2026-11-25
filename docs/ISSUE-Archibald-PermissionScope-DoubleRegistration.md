# ISSUE: Cookie- und Blazor-PermissionScope im selben Host. Die letzte Registrierung gewinnt still

**Status:** umgesetzt (Leitfaden §128.2)
**Melder:** Archibald, Migration auf .NET 10 / ITVComponents 5.x (Plan `docs/Migration-NET10-Plan.md` §2.8)
**Abgespalten aus:** `ISSUE-Archibald-TenantPathPrefix-MvcMixedHost.md`, Punkt 4

## Ausgangslage

Archibald ist ein MVC-Host und bekommt für die MudBlazor-AdminViews einen Blazor-Host daneben (Mischbetrieb). Der
Mandant steht in beiden Welten im Pfad (`TenantSource = PathSegment`, `UseTenantPathPrefix()`). Heute registriert
Archibald:

```csharp
.UseCookiePermissionScope(o => { o.ScopeCookie = "CurrentTenant"; o.RouteOverrideParam = "tenant"; o.DefaultScopeExpression = …; });
```

Für Blazor kommen laut MLM §5b dazu:

```csharp
services.AddBlazorContextUser();
services.AddBlazorPermissionScope(o => { o.RouteOverrideParam = "tenant"; o.TenantSource = TenantSource.PathSegment; o.DefaultScopeExpression = …; });
```

## Befund

Beide Paare registrieren denselben Dienst mit `AddScoped`, ohne Prüfung:

| Dienst | Kern (`ITVComponents.WebCoreToolkit/Extensions/DependencyExtensions.cs`) | Blazor (`ITVComponents.WebCoreToolkit.Blazor/Extensions/DependencyExtensions.cs`) |
|---|---|---|
| `IPermissionScope` | `UseCookiePermissionScope` → `CookiePermissionScope` (Zeile 195-199) | `AddBlazorPermissionScope` → `ScopedPermissionScope` (Zeile 85-90) |
| `IContextUserProvider` | `UseContextUserAccessor` → `DefaultContextUserProvider` (Zeile 169-175) | `AddBlazorContextUser` → `BlazorContextUserProvider` (Zeile 57-71) |

Bei `IContextUserProvider` ist das gewollt und kommentiert („AddScoped, not TryAdd – it deliberately wins“), und
`IHttpContextUserProvider` bleibt beim `DefaultContextUserProvider`. Bei `IPermissionScope` gibt es keinen solchen
Hinweis. Welche Strategie gilt, hängt allein von der Reihenfolge der Aufrufe ab, und die wird in Archibald teils
über WebParts bzw. `appsettings-parts.json` bestimmt, ist also im Code nicht sichtbar. Es gibt keine Log-Zeile, die
sagt, welche gewonnen hat.

## Fragen

1. **Welche Strategie ist für einen Mischbetrieb-Host (MVC + Blazor, Pfad-Modus) vorgesehen?**
   - `ScopedPermissionScope` für alles: Bei vollen MVC-Requests ist die DI-Scope-Lebensdauer ein einziger Request.
     Das Token liegt in einem Feld (`PersistToken` → `token = t`), die Auflösung inklusive `GetEligibleScopes`
     läuft also **bei jedem MVC-Request** neu. `CookiePermissionScope` hält es dagegen im Cookie bis
     `IsTokenStale`. Ist das Mehr an DB-Zugriffen pro Request akzeptiert, oder sollte `ScopedPermissionScope`
     ausserhalb eines Circuits ein Cache-Fallback haben (z.B. das Cookie lesen/schreiben)?
   - `CookiePermissionScope` für alles: Dann ist der Mandant pro Browser im Cookie, und verschiedene Tabs in Blazor
     greifen auf dasselbe Cookie. Im Pfad-Modus überschreibt die URL das zwar (`RouteOverrideParam` →
     `RouteData` → `Items`), aber das Cookie wird bei jedem Wechsel neu geschrieben. Gewollt?
   - Oder ein Dispatcher, der je nach Request (Circuit ja/nein) die eine oder die andere Strategie verwendet?
2. **`DefaultScopeExpression` und `RouteOverrideParam` stehen in zwei Options-Klassen** (`CookieScopeOptions`,
   `ScopedPermissionScopeOptions`) mit identischer Signatur. Im Mischbetrieb müssen beide gleich konfiguriert
   sein, sonst hängt der Default-Mandant davon ab, welche Strategie gewonnen hat. Sollte es eine gemeinsame Quelle
   geben?
3. **Diagnose:** Mindestens eine Information im Log beim Start (welche `IPermissionScope`-Implementierung aktiv
   ist) bzw. eine Warnung, wenn beide Registrierungen vorliegen. Dass eine der beiden ohne Meldung verschwindet, ist
   genau die Art Fehler, die beim Suchen am meisten Zeit kostet.

## Vorschlag

- Im MLM (§5b) einen Abschnitt „Mischbetrieb MVC + Blazor“ mit der empfohlenen Registrierung und Reihenfolge.
- `AddBlazorPermissionScope` prüft, ob schon ein `IPermissionScope` registriert ist, und loggt beim ersten Auflösen
  eine Warnung mit beiden Typen (oder ersetzt explizit per `Replace` und dokumentiert das, analog zu
  `AddBlazorContextUser`).
- Falls `ScopedPermissionScope` die Antwort ist: Fallback für den Fall ohne Circuit (Cookie als Token-Speicher),
  damit MVC-Requests nicht jedes Mal neu auflösen.

## Abnahme (aus Sicht Archibald)

- Es ist dokumentiert, welche Registrierung im Mischbetrieb gilt, und das Log zeigt die aktive Strategie.
- Volle MVC-Requests unter `/{tenant}/…` lösen nicht bei jedem Request die berechtigten Mandanten neu aus der DB auf
  (oder es ist bewusst so entschieden und dokumentiert).
- Zwei Tabs mit unterschiedlichen Mandanten bleiben in Blazor und MVC getrennt.

## Umsetzung

1. **Strategie:** `ScopedPermissionScope` für beide Welten. Im Pfad-Modus entscheidet ohnehin die URL; ein voller
   MVC-Request ist ein eigener DI-Scope und löst wie ein Tab auf. Zwei Tabs bleiben damit auch in MVC getrennt. Kein
   Cookie-Rückfall und kein Dispatcher.
2. **DB-Zugriffe:** Die Middleware liest die berechtigten Mandanten im Pfad-Modus schon heute bei jeder Anfrage. Sie
   gibt sie jetzt an die Scope-Auflösung derselben Anfrage weiter (`RequestEligibleScopes`, einmalig und nur für
   dieselben Identitäten), es bleibt also bei einer Abfrage pro Anfrage.
3. **Registrierung:** `AddBlazorPermissionScope` entfernt vorher registrierte `IPermissionScope` (wie
   `AddBlazorContextUser`). Beim Start meldet `PermissionScopeRegistrationReport` die aktive Strategie, bei mehreren
   Registrierungen (z.B. Cookie-Scope **nach** dem Blazor-Scope) eine Warnung mit allen.
4. **Zwei Options-Klassen:** Mit einer Strategie zählt nur noch `ScopedPermissionScopeOptions`; eine gemeinsame Quelle
   ist damit nicht nötig.

Tests: `PermissionScopeMixedHostTests`, `TenantPathPrefixMiddlewareTests.Eligible_Scopes_Are_Handed_To_The_Scope_Engine_Of_The_Request`.
