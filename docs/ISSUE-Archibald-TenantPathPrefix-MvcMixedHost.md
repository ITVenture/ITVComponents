# ISSUE: `UseTenantPathPrefix()` in einem MVC-Host mit Mandanten-Routen (Mischbetrieb MVC + Blazor)

**Status:** umgesetzt (Leitfaden §128.3)
**Melder:** Archibald, Migration auf .NET 10 / ITVComponents 5.x (Branch `migration_10`, Plan `docs/Migration-NET10-Plan.md` §2.8)

## Ausgangslage

Archibald ist ein MVC-Host (Telerik/Kendo, ~140 Views), der den Mandanten schon heute im Pfad führt:

```csharp
services.AddRouting(opt => opt.UsePermissionScopeInRoute());
// …
.UseCookiePermissionScope(o => { o.ScopeCookie = "CurrentTenant"; o.RouteOverrideParam = "tenant"; o.DefaultScopeExpression = /* Claim "DefaultTenant" */; });
// …
endpoints.MapControllerRoute("ExplicitAreaWithTenant", "{tenant:permissionScope}/{area:exists}/{controller=Home}/{action=Index}/{id?}");
endpoints.MapControllerRoute("ExplicitAreaNoTenantArea", "{area:exists}/{controller=Home}/{action=Index}/{id?}");
endpoints.MapControllerRoute("defaultWithTenant", "{tenant:permissionScope}/{controller=Home}/{action=Index}/{id?}");
endpoints.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
endpoints.MapHub<StatsHub>("/{tenant:permissionScope}/ArchStats/StatsHub");
```

Die Toolkit-Endpunkte sind über `appsettings-parts.json` registriert (`BasicEndpointCfg`, `IWNTelerikUiCfg`) mit
`WithTenants: true` **und** `WithoutTenants: true`, also in beiden Varianten. Im Pfad-Modus greift nach dem Strip
die Variante ohne Mandant, der Mandant kommt über `IPermissionScope` aus `Items` (PRE188). Das funktioniert schon
heute; Archibald stellt `WithTenants` auf `false`, damit es nur einen Weg gibt. Links entstehen über `[SlashPermissionScope]`
(`IUrlFormat`), z.B. `/{tenant}/ForeignKey/OdFk/Folders`, `/{tenant}/File/{token}`.

Mit der Migration kommen die **MudBlazor-AdminViews** dazu. Archibald bekommt daher einen Blazor-Host neben MVC
(`AddRazorComponents`, `MapRazorComponents<App>()`), die fachlichen Areas bleiben vorerst MVC. Ziel: Der Mandant
steht in **beiden** Welten als erstes Pfadsegment, damit ein Wechsel MVC ↔ Admin-Bereich den Mandanten nicht
kippen lässt. Für Blazor heisst das `TenantSource = PathSegment` + `UseTenantPathPrefix()` + `<TenantBaseHref />`
(MLM §5b „Optional: Pfad-Modus statt Query“).

## Problem

`TenantPathPrefixMiddleware` wirkt auf **jeden** Request, nicht nur auf Blazor-Endpunkte
(`TenantPathPrefixMiddleware.cs:56-214`, Stand `Future_10` / `4c0226f22`). Für einen MVC-Host mit Mandanten-Routen
ergibt das:

1. **Mandanten-Routen matchen nie mehr.** Die Middleware entfernt das gültige erste Segment aus `Request.Path` und
   hängt es an `PathBase` (Zeile 207-211). Routing sieht `/Converter/Batch` statt `/BKB/Converter/Batch`.
   - Controller-Routen und Toolkit-Endpunkte: Es greift die Variante ohne Mandant. Das ist **unkritisch**, weil
     beide Varianten registriert sind und die Auflösung über `Items` läuft (siehe oben).
   - Attribut-Routen nur mit Mandant (`[Route("/{tenant:permissionScope}/Converter/PdfEdit/…")]`) → 404. Lösung
     auf Archibald-Seite (Variante ohne Mandant).
   - **`IHttpContextUserProvider` / `DefaultContextUserProvider.RouteData`** liest nur `GetRouteData()` und sieht
     den Mandanten im Pfad-Modus nie. Code ausserhalb des Toolkits, der darüber geht, bekommt keinen Mandanten.
     Frage: Soll `DefaultContextUserProvider` analog zu PRE187 auf `Items[TenantSegmentItemKey]` zurückfallen?
     Der Schlüssel liegt im Blazor-Assembly, eine Konstante in `ITVComponents.WebCoreToolkit` wäre nötig.
2. **Pfade ohne Mandant als erstes Segment werden mit 404 beantwortet** (Zeile 172-197), sobald der Benutzer
   angemeldet ist und mindestens einen Mandanten hat und der Pfad keine Dateiendung hat. Im MVC-Host trifft das u.a.:
   - `POST /SwitchTenant` (Toolkit, `UseTenantSwitch: true`, ohne Mandant gemappt, `RouteExtensions.cs:148`): 404.
     Selbst ohne den 404 wirkt es nicht: Der Handler setzt nur das Cookie, im Pfad-Modus gewinnt aber die URL.
     Archibald ersetzt den MVC-Wechsler durch eine Navigation auf `/{neuerMandant}/…` (einheitliches Layout).
     Frage: `UseTenantSwitch` im Pfad-Modus abschalten bzw. im MLM als nicht anwendbar dokumentieren?
   - `/swagger`, `/ArchStats/StatsHub` (Variante ohne Mandant), Controller-Routen ohne Mandant, `/FileSys/…`,
     `/XSvcAuth/callback/…`.
   - `AuthPathExclusions` hilft nur bedingt: Es ist eine Liste von Präfixen, die der Host vollständig kennen und
     pflegen müsste. Was fehlt, fällt als stiller 404 auf (geloggt nur auf Debug bzw. über `LogRejectedSegment`).
3. **`/` leitet auf `eligible[0]` um** (eigenes Issue: `ISSUE-Archibald-TenantPathPrefix-RootRedirect-DefaultScope.md`) (Zeile 157-170), nicht auf das Ergebnis der konfigurierten
   `DefaultScopeExpression` (bei Archibald der Claim `DefaultTenant`). Der Kommentar nennt das selbst „v1 choice“.
4. **Zwei `IPermissionScope`-Strategien in einem Container** (eigenes Issue: `ISSUE-Archibald-PermissionScope-DoubleRegistration.md`). `UseCookiePermissionScope` (MVC) und
   `AddBlazorPermissionScope` (Blazor) registrieren beide `IPermissionScope`. Welche gewinnt, und welche bedient
   dann volle MVC-Requests? Wenn `ScopedPermissionScope` auch MVC-Requests bedient: Ist das gewollt, und was passiert
   mit `CurrentTenant` / `/SwitchTenant`?

**Was bereits funktioniert (und warum das hier nicht reicht):** Seit PRE186/PRE188 liest
`BlazorContextUserProvider.RouteData` ausserhalb eines Circuits den Mandanten aus
`HttpContext.Items[TenantSegmentItemKey]` (BUG-PRE187). Ist er als `IContextUserProvider` registriert, löst
`ResolvingPermissionScope` den Mandanten auch für MVC-Requests korrekt auf, obwohl der Routenwert fehlt. Das deckt
die **Mandantenauflösung** ab, aber nicht das **Routing** (Punkte 1 und 2): Endpunkte, die den Mandanten im
Template verlangen, werden gar nicht erst gefunden. Code, der `IHttpContextUserProvider`
(`DefaultContextUserProvider`, liest nur `GetRouteData()`) verwendet, sieht den Mandanten weiterhin nicht.

## Gewünschtes Verhalten

Ein Host mit bestehenden MVC-Mandanten-Routen kann die Blazor-AdminViews im Pfad-Modus betreiben, ohne dass die
MVC-Seite umgebaut werden muss, und ein Mandantenwechsel in der einen Welt gilt beim Wechsel in die andere.

## Lösungsideen (zur Bewertung im Toolkit)

1. **Strip nur für Blazor-Endpunkte.** Option in `ScopedPermissionScopeOptions`, z.B. `StripScope` = `All`
   (heute) | `BlazorOnly`. Bei `BlazorOnly` validiert die Middleware das Segment und legt es in `Items` ab, lässt
   den Pfad aber stehen, wenn der Request nicht auf eine Razor-Component-Route zielt. Knackpunkt: Ob das Ziel ein
   Component-Endpunkt ist, weiss man erst nach dem Routing. Eine Möglichkeit wäre, die Blazor-Pages zusätzlich
   unter `/{tenant:permissionScope}/…` zu matchen (dann bräuchte es keinen Strip). Ob das mit `<base href>` und
   `NavigationManager` zusammenpasst, wäre zu prüfen.
2. **Unbekannte erste Segmente durchlassen statt 404.** Option z.B. `RejectUnknownSegments = false`. Für einen
   reinen Blazor-Host ist der 404 richtig, im Mischbetrieb muss MVC selbst entscheiden. Das löst Punkt 2, nicht
   Punkt 1.
3. **Endpunkte ohne Mandanten-Template + Auflösung über `Items`.** Für die Toolkit-Endpunkte **bereits
   vorhanden** (`WithoutTenants`). Offen nur noch `DefaultContextUserProvider.RouteData` (siehe Punkt 1).

**Verworfen vom Host:** `UseTenantPathPrefix()` per `UseWhen` nur auf die Admin-Pfade, und Blazor im Query-Modus.
Archibald will den Pfad-Modus für beide Welten ohne Sonderpfade.

**Bevorzugter Weg aus Sicht Archibald:** Variante 3 (läuft schon) plus die Middleware lässt MVC-Pfade ohne
Mandant durch (Variante 2 oder `AuthPathExclusions`), plus die Punkte 3 und 4 unten im Toolkit.

Unabhängig davon: Punkt 3 (`/` → `DefaultScopeExpression` statt `eligible[0]`) wäre auch für reine Blazor-Hosts
wünschenswert.

## Fragen an das Toolkit

- Ist der Mischbetrieb MVC (Mandanten-Routen) + Blazor (Pfad-Modus) ein vorgesehenes Szenario? Wenn ja: welche
  Konfiguration ist die empfohlene? Wenn nein: bitte im MLM als Einschränkung dokumentieren und Variante 4 oder 5
  als Weg nennen.
- Welche `IPermissionScope`-Registrierung gilt, wenn Cookie- und Blazor-Scope beide konfiguriert sind (Punkt 4)?
- Reicht für Pfade ohne Mandant (`/swagger`, …) die Pflege von `AuthPathExclusions`, oder kommt eine Option wie
  `RejectUnknownSegments = false`? (Der Name `AuthPathExclusions` passt dafür nicht mehr wirklich.)
- `DefaultContextUserProvider`-Fallback auf `Items` (Punkt 1)?
- `UseTenantSwitch` im Pfad-Modus (Punkt 2)?

## Abnahme (aus Sicht Archibald)

- `/BKB/Converter/Batch` (MVC), `/BKB/ForeignKey/…`, `/BKB/File/{token}`, `/BKB/ArchStats/StatsHub` und eine
  Admin-Seite unter `/BKB/…` lösen alle auf den Mandanten `BKB` auf.
- Der Mandantenwechsel aus dem MVC-Layout (Navigation auf `/{neuerMandant}/…`) gilt auch im nächsten Blazor-Aufruf.
- Zwei Tabs mit unterschiedlichen Mandanten in der URL bleiben in beiden Welten getrennt.
- Kein Pfad, den MVC bisher bedient hat, endet in einem 404 der Middleware.

## Umsetzung

Mischbetrieb ist vorgesehen; die empfohlene Konfiguration steht im Leitfaden §128.3.

- **Punkt 1, `DefaultContextUserProvider`:** legt das geprüfte Segment über eine Kopie der Routenwerte. Die Schlüssel
  liegen neu im Kern (`Global.TenantSegmentItemKey`, `Global.TenantPathParameterItemKey`).
- **Punkt 2, Pfade ohne Mandant:** neue Option `ScopedPermissionScopeOptions.UnknownSegmentHandling = PassThrough`
  (Variante 2). Damit die Mandantentrennung nicht am 404 hängt, matchen `{tenant:permissionScope}`-Routen auf einer
  von der Middleware geprüften Anfrage nicht mehr: Ein fremder Mandant würde sonst über die bloss existenzprüfende
  Constraint als Mandant geroutet (Seite im eigenen Mandanten unter fremder URL, und „existiert“ wäre von aussen
  ablesbar). So endet er im 404 von MVC, gleich wie ein Mandant, den es nicht gibt.
- **`/SwitchTenant`:** antwortet im Pfad-Modus mit 409 und einer Warnung im Log. Der Endpunkt wird nicht abhängig vom
  Modus gemappt, weil `WebCoreToolkit.Net` die Blazor-Optionen nicht kennt. Wechsel über `ITenantSwitcher` (Issue
  TenantSwitcher-Toolkit).
- **Punkt 3/4:** eigene Issues, beide umgesetzt.
- **Lösungsidee 1** (Strip nur für Blazor) bewusst nicht verfolgt.

Tests: `TenantPathPrefixMiddlewareTests` (`PassThrough`, Markierung), `TenantPathRequestDataTests`.
