# ISSUE: Mandantenwechsel als Toolkit-Baustein: `ITenantSwitcher` und eine Komponente für flach und Baum

**Status:** umgesetzt (Leitfaden §128.4)
**Melder:** Archibald, Migration auf .NET 10 / ITVComponents 5.x (Plan `docs/Migration-NET10-Plan.md` §2.3, §2.8)
**Bezug:** `ISSUE-Archibald-TenantPathPrefix-MvcMixedHost.md` (Punkt 2, `POST /SwitchTenant` im Pfad-Modus),
`ISSUE-MLM-TenantSwitcher-LazyTree.md` (Repository-API `GetRootTenants`/`GetChildTenants`)

## Ausgangslage

Im Pfad-Modus (`TenantSource = PathSegment`, `UseTenantPathPrefix()`) steht der Mandant in der URL. Ein
Mandantenwechsel ist deshalb eine Navigation auf `/{neuerMandant}/…`, kein Cookie und kein `POST /SwitchTenant`.
Dieses `POST` würde die Middleware mit 404 beantworten, und selbst ohne den 404 gewinnt die URL über das Cookie.

Heute baut jeder Host den Wechsler selbst:
- MLM hat `MLMManager.Web/Components/Layout/TenantSwitcher.razor`, im Host, auf Basis von
  `ISecurityRepository.GetRootTenants`/`GetChildTenants` (Baum, mit Nachladen der Unterebenen).
- Archibald hat `ViewComponents/TenantViewElements` im MVC-Layout und muss es für den Pfad-Modus und das
  einheitliche Layout neu bauen.

Für die Sprache gibt es dagegen schon den passenden Baustein: `ICultureSwitcher` (`AddCultureSwitcher()`, MLM §61b).
Er löst genau die drei Punkte, die man bei einem Wechsel im Pfad von Hand falsch macht:
- Das Präfix wird **ersetzt** statt vorangestellt (sonst `/c/de/c/fr/…`).
- Query und Fragment bleiben erhalten.
- Die Navigation ist ein **voller Seitenladevorgang** (`<base href>` ändert sich, die neue Adresse liegt
  ausserhalb des Raums, in dem der aktuelle Circuit lebt).

Für den Mandanten gilt genau dasselbe (`<TenantBaseHref />`), es gibt aber kein Gegenstück.

## Befund zur Repository-API

`ISecurityRepository.GetRootTenants` / `GetChildTenants` (`ITVComponents.WebCoreToolkit/Security/ISecurityRepository.cs:199/213`)
sind Interface-Methoden mit leerem Standardergebnis. Implementiert sind sie nur im Baum-Repository
(`TenantTreeShared/Security/DbSecurityRepository.cs`). Das flache Repository
(`TenantSecurityShared/Security/DbSecurityRepository.cs`) liefert für `GetRootTenants` nichts. Eine Komponente
auf dieser API zeigt für einen flachen Host also eine leere Liste. Deshalb müsste heute jeder Host zwei Wege
bauen: `GetEligibleScopes` für flach und `GetRootTenants`/`GetChildTenants` für den Baum.

## Vorschlag

### 1. Flaches Repository: `GetRootTenants` implementieren

Das flache `DbSecurityRepository` gibt die berechtigten Mandanten des Benutzers als Wurzelknoten ohne Kinder zurück:
- `TenantId`, `TenantName`, `DisplayName` aus der Tenant-Tabelle. `ScopeInfo` trägt keine Id, daher direkt
  abfragen statt `GetEligibleScopes` umzuwandeln.
- `ParentTenantId = null`, `HasAccessibleChildren = false`, `AccessMode = Direct`, `CarriedRoleIds = []`.
- `GetChildTenants` bleibt leer.
- Gleiches Berechtigungskriterium wie `GetEligibleScopes` (dieselben Mandanten, dieselbe Reihenfolge). Ein Test, der
  beide Ergebnisse vergleicht, sichert das ab.

Damit sieht die API für beide Strategien gleich aus, und Konsumenten brauchen keine Fallunterscheidung.

### 2. Dienst `ITenantSwitcher` (Paket `ITVComponents.WebCoreToolkit.Blazor`)

Nach dem Vorbild von `ICultureSwitcher`, registriert über `AddTenantSwitcher()`:

```csharp
public interface ITenantSwitcher
{
    /// The tenant the current page is showing - from the URL (path segment or ?tenant=) when there is one,
    /// otherwise the resolved IPermissionScope.
    string CurrentTenant { get; }

    /// Root nodes the user may switch into. Flat hosts: all eligible tenants, none with children.
    Task<IReadOnlyList<TenantTreeNode>> GetRootsAsync(CancellationToken ct = default);

    /// One level below the given node (lazy tree). Flat hosts: always empty.
    Task<IReadOnlyList<TenantTreeNode>> GetChildrenAsync(TenantTreeNode parent, CancellationToken ct = default);

    /// The address of the current page in another tenant - root-absolute, prefix replaced (not prepended),
    /// query and fragment preserved, culture prefix (UseCulturePath) and shared-asset segment kept in place.
    string BuildUrlFor(string tenant);

    /// Switches with a full page load.
    void SwitchTo(string tenant);
}
```

Punkte zur Umsetzung:
- **`BuildUrlFor` ist unabhängig von flach oder Baum.** Ob ein Mandant direkt oder geerbt erreichbar ist, entscheidet
  die Middleware ohnehin über `GetEligibleScopes`. Der Dienst baut nur die Adresse.
- **Beide `TenantSource`-Modi:** Im Pfad-Modus wird das Segment ersetzt, im Query-Modus `?tenant=`. Dabei ist
  `RouteOverrideParam` zu beachten.
- **Reihenfolge der Präfixe:** Kultur (`/c/{culture}/`), dann Asset, dann Mandant (vgl. `548bcf01b`). Der Mandant
  wird an seiner Stelle ersetzt, die anderen bleiben.
- **Ohne Circuit verwendbar** (statisches Rendering, MVC): `CurrentTenant` und `BuildUrlFor` lesen dann aus dem
  `HttpContext` (`Items[TenantSegmentItemKey]`, `PathBase`, `Path`), analog zum Rückfall in
  `BlazorContextUserProvider` (PRE186/187).
- **`CarriedRoleIds`** bleibt serverseitig (wie im MLM-Issue). Der Dienst hält sie zwischen `GetRootsAsync` und
  `GetChildrenAsync`, die Komponente sieht sie nicht.
- Keine leeren `catch`: Fehler beim Laden der Mandanten werden geloggt, die Komponente zeigt dann nur den aktuellen
  Mandanten.

### 3. Komponente `TenantSwitcher` (Paket `ITVComponents.WebCoreToolkit.Blazor.MudBlazor`)

Eine Komponente für beide Strategien:
- `MudTreeView` mit `ServerData` über `GetRootsAsync`/`GetChildrenAsync`. Im flachen Fall hat kein Knoten ein
  Aufklapp-Symbol, es sieht aus wie eine einfache Liste.
- Einträge sind echte `<a href="@Switcher.BuildUrlFor(node.TenantName)">`-Links (wie beim Sprachwechsel empfohlen:
  funktioniert ohne Skript und lässt sich in einem neuen Tab öffnen). Der aktuelle Mandant ist markiert.
- Ab einer Schwelle (Parameter, z.B. `SearchThreshold`) gibt es ein Suchfeld.
- Parameter für die Darstellung in der Kopfleiste: Anzeige des aktuellen Mandanten als Button/Chip, die Liste im
  Menü bzw. Popover.

**Statisches Rendering** (z.B. im MVC-Layout über `<component type="typeof(TenantSwitcher)" render-mode="Static" />`):
Ohne Circuit kann der Baum keine Unterebenen nachladen.
- Flache Hosts: kein Problem, alle Einträge sind Wurzeln und werden direkt gerendert. Das Menü muss dann ohne
  Blazor-Interaktivität auf- und zugehen (CSS/`<details>` oder ein kleines Skript).
- Baum-Hosts: entweder den Baum bis zu einer Tiefe vollständig vorladen (Parameter `StaticPreloadDepth`) oder
  interaktiv rendern. Welche Variante, bitte im Toolkit entscheiden und dokumentieren.

MLM kann seine eigene Komponente danach durch diese ersetzen. Das ist kein Muss.

### 4. `UseTenantSwitch` / `POST /SwitchTenant`

Im Pfad-Modus wirkungslos (siehe Bezug-Issue). Vorschlag: Im Pfad-Modus nicht mappen bzw. beim Start eine Warnung
loggen, wenn beides aktiv ist, und im MLM auf `ITenantSwitcher` verweisen.

## Abnahme

- Flacher Host (Archibald): `GetRootsAsync` liefert dieselben Mandanten wie `GetEligibleScopes`, keiner mit
  Aufklapp-Symbol.
- Baum-Host (MLM): Wurzeln sofort, Kinder beim Aufklappen. Verhalten wie der heutige MLM-Wechsler.
- `BuildUrlFor("B")` auf `/c/de/A/Converter/Batch?x=1#top` → `/c/de/B/Converter/Batch?x=1#top`. Im Query-Modus
  `…?tenant=B&x=1#top`. Kein doppeltes Präfix nach mehreren Wechseln.
- Die Komponente funktioniert interaktiv im Blazor-Layout und statisch im MVC-Layout (flacher Host). Ein Wechsel
  ist in beiden Fällen ein voller Seitenladevorgang und landet auf derselben Seite im neuen Mandanten.
- Fehlt dem Benutzer im Ziel-Mandanten die Berechtigung für die aktuelle Seite: Wie bisher entscheidet die Seite
  (403/Redirect). Optional kann die Komponente über einen Parameter auf die Startseite des Mandanten wechseln.

## Umsetzung

1. **Flaches `GetRootTenants`:** im flachen `DbSecurityRepository` (`Shared/Security`), gleiche Auswahl und Reihenfolge
   wie `GetEligibleScopes`, inkl. Maschinenzugang. `GetChildTenants` leer. Tests in `ClientAppMachineAccessTest`.
2. **`ITenantSwitcher`** wie vorgeschlagen, plus `BuildStartUrlFor` (für den Wechsel auf die Startseite). Die Knoten
   sind eigene `TenantSwitchNode`-Objekte ohne Rollen-Ids; die Ids bleiben im Dienst. Die Implementierung heisst
   `DefaultTenantSwitcher`, damit die Komponente `TenantSwitcher` heissen kann, ohne mit ihr zu kollidieren.
3. **Komponente `TenantSwitcher`:** **nur interaktiv.** Im MVC-Layout läuft sie als interaktive Insel
   (`render-mode="ServerPrerendered"`, `RenderPopoverProvider="true"`, `blazor.web.js`, `<base href>` mit Mandant). Eine
   statische Variante mit `<details>` und `StaticPreloadDepth` gibt es nicht. Wer in MVC eigenes Markup will, baut die
   Links mit `BuildUrlFor`. Vor dem Einsatz bei Archibald prüfen: relative URLs in den Views unter dem `<base href>`,
   MudBlazor-CSS neben Kendo.
4. **`UseTenantSwitch`:** siehe MvcMixedHost-Issue (409 im Pfad-Modus).

Tests: `TenantSwitcherTests`.
