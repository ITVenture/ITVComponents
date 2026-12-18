# Migrationsleitfaden — Branch `Future_10` (Phasen 2–5 + Onboarding-Flows)

> **Stand: `5.0.0-PRE130`** (Branch `Future_10`). Dieses Dokument deckt die Cross-cutting-Refactors
> (Phasen 2–5, §1–5), die Onboarding-Flows (2a/2b/2c, §6), die EntityWriteTracker-/EntityChangeSignal-
> Invalidierung (§7/7a), die Per-Operation-Contexts (§8), die Auto-Permission-Registration (§9) und die
> Onboarding-Tenant-Anlage/-Härtung (§10) ab — **plus die PRE118-Neuerungen: Paket-Versionen (§12),
> `ItvErrorBoundary` (§13), cross-tenant PermissionSet-Propagation (§14, Pflicht-Migration) und
> Tenant-Template `BasicTenantType`/Apply-Modes/Re-apply (§15)** — **sowie die neueren Punkte: Billing
> Add-ons n:m (§16, Pflicht-Migration), erweiterbarer Config-Export/Billing-Sektion (§17), typisierte
> TenantTemplate-Extensions (§18) und Navigations-Metadata/Help-Button (§19, `PRE130`, Pflicht-Migration)**.

Dieser Leitfaden beschreibt, was im MLM-Projekt anzupassen ist, um auf den `Future_10`-Stand der
ITVComponents-Toolkit zu wechseln. Es ist ein **Major-Release (5.0-PRExx)** mit bewussten Breaking
Changes (keine Shims). Die Umbauten ziehen MVC-/HTTP-Kopplung aus der Kernlogik heraus, damit MVC **und**
Blazor dieselben Services teilen. Die neue, framework-neutrale Assembly heißt
`ITVComponents.WebCoreToolkit.ServiceShared`.

Reihenfolge der Abschnitte = empfohlene Reihenfolge der Migration. Pro Abschnitt: **was bricht** →
**wie anpassen**.

> **Companion-Dokument:** Die **Paket-Konsolidierung** (NuGet-ID-Umbenennungen 103→71, `using`-Sweeps,
> WebPart-Config-Key-Änderungen) ist separat in
> [`Migration-Future_10-MLM-Packaging.md`](Migration-Future_10-MLM-Packaging.md) beschrieben. Für den
> aktuellen Stand (`5.0.0-PRE118`) **beide** Dokumente durcharbeiten.

---

## 0. Neue Assembly-Referenz

`ITVComponents.WebCoreToolkit.ServiceShared` ist die gemeinsame Basis für MVC und Blazor (Verträge +
DTOs + EF-nutzende Shared-Services). Sie kommt transitiv über `…WebCoreToolkit.Net` bzw.
`…WebCoreToolkit.Blazor.*` rein — eine direkte `<ProjectReference>`/`<PackageReference>` ist nur nötig,
wenn ihr neutrale Typen (z.B. `FileOperationResult`) direkt verwendet.

Host-neutrale Service-Registrierung (auch ohne `AddControllers`/Endpoint-Mapping aufrufbar):

```csharp
services.AddWebCoreToolkitServiceShared();   // Diagnostics-Query-Service etc.
```

---

## 1. FileHandler-Verträge (Phase 2) — **bricht jeden eigenen FileHandler**

`IFileHandler` / `IAsyncFileHandler` haben einen neuen Namespace und eine neue `AddFile`-Signatur:
der `ModelStateDictionary`-Parameter ist **weg**, stattdessen wird ein **`FileOperationResult`**
zurückgegeben.

| vorher | nachher |
|---|---|
| `using ITVComponents.WebCoreToolkit.Net.FileHandling;` | `using ITVComponents.WebCoreToolkit.ServiceShared.FileHandling;` |
| `void AddFile(…, ModelStateDictionary ms)` | `FileOperationResult AddFile(…)` |
| `Task AddFile(…, ModelStateDictionary ms)` (async) | `Task<FileOperationResult> AddFile(…)` |

**Anpassen:**

```csharp
// vorher
public void AddFile(string fileName, byte[] content, /*…*/ ModelStateDictionary ms)
{
    if (problem)
        ms.AddModelError("File", "Datei ungültig");
    // sonst: still durchlaufen
}

// nachher
public FileOperationResult AddFile(string fileName, byte[] content /*…*/)
{
    if (problem)
        return FileOperationResult.Fail("File", "Datei ungültig");

    return FileOperationResult.Ok();
}
```

`FileOperationResult` ist immutable: `Success` + `IReadOnlyList<FileError>` (`FileError { Key, Message }`).
Der Aufruf-Rand mappt das Ergebnis selbst (MVC → ModelState, Blazor → `ValidationMessageStore`) — euer
Handler kennt nur noch den neutralen Vertrag.

Der **Read-Pfad** ist auf einen einzigen Träger vereinheitlicht: sowohl der async- als auch der sync-Handler
geben jetzt `FileReadResult` zurück (Stream-basiert, mit `DeferredDisposals`). Der frühere sync-`ReadFile`
mit `ref`/`out byte[]` entfällt:

| vorher (sync) | nachher (sync) |
|---|---|
| `bool ReadFile(string id, IIdentity user, ref string downloadName, ref string contentType, ref bool fileDownload, out byte[] content)` | `FileReadResult ReadFile(string id, IIdentity user)` |

Ein sync-Handler wrappt seine Bytes einfach in einen `MemoryStream`; `Success = false` signalisiert „nicht gefunden".

---

## 2. Responding-FileHandler / Config-Exchange (Phase 4) — **bricht eigene Responding-Handler**

`IRespondingFileHandler` / `IAsyncRespondingFileHandler` liegen jetzt ebenfalls in ServiceShared, und
`GetUploadResult()` gibt statt eines MVC-`IResult` denselben neutralen **`FileReadResult`** zurück wie der
Read-Pfad (kein separates `FileUploadResponse` mehr).

| vorher | nachher |
|---|---|
| `using ITVComponents.WebCoreToolkit.Net.FileHandling;` | `using ITVComponents.WebCoreToolkit.ServiceShared.FileHandling;` |
| `IResult GetUploadResult()` | `FileReadResult GetUploadResult()` |
| `Results.Text(json)` / `Results.Bytes(…)` | `new FileReadResult { Success = true, FileContent = new MemoryStream(bytes), ContentType = … }` |

```csharp
// vorher
public IResult GetUploadResult() => Results.Text(diffJson, "application/json");

// nachher
public FileReadResult GetUploadResult() => new()
{
    Success = true,
    FileContent = new MemoryStream(Encoding.UTF8.GetBytes(diffJson)),
    ContentType = "application/json"
};
```

> `IFormProcessor` / `IAsyncFormProcessor` bleiben vorerst in `…Net.FileHandling` (kein Blazor-Pendant,
> bewusst zurückgestellt). Falls ihr die implementiert: Using bleibt `…Net.FileHandling`.

**Blazor-Bonus:** Die Toolkit-Komponenten `FileUpload.razor` / `FileDownload.razor` lösen FileHandler
jetzt **in-process** per DI auf (`Services.GetFileHandler(module)`), ganz ohne `/File`-MVC-Endpoint.
Wer die AssemblyDiagnostics-/Config-Exchange-Maske in Blazor nutzt, braucht den MVC-`/File`-Endpoint
nicht mehr mitzuhosten.

---

## 3. Diagnostics-Queries (Phase 3) — nur falls ihr DiagnosticsQuery-Texte habt

Der Skriptkopf stellt nicht mehr `HttpContext context = Global.HttpContext;` bereit, sondern direkt
`ClaimsPrincipal User` und `IServiceProvider Services`. In den **Query-Texten** umstellen:

| vorher | nachher |
|---|---|
| `context.User` | `User` |
| `context.RequestServices` | `Services` |
| `context.RequestServices.GetService<X>()` | `Services.GetService<X>()` |

Query-Texte, die echte Request/Response-Spezifika brauchten, müssen explizit auf `User`/`Services`
umgestellt werden (solche Fälle sind erfahrungsgemäß selten). Wer noch **keine** Diagnose-Queries hat
(aktueller MLM-Stand), muss hier nichts tun — nur künftig die neue Konvention verwenden.

---

## 4. Ambient-User-Vertrag (Phase 5.1–5.3) — falls ihr `IHttpContextAccessor` für den User nutzt

Es gibt jetzt eine host-neutrale Abstraktion **`IContextUserProvider`** (in der Basis), die in MVC **und**
Blazor funktioniert. Sie ersetzt die meisten direkten `IHttpContextAccessor`-Uses, die nur den
aktuellen Benutzer / die Services / die Route brauchen.

```csharp
public interface IContextUserProvider
{
    ClaimsPrincipal User { get; }              // MVC: HttpContext.User; Blazor: gecachter Principal
    IServiceProvider Services { get; }
    IDictionary<string, object> RouteData { get; }
    string RequestPath { get; }
}
```

- **Nur User/Services/Route gebraucht?** → injiziert `IContextUserProvider` statt `IHttpContextAccessor`.
- **Echten `HttpContext` gebraucht** (request-spezifisch, MVC-only)? → injiziert `IHttpContextUserProvider`
  (`: IContextUserProvider` + `HttpContext HttpContext { get; }`).

Wer eigene `IContextUserProvider`-Implementierungen hat: der `HttpContext`-Member ist aus dem
Basis-Vertrag in `IHttpContextUserProvider` gewandert.

Eigene `DbNavigationBuilder`-Ableitungen: ctor-Parameter `IHttpContextAccessor` → `IContextUserProvider`
(alle sind DI-registriert; falls ihr nicht selbst `new`t, übernimmt das die DI automatisch).
`TemplateHandlerFactory`: der `IHttpContextAccessor`-ctor-Parameter ist entfallen (Kultur kommt aus
`CultureInfo.CurrentUICulture`).

---

## 5. SwitchTenant / PermissionScope (Phase 5.4)

### 5a. `DefaultScopeExpression`-Signatur (MVC) — **bricht eure Cookie-Scope-Konfiguration**

`CookieScopeOptions.DefaultScopeExpression` bekommt statt `HttpContext` ein `IContextUserProvider`:

```csharp
// vorher
services.UseCookiePermissionScope(o =>
{
    o.ScopeCookie = "scope";
    o.RouteOverrideParam = "tenant";
    o.DefaultScopeExpression = (httpContext, eligibles) =>
    {
        var user = httpContext.User;
        // …
        return eligibles.FirstOrDefault()?.ScopeName;
    };
});

// nachher
services.UseCookiePermissionScope(o =>
{
    o.ScopeCookie = "scope";
    o.RouteOverrideParam = "tenant";
    o.DefaultScopeExpression = (contextUser, eligibles) =>   // <-- IContextUserProvider
    {
        var user = contextUser.User;                          // statt httpContext.User
        var services = contextUser.Services;                  // statt httpContext.RequestServices
        // …
        return eligibles.FirstOrDefault()?.ScopeName;
    };
});
```

Sonst ändert sich an der MVC-Seite **nichts** — `CookiePermissionScope` verhält sich identisch (das
Cookie bleibt der Speicher, der Request-Lebenszyklus bleibt gleich). Intern wurde die Auflösungs-Engine
in eine geteilte `ResolvingPermissionScope`-Basis gezogen; das ist für Konsumenten transparent.

### 5b. Blazor: Per-Tab-Tenant ohne Cookie

Für Blazor gibt es eine neue, **circuit-scoped** Strategie `ScopedPermissionScope` (In-Memory-Token +
Route-Tenant). Weil sie scoped registriert ist, lebt eine Instanz pro Circuit == pro Browser-Tab →
**verschiedene Tabs tragen gleichzeitig verschiedene Tenants**, ohne browserweites Cookie. Der Tenant
kommt aus Route/Query und wird serverseitig gegen die Eligible-Scopes geprüft (gleiches Isolations-Gate
wie beim Cookie).

**Verdrahtung im Blazor-Host:**

```csharp
// 1) Ambient-User für Blazor (circuit-scoped, seedet den Principal):
services.AddBlazorContextUser();

// 2) Per-Tab-PermissionScope:
services.AddBlazorPermissionScope(o =>
{
    o.RouteOverrideParam   = "tenant";   // Query/Route-Wert, der den Tenant trägt
    o.DefaultScopeExpression = (contextUser, eligibles) => eligibles.FirstOrDefault()?.ScopeName;
    o.RenewalMinutes       = 30;          // optional, default 30
});

// 3) Shared-Services (Diagnostics etc.):
services.AddWebCoreToolkitServiceShared();
```

**Zwei unsichtbare Wurzel-Komponenten platzieren** (jeweils genau einmal, z.B. im `MainLayout` oder direkt
in `App.razor`):

```razor
<ContextUserInitializer />
<TenantUrlGuard />
```

- `<ContextUserInitializer />` seedet den synchronen `User`-Getter nach dem ersten interaktiven Render
  und hält ihn über `AuthenticationStateChanged` aktuell.
- `<TenantUrlGuard />` hält die Tenant-Auswahl URL-seitig haftend: er merkt sich pro Circuit den zuletzt
  aus `?tenant=` gelesenen Wert und reinjiziert ihn in jede interne Navigation, die ohne den Parameter
  startet. Auth-Pfade (`/Account/`, `/Identity/Account/`, `/Logout`, `/Login`, `/signin-*`, `/signout-*`)
  bleiben unangetastet; weitere Hosts-spezifische Ausnahmen können über
  `ScopedPermissionScopeOptions.AuthPathExclusions` ergänzt werden.

**Folge:** ein F5 auf einer beliebigen Page (auch Profile-Pages mit Full-Reload) findet den Tenant noch
in der Adresszeile und löst korrekt auf; ein Click auf einen normalen `NavLink` verliert ihn nicht mehr.

**Tenant-Wechsel innerhalb eines Tabs (v1):** Der Tenant-Picker navigiert mit **`forceLoad: true`** auf
die tenant-tragende URL (z.B. `?tenant=Kunde42`). Dadurch wird die Circuit neu aufgebaut → frische
Auflösung, sauberer Permission-Stack.

```csharp
// im Tenant-Picker:
navigationManager.NavigateTo($"{basePath}?tenant={Uri.EscapeDataString(selectedTenant)}", forceLoad: true);
```

> Hinweis: Ein **nahtloser** In-Tab-Wechsel (ohne Reload) ist in v1 bewusst nicht enthalten — er würde
> einen Eingriff in den circuit-langlebigen SecurityRepository-Push-Stack erfordern und ist als separater,
> zur Laufzeit zu verifizierender Schritt vorgesehen. Verschiedene **Tabs** sind in jedem Fall sauber
> isoliert.

### Identity-Pages: static-SSR / Render-Mode-Grenze (Enhanced-Nav)

Die Identity-Pages (`/Account/...`) tragen `[ExcludeFromInteractiveRouting]` und rendern als **static
SSR ohne Circuit**. Liegt darum herum ein interaktives Shell-Nav (Root-Component aus dem `MainLayout`/
`OuterLayout`), dann versucht **Enhanced-Navigation** zwischen zwei Identity-Seiten die interaktiven
Root-Components per Circuit (`updateRootComponents`) zu reconcilen → SignalR-`send` schlägt fehl, sichtbar
als JS-Exception aus `blazor.web.js` (`updateRootComponents`/`refreshRootComponents`).

**Library-seitig teil-abgedeckt:** Das `ManageLayout` der IdentityPages-Lib kapselt seinen Inhalt
(inkl. `ManageNavMenu`) in `<div data-enhance-nav="false">`. Navigation *innerhalb* des Manage-Bereichs
(z.B. Profil → E-Mail) macht damit einen Full-Page-Load statt Enhanced-Nav. Das deckt aber **nur die
library-eigenen Manage-Links** ab — nicht das **Host-Shell-/Template-Menü**, das aus eurem `MainLayout`
kommt und außerhalb dieses `<div>` liegt.

**Pflicht für die volle Lösung (Host-seitig, in MLM):** Solange euer Shell-Nav als interaktive
Root-Component über den static-SSR-Identity-Seiten liegt, ist es dort **tot** (Menü erscheint, reagiert
aber nicht) und ein Klick auf einen Eintrag (z.B. die Template-Sample-Views) wirft genau die
`updateRootComponents`-Exception. Lösung: in der `App.razor` den Render-Mode für Identity-Pages auf
**static** setzen, sodass dort **gar keine** interaktive Root entsteht — dann ist das Menü auf Identity-
Seiten statisches HTML (Links funktionieren als normale Anchor), und der Klick landet auf einer normalen
Seite mit frischem Circuit.

Das Toolkit liefert dafür die Extension **`HttpContext.AcceptsInteractiveRouting()`** (in
`ITVComponents.WebCoreToolkit.Blazor.Extensions`, ab PRE048) — true für normale Seiten, false für die
`[ExcludeFromInteractiveRouting]`-Identity-Pages:

```razor
@* App.razor *@
@using ITVComponents.WebCoreToolkit.Blazor.Extensions
@using static Microsoft.AspNetCore.Components.Web.RenderMode

<!DOCTYPE html>
<html>
<head>
    @* … *@
    <HeadOutlet @rendermode="RenderModeForPage" />
</head>
<body>
    <Routes @rendermode="RenderModeForPage" />
    @* … *@
</body>
</html>

@code {
    [CascadingParameter] private HttpContext HttpContext { get; set; } = default!;

    private IComponentRenderMode? RenderModeForPage =>
        HttpContext.AcceptsInteractiveRouting() ? InteractiveServer : null;
}
```

> **Voraussetzung:** Das Shell-Nav darf **nicht** per *explizitem* `@rendermode="InteractiveServer"` auf
> der Komponente selbst (im `MainLayout`) erzwungen sein — ein per-Component-Render-Mode überschreibt die
> seiten-bezogene Entscheidung, und die interaktive Root taucht auf den Identity-Seiten wieder auf. Den
> Render-Mode **global über `<Routes>`/`App.razor`** steuern, nicht am Menü.

Mit diesem Host-Fix wird der library-seitige `data-enhance-nav`-Schutz redundant (schadet aber nicht).

### Optional: Pfad-Modus statt Query (`/{tenant}/...`)

Wer das MVC-Muster `/{tenant}/modul/...` in Blazor abbilden will, statt `?tenant=…` im Query zu führen,
schaltet `ScopedPermissionScopeOptions.TenantSource` auf `PathSegment`. Die gesamte Validierung
(Segment ↔ Eligible-Scopes, Default-Redirect, 404 bei Unbekannt/Ineligibel) übernimmt das Toolkit —
der Host braucht nur die folgenden drei Stellen:

**1) DI-Option setzen** (einzige Konfig-Zeile):

```csharp
services.AddBlazorPermissionScope(o =>
{
    o.RouteOverrideParam   = "tenant";
    o.TenantSource         = TenantSource.PathSegment;   // <- statt default Query
    o.DefaultScopeExpression = (contextUser, eligibles) => eligibles.FirstOrDefault()?.ScopeName;
});
```

`AddBlazorPermissionScope` registriert intern `AddHttpContextAccessor()` mit; der `<TenantBaseHref />`
ist damit ohne extra Setup einsatzbereit.

**2) Middleware in der Pipeline** (eine Zeile, NACH der Authentifizierung, VOR `MapRazorComponents`):

```csharp
app.UseAuthentication();    // ← falls dein Host sie nicht schon implizit durch
app.UseAuthorization();     //    Endpoint-Routing/[Authorize] aktiviert
app.UseTenantPathPrefix();  // ← NEU
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
```

`UseTenantPathPrefix` muss laufen, NACHDEM `HttpContext.User` populiert ist (Cookie-Schema o.ä. wurde
ausgewertet). In den meisten Blazor-Server-Setups passiert das durch explizite
`UseAuthentication`/`UseAuthorization`-Aufrufe; einige Hosts haben das Cookie-Schema implizit verdrahtet
und brauchen die Aufrufe nicht — der Middleware-Aufruf bleibt in beiden Fällen identisch. Wenn der User
zum Zeitpunkt des Middleware-Runs noch anonym ist, wird durchgereicht und `[Authorize]` löst die
Challenge aus; nach erfolgter Anmeldung trifft die nächste Request wieder die Validation.

Was die Middleware bei einem eligible Segment tut: sie strippt es aus `Request.Path` und hängt es an
`Request.PathBase` (Standard-`UsePathBase`-Muster). Endpoint-Routing matched dann gegen die flachen
`@page "/foo"`-Routes der Library, NICHT gegen `@page "/{tenant}/foo"`. Ohne diesen Strip würde jede
Page einen 404 produzieren.

`UseTenantPathPrefix` ist im Query-Modus ein No-Op — die Aufruf-Zeile kann also fest stehen bleiben,
selbst wenn `TenantSource` später wieder umgestellt wird.

**3) `<base href>` über die Toolkit-Komponente** statt statischem `<base href="/" />` in `App.razor`:

```razor
<head>
    <!-- ... -->
    <TenantBaseHref />
    <!-- ... -->
</head>
```

Liest den vom Middleware validierten Segment aus `HttpContext.Items` und gibt entweder `/{tenant}/`
oder (Query-Modus / Default-Pfad) `/` aus. Auch dieser Tag ist modus-tolerant — eine `App.razor`,
die `<TenantBaseHref />` einbindet, läuft in beiden Modi.

**Was das Toolkit damit für dich automatisch macht:**

| Request | Toolkit-Verhalten |
|---|---|
| `/` (angemeldet) | Redirect 302 → `/{default}/` (`DefaultScopeExpression`, geprüft gegen die berechtigten Mandanten; sonst der erste, §128.1) |
| `/Kunde42/...` (eligible) | `PathBase=/Kunde42`, `Path=/...`, `<base href="/Kunde42/" />` |
| `/EvilCorp/...` (nicht eligible, oder existiert nicht) | **404** (kein Info-Leak) |
| `/` oder beliebig (User hat 0 eligible Scopes) | **403** |
| `/Identity/Account/Login`, `/_blazor`, `/_framework/...` | Pass-through (Auth/Blazor-Internals) |
| Anonymous | Pass-through; `[Authorize]` darunter handelt Challenge ab |

Die Skip-Liste (`AuthPathExclusions`) ist konfigurierbar — Standardwerte decken die üblichen
ASP.NET-Identity-Endpunkte ab; Hosts können eigene Callback-Pfade ergänzen.

**Tenant-Picker:** `services.AddTenantSwitcher()` und die Komponente `<TenantSwitcher />` aus dem MudBlazor-Paket
(§128.4). Wer selbst baut, nimmt `ITenantSwitcher.BuildUrlFor(tenant)`: Das ersetzt den Mandanten in der Adresse,
statt ihn voranzustellen, und behält Kultur, Asset, Query und Fragment.

**Mischbetrieb MVC + Blazor:** §128.3.

**Was bleibt:** `<TenantUrlGuard />` (fängt absolute Links wie `NavigateTo("/users")` ab und biegt sie
unter den aktuellen Tenant-Pfad um), `<ContextUserInitializer />` (Principal-Seed). Der
Eligibility-Gate des `ScopedPermissionScope` ist als zweite Verteidigungslinie weiterhin aktiv — das
Middleware blockiert ineligible Segmente schon vor dem Render, der Scope schützt zusätzlich für
Fälle, in denen ein Konsument am Middleware vorbei kommt (z.B. Background-Tasks).

**Was wegfällt:** Query-Parameter `?tenant=…`, eigenhändige Host-Validierung, und mögliche
Kollisionen mit modul-eigenen Query-Strings.

---

## 6. Onboarding-Flows (2a/2b/2c) — **neue EF-Tabellen + Config**

Nach der Konsolidierung kam ein integrierterer Tenant-Onboarding-Flow dazu (nur **Blazor/MudBlazor**,
**Tree-Szenario**; der Telerik-MVC-Onboarding-Wizard bleibt unangetastet). Drei Bausteine:
**2a** Direkt-Onboarding (Account + Tenant in einem Schritt, deferred über E-Mail-Bestätigung),
**2b** Tenant-Einladungen per Token-Link + vereinheitlichtes Invite-GUI, **2c** konfigurierbarer
Zwangs-/Default-Parent. Alles in `…Blazor.MudBlazor.AdminViews` (OnboardingViews) bzw.
`…EntityFramework.Onboarding`.

### 6.1 EF-Migrationen — **Pflicht, sonst läuft der Flow nicht**

Zwei **neue Entities** werden über die Onboarding-Context-Interfaces exponiert, die euer Security-DbContext
implementiert — EF nimmt sie automatisch ins Modell auf:

| Entity | aus | Interface (exponiert DbSet) | Hinweis |
|---|---|---|---|
| `PendingOnboarding` | 2a | `IOnboardingPendingContext` (beide Onboarding-Interfaces erben es) | Pre-Tenant-Onboarding-Intent, by-E-Mail |
| `TenantInvitation` | 2b | `IHierarchySecurityContextWithOnboarding` (**nur Tree**) | **unique Index** auf `Token` |

Zusätzlich hat das Enum `InvitationStatus` einen neuen Wert `Expired` bekommen — **als int gespeichert,
ans Enum-Ende angehängt → kein Schema-Change**, bestehende Werte bleiben stabil.

#### `ConfigureOnboardingModel()` im `OnModelCreating` aufrufen — **Pflicht, sonst fehlen Keys/FKs**

Euer Onboarding-Context muss das **strukturelle** Onboarding-Modell (Keys + Foreign-Keys) **unbedingt**
selbst verdrahten — und zwar **bedingungslos** in `OnModelCreating`, unabhängig davon, ob die globalen
COB-Query-Filter aktiv sind:

```csharp
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    base.OnModelCreating(modelBuilder);
    modelBuilder.ConfigureOnboardingModel();   // Flat:  …EntityFramework.Onboarding.Flat.Extensions
                                                // Tree:  …EntityFramework.Onboarding.Tree.Extensions
}
```

**Warum getrennt:** Die schema-formende Konfiguration (FK `EmployeeRole→EmployeeRoleMapping` non-cascading,
`EmployeeRoleMapping→Tenant/Role`, im Tree zusätzlich `TenantInvitation.ParentTenantId`) ist bewusst aus der
Filter-Aktivierung herausgelöst, damit sie **auch zur Design-Time läuft** (`dotnet ef migrations`) — sonst
erzeugt EF eine Migration ohne diese FKs (bzw. mit falschem Cascade-Verhalten → SQL-Server-1785). Die globalen
COB-Query-Filter werden **separat** (WebPart-/Runtime-seitig) aktiviert; nur der strukturelle Teil gehört
zwingend, bedingungslos, ins `OnModelCreating`. (Spiegelt das `ConfigureBilling()`-Muster.)

> **Filter-Replacer `UserId`/`UserMail`:** Die COB-Filter lösen zur Query-Zeit `UserId`/`UserMail` auf. Diese
> liefert die Basis (`AspNetSecurityContext<T>.CurrentUserId`/`CurrentUserMail`, in deren Runtime-Ctor via
> `ConfigureExpressionProperty` registriert) — wenn euer Context von ihr ableitet, ist **keine eigene
> Deklaration nötig**. Eine vollständige, minimale Vorlage ist die interne Referenz-Klasse `fubar`
> (`…Onboarding.Flat`).

**Migration erzeugen + anwenden** (gegen euren konkreten Security-/Onboarding-Context):

```bash
dotnet ef migrations add OnboardingPendingAndInvitations \
    --context <EuerHierarchySecurityContext> --project <EuerMigrationsProjekt>
dotnet ef database update --context <EuerHierarchySecurityContext>
```

> **Gegencheck:** Die generierte Migration muss `CreateTable("PendingOnboarding")` **und**
> `CreateTable("TenantInvitation")` (inkl. `CreateIndex` auf `Token`, `IsUnique: true`) enthalten. Fehlt
> `TenantInvitation`, implementiert euer Context die **Tree**-Variante (`IHierarchySecurityContextWithOnboarding`)
> nicht — im Flat-Szenario gibt es keine Tenant-Einladungen (by design).

(Beide Tabellen sind für MLM neu. Falls ihr für `PendingOnboarding` aus 2a bereits separat migriert habt,
bleibt jetzt nur `TenantInvitation` als Delta.)

### 6.2 Config (2c) — `TenantSetupOptions`

Der Onboarding-Flow liest die DB-gestützte GlobalSetting **`TenantSetup`** (Tabelle `GlobalSetting`,
key/JSON-value) via `IGlobalSettings<TenantSetupOptions>`. **Neu in 2c**:

| Feld | Typ | Default | Wirkung |
|---|---|---|---|
| `AllowRootTenantCreation` | bool | `true` | `false` → es entstehen keine neuen Root-Tenants; Onboarding ohne auflösbaren Parent wird **abgelehnt** |
| `DefaultParentTenant` | string (TenantName) | – | Wenn gesetzt: Auto-/Zwangs-Parent, wenn weder Einladung noch freie Auswahl greift |

(unverändert vorhanden: `BasicTenantTemplate`, `AdminUserRole`, `SubscriptionAssetKey`)

Beispiel-`GlobalSetting`-Wert (`SettingName = "TenantSetup"`):

```json
{ "BasicTenantTemplate": "Standard", "AdminUserRole": "TenantAdmin",
  "AllowRootTenantCreation": false, "DefaultParentTenant": "RootKunde" }
```

Parent-Präzedenz im Tree-Handler: **Einladungs-Token > freie Auswahl > `DefaultParentTenant`**. Bei
`AllowRootTenantCreation:false` **und** keinem auflösbaren Parent wird abgelehnt. **Keine Aktion nötig**,
wenn ihr bei den Defaults bleibt (Root erlaubt, freie Parent-Auswahl).

### 6.3 DI + Mail

- `AddMudBlazorHierarchyOnboardingViews<TContext>()` registriert jetzt **zusätzlich** den
  `ITenantInvitationHandler` (Backend für Erstellen/Auflisten/Widerrufen + Token-Annahme) — **kein extra
  Aufruf nötig**. Die Flat-Variante (`AddMudBlazorOnboardingViews<TContext>()`) bekommt ihn bewusst nicht.
- **Mail:** Die Einladungs-Mail läuft über die neue Core-Abstraktion **`IAppMailSender`**. Sie wird von
  IdentityShared automatisch registriert, wenn `UseDefaultMailSender` aktiv ist (derselbe Schalter, der schon
  `IEmailSender`/Bestätigungsmail verdrahtet) — dann **keine Aktion**. Wer einen eigenen Mailversand fährt,
  registriert eine eigene `IAppMailSender`-Implementierung. `…AdminViews` zieht dafür **kein** Identity.UI.

### 6.4 Neue Routen + Navigation

Die Pages leuchten über das Routing-Assembly automatisch auf — der Host muss nur ggf. Nav-Links setzen:

| Route | Auth | Zweck | Nav nötig? |
|---|---|---|---|
| `/Account/Onboarding/Start` | anonym | Direkt-Onboarding (Account+Tenant), deferred (2a) | optional (z.B. von Login) |
| `/Account/Onboarding/Invitation/{token}` | anonym | Einladungs-Annahme (2b) | nein (kommt per Mail-Link) |
| `/Account/Onboarding/CreateTenant` | `[Authorize]` | Tenant anlegen (bestehend; akzeptiert jetzt `?invitation=`) | bestehend |
| `/Account/Onboarding/MyTenants` | `[Authorize]` | eigene Tenants + Einladungen annehmen (bestehend) | bestehend |

Der deferred 2a-Abschluss passiert idempotent beim ersten Login-Landing (`MyTenants`) bzw.
E-Mail-Confirm — Voraussetzung ist nur, dass eure `/Account/ConfirmEmail`-Page erreichbar ist (Standard).

### 6.5 Tenant-Admin-View konsolidiert (`/Onboarding/BillingProfile`) — **Routen + Permissions geändert**

Die drei getrennten Admin-Seiten **`/Onboarding/BillingProfiles`** (Liste), **`/Onboarding/EmployeeRoleMappings`**
und **`/Account/Onboarding/Invitations`** wurden zu **einer** tab-basierten Detail-View
**`/Onboarding/BillingProfile`** (Singular) zusammengeführt — für den Tenant-Admin seinen *eigenen* Tenant.
Ein Tenant hat max. 1 Rechnungsprofil, daher kein Listing mehr. Vier Tabs:

| Tab | Inhalt | Gate (View/Write, Write ⊇ View) |
|---|---|---|
| Rechnungsprofil | Profil/Adresse (leer = impliziter Create) | `Onboarding.Admin.BillingProfile.View` / `.Write` |
| Benutzer & Einladungen | Mitarbeiter + Employee-Einladungen, aufklappbar → Rollen-Zuweisung | `Onboarding.Admin.Employees.View` / `.Write` |
| Rollendefinitionen | EmployeeRoleMappings, DirectRole aufklappbar → PermissionSets | `Onboarding.Admin.RoleMappings.View` / `.Write` + Kind-Gate `.DirectRole` / `.PermissionSet` |
| Sub-Tenant-Einladungen (nur Tree) | Kind-Tenant-Einladungen | `Onboarding.Admin.SubTenants.View` / `.Write` |

**Nav umbiegen (Pflicht):** Ersetzt eure Menü-/Nav-Links auf die drei alten Routen durch **`/Onboarding/BillingProfile`**.
Die alten Routen existieren nicht mehr (404).

**Neue Permissions seeden (Pflicht), alte entfernen:** In einer Migration (`migrationBuilder.InsertData("Permissions", …)`):

```
Onboarding.Admin.BillingProfile.View      Onboarding.Admin.BillingProfile.Write
Onboarding.Admin.Employees.View           Onboarding.Admin.Employees.Write
Onboarding.Admin.RoleMappings.View        Onboarding.Admin.RoleMappings.Write
Onboarding.Admin.RoleMappings.DirectRole  Onboarding.Admin.RoleMappings.PermissionSet
Onboarding.Admin.SubTenants.View          Onboarding.Admin.SubTenants.Write
```

> `.Write` impliziert Lese-Zugriff (Tab sichtbar bei View **oder** Write). Bei Rollendefinitionen heißt **anlegen/
> bearbeiten je Kind**: man braucht `.Write` *oder* das passende Kind-Recht (`.DirectRole` / `.PermissionSet`) —
> so lässt sich ein Tenant-Admin auf nur eine Art beschränken. Das Gate wird serverseitig im Handler **und** im
> UI (SecureView) erzwungen.

**Entfallen:** die alten Permissions **`ManageEmployees`** und **`Invitations.ViewSub` / `.CreateSub` / `.ViewEmp` /
`.CreateEmp`** werden nicht mehr ausgewertet — sie können aus euren Rollen/Seeds entfernt werden (Aufräumen optional,
schaden tun sie nicht). Feature-Gate bleibt `ITVAdminViews`.

---

## 7. EntityWriteTracker — FK-Label-Cache-Invalidierung (opt-in)

Die Blazor-AdminViews cachen ForeignKey-**Labels** (die Klartext-Anzeige zu FK-IDs in Grids/Dropdowns)
pro Circuit/Request. Bisher war die Invalidierung an einen einzelnen, global registrierten Tracker
gebunden, der nie automatisch befüllt wurde — die Labels wurden faktisch nur über die TTL frisch.

Neu ist eine generische, **pro-DbContext** arbeitende Infrastruktur in `ITVComponents.EFRepo`
(`IEntityWriteTracker<TContext>`) plus ein EF-`SaveChanges`-Interceptor
(`EntityWriteTrackerInterceptor`), der bei **jedem** `SaveChanges`/`SaveChangesAsync` die geschriebenen
Tabellen markiert. Der FK-Label-Cache holt sich den Tracker jetzt **pro Connection**
(`IServiceProvider.TrackerForContext(...)`) und invalidiert betroffene Tabellen sofort statt erst nach TTL.

**Aktivierung — ein Schalter im TenantSecurity-WebPart** (`ActivationSettings`-Config):

```json
{ "ActivationSettings": { "UseEntityTracker": true } }
```

Das bewirkt zweierlei (beides nur, wenn `true`):
- Registrierung des Singletons `IEntityWriteTracker<>` → `EntityWriteTracker<>` (pro konkretem Context-Typ),
- Einhängen des `EntityWriteTrackerInterceptor` in den DbContext (`ConfigureDbInterceptors`).

| Punkt | Verhalten |
|---|---|
| Default (`UseEntityTracker` weggelassen / `false`) | **kein** Verhaltenswechsel — FK-Labels bleiben TTL-basiert frisch |
| `true` | sofortige Cache-Invalidierung der geschriebenen Tabellen, zusätzlich zur TTL-Obergrenze |

**Blazor-seitig keine Aktion:** `AddToolkitForeignKeyCache()` (vom Blazor.MudBlazor-WebPart ohnehin
aufgerufen) registriert den alten `IForeignKeyWriteTracker` **nicht mehr** — der Typ ist entfallen.
Wer ihn direkt referenziert hat (unüblich, war `internal`), wechselt auf
`ITVComponents.EFRepo.Helpers.IEntityWriteTracker`.

> **Hinweis:** Die Invalidierung greift nur für Contexts, für die der Tracker registriert ist (also bei
> `UseEntityTracker:true`). Für Contexts ohne Tracker fällt der FK-Cache stillschweigend auf reines
> TTL-Verhalten zurück — kein Fehler, nur etwas „langsamere" Frische.

**Auch die FK-Auswahl-Komponenten** (`ForeignKeySelect`, `ForeignKeyAutocomplete` mit `ServerFilter=false`)
laden bei aktivem Tracker ihre **Options-Liste** neu, sobald die hinterlegte Tabelle geschrieben wurde —
z.B. ein neuer Authentication-Type, der in einem anderen Fenster erfasst wird, erscheint im offenen Dialog,
ohne ihn neu zu öffnen. (Voraussetzung: der `Table`-Parameter entspricht dem DB-Tabellennamen, was bei den
Toolkit-FK-Quellen der Fall ist. `ServerFilter=true` fragt ohnehin pro Tastendruck live ab.)

### 7a. Permissions & Navigation ziehen sofort (gleicher Schalter)

> **Gilt ab `5.0.0-PRE059`.** (Die FK-Label-Cache-Invalidierung aus Abschnitt 7 ist bereits in `PRE058`
> enthalten; die hier beschriebene Permission-/Navigations-Invalidierung kam danach dazu.)

Derselbe `UseEntityTracker`-Schalter speist jetzt zusätzlich eine **host-neutrale Invalidierung** für die
beiden Puffer, die im Blazor-Betrieb dafür sorgten, dass **gewährte/entzogene Rechte und Menü-Änderungen
nicht sofort zogen**:

- **Cookie-Permission-Cache** (`UserScope`, 30-Min-TTL): wird zusätzlich invalidiert, sobald eine
  security-relevante Tabelle geschrieben wurde (Permissions, RolePermissions, Roles, RoleRole-Vererbung,
  UserRoles, GlobalRoles/-Permissions, GlobalToLocalRoles, TenantUsers, Tenants, FeatureActivations, Features).
- **Navigations-Menü** (`Navigator`, pro Circuit gecacht): wird neu gebaut, sobald Navigations- **oder**
  security-relevante Tabellen geschrieben wurden (Menü-Sichtbarkeit hängt an Permissions/Features).
- **`isAuthenticatedCache`** im SecurityRepository: wird bei security-relevanten Writes geleert.

Das passiert über eine Core-Abstraktion `IEntityChangeSignal` (EF-Impl `EntityChangeSignal<TContext>`,
Singleton, wird mit `UseEntityTracker:true` automatisch registriert). **Keine Konfiguration nötig** über den
`UseEntityTracker`-Schalter hinaus; die Puffer-Konsumenten ziehen das Signal selbst (no-op ohne Tracker).

**Topics sind frei konfigurierbar — pro DbContext.** Signal und Optionen sind **generisch über den Context**:
`IEntityChangeSignal<TContext>` und `EntitySignalOptions<TContext>`. So kann eine App mit **mehreren
DbContexten** je Context unabhängig Topics definieren. Das Toolkit seedet `Security`/`Navigation` für den
Security-Context; **jeder Consumer — auch außerhalb des Toolkits — kann für einen beliebigen Context additiv
eigene Topics/Entities registrieren**:

```csharp
// Voraussetzung für einen eigenen Context: dessen Writes müssen getrackt werden
optionsBuilder.AddEntityWriteTrackerInterceptor(services);          // EFRepo-Extension, im OnConfiguring/DbContextOptions
services.AddSingleton(typeof(IEntityWriteTracker<>), typeof(EntityWriteTracker<>));   // falls nicht schon offen registriert

services.Configure<EntitySignalOptions<MyContext>>(o => o.Add("MyTopic", typeof(MyEntity), typeof(OtherEntity)));
// danach: IEntityChangeSignal<MyContext>.GetLastChange("MyTopic") / .Changed-Event
```

Die **nicht-generische** `IEntityChangeSignal` bleibt als Alias auf den **Security-Context** registriert — die
context-agnostischen Verbraucher (Navigation, Permission-Scope, `EntityChangeRefresher`) nutzen sie unverändert.
Das Matching ist zuweisungsbasiert: ein registrierter Typ deckt eine Entity, wenn sie ihm gleicht, von ihm
erbt/ihn implementiert oder — bei einer offenen Generic-Definition (`typeof(Role<>)`) — ihn in der
Basis-/Interface-Kette trägt. Es lassen sich also Basistypen **und** konkrete Entity-Typen registrieren.

**Re-Select beim nächsten Zugriff ist automatisch.** Damit ein *bereits gerendertes* Nav-Menü (oder eine
Seite) sich **ohne** Nutzerinteraktion sofort aktualisiert, gibt es die opt-in-Komponente
**`EntityChangeRefresher`** (in `ITVComponents.WebCoreToolkit.Blazor`, also Telerik- **und** MudBlazor-tauglich).
Im Host das Menü (bzw. den zu aktualisierenden Bereich) im **interaktiven** Render-Mode umschließen:

```razor
@using ITVComponents.WebCoreToolkit.Blazor.SharedComponents
@using ITVComponents.WebCoreToolkit.Caching

<EntityChangeRefresher Watch="@EntityChangeTopics.Navigation">
    @* euer NavMenu / die berechtigungsabhängige UI *@
</EntityChangeRefresher>
```

`EntityChangeRefresher` abonniert das Singleton-Signal, re-rendert den Inhalt bei relevanter Änderung und
ruft vorab `IPermissionScope.Refresh()` (re-resolved Scope → frische Permissions/Features), sodass das
Re-Render bereits gegen die neuen Rechte prüft. Parameter: `Watch` (Default `Navigation`),
`RefreshPermissionScope` (Default `true`), `OnChanged` (EventCallback). Ohne aktiven Tracker ist die
Komponente ein transparenter Pass-Through. Sie hängt am non-generischen Signal (= **Security-Context**).

Für einen **anderen DbContext** gibt es die per-Context-Variante **`ContextEntityChangeRefresher<TContext>`**
(gleiche Parameter), die `IEntityChangeSignal<TContext>` abonniert:

```razor
<ContextEntityChangeRefresher TContext="MyOtherContext" Watch="Pricing" RefreshPermissionScope="false">
    @* UI, die auf Writes in MyOtherContext reagieren soll *@
</ContextEntityChangeRefresher>
```

(Ein **distinkter Name** ist nötig, weil Razor Komponenten-Tags über den einfachen Namen auflöst und eine
gleichnamige generische Variante mit der nicht-generischen verschmelzen würde → Build-Fehler `RZ10009`.)

> **Granularität:** Das Signal ist tabellen-/global-granular (nicht pro Tenant/User) — jeder relevante Write
> invalidiert die Puffer aller Circuits. Bewusst gewählt: lieber ein Re-Select zu viel als stale Rechte.

---

## 8. Per-Operation-Contexts für Plugins & Diagnostics/ForeignKeys (IDbContextFactory) — opt-in

**Hintergrund.** Toolkit-seitig laufen alle Security-Services jetzt pro Operation über eine frische, kurzlebige
Context-Instanz aus einer `IDbContextFactory` (statt eines geteilten, circuit-langlebigen `DbContext`). Das ist
Blazor-sicher (kein „second operation on this context", keine stale data). Drei **konsumentenseitige** Stellen
müssen nachgezogen werden, **falls** ihr dort den System-Context als Dependency konfiguriert habt — typischerweise
unter dem Namen `"sys"`.

> **Wichtig:** Methode ist `IDbContextFactory<T>.CreateDbContext()` (nicht `GetInstance()`). Der so erzeugte
> Context ist **tenant-korrekt**, weil ihn das Toolkit an den aktuellen `IPermissionScope`/`IContextUserProvider`
> bindet — **kein** roher DI-`CreateScope()` (das würde Mandant/User verlieren).

### 8.1 Plugin-Dependencies (`FactoryOptions.AddDependency`)
Bisher (geteilter Context):
```csharp
options.AddDependency("sys", p => p.GetService<ApplicationDbContext>());
```
Neu (frischer per-Operation-Context, am Plugin-Scope-Ende disposed):
```csharp
options.AddDependency("sys",
    p => p.GetService<IDbContextFactory<ApplicationDbContext>>().CreateDbContext(),
    disposeWithScope: true);
```
Konsumenten, die Plugins laden, öffnen dafür eine **Operation-Scope** und laden die Plugins daraus:
```csharp
using var scope = pluginHelper.CreateOperationScope();   // IWebPluginHelper
var plugin = scope.LoadPlugin<IMyPlugin>(uniqueName, ctor);
// ... plugin nutzen (bekommt "sys" = per-Op-Context) ...
// Dispose der Scope → Scope-Plugins UND der per-Op-Context werden disposed
```
Default (`disposeWithScope: false`) = bisheriges Verhalten: der Wert überlebt den Scope (host-/DI-owned).

### 8.2 Diagnostics-/ForeignKey-Quelle, die ein **Plugin** ist
Gibt euer `RegisterService`-Delegate eine über ein Plugin erzeugte Quelle zurück, paart sie mit ihrer Scope via
`ScopedDataSource` — das Toolkit disposed die Scope nach der Query:
```csharp
diagOptions.RegisterService("sys", (sp, name, area) =>
{
    var scope = sp.GetService<IWebPluginHelper>().CreateOperationScope();
    var src   = scope.GetPlugin<MyContextPlugin>();   // Plugin liefert DbContext/Adapter/FK-Source
    return new ScopedDataSource(src, scope);          // owner = scope
});
```

### 8.3 Diagnostics-/ForeignKey-Quelle als schlichter per-Op-Context (ohne Plugin)
Owner ist dann der Context selbst (er ist `IDisposable`):
```csharp
diagOptions.RegisterService("sys", (sp, name, area) =>
{
    var ctx = sp.GetService<IDbContextFactory<ApplicationDbContext>>().CreateDbContext();
    return new ScopedDataSource(ctx, ctx);
});
```
Gebt ihr (wie bisher) eine **schlichte, scoped** Quelle zurück (kein `ScopedDataSource`), bleibt alles beim Alten
(host-/DI-owned, nichts wird vom Toolkit disposed). Die toolkit-internen Diag/FK-Konsumenten disposen die Quelle
nach Gebrauch korrekt (auch bei lazy gestreamten Ergebnissen) — ihr müsst dafür nichts tun.

### 8.4 FileHandler — automatisch per-Operation, **keine zusätzliche Verdrahtung**
Der zentrale FileHandler-Dispatch (`IFileServiceHandler.ProcessFileUpload`/`ProcessFileDownload`, von MVC- **und**
Blazor-Edge genutzt) lädt den FileHandler-Plugin jetzt aus einer `CreateOperationScope()` statt aus der
ambient-Factory. Folge: Ein FileHandler, der den System-Context als **scope-owned** Dependency bezieht (also „sys"
mit `disposeWithScope:true` gemäß §8.1), bekommt **pro Up-/Download einen frischen, tenant-korrekten per-Op-Context**,
der am Operationsende disposed wird — **ohne dass ihr im FileHandler oder am Dispatch etwas ändern müsst**. Beim
Download wird die Scope-Disposal an `FileReadResult.DeferredDisposals` gehängt, damit ein lazy gestreamter Inhalt
(z.B. `VideoTutorialFileHandler` über `db.Database.UseConnection`) erst **nach** dem Servieren des Streams disposed
wird. Habt ihr „sys" **nicht** als scope-owned konfiguriert (§8.1 nicht aktiviert), ändert sich nichts: die
Operation-Scope ist leer, der Context bleibt geteilt wie bisher.

---

## 9. Auto-Permission-Registration — Admin-Rolle sammelt Modul-Rechte automatisch (opt-in, neu in `5.0.0-PRE098`)

**Problem (Anstoß aus MLM):** Auf einer **frischen** DB registriert das Toolkit nur einen Teil der globalen
Permissions (z.B. 47 statt 64 in der gewachsenen DB) — `Navigate`, `SwitchTenant`, `Onboarding.Admin.*` u.a.
fehlen, weil sie nicht statisch geseedet werden. Folge: Navigation-Einträge ohne Permission, leere Grants für
die nicht-Admin-GlobalRoles.

**Lösung:** Statt eine statische Permission-Seed-Liste zwischen Toolkit und MLM synchron zu halten,
materialisiert das Toolkit jetzt jede **genuin von einem Authorization-Gate angeforderte** Permission selbst
(global, `TenantId == null`) und grantet sie an eine konfigurierte GlobalRole. Eine frische DB füllt ihren
Permission-Katalog damit von selbst, sobald ein Admin durch die App navigiert.

**Aktivierung — zwei Schalter im TenantSecurity-WebPart** (`ActivationSettings`-Config):

```json
{ "ActivationSettings": {
    "AutoRegisterRequestedPermissions": true,
    "AutoRegisterPermissionsGrantRole": "<Name eurer globalen Admin-Rolle>"
} }
```

- `AutoRegisterRequestedPermissions` (bool, default `false`): schaltet das Feature ein.
- `AutoRegisterPermissionsGrantRole` (string): **Name der globalen Admin-Rolle**. Jede neu angelegte — und
  jede bereits existierende, aber neu angeforderte — Permission wird dieser GlobalRole gegrantet. Leer/`null`
  = Permissions werden nur angelegt, ohne Grant.

**Warum die Admin-Rolle das richtige Ziel ist:** Die Admin-GlobalRole ist **kein Bypass** — sie ist
permission-getrieben und hat nur die geseedeten Rechte. Der Auto-Grant an sie ist genau der Sinn: sie sammelt
jede modul-angeforderte Permission automatisch ein. Wer die globale Admin-Rolle erhält (z.B. der TenantOwner
des Admin-Tenants), erbt damit lückenlos **alle** Rechte, die irgendein Modul anfordert. Ein zusätzlicher Grant
an `TenantOwner`/`DefaultUser` ist dafür **nicht** nötig.

**Verhalten / Eigenschaften:**
- Eine Permission entsteht erst, wenn **irgendein authentifizierter User** das zugehörige Gate erstmals trifft
  → der Katalog füllt sich „lazy" beim Admin-Rundgang, nicht schon beim Start. Für Vollständigkeit muss ein
  Admin einmal die jeweiligen Bereiche besuchen.
- Je Permission-Name max. **ein** DB-Versuch pro Prozess (Claim-Dedup) → Authorization-Hot-Path bleibt billig.
- Nur **echte** Gates lösen aus; reine „known-only"-Proben (z.B. Plugin-Namen-Checks) legen **keine** Permissions an.
- Greift in **Flat- und Tree/Hierarchy-Context** gleichermaßen (MLM fährt Tree).
- Der Write läuft über einen frisch geleasten per-Operation-Context (kollisionsfrei zum circuit-scoped Context)
  und hebt das EntityChangeSignal → neue Grants wirken **in der laufenden Session**.

**Sync-Pflicht (wichtig):** Sobald aktiviert, den idempotenten Startup-Block in `MLMManager.Web/Program.cs`
(„Ensure permissions … NOT auto-registered on a fresh database", `INSERT … WHERE NOT EXISTS`) **entfernen**,
sonst Doppelpflege/Divergenz. Kurzfristig kollidiert nichts (beide idempotent, computed
`PermissionNameUniqueness` verhindert Duplikate ohnehin), aber die Permission-Verantwortung soll eindeutig auf
einer Seite liegen. Die übrigen ADM-Referenzdaten (GlobalRolePermission-**Grants** für `TenantOwner`/`DefaultUser`,
Navigation etc.) bleiben im MLM-Seed — das Feature legt nur die **Permissions selbst** (+ Admin-Grant) an, nicht
die fachlichen Grants der nicht-Admin-Rollen.

---

## 10. Onboarding Tenant-Anlage — IDENTITY_INSERT-Fix + Transaktions-Härtung (`5.0.0-PRE108`)

**Symptom (Anstoß aus MLM):** Der Abschluss des Tenant-Onboardings (nach Mail-Bestätigung → Login →
`MyTenants` → Registrierung abschließen) crashte beim Anwenden des TenantTemplates mit:

```
Cannot insert explicit value for identity column in table 'Tenants' when IDENTITY_INSERT is set to OFF.
Cannot insert explicit value for identity column in table 'TenantUsers' when IDENTITY_INSERT is set to OFF.
```

Folge: der Tenant wurde halb angelegt, das `PendingOnboarding` **nicht** auf `Committed` gesetzt, und jeder
Neuversuch legte einen **weiteren** (nicht wirklich berechtigten) Tenant für dasselbe Pending an.

**Ursache (toolkit-seitig behoben, kein MLM-Code nötig):** Der `afterApply`-Callback der Template-Anwendung lief
auf einem separat geleasten Context, bekam aber die Admin-`TenantUser`- (+ deren `Tenant`-) Navigation aus dem
Handler-Context — EF wollte beide mit **expliziter PK** neu INSERTen. Fix = Skalar-FK statt Navigation.

**Zusätzlich (Transaktions-Härtung):** Der Blazor-Onboarding-Abschluss läuft jetzt **atomar** — Pending-Konsum,
Tenant/Admin/Profil-Anlage, Template-Anwendung und `pending.Committed` committen in **einer** Transaktion auf
**einer** Connection (via `IExecutionStrategy` → kompatibel mit `EnableRetryOnFailure`). Ein Fehler rollt alles
zurück: keine halben Tenants, keine Duplikate. Ergänzend gibt es eine fortsetzbare Resume-Logik über die neue
Spalte `PendingOnboarding.CreatedTenantId`.

### 10.1 EF-Migration — **Pflicht ab `5.0.0-PRE108`, sonst Runtime-Crash**

Mit dem Update auf **`5.0.0-PRE108`** hat `PendingOnboarding` eine neue, nullbare Spalte `CreatedTenantId (int?)`.
Die Spalte wird per Konvention gemappt (keine `OnModelCreating`-Änderung nötig), **aber** die Migration muss
host-seitig generiert und angewendet werden — sonst erwartet das Modell eine Spalte, die es in der DB nicht gibt:

```bash
dotnet ef migrations add PendingOnboardingCreatedTenantId   # im MLM-Host-Projekt (ApplicationDbContext)
dotnet ef database update
```

Additive, nullbare Spalte → unkritisch, keine Datenmigration.

### 10.2 Keine Config-/API-Änderung

Kein neuer Schalter, keine geänderte Signatur auf eurer Seite. Nach Paket-Bump auf `5.0.0-PRE108` + Migration
ist der Flow einfach robust. Bereits durch Fehlversuche entstandene **Alt-Orphan-Tenants** räumt das Feature
nicht rückwirkend auf (einmalig manuell bereinigen, falls noch vorhanden).

### 10.3 Scope-Hinweis

Gehärtet wurde der **Blazor**-Onboarding-Flow (`OnboardingHandler` / `HierarchyOnboardingHandler`). Der ältere
**MVC/Telerik**-Flow (`RegistrationController` / `CreateTenant.cshtml.cs`) hat nur den IDENTITY_INSERT-Crash-Fix
erhalten, **keine** Transaktions-Härtung. Wer den MVC-Pfad noch nutzt, meldet sich für eine gleichwertige Härtung.

### 10.4 Rollendefinitionen-Tab (`/Onboarding/BillingProfile`) — UX + neuer opt-in Schalter

Verbesserungen am Rollendefinitionen-Grid (EmployeeRoleMappings), **keine** Migration/Config-Pflicht:

- **Haupt-Grid zeigt nur bearbeitbare Zeilen:** DirectRole-Zeilen nur bei `Onboarding.Admin.RoleMappings.DirectRole`
  **oder** `.Write`, PermissionSet-Zeilen nur bei `.PermissionSet` **oder** `.Write`. Ein reiner
  `.View`-User (ohne Kind-Write) sieht das Haupt-Grid **leer** — bewusst so. Im aufgeklappten Sub-Grid werden die
  Permission-Sets **immer** angezeigt (nötig zum Zuweisen), unabhängig vom Schreibrecht.
- **Anzeigename bevorzugt:** Haupt-Liste + Unter-Listen zeigen den (optional mehrsprachigen JSON-)`DisplayName`
  via Toolkit-`Translate` statt des rohen Rollennamens; Fallback = Rollenname.
- **Dritter Mapping-Typ „Delegation-Rolle"** (`EmployeeRoleMappingKind.Delegation = 2`, additiver Enum-Wert,
  **keine** Migration): strukturell wie eine DirectRole (klappt auf, PermissionSets werden per RoleRole-Vererbung
  aktiviert), aber mit **zwei Berechtigungsstufen**. Zwei neue gated Permissions:
  - `Onboarding.Admin.RoleMappings.Delegation` — **Voll-Edit** (anlegen/bearbeiten/löschen/umbenennen + Sets zuweisen),
    analog zu `.DirectRole` / `.PermissionSet` (oder generisch `.Write`).
  - `Onboarding.Admin.RoleMappings.DelegationAssign` — **schwächere Stufe**: Delegation-Rolle **sehen** und
    PermissionSets an-/abwählen, aber **nicht** neu anlegen/löschen/umbenennen.

  **Seeding:** die beiden Permission-Namen anlegen/granten wie die übrigen `Onboarding.Admin.RoleMappings.*`
  (bzw. via Auto-Permission-Registration §9, falls aktiv — sie werden beim Betreten des Tabs angefordert).
- **Neuer opt-in Schalter** `TenantSetup.ForceDedicatedRoleForMappings` (bool, default `false`): auf `true`
  gesetzt, blendet der „Neues RoleMapping"-Dialog den „bestehende Rolle wählen"-Picker aus und legt **immer** eine
  neue TenantRole an; der Handler weist das Verknüpfen einer bestehenden Rolle zusätzlich ab. Verhindert, dass im
  Produktivbetrieb versehentlich eine bestehende (rechtetragende) Rolle als DirectRole umfunktioniert wird. Bei
  Namenskollision wird hochgezählt (`Name` → `Name_1` … `Name_5`); sind Basis + 5 Suffixe belegt, schlägt das
  Speichern fehl. Ein Umbenennen des Mappings ändert nur das Anzeige-Label — die zugrundeliegende SecurityRole
  behält ihren bei Erstellung vergebenen Namen (stabiler Template-Key).

```json
{ "TenantSetup": { "ForceDedicatedRoleForMappings": true } }
```

---

## 11. Verifikation auf eurer Seite

- Build der gesamten Solution grün (alle eigenen FileHandler + Cookie-Scope-Config angepasst).
- **Onboarding:** Migration angewendet (Tabellen `PendingOnboarding` + `TenantInvitation` existieren);
  Admin erstellt unter `/Account/Onboarding/Invitations` eine Sub-Tenant-Einladung → Mail/Link kommt an →
  Annahme über den Link legt einen Child-Tenant unter dem einladenden Parent an.
- **Manueller Zwei-Tab-Check (Blazor):** zwei Tabs mit unterschiedlichem `?tenant=…` öffnen, in jedem
  eine tenant-spezifische Liste laden → jeder Tab zeigt ausschließlich seine Tenant-Daten, kein Überlauf.
- **Negativ-Check:** `?tenant=` mit einem Tenant, für den der User **nicht** berechtigt ist → es darf der
  Default-Tenant greifen, niemals der eingeschleuste. (Das Gate ist toolkit-seitig durch Unit-Tests
  abgesichert; der Host-Check bestätigt die End-to-End-Verdrahtung über den realen SecurityRepository.)

---

## 12. Paket-Versionen anheben (`5.0.0-PRE118`)

Beim Hochziehen der `ITVComponents.*`-NuGet-Referenzen auf **`5.0.0-PRE118`** solltet ihr die folgenden Framework-
und Fremdpaket-Versionen **mitziehen** — das Toolkit ist gegen diese gebaut (sonst Versions-Divergenz / NU-Warnungen):

| Paket(gruppe) | Version |
|---|---|
| `Microsoft.EntityFrameworkCore*`, `Microsoft.AspNetCore.*`, `Microsoft.Extensions.*`, `System.*` (Runtime), `Microsoft.AspNetCore.Identity.*` | **`10.0.9`** |
| `Npgsql.EntityFrameworkCore.PostgreSQL` (nur PostgreSQL-Hosts) | **`10.0.2`** |
| `MudBlazor` | **`9.6.0`** |
| `BlazorMonaco` | **`3.5.0`** |
| `Scriban` | **`7.2.5`** |
| `Microsoft.OpenApi` | **`3.8.0`** |
| `Microsoft.IdentityModel.Tokens.Saml` (nur SAML) | **`8.19.1`** |
| `Azure.Storage.Blobs` (nur Azure-Blob) | **`12.29.1`** |
| `Google.Protobuf` / `Grpc.Tools` (nur gRPC/IPC) | **`3.35.1`** / **`2.82.0`** |
| `PrettyPrompt` / `System.Management.Automation` (nur PowerShell) | **`6.0.4`** / **`7.6.3`** |
| `Extended.Wpf.Toolkit` (nur WPF) | **`5.1.2`** |
| `Stripe.net` (nur Billing) | **`52.1.0`** ⚠️ Major-Sprung 51→52 — prüft eure Stripe-API-Nutzung |

**Bewusst NICHT angehoben** (übernehmt das ebenfalls **nicht**):
- **`Microsoft.CodeAnalysis.*` bleibt `5.0.0`.** `5.6.0` ist inkompatibel mit `Microsoft.EntityFrameworkCore.Design 10.0.9`, das transitiv `CodeAnalysis.CSharp.Workspaces 5.0.0` zieht und `Common` auf exakt `5.0.0` pinnt → `NU1107` in Projekten, die Scripting **und** EFCore.Design kombinieren.
- **Test-Stack** (`Microsoft.NET.Test.Sdk` 17, `MSTest.*` 3) unverändert (Major-Sprung, nicht getestet).

MudBlazor `9.4 → 9.6` ist nur ein Minor — prüft eure eigenen MudBlazor-Verwendungen kurz auf Deprecation-Warnungen.

## 13. `ItvErrorBoundary` — Circuit vor Komponenten-Fehlern schützen (opt-in, empfohlen)

Unter **Blazor Server** reißt **jede unbehandelte Exception den ganzen SignalR-Circuit ab** (→ Reconnect-Overlay bzw.
Ctrl+F5). Neu im Toolkit: die wiederverwendbare Komponente **`ItvErrorBoundary`** (Namespace
`ITVComponents.WebCoreToolkit.Blazor.SharedComponents`, in `Blazor.MudBlazor`). Sie fängt Render-/Lifecycle-**und
Event-Handler**-Fehler (also auch fehlgeschlagene Saves) im umschlossenen Bereich ab und **hält den Circuit am Leben** —
ohne dass ihr überall try/catch braucht.

**Einbau (ein Ort, schützt alle Toolkit-Seiten):** im Host-Layout `@Body` umschließen:
```razor
@using ITVComponents.WebCoreToolkit.Blazor.SharedComponents
<ItvErrorBoundary>
    @Body
</ItvErrorBoundary>
```
Optional die Meldung/den Retry überschreiben (beide Slots bekommen `ItvErrorContext` = `Exception` + `Recover`):
```razor
<ItvErrorBoundary>
    <Actions Context="err"><MudButton OnClick="@(() => err.Recover())">Erneut versuchen</MudButton></Actions>
    <ChildContent>@Body</ChildContent>
</ItvErrorBoundary>
```
`Notification` = ganze Meldung selbst gestalten, `Actions` = nur der Recover-Bereich. Weitere Parameter: `Title`,
`RecoverText`, `Severity`, `ShowDetails` (Default false), `RecoverOnNavigation` (Default true → alter Fehler wird beim
Navigieren automatisch zurückgesetzt), geerbtes `MaximumErrorCount`. Zusätzlich empfehlenswert: das Blazor-**Reconnect-
Overlay** im Host konfigurieren, damit ein tatsächlich abgerissener Circuit automatisch neu verbindet.
**Grenze:** echte fire-and-forget-async-Exceptions (nicht awaitet) entkommen jeder Boundary — die müssen an der
Startstelle behandelt werden.

## 14. PermissionSet-Aktivierung propagiert jetzt cross-tenant — **Pflicht-Migration (`ConfigureViews`)**

Die Rollen-/Tenant-Baum-Auflösung propagiert jetzt auch die **cross-tenant Reichweite** einer per `PermissionSet`
aktivierten Rolle (intra-tenant Closure der effektiven Rollen). Dafür wurden die generierten SQL-Objekte geändert
(neue Inline-TVF `GetEffectiveTenantUserRoles(@tenantUserId)`; die Rollen-Tree-Prozeduren/-Funktionen ankern auf die
effektive statt nur die direkt zugewiesene Rollenmenge).

- **Pflicht:** eine **neue Konsumenten-Migration**, die `SqlColumnsSyntaxHelper.ConfigureViews(migrationBuilder)` erneut
  ausführt (idempotent: `DROP … if exists` + `CREATE`), damit die neue TVF **und** die regenerierten Prozeduren
  deployt werden. Ohne diese Migration bleiben die alten Prozeduren aktiv und die Downline-Propagation greift nicht.
- Der LINQ-Zwilling (`DbSecurityRepository.GetRootTenants`/`GetChildTenants`, Tenant-Switcher) braucht **keine**
  Migration — er ist im Toolkit angepasst.
- Schema **unverändert** (keine EF-`migrations add`-Tabellenänderung nötig, nur die View/Proc-`Sql()`-Ausführung).

Details/Repro: `docs/ISSUE-MLM-PermissionSet-CrossTenant-Propagation.md`.

## 15. Tenant-Template: `BasicTenantType`, Apply-Modes, Re-apply (opt-in, kein Schema-Change)

- **`TenantSetupOptions.BasicTenantType`** (neu, bevorzugt): Onboarding wählt das Template über den **TenantType**
  (`TenantType.TenantTemplate`) statt über den Template-Namen. Vorrang: Invitation-Override > `BasicTenantType` >
  `BasicTenantTemplate` (legacy, bleibt als Fallback). Der onboardete Tenant wird mit dem `TenantTypeId` getaggt.
  Aktion: optional die `TenantSetup`-GlobalSetting um `BasicTenantType` erweitern (sonst greift weiter `BasicTenantTemplate`).
- **Apply-Modes** (`Auto`/`Additive`/`Forced`) — pro Bereich am Template (`ApplyModeForRoles`, `…ForPlugIns`, …) und/oder
  als Methoden-Default. `Auto` (Default) erbt: an der Methode → `Forced`, am Template → aufgelöster Methoden-Wert.
  **Bestandsschutz:** ohne gesetzte Modi = `Forced` = bisheriges (löschendes Sync-)Verhalten, kein Bruch.
  `Additive` = reines Upsert (nichts löschen).
- **`TenantTemplateMarkup.Extensions`**: Modell-Änderung (`Dictionary<string,string>` → `Dictionary<string,
  TemplateExtensionMarkup>` mit `Payload`+`ApplyMode`). ⚠️ **Payload-Form seit §18 auf typisiert-polymorph umgestellt
  (Clean Cut)** — siehe §18; die frühere string-Back-Compat entfällt.
- **Template erneut anwenden:** Extension `services.ApplyTenantTypeTemplate(dbContext, tenant, mode = Additive)` (lädt das
  Template des TenantTyps und wendet es auf den Tenant an) — bzw. im Blazor-Tenants-Grid der neue Re-apply-Button (nur
  sichtbar, wenn dem Tenant ein TenantType **mit** Template zugewiesen ist; Permission `TenantTemplates.Write`).

Die neuen Settings-Editoren (GlobalSettings/TenantSettings mit CodeEditor + JSON/Plaintext-Switch) sind automatisch —
keine Host-Aktion, nur die Versionsanhebung (§12).

## 16. Billing: Add-ons sind jetzt plan-gebunden (n:m) — **Pflicht-Migration + `IBillingContext`-Anpassung**

Add-ons waren bisher **plan-unabhängig** (globale Preise + eigenes `BillingInterval` je Add-on). Neu: ein Add-on ist
nur noch **Identität** (Name/Beschreibung/Features), und seine **Buchbarkeit + Preis hängen an einer n:m-Verknüpfung
`PlanAddOn`**. Das Abrechnungs-Interval eines Add-ons wird jetzt **vom Plan geerbt** (ein Stripe-Abo ist single-interval)
— dadurch kann dasselbe Add-on unter einem Monats- **und** einem Jahresplan zubuchbar sein, mit je eigenem Preis.

**Schema-Änderungen (EF.Billing):**
- **NEU** `PlanAddOn` (`PlanAddOnId`, `PlanId`, `AddOnId`, unique `(PlanId, AddOnId)`) — die Buchbarkeits-Verknüpfung.
- **NEU** `PlanAddOnPrice` (`PlanAddOnPriceId`, `PlanAddOnId`, `Currency`, `Amount`, `ProviderPriceId`, unique
  `(PlanAddOnId, Currency)`) — **ersetzt** `AddOnPrice`.
- **ENTFERNT**: Tabelle `AddOnPrices`; Spalte `AddOn.BillingInterval`.
- `AddOn` behält `ProviderProductId` (Stripe-**Product** = Identität, eins je Add-on); die Stripe-**Prices** hängen
  jetzt an den `PlanAddOnPrice`-Zeilen und tragen das Plan-Interval.

**Pflicht auf eurer Seite:**
1. **`IBillingContext`-Vertrag geändert** — ersetzt im App-Context den DbSet `AddOnPrices` durch **`PlanAddOns`** +
   **`PlanAddOnPrices`** (sonst Compile-Break). Die 8 DbSets sind jetzt: `Plans`, `PlanPrices`, `PlanFeatures`,
   `AddOns`, `PlanAddOns`, `PlanAddOnPrices`, `AddOnFeatures`, `TenantSubscriptions`, `TenantSubscriptionItems`
   (+ euer `BillingFeatureGrant`). `ConfigureBilling()`-Aufruf bleibt unverändert (mappt die neuen Entities mit).
2. **Neue EF-Migration** (`dotnet ef migrations add BillingAddOnPlanLink` → `database update`): dropt `AddOnPrices` +
   `AddOn.BillingInterval`, legt `PlanAddOns` + `PlanAddOnPrices` an. Da Billing bei euch noch nie mit echten
   Produktivdaten lief, ist das ein sauberer Schnitt (alte Test-Add-on-Preise gehen verloren).
3. **Ersetzt das früher notierte Multi-Currency-Delta für Add-ons** (`AddOnPrices` existiert nicht mehr) — es gibt nur
   noch `PlanAddOnPrice`.

**Verhalten/UI (automatisch, keine Host-Aktion):** Add-ons werden jetzt **im Plan-Editor** (`/Billing/Plans`) gepflegt
— pro Plan ankreuzen, welche Add-ons buchbar sind, und je Add-on den Preis pro Währung setzen. Der Add-on-Editor
(`/Billing/AddOns`) pflegt nur noch Name/Beschreibung/Features. Der Checkout bietet dem Kunden je Plan nur die dafür
freigegebenen Add-ons an und lehnt planfremde Add-ons serverseitig ab. Der Synchronizer pusht Add-on-Prices mit dem
Interval des Plans; der Webhook mappt Stripe-Price → `PlanAddOnPrice` → Add-on.

## 17. System-Konfigurations-Export ist erweiterbar + Billing-Sektion (opt-in, kein Schema-Change)

Der herunterladbare System-Config (`Util/AssemblyDiagnostics` → „DownloadConfig", `sysCfg`) hatte eine **fest
verdrahtete** Sektionsliste (Permissions, Rollen, PlugIns, Navigation, TenantTemplates, …). Neu: **Feature-Libraries
können eigene Sektionen beisteuern** — ohne den Kern anzufassen. Dadurch exportiert/diff't der Config jetzt auch den
**Billing-Katalog** (Pläne, Add-ons, Verknüpfungen, Preise, Feature-Keys).

**Mechanik (für eigene Erweiterungen):**
- Neu in `ITVComponents.EFRepo.DataSync`: `IConfigExtension` (`Describe` = IST-Sektion als typisiertes Markup,
  `Compare` = liefert `Change[]`), polymorpher Basistyp `ConfigExtensionMarkup`, Attribut `[SystemConfigHandler(key,
  handlerType)]`, `ConfigExtensionOptions`, `services.AddSystemConfigExtension<TMarkup>()`.
- Der Markup-Typ wird per **System.Text.Json-Polymorphie** (`JsonHelper.ExtendNativeProtocolType`) registriert →
  die Sektion steht **typisiert** im Config-JSON (kein opaker Payload-String). Unbekannte Sektionen (Lib nicht
  installiert) werden beim Import **übersprungen** (`FallBackToBaseType`), nicht als Fehler.
- Apply ist geschenkt: die `Change`-Objekte laufen durch den bestehenden `SimpleDataApplyer` — kein eigener Apply-Code.

**Pflicht auf eurer Seite, damit die Billing-Sektion greift (rein Wiring, KEINE Migration):**
1. `services.AddBillingConfigExtension();` beim Startup (aus `ITVComponents.WebCoreToolkit.EntityFramework.Billing.Configuration`).
2. Euer Security-/Config-Handler-Context muss `IBillingContext` implementieren (tut er bereits fürs Billing).
3. **Das Config-Handler-Plugin muss den `IServiceProvider` in seinen Konstruktor gereicht bekommen** (die
   `SysConfigurationHandler`-Ableitungen nehmen ihn jetzt als optionalen 2. Ctor-Parameter). Fehlt er, bleibt die
   Erweiterung still wirkungslos (kein Crash), aber der Billing-Teil taucht dann nicht im Export auf.

**Bewusst NICHT im Export:** Stripe-Provider-IDs (umgebungsspezifisch → via „Push to Stripe" pro Umgebung neu) und
`TenantSubscription`s (Laufzeit-Zustand, kein Katalog).

**Beim ersten Host-Test besonders prüfen:** die Add-on-Preis-Sektion (`PlanAddOnPrice`) löst ihren Eltern-Datensatz
über `Plan.Name` + `AddOn.Name` auf (der einzige Navigations-basierte FK-Lookup) — Import einer Config mit Add-on-Preisen
gezielt gegentesten.

## 18. TenantTemplate-Extensions: typisierter polymorpher Payload statt opaquem String — **Clean Cut**

Die decoupled Template-Parts (`TenantTemplateMarkup.Extensions`, Mechanik aus §15) speicherten ihren Payload bisher als
**opaquen String** (jeder Part-Handler serialisierte sein Sub-DTO selbst in einen String → doppelt-escapetes JSON im
Template). Jetzt **typisiert-polymorph** — dasselbe Muster wie der erweiterbare Config-Export (§17): das Template-JSON
wird lesbar/direkt editierbar.

**Was sich änderte (library-seitig, schon erledigt):**
- `TemplateExtensionMarkup.Payload`: `string` → polymorpher Basistyp **`TemplateExtensionPayload`**
  (`[JsonPolymorphic]`, `FallBackToBaseType`). Der Legacy-`TemplateExtensionMarkupJsonConverter` (string-Back-Compat) **entfällt**.
- `ITenantTemplatePartHandler.Extract/Apply` arbeiten mit `TemplateExtensionPayload` statt `string`.
- Der EmployeeRoleMapping-Part-Handler nutzt jetzt `EmployeeRoleMappingTemplatePayload : TemplateExtensionPayload`
  (`Mappings`-Liste); der Payload-Subtyp wird in Onboarding-`WebPartInit` einmalig via
  `JsonHelper.ExtendNativeProtocolType<TemplateExtensionPayload, EmployeeRoleMappingTemplatePayload>(PartKey)` registriert
  (`ActivateFilters`-gegated, strategie-unabhängig).

**Konsequenz für euch:** ⚠️ **Bereits in der DB gespeicherte Templates, die eine `Extensions`-Sektion enthalten
(EmployeeRoleMappings), lassen sich nach dem Update nicht mehr deserialisieren** (das alte string-Payload-Format ist
inkompatibel). Templates **ohne** Extensions sind unberührt. Da Billing/Onboarding noch Preview sind: betroffene Templates
einfach **neu extrahieren** (Template aus Tenant neu erzeugen). Kein Schema-Change, keine Migration, kein API-Aufruf nötig
— nur ggf. Templates neu ziehen.

---

## 19. Navigations-Metadata + kontextsensitiver Help-Button (`5.0.0-PRE130`) — **Pflicht-Migration**

Navigationsmenü-Einträge können jetzt ein freies **JSON-Metadata-Objekt** tragen (neue Spalte
`NavigationMenu.Metadata`). Der Navigations-Builder reicht es ins Runtime-Modell durch, und `INavigator` bekommt
eine neue Property **`SelectedNavigationItem`** (der zur aktuellen Seite passende Nav-Eintrag). Darauf baut ein
neuer **`<HelpButton />`** auf, der die Hilfe zur aktuellen Seite in einem Popup zeigt.

**⚠️ Pflicht-Migration (sonst Runtime-Crash):** Das EF-Modell enthält jetzt die Spalte `NavigationMenu.Metadata`,
und der Navigations-Builder selektiert sie. Ohne Migration schlägt **jede Navigations-Query** mit
*„Invalid column name 'Metadata'"* fehl.

```
dotnet ef migrations add NavigationMenuMetadata
dotnet ef database update
```

Die Migration fügt nur eine **nullable** Spalte `Metadata` (nvarchar(max)) an der Navigations-Tabelle hinzu —
additiv, nicht-destruktiv. Bestehende Einträge haben `Metadata = NULL` (= keine Metadaten).

**Opt-in — Help-Button pro Seite (kein Zwang):**
1. Am jeweiligen Navigations-Eintrag im Nav-Admin ein JSON-Objekt mit `HelpSlug` hinterlegen, z.B.
   `{ "HelpSlug": "orders-overview" }` (Slug eines **published** Help-Topics, §…/Hilfesystem).
2. Im Host-Layout (z.B. AppBar) die Komponente platzieren:
   `@using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.HelpViews` + `<HelpButton />`.

Der Button ist **fail-silent**: kein Nav-Eintrag für die Seite / kein `HelpSlug` / kein passendes published Topic /
Help- oder Navigation-Feature nicht verdrahtet → er rendert **nichts**. Voraussetzung fürs Anzeigen sind also nur
gepflegte Metadaten + vorhandene Hilfe; sonst bleibt alles wie bisher. Der Metadata-Key ist über den Parameter
`MetadataKey` überschreibbar; `MetadataValues` (case-insensitives Dictionary) steht für eigene Zwecke bereit.

**Ebenfalls in `PRE130` (automatisch, keine Migration/Config):**
- **Maximierbare Detail-/Editor-Dialoge:** User/Tenant-Detail, RoleMapping und die CodeEditor-Dialoge
  (HelpTopic, Tenant-/Global-Setting, Tenant-Template, HealthScript, DiagnosticsQuery, DashboardWidget) haben einen
  Maximieren/Wiederherstellen-Knopf (Vollbild). Rein UI, kein Eingriff nötig.
- **Hilfe im Tenant-Kontext:** Help-Navigation, `module:`-Links und eingebettete `resource:`-Medien bleiben jetzt am
  aktuellen Tenant (`/{tenant}/help/...`); grosse Bilder/Videos skalieren auf Container-Breite.
- **Config-Export:** ein leeres `catch` in den SecurityContext-Konstruktoren protokolliert jetzt (statt Konfig-Fehler
  still zu schlucken); der polymorphe Config-Export crasht nicht mehr, wenn **keine** Config-Extension registriert ist.
  Die Billing-Sektion im System-Config-Export ist jetzt per **WebPart-Flag** aktivierbar (statt manuellem Startup-Aufruf,
  s. §17): WebPart `…EntityFramework.Billing.WebPartInit`, Option `BillingConfigExportPartOptions.ActivateBillingConfigExport = true`.

---

## 20. System-Log: „Eintrag verfolgen" + Index auf `SystemLog` — **Migration empfohlen**

Die View `/Util/SystemLog` hat pro Zeile einen neuen Augen-Button **„Trace entry"**. Er öffnet einen Dialog, der
die Einträge **vor und nach** der gewählten Nachricht zeigt (je 20 als Default, frei einstellbar bis 500 pro
Seite), damit der Ablauf um einen Fehler herum nachvollziehbar wird. Die Filter der Hauptliste gelten im Dialog
bewusst **nicht** — sonst blendet man genau die Nachbar-Einträge aus, die man sehen will. Rein additiv: kein
Interface-Break auf Konsumentenseite, keine Config, keine neue Permission (es gilt weiterhin `SystemLog.View`).

**Index (empfohlen, kein Zwang):** Das EF-Modell deklariert auf `SystemEvent` jetzt

```
[Index(nameof(EventTime), nameof(SystemEventId), IsUnique = false, Name = "IX_SystemLogEventTime")]
```

`EventTime` ist nicht eindeutig (der Log-Provider schreibt gepuffert in Batches), deshalb ist `SystemEventId` als
zweite Schlüsselspalte im Index — nur so ist der Tie-Break seekbar statt ein Sort. Der Index bedient beide
Zugriffe: die gepagte Liste (`ORDER BY EventTime DESC`) und das Kontext-Fenster (Seek auf den Anker + TOP n in
beide Richtungen). Ohne Index funktioniert alles, sortiert aber über die ganze Tabelle — bei grossem `SystemLog`
spürbar.

**⚠️ Nicht per `dotnet ef migrations add` erzeugen lassen!** Der `SecurityContextModelSnapshot` im Repo hinkt dem
Modell deutlich hinterher (OAuth-Services, GlobalRoles, ServerCookies, `Navigation.Metadata`/`IsPublic`,
`WebPlugins.Transient` …). Eine auto-generierte Migration würde diesen ganzen Drift mitschleppen. Zieht den Index
wie gewohnt manuell nach:

```sql
CREATE NONCLUSTERED INDEX IX_SystemLogEventTime
    ON dbo.SystemLog (EventTime, SystemEventId);
```

PostgreSQL:

```sql
CREATE INDEX "IX_SystemLogEventTime" ON "SystemLog" ("EventTime", "SystemEventId");
```

Bei grosser Tabelle unter Last lohnt sich SQL Server Enterprise `WITH (ONLINE = ON)`. Nachträglich hinzugefügt
ist der Index **rein additiv** — keine Daten-, keine Verhaltensänderung.

---

## 21. Zustimmungen im Onboarding (AGB/Datenschutz/Newsletter) — **Pflicht-Migration (1 Tabelle)**

Bisher gab es in der Firmendaten-Erfassung genau **einen** Schalter („Ich akzeptiere die Nutzungsbedingungen"),
der als Pflichtfeld wirkte, aber **nirgends gespeichert** wurde — es gab also keinen Nachweis, wer wann wozu
zugestimmt hat. Und im Beitritts-Flow (`/Account/Onboarding/JoinRegister`, jemand folgt einer Einladung und legt
nur ein Konto an) wurde **gar nie** zugestimmt.

Neu sind die Zustimmungspunkte **konfigurierbar** (mehrere Schalter, AGB und Datenschutz getrennt, Newsletter
optional) und der Nachweis wird **abgelegt**.

### 21.1 Neue Tabelle `ConsentRecord`

Die beiden Kontext-Interfaces (`ISecurityContextWithOnboarding`, `IHierarchySecurityContextWithOnboarding`)
erweitern jetzt zusätzlich `IOnboardingConsentContext`. **Euer Kontext braucht deshalb ein neues DbSet:**

```csharp
public DbSet<ConsentRecord> ConsentRecords { get; set; }
```

Die Entität hat bewusst **keine Fremdschlüssel** (gleiches Muster wie `PendingOnboarding`): die Zustimmung fällt
beim anonymen Start, lange bevor es einen Mandanten gibt, und sie soll den Mandanten und das Konto überleben —
ein Nachweis, der beim Löschen des Mandanten mitverschwindet, ist keiner.

**⚠️ Nicht per `dotnet ef migrations add` erzeugen lassen** (Snapshot-Drift, siehe §20). Manuell:

```sql
CREATE TABLE dbo.ConsentRecord (
    ConsentRecordId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ConsentRecord PRIMARY KEY,
    ConsentKey      nvarchar(200)  NOT NULL,
    Version         nvarchar(100)  NULL,
    Accepted        bit            NOT NULL,
    AcceptedUtc     datetime2      NOT NULL,
    UserId          nvarchar(450)  NULL,
    Email           nvarchar(256)  NULL,
    Scope           int            NOT NULL,
    TenantId        int            NULL,
    Culture         nvarchar(35)   NULL,
    HelpSlug        nvarchar(200)  NULL,
    Origin          nvarchar(100)  NULL
);
CREATE INDEX IX_ConsentRecordUser   ON dbo.ConsentRecord (UserId);
CREATE INDEX IX_ConsentRecordTenant ON dbo.ConsentRecord (TenantId);
CREATE INDEX IX_ConsentRecordKey    ON dbo.ConsentRecord (ConsentKey);
```

PostgreSQL:

```sql
CREATE TABLE "ConsentRecord" (
    "ConsentRecordId" serial PRIMARY KEY,
    "ConsentKey"  varchar(200) NOT NULL,
    "Version"     varchar(100),
    "Accepted"    boolean      NOT NULL,
    "AcceptedUtc" timestamp    NOT NULL,
    "UserId"      varchar(450),
    "Email"       varchar(256),
    "Scope"       integer      NOT NULL,
    "TenantId"    integer,
    "Culture"     varchar(35),
    "HelpSlug"    varchar(200),
    "Origin"      varchar(100)
);
CREATE INDEX "IX_ConsentRecordUser"   ON "ConsentRecord" ("UserId");
CREATE INDEX "IX_ConsentRecordTenant" ON "ConsentRecord" ("TenantId");
CREATE INDEX "IX_ConsentRecordKey"    ON "ConsentRecord" ("ConsentKey");
```

`Scope` ist `0 = User`, `1 = Tenant`, `2 = Both`.

`Accepted` hält auch die **Ablehnung** fest, nicht nur die Zustimmung: dass jemand den Newsletter ausdrücklich
nicht wollte, ist genau die Auskunft, die man später braucht — sie unterscheidet sich von „wurde nie gefragt".

### 21.2 Konfiguration (GlobalSettings `Consent`)

Ohne Konfiguration ändert sich **nichts**: es bleibt beim einen eingebauten Schalter, und es wird weiterhin
nichts abgelegt. Sobald Punkte konfiguriert sind, ersetzen sie ihn.

```json
{
  "Points": [
    {
      "Key": "tos",
      "Label": "{\"de\":\"Ich akzeptiere die {0}.\",\"fr\":\"J'accepte les {0}.\"}",
      "LinkText": "{\"de\":\"Nutzungsbedingungen\",\"fr\":\"conditions d'utilisation\"}",
      "HelpSlug": "documents-agb",
      "Version": "2026-08",
      "Scope": "Both",
      "Required": true
    },
    {
      "Key": "privacy",
      "Label": "{\"de\":\"Ich habe die {0} gelesen.\"}",
      "LinkText": "{\"de\":\"Datenschutzerklärung\"}",
      "HelpSlug": "documents-datenschutz",
      "Version": "2026-08",
      "Scope": "User",
      "Required": true
    },
    {
      "Key": "newsletter",
      "Label": "{\"de\":\"Ich möchte den Newsletter erhalten.\"}",
      "Scope": "User",
      "Required": false
    }
  ]
}
```

- `Label` darf die Stelle `{0}` enthalten — dort wird der Verweis eingesetzt; fehlt sie, steht er dahinter.
  Damit lässt sich der Satzbau je Sprache anders legen.
- `Version` ist der Stand des Dokuments und wandert **in den Nachweis**. Ändern sich die AGB, ist an den alten
  Nachweisen ablesbar, welchem Wortlaut jemand zugestimmt hat. Leer ist erlaubt, aber eine vertane Gelegenheit.
- `Key` darf sich **nie mehr ändern**, sobald damit Zustimmungen erfasst wurden.

### 21.2.1 `Scope` — wen die Zustimmung betrifft

Das ist die zentrale Einstellung, und sie ist keine Formalie: eine Datenschutzerklärung betrifft die **natürliche
Person** hinter dem Konto, während Nutzungsbedingungen ein **Vertrag** sein können, den jeder Mandant für sich
schliesst. Welches zutrifft, hängt am Geschäftsmodell — deshalb steht es in der Konfiguration.

| `Scope` | Wo der Punkt erscheint | Wiederholung | `TenantId` im Nachweis |
|---|---|---|---|
| `User` (Default) | beim Konto-Teil der Maske | **einmalig** — wer in der geltenden Fassung geantwortet hat, wird nicht wieder gefragt | leer, auch wenn bei einer Mandanten-Anlage erteilt |
| `Tenant` | beim Firmen-Teil | bei **jeder** Mandanten-Anlage; beim blossen Anlegen eines Kontos gar nicht | gesetzt |
| `Both` | beim Konto-Anlegen im Konto-Teil, sonst im Firmen-Teil (dort **einmal**, nicht zusätzlich beim Konto) | bei **jeder** Mandanten-Anlage | gesetzt |

Wichtig bei `Both`: eine früher erteilte persönliche Zustimmung unterdrückt den Punkt bei einer Mandanten-Anlage
**nicht** — sie deckt den Vertrag für *diesen* Mandanten nicht ab. Wer will, dass die Nutzungsbedingungen nur ein
einziges Mal quittiert werden, setzt sie auf `User`.

Ein Klick bleibt **ein** Nachweis: bei `Both` entsteht eine Zeile mit UserId *und* TenantId, nicht zwei.

**Neue Fassung (`Version` geändert):** der Punkt taucht bei der nächsten Gelegenheit wieder auf und wird neu
quittiert; der alte Nachweis bleibt unangetastet stehen. Bestandsnutzer, die gerade nichts anlegen, werden
**nicht** zur Bestätigung gedrängt — ein Zwangs-Dialog beim Login wäre eine eigene Ausbaustufe.

**Unterdrückt wird nach „beantwortet", nicht nach „zugestimmt":** wer den Newsletter einmal abgelehnt hat, wird
nicht bei jeder Gelegenheit erneut gefragt. Bei Pflicht-Punkten macht das keinen Unterschied — ohne Zustimmung
kommt niemand durch, es kann also gar kein abgelehnter Nachweis entstanden sein. (Ein späteres „ich will den
Newsletter doch" braucht folglich eine Profilseite; die gibt es noch nicht.)

**Beim Beitritt zu einem bestehenden Mandanten wird nichts gefragt.** Wer eine Einladung mit bestehendem Konto
annimmt, erhält Zutritt zu fremden Daten und schliesst keinen eigenen Vertrag. `JoinRegister` fragt nur deshalb,
weil dort ein **neues Konto** entsteht.

### 21.3 Die Dokumente liegen als Hilfe-Themen

`HelpSlug` zeigt auf ein Thema des Hilfesystems (§ `HelpSystem-Setup.md`). Das ist bewusst so: Hilfe-Themen sind
ohnehin pro Sprache gepflegt, in Markdown verfasst und **ohne Anmeldung** lesbar — Voraussetzung dafür, dass sie
beim anonymen Start überhaupt aufgehen. Der Verweis öffnet in einem **neuen Tab**, damit das halb ausgefüllte
Formular nicht verloren geht.

Damit AGB und Datenschutz nicht mitten in der Produkthilfe stehen, hat `HelpTopic` neu das Flag **`ShowInMenu`**
(siehe §21.4): legt einen Container „Dokumente" mit `ShowInMenu = false` an und hängt die Dokumente darunter.

### 21.4 `HelpTopic.ShowInMenu` — **Migration (1 Spalte)**

```sql
ALTER TABLE dbo.HelpTopic ADD ShowInMenu bit NOT NULL CONSTRAINT DF_HelpTopic_ShowInMenu DEFAULT 1;
```

PostgreSQL:

```sql
ALTER TABLE "HelpTopic" ADD COLUMN "ShowInMenu" boolean NOT NULL DEFAULT true;
```

Default `true` — der Bestand verhält sich damit unverändert. Das Flag steuert **nur die Auflistung**, nicht die
Erreichbarkeit: ein Thema mit `ShowInMenu = false` ist weiterhin unter `/help/{slug}` abrufbar, taucht aber
weder im Navigationsbaum des Viewers noch im Teilbaum des Kontext-Popups auf — **zusammen mit allem, was unter
ihm hängt**. Wer ein Thema wirklich vom Netz nehmen will, nimmt `IsPublished` zurück. Im Admin-Baum sind solche
Themen mit dem Chip *not in menu* markiert.

### 21.5 Was sich im Code ändert

- Beide Onboarding-Handler haben `IConsentProvider` als **neuen Ctor-Parameter** — über
  `AddMudBlazor*OnboardingViews` automatisch, bei manueller Registrierung nicht.
- `BillingProfileViewModel.AcceptTos` hat seine Pflicht-**Datenannotation verloren**: sind Punkte konfiguriert,
  wird dieser Schalter gar nicht gezeigt, und die Annotation würde das Formular dann gegen etwas sperren, das
  niemand sehen kann. Geprüft wird jetzt beim Abschicken, wo bekannt ist, welcher Fall vorliegt. **Wer das
  Ansichtsmodell selbst verwendet, ohne über `BillingProfileForm` zu gehen, muss die Prüfung selbst aufrufen.**
- Neu am Ansichtsmodell: `Consents` (Schalterstellungen) und `ConsentAnswers` (der Nachweis). Beide reisen im
  geparkten Payload mit — der Nachweis hält den Zeitpunkt der **Zustimmung** fest, nicht den seiner Ablage; beim
  verzögerten Onboarding liegt die Mailbestätigung dazwischen.
- `BillingProfileForm` bekommt die anzuzeigenden Punkte neu als Parameter `ConsentPoints`; die Seite lädt sie
  (`IConsentProvider.DescribeAsync`), weil erst sie den Anlass kennt. Wer das Formular selbst einbindet, muss den
  Parameter setzen — sonst erscheint dort nur der eingebaute Rückfall-Schalter.

### 21.6 Die Nachweise ansehen — und ändern

Zwei Oberflächen, mit bewusst verschiedenem Zuschnitt:

**Verwaltung: `/Onboarding/BillingProfile`, Reiter *Zustimmungen*** — gegated durch die neue Berechtigung
**`Onboarding.Admin.Consents.View`**. Zeigt, was für den Mandanten erklärt wurde **und** was seine Mitglieder
persönlich erklärt haben; Nachweise von Personen ausserhalb des Mandanten sind nie dabei. Im hierarchischen
Betrieb bewusst nur die *direkten* Mitglieder: ein übergeordneter Verantwortlicher soll nicht beiläufig die
persönlichen Erklärungen aller nachgeordneten Personen einsehen.

Es gibt **kein Schreib-Gegenstück** — weder eine Berechtigung noch eine Handler-Methode. Ein Nachweis, den man
bearbeiten kann, ist keiner.

**Konto: `/Account/Onboarding/MyConsents`** — was der angemeldete Benutzer persönlich erklärt hat, mit Datum
und Fassung. Nur die Punkte mit `Scope = User`: was für einen Mandanten erklärt wurde, gehört in dessen
Verwaltung, auch wenn dieselbe Person geklickt hat.

- **Freiwillige Punkte sind umstellbar** — das schliesst die Lücke, dass ein einmal abgelehnter Newsletter
  nie wieder gefragt wurde und es keinen Weg zurück gab.
- **Pflicht-Punkte stehen nur zum Nachlesen.** Ihr Widerruf wäre kein Schalter, sondern eine Kündigung — wer
  die Nutzungsbedingungen nicht mehr trägt, kann den Dienst nicht weiter nutzen, und das lässt sich nicht
  sinnvoll als Häkchen abbilden.
- Eine Änderung schreibt einen **neuen** Nachweis; der alte bleibt stehen. Die Geschichte ist der Zweck der
  Ablage — einen erteilten Nachweis nachträglich umzuschreiben hiesse, ihn zu fälschen.
- Hat sich die Fassung seit der Antwort geändert, steht das dabei. Der alte Nachweis bleibt gültig, gefragt
  wird bei nächster Gelegenheit erneut.

Die Seite verlangt keine eigene Berechtigung (nur Anmeldung) und braucht keinen Navigationseintrag, wenn nichts
konfiguriert ist — sie zeigt dann schlicht, dass es nichts anzuzeigen gibt.

### 21.7 Wo welche Zustimmung erscheint

| Seite | Was entsteht | `User`-Punkte | `Tenant`/`Both` |
|---|---|---|---|
| `/Account/Onboarding/Start` (anonym) | Konto **und** Mandant | im Konto-Abschnitt (Kennwort) | im Firmen-Abschnitt |
| `/Account/Onboarding/CreateTenant` (angemeldet) | Mandant | nur was noch offen ist, im selben Feld | im selben Feld |
| `/Account/Onboarding/JoinRegister` | nur Konto | ja | `Tenant` gar nicht, `Both` als persönliche Zustimmung |
| Einladung annehmen (*Meine Mandanten*) | nichts | — | — |

---

## 22. Selbstregistrierung: `/Account/Register` + Standard-Mandant (opt-in, kein Schema-Change)

Die Anmeldeseite verlinkt seit jeher auf `Account/Register` — **diese Seite gab es nicht**, der Verweis lief ins
Leere. Sie existiert jetzt, ist aber standardmässig **abgeschaltet**.

### 22.1 Warum abgeschaltet

Ein Konto ohne Mandanten ist eine Sackgasse: der Benutzer registriert sich, bestätigt die Mail und landet in
einer leeren Mandanten-Übersicht. `RegisterAccountAsync` legt ausschliesslich den Identity-Benutzer an; die
Zuordnung geschah bisher nur über eine wartende **Employee-Einladung** (E-Mail-Abgleich in
`AcceptInvitationAsync`). Wer ohne Einladung kam, bekam nichts.

Deshalb neu in `TenantSetupOptions`:

```json
{
  "AllowSelfRegistration": true,
  "DefaultUserTenant": "PUBLIC",
  "DefaultUserTenantRole": "Gast"
}
```

- **`AllowSelfRegistration`** (Default `false`) — ohne dies zeigt `/Account/Register` nur den Hinweis, dass hier
  keine Konten angelegt werden können, **und der Verweis auf der Anmeldeseite verschwindet**. Bewusst opt-in:
  ein offenes Registrierungsformular ist eine Entscheidung des Betriebs und soll nicht mit einem Paket-Update
  hereinkommen. Der Einladungs-Weg (`/Account/Onboarding/JoinRegister`) und das Direkt-Onboarding sind davon
  **nicht** betroffen.

  Der Verweis hängt an **zwei** Bedingungen, die verschiedene Fragen beantworten und beide zutreffen müssen:
  `LoginOptions.RegistrationPage.AllowRegister` (gibt es überhaupt eine Registrierungsseite — das kann auch
  eine hosteigene sein) **und** `AllowSelfRegistration` (nimmt sie gerade Vorgänge an). Gelesen wird Letzteres
  über die neue, paket-neutrale Abstraktion **`ISelfRegistrationPolicy`** (`ITVComponents.WebCoreToolkit`,
  Ordner `Security`, neben `IAccountConfirmationMailer`): die Anmeldeseite liegt in `IdentityPages`, die
  Registrierungsseite in `AdminViews`, und keines der beiden Pakete darf das andere kennen. Die Anmeldeseite
  löst die Richtlinie **optional** auf — ein Host ohne Onboarding-Paket verhält sich unverändert.

  **Anzeige und Prüfung benutzen damit dasselbe Prädikat.** Zwei getrennte Einstellungen wären genau die
  Bauart, aus der ein Verweis entsteht, der beim Anklicken abgewiesen wird — oder eine offene Seite, zu der
  kein Weg führt.
- **`DefaultUserTenant`** — `TenantName` (ersatzweise `DisplayName`) des Mandanten, dem der neue Benutzer
  zugewiesen wird. Leer = er bekommt keinen, also wieder die Sackgasse (wird protokolliert).
- **`DefaultUserTenantRole`** — die Rolle, die er dort erhält. Leer = Mitglied ohne Rolle, was praktisch heisst:
  er sieht nichts (wird protokolliert).

### 22.2 Wann die Zuweisung fällt

`IOnboardingHandler.AssignDefaultTenantAsync` läuft auf der **Mandanten-Übersicht**, direkt neben der
Fertigstellung eines geparkten Onboardings — also auf der ersten angemeldeten Landung **nach** der
Mailbestätigung. Einen unbestätigten Benutzer einem Mandanten zuzuschlagen hiesse, jemandem Zutritt zu geben,
von dem noch nicht feststeht, dass ihm die Mailadresse überhaupt gehört.

Zugewiesen wird nur, wenn **beides** zutrifft:

1. der Benutzer gehört noch **keinem** Mandanten an, und
2. es wartet **keine** Employee-Einladung auf seine Adresse — eine Einladung hat Vorrang und führt ihn dorthin,
   wo er hingehört; ihn zusätzlich in den Standard-Mandanten zu setzen wäre ungewollter Zutritt.

Die Methode ist idempotent (jeder weitere Aufruf liefert `false`) und liest Mandant und Rolle mit
`IgnoreQueryFilters` — der Benutzer hat auf diesen Mandanten ja gerade noch keinen Zugriff, mit aktiven
Mandanten-Filtern fände die Abfrage nichts.

### 22.3 Register- und Join-Seite teilen sich eine Komponente

`RegisterAccountForm.razor` trägt Formular, Zustimmungen, die Same-Browser-Bindung (Nonce + Cookie), den
Mailversand und das Warten auf die Bestätigung. Darüber liegen zwei dünne Seiten, die sich **nur im
erklärenden Text** unterscheiden:

| Seite | Text | `AllowSelfRegistration` nötig |
|---|---|---|
| `/Account/Register` | „Konto anlegen" | **ja** |
| `/Account/Onboarding/JoinRegister` | „…weil Sie eine Einladung erhalten haben" | nein (unverändert) |

`?email=` wird auf beiden vorbelegt; `/Account/Register` nimmt zusätzlich `?returnUrl=` entgegen (die
Anmeldeseite reicht ihr eigenes Ziel durch). **Der Wert wird auf eigene Pfade eingeschränkt** — absolute
Adressen, protokoll-relative `//host` und Backslash-Varianten fallen protokolliert auf die Mandanten-Übersicht
zurück. Ungeprüft wäre das eine offene Weiterleitung, und zwar an zwei Stellen: im Bestätigungslink der Mail und
beim Neuladen nach der Bestätigung.

---

## 23. Zusatzangaben-Module in der Firmendaten-Erfassung (opt-in, kein Schema-Change)

Die Firmendaten-Erfassung lässt sich um eigene Angaben erweitern — pro aktiviertem Modul ein Reiter unter den
Adressen, sowohl beim Onboarding als auch später im Firmenprofil.

### 23.1 Ein Modul schreiben

Der Vertrag `ICustomCompanyInformationHandler` liegt **Blazor-frei** in
`EntityFramework.Onboarding/Shared/Extensibility` — ein Modul lässt sich schreiben, ohne die
Oberflächen-Bibliothek zu referenzieren. Es ist ein Plugin (`IPlugin`) und liefert:

- `Key` — der stabile Schlüssel, unter dem seine Angaben abgelegt werden. **Darf sich nie mehr ändern.**
- `Title` / `Icon` — Beschriftung des Reiters; `Title` darf Kultur-JSON sein.
- `GetFields(ctx)` — die Felder der generischen Maske (Text, Zahl, Ja/Nein, Datum, Auswahl …). Weil der Kontext
  übergeben wird, darf dieselbe Angabe im einen Fall Pflicht und im anderen freiwillig sein.
- `AppliesTo(ctx)` — ob das Modul in diesem Fall überhaupt zuständig ist.
- `ValidateAsync` / `PersistAsync` / `LoadAsync` — prüfen, ablegen, wieder laden. **Das Toolkit legt von diesen
  Angaben selbst nichts ab**: sie sind nicht sicherheitsrelevant und gehören nicht in die Security-Datenbank.
- `EditPermission` — siehe §23.3.
- `ViewKey` — leer = generische Maske. Sonst der Schlüssel einer eigenen Razor-Komponente, die der Host über
  `services.ConfigureCustomCompanyInfoViews(c => c.RegisterView<MeineMaske>("mein.schluessel"))` anmeldet und
  die `ICustomCompanyInfoView` erfüllt. Bewusst ein Schlüssel und kein Typ — sonst müsste der Modul-Autor doch
  wieder die Oberflächen-Bibliothek kennen.

Der Kontext (`CustomInfoContext`) nennt die Mandanten-Strategie **nirgends**: er trägt `Mode` (Create/Edit),
`Origin` (SelfService/Invitation), `ProfileType`, `TenantId` und `ParentTenantId`. Letzteres ist im flachen
Betrieb schlicht immer `null` — ein Modul, das nur die ersten drei auswertet, läuft in beiden Welten unverändert.

### 23.2 Aktivieren (GlobalSettings `CustomCompanyInfo`)

```json
{ "Handlers": [ "MeinNetzwerktypModul", "MeinBranchenModul" ] }
```

Eine Namensliste statt einer Typsuche: der Plugin-Bestand hat keinen Typ-Index, und die Reihenfolge gibt zugleich
die Reihenfolge der Reiter vor. **Die genannten Plugins müssen global sein (kein Tenant)** — während der Anlage
gibt es den Mandanten, zu dem die Angaben gehören, noch gar nicht.

Geladen wird über den **frischen** Plugin-Weg (`IFreshInjectablePlugin`), nicht den geteilten: ein Modul hält
typischerweise einen eigenen DbContext, und ein pro Scope geteiltes solches Objekt ist unter Blazor genau die
Bauart, aus der *„a second operation was started on this context"* entsteht. Der Provider hält zudem nie ein
Modul über die Dauer eines Formulars — jede Operation öffnet und schliesst es.

Ohne konfigurierte Module ist das alles **reiner Leerlauf**; der Plugin-Ladeweg wird erst aufgelöst, wenn wirklich
Namen in den Einstellungen stehen. Ein Host ohne Module braucht also kein `UseInjectablePlugins`.

### 23.3 Nachtragen im Firmenprofil

Die Reiter erscheinen jetzt auch in `/Onboarding/BillingProfile` (Tab 1, unter den Adressen), vorbelegt mit dem,
was `LoadAsync` liefert. Gespeichert wird **nach** dem Profil: die Angaben liegen in fremden Ablagen, mit denen es
keine gemeinsame Transaktion gibt. Scheitert ein Modul, bleibt das gespeicherte Profil bestehen und der Benutzer
bekommt einen Hinweis; welches Modul es war, steht im Protokoll.

**`EditPermission`** greift genau hier: nennt ein Modul eine Berechtigung, bekommt nur ein Benutzer mit dieser
Berechtigung den Reiter zu sehen — und geprüft wird **an derselben Stelle noch einmal beim Schreiben**. Eine
gefilterte Maske allein hielte niemanden davon ab, den Datensatz eines fremden Moduls einfach mitzuschicken. Leer
= es gilt die Berechtigung des Firmenprofils selbst (`Onboarding.Admin.BillingProfile.Write`).

Während der **Anlage** gilt `EditPermission` nicht: dort gibt es weder den Mandanten noch Rechte darauf.

### 23.4 Eine eigene Maske statt der generischen (`ViewKey`)

Reicht die Feld-Deklaration nicht — abhängige Felder, eine Tabelle, eine Karte — bringt das Modul eine eigene
Razor-Komponente mit. Es nennt dafür nur einen **Schlüssel**; welche Komponente dahinter steht, entscheidet der
Host. Ein `Type` im Modul wäre entweder eine falsche Abhängigkeit (Blazor im Vertrag) oder ein Typname als
Zeichenkette — und Letzteres machte Konfigurationspflege gleichbedeutend mit Code-Ausführung.

**1. Modul:** `GetFields` bleibt leer, `ViewKey` nennt den Schlüssel.

```csharp
public string ViewKey => "sample.sitesurvey";

public IReadOnlyList<CustomInfoField> GetFields(CustomInfoContext ctx)
    => Array.Empty<CustomInfoField>();

// values ist bei eigener Maske IMMER leer — die flache Sicht gibt es nur für die generische Maske.
// Wer eine eigene mitbringt, bestimmt die Form seines Datensatzes selbst und liest payload.
public Task<CustomInfoValidation> ValidateAsync(IReadOnlyDictionary<string, string> values,
    JsonNode payload, CustomInfoContext ctx, CancellationToken ct)
{
    int? sites = (payload as JsonObject)?["Sites"]?.GetValue<int?>();
    return Task.FromResult(sites is null or < 1
        ? CustomInfoValidation.Failed("{\"de\":\"Mindestens ein Standort ist noetig.\"}", "Sites")
        : CustomInfoValidation.Ok());
}
```

**2. Maske:** erfüllt `ICustomCompanyInfoView`, liest ihren Zustand über den Kaskaden-Wert — und bringt
**keinen Absende-Knopf** mit. Der Rahmen gehört der Erfassung: Reiter, Prüfung über alle Reiter hinweg und das
Anspringen des Reiters, an dem etwas fehlt, sind für jede Maske gleich. Zwei Knöpfe, von denen nur einer den
Vorgang abschliesst, wären eine Falle.

```razor
@implements ICustomCompanyInfoView

<MudNumericField T="int?" @bind-Value="sites" Label="Standorte"
                 Error="@(missing == nameof(sites))" ErrorText="Mindestens ein Standort ist noetig." />

@code {
    [CascadingParameter] public CustomCompanyInfoViewContext Ctx { get; set; } = default!;

    private int? sites;
    private string? missing;

    protected override void OnInitialized()
    {
        // Vorbelegung aus dem, was am Mandanten liegt. Beim Anlegen ist Existing null.
        if (Ctx.Existing is JsonObject obj) { sites = obj["Sites"]?.GetValue<int?>(); }
    }

    public Task<CustomInfoViewResult> ResolveValuesAsync()
    {
        missing = null;
        if (sites is null or < 1)
        {
            missing = nameof(sites);
            StateHasChanged();
            // Ohne Meldung: die Stelle ist bereits markiert, eine Einblendung wäre nur Lärm.
            return Task.FromResult(CustomInfoViewResult.Incomplete());
        }

        return Task.FromResult(CustomInfoViewResult.Complete(
            new JsonObject { ["Sites"] = JsonValue.Create(sites.Value) }));
    }
}
```

**3. Host:** verbindet Schlüssel und Komponente beim Start.

```csharp
services.ConfigureCustomCompanyInfoViews(c => c.RegisterView<SiteSurveyView>("sample.sitesurvey"));
```

`RegisterView<T>` verlangt `IComponent` **und** `ICustomCompanyInfoView` schon beim Übersetzen — eine Maske,
die den Vertrag verletzt, kommt gar nicht durch den Compiler und nicht erst dann, wenn ein Benutzer den Reiter
öffnet. Ein Schlüssel, zu dem nichts registriert ist, fällt auf die generische Maske zurück, aber mit einer
Log-Zeile, nicht still.

**Lauffähige Vorlage:** `ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test/Samples/` enthält Modul
und Maske vollständig — bewusst in einem Testprojekt und nicht im ausgelieferten Paket, wo sie Code wären, den
niemand benutzt, der aber bei jedem Kunden mitginge. Dort wird der Weg auch tatsächlich übersetzt und geprüft,
statt nur beschrieben.

### 23.5 Zwei Verhaltensänderungen im geteilten Feld-Renderer

Der Renderer aus den Workflow-Aufgabenmasken ist nach `Blazor.MudBlazor/SharedComponents/DeclaredFieldsForm.razor`
gewandert; `UserTaskFieldsForm` ist jetzt ein Adapter mit unveränderter API. Dabei zwei Korrekturen, die auch die
Workflow-Masken betreffen:

1. Ein **Ja/Nein-Pflichtfeld** startet auf `false`. Vorher galt ein unberührter Schalter als „nicht ausgefüllt" —
   man kam nur durch, indem man ihn ein- und wieder ausschaltete.
2. Die **Vorbelegung** lief nie, wenn der Aufrufer keinen `ResetKey` setzte. Im Bestand betraf das niemanden.

---

## 24. Anonym ladbare Plugins: `WebPlugin.AllowAnonymous` — **Pflicht: Spalte manuell nachziehen**

Der Berechtigungs-Torwächter im Plugin-Ladeweg stellt zugleich sicher, dass überhaupt jemand angemeldet
ist. Das ist gewollt und bleibt so. Für Abläufe, die es **vor** der Anmeldung gibt — allen voran das
Onboarding mit seinen Zusatzangaben-Modulen (§23) — braucht es aber Plugins, die auch anonym geladen
werden dürfen. Dafür gibt es neu eine ausdrückliche Kennzeichnung an der Zeile statt einer allgemeinen
Lockerung der Prüfung.

### 24.1 Spalte anlegen

Additive, nicht-nullable Spalte mit Default `0`. **Nicht** über `dotnet ef migrations add` — der Snapshot
driftet und würde fremde Änderungen mitschleppen (gleiche Begründung wie in §20):

```sql
ALTER TABLE [WebPlugins] ADD [AllowAnonymous] bit NOT NULL CONSTRAINT [DF_WebPlugins_AllowAnonymous] DEFAULT 0;
```

PostgreSQL:

```sql
ALTER TABLE "WebPlugins" ADD COLUMN "AllowAnonymous" boolean NOT NULL DEFAULT false;
```

Ohne die Spalte schlägt jede Plugin-Query mit *„Invalid column name 'AllowAnonymous'"* fehl.

### 24.2 Was zu setzen ist

Die Kennzeichnung greift **nur**, wenn niemand angemeldet ist. Ist jemand angemeldet, entscheidet wie
bisher allein die Berechtigung — ein anonym erlaubtes Plugin ist für angemeldete Benutzer also nicht
grosszügiger als für alle anderen.

Sie gilt ausserdem **nur für globale Plugins** (`TenantId IS NULL`). Ein Mandanten-Plugin ist ohne
angemeldeten Benutzer gar nicht sichtbar — es gibt dann keine Mandanten-Zugehörigkeit, über die es
ausgewählt würde. Die Regel steht in der Entität selbst: der Getter liefert für eine Mandanten-Zeile
immer `false`, auch wenn die Spalte gesetzt wurde. Die Maske bietet den Schalter entsprechend nur bei
globalen Plugins an, und der Admin-Handler setzt ihn beim Speichern auf `false`, wenn ein Mandant die
Zeile besitzt.

Setzen im Plugin-Editor (*Verwaltung → Plug-Ins*, Spalte **Anonymous**, Schalter **Allow anonymous** im
Dialog) oder direkt:

```sql
UPDATE [WebPlugins] SET [AllowAnonymous] = 1
WHERE [TenantId] IS NULL AND [UniqueName] = 'TenantNetworkInfo';
```

Für §23 gilt: **jedes Zusatzangaben-Modul, das im anonymen Onboarding greifen soll, braucht das Flag.**
Ohne es lädt das Modul erst nach der Anmeldung, und der Reiter fehlt im anonymen Ablauf — im Log
erkennbar an *„The plugin '…' configured as a custom-company-info module could not be loaded"*.

### 24.3 Für eigenen Code

`VerifyUserPermissions` hat eine neue Überladung mit zusätzlichem `out bool isUserAuthenticated`. Sie
beantwortet die Frage, die ein negatives Ergebnis bisher offen liess: *fehlt die Berechtigung, oder ist
schlicht niemand angemeldet?* Die bestehenden Überladungen sind unverändert — wer sie benutzt, merkt
nichts.

---

## 25. Dashboard in Blazor: Standard-Sammlung + eigene Anordnung — **Pflicht: 4 Spalten manuell nachziehen**

Bisher gab es zu den Dashboard-Widgets nur den Editor und den `WidgetRenderer` für eine einzelne Kachel;
die Fläche selbst existierte nur in der Telerik-Welt (`ViewComponents/Dashboard.cs` +
`lib/js/Tools/DashboardWidgets.js`). Neu gibt es sie als Blazor-Komponente, die die Daten **ohne
HTTP-Umweg** über `IDiagnosticsQueryService` holt.

### 25.1 Spalten anlegen

Alle vier additiv. **Nicht** über `dotnet ef migrations add` (Snapshot-Drift, gleiche Begründung wie §20/§24):

```sql
ALTER TABLE [Widgets] ADD [InitiallyActive] bit NOT NULL CONSTRAINT [DF_Widgets_InitiallyActive] DEFAULT 0;
ALTER TABLE [Widgets] ADD [SortOrder] int NOT NULL CONSTRAINT [DF_Widgets_SortOrder] DEFAULT 0;
ALTER TABLE [UserWidgets] ADD [ColSpan] int NOT NULL CONSTRAINT [DF_UserWidgets_ColSpan] DEFAULT 0;
ALTER TABLE [UserWidgets] ADD [ParamValues] nvarchar(max) NULL;
```

PostgreSQL:

```sql
ALTER TABLE "Widgets" ADD COLUMN "InitiallyActive" boolean NOT NULL DEFAULT false;
ALTER TABLE "Widgets" ADD COLUMN "SortOrder" integer NOT NULL DEFAULT 0;
ALTER TABLE "UserWidgets" ADD COLUMN "ColSpan" integer NOT NULL DEFAULT 0;
ALTER TABLE "UserWidgets" ADD COLUMN "ParamValues" text NULL;
```

`ColSpan = 0` heisst „nicht gesetzt" und wird als **eine** Spalte gelesen — bestehende Zeilen bleiben also
unverändert gültig. Ohne die Spalten schlägt jede Widget-Query mit *„Invalid column name 'InitiallyActive'"*
fehl.

### 25.2 Die Standard-Sammlung festlegen

Im Editor (*Verwaltung → Dashboard widgets*) gibt es neu den Schalter **Initially active** und das Feld
**Sort order**. Beides zusammen ist die Standard-Sammlung:

- Wer **noch keine eigenen** Widgets hat, sieht genau diese — **ohne dass dafür etwas gespeichert wird**.
- Sobald er den Stift drückt, wird die Sammlung **für ihn kopiert**. Ab dann hat er eigene Widgets, und
  späteres Ändern der Vorgabe geht ihn nichts mehr an.

Die Sammlung ist trotzdem mandantenabhängig: die Widget-Liste ist global auf Widgets gefiltert, deren
DiagnosticsQuery dem aktuellen Mandanten zugeordnet ist, und zusätzlich wird je Widget die Berechtigung
seiner Query geprüft. Ein Widget, das der Benutzer nicht sehen darf, kommt in der Kopie nicht vor.

**Widgets mit Pflichtparametern nicht als `InitiallyActive` markieren.** Für eine Kopie fragt niemand die
Parameter ab — die Kachel läuft dann mit den Platzhaltern ihres `CustomQueryString`, die zu leeren
Argumenten werden.

### 25.3 Die Seite einbinden

Fertig dabei ist `/Dashboard` (in den AdminViews). Eine eigene Seite ist eine Zeile:

```razor
@using ITVComponents.WebCoreToolkit.Blazor.SharedComponents.Widgets

<DashboardHost Title="Dashboard" Columns="3" OnWidgetAction="OnWidgetAction" />
```

`OnWidgetAction` bekommt, was ein Template über `data-widget-action` / `data-widget-arg` auslöst — was
eine Aktion bedeutet, entscheidet die Anwendung. Das JS für die Klick-Weiterleitung registriert der
WebPart der AdminViews bereits (`AddToolkitClientScript(".../widget-actions.js")`); wer die AdminViews
nicht referenziert, muss es selbst registrieren.

### 25.4 Template-Syntax — **das ist der eine echte Bruch**

Die Blazor-Kachel rendert mit **Scriban**, nicht mit `ITVenture.Text.processMessage`. Die Klammerung ist
dieselbe (`{{ … }}`), einfache Platzhalter laufen also unverändert. **Nicht** übernommen werden:

| bisher | Bedeutung | in Scriban |
|---|---|---|
| `{{ ->Key }}` | Übersetzung nachschlagen | ersetzt durch `Translate(…)`, s. §25.4.1 |
| `{{ $expr }}`, `{{ !$expr }}` | JavaScript-Ausdruck | **nicht unterstützt** |

Dafür kann Scriban, was vorher fehlte: echte Schleifen und Bedingungen. Gerendert wird gegen:

| Ausdruck | Inhalt |
|---|---|
| `{{ Rows }}` | alle Zeilen der Query |
| `{{ Row.Spalte }}` | die erste Zeile — für die häufige Ein-Zahl-Kachel |
| `{{ Count }}` | Anzahl Zeilen |
| `{{ Params.Name }}` | die Parameter-Eingaben |
| `{{ Title }}` | der aufgelöste Titel |

Die Eigenschaftsnamen bleiben, wie sie in der Query heissen (kein snake_case). Beispiel:

```html
<div class="pa-2">
  <h3>{{ Title }}</h3>
  {{ for row in Rows }}
    <button data-widget-action="navigate" data-widget-arg="/Orders/{{ row.OrderId }}">
      {{ row.Customer }}: {{ row.Total }}
    </button>
  {{ end }}
</div>
```

Templates gelten als **vertrauenswürdig** (Sysadmin/Mandanten-Admin) und werden als rohes HTML gerendert.
Für Werte, die aus Benutzereingaben stammen, `{{ value | html.escape }}` benutzen.

#### 25.4.1 Mehrsprachigkeit im Template: `Translate(…)`

Statt `{{ ->Key }}` gibt es eine Funktion, die **dieselbe** Auswahl trifft wie der Rest des Toolkits
(Navigations-Beschriftungen, Aufgabenmasken) — `StringExtensions.Translate` bzw. `DictionaryExtensions.Translate`.
Sie nimmt zwei Formen:

```html
{{ Translate({"de":"Offene Aufträge","fr":"Commandes ouvertes","Default":"Open orders"}) }}

{{ Translate(Row.Caption) }}
```

Die erste ist das Objekt-Literal aus der Frage. Die zweite ist der häufigere Fall: eine Datenbankspalte, die
**entweder** Klartext **oder** ein Kultur-JSON-Datensatz enthält — genau wie überall sonst im Toolkit. Beides
geht durch dieselbe Funktion.

Auswahlreihenfolge: exakte Kultur → neutrale (`de-CH` → `de`) → Schlüssel `Default`. **Die Schlüssel sind
gross-/kleinschreibungsempfindlich und `Default` schreibt sich mit grossem D** — bewusst dieselben Regeln wie
sonst, damit ein Datensatz zwischen Navigations-Beschriftung und Widget wandern kann, ohne die Bedeutung zu
ändern. Zwei Zusätze:

- Findet sich beim **Objekt-Literal** überhaupt nichts, wird die **erste** Angabe genommen statt nichts. Wer
  zwei Sprachen ohne `Default` schreibt, meint den Text, nicht die Leere.
- Bei der **invarianten** Kultur (Kulturname leer) wird auf `Default` aufgelöst. Ohne das würde die
  String-Variante den Übersetzungspfad gar nicht betreten und der Leser sähe rohes JSON.

Alias-Schreibweisen: `translate` (Scriban-Konvention, klein) und `Translate` sind derselbe Aufruf. Wer eine
andere Kultur als die des Lesers braucht: `TranslateFor(wert, "fr-CH")` bzw. `translate_for`.

Die Funktion steht **auch im `TitleTemplate`** zur Verfügung — ein Kacheltitel lässt sich also genauso
übersetzen wie der Kachelinhalt.

Eigene Funktionen dazuhängen geht an einer Stelle: `WidgetTemplateFunctions.ImportFunctions`.

#### 25.4.2 `DisplayName` und `TitleTemplate` dürfen selbst ein Kultur-Datensatz sein

Es gibt zwei Wege, einen Kacheltitel mehrsprachig zu halten, und beide funktionieren jetzt:

1. eine **Lokalisierungs-Zeile** je Sprache (Reiter *Localizations* am Widget) — die gab es schon;
2. ein **Kultur-JSON direkt im Feld**, also `{"de":"Offene Aufträge","Default":"Open orders"}` in
   `DisplayName` bzw. `TitleTemplate`. Das ist die Form, die überall sonst im Toolkit gilt.

Aufgelöst wird beim **Anzeigen**, in dieser Reihenfolge: erst die Platzhalter (Scriban), dann die Sprache.
Die Reihenfolge ist Absicht — ein `TitleTemplate`, das nur aus `{{From}}` besteht, fängt mit `{` an und
hört mit `}` auf und sähe sonst aus wie ein Kultur-Datensatz. Umgekehrt darf damit jede Sprache im
Datensatz ihre eigenen Platzhalter tragen: `{"de":"Umsatz {{From}}","Default":"Revenue {{From}}"}`.

Zwei Dinge dazu:

- Der beim Einrichten aus dem `TitleTemplate` gebildete Kachelname wird **unübersetzt** gespeichert. Sonst
  wäre die Sprache des Tages, an dem die Kachel eingerichtet wurde, für immer festgeschrieben.
- Ist die Kultur des Lesers **leer** (invariante Kultur), wird jetzt auf `Default` aufgelöst statt gar
  nicht — vorher sah man in diesem Fall das rohe JSON, obwohl alles richtig hinterlegt war.

In der **Pflege-Ansicht** (`/Util/DashboardWidgets`) steht in der Spalte *Display name* weiterhin der
Rohwert. Das ist gewollt: dort wird der Datensatz bearbeitet, nicht gelesen.

### 25.5 Parameter-Masken: `InputConfig` bekommt eine neue Form

Die Parameter-Eingabe benutzt jetzt `DeclaredFieldsForm` — dieselbe Maske wie die Workflow-Aufgaben und
die Onboarding-Zusatzangaben. Das alte `InputConfig` war eine rohe Kendo-Widget-Konfiguration und ist für
Blazor nicht deutbar; **unbekannte Schlüssel werden ignoriert**, ein alter Eintrag fällt also auf ein
einfaches Eingabefeld zurück statt die Maske zu verhindern. Die neue, optionale Form:

```json
{ "label": "Von", "helpText": "Startdatum", "required": true, "multiline": false }
```

Für `Combo` kommt die Auswahlliste entweder fest mit oder aus einer FK-Tabelle:

```json
{ "choices": [ { "value": "A", "label": "Aktiv" }, { "value": "I", "label": "Inaktiv" } ] }
{ "fkTable": "Tenants" }
{ "fkTable": "Permissions", "connection": "sys" }
```

Zwei Einschränkungen: `MaskedText` wird zum normalen Textfeld (die Maskierung war eine Kendo-Eigenschaft),
und ein `Combo`, für das keine Auswahl zu ermitteln ist, fällt auf ein Textfeld zurück — mit einer Warnung
im Log, statt den Benutzer vor einem leeren Pflicht-Auswahlfeld sitzen zu lassen.

Die Eingaben werden neu **mitgespeichert** (`UserWidgets.ParamValues`), damit sie später änderbar sind.
Der `CustomQueryString` bleibt die Vorlage mit den Platzhaltern; eingesetzt wird erst beim Ausführen. Alte
Zeilen aus dem Telerik-Dashboard tragen dort einen bereits eingesetzten String und kein `ParamValues` —
die laufen unverändert weiter.

### 25.6 Wenn ihr das alte Telerik-Dashboard weiter benutzt

`/DBW` (Get/Set) reicht `ColSpan` und `ParamValues` jetzt mit durch. Das ist kein Selbstzweck: der Store
liest einen fehlenden Wert als *geleert*, ein Speichern von dort hätte sonst die in Blazor gesetzte Breite
und die Parameter-Werte verworfen. Wer eine eigene Kopie dieser Endpunkte hat, muss die beiden Felder
selbst mitschleifen.

### 25.7 Schmale Viewports

`Columns` ist die Spaltenzahl für **breite** Fenster. Die tatsächliche ergibt sich aus dem gemeldeten
Viewport: **Xs = 1 Spalte, Sm = die Hälfte (aufgerundet), darüber die konfigurierte Zahl.** Gemeldet wird
über einen `MudBreakpointProvider` um die Fläche, also nach C# und nicht über CSS-Umbrüche — reines CSS
könnte die konfigurierte Spaltenzahl nicht kennen, und der Breiten-Umschalter muss mit derselben Zahl
rechnen.

Der gespeicherte `ColSpan` bleibt davon **unberührt**: er ist die Absicht des Benutzers, nicht die
Darstellung eines bestimmten Fensters. Geklemmt wird nur beim Rendern. Ohne diese Trennung hätte ein
einziger Besuch vom Telefon alle Breiten dauerhaft auf 1 gesetzt.

**Umsortieren per Ziehen funktioniert auf Touch-Geräten nicht** — MudBlazors Drag&Drop hängt an den
HTML5-Drag-Ereignissen, die es dort nicht gibt. Das ist keine Einstellung, sondern die Technik darunter.
Deshalb hat das Kachel-Menü zusätzlich **nach vorn / nach hinten**; auf dem Desktop bleibt das Ziehen.

Der Template-Inhalt liegt in einem `overflow-x: auto`-Container: eine breite Tabelle im Template scrollt
**innerhalb** der Kachel, statt die Seite in die Breite zu ziehen. Damit ist das Layout geschützt — was ein
Template darüber hinaus tut, bleibt aber Sache seines Autors. Ein Template mit festen Pixelbreiten oder acht
Spalten sprengt die Seite nicht mehr, wird auf dem Telefon aber auch nicht lesbar. Wer Widgets für mobile
Nutzung schreibt: wenige Spalten, keine festen Breiten, `{{ Row.… }}` für die Ein-Zahl-Kachel statt einer
Tabelle.

### 25.8 Reihenfolge der Standard-Sammlung per Ziehen

In `/Util/DashboardWidgets` hat jede Zeile einen **Griff**: damit lässt sich die `SortOrder` durch Ziehen
setzen, statt die Zahlen von Hand zu vergeben — dieselbe Bedienung wie in der Navigations-Verwaltung, nur
ohne Schachtelung (eine Zeile kennt hier nur *davor* und *dahinter*). Beim Ablegen wird die ganze Liste in
Zehnerschritten neu durchnummeriert, damit die Zahlen im Gitter lesbar bleiben.

Zwei Grenzen, die man sieht statt sie zu erraten:

- Der Griff ist **stumpf**, solange nach einer anderen Spalte oder absteigend sortiert ist — sonst hätte
  man eine Reihenfolge vor Augen, die mit der geschriebenen nichts zu tun hat. Nach *Sort order* aufsteigend
  (oder ganz ohne Sortierung) ist er scharf.
- Gezogen wird **innerhalb einer Seite**; über eine Seitengrenze hinweg gibt es kein Ziel. Bei mehr Widgets
  als eine Seite fasst: Seitengrösse hoch oder die Zahl im Dialog setzen.

Das braucht `DashboardWidgets.Write`. Technisch: `wwwroot/grid-dnd.js` (`window.itvGridDnd`) — dieselbe
Datei bedient jetzt auch die Navigations-Verwaltung, die vorher ein eigenes `navigation-dnd.js` hatte. Wer
das alte Skript irgendwo von Hand als `<script>`-Tag gesetzt hat, muss den Pfad umstellen; über
`<ITVentureReferences />` passiert das von selbst.

### 25.9 Austauschbare Renderer — **Pflicht: 2 weitere Spalten**

Womit eine Kachel gezeichnet wird, ist neu **auswählbar**. Der eingebaute Scriban-Renderer ist dabei eine
Implementierung unter mehreren; ein Konsument kann eigene beisteuern, ohne dass das Toolkit dafür ein
Release braucht. Zwei additive Spalten, wieder **manuell** (Snapshot-Drift, wie §25.1):

```sql
ALTER TABLE [Widgets] ADD [RendererKey] nvarchar(64) NULL;
ALTER TABLE [Widgets] ADD [RendererOptions] nvarchar(max) NULL;
```

PostgreSQL:

```sql
ALTER TABLE "Widgets" ADD COLUMN "RendererKey" character varying(64) NULL;
ALTER TABLE "Widgets" ADD COLUMN "RendererOptions" text NULL;
```

`RendererKey` leer oder NULL heisst **Scriban** — bestehende Widgets verhalten sich unverändert. Ohne die
Spalten schlägt jede Widget-Query mit *„Invalid column name 'RendererKey'"* fehl.

Der **System-Config-Export** (§17) führt beide Felder mit — ohne das käme ein Diagramm-Widget aus einem
Import als Scriban-Widget zurück und schriebe seine Deklaration als Rohtext in die Kachel. Der alte
Telerik-Editor ist nicht betroffen: sein Formular kennt die Felder nicht und rührt sie beim Speichern
darum auch nicht an.

#### 25.9.1 Einen eigenen Renderer schreiben

Ein Renderer ist eine gewöhnliche Blazor-Komponente, die `IWidgetRenderer` erfüllt und ihren Schlüssel als
Attribut trägt:

```razor
@namespace MeineAnwendung.Widgets
@attribute [WidgetRenderer("ampel", DisplayName = "{\"de\":\"Ampel\",\"Default\":\"Traffic light\"}", EditorLanguage = "json")]
@implements IWidgetRenderer

@code {
    [Parameter] public string TemplateSource { get; set; } = "";
    [Parameter] public WidgetTemplateModel? Data { get; set; }
    [Parameter] public IReadOnlyDictionary<string, string?> Options { get; set; } = new Dictionary<string, string?>();
    [Parameter] public EventCallback<WidgetAction> OnAction { get; set; }
    [Parameter] public EventCallback<Exception> OnRenderError { get; set; }
}
```

Angemeldet wird er beim Start:

```csharp
services.ConfigureWidgetRenderers(c => c.RegisterRenderer<AmpelRenderer>());
```

Schlüssel, Beschriftung und Editor-Sprache kommen aus dem Attribut; Überladungen von `RegisterRenderer`
übersteuern sie, wenn derselbe Typ unter mehreren Schlüsseln laufen soll. `RegisterRenderer<T>` verlangt
`IComponent` **und** `IWidgetRenderer` schon beim Übersetzen — was durchkommt, kann die Fläche auch zeichnen.

**Der Konfigurationstext wird bei jedem Zeichnen neu gesetzt** (die Kachel hängt an einer
`DynamicComponent`, und die baut ihr Parameter-Wörterbuch jedes Mal neu auf). Teure Arbeit — Übersetzen,
Auswerten, Parsen — gehört deshalb gepuffert und nur bei geänderter Quelle wiederholt; der eingebaute
`WidgetRenderer` macht genau das seit jeher.

**Einstellungen** deklariert der Renderer bei der Registrierung als `DeclaredField`-Liste (`options:`); der
Editor zeigt dafür dieselbe generische Maske wie für die Widget-Parameter, und die Werte landen invariant
in `RendererOptions`.

Eine Prüfmethode (`validate:`) meldet sich beim **Speichern**. Sie prüft die **Syntax** — ob sich der Text
übersetzen lässt —, und **nur** die. Was eine Konfiguration *tut*, lässt sich ohne Daten nicht beurteilen:
ein völlig richtiges `Rows[0].Months` scheitert an einer leeren Zeilenliste, und eine Prüfung, die deswegen
das Speichern verweigert, ist schlimmer als keine. Inhaltliche Fehler — unbekannter Parameter, unlesbare
Deklaration, Wert keine Zahl — zeigt deshalb die **Kachel**, mit Meldung und Log-Eintrag.

Optional dazu `describeParameters:` — liefert einen Kommentarblock, den der Editor über den Knopf
**„Insert parameters"** unter die Konfiguration hängt. Gedacht für das, was **nur der Code weiß** (bei den
Diagramm-Renderern: die Parameter der Diagramm-Komponente samt Typen und zulässigen Werten, per Reflection
ermittelt). Erklärungen und Beispiele gehören dagegen ins Hilfesystem — eine generierte Liste kann sie
nicht liefern, und sie veralten nicht mit der nächsten Fassung einer Fremdbibliothek. Vorlagen dafür liegen
unter `docs/help/widget-chart-*.md`.

#### 25.9.2 Alternativ über die Teile-Konfiguration

Wer lieber konfiguriert als registriert, nennt den **Typ** im WebPart-Abschnitt — der Schlüssel kommt auch
dort aus dem Attribut:

```jsonc
"MudBasicViews": {
  "UseViews": true,
  "WidgetRenderers": [
    { "Type": "MeineAnwendung.Widgets.AmpelRenderer, MeineAnwendung" }
  ]
}
```

Dieser Weg kann nicht beim Übersetzen prüfen, was da steht. Deshalb wird jeder Eintrag **beim Start**
geprüft und ein fehlerhafter mit Schlüssel und Typname im Log abgelehnt — nicht auflösbar, keine Komponente,
Vertrag nicht erfüllt oder Schlüssel doppelt. Der Start bricht deswegen nicht ab; die betroffenen Kacheln
sagen es dann selbst (siehe unten).

#### 25.9.3 Die mitgelieferten Diagramm-Renderer

Zwei Stück, beide über `MudChart` (kein zusätzliches JS, keine neue Abhängigkeit) und beide mit derselben
Deklaration — sie unterscheiden sich **nur** darin, womit die Deklaration geschrieben wird:

| Schlüssel | Konfiguration ist … |
|---|---|
| `chart.scriban` | ein Scriban-Template, das eine **JSON**-Deklaration rendert |
| `chart.cscript` | ein **CScript**-Objektliteral (LINQ und native C#-Ausdrücke verfügbar) |

```jsonc
// chart.scriban
{
  "type": "pie",
  "labels": {{ json (column Rows "Status") }},
  "series": [ { "name": "Anzahl", "data": {{ json (column Rows "Anzahl") }} } ],
  "chartOptions": { "chartPalette": ["#2979ff", "#00acc1"] }
}
```

```csharp
// chart.cscript
{ type: ChartType.Pie,
  labels: column(Rows, "Status"),
  series: [ { name: "Anzahl", data: column(Rows, "Anzahl") } ] }
```

**`column(Rows, "Name")`** gibt es auf **beiden** Seiten: es zieht eine Spalte als Liste heraus und bedient
dabei beide Zeilenformen (Wörterbuch aus dem dynamischen Adapter, Objekt mit Eigenschaften aus einer
LINQ-Abfrage). Auf der Scriban-Seite kommt **`json(wert)`** dazu, das einen Wert JSON-gerecht schreibt —
Escaping, Zahlen invariant, Listen als Arrays.

**Drei CScript-Eigenheiten, die man einmal wissen muss** (alle drei gegen den Interpreter geprüft):

- **Text steht in doppelten Anführungszeichen.** Einfache bezeichnen in CScript einen **Typ**
  (`'System.TimeSpan'`), aus `'pie'` würde der Versuch, einen Typ namens *pie* zu laden.
- **Es gibt keine Lambda-Ausdrücke.** `Rows.Select(r => r.Status)` ist ein *Syntaxfehler*, und ein
  Funktions-Literal (`function(r) { … }`) nehmen die LINQ-Methoden nicht an (*„No capable Method found for
  Select"*). Genau dafür ist `column` da. Auf einzelne Werte greift man direkt zu — beides funktioniert,
  auch bei Wörterbuch-Zeilen:

  ```csharp
  Rows[0].Status        // Eigenschaft
  Rows[0]["Status"]     // Spaltenname
  Rows.Length           // Anzahl (auch Count über das Modell)
  ```

  Wer wirklich LINQ braucht, nimmt die **native Einbettung** — dort läuft echtes C#, und sie darf auch als
  Wert **mitten in der Deklaration** stehen:

  ```csharp
  { type: ChartType.Pie,
    labels: `E(Rows as Rows->DEFAULT)::@"Dictionary<string,object>[] rw =
                 ((object[])Global.Rows).Cast<Dictionary<string,object>>().ToArray();
               return (from t in rw select (string)t[""Topic""]).ToArray();" with {},
    series: [ { name: "Anzahl", data: column(Rows, "Anzahl") } ] }
  ```

  Dazu vier Dinge, die man wissen muss:

  - **`with { … }` ist Pflicht**, auch leer. Ohne das Anhängsel ist der Ausdruck ein Syntaxfehler.
  - Es gibt **zwei Formen**, und sie schreiben den Code unterschiedlich:
    - **mit Zielobjekt** — `` `E(ziel as name -> cfg)::"code" with {…} ``. Der Code ist ein
      **String-Literal**; für mehrzeiligen Code mit Anführungszeichen die verbatim-Form `@"…"` benutzen und
      innere Anführungszeichen verdoppeln (`""`).
    - **ohne Zielobjekt** — `` `E(#cfg)::@#code# with {…} ``. Hier steht der Code als **Block** zwischen
      `@#` und `#`; ein String-Literal ist dort nicht vorgesehen.

    In beiden Fällen liegen das Ziel und die `with`-Werte im C#-Code unter `Global.<name>`.
  - **`Global.Rows` ist ein `object[]`** — beim Prüfen wie beim Ausführen derselbe Typ, darauf kann man
    sich beim Casten verlassen. Die **Elemente** hängen dagegen an der Datenquelle: über den dynamischen
    Adapter sind es `Dictionary<string, object>`, über einen DbContext kommt, was die Abfrage zurückgibt
    (typischerweise anonyme Typen). `column(…)` nimmt beides — ein handgeschriebener Element-Cast nicht.
  - Die **Konfiguration** (`DEFAULT` oder ein eigener Name) bündelt `using`-Anweisungen und Referenzen:
    `` `U(cfg)"using System.Linq;"; `` bzw. `` `R(cfg)"Assembly" ``. Beides sind **Anweisungen** — sie gehen
    nur im Modus *Script block*, nicht in einem Ausdruck. **`System`, `System.Linq` und
    `System.Collections.Generic` sind in jeder Konfiguration automatisch dabei**; `` `U `` braucht man nur
    für weitere Namensräume. **Der Name ist gross-/kleinschreibungsempfindlich**: `Default` und `DEFAULT`
    sind zwei verschiedene Konfigurationen — wer per `` `U `` etwas anmeldet und bei `` `E `` anders
    schreibt, meldet es an einer Konfiguration an, die niemand benutzt.

- **Ein Ausdruck darf nicht mit `{` beginnen** — das verbietet die Grammatik. Das Objektliteral ist aber
  genau das, was hier steht; der Renderer klammert es deshalb selbst ein. Wer den Modus *Script block*
  wählt, schreibt ohnehin `return { … };`. Der Modus wird in den Renderer-Einstellungen **gewählt** und
  nicht geraten: ein Block ohne `return` liefert `null`, und ein Block, der als Ausdruck ausgewertet wird,
  wirft nicht, sondern liefert still etwas Falsches.

**Aufbereitet** werden nur `type`, `labels` und `series`. **Alles andere wird durchgereicht**: jedes weitere
Feld wird gegen die `[Parameter]`-Eigenschaften von `MudChart<double>` geprüft (Schreibweise egal) und auf
den Zieltyp gebracht — `width`, `height`, `legendPosition`, `canHideSeries`, `matchBoundsToSize` und was
MudBlazor künftig dazulegt, ohne dass hier eine Liste gepflegt werden muss. Ein Objekt-Wert auf einem
Objekt-Parameter (`chartOptions`) wird rekursiv nach derselben Regel befüllt.

Diese Prüfung ist der Grund, warum das tragfähig ist: MudBlazor-Komponenten fangen unbekannte Attribute
über `UserAttributes` ab — ein verschriebenes `legendPositon` würde also **nicht** auffallen, sondern
wirkungslos als HTML-Attribut enden. Der Renderer beanstandet es stattdessen **in der Kachel** (beim
Speichern wird nur die Syntax geprüft, s. §25.9.1) und schreibt den Grund ins Log. Gesperrt sind
`chartType`/`chartLabels`/`chartSeries` (die kommen aus der Deklaration) und
`selectedIndex`/`selectedIndexChanged` (die verdrahtet der Renderer).

**Klick = Navigation.** Ein Beschriftungs-Eintrag darf statt Text ein Objekt sein:

```jsonc
"labels": [ { "text": "Offen", "navigateTo": "Orders?status=open" }, "Erledigt" ]
```

Klick auf Segment oder Legendeneintrag springt dann dorthin; ohne Ziel wird wie beim HTML-Template ein
`WidgetAction("select", <Text>)` ausgelöst, das die Anwendung über ihr `OnWidgetAction` bekommt. **Ziele
relativ angeben** (`Orders?...`, nicht `/Orders`): relative löst der Renderer gegen die Basis der Anwendung
auf, und genau die trägt den Mandanten-Präfix — ein root-absolutes Ziel ginge daran vorbei (BUG-PRE141).

Nicht zusammenpassende Längen von `labels` und `series[].data`, nicht-numerische Werte, unbekannte
Diagrammtypen: alles Beanstandungen, keine stillen Korrekturen. Eine Kategorie lautlos wegzulassen wäre die
schlechteste Auskunft — die Zahlen sähen richtig aus und wären es nicht.

#### 25.9.4 Unbekannter Schlüssel

Eine Kachel, deren `RendererKey` nicht registriert ist, zeigt **eine Fehlermeldung mit dem verlangten
Schlüssel und der Liste der verfügbaren** — kein stiller Rückfall auf Scriban. Eine Kachel, die nach einem
Tippfehler wortlos etwas anderes zeichnet, ist genau die Sorte Fehler, die später teuer wird.

---

## 26. Mehrstufige Workflow-Vorgänge in einem Dialog (opt-in, kein Schema-Change)

Der Aufgaben-Dialog kann jetzt **fortlaufend** arbeiten: nach dem Abschluss hängt er sich auf die nächste
Aufgabe derselben Instanz um und wartet, wenn dazwischen noch eine automatische Aktivität läuft. Damit
bekommt ein mehrstufiger Vorgang aus einem Modul heraus den Charakter eines Assistenten, statt den
Benutzer nach jedem Schritt in **Meine Aufgaben** zurückzuschicken.

**Nichts davon ist Pflicht.** Ohne Zutun verhält sich alles wie bisher: `MyTasks` öffnet den Dialog
unverändert für genau eine Aufgabe.

### 26.1 Aus einem Modul öffnen

```csharp
var parameters = new DialogParameters<UserTaskDialog>
{
    { d => d.InstanceId, instanceId }    // aus dem eigenen Start des Workflows
    // Continuous bleibt null = „das Modell entscheidet" (siehe unten).
};
await DialogService.ShowAsync<UserTaskDialog>("Kunde einrichten", parameters, EditDialogDefaults.Detail);
```

`TokenId` bleibt leer — das heißt „die nächste offene Aufgabe dieser Instanz" und deckt den Moment
direkt nach dem Start ab, in dem es noch keine gibt. Details, Auswahlregeln und der Wartezustand stehen in
`docs/Workflow-Integration-Guide.md` §24.

**Welche Schritte geführt werden, entscheidet das Modell** — zwei neue Felder am Aufgaben-Knoten, beide im
Editor unter *General*:

- **`RunsInAssistant`** (Schalter): dieser Schritt gehört zu einem geführten Abschnitt. Das ist der Grund,
  warum der Dialog-Parameter `Continuous` jetzt `bool?` ist und **null** in der Vorgabe: wer den
  Assistenten mittendrin schließt und die Aufgabe später aus *Meine Aufgaben* wieder öffnet, bekommt
  denselben geführten Ablauf zurück. Die Arbeitsliste setzt dafür nichts.
- **`EndsAssistant`** (CScript → `true`/`false`): mit dieser Aufgabe ist der geführte Abschnitt zu Ende.
  Ausgewertet beim Abschluss **nach** dem Übernehmen der Ergebniswerte, darf also von der Eingabe
  abhängen; ein Fehler faultet die Instanz nicht. Ohne das Feld endet der Abschnitt von selbst, sobald ein
  Schritt kein `RunsInAssistant` mehr trägt — nur wartet der Dialog dann erst auf diesen Schritt.

Bestehende Definitionen sind unberührt: ohne `RunsInAssistant` verhält sich jede Aufgabe wie bisher.

### 26.2 Empfohlen: den Weckruf verdrahten

Ohne Verdrahtung fragt der Dialog beim Warten in seinem eigenen Takt (3 s) nach — funktionsfähig, aber
träge. Mit Weckruf reagiert er sofort. Drei Teile:

1. **`ActivationSettings.UseEntityTracker: true`** — habt ihr schon (§7/§8). Registriert
   `IEntityWriteTracker<>`/`IEntityChangeSignal<>` offen generisch, damit gelten sie auch für den
   `WorkflowContext`.
2. **Den Interceptor am `WorkflowContext`** — das ist der eine Handgriff, der fehlt. Der WebPart-Konfigurator
   erreicht diesen Kontext nicht (er wird über einen `ContextOptionsLoader` gebaut). Neu dafür:
   `EntityWriteTrackerInterceptorOptionsLoader<TContext>` (in `ITVComponents.EFRepo`, neben
   `SaveInterceptorOptionsLoader`) — nach demselben Schema wie
   `SetCurrentTenantInterceptorOptionsLoader`: über den vorhandenen Loader legen, den **äußersten** Loader
   dem Kontext geben. Auch per Plugin-Konfiguration verwendbar (Ctor `(parent, IServiceProvider)`).
3. **Die Themen** — erledigt `AddWorkflowViews()` selbst (`AddWorkflowChangeSignal()`).

> **Der Weckruf trägt nur im eigenen Prozess.** Im Web-Only-Betrieb und mit dem `WorkflowWorkerService`
> im Web-Prozess reicht das. Läuft der Runner separat, bleibt der eigene Takt — dann `WaitTimeout` am
> Dialog grösszügiger setzen.

### 26.3 Sammelfenster für den Weckruf (optional, wirkt auf **alle** Empfänger)

Eine Meldung gilt einer Menge von **Tabellen**, nicht einer Zeile. Wer einen Schwung Zeilen bewegt (ein
Runner, ein Import), erzeugt damit einen Schwung Meldungen — und jeder Empfänger sieht ebenso oft nach.
Dagegen gibt es ein **Sammelfenster je Thema**: die erste Meldung eröffnet es, an seinem Ende ergeht der
Weckruf einmal.

**Nur der Weckruf wird gesammelt, nie der Zeitstempel.** `GetLastChange` bleibt synchron, die puffernden
Verbraucher (Navigation, Berechtigungen, FK-Beschriftungen) sehen eine Änderung beim nächsten Zugriff also
weiterhin sofort. Verzögert wird ausschließlich das aktive Benachrichtigen — deshalb sitzt die Bremse im
Signal und nicht im Interceptor.

Drei Wege, in dieser Rangfolge:

| Weg | Wie |
|---|---|
| **WebPart** (Security-Kontext) | `ActivationSettings.EntityChangeSignal` — `{"DefaultMilliseconds": 0, "RefreshSeconds": 0, "Topics": {"WorkflowProgress": 250}}` |
| **Code** | `services.Configure<EntitySignalDebounceSettings>(o => o.Topics["…"] = 250)` |
| **GlobalSettings** (Plugin-Hosts) | JSON-Eintrag **`EntityChangeSignal`** mit demselben Aufbau — **gewinnt** gegen beides |

Der GlobalSettings-Weg ist für Hosts, die ihre Kontexte über das Plugin-System bauen: dort gibt es keine
`Services.Configure`-Gelegenheit mehr, wohl aber die DB-getriebenen Einstellungen. Gelesen wird über einen
eigenen Scope — es ist damit eine **prozessweite** Einstellung, ausdrücklich keine je Mandant. Ist der
Eintrag unlesbar, bleibt es bei der Code-Einstellung (mit Log-Zeile).

**Nachladen ohne Neustart:** `RefreshSeconds` (in der Host-Einstellung, siehe unten) lässt den DB-Eintrag
im angegebenen Takt neu lesen — praktisch, solange an den Werten noch gedreht wird; im eingeschwungenen
Betrieb gehört er auf `0` (die Vorgabe), denn jeder Zyklus ist eine Abfrage, die sonst nie nötig wäre.

Drei Dinge dazu, die man wissen sollte:

- **Nur das erste Lesen ist synchron.** Der Aufrufer ist der Thread, der gerade gespeichert hat — dort
  gehört kein DB-Zugriff hin. Aufgefrischt wird nebenher; bis das durch ist, gilt die bisherige Fassung.
- **`RefreshSeconds` wird nie aus der Datenbank übernommen**, nur aus der Host-Einstellung. Ein Eintrag mit
  `0` würde sich sonst selbst aussperren: das Nachladen wäre aus, und die einzige Stelle, an der man es
  wieder einschalten könnte, würde nicht mehr gelesen.
- **Ins Log geht die Änderung, nicht der Zustand** — sonst liefe dieselbe Zeile im Takt durch und wäre
  genau dann wertlos, wenn man wissen will, ob eine Änderung gezogen hat.

Vorbelegt ist nur `WorkflowProgress` mit 250 ms (durch `AddWorkflowChangeSignal`, und nur falls der Host
nichts dazu gesagt hat). Alles andere — insbesondere `Security` und `Navigation` — meldet **sofort**, wie
bisher.

### 26.4 Umzug: `EntityChangeSignal<TContext>`

Die Implementierung ist von `…EntityFramework.TenantSecurity.Shared.Caching` nach
`ITVComponents.WebCoreToolkit.EntityFramework.Caching` gewandert — sie ist nicht security-spezifisch und war
dort für andere Kontexte nur über eine Security-Abhängigkeit erreichbar. **Vertrag, Registrierung und
Verhalten sind unverändert** (`IEntityChangeSignal` lag ohnehin schon neutral in `WebCoreToolkit/Caching`);
`UseEntityChangeSignal<TContext>()` gibt es weiterhin und setzt weiterhin die Security-/Navigations-Themen.
Betroffen ist nur, wer die **Klasse selbst** namentlich verwendet — dann das `using` anpassen.

---

## 27. Export-Profile für den System-Config + Schutz vor Teil-Importen (opt-in, kein Schema-Change)

Der System-Config-Export (§17) war bisher alles-oder-nichts: ein Download, der jedes Mal die komplette
Grundkonfiguration mitnahm — auch wenn man nur den Billing-Katalog oder (künftig) die Hilfe-Inhalte von einem
System aufs andere bringen wollte. Neu gibt es **benannte Profile**, die entscheiden, welche Teile überhaupt
erzeugt werden.

### 27.1 Der Grund, warum das mehr ist als ein Filter

`PerformCompareInternal` verglich die Basis-Sektionen **bedingungslos**. Eine Datei ohne Basisdaten hätte für
jede Sektion „alles, was da ist, ist zu viel" ergeben — also Lösch-Einträge für Plugins, Permissions,
GlobalRoles, Navigation und Settings, im Dialog **vorausgewählt**. Ein Teil-Export wäre damit beim Einspielen
eine Löschbombe gewesen.

Abgesichert wird das doppelt:

- **`OmitBasicData` steht in der Datei.** Das ist eine Absichtserklärung, keine aus fehlenden Daten
  abgeleitete Vermutung — ein Serializer, der leere Arrays statt `null` schreibt, würde die abgeleitete
  Variante still aushebeln, und genau dann wäre der Schaden da.
- **Jede Basis-Sektion hat jetzt einen Null-Guard.** Fehlt eine Sektion in der hochgeladenen Datei, wird sie
  übersprungen statt gegen eine leere Menge verglichen. Bisher hatten diesen Schutz nur die beiden jüngsten
  Sektionen (`ExternalOAuthServices`, `TemplateModules`); jetzt gilt er für alle. Das härtet nebenbei auch den
  Import älterer Exportdateien.

Für die Extension-Sektionen galt das schon immer: `CompareExtensions` läuft über die **hochgeladenen**
Sektionen, fehlende bleiben unberührt.

Enthält eine Datei trotz `OmitBasicData` Basisdaten (von Hand editiert), gewinnt das Flag — aber nicht still:
das gibt einen Warn-Eintrag im Diff und eine Zeile im Log.

### 27.2 Profile konfigurieren

Profile kommen aus `ConfigExportProfileOptions` (neu in `ITVComponents.EFRepo.DataSync`), z.B. aus der
`appsettings.json`:

```json
"ConfigExportProfiles": {
  "Profiles": {
    "Help":    { "ActiveExtensions": [ "help" ],    "OmitBasicData": true, "Description": "Nur Hilfe-Inhalte" },
    "Billing": { "ActiveExtensions": [ "billing" ], "OmitBasicData": true, "Description": "Nur Abo-Katalog" }
  }
}
```

```csharp
services.Configure<ConfigExportProfileOptions>(configuration.GetSection("ConfigExportProfiles"));
```

- `ActiveExtensions` benennt **Section-Keys** (der stabile Polymorphie-Diskriminator aus der Registrierung),
  **nicht** Handler-Typnamen — die brechen beim Verschieben oder Umbenennen von Assemblies.
- `ActiveExtensions: null` (weglassen) = **alle** registrierten Extensions, auch später hinzukommende.
  Ein leeres Array = keine.
- **Bewusst nicht** über GlobalSettings/Datenbank: die Profile braucht man gerade dann, wenn man die
  Konfiguration eines Systems exportiert — eine Neuinstallation hätte noch keine Settings, aus denen sie zu
  lesen wären.

Eingebaut und immer vorhanden sind `Full` (alles, das bisherige Verhalten) und `BasicOnly` (Grunddaten ohne
beigesteuerte Sektionen). **Wer nichts konfiguriert, bekommt genau das bisherige Verhalten** — nur eben mit
einer Auswahlliste, die zwei Einträge hat.

### 27.3 Was in der UI passiert

`Util/AssemblyDiagnostics` → *Configuration exchange* hat neben dem Download-Knopf eine Auswahlliste mit den
Profilen. Das gewählte Profil hängt am Dateibezeichner (`sysCfg@Help`), landet als Herkunftsvermerk in der
Datei (`ExportProfile`) und im Dateinamen (`System_Help.json` statt dreimal `System.json`).

**Der Upload bleibt auf dem nackten `sysCfg`** — was verglichen wird, entscheidet der Inhalt der Datei und
nicht, was beim Download ausgewählt war. Bisher teilten sich Download und Upload denselben Options-Wert; wer
`ConfigDownloadIdentifier` gesetzt hat, muss nichts tun (der Profil-Anteil wird für den Upload automatisch
abgeschnitten), kann den Hinweis aber über den neuen `ConfigUploadIdentifier` explizit setzen.

Ein unbekannter Profilname führt zu einem vollständigen Export **und einer Warnung im Log** — nicht zu einer
stillen Teilmenge.

---

## 28. Hilfesystem im System-Config-Export (opt-in, kein Schema-Change)

Der Hilfe-Baum samt Inhalten und die Ressourcen-Bibliothek reisen jetzt als eigene Sektion (`help`) im
System-Config mit — Dokumentation lässt sich damit von der Entwicklungs- in die Produktivumgebung bringen,
ohne sie abzutippen. Mechanik wie bei Billing (§17): `IConfigExtension`, typisiert-polymorphe Sektion, Apply
über den generischen `SimpleDataApplyer`.

**Einschalten** — eines von beidem:

```json
"…EntityFramework.HelpSystem.WebPartInit": { "ActivateHelpConfigExport": true }
```

oder direkt `services.AddHelpConfigExtension()` beim Startup. Voraussetzung ist wie bei Billing, dass der
Context des Config-Handlers `IHelpSystemContext` implementiert und das Handler-Plugin den `IServiceProvider`
im Konstruktor bekommt. Ist der Context ohne Hilfe-Tabellen, beschreibt und vergleicht die Sektion nichts —
kein Crash.

Zusammen mit den Profilen aus §27 ergibt das den eigentlich nützlichen Fall:

```json
"Help": { "ActiveExtensions": [ "help" ], "OmitBasicData": true }
```

→ eine Datei, die **nur** die Hilfe enthält und beim Einspielen die Systemkonfiguration nicht anfasst.

**Was übertragen wird:** Themen (`Slug` als Schlüssel, Baum über `ParentSlug`), ihre Inhalte je Kultur
(Titel + Markdown-Rumpf), die Ordner der Ressourcen-Bibliothek, die Ressourcen-Einträge selbst
(Name, Beschreibung, Art, Ordner) — **und die Dateien samt Inhalt**.

### 28.1 Die Inhalte der Ressourcen

Die Bytes reisen **inline als Base64** mit. Das bläht sie um rund ein Drittel auf, und weil die Diff-Antwort
durch den Browser zurückläuft, wandert jede geänderte Datei zweimal. Deshalb greifen Grenzen — und deshalb
lohnt sich das Profil aus §27, das die Hilfe von den täglichen Konfigurations-Abgleichen trennt:

```json
"…EntityFramework.HelpSystem.WebPartInit": {
  "ActivateHelpConfigExport": true,
  "Contents": { "IncludeResourceContents": true, "MaxFileBytes": 2097152, "MaxTotalBytes": 20971520 }
}
```

Vorbelegt sind 2 MB je Datei und 20 MB insgesamt; `IncludeResourceContents` steht auf `true` (wer die
Hilfe-Sektion einschaltet, will die Bilder dabeihaben). Was über einer Grenze liegt, wird **gemeldet, nicht
still weggelassen**: der Diff bekommt einen gesammelten Eintrag mit Datei und Grund.

Drei Dinge, die man dazu wissen sollte:

- **Nur der eingebaute EF-Blob-Store.** Erkannt wird das nicht an der Registrierung, sondern daran, ob der
  Inhalt in `HelpResourceBlob` liegt. Wer einen eigenen `IHelpResourceStore` (Azure, DMS) betreibt, bekommt
  Metadaten plus die Meldung, welche Dateien deshalb fehlen — kein Crash, keine halbe Ressource.
- **Der `FileIdentifier` wird beim Import neu vergeben.** Er ist eine opake Kennung des jeweiligen Systems;
  die aus der Datei wird bewusst verworfen, damit es keine Kollision mit einem bestehenden Blob gibt.
- **SHA-256 entscheidet über das Schreiben.** Ein Blob mit gleichem Hash wird nicht angefasst; der Hash steht
  je Datei im Export. Er spart nicht die Übertragung, aber das unnötige Neuschreiben — und hält den Dialog
  frei von Rauschen.

Gelöschte Ressourcen räumen ihre Blobs mit ab (die Kennung ist kein Fremdschlüssel, sonst blieben Waisen).

### 28.2 Anzeige im Diff-Dialog: `ChangeDetail` trennt Anzeige und Nutzlast

Damit ein Base64-Block den Vergleichsdialog nicht unbrauchbar macht, hat `ChangeDetail` drei neue,
optionale Felder: **`DisplayValue`** und **`DisplayCurrentValue`** (was der Dialog anstelle des Rohwerts
zeigt) sowie **`ReadOnly`**. `NewValue` bleibt die Nutzlast, die angewendet wird — der `SimpleDataApplyer` ist
unverändert. Eine Datei erscheint damit als `logo.png · 412 KB · image/png · sha256 3f9a1b2c…` statt als
Zeichenkolonne, und das Feld ist gesperrt: **ein Tastendruck in einem Base64-Feld würde die Datei zerstören.**

Alle drei Felder sind `null`/`false`-vorbelegt, bestehende Extensions verhalten sich unverändert. Wer eigene
`IConfigExtension`s schreibt, kann sie ohne Vertragsänderung nutzen — `MakeDetail(...)` liefert das
`ChangeDetail`, die Felder werden danach gesetzt. Für lange Markdown-Rümpfe ist derselbe Weg offen.

**Ordner werden angelegt, aber nie geändert oder gelöscht.** Sie tragen nur Name und Elternteil — über einen
Pfad-Schlüssel sind „umbenannt" und „verschoben" nicht von „ein anderer Ordner" zu unterscheiden, und ein
Löschen würde fremde Ressourcen still an die Wurzel schieben. Da Ordner reine Ordnung sind (eine Ressource
wird immer über ihren flachen, global eindeutigen Namen angesprochen), ist das die harmlose Seite.

**Reihenfolge ist eingebaut:** Themen werden von der Wurzel abwärts angelegt und von den Blättern aufwärts
gelöscht, Ordner von flach nach tief — sonst scheitert der Elternteil-Verweis bzw. der Fremdschlüssel.

---

## 29. Workflows laufen von selbst an: Nachrichten-Start und Zeitplan-Start — **Pflicht: 1 Tabelle**

Bisher konnte eine Instanz nur *von aussen* entstehen: durch Code, den Start-Dialog oder einen
Subworkflow-Aufruf. Neu deklariert der **Start-Knoten** selbst, woraufhin sein Prozess anläuft — durch
eine eintreffende Nachricht oder nach einem Zeitplan. Der Unterschied zum bekannten Wartepunkt ist der
Kern: der weckt einen bereits *laufenden* Zweig, hier entsteht der Vorgang überhaupt erst.

### 29.1 Tabelle anlegen

Die Auslöser werden beim Speichern einer Definition aus ihr abgeleitet und in einer eigenen Tabelle
geführt. Sie muss sein: die beiden Fragen dahinter sind nur als Abfrage zu beantworten — bei *jeder*
eintreffenden Nachricht sämtliche Definitions-JSONs auszupacken, wäre eine Last, die mit der Zahl der
Prozesse wächst, und „welcher Zeitplan ist jetzt fällig?" liesse sich gar nicht indizieren.

**Der Regelweg ist die mitgelieferte Migration** — anders als beim Security-Kontext (§20, §24, §25) hat
der `WorkflowContext` gepflegte Migrationsprojekte, und der Snapshot ist sauber (die erzeugte Migration
enthält ausschliesslich diese Tabelle, keine Fremd-Änderungen):

```
dotnet ef database update -p ITVComponents.Workflow.EntityFramework.SqlServer   -s <euer Host>
dotnet ef database update -p ITVComponents.Workflow.EntityFramework.PostgreSql  -s <euer Host>
```

Migration: `20260819072748_WorkflowStartTriggers` (SQL Server) bzw. `20260819072826_WorkflowStartTriggers`
(PostgreSQL).

Das folgende SQL ist die **gleichwertige Handarbeit** für Installationen, die kein `database update`
fahren:

SQL Server:

```sql
CREATE TABLE [WorkflowStartTriggers] (
    [TriggerKey]             int            IDENTITY(1,1) NOT NULL,
    [DefinitionKey]          int            NOT NULL,
    [DefinitionId]           nvarchar(450)  NULL,
    [DefinitionVersion]      int            NOT NULL,
    [TenantId]               nvarchar(450)  NULL,
    [NodeId]                 nvarchar(450)  NULL,
    [Kind]                   int            NOT NULL,
    [SignalName]             nvarchar(450)  NULL,
    [Mode]                   int            NOT NULL,
    [AdoptCorrelationKey]    bit            NOT NULL,
    [Pattern]                nvarchar(450)  NULL,
    [VariablesJson]          nvarchar(max)  NULL,
    [SkipWhilePreviousRuns]  bit            NOT NULL,
    [NextDueUtc]             datetime2      NULL,
    [LastRunUtc]             datetime2      NULL,
    [LastInstanceId]         nvarchar(450)  NULL,
    [LeaseOwner]             nvarchar(450)  NULL,
    [LeaseUntilUtc]          datetime2      NULL,
    CONSTRAINT [PK_WorkflowStartTriggers] PRIMARY KEY ([TriggerKey]),
    CONSTRAINT [FK_WorkflowStartTriggers_WorkflowDefinitions_DefinitionKey]
        FOREIGN KEY ([DefinitionKey]) REFERENCES [WorkflowDefinitions] ([DefinitionKey]) ON DELETE CASCADE
);

CREATE INDEX [IX_WorkflowStartTriggers_Kind_SignalName]
    ON [WorkflowStartTriggers] ([Kind], [SignalName]);
CREATE INDEX [IX_WorkflowStartTriggers_Kind_NextDueUtc]
    ON [WorkflowStartTriggers] ([Kind], [NextDueUtc]);
CREATE INDEX [IX_WorkflowStartTriggers_TenantId_DefinitionId]
    ON [WorkflowStartTriggers] ([TenantId], [DefinitionId]);
CREATE INDEX [IX_WorkflowStartTriggers_DefinitionKey]
    ON [WorkflowStartTriggers] ([DefinitionKey]);
```

PostgreSQL:

```sql
CREATE TABLE "WorkflowStartTriggers" (
    "TriggerKey"            integer GENERATED BY DEFAULT AS IDENTITY,
    "DefinitionKey"         integer                  NOT NULL,
    "DefinitionId"          text                     NULL,
    "DefinitionVersion"     integer                  NOT NULL,
    "TenantId"              text                     NULL,
    "NodeId"                text                     NULL,
    "Kind"                  integer                  NOT NULL,
    "SignalName"            text                     NULL,
    "Mode"                  integer                  NOT NULL,
    "AdoptCorrelationKey"   boolean                  NOT NULL,
    "Pattern"               text                     NULL,
    "VariablesJson"         text                     NULL,
    "SkipWhilePreviousRuns" boolean                  NOT NULL,
    "NextDueUtc"            timestamp with time zone NULL,
    "LastRunUtc"            timestamp with time zone NULL,
    "LastInstanceId"        text                     NULL,
    "LeaseOwner"            text                     NULL,
    "LeaseUntilUtc"         timestamp with time zone NULL,
    CONSTRAINT "PK_WorkflowStartTriggers" PRIMARY KEY ("TriggerKey"),
    CONSTRAINT "FK_WorkflowStartTriggers_WorkflowDefinitions_DefinitionKey"
        FOREIGN KEY ("DefinitionKey") REFERENCES "WorkflowDefinitions" ("DefinitionKey") ON DELETE CASCADE
);

CREATE INDEX "IX_WorkflowStartTriggers_Kind_SignalName"
    ON "WorkflowStartTriggers" ("Kind", "SignalName");
CREATE INDEX "IX_WorkflowStartTriggers_Kind_NextDueUtc"
    ON "WorkflowStartTriggers" ("Kind", "NextDueUtc");
CREATE INDEX "IX_WorkflowStartTriggers_TenantId_DefinitionId"
    ON "WorkflowStartTriggers" ("TenantId", "DefinitionId");
CREATE INDEX "IX_WorkflowStartTriggers_DefinitionKey"
    ON "WorkflowStartTriggers" ("DefinitionKey");
```

Ohne die Tabelle schlägt jedes Speichern einer Workflow-Definition mit *„Invalid object name
'WorkflowStartTriggers'"* fehl — der Aufbau der Auslöser hängt daran.

**Nachträglich befüllen:** die Tabelle entsteht leer. Bestehende Definitionen bekommen ihre Auslöser,
sobald sie **einmal gespeichert** werden (Designer öffnen, speichern). Solange sie keine deklarieren, ist
das ohnehin gegenstandslos.

### 29.2 Was am Start-Knoten neu ist

**Nachrichten-Start** — Name der Nachricht plus die Frage, wie mit einer bereits laufenden Instanz
umzugehen ist. Drei Möglichkeiten, weil alle drei fachlich vorkommen:

| Modus | Verhalten | Wofür |
|---|---|---|
| `AlwaysStart` (Vorgabe) | legt immer eine neue Instanz an; wartende Empfangsknoten bleiben unberührt | „jede Bestellung ist ein neuer Vorgang" |
| `CorrelateOrStart` | hat die Nachricht eine passend korrelierte wartende Instanz erreicht, entsteht keine neue | „Vorgang fortsetzen oder eröffnen" |
| `StartIfNoneRunning` | verwirft die Nachricht, wenn schon eine Instanz mit demselben Korrelationsschlüssel läuft | Riegel gegen Doppelanlagen |

Die Vorgabe ist bewusst die vorhersagbare: was geschieht, steht im Modell und hängt nicht davon ab, ob
zufällig gerade jemand wartet.

**Zeitplan-Start** — ein Muster im Format der `TimeTable` (siehe §29.4), dazu feste Startwerte (es füllt
ja niemand ein Formular aus) und wahlweise „überspringen, solange der vorige Lauf noch läuft".

**Beides gilt für den Mandanten der Definition.** Öffentliche Definitionen lösen ausdrücklich **nicht**
von selbst aus — sie gehören allen, und „für alle einmal starten" wäre eine völlig andere Zusage. Wer
einen zeitgesteuerten Standardprozess braucht, legt ihn im eigenen Mandanten an.

### 29.2a Ein Auslöser schliesst den Start von Hand nicht aus

Ein Start-Knoten mit Auslöser verhält sich beim **manuellen** Start wie jeder andere: die Definition steht
weiterhin in *Instanzen → Neue Instanz*, und der Auslöser sagt nur zusätzlich, **wer sie ausserdem**
anstösst. Die Startmaske (`StartNode.FormFields`) hängt nicht am Auslöser — was ein Message-Start als
Nutzdaten mitbringt, kann bei einem Start von Hand also über dieselben Felder eingegeben werden. Auch der
Korrelationsschlüssel lässt sich im Start-Dialog setzen, damit spätere Nachrichten den Vorgang
wiederfinden.

**Eine Stelle brauchte dafür Nachhilfe:** die festen Startwerte eines Zeitplans
(`ScheduleStart.Variables`) bekam nur der zeitgesteuerte Lauf. Ein zeitgesteuerter Einstieg hat meist gar
keine Felder — der Dialog zeigte also nichts, und der Prozess startete ohne Werte, die er braucht (je nach
Signatur lief er anders oder faultete). Der Start-Dialog zeigt sie jetzt: deklarierte Felder werden damit
**vorbelegt**, alle übrigen erscheinen unter *From the schedule* als eigene, änderbare Zeilen. Wer von Hand
startet, sieht damit, womit ein zeitgesteuerter Lauf starten würde — und kann es anpassen, denn genau
deshalb startet er von Hand.

### 29.3 Betrieb: der Anspruch ist hier Pflicht, nicht Kür

Fällige Zeitpläne werden vom Runner bzw. vom Web-Worker aufgegriffen — mit einem **Anspruch** auf der
Zeile, wie bei den Timern. Der Unterschied ist wichtig: bei einem Timer verhindert der Anspruch nur
doppelte Arbeit, die Zusicherung trägt der versionsgeprüfte Commit. Ein *Start* hat nichts dergleichen —
es gibt noch keine Instanz, deren Version jemanden ausbremsen könnte. **Ohne Anspruch liefe derselbe
Mahnlauf in einem Verbund aus drei Knoten dreimal an.** Wer mehrere Prozesse betreibt, muss also nichts
konfigurieren, aber wissen, dass die Tabelle diese Rolle hat.

Zwei Eigenschaften, die im Betrieb auffallen:

- **Verpasste Termine werden einmal nachgeholt, nicht n-mal.** War der Dienst drei Tage aus, läuft der
  tägliche Auftrag einmal nach und ist dann wieder im Takt.
- **Ein gescheiterter oder übersprungener Start schiebt den Termin trotzdem weiter.** Sonst bliebe der
  Auslöser fällig und liefe im Takt des Runners heiss — aus einem einzelnen Fehler würde eine Last, die
  die Anlage lahmlegt. Beides steht im Protokoll der Instanz bzw. im System-Log.

### 29.4 Das Zeitplan-Muster

Verwendet wird die vorhandene `TimeTable` — **umgezogen** von
`ITVComponents.ParallelProcessing.TaskSchedulers` nach `ITVComponents.Scheduling` (siehe
Breaking-Change-Tabelle). Sie kann drei Dinge, die Cron nicht kann: den letzten Tag eines Monats (`-1`),
„jede n-te Woche, und zwar die geraden" (Modulus mit gewünschtem Rest) und einen festen Anker, ab dem
gerechnet wird.

**Gerechnet wird in Ortszeit, gespeichert in UTC.** Das ist Absicht: „jeden Tag um 8" meint acht Uhr vor
Ort, auch nach der Umstellung auf Sommerzeit — sonst verschöbe sie jeden Termin um eine Stunde.

Beispiel: `d20200101080001` = täglich um 08:00, gerechnet ab dem 01.01.2020. Ein angehängtes `t` bedeutet
„der erste Lauf sofort" und greift genau einmal — nämlich solange der Zeitplan noch nie gelaufen ist.
Damit lässt sich „soll beim Hochfahren einmal durchlaufen" abbilden, ohne dass daraus Dauerfeuer wird.

Das Muster ist ein **Maschinenformat**; niemand tippt so etwas von Hand. Im Knoten-Editor steht deshalb
eine Prüfung mit Klartext-Meldung dahinter — sie fängt nicht nur unlesbare Muster ab, sondern auch solche,
die formal stimmen und trotzdem nie zutreffen (der 30. Februar). Ein zusammenklickbarer Muster-Designer
ist in Arbeit.

---

## 30. Nachrichten-Empfang am Schritt (opt-in, kein Schema-Change)

Eine laufende Aufgabe liess sich bisher nur über eine **Frist** unterbrechen (`BoundaryTimerNode`), nicht
durch ein Ereignis. „Der Kunde storniert, während die Prüfung offen ist" war deshalb nicht modellierbar:
der Empfänger hätte an einem Wartepunkt stehen müssen — und genau das tut er nicht, es wird ja gearbeitet.

Neu gibt es dafür den `BoundaryMessageNode`. Er hängt wie der Fristen-Timer an einem Schritt, an dem ein
Token parkt (dieselbe Regel, dieselbe Quelle: `BoundaryTimerNode.CanHost`), und feuert, wenn dort eine
Nachricht eintrifft:

- **nicht unterbrechend** (Vorgabe): löst einen Nebenpfad mit einer Kopie des Variablen-Stands aus, der
  Hauptfluss arbeitet unverändert weiter;
- **unterbrechend**: das Haupt-Token nimmt die Kante, der Schritt gilt als abgebrochen, eine wartende
  Aufgabe verschwindet aus der Arbeitsliste.

**Ein Unterschied zum Fristen-Timer, der in der Modellierung zählt:** ein nicht unterbrechender Empfang
bleibt nach dem Feuern **scharf** und löst wieder aus. Eine Nachricht kann beliebig oft kommen („der Kunde
fragt erneut nach"), und der Schritt soll nach der ersten nicht taub werden — die Fristenliste eines Timers
läuft dagegen einmal durch. `CountVariable` zählt die Auslösungen mit, im Scope des Nebenpfads.

Wohin die **Nutzdaten** der Nachricht fliessen, hängt an derselben Unterscheidung: beim Nebenpfad in dessen
Kopie (was dort entsteht, verstellt den Hauptfluss nicht), beim Abbruch in den Hauptfluss — er läuft
weiter, und der Grund des Abbruchs wird dort gebraucht.

Kein Schema-Change: der Knoten lebt im Definitions-JSON, und die Token-Felder (`BoundaryOwnerTokenId`,
`BoundaryIteration`) gibt es seit dem Fristen-Timer. Der Empfang bekommt beim Parken ein eigenes wartendes
Token — damit findet ihn die gewöhnliche Zustellung von selbst, und die Regeln, wen eine Nachricht
erreicht (Korrelation, Nachricht gegen Rundruf), gelten unverändert auch hier.

---

## 31. Vorgänge anhalten und fortsetzen — **Pflicht-Migration (3 Spalten)**

Ein laufender Vorgang liess sich bisher nur **abbrechen**. Neu lässt er sich **anhalten**: kein Runner
treibt ihn mehr voran, er bleibt stehen, wo er steht. In der Instanz-Übersicht steht ein Knopf dafür
(`Workflow.Operate`), und beim Anhalten fragt eine kleine Maske nach dem **Grund** — ein angehaltener
Vorgang ohne Begründung ist von einem hängenden nicht zu unterscheiden.

**Was weiterläuft, ist der wichtigere Teil:** Nachrichten und Signale kommen weiterhin an und machen
Tokens aktiv, Fristen bleiben gesetzt und werden fällig. Nur *ausgeführt* wird nichts. Die umgekehrte
Auslegung — nichts mehr annehmen — klingt gründlicher, verlöre aber genau die Ereignisse, die während der
Pause eintreffen. Beim Fortsetzen läuft alles los, was sich angesammelt hat.

**Umgesetzt als eigenes Feld, nicht als weiterer `WorkflowStatus`-Wert.** Der Status trägt den
Lebenszyklus und wird im Vortrieb ständig auf „läuft" zurückgesetzt — ein Status-Wert wäre dort still
wieder aufgehoben worden. Eine angehaltene Instanz behält deshalb ihren Status und trägt das Kennzeichen
daneben; die Übersicht zeigt beides.

Eine **gescheiterte** Instanz lässt sich ausdrücklich anhalten: sie ist nicht beendet, sondern hängt — und
ist damit genau der Fall, in dem man sie aus dem Aufgriff nehmen will, bis jemand hingesehen hat. Eine
abgeschlossene oder abgebrochene dagegen nicht.

Migration: `SuspendAndFaultCode` (SQL Server und PostgreSQL, Snapshot geprüft) — legt
`WorkflowInstances.Suspended`, `SuspendedReason` und `FaultCode` (§32) an und ersetzt den Index
`IX_WorkflowInstances_Status_Priority` durch `IX_WorkflowInstances_Status_Suspended_Priority`. Die Spalte
steht mit im Index, weil **jede** Aufgriffs-Abfrage danach filtert.

---

## 32. Fehler-Code: nach der Fehlerart verzweigen statt nach dem Text

Ein gescheiterter Subworkflow gab dem Aufrufer bisher nur eine **Meldung** mit. Wer danach verzweigen
wollte, musste sie parsen — und der Ablauf hing damit an einer Formulierung, die jederzeit jemand
umschreibt oder übersetzt.

Neu gibt es neben der Meldung einen **Code**: einen kurzen, stabilen Schlüssel der Fehler*art*.

- Eine Aktivität meldet ihn mit `ctx.Fail(message, code)` — z.B. `Fail("Kreditlinie erschöpft",
  "CreditDenied")`. Die bisherige Form `Fail(message)` bleibt unverändert gültig.
- Am **Aktivitäts**- und am **Subworkflow-Aufruf**-Knoten gibt es dafür das neue Feld *Error code →
  variable* (neben *Error message → variable*).
- Ohne Fehler-Ausgang landet der Code am Fault der Instanz (`FaultCode`) — **und genau darüber kommt die
  Fehlerart aus einem Subworkflow heraus**: das Kind faultet mit Code, der Aufrufer liest ihn über sein
  *Error code → variable* und verzweigt am XOR-Gateway darauf.

Eine **abgestürzte** Aktivität lässt den Code leer — sie hat keine Fehlerart gemeldet und behauptet auch
keine. Der Code wird bei jedem Fehlerdurchlauf gesetzt, auch auf leer: sonst stünde beim zweiten Anlauf
noch der Code des ersten in der Variable, und die Verzweigung folgte einem Fehler, den es nicht mehr gibt.
`RetryFaulted` räumt ihn mit dem Fault zusammen ab.

Additiv, kein Breaking Change; Spalte `FaultCode` kommt mit der Migration aus §31.

---

## 33. Kommentare am Vorgang — **Pflicht-Migration (1 Tabelle)**

Eine Rückfrage („warum wurde das abgelehnt?"), ein Vermerk, eine Begründung: dafür gab es bisher keinen
Ort. Neu hat jeder Vorgang einen **Gesprächsfaden**, sichtbar und beschreibbar unter der Aufgaben-Maske
(aufklappbar; steht schon etwas drin, klappt er von selbst auf).

**Der Faden hängt am Vorgang, nicht an der Aufgabe** — an der Aufgabe steht nur nachrichtlich, aus welchem
Schritt heraus ein Kommentar kam. Das ist der Punkt: eine Aufgabe verschwindet mit ihrem Abschluss, und wer
später fragt, warum so entschieden wurde, sucht am Vorgang. Gezeigt wird deshalb immer der ganze Faden, auch
was an längst erledigten Schritten entstanden ist.

Es genügt `Workflow.Tasks`; wer die Aufgabe bearbeiten darf, darf kommentieren. Der Vorgang wird vor dem
Schreiben im **eigenen Mandanten** nachgewiesen — eine erratene Instanz-Id genügt nicht.

**Die Engine kennt Kommentare nicht** (wie schon die weiche Sperre): ein Kommentar ist kein Prozess-Zustand,
kein Ablauf hängt von ihm ab, keine Bedingung liest ihn. Wäre er Teil der Instanz, reiste er durch jeden
Zweig-Commit und müsste bei jedem Versionskonflikt mitgeführt werden — für etwas, das niemand auswertet.

Migration: `WorkflowComments` (beide Provider) — neue Tabelle mit Fremdschlüssel auf `WorkflowInstances`
(kaskadierend) und Index auf `(InstanceId, CreatedUtc)`.

**Anhänge sind bewusst nicht dabei.** Dateien brauchen den Datei-Handler samt Ablage, Grössengrenzen und
eigenen Berechtigungen; das gehört nicht als Anhängsel an die Kommentare, sondern ist ein eigener Schritt.

---

## 34. Nachbereitungs-Haken für eigene Aufgaben-Masken (opt-in, kein Schema-Change)

Aus dem MLM beantragt und umgesetzt. `IUserTaskView.ResolveActivityAsync` läuft **vor** dem Abschluss —
wer dort Fachdaten schreibt, schreibt sie auch dann, wenn der Abschluss anschliessend scheitert
(Versionskonflikt, „war schon erledigt") oder der Benutzer den Dialog schliesst, und muss die Doublette
danach selbst wieder einfangen.

Neu gibt es `PostResolveActivityAsync(UserTaskCompletionResult result)` — gerufen, **nachdem** feststeht,
was der Abschluss bewirkt hat.

- **Als Default-Interface-Methode**, nicht als Pflichtpunkt: der Vertrag wird beim Übersetzen erzwungen,
  ein weiterer Pflicht-Member bräche jede bestehende Maske. Wer ihn nicht braucht, merkt nichts.
- **Das Ergebnis geht mit** und ist nicht zu ignorieren: bei `AlreadyCompleted` hat jemand anderes
  abgeschlossen, und die Maske darf dann nicht auch noch schreiben.
- **Ein Scheitern hält nichts auf**, wird dem Benutzer aber angezeigt und bleibt stehen, bis er es
  wegklickt (die Aufgabe ist erledigt, der Prozess läuft weiter — das ist nicht mehr rückgängig zu
  machen). Geschluckt tauschte man eine sichtbare Doublette gegen eine unsichtbare Lücke.

Gerufen wird am **einen** Abschlussweg (`UserTaskDialog.CompleteAsync`) und **vor** dem Umhängen im
geführten Ablauf — danach zeigt der Mantel auf eine andere Maske oder auf gar keine.

**Was der Haken nicht ist:** ein Ersatz für eine eigene Aktivität im Prozess. Wenn ein späterer Schritt die
Daten liest oder eine Verzweigung davon abhängt, gehört das Schreiben in den Prozess — nur dort greifen
dessen Wiederholung und Fehlerbehandlung.

---

## 35. Muster-Designer für Zeitpläne (opt-in, kein Schema-Change)

Das Zeitplan-Muster aus §29.4 ist ein Maschinenformat. Neu steht im Start-Knoten-Editor ein Kalender-Knopf
am Feld, der es **zusammenklicken** lässt: Periode, Anker, Wochentage/Monatstage/Monate als Chips (der
**letzte Tag des Monats** ausdrücklich als eigene Auswahl — das, was Cron nicht kann), Takt, das
„sofort"-Kennzeichen, dazu eine Vorschau der nächsten Termine in Ortszeit. Das Textfeld bleibt daneben:
wer das Format kennt, tippt schneller, und ein kopiertes Muster lässt sich einfügen.

Zerlegt und zusammengesetzt wird über `ITVComponents.Scheduling.SchedulePattern` — **dieselbe Quelle wie
die Auswertung**, damit Editor und Laufzeit nicht auseinanderlaufen.

**Ein Nebeneffekt, den man kennen muss:** dabei ist aufgefallen, dass der Muster-Regex **nicht verankert**
ist. `Regex.Match` greift deshalb den kürzesten passenden Anfang und lässt den Rest liegen — ein Muster mit
vertauschten Teilen (etwa der Takt vor den Wochentagen) wurde bisher klaglos als ein anderes, kürzeres
gelesen, und der Plan lief zu einer anderen Zeit, als dastand. Die Zerlegung verankert jetzt selbst, und
`ScheduleEvaluator.TryValidate` prüft das mit. **Folge:** steht in einer bestehenden Definition ein solches
halb gelesenes Muster, meldet der Validator es künftig als Fehler. Das ist richtig — es tut heute schon
etwas anderes als beabsichtigt —, kann eine Definition aber beim nächsten Speichern als fehlerhaft
markieren.

---

## 36. Anhänge am Vorgang — **Pflicht-Migration (2 Tabellen)**

Der Gesprächsfaden aus §33 nimmt jetzt auch **Dateien** auf: hochladen, herunterladen, den eigenen wieder
entfernen. Sichtbar im selben aufklappbaren Bereich unter der Aufgaben-Maske.

**Nicht über den `IFileHandler` des Toolkits.** Dessen Vertrag ist auf den Upload-*Endpunkt*
zugeschnitten — er nimmt eine Datei entgegen und verarbeitet sie, gibt aber **keine Kennung zurück**, mit
der sie sich später wieder lesen liesse. Genau die braucht ein Anhang. Stattdessen dasselbe Muster wie im
Hilfesystem: eine schmale Ablage-Abstraktion (`IWorkflowAttachmentStore`) mit eingebauter Umsetzung in der
Datenbank. Wer seine Dateien woanders haben will (Dateisystem, Objektspeicher), registriert eine eigene
Umsetzung — Beschreibung und Oberfläche bleiben, wie sie sind.

**Beschreibung und Inhalt liegen getrennt** (`WorkflowAttachments` / `WorkflowAttachmentBlobs`): eine Liste
von Anhängen zeigt Namen und Grössen und soll dabei garantiert keine Dateien aus der Datenbank ziehen.

- **Grösse:** `WorkflowViewsOptions.MaxAttachmentBytes`, vorbelegt 10 MB. **0 oder kleiner schaltet Anhänge
  ab** — dann erscheint auch kein Knopf dafür.
- **Löschen nur den eigenen.** Fremde Belege aus einem Vorgang zu entfernen ist eine andere Handlung als
  den eigenen Fehlgriff zu korrigieren; dafür gibt es hier bewusst keinen Weg.
- Es genügt `Workflow.Tasks`; Vorgang und Mandant werden vor jedem Zugriff nachgewiesen.

Migration: `WorkflowAttachments` (beide Provider) — zwei Tabellen, Fremdschlüssel der Beschreibung auf
`WorkflowInstances` (kaskadierend), Index auf `(InstanceId, CreatedUtc)`. Die Blob-Tabelle hat bewusst
**keinen** Fremdschlüssel: die Ablage ist austauschbar, und die eingebaute soll nicht die einzig mögliche
zementieren.

---

## 37. Zentrale Abläufe, die ein Mandant für sich aktiviert — **Pflicht-Migration (1 Tabelle + Datenumzug)**

Bisher gehörte ein Auslöser dem Mandanten seiner Definition, und öffentliche Definitionen lösten
bewusst gar nicht aus. Jetzt gibt es die **Aktivierung**: ein zentral gepflegter Zeitplan (das Beispiel
ist ein Zahlungslauf zum Monatsende) wird einmal modelliert, und jeder Mandant hakt ihn für sich an.

**Der Kern ist ein Schnitt: der Lauf-Zustand gehört zur Aktivierung, nicht zum Zeitplan.** Fahren drei
Mandanten denselben zentralen Plan, hat jeder seinen eigenen letzten Lauf und seinen eigenen nächsten
Termin — eine gemeinsame Zeile kann das nicht tragen. `NextDueUtc`, `LastRunUtc`, `LastInstanceId` und
der Anspruch ziehen deshalb von `WorkflowStartTriggers` nach `WorkflowStartTriggerActivations` um.

### 37.1 Warum die Aktivierung nicht am `TriggerKey` hängt

Die Auslöser-Zeilen sind **abgeleitete** Daten: bei jedem Speichern einer Definition werden sie
weggeräumt und neu eingefügt. Der `TriggerKey` ist danach ein anderer. Eine Aktivierung, die darauf
zeigte, hinge nach der ersten Korrektur an der zentralen Definition im Leeren — und zwar **ohne
Fehlermeldung**: die Verknüpfung fände nichts, der Zeitplan liefe einfach nicht mehr. Bei einem
Monatslauf fällt das frühestens vier Wochen später auf.

Sie hängt deshalb an der fachlichen Identität: `(OwnerTenantId, DefinitionId, NodeId, Kind)` plus dem
aktivierenden `TenantId`. `OwnerTenantId` gehört zwingend dazu — eine öffentliche und eine
mandanteneigene Definition dürfen dieselbe fachliche Id tragen.

### 37.2 Was ihr am Modell einstellt

Am **Start-Knoten** (im Designer):

| Feld | Bedeutung |
|---|---|
| `AllowLocalActivation` | Ist dieser Einstieg zur Übernahme gedacht? Ohne das Kennzeichen erscheint er in keiner Auswahl. |
| `AllowReschedule` | Darf der Mandant ein eigenes Muster setzen („ich will ihn, aber am 25.")? |
| `AllowOwnVariables` | Darf er eigene Startwerte setzen? |
| `AllowTenantlessStart` | Nur Nachrichten-Start — siehe 37.4. |

An der **Definition** (nur Sysadmin):

| Feld | Bedeutung |
|---|---|
| `RequiredFeature` | Welches Feature der Mandant aktiviert haben muss, um sie zu verwenden. |
| `RequiredPermission` | Welche Berechtigung ein Benutzer zum Übernehmen und Starten von Hand braucht. |

**Die beiden werden unterschiedlich oft geprüft, und das ist der Punkt:** die Permission hängt an einem
Benutzer, und der Runner hat keinen — sie gatet also das Anhaken und den Start von Hand. Das Feature
hängt am Mandanten und wird **bei jedem Feuern** nachgeprüft. Ohne das liefe der Zahlungslauf beim
Mandanten weiter, dessen Abonnement letzten Monat ausgelaufen ist.

Fehlt das Feature beim Feuern, wird **übersprungen und protokolliert, die Fälligkeit aber trotzdem
fortgeschrieben** — die Aktivierung bleibt angehakt. Nach einem kurzen Aussetzer läuft der Plan von
selbst weiter; müsste ihn jemand von Hand wieder anhaken, merkte das niemand.

Verdrahtet wird das über `IWorkflowTenantFeatureGate` am `WorkflowEngine`-Konstruktor. **Ohne
Verdrahtung erlaubt das Gate alles** — das Verhalten ist dann exakt wie vorher.

### 37.3 Was sich am Speichern ändert

- Eine **mandanteneigene** Definition bekommt ihre eine Aktivierung automatisch. Für euch ändert sich
  dadurch nichts.
- Eine **öffentliche** Definition bekommt jetzt sehr wohl Auslöser-Zeilen (vorher gar keine). Sie feuert
  trotzdem für niemanden, solange kein Mandant angehakt hat: der Auslöser ist die Deklaration, die
  Aktivierung ist die Zusage.
- Wird ein Start-Knoten umbenannt oder entfernt, bleibt die Aktivierung als **Waise** stehen und wird nie
  aufgegriffen. Sie wird nicht gelöscht (die Zustimmung soll erhalten sein, falls der Knoten
  zurückkommt), aber das Speichern **protokolliert mit Warnung**, welche Übernahmen ab jetzt ins Leere
  laufen.
- Ändert sich das **zentrale Muster**, wird der Lauf-Zustand der betroffenen Aktivierungen zurückgesetzt
  (ein umgeschriebener Zeitplan ist ein anderer Plan, und sein erster Lauf gehört ihm). Wer ein eigenes
  Muster setzen darf und gesetzt hat, bleibt unberührt.

### 37.4 Nachrichten tragen jetzt einen Ursprungs-Mandanten — **Verhaltensänderung**

Das ist der Teil, der bestehende Installationen betreffen kann. **Bisher kannte eine Nachricht überhaupt
keinen Mandanten:** `DeliverSignal` nahm Name, Korrelationsschlüssel und Nutzdaten, und der Start lief
anschliessend im Mandanten der jeweiligen Definition. Haben hundert Mandanten je ihre eigene Definition
auf `OrderReceived`, eröffnete **eine** mandantenlose Nachricht hundert Vorgänge. Diese Flanke gab es
schon vorher — sie wird jetzt geschlossen.

Neue Regel:

- **Ursprungs-Mandant gesetzt** → es feuern nur die Auslöser bzw. Aktivierungen *dieses* Mandanten.
- **Kein Ursprungs-Mandant** → es feuert nur, was `AllowTenantlessStart` am Start-Knoten ausdrücklich
  erlaubt.

Der Ursprung wird aufgelöst: ausdrücklich übergebener Wert → Mandant der sendenden Instanz (die Outbox
führt ihn bereits) → `WorkflowExecutionScope`. **Aus dem Web setzt niemand den Ausführungs-Kontext** —
dort füllt ihn die Fassade aus dem Mandanten der Anfrage.

`AllowTenantlessStart` hat **nichts** mit `BroadcastSignal` zu tun: ein Rundruf aus der Instanz eines
Mandanten trägt sehr wohl einen Ursprung und löst nur dort aus. Es geht ausschliesslich um das *Fehlen*
des Ursprungs.

**Prüft euren Host-Code:** wer heute `DeliverSignal`/`BroadcastSignal` ohne Mandanten-Kontext aufruft und
sich darauf verlässt, dass etwas anläuft, startet danach nichts mehr. Der Fall wird ausdrücklich
protokolliert (mit den Namen der Auslöser, die nur an dieser Regel gescheitert sind) — er geht also nicht
als „auf den Namen hört halt niemand" durch. Abhilfe: den Ursprung mitgeben (`originTenantId`, neuer
optionaler Parameter) oder das Kennzeichen setzen.

Die Zustellung an **wartende** Instanzen ist unverändert. Es geht ausschliesslich um das Entstehen neuer
Vorgänge.

**Im Ein-Mandanten-Betrieb ändert sich nichts:** dort trägt alles `NULL`, Ursprung und Aktivierung fallen
zusammen, und die Regel greift von selbst nicht.

### 37.5 Migration

**Der Regelweg ist die mitgelieferte Migration** — wie in §29 und aus demselben Grund: der
`WorkflowContext` hat gepflegte Migrationsprojekte, und der Snapshot ist geprüft (die erzeugte Migration
berührt ausschliesslich `WorkflowStartTriggers` und die neue Tabelle, keine Fremd-Änderungen).

```
dotnet ef database update -p ITVComponents.Workflow.EntityFramework.SqlServer   -s <euer Host>
dotnet ef database update -p ITVComponents.Workflow.EntityFramework.PostgreSql  -s <euer Host>
```

Migration: `20260819131232_TriggerActivations` (SQL Server) bzw. `20260819131244_TriggerActivations`
(PostgreSQL).

**Diese Migration bewegt Daten, nicht nur Schema.** Sie legt die Tabelle an, zieht für jeden bestehenden
Auslöser seinen Lauf-Zustand in genau eine Aktivierung um und lässt **erst danach** die alten Spalten
fallen. Das ist keine Kosmetik: `LastRunUtc` muss mitkommen, sonst gilt hinterher jeder Plan als „noch
nie gelaufen" und jedes Muster mit `t`-Kennzeichen läuft beim ersten Poll los. Auch das `Down` holt den
Stand zurück, bevor die Tabelle fällt.

> **Nicht neu scaffolden.** Beide Migrationen sind von Hand nachbearbeitet. Das Gerüst hatte zwei Dinge
> falsch: es deutete `LeaseOwner` → `RequiredPermission` und `LastInstanceId` → `RequiredFeature` als
> **Umbenennung** (gleicher Typ, gleiche Tabelle — für den Vergleich zweier Schemata nicht
> unterscheidbar), womit Runner-Kennungen als Berechtigungsnamen und alte Instanz-Ids als Feature-Namen
> in der Tabelle stünden; und es liess den Datenumzug ganz weg, weil es die Absicht dahinter nicht kennt.
> Ein `migrations add` auf denselben Stand erzeugt wieder diese Fassung.

Auf PostgreSQL wird der eindeutige Index bewusst als rohes SQL angelegt: er braucht
`NULLS NOT DISTINCT`. PostgreSQL behandelt `NULL`s im eindeutigen Index standardmässig als
**verschieden** — ohne den Zusatz wäre der Schutz für öffentliche Auslöser (Besitzer `NULL`) und für den
mandantenfreien Betrieb stillschweigend wirkungslos. Auf SQL Server zählen `NULL`s dort als gleich, dafür
darf der Index **keinen Filter** bekommen (sonst hängt der Server von selbst ein
`WHERE ... IS NOT NULL` an und nimmt ausgerechnet die öffentlichen Zeilen von der Prüfung aus).

#### Gleichwertige Handarbeit

Für Installationen, die kein `database update` fahren. Reihenfolge einhalten — **erst umziehen, dann die
alten Spalten fallen lassen**, sonst ist der Lauf-Zustand weg.

```sql
-- 1) Neue Spalten am Auslöser (denormalisiert aus der Definition bzw. dem Start-Knoten)
ALTER TABLE WorkflowStartTriggers ADD IsPublic bit NOT NULL DEFAULT 0;
ALTER TABLE WorkflowStartTriggers ADD RequiredFeature nvarchar(max) NULL;
ALTER TABLE WorkflowStartTriggers ADD RequiredPermission nvarchar(max) NULL;
ALTER TABLE WorkflowStartTriggers ADD AllowLocalActivation bit NOT NULL DEFAULT 0;
ALTER TABLE WorkflowStartTriggers ADD AllowTenantlessStart bit NOT NULL DEFAULT 0;
ALTER TABLE WorkflowStartTriggers ADD AllowReschedule bit NOT NULL DEFAULT 0;
ALTER TABLE WorkflowStartTriggers ADD AllowOwnVariables bit NOT NULL DEFAULT 0;
GO

-- 2) Die Aktivierungstabelle
CREATE TABLE WorkflowStartTriggerActivations (
    ActivationKey         int IDENTITY(1,1) NOT NULL,
    OwnerTenantId         nvarchar(450) NULL,
    DefinitionId          nvarchar(450) NULL,
    NodeId                nvarchar(450) NULL,
    Kind                  int NOT NULL,
    TenantId              nvarchar(450) NULL,
    Enabled               bit NOT NULL,
    PatternOverride       nvarchar(max) NULL,
    VariablesJsonOverride nvarchar(max) NULL,
    NextDueUtc            datetime2 NULL,
    LastRunUtc            datetime2 NULL,
    LastInstanceId        nvarchar(max) NULL,
    LeaseOwner            nvarchar(max) NULL,
    LeaseUntilUtc         datetime2 NULL,
    ActivatedBy           nvarchar(max) NULL,
    ActivatedUtc          datetime2 NOT NULL,
    CONSTRAINT PK_WorkflowStartTriggerActivations PRIMARY KEY (ActivationKey)
);
GO

-- Der eindeutige Index über die fachliche Identität.
-- OHNE gefilterten Index: SQL Server hängt sonst von selbst ein "WHERE ... IS NOT NULL" an und nähme
-- ausgerechnet die öffentlichen Auslöser von der Prüfung aus - also genau den Fall, um den es geht.
-- Die Index-NAMEN sind exakt die der Migration. Wer sie anders wählt, bekommt eine Datenbank, die zwar
-- funktioniert, in der eine spätere Migration ihren Index aber nicht wiederfindet.
CREATE UNIQUE INDEX IX_WorkflowStartTriggerActivations_OwnerTenantId_DefinitionId_NodeId_Kind_TenantId
    ON WorkflowStartTriggerActivations (OwnerTenantId, DefinitionId, NodeId, Kind, TenantId);
GO

-- Der Aufgriff des Runners.
CREATE INDEX IX_WorkflowStartTriggerActivations_Enabled_NextDueUtc
    ON WorkflowStartTriggerActivations (Enabled, NextDueUtc);
GO

-- 3) Datenumzug: für JEDEN bestehenden Auslöser genau EINE Aktivierung, Lauf-Zustand 1:1.
--    LastRunUtc MUSS mit - sonst greift bei jedem laufenden Zeitplan mit "sofort"-Kennzeichen
--    das "noch nie gelaufen" ein zweites Mal, und alles läuft beim ersten Poll sofort los.
INSERT INTO WorkflowStartTriggerActivations
    (OwnerTenantId, DefinitionId, NodeId, Kind, TenantId, Enabled,
     NextDueUtc, LastRunUtc, LastInstanceId, LeaseOwner, LeaseUntilUtc, ActivatedBy, ActivatedUtc)
SELECT t.TenantId, t.DefinitionId, t.NodeId, t.Kind, t.TenantId, 1,
       t.NextDueUtc, t.LastRunUtc, t.LastInstanceId, t.LeaseOwner, t.LeaseUntilUtc,
       '(migriert)', SYSUTCDATETIME()
FROM WorkflowStartTriggers t;
GO

-- 4) ERST JETZT die alten Spalten und den alten Index fallen lassen.
DROP INDEX IX_WorkflowStartTriggers_Kind_NextDueUtc ON WorkflowStartTriggers;
ALTER TABLE WorkflowStartTriggers DROP COLUMN NextDueUtc, LastRunUtc, LastInstanceId,
                                              LeaseOwner, LeaseUntilUtc;
GO

-- 5) IsPublic für bestehende Zeilen aus der Definition nachziehen.
--    Bis PRE185 bekamen öffentliche Definitionen gar keine Auslöser - es sollte also nichts zu tun
--    geben. Der Abgleich steht hier, damit man sich darauf nicht verlassen muss.
UPDATE t SET t.IsPublic = 1
FROM WorkflowStartTriggers t
JOIN WorkflowDefinitions d ON d.DefinitionKey = t.DefinitionKey
WHERE d.TenantId IS NULL;
GO
```

**PostgreSQL:** identisch, aber der eindeutige Index braucht `NULLS NOT DISTINCT` — sonst gelten die
`NULL`-Werte als verschieden und der Schutz ist stillschweigend wirkungslos (dieselbe Falle wie beim
eindeutigen Index der Definitionen):

```sql
-- Der Name ist auf 63 Zeichen gekürzt, samt Tilde - genau so vergibt ihn das Migrations-Gerüst, und
-- genau so muss er bleiben, damit beide Wege dieselbe Datenbank ergeben.
CREATE UNIQUE INDEX "IX_WorkflowStartTriggerActivations_OwnerTenantId_DefinitionId_~"
    ON "WorkflowStartTriggerActivations"
    ("OwnerTenantId", "DefinitionId", "NodeId", "Kind", "TenantId") NULLS NOT DISTINCT;
```

Der Name des in Schritt 4 fallengelassenen Index kann bei euch abweichen — vorher nachsehen
(`sp_helpindex 'WorkflowStartTriggers'`).

### 37.6 Prüfen nach dem Deployment

1. `SELECT COUNT(*) FROM WorkflowStartTriggerActivations` == `SELECT COUNT(*) FROM WorkflowStartTriggers`
   (vor dem Umbau gemessen).
2. Ein bestehender Zeitplan läuft zu seinem gewohnten Termin — **nicht** sofort beim ersten Poll. Läuft
   er sofort, ist `LastRunUtc` beim Umzug nicht mitgekommen.
3. Im Log nach `laesst … Einstieg(e) NICHT anlaufen` suchen: das sind die Host-Aufrufe aus 37.4, die
   ihren Ursprungs-Mandanten noch nicht mitgeben.

---

## 38. Passkeys sind ausdrücklich einzuschalten — **Pflicht, wenn ihr Passkeys benutzt**

Betrifft euch direkt: **ohne Handeln verschwindet der Passkey-Abschnitt aus der Kontoverwaltung.**

### 38.1 Was passiert ist

.NET 10 hat `IdentityUserContext` ein `UserPasskeys`-DbSet hinzugefügt, den Entitätstyp dazu aber
**ausdrücklich ausgeschlossen** — Passkeys sind seither opt-in. Die Konvention
`TableNamesFromProperties` lief mit `FlattenHierarchy` über alle DbSet-Eigenschaften, also auch die
geerbten, und hat den Ausschluss überstimmt. Der Typ landete unkonfiguriert im Modell, mit ihm seine
`Data`-Eigenschaft als schlüssellose Entität:

```
The entity type 'IdentityPasskeyData' requires a primary key to be defined.
  at ModelValidator.ValidateNonNullPrimaryKeys
```

Das ist der **Kern**-Validator — jeder Identity-Kontext der Bibliothek scheiterte daran, auf SQL Server
genauso wie auf PostgreSQL, und zwar beim Bauen des Modells: also `dotnet ef` **und** die Laufzeit.
Dass es bei euch lief, lag allein an eurem eigenen Passkey-Block im `ApplicationDbContext`, der die
Entität nachträglich vollständig konfiguriert hat.

Die Konvention respektiert jetzt ausdrückliche Ausschlüsse. Damit ist der Fehler weg — und der
Passkey-Typ standardmässig nicht mehr im Modell, so wie .NET 10 es vorsieht.

> Nur *absichtliche* Ausschlüsse (`Explicit`, `DataAnnotation`) werden übersprungen. Was blosse
> Konvention ausgeschlossen hat, wird weiter benannt wie bisher — die Tabellennamen `Users`, `Roles`,
> `UserClaims` kommen genau aus dieser Konvention und bleiben unverändert.

### 38.2 Was ihr tun müsst

**Erstens: den Passkey-Block behalten und prüfen, dass er vollständig ist.** Er ist ab jetzt die
einzige Stelle, die den Typ ins Modell bringt. Er muss `IdentityUserPasskey<string>` registrieren,
einen Schlüssel setzen — und **etwas über `Data` sagen**. Das ist die wahrscheinlichste
Stolperstelle: ohne Aussage dazu ist `IdentityPasskeyData` wieder eine schlüssellose Entität, und die
Validierung bricht mit derselben Meldung ab. Sinnvoll ist ein komplexer Typ bzw. eine JSON-Spalte,
keine eigene Tabelle.

Prüfbar **ohne Datenbank**:

```
dotnet ef dbcontext info --context ApplicationDbContext
```

Kommt eine Ausgabe mit `Provider name`, stimmt das Modell. Kommt
`IdentityPasskeyData requires a primary key`, fehlt die Aussage über `Data`.

**Zweitens: den Schalter setzen.** Neu in `IdentityUiOptions`, **Standard `false`**:

```json
{ "UsePasskeys": true }
```

Ohne ihn registriert das WebPart den Passkey-Handler nicht, und dann gilt: kein „Mit Passkey
anmelden" auf der Anmeldeseite, kein Eintrag *Passkeys* in der Konto-Navigation, die Seite
`Account/Manage/Passkeys` antwortet „nicht verfügbar", und die zugehörigen Endpunkte lehnen ab.

### 38.3 Warum ein Schalter und keine Erkennung

Naheliegend wäre `UserManager.SupportsUserPasskey` gewesen. Der Wert trägt hier aber nicht: der
EF-Benutzer-Speicher setzt die Passkey-Methoden **unbedingt** um und meldet deshalb auch dann `true`,
wenn der DbContext die Entität gar nicht abbildet. Er beantwortet „kann der Speicher das
grundsätzlich", nicht „ist es hier eingerichtet" — und nur Letzteres entscheidet, ob das Speichern
gelingt. Verlässlich wäre allein ein Blick ins Modell des konkreten DbContext, und den kennen die
Identity-Seiten nicht; sie sehen `SignInManager` und `UserManager`. Also sagt es der Host.

Ausführlich in `Migration-Future_10-MLM-Passkeys.md`.

---

## 39. PostgreSQL für die hierarchische Mandanten-Sicherheit (optional, kein Zwang)

Bis jetzt gab es die Baum-Ausprägung (`CoreIdentityTree`) nur für SQL Server — 17 Datenbank-Objekte in
reinem T-SQL. Ein Umzug auf PostgreSQL war damit blockiert, nicht bloss aufwendig. Das ist erledigt:
die Ausprägung existiert jetzt auch für PostgreSQL, mit eigener Initialmigration.

**Wer bei SQL Server bleibt, muss nichts tun.** Dieser Abschnitt ist für den Fall, dass ihr wechselt.

### 39.1 Was zu konfigurieren ist

Im WebPart `…TenantSecurity.PostgreSql` dieselben Angaben wie bisher auf SQL Server —
`Identity = CoreIdentity`, `Strategy = Tree` —, dazu die Verbindungszeichenfolge. Der Fall
`(CoreIdentity, Tree)` ist dort neu; vorher kannte die PostgreSQL-Fassung nur die flache Variante.

### 39.2 Was beim Einspielen zu beachten ist

1. Die Initialmigration legt das Schema an (75 Tabellen).
2. Danach braucht es — wie auf SQL Server auch — eine Migration, die
   `PostgreSqlColumnsSyntaxHelper.ConfigureViews(migrationBuilder)` aufruft. Sie legt 5 Views, 10
   Funktionen und den Rekursions-Wächter an und ist **wiederholbar**: alle Objekte werden vorher
   weggeräumt.
3. **Euer eigener `ApplicationDbContext` ist damit nicht erledigt.** Die Bibliothek bringt nur ihre
   eigenen Migrationen mit; für euren Kontext braucht es einen PostgreSQL-Migrationsstand aus eurem
   Repo.

### 39.3 Zwei Verhaltensunterschiede, die ihr kennen solltet

**Der Zyklen-Abbruch meldet sich anders.** SQL Server bricht eine Rekursion nach 100 Ebenen mit
Fehler 530 ab. PostgreSQL kennt keine solche Grenze — dieselbe Abfrage liefe endlos. Nachgebaut wurde
das mit einer Wächter-Funktion, bewusst **nicht** mit der `CYCLE`-Klausel: die bricht *still* ab und
liefert ein Teilergebnis, und bei einer Rechte-Abfrage ist das die schlechtere Sorte Fehler — jemand
arbeitet mit zu wenig Rechten weiter, und niemand merkt es. Die Meldung nennt zusätzlich das Objekt:

```
ERROR: Mehr als 100 Rekursionsschritte in UpwardsTenantTree - die Hierarchie ist tiefer als
       zulaessig oder enthaelt einen Zyklus. (Ebene 102, der Anker zaehlt nicht als Schritt.)
                                                                                [SQLSTATE 54001]
```

Wer heute auf Fehler 530 prüft, muss das anpassen. Die Grenze liegt auf beiden Datenbanken an
derselben Stelle (nachgemessen: eine Kette von 101 Mandanten trägt, 102 bricht ab) — gezählt werden
Rekursions**schritte**, und der Anker liefert Ebene 1, ohne einen gebraucht zu haben.

**`GetChildTenantsWithPermsProc` ist dort eine Funktion, keine Prozedur** — PostgreSQL kennt keine
Prozedur, die eine Ergebnismenge liefert. Für den Toolkit-Code ist das unsichtbar (der Zugriff läuft
über das Methoden-Verzeichnis). Wer die Prozedur aus eigenem SQL aufruft, schreibt dort
`select * from "GetChildTenantsWithPermsProc"(…)` statt `exec`. Nebenbei kann die PostgreSQL-Fassung
dadurch mehr: sie lässt sich in eine Abfrage einbetten, was auf SQL Server am Verbot geschachtelter
`INSERT … EXEC` scheitert.

### 39.4 Was geprüft ist — und was nicht

Geprüft: dieselbe Hierarchie auf beiden Providern, dieselben Abfragen, Ergebnisse **Zeile für Zeile**
verglichen — 95 Zeilen, kein Unterschied. Darin enthalten sind die heiklen Fälle: mandanteninterne
Weitergabe von Rollen, eine Berechtigung, die nur über diese Weitergabe erreichbar ist, Gleichstände
auf derselben Ebene, ein Benutzer in der Mitte des Baums, Verzweigungen. Einzelheiten in
`Audit-PostgreSQL-Luecken.md`.

**Inzwischen auch geprüft: das Laufzeitverhalten unter Last.** 10 000 Mandanten mit einer Kette bis
Tiefe 100, beide Provider, zehn Messpunkte. Der Verdacht hat sich bestätigt — und hat einen konkreten
Grund: PostgreSQL schiebt einen Filter nicht in eine rekursive Sicht. `UpwardsTenantTree` wurde bei
jedem Zugriff komplett gebaut (509 950 Zeilen) und erst danach gefiltert; der Weg, den *jede* Anfrage
in einem Kind-Mandanten geht, kostete dadurch 270 ms statt unter 1 ms.

**Behoben.** Die Rekursion sitzt jetzt in einer Funktion mit dem Blatt als Parameter, die Sicht ist ein
flacher `LATERAL`-Aufruf darauf — damit greift der Filter im Anker. Gemessen: 270 ms → 1 ms;
Plugin-Auflösung 786 ms → 1,4 ms; der Rollen-Baum nach unten und die Kind-Mandanten-Abfrage nebenbei
um Faktor 3 schneller und damit **vor** SQL Server. Der Preis ist ein Durchlauf ohne Filter (739 statt
286 ms), den es im Toolkit-Code nicht gibt.

**Für euch heisst das:** wenn ihr eine PostgreSQL-Datenbank schon aufgebaut habt, braucht es eine
Migration, die `PostgreSqlColumnsSyntaxHelper.ConfigureViews(migrationBuilder)` erneut ausführt —
sonst bleibt die alte, langsame Sicht stehen. Schema unverändert, Ergebnisse unverändert (der
Gleichheitstest gegen SQL Server läuft nach dem Umbau unverändert durch).

---

## 40. Der Mandanten-Baum wird nicht mehr ganz gebaut — **Pflicht-Migration (`ConfigureViews`), beide Provider**

Kein Schema-Change, keine Vertragsänderung, keine neue Einstellung. Was sich ändert, sind die
Datenbank-Objekte des Mandanten-Baums — und zwar deutlich: bei 10 000 Mandanten fallen die beiden
teuersten Wege von rund **5 Sekunden auf unter 200 ms**.

### 40.1 Was zu tun ist

Eine Migration, die `ConfigureViews(migrationBuilder)` des jeweiligen Providers erneut ausführt
(`SqlColumnsSyntaxHelper` bzw. `PostgreSqlColumnsSyntaxHelper`). Sie ist wiederholbar — jedes Objekt
wird vorher weggeräumt. Ohne sie bleiben die alten Objekte stehen und es ändert sich nichts.

**Das gilt auch für SQL Server**, nicht nur für den PostgreSQL-Weg aus §39.

### 40.2 Woran es lag

Ein Filter auf ein Blatt des Baums kam bisher **nach** der Rekursion zum Zug. Bei 10 000 Mandanten
heisst das: erst 509 950 Zeilen bauen, dann 100 davon behalten.

Wo der Filter als **Konstante** dasteht, zieht SQL Server ihn von sich aus in den Anker der
Rekursion; PostgreSQL nicht — für dessen Planer ist eine rekursive CTE eine Optimierungsgrenze.
Wo er aus einem **Join** kommt — so in den beiden Rollenbaum-Prozeduren, wo der Blickpunkt aus einer
Tabellenvariablen stammt —, gelingt es **keiner** der beiden Datenbanken.

Drei Änderungen, auf beiden Providern dieselben:

1. Der Aufwärtsbaum bekommt das Blatt als Parameter (auf PostgreSQL: Rekursion in eine Funktion, Sicht
   als flacher `LATERAL`-Aufruf; auf SQL Server unnötig, der Planer kann es dort selbst).
2. Der Abwärtsbaum ebenso, und die beiden Rollenbaum-Prozeduren rufen ihn mit dem Blickpunkt als
   Parameter (`CROSS APPLY` bzw. `LATERAL`) statt die Sicht anzujoinen.
3. Die Schlussabfrage der Rollenbaum-Prozeduren **liest den Aufwärtsbaum gar nicht mehr**: die
   Rollen-Rekursion geht je Schritt genau eine Mandanten-Ebene hoch, ihr `level` *ist* der
   `ParentLevel` des Paares — der Join holte nur diesen Wert und zwei Mandantennamen und kostete dafür
   den ganzen Baum.

### 40.3 Was ihr davon merkt

| Weg | SQL Server vorher | nachher | PostgreSQL vorher | nachher |
|---|---|---|---|---|
| Mandantenfilter (läuft bei **jeder** Anfrage in einem Kind-Mandanten) | < 1 ms | < 1 ms | 280 ms | **1 ms** |
| Plugin-Auflösung | 2 ms | 1 ms | 786 ms | **1,9 ms** |
| Rollen-Baum nach unten, von der Wurzel | 5 007 ms | **166 ms** | 4 703 ms | **68 ms** |
| Kind-Mandanten mit Berechtigung | 4 839 ms | **151 ms** | 5 087 ms | **71 ms** |
| Baum vollständig durchlaufen (kommt im Code nicht vor) | 1 950 ms | 1 839 ms | 286 ms | 800 ms |

Die letzte Zeile ist der Preis auf der PostgreSQL-Seite: ein Durchlauf **ohne** Filter ruft die
Funktion je Mandant einmal. Im Toolkit-Code gibt es diesen Fall nicht — alle Lesestellen filtern auf
das Blatt.

### 40.4 Woraufhin das geprüft ist

- Gleichheitstest beider Provider unverändert grün (87 Zeilen Zeichen für Zeichen, dazu die fünf
  Kind-Mandanten-Abfragen).
- **Alt gegen neu**, weil der Vergleich der Provider hier nichts beweist (beide Seiten sind gleich
  geändert): die alte Fassung der Schlussabfrage von Hand nachgebaut und gegen die neue gestellt —
  auf beiden Datenbanken, auf der kleinen Hierarchie **und** auf 10 000 Mandanten, jeweils **null
  Unterschiede**.
- Der Zyklen-Abbruch meldet sich unverändert, auch in der neuen Abwärts-Funktion: Kette 101 trägt,
  102 bricht ab — auf beiden Datenbanken, in beiden Richtungen.

---

## 41. Token-Zeilen sind jetzt mandantengefiltert — **Pflicht-Migration (`TokenTenantBackfill`)**

Bisher hatten nur Definitionen und Instanzen einen Query-Filter. Die **Token-Zeilen** hatten keinen: wer
über `db.Tokens` einstieg — eine Aufgaben-Ansicht, eine Diagnose-Abfrage, eigener Code — sah die Zeilen
**aller** Mandanten. Geschützt war nur der Weg über den Store, weil dessen Suchläufe die gefundenen
Instanzen am Ende durch den (gefilterten) Instanz-Zugriff laden.

Das ist geschlossen: `TokenRow` hat denselben strikten Filter wie die Instanz.

### 41.1 Was zu tun ist — **vor** dem ersten Start mit der neuen Fassung

`dotnet ef database update` für den `WorkflowContext`; die Migration `TokenTenantBackfill` liegt für
**beide Provider** bei. Sie ändert **kein Schema**, sondern trägt nach:

```sql
-- SQL Server
UPDATE t SET t.TenantId = i.TenantId
FROM Tokens t INNER JOIN WorkflowInstances i ON i.Id = t.InstanceId
WHERE t.TenantId IS NULL AND i.TenantId IS NOT NULL;
```

**Warum das nicht optional ist.** Die Spalte `Tokens.TenantId` gibt es seit `UserTasks`; sie kam als
`nullable` ohne Nachtrag, weil sie damals nur die Arbeitsliste bediente — dort fällt eine leere Zelle
nicht auf. Geschrieben wird sie seither bei jedem Speichern einer Instanz, alle laufenden Vorgänge
haben sie also längst. **Ausser den parkenden:** ein Vorgang, der seit damals auf eine Aufgabe, eine
Nachricht oder eine Frist wartet, wurde in der Zwischenzeit nie gespeichert.

Und hier kippt die Fehlerart. Bei Definitionen und Instanzen heisst ein Filterfehler „sieht zu viel".
Bei Tokens heisst er **„sieht nichts"** — und ein Token, das niemand sieht, ist ein Vorgang, der stehen
bleibt, ohne dass es jemandem auffällt.

### 41.2 Was ihr sonst merkt

Nichts, wenn ihr über den Store und die mitgelieferten Ansichten arbeitet. Zwei Punkte für eigenen Code:

- **Eigene Diagnose-Abfragen oder Auswertungen über `db.Tokens`** liefern ab jetzt nur noch die Zeilen
  des aktiven Mandanten. Das ist die Absicht — wer bewusst darüber hinaus lesen will (Betriebs-Sicht,
  Support), setzt `IgnoreQueryFilters()` und trifft die Entscheidung damit sichtbar.
- **Der Runner bleibt filterfrei.** Das war schon Bedingung und ist es jetzt umso mehr: sein Suchlauf
  geht jedem `WorkflowExecutionScope` voraus. Wer einen eigenen Worker betreibt, prüft, dass dessen
  Kontext über den options-only-Weg gebaut wird.

Im Toolkit sind sechs Lesewege ausdrücklich vom Filter ausgenommen, jeder mit Begründung im Code:
das Laden einer Instanz und ihrer Tokens (die Mandanten-Grenze zieht die Instanz — was an ihr hängt,
gehört dazu), das Speichern (was es nicht findet, legt es neu an — und läuft in eine
Schlüsselverletzung), sowie die Runner-Wege `PeekNextTimerDueUtc`, das Stempeln in `ClaimDueTimers`
und `ReleaseLocksOfOwner` (ein Anspruch gehört einem Runner, nicht einem Mandanten).

---

## 42. Konsolidierungs-Runde: was davon euch betrifft

Diese Runde war überwiegend Aufräumen im Toolkit (Doppelspurigkeit zusammengeführt, Dialoge und
Raster-Werkzeugleisten auf gemeinsame Bausteine). **Für euch bleiben davon drei Punkte übrig** — der
Rest ist innen und ändert für euch nichts.

### 42.1 `HasPermission` verliert den Principal — **Pflicht, aber winzig**

```csharp
// vorher
bool HasPermission(ClaimsPrincipal user, params string[] permissions);
Handler.HasPermission(currentUser, "Tenants.Write")

// jetzt
bool HasPermission(params string[] permissions);
Handler.HasPermission("Tenants.Write")
```

Der Parameter wurde in **keiner** der 31 Implementierungen gelesen — die Prüfung lief immer gegen den
aktuellen Berechtigungs-Bereich. Er war damit kein Fehler, aber eine geladene Waffe für den ersten
Aufrufer, der bei Impersonation einen fremden Principal einsetzt und annimmt, er werde beachtet.

**Was ihr tun müsst:** die Aufrufstellen kürzen, und falls ihr einen der `I…AdminHandler`-Verträge
selbst implementiert, dort die Signatur nachziehen. Der Compiler zeigt euch jede Stelle.

```powershell
$src = Get-ChildItem -Recurse -File |
       Where-Object { $_.Extension -in '.cs','.razor' -and $_.FullName -notmatch '\\(obj|bin)\\' }
$src | Select-String -Pattern 'HasPermission\(' | Select-Object Path, LineNumber, Line
$src | Select-String -Pattern ':\s*I[A-Za-z]*AdminHandler\b' | Select-Object Path, LineNumber, Line
```

**Zwei Fallen aus unserem eigenen Durchlauf**, damit sie euch nicht auch erwischen:

- Sucht nach den **Formen**, nicht nach Bezeichnern. Wir hatten nach `user`/`currentUser` gesucht und
  `auth.User` — einen Member-Zugriff — übersehen. Drei Stellen fielen durch; gefunden hat sie der
  Compiler, nicht die Suche.
- **Baut die ganze Solution**, nicht das Projekt, an dem ihr gerade seid. Scheitert ein Projekt, wird
  alles Abhängige gar nicht erst gebaut — die erste Fehlerliste ist nie die vollständige.

### 42.2 Ein gescheiterter Vorgang läuft nicht mehr von selbst weiter — **Verhaltensänderung**

Bisher konnte ein **gefaulteter** Vorgang still weiterlaufen: `Fault()` lässt die übrigen Tokens
absichtlich stehen (der Wiederaufsatz braucht sie), ein Fristen-Timer an einem anderen Zweig blieb
scharf, wurde später fällig — und die Reaktivierung setzte den Vorgang wieder auf `Running`, **ohne den
Fault anzusehen**. Die Fehlermeldung war weg, und entschieden hatte das niemand. Dasselbe galt für ein
eintreffendes Signal, die Ziel-Übernahme und die Rückkehr eines Subworkflows.

**Ab jetzt gilt: einen gescheiterten Vorgang nimmt ausschliesslich ein ausdrücklicher Retry wieder auf**
(`RetryFaulted` / `RetryFaultedBranches`). Jede Abweisung steht im Log.

**Was ihr davon merkt:** Vorgänge, die sich bisher scheinbar „von selbst erholt" haben, bleiben jetzt
gefaultet stehen und warten auf eine Entscheidung. Das ist die Absicht — vorher habt ihr nicht gesehen,
dass überhaupt etwas gescheitert war. **Schaut nach dem Deployment einmal ins Monitoring**, ob dort
Vorgänge stehen, die vorher unbemerkt weitergelaufen sind.

Kein Schema-Change, keine Migration.

### 42.3 Ein neuer Ausgang beim Abschliessen einer Aufgabe

`UserTaskCompletionStatus` hat einen Wert dazubekommen: **`InstanceNotResumable`** — der Vorgang steht
still (gescheitert, abgebrochen oder schon beendet), die Aufgabe wurde deshalb *nicht* abgeschlossen und
die Eingaben nicht gespeichert. Der Wert hängt **hinten** an, die bestehenden behalten ihre Zahl.

Zu unterscheiden von `Faulted`: **dort** ist die Aufgabe erledigt und der Prozess erst danach
gescheitert, **hier** war er es schon vorher.

**Was ihr tun müsst:** nichts, wenn ihr den Ausgang nur über `Success` auswertet. Wertet ihr ihn in
einer **eigenen Aufgaben-Maske** aus (`IUserTaskView`), behandelt den neuen Wert — sonst landet er in
eurem `default`-Zweig und der Benutzer bekommt „gibt es nicht mehr" zu lesen, obwohl es die Aufgabe sehr
wohl noch gibt und sie nach einem Retry wieder funktioniert. Die Meldung dazu liegt als
`InstanceNotResumable` in `WorkflowTaskMessages` (en/de/fr/it).

### 42.4 Zwei Pakete gehören ab jetzt zusammen

Die neuen gemeinsamen Bausteine `EditDialogShell` und `CrudGridToolbar` liegen in
**`ITVComponents.WebCoreToolkit.Blazor.MudBlazor`**, ihre Nutzer in
**`…Blazor.MudBlazor.AdminViews`**. Zieht beide Pakete **zusammen** hoch — sonst findet AdminViews die
Komponenten nicht.

### 42.5 Sichtbar, aber ohne Aufwand

- **Der Speichern-Knopf ist jetzt überall gefüllt** (`Variant.Filled`). Vorher war es die Hälfte der
  Dialoge, die andere Hälfte nicht. 19 Masken sehen dadurch anders aus — das ist gewollt und kein
  Fehler.
- Bei ungültiger Eingabe bleibt es je Maske dabei, ob ein Hinweis erscheint.

### 42.6 Eine Warnung für eure eigenen Registrierungs-Methoden

Falls ihr dem Muster der `Add…`-Erweiterungsmethoden folgt (generische Registrierung, aufgelöst über den
DbContext): **die Bindung der Typparameter läuft über ihren NAMEN, nicht über ihre Position.** Die Namen
sind damit faktisch Vertrag. Wer einen umbenennt, bricht die Verdrahtung — und kein Compiler sagt etwas
dazu, es fällt erst beim Start auf, und zwar daran, dass eine Ansicht fehlt.

Das war bisher zusätzlich **stumm**: der Auflösungsweg lieferte kommentarlos `null`, und der Aufrufer
lief in eine `NullReferenceException`, deren Meldung nichts über die Ursache sagte. Das ist behoben —
ein Fehlschlag nennt jetzt Klasse, Methode, Kontext-Typ und Grund. Wenn bei euch nach dem Update eine
Ansicht fehlt: **ins Log schauen, dort steht es jetzt.**

---

## 43. `PagedResult` und `ListQuery` liegen jetzt an EINER Stelle — **Pflicht, wenn ihr Handler selbst implementiert**

`PagedResult<T>` lag **dreimal** buchstäblich identisch im Repo, `ListQuery` **zweimal** unter zwei Namen.
Beide sind zusammengeführt:

| vorher | jetzt |
|---|---|
| `…AdminViews.TenantSecurityViews.ViewModels.ListQuery` | `ITVComponents.WebCoreToolkit.Blazor.Paging.ListQuery` |
| `…AdminViews.AspNetCoreTenantSecurityUserView.ViewModels.UserListQuery` | dieselbe `ListQuery` |
| `…ViewModels.PagedResult<T>` (2×) und `…WorkflowViews.Common.PagedResult<T>` | `ITVComponents.WebCoreToolkit.Blazor.Paging.PagedResult<T>` |
| `AdminContext` und `UserListContext` | `ITVComponents.WebCoreToolkit.Blazor.Paging.AdminContext` |

Die Typen liegen im Paket **`ITVComponents.WebCoreToolkit.Blazor.MudBlazor`** — dem, das ihr wegen
`EditDialogShell`/`CrudGridToolbar` ohnehin zusammen mit AdminViews hochzieht (§42.4).

**Was ihr tun müsst:** in euren eigenen Handler-Implementierungen und Masken die `using`-Zeile auf
`ITVComponents.WebCoreToolkit.Blazor.Paging` umstellen und `UserListQuery` → `ListQuery`,
`UserListContext` → `AdminContext` umbenennen. Der Compiler zeigt euch jede Stelle (`CS0246`).

```powershell
$src = Get-ChildItem -Recurse -File |
       Where-Object { $_.Extension -in '.cs','.razor' -and $_.FullName -notmatch '\\(obj|bin)\\' }
$src | Select-String -Pattern '\b(PagedResult|ListQuery|UserListQuery|AdminContext|UserListContext)\b' |
  Select-Object Path, LineNumber, Line
```

### 43.1 Achtung: die Workflow-Abfrage war NICHT dasselbe

Die dritte Fassung, `…WorkflowViews.Common.ListQuery`, ist **nicht** mitgekommen und heisst jetzt
**`WorkflowListQuery`**. Sie trägt statt `TenantId` ein **`Status`**-Feld — sie sah nur gleich aus, weil
sie gleich hiess.

Das ist der Grund für die Umbenennung und nicht ein Schönheitsentscheid: hätten wir alle drei
zusammengezogen, wäre entweder der Status-Filter der Workflow-Übersicht verschwunden oder jede
Admin-Abfrage hätte ein Feld bekommen, das dort nichts bedeutet. **Wenn ihr eigene Workflow-Handler
implementiert, benennt den Typ mit um** — der Compiler meldet es.

---

## 44. Texte im Diagramm (opt-in, kein Schema-Change)

Ein Diagramm kann jetzt Texte **in sich** tragen — bei einem Ring die Mitte, wo sonst nichts steht. Neu
ist dafür das Feld `overlay` in der Diagramm-Deklaration; ohne das Feld ändert sich nichts.

```json
{
  "type": "donut",
  "labels": [ "angesehen", "offen" ],
  "series": [ { "name": "Journeys", "data": [ 12, 8 ] } ],
  "overlay": [
    { "text": "12",     "class": "mud-typography-h3", "posY": "45%" },
    { "text": "von 20", "class": "mud-typography-h6", "posY": "60%" }
  ]
}
```

| Feld | Bedeutung |
|---|---|
| `text` | was dasteht — **Pflicht** |
| `class` | CSS-Klasse(n), hier gehört die Typografie hin |
| `posX` / `posY` | Lage als SVG-Koordinate oder Prozentwert, Vorgabe je `50%` |
| `anchor` | `start`, `middle` oder `end`; Vorgabe `middle` |

**Drei Dinge, die man wissen sollte:**

Es ist **kein HTML**, sondern SVG — ein `<h3>` gibt es dort nicht. Deshalb `class` mit einer
Typografie-Klasse statt eines Tags.

**`anchor` ist per Vorgabe `middle`, und das ist Absicht:** in SVG ist `posX` der *Anfang* des Textes.
Ohne die Ausrichtung stünde ein Text bei `posX: "50%"` rechts neben der Mitte. Ein unbekannter Wert wird
gemeldet und nicht still auf die Vorgabe gedreht — er verschöbe den Text sichtbar, und dann sucht man
den Fehler im Diagramm statt im Text.

**Es gibt bewusst keine Kurzform** wie bei `labels` (wo ein blosser Text genügt): ein Text ohne Position
müsste geraten werden. Und es gibt bewusst **kein freies SVG**: Text und Attributwerte werden kodiert
geschrieben — genau deshalb darf die Deklaration aus der Datenbank kommen.

---

## 45. Aufbewahrung von Vorgängen: die Ablage — **Pflicht-Migration (1 Tabelle)**

**Es wird noch nichts aufgeräumt.** Was hier ankommt, sind die Regel (wie lange gilt was) und die
Ablage für den Widerspruch eines Mandanten. Der Aufbewahrungslauf, das Archiv und die Oberfläche
kommen in eigenen Schritten. Wer nichts einstellt, verliert auch später nichts — **sagt niemand etwas,
wird nicht aufgeräumt**.

### 45.1 Was ihr tun müsst

**Pflicht-Migration `RetentionOverrides`** (beide Provider): eine neue Tabelle
`WorkflowRetentionOverrides` mit eindeutigem Index über `(OwnerTenantId, DefinitionId, TenantId)` und
einem Index auf `TenantId`. Kein Datenumzug, keine Änderung an bestehenden Tabellen.

```
dotnet ef database update --context WorkflowContext
```

**`IWorkflowStore` bekommt drei neue Member** — `GetRetentionOverrides(tenantId)`,
`GetRetentionOverridesForDefinition(ownerTenantId, definitionId)` und
`SaveRetentionOverride(…)`. **Eigene Store-Implementierungen brechen.**

An der **Definition** liegen sieben neue Felder — `RetentionDays`, `AttachmentRetentionDays`,
`AllowTenantRetentionOverride` und die vier Grenzen `Min`/`MaxTenantRetentionDays` bzw.
`Min`/`MaxTenantAttachmentRetentionDays`. Sie kosten **keine** Migration: die Definitionszeile hat fünf
Spalten, alles Weitere liegt im `DefinitionJson`.

### 45.2 Wie die Frist zustande kommt

Die Kette ist **Widerspruch des Mandanten → Vorgabe der Definition → globale Vorgabe**; jede Stufe
null heisst „erben". Gemessen wird **ab dem Ende** eines Vorgangs, nicht ab dem Start — sonst
archivierte sich ein Vorgang, der ein Jahr läuft, mitten im Betrieb selbst. Es sind **zwei** Fristen:
die Anhang-Inhalte dürfen kürzer oder länger bleiben als der Vorgang. Die Beschreibung des Anhangs
bleibt in jedem Fall — ein Archiv, das nicht mehr sagen kann „hier war eine Datei", hätte den Vorgang
unvollständig festgehalten.

`AllowTenantRetentionOverride` sagt **ob** ein Mandant widersprechen darf, die vier Grenzen sagen **wie
weit**. Dieselbe Form wie beim Zeitplan eines Auslösers, wo `PatternOverride` nur mit `AllowReschedule`
wirkt, und die Vorgabe ist bewusst die restriktive: **ohne Erlaubnis wirkt kein Widerspruch.**

**Merke: ein nicht erlaubter Widerspruch wird nicht abgelehnt, er wirkt nur nicht.** Erlaubt die
Definition ihn später doch, ist der Wunsch des Mandanten noch da.

**Merke: begrenzt wird, nicht verworfen — aber es wird gesagt.** Liegt der Wunsch ausserhalb des
Rahmens, trägt das Ergebnis `RequestedDays`/`WasLimited` mit; die Oberfläche kann sagen, dass und warum
der Wert angehoben wurde. Still zu begrenzen hiesse: er stellt zehn Tage ein, bekommt dreissig und
erfährt es nirgends.

**Merke: 0 Tage sind gültig** („sofort nach dem Ende"), **negative Werte werden verworfen** — sie
ergäben einen Stichtag in der Zukunft und räumten laufende Vorgänge weg. Ein widersprüchlicher Rahmen
(Untergrenze grösser als Obergrenze) wird **ganz ignoriert** statt in einer der beiden Richtungen
aufgelöst.

### 45.3 Woran der Widerspruch hängt

An der **fachlichen** Identität: Besitzer der Definition (`OwnerTenantId`, null = die öffentliche) +
`DefinitionId` + widersprechender Mandant (`TenantId`). **Nicht am `DefinitionKey`** — der wird bei
jeder Version neu vergeben, und ein Widerspruch, der daran hinge, wäre beim nächsten Veröffentlichen
still weg. Dieselbe Lehre wie bei den Auslöser-Übernahmen.

**Der Besitzer gehört dazu, nicht nur die Id:** legt ein Mandant eine eigene Definition gleichen Namens
neben der öffentlichen an, wären das sonst dieselbe Zeile — sein Widerspruch gegen die eine wirkte
still auch gegen die andere, obwohl die zwei verschiedene Rahmen setzen.

**Eine Rücknahme löscht die Zeile nicht:** beide Fristen auf null heisst „nichts gesagt", die Vorgabe
greift wieder — aber `SetBy`/`SetUtc` halten fest, wer sie wann zurückgenommen hat. Wo das Löschen von
Daten an einer Einstellung hängt, ist die Spur mehr wert als die aufgeräumte Tabelle. Einen Lösch-Weg
gibt es deshalb bewusst nicht.

**Für PostgreSQL:** der eindeutige Index steht als reines SQL mit `NULLS NOT DISTINCT` da. Alle drei
Spalten sind nullable (öffentliche Definition, mandantenfreier Betrieb); ohne den Zusatz wäre der
Schutz dort stillschweigend wirkungslos — dieselbe Falle wie bei den Auslöser-Aktivierungen.

Die Tabelle trägt **keinen** Mandantenfilter, wie die Aktivierungen und die Outbox: der spätere
Aufbewahrungslauf geht mandantenübergreifend.

---

## 46. Der Aufbewahrungslauf und das Archiv — **Pflicht-Migration (1 Spalte + 1 Tabelle + Nachtrag)**

Aus §45 wird jetzt etwas, das tatsächlich aufräumt. **Von selbst passiert weiterhin nichts:** ohne
eingestellte Frist wird nichts archiviert, und den Lauf muss jemand anstossen.

### 46.1 Was ihr tun müsst

**Pflicht-Migration `InstanceEndedAndArchive`** (beide Provider). Sie bringt drei Dinge:

1. **`WorkflowInstances.EndedUtc`** (nullable) plus den Index
   `(DefinitionKey, TenantId, EndedUtc)`.
2. **Den Nachtrag für den Altbestand** — `EndedUtc = UpdatedUtc` für alles, was schon beendet ist.
   **Ohne ihn trägt jeder bestehende Vorgang `NULL` und fällt für immer aus der Aufbewahrung heraus**;
   sie gälte stillschweigend nur für das, was ab jetzt endet.
3. Die Tabelle **`WorkflowArchivedInstances`**.

```
dotnet ef database update --context WorkflowContext
```

**`IWorkflowStore` bekommt vier neue Member** — `ListEndedInstanceGroups`, `FindEndedInstances`,
`ArchiveInstanceTree`, `GetArchivedInstance`. **Eigene Store-Implementierungen brechen.**

### 46.2 Warum eine eigene Spalte für das Ende

`UpdatedUtc` heisst „zuletzt geändert". Ein **gescheiterter Vorgang ist ausdrücklich anhaltbar** (§31),
und jedes Anhalten oder Fortsetzen schriebe daran — die Aufbewahrungsuhr finge damit still von vorne an.
Das fällt erst nach einem Jahr auf, und dann als „der räumt nicht auf".

`EndedUtc` wird **einmal** gesetzt, beim Übergang in `Completed`/`Faulted`/`Cancelled`, und danach nie
überschrieben. **Ein Wiederaufsatz nimmt es zurück** (`RetryFaulted`): ein Vorgang, der weiterläuft, hat
nicht geendet.

**Zum Nachtrag:** `UpdatedUtc` ist die beste verfügbare Näherung und nicht dasselbe. Wo seit dem Ende
noch jemand angehalten hat, beginnt die Frist entsprechend später — zu spät aufzuräumen ist die richtige
Richtung des Fehlers.

### 46.3 Wie der Lauf arbeitet

`WorkflowRetentionRunner.Run(nowUtc, maxPerGroup)` — ohne Uhr und ohne Konfigurations-Wissen, beides
bringt der Aufrufer mit.

Er fragt **nicht** „was ist älter als X": **X gibt es nicht.** Die Frist ergibt sich aus Definition
*und* Mandant, ist also je Gruppe eine andere. Deshalb: erst die Gruppen (Definition mal Mandant, das
sind wenige, mit Anzahl und ältestem Ende), je Gruppe die geltende Frist ausrechnen, und nur dort
nachsehen, wo sie schon abgelaufen sein kann. Ist selbst der älteste Vorgang einer Gruppe zu jung, wird
keine einzige Instanz gelesen.

Das Ergebnis (`WorkflowRetentionResult`) trennt **„nichts zu tun" von „nicht gemacht"**: `TreesRefused`
zählt die fälligen Bäume, die die Ablage nicht angefasst hat, `GroupsTruncated` die Gruppen, in denen
die Obergrenze je Lauf erreicht wurde — **eine abgeschnittene Runde darf nicht aussehen wie eine
vollständige**.

### 46.4 Der Prozessbaum geht als Ganzes

Einstiegspunkte sind nur **oberste** Instanzen, und es gilt die Frist der Wurzel; Kinder ziehen mit, in
**einer** Transaktion. Für den Leser ist ein Prozessbaum ein Vorgang; ein Elternteil, dessen Kinder
schon weg sind, wäre ein halber Datensatz. Der Preis ist ausdrücklich in Kauf genommen: **die Frist der
Kind-Definition wird für mitgezogene Kinder nicht angewandt.**

**Läuft irgendwo im Baum noch ein Subworkflow, passiert gar nichts** — kein halber Baum. Der Fall wird
protokolliert und als `TreesRefused` gezählt.

### 46.5 Was im Archiv steht

Eine **flache** Zeile, kein Spiegel der aktiven Tabellen (der hiesse, dasselbe Schema zweimal zu
pflegen). Spalten bekommt nur, wonach gefiltert wird: Mandant, Definition (Id, Version und **Name als
Text**), Status, Beginn und Ende, Fehler-Code und -Meldung, Wurzel- und Eltern-Instanz.

Alles Weitere liegt im `PayloadJson`: Verlauf, **Endstand der Variablen** (typtreu, als eingebetteter
Text — als Objekt käme aus jeder Zahl ein `JsonElement` zurück), Token-Endzustände, **Kommentare** und
die **Beschreibungen der Anhänge**.

**Kein Fremdschlüssel auf die Definition**, deshalb auch ihr Name als Text: sonst wird das Archiv
unlesbar, sobald jemand eine alte Definition aufräumt. **Nicht in die Live-Liste mischen** — sonst
bräuchte jede Übersichts-Abfrage eine Union; das Archiv bekommt seine eigene Ansicht (§47, folgt).

**Die Anhang-Bytes bleiben liegen, wo sie liegen** — sie haben ihre eigene Frist. Was mit dem Vorgang
verschwindet, sind die Beschreibungs-Zeilen; ihr Inhalt steht im Archiv-JSON, **samt `FileIdentifier`**.

**Nicht zugestellte Outbox-Einträge und liegengebliebene Zweig-Sperren** eines beendeten Vorgangs gehen
mit ihm — aber **nicht stillschweigend**: beides wird mit Anzahl und Signalnamen protokolliert.

### 46.6 Die Anhang-Inhalte haben ihre eigene Frist — **zweite Pflicht-Migration (`AttachmentRetention`)**

Zwei Fristen, nicht eine: **den Vorgang zehn Jahre, die PDFs eines**. Genau dafür gibt es
`AttachmentRetentionDays`, und genau deshalb fängt dieser Lauf schon bei **noch aktiven, beendeten**
Vorgängen an und nicht erst im Archiv — sonst bisse eine kurze Anhang-Frist neben einer langen
Aufbewahrungsfrist nie.

Die Migration bringt zwei Spalten: `WorkflowAttachments.BytesPurgedUtc` (mit Index) und
`WorkflowArchivedInstances.AttachmentCount`. Die zweite ist kein Schmuck: ohne sie müsste der Lauf
jede Archiv-Nutzlast lesen, nur um herauszufinden, ob es überhaupt Anhänge gab.

`WorkflowAttachmentRetentionRunner.RunAsync(nowUtc, maxPerGroup, ct)` — **eigene Klasse, in
`ITVComponents.Workflow.EntityFramework`**, nicht im Kern: Anhänge gibt es nur in der
Datenbank-Fassung, ihre Inhalte liegen hinter der austauschbaren `IWorkflowAttachmentStore`, und die
ist asynchron. Aus demselben Grund stehen die drei zugehörigen Ablage-Methoden **nur auf
`EfWorkflowStore` und nicht im `IWorkflowStore`-Vertrag** — eine Zusicherung, die nur eine Fassung
erfüllen kann, gehört nicht in einen gemeinsamen Vertrag. **Für eigene Store-Implementierungen ändert
sich hier also nichts.**

**Die Beschreibung bleibt in jedem Fall** — Name, Grösse, wer und wann, samt `FileIdentifier`. Weg sind
nur die Bytes. Bei einem archivierten Vorgang trägt die Archiv-Zeile den Vermerk
(`AttachmentsPurgedUtc`), bei einem noch aktiven die Beschreibungs-Zeile (`BytesPurgedUtc`).

**Gelöscht wird zuerst, markiert danach.** Andersherum bliebe bei einem Abbruch eine Datei liegen, die
niemand mehr sucht; so wird im schlimmsten Fall ein zweites Mal gelöscht — und das darf sein,
`DeleteAsync` ist ein Bemühen, kein Anspruch. **Scheitert das Löschen**, bleibt der Vorgang unmarkiert,
wird als `ProcessesFailed` gezählt und beim nächsten Lauf erneut versucht; die Ausnahme steht im Log.

### 46.7 Einschalten — der Worker fährt beide Läufe

Der `WorkflowWorkerService` hat dafür einen vierten, sehr langsamen Zyklus. **Er ist per Vorgabe aus:**

```csharp
services.AddWorkflowWebWorker(o =>
{
    o.RetentionInterval = TimeSpan.FromHours(6);           // Vorgabe: TimeSpan.Zero = aus
    o.RetentionDefaults = new WorkflowRetentionDefaults    // optional, die letzte Stufe der Kette
    {
        RetentionDays = 3650,
        AttachmentRetentionDays = 365
    };
    o.MaxRetentionBatch = 200;                             // je Definition, Mandant und Lauf
});
```

**Warum aus per Vorgabe:** das ist der einzige Lauf im Worker, der Daten **löscht**. Einen solchen von
selbst mitlaufen zu lassen, weil ein Paket aktualisiert wurde, wäre die falsche Richtung — auch wenn
ohne eingestellte Fristen ohnehin nichts passierte. Ist er aus, sagt der Worker das **einmal im Log**,
damit niemand vergeblich sucht, warum seine Fristen nichts bewirken.

**Er fährt je Umgebung, nicht je Deskriptor.** Aufgeräumt wird mandantenübergreifend; bei
mandantengebundenen Deskriptoren täte sonst jeder dieselbe Arbeit — dieselbe Lehre wie beim
Poll-Deskriptor. Und er läuft **immer im filterfreien Regime**: mit Mandantenfilter sähe er
`TenantId IS NULL` und liefe leer, ohne eine einzige Meldung.

Erst nach dem Intervall, nicht beim Start: ein Prozessstart ist der schlechteste Moment für einen Lauf,
der löscht.

---

## 47. Die Fristen bedienen: Editor, Prüfung und die Mandanten-Ansicht (kein Schema-Change)

### 47.1 Am Definitions-Editor

Der Dialog **Workflow settings** hat einen Abschnitt **Retention**: die beiden Fristen, der Schalter
„a tenant may set its own periods" und — erst wenn der Schalter an ist — die vier Grenzen. Vorher gäbe
es nichts zu begrenzen, und vier Felder, die nachweislich nichts tun, sind schlechter als keine.

### 47.2 Der Validator meldet, was die Regel verschweigt

Neu geprüft wird beim Speichern einer Definition:

| Befund | Grad | Warum |
|---|---|---|
| negative Frist | Fehler | wird verworfen, es gilt still die nächste Stufe der Kette |
| Untergrenze > Obergrenze | Fehler | **keine** der beiden gilt dann — der Wunsch eines Mandanten steht unverändert |
| Grenzen ohne `AllowTenantRetentionOverride` | Warnung | nicht falsch, nur wirkungslos |

Der Grund für all das: **die Regel wirft an keiner dieser Stellen.** Zur Laufzeit ist ihr Verhalten
richtig — aber schweigend richtig, und ohne diese Meldungen erfährt der Autor seinen Tippfehler nie.
`0` ist ausdrücklich kein Befund: das ist die schärfste Einstellung, nicht die vergessene.

### 47.3 Die Mandanten-Ansicht `/Workflow/Retention`

Neue Seite (auch als `/Workflow/env/{Environment}/Retention`), lokalisiert in allen vier Sprachen,
Berechtigung **`Workflow.Operate`** und Feature `ITVWorkflow` — dieselbe Kante wie die zentralen
Abläufe. **Der Host muss den Menüeintrag selbst anlegen** (Navigation kommt aus eurer Datenbank).

Sie zeigt je Definition die geltende Frist **und woher sie kommt** — eigene Einstellung, Vorgabe des
Ablaufs, Vorgabe der Installation, oder „niemand hat eine Frist gesetzt". Die Frage an dieser Stelle
lautet nie „wie viele Tage?", sondern „warum so viele, und darf ich das ändern?". Wurde ein Wunsch vom
Rahmen **begrenzt**, steht das mit dem ursprünglich gewünschten Wert daneben.

Wo die Definition keinen Widerspruch zulässt, ist der Knopf **deaktiviert** — einer, der beim Speichern
still nichts täte, wäre schlimmer als keiner. Beide Felder im Dialog leeren = **Rücknahme**; dann gilt
wieder die Vorgabe, und wer das wann getan hat, bleibt festgehalten.

**Damit die angezeigte Frist die ist, nach der aufgeräumt wird:** `AddWorkflowWebWorker` registriert
gesetzte `RetentionDefaults` jetzt zusätzlich als eigenen Singleton — die Ansicht kennt die
Worker-Optionen nicht und müsste die letzte Stufe der Kette sonst raten. **Betreibt ihr die Oberfläche
in einem eigenen Prozess ohne Worker**, registriert dort `WorkflowRetentionDefaults` selbst mit
denselben Werten; sonst zeigt die Ansicht „niemand hat eine Frist gesetzt", während der Worker längst
aufräumt.

### 47.4 Die Archiv-Ansicht `/Workflow/Archive`

Eigene Seite (auch `/Workflow/env/{Environment}/Archive`), Berechtigung **`Workflow.Monitor`**,
lokalisiert. **Eine eigene Ansicht und kein Filter in der Instanz-Liste:** das Archiv ist eine andere,
flach gebaute Tabelle, und ein Vorgang darin hat keinen Lauf-Zustand mehr — in die Live-Liste gemischt
bräuchte jede Übersichts-Abfrage eine Union, und die Knöpfe dort (anhalten, wiederholen, Signal) hätten
hier nichts zu tun.

Die Liste zeigt nur die **Spalten** der Archiv-Zeile; die Nutzlast (Verlauf, Endstand, Kommentare,
Anhang-Beschreibungen) wird erst im Detail-Dialog ausgepackt — sonst lädt eine Seite mit zwanzig Zeilen
zwanzig ganze Vorgänge und zeigt davon vier Felder. Der Dialog hat bewusst **keinen Graphen**: die
Definition, auf der ein archivierter Vorgang lief, kann längst weg sein, und das Archiv hängt
ausdrücklich an keiner.

Anhänge stehen mit ihrer Anzahl da, auch wenn die Inhalte weggeräumt sind — mit dem Hinweis, dass sie
es sind. **Der Vorgang hatte diese Dateien, und das gehört zum Datensatz.**

**Neu für den Betrieb:** die Tabelle `WorkflowArchivedInstances` bekommt einen **Mandanten-Query-Filter**
(kein Schema-Change, reine Laufzeit). Ein archivierter Vorgang gehört genauso einem Mandanten wie ein
lebender; dass er beendet ist, macht ihn nicht öffentlich. Die beiden Aufräum-Läufe lesen und schreiben
diese Tabelle durchgängig mit `IgnoreQueryFilters()` — **wer eigenen Code direkt auf `db.WorkflowArchivedInstances`
schreibt, sieht ab jetzt nur noch die Zeilen des aktiven Mandanten.**

---

## 48. Workflow-Definitionen hängen am Schlüssel — **kein Schema-Change, aber Übersetzungsfehler**

**Wichtig vorweg: es gibt hier nichts zu migrieren.** Keine neue Tabelle, keine neue Spalte, kein
Datenumzug. Was ihr merkt, merkt der Compiler zuerst.

### 48.1 `WorkflowDefinition.Id` heisst jetzt `TechnicalName`

Der sprechende Name der Definition trägt einen Namen, der sagt was er ist. Absichtlich **ohne**
Obsolete-Alias: der Übersetzer soll jede Stelle zeigen, statt sie als Warnung durchgehen zu lassen.

```csharp
// vorher
string name = definition.Id;
var def = new WorkflowDefinition { Id = "invoice-approval", Version = 1 };

// nachher
string name = definition.TechnicalName;
var def = new WorkflowDefinition { TechnicalName = "invoice-approval", Version = 1 };
```

**Das Ablage- und Austauschformat bleibt unverändert.** Im JSON heisst das Feld weiterhin `Id`
(`[JsonPropertyName("Id")]`) — die Definition liegt als Ganzes in `DefinitionJson` und ist zugleich
das Export-Format. Wäre der Name mitgewandert, hätte **jede** gespeicherte und jede exportierte
Definition still ihren Namen verloren. Umbenannt ist die Eigenschaft, nie das Format. Auch die Spalte
`WorkflowDefinitions.Id` bleibt, wie sie ist.

### 48.2 Jede Aktion hängt am Primärschlüssel, nicht mehr an Name + Version

Der Name ist der Weg zum **Suchen**; welche Zeile er meint, hängt am Mandanten und an der Version.
Sobald ein Mandant eine eigene Fassung gleichen Namens anlegt, entscheidet sonst der Kontext des
Aufrufers statt des Aufrufers selbst, was geöffnet wird.

Geändert haben sich damit die **Adressen** des Designers:

| vorher | nachher |
|---|---|
| `/Workflow/Definitions/{name}/{version}` | `/Workflow/Definitions/{key}` |
| `/Workflow/Definitions/{name}/{version}/edit` | `/Workflow/Definitions/{key}/edit` |
| `/Workflow/Editor/new` | unverändert |

**Bestehende Lesezeichen und selbst gesetzte Links laufen ins Leere.** Kein Datenverlust, aber wenn
ihr irgendwo eine Definitions-URL fest verdrahtet habt (Navigation, Hilfetexte, Mails), zieht sie
nach. Der Schlüssel steht in der Definitions-Übersicht in einer eigenen Spalte, mit Kopier-Knopf —
gedacht genau für den Fall, dass ihr ihn in Einstellungen hinterlegen wollt.

### 48.3 Nur wenn ihr Design-Handler selbst implementiert

`IWorkflowDesignHandler` hat eine Methode dazubekommen und eine umbenannten Parameter:

```csharp
// neu — der Weg für jede Aktion auf einer bestimmten Definition
Task<WorkflowDefinition?> GetDefinitionByKeyAsync(ClaimsPrincipal user, int definitionKey,
                                                  string? environment = null);

// bleibt — der Weg zum Suchen; Parameter heisst jetzt technicalName statt definitionId
Task<WorkflowDefinition?> GetDefinitionAsync(ClaimsPrincipal user, string technicalName, int? version,
                                             string? environment = null);
```

`WorkflowDefinitionListItem.Id` heisst ebenfalls `TechnicalName` und trägt neu `Key`.

**Wenn ihr `GetDefinitionByKeyAsync` selbst implementiert:** der Schlüssel kommt aus der URL und ist
damit frei wählbar, während der Store die Zeile darüber ausdrücklich filterfrei trifft. Ohne
Besitz-Guard lässt sich die Definition eines fremden Mandanten durch Hochzählen öffnen — die
mitgelieferte Implementierung prüft denselben Guard wie das Speichern.

### 48.4 Was sich NICHT geändert hat

Das Starten von Hand lief schon vorher richtig: der Dialog wählt über den fachlichen Namen (der
Benutzer interessiert sich nicht für Nummern), der Handler löst **einmal** auf, prüft die aufgelöste
Definition und startet dann über deren Schlüssel. Da war nie ein Fenster.

## 49. Kleinigkeiten dieser Runde (kein Schema-Change, nichts zu tun)

**Diagnose-Abfragen können Dienste selbst holen.** Neben `Services` gibt es im Abfrage-Text jetzt
`Inject<T>()` und `InjectOrDefault<T>()`:

```csharp
var options = Inject<IGlobalSettings<MeineOptionen>>();
```

Rein additiv, bestehende Abfragen bleiben unberührt. Der Typ muss wie gehabt über den
`#@#{U:…;R:…}#@#`-Kopf verfügbar gemacht werden — die Methode erspart das Auflösen, nicht das
Referenzieren. **Zieht keinen DbContext direkt**: unter Blazor ist das der Circuit-Scope und damit
die Instanz, mit der die Oberfläche gerade arbeitet; nehmt die `IDbContextFactory<T>`.

**Die Fehlerseite funktioniert im Mandantenbetrieb.** Benutzt ihr
`UseStatusCodePagesWithReExecute("/not-found", …)`, lief dieser Pfad bisher in die Mandantenprüfung
und wurde selbst zum 404. Die Middleware lässt eine Re-Execution jetzt durch und protokolliert
stattdessen den **ursprünglich** fehlgeschlagenen Pfad — meist eine fehlende Unterressource einer
Seite, die selbst tadellos rendert. Falls ihr `/not-found` deshalb in `AuthPathExclusions` eingetragen
habt: der Eintrag schadet nicht, wird aber nicht mehr gebraucht.

**Mehrere Diagramme in einer Dashboard-Kachel stehen bündig.** Überschriften, Ringe und Legenden
richten sich jetzt zeilenweise aneinander aus, auch wenn eine Legende mehr Kategorien hat als die
daneben. Rein visuell, keine Konfigurationsänderung.

## 50. Geteilte Assets liegen jetzt im Pfad — **kein Schema-Change, aber Pflicht-Verdrahtung**

Der Schlüssel eines geteilten Assets kam bisher als Query-Parameter
(`?SharedAssetKey=…&__AccessToken=…`) und wurde notfalls aus dem `Referer` nachgelesen. Beides fällt
weg: der Schlüssel steht jetzt in einem **markierten Pfad-Abschnitt ganz vorne**.

**Es gibt nichts zu migrieren** — keine Tabelle, keine Spalte, kein Datenumzug. Was zu tun ist, steht
in 50.2 bis 50.5; der Übersetzer zeigt euch 50.4 von selbst.

### 50.1 Die neue Form

```
/~{Base64Url(AssetKey)}[.{AccessToken}]/{mandant}/rest/des/pfades
```

Der Abschnitt steht **vor** dem Mandanten, in MVC wie in Blazor. Er beantwortet „wer bist du und was
darfst du" — der Mandant fällt nur nebenbei an, denn er steht am Asset. Die Middleware schneidet ihn
aus `Request.Path` und hängt ihn an `Request.PathBase`, wie es der Mandanten-Präfix eine Ebene weiter
innen auch tut. Damit erben **alle** relativen Verweise, Weiterleitungen und Unterressourcen den
Kontext von selbst, und er überlebt Navigation — was er in der Query-Form nie tat.

Nebeneffekt, den ihr kennen solltet: den Präfix zu verlassen heisst, den Base-Href-Raum zu verlassen.
Das ist ein Vollreload und in Blazor ein neuer Circuit. Genau das macht die Kontextgrenze hart.

### 50.2 Pflicht: `UseSharedAssetPath()` — so früh wie möglich

```csharp
app.UseSharedAssetPath();     // VOR allem anderen
app.UseStaticFiles();
app.UseAuthentication();
app.UseTenantPathPrefix();    // nur Blazor-Hosts
app.UseRouting();
app.UseAuthorization();
```

Ein Aufruf, ganz am Anfang. Die vier Bedingungen — vor `UseStaticFiles` (Unterressourcen unter dem
Präfix), vor `UseAuthentication` (das Schema `Shared-Asset-Key` liest von dort), vor `UseRouting`
(sonst sieht die Route ein Segment zu viel) und vor `UseTenantPathPrefix` (die Mandanten-Middleware
soll den Mandanten wie immer als ersten Abschnitt sehen) — sind an dieser einen Stelle alle erfüllt.

**Vergesst ihr es, sagt es das Log.** Sieht das Anmeldeschema eine Anfrage mit unbearbeitetem
Asset-Abschnitt, schreibt es einmal je Prozess ein `LogError` mit der richtigen Reihenfolge. Stilles
Nichtstun gibt es hier nicht — ein Link, der „einfach nichts macht", ist genau die Sorte Fehler, die
einen Nachmittag kostet. Dieselbe Meldung schreibt seit PRE198 auch `UseTenantPathPrefix()`, denn
genau dort fiel sie bisher aus: das Anmeldeschema wird in dieser Lage nie gefragt, und ausgerechnet
die Diagnosehilfe für „der Link tut nichts" blieb stumm, wenn der Link nichts tat.

**Anonyme Links auf Blazor-Hosts mit Mandant im Pfad: nichts zu tun, aber gut zu wissen.** Der
Prinzipal eines anonymen Freigabe-Links entsteht über die Autorisierungs-Policy — also erst in
`UseAuthorization`, und das ist nach `UseRouting`. `UseTenantPathPrefix()` läuft davor, sah einen
anonymen Besucher, liess den Pfad ungestrippt durch, und das Routing fand für
`/{mandant}/CustomerCare/Customers/3` keinen Endpunkt: 404, bevor irgendeine Asset-Logik lief
(BUG-PRE197). Seit PRE198 holt die Mandanten-Middleware den Asset-Prinzipal selbst, sobald die
Anfrage einen Asset-Abschnitt trägt und unangemeldet ankommt. Für euch ändert sich an `Program.cs`
nichts. Nur wenn ihr das Schema umbenannt habt (`WebPartOptions.AuthenticationType`), gehört der
neue Name in `ScopedPermissionScopeOptions.SharedAssetAuthenticationScheme` — Vorgabe ist
`Shared-Asset-Key`. Ist das Schema gar nicht registriert (kein WebPart `AnonymousAssetShares`),
passiert nichts ausser einer Zeile im Log; Links für **angemeldete** Empfänger waren nie betroffen.

Die **Dienste** kommen weiterhin über `WebPartInitOptions.UseSharedAssets` — daran ändert sich
nichts, ausser dass der Schalter jetzt zusätzlich den `ISharedAssetContext` registriert. Die
Pipeline-Reihenfolge kann euch kein WebPart abnehmen: das WebPart-System hat für Middleware
absichtlich keinen Haken, weil die Reihenfolge davon abhängt, was ihr sonst noch in die Pipeline
stellt.

### 50.3 MVC/Telerik: `@Html.ItvClientContext()` ins Layout

```cshtml
@Html.ItvScriptRef()
@Html.ItvClientContext()   <!-- neu, danach -->
```

Das Skript setzt `ITVenture.Ajax.baseUrl` **aus `PathBase`** und zusätzlich
`ITVenture.Ajax.assetSegment`. Damit trägt jeder `~/`-Aufruf über `ITVenture.Helpers.ResolveUrl` den
Asset-Abschnitt automatisch mit — er liegt ja in `PathBase`.

**Wenn ihr `baseUrl` bisher selbst gesetzt habt: nehmt den Helfer, oder bildet den Wert aus
`Url.Content("~/")`.** Ein fest verdrahtetes `"/"` bricht nicht nur den Asset-Kontext, sondern auch
jedes virtuelle Verzeichnis. Und prüft eigene Skripte, die `window.location.pathname` anhand von
`baseUrl.length` zerlegen — sie bekommen jetzt einen Abschnitt mehr, wenn `baseUrl` ihn enthält.

### 50.4 Breaking: zwei Signaturen

```csharp
// vorher
AnonymousAsset Execute(IQueryCollection requestQuery, out bool denied);
string CreateAnonymousLink(string baseUrl, FullAssetInfo info);

// nachher
AnonymousAsset Execute(string assetKey, string accessToken, out bool denied);
string CreateAnonymousToken(FullAssetInfo info);
```

`IGetAnonymousAssetQuery` bekommt Schlüssel und Token als Werte — woher sie stammen, ist nicht mehr
seine Sache. Und `IAnonymousAssetLinkProvider` hängt das Token nicht mehr an eine fertige URL,
sondern liefert es allein; wohin es gehört, weiss `SharedAssetPath`. Betrifft euch nur, wenn ihr eine
der beiden Schnittstellen selbst implementiert — die mitgelieferte Implementierung ist umgestellt.

### 50.5 Neue Platzhalter im `IUrlFormat` — und eine Falle

`[SlashPermissionScope]` liefert jetzt den **vollen** Präfix, also Asset-Abschnitt **und** Mandant.
Für root-absolute Ausgabe (`href="[SlashPermissionScope]/help/x"`) ist das genau richtig und ändert
für euch nichts.

**Wer aber `~[SlashPermissionScope]` schreibt, bekommt den Präfix doppelt** — `~` löst über `baseUrl`
schon auf `PathBase` auf, und dort steht der Asset-Abschnitt bereits. Dafür gibt es die zweite
Familie:

| Platzhalter | liefert | wofür |
|---|---|---|
| `[SlashPermissionScope]` | den vollen Präfix (Asset + Mandant) | root-absolut, z. B. in `href` |
| `[SlashScopeUnderBase]` | nur, was **nicht** schon in `PathBase` steckt | hinter einem `~` |
| `[SlashAssetSegment]` | nur den Asset-Abschnitt | Sonderfälle |

Alle drei gibt es auch ohne `Slash` und mit `…Slash`-Suffix. Sucht in euren Views nach
`~[SlashPermissionScope]` und stellt die Treffer auf `~[SlashScopeUnderBase]` um — im Toolkit waren
es drei. Heute fällt die Doppelung nicht auf, weil `PathBase` bei euch leer ist; mit einem
Asset-Abschnitt fällt sie sofort auf.

### 50.6 Die Query-Form bleibt lesend

Bereits verschickte Links brechen nicht: `?SharedAssetKey=…&__AccessToken=…` wird weiterhin gelesen,
inklusive Referer-Rückfall. **Erzeugt** werden nur noch Pfad-Links. Abschalten könnt ihr die Altform,
sobald eure alten Links abgelaufen sind:

```jsonc
"UseSharedAssets": true,
"AcceptQuerySharedAssetKey": false,          // Vorgabe: true
"AcceptSharedAssetRefererFallback": false    // Vorgabe: true
```

### 50.7 Zwei Dinge zum Nachschauen

**Der `RootPath` eurer Assets** wird jetzt gegen die **präfixfreie** Form des Anfragepfads geprüft —
also den Pfad ohne Mandanten- und ohne Asset-Abschnitt, so wie ihn die Route sieht. Wurden eure
bestehenden `SharedAssets.RootPath`-Werte mit Mandantensegment gespeichert (in MVC-Hosts durchaus
möglich, weil dort `Request.Path` den Mandanten enthält), passen sie nicht mehr. Ein Blick in die
Tabelle genügt; korrigiert wird per `UPDATE`, nicht per Migration.

**`AssetSecurityRepository.GetEligibleScopes`** lieferte Name und Anzeigename vertauscht — der
Mandant stand im Anzeigenamen, im Namen ein Literal. Das ist behoben. Auffallen konnte es bisher
nicht, weil dieser Weg nie an einer Mandantenprüfung vorbeikam; mit dem Asset im Pfad hätte es einen
404 auf genau der URL ergeben, die funktionieren soll.

### 50.8 In einer Freigabe kann es **keinen Benutzer** geben — `GetUserId` ist dort die falsche Frage

Ein anonymer Besucher mit einem Freigabe-Link ist für die Anwendung jemand: er ist authentifiziert,
läuft im Mandanten der Freigabe und hat deren Rechte. Eine **Benutzerzeile** hat er nicht. Code, der
`services.GetUserId<int>(out var isAuthenticated)` aufruft — typischerweise ein `DbContext`, der
Änderungen stempelt —, bekommt in dieser Lage keinen Wert und **fliegt mit einer Ausnahme**.

Ab PRE201 gibt es dafür `TryGetUserId`:

```csharp
// vorher: wirft, sobald jemand ohne Benutzerzeile hereinkommt
CurrentUserId = services.GetUserId<int>(out var isAuthenticated);

// nachher: "kein Benutzer" ist eine Antwort, keine Ausnahme
if (!services.TryGetUserId<int>(out var userId, out var isAuthenticated))
{
    // Anonymer Freigabe-Zugriff: entscheidet hier, was ihr stempelt (nichts, ein Systembenutzer, …)
}
```

Zwei Dinge sind dabei zusätzlich geradegezogen worden. `GetUserId` unterscheidet jetzt „gar kein
Benutzer" von „mehrere Benutzer" — bisher liefen beide in dieselbe Meldung
(*Use GetUserIds in Environment with User-Mappings!*), die im ersten Fall in die völlig falsche
Richtung zeigt. Und ein **angemeldeter** Empfänger behält innerhalb einer Freigabe seine eigene
Benutzerzeile: das Asset-Repository reichte die Frage bisher gar nicht erst weiter, wodurch die
Anfrage niemandem mehr gehörte, obwohl da sehr wohl jemand sass. Für den anonymen Besucher ändert das
nichts — zu seiner Kennung gibt es keine Zeile.

## 51. Wer welche Asset-Argumente versteht — **Pflicht-Migration (2 Tabellen)**

Erster Schritt der Objektsicherheit für geteilte Assets (Plan:
`docs/Plan-SharedAsset-Objektsicherheit.md`). Für sich genommen ändert dieser Schritt **noch gar
nichts** am Verhalten: es entsteht eine Sammelstelle, in der Endpunkte deklarieren, welche Argumente
sie verstehen. Wirksam wird das erst, wenn Vorlagen Argumente führen.

### 51.1 Die Migration

Zwei neue Systemtabellen, mandantenfrei, in `ICoreSystemContext`:

```
AssetConsumer           AssetConsumerId, DeclarationKind, DeclarationKey,
                        FirstSeenUtc, LastSeenUtc
                        UNIQUE (DeclarationKind, DeclarationKey)

AssetConsumerArgument   AssetConsumerArgumentId, AssetConsumerId (FK, Cascade),
                        ArgumentName, ArgumentType, Required, SortOrder
                        UNIQUE (AssetConsumerId, ArgumentName)
```

`dotnet ef migrations add AssetArgumentRegistry` → `database update`. Kein Datenumzug, kein
Altbestand — die Zeilen entstehen im Betrieb.

**Warum mandantenfrei:** was ein Endpunkt versteht, ist eine Eigenschaft des Codes und für alle
Mandanten dasselbe. Mit `TenantId` würde Mandant B die Deklaration nicht sehen, die Mandant A
ausgelöst hat, und die Maske meldete Unsinn.

### 51.2 Was ihr davon merkt

Nichts, ausser einer neuen Seite: **`/Security/AssetConsumers`** (Sysadmin + Feature
`ITVAdminViews`) zeigt die Konsumenten mit ihren Argumenten als Master/Detail. Sie ist bewusst
**kein Editor** — die Zeilen kommen aus dem Code und würden bei der nächsten Meldung überschrieben.
Was sie kann, ist zeigen und aufräumen.

Den Navigationseintrag legt ihr wie üblich selbst an, falls die Seite ins Menü soll.

### 51.3 Wie eine Zeile entsteht

Ein Endpunkt meldet sich selbst. In MVC und in allem, was per DI konstruiert wird (Controller,
Datei-Behandlungen, Plugins), im **Konstruktor**:

```csharp
public OrderController(IAssetArgumentRegistry registry)
{
    registry.Declare(AssetConsumerKind.Path, "/sales/order/{id}",
        new AssetArgumentDeclaration("id", AssetArgumentType.Int));
}
```

**Blazor-Komponenten haben keine Konstruktor-Injektion** — dort gehoert die Meldung in
`OnInitialized`, wo die `[Inject]`-Eigenschaften gesetzt sind:

```razor
@inject IAssetArgumentRegistry Registry

@code {
    protected override void OnInitialized()
        => Registry.Declare(AssetConsumerKind.Path, "/sales/order/{id}",
            new AssetArgumentDeclaration("id", AssetArgumentType.Int));
}
```

Beides ist billig genug fuer den jeweiligen Ort: eine unveraenderte Meldung kostet einen Vergleich im
Speicher.

Für Datei-Behandlungen und alles andere, was hinter einem gemeinsamen Endpunkt sitzt, gibt es
`AssetConsumerKind.Type` mit dem CLR-Typ als Schlüssel — hinter `/File/{token}` stehen beliebig
viele Implementierungen, und welche es ist, weiss man erst nach dem Auflösen des Tokens.

**Die Meldung ist die vollständige Liste** aus Sicht dieses Endpunkts: verschwundene Argumente
werden entfernt, neue kommen dazu. Ein Konsument dagegen wird **nie automatisch gelöscht** — dass er
sich seit dem Neustart nicht gemeldet hat, heisst nicht, dass es ihn nicht mehr gibt. Dafür gibt es
`LastSeenUtc` in der Maske und den Löschen-Knopf.

### 51.4 Zwei Optionen, falls nötig

```jsonc
"AssetArgumentRegistry": {
  "Persist": true,              // aus = die Registry bleibt im Speicher der laufenden Instanz
  "DebounceMilliseconds": 250,
  "TouchIntervalHours": 24      // wie alt der Zeitstempel einer unveränderten Meldung werden darf
}
```

Anders als bei der Auto-Permission-Registrierung ist das Wegschreiben per Vorgabe **an**: hier
entstehen nur Deklarationen, die nichts gewähren. Aus gedreht weiss die Maske nur so viel wie die
laufende Instanz — nach jedem Deployment also zunächst nichts.

**Was ausdrücklich nicht passiert: es wird nicht auf dem Anfragepfad geschrieben.** Gemeldet wird aus
Konstruktoren, also potenziell bei jedem Seitenaufbau; auf dem heissen Pfad steht nur ein Vergleich
im Speicher, und ein Hintergrund-Worker schreibt gebündelt. `TouchIntervalHours` sorgt dafür, dass
auch der blosse Zeitstempel einer unveränderten Meldung nicht jedes Mal angefasst wird.

## 52. Eine Freigabe zeigt jetzt auf eine Sache — **Pflicht-Migration (2 Tabellen, 3 Spalten)**

Zweiter Schritt der Objektsicherheit. Eine Vorlage kann ab jetzt **Argumente** führen, und eine damit
erzeugte Freigabe trägt deren **Werte** — also das, worauf sie zeigt.

**Für den Bestand ändert sich nichts.** Eine Vorlage ohne Argumente verhält sich exakt wie bisher: es
gelten allein ihre Pfadmuster. Objektsicherheit bekommt, wer Argumente pflegt.

### 52.1 Die Migration

```
AssetTemplateArgument    AssetTemplateArgumentId, AssetTemplateId, ArgumentName,
                         ArgumentType, Required, SortOrder, ResolverKey
                         UNIQUE (AssetTemplateId, ArgumentName)

AssetTemplateConsumer    AssetTemplateConsumerId, AssetTemplateId, DeclarationKind,
                         DeclarationKey, IsEntryPoint
                         UNIQUE (AssetTemplateId, DeclarationKind, DeclarationKey)

AssetTemplates    + ArgumentEnforcement (int)
SharedAssets      + ArgumentValuesJson (nvarchar(max), null)
                  + RecipientLabel (nvarchar(256), null)
```

`dotnet ef migrations add AssetTemplateArguments` → `database update`. Kein Datenumzug.

**Achtung, eine Eigenheit:** die beiden neuen Tabellen verweisen **logisch** auf die Vorlage, ohne
Fremdschlüssel — die Vorlage ist generisch, und eine echte Beziehung würde die Tabellen in dieselbe
Typkette zwingen (dieselbe Entscheidung wie bei den Mandanten-Referenzen im Billing-Zweig). Die
Datenbank räumt deshalb **nicht** mit auf. Das Toolkit tut es beim Löschen einer Vorlage; wer selbst
Vorlagen löscht, muss Argumente und Endpunkte mitnehmen.

### 52.2 Was ein Argument ist

Name, Typ (`String` | `Int` | `Long` | `Guid` | `Date`), Pflicht — und optional ein **Auflöser**. Der
Typ ist nicht Dekoration, er entscheidet den Vergleich: `04711` und `4711` sind derselbe `Int`, aber
zwei verschiedene `String`. Der Auflöser wird gebraucht, wenn ein Endpunkt ein *Unter*-Objekt kennt
(eine Position statt des Auftrags) und der Host es nach oben normalisieren muss.

**Nicht deklarierte Werte werden abgelehnt.** Ein Wert, den die Vorlage nicht kennt, würde später von
niemandem geprüft — er wäre eine stille Lücke, keine Zusatzangabe.

### 52.3 Zwei Prüfungen, und nur eine ist hart

| Wann | Was | Verhalten |
|---|---|---|
| Freigabe erzeugen | alle Pflichtargumente belegt und typkonform? | **Fehler** — es entsteht keine Freigabe |
| Vorlage ansehen | verlangt ein registrierter Endpunkt diese Argumente? | **Hinweis** in der Maske |

Die zweite darf nicht hart sein: die Registry aus §51 kennt nur, was sich schon einmal gemeldet hat.
Nach einem Deployment ist das zunächst wenig, und „unbekannt" ist dann nicht „falsch".

### 52.4 Breaking: eine Signatur

```csharp
// neu in ISharedAssetAdapter
AssetInfo CreateSharedAsset(string requestPath, AssetTemplateInfo template, string title,
    IDictionary<string, string> argumentValues, string recipientLabel, out string error);
```

Die alte Fassung bleibt und delegiert (ohne Werte). Betrifft euch nur, wenn ihr
`ISharedAssetAdapter` selbst implementiert.

Ebenfalls neu, aber additiv: `AssetInfo` trägt `Arguments`, `Values` und `Enforcement`,
`AssetTemplateInfo` trägt `Arguments`, `FullAssetInfo` trägt `RecipientLabel`.

### 52.5 In der Maske

Die Vorlagen-Seite (`/Security/AssetTemplates`) hat zwei neue Reiter — **Arguments** und
**Endpoints** — und im Bearbeiten-Dialog die **Argument enforcement**:

| Grad | Wirkung |
|---|---|
| `None` | wie bisher: nur Pfadmuster |
| `Confirmed` | ohne Bestätigung der Argumente wird die Antwort nicht ausgeliefert |
| `Strict` | zusätzlich muss jede weitere Bestätigung im selben Kontext dieselben Werte liefern |

**Wirksam wird die Strenge erst mit dem nächsten Schritt** (dem Riegel im Endpunkt). Bis dahin ist
sie eine Einstellung ohne Verhalten — bewusst, damit die Vorlagen vorher gepflegt werden können.

Bei den Endpunkten markiert genau einer den **Einstieg**: aus dessen Route-Vorlage baut die
Teilen-Maske später die URL. Endpunkte, die der Registry unbekannt sind, werden mit einem Fragezeichen
markiert statt abgelehnt.

### 52.6 Der Empfänger

`SharedAssets.RecipientLabel` nimmt auf, an wen eine Freigabe gerichtet ist — typischerweise eine
E-Mail-Adresse. Sie steht **neben** dem Benutzerfilter, nicht darin: `##ANONYMOUS` ist ein exakter
Vergleich, und eine Adresse hineinzufalten würde daraus einen Präfix-Vergleich machen.

**Und sie ist eine Behauptung, kein Nachweis.** Wer den Link hat, ist wer der Link sagt. Für
Zuordnung und Protokoll taugt das, als Identität nicht.

## 53. Der Riegel: nichts geht raus, was nicht bestätigt wurde — **kein Schema-Change**

Dritter Schritt der Objektsicherheit, und der erste mit Wirkung. Ab hier setzt die Strenge aus §52.5
tatsächlich etwas durch.

**Keine Migration.** Wer keine Vorlage mit Argumenten pflegt, merkt nichts.

### 53.1 Die Idee in einem Satz

Rechte werden am **Eintritt** geprüft, das Objekt ist erst am **Ausgang** bekannt — also wird dort
geprüft, und zwar mit Vorgabe *nein*:

> Läuft eine Anfrage in einer Freigabe, deren Vorlage `Confirmed` oder `Strict` verlangt, und hat
> niemand die Argumente bestätigt, wird die fertige Antwort **verworfen** statt ausgeliefert.

Der vergessene Aufruf fällt damit als leere Seite auf und nicht als stilles Loch.

### 53.2 Bestätigen

```csharp
assetContext.Require("orderId", order.OrderId);
assetContext.Require(new Dictionary<string, object> { ["orderId"] = id, ["stage"] = stage });
```

Der richtige Zeitpunkt ist der, an dem der Wert **sicher** bekannt ist:

| Wo | Wann |
|---|---|
| MVC | automatisch aus den gebundenen Werten (siehe 53.3), zusätzlich manuell in der Action |
| Blazor | in `<AssetScope>` bzw. sobald der Datensatz geladen ist |
| FileHandler | **nach** dem Auflösen des Tokens, **vor** dem Streamen |

Läuft keine Freigabe, liefert `Require` true — dieselbe Seite soll ohne Freigabe genauso
funktionieren wie mit.

**Eine Ablehnung ist endgültig.** Wer einmal auf ein fremdes Objekt gezeigt hat, bleibt abgelehnt;
ein späterer richtiger Wert wäscht das nicht weiss.

**Teilweise bestätigt ist nicht bestätigt**: es zählen *alle* Pflichtargumente. Sonst genügte es, das
harmloseste von zweien zu belegen.

### 53.3 MVC: `UseSharedAssetGuard()`

```csharp
services.UseSharedAssetGuard();
```

Registriert einen Filter, der **nach dem Model-Binding** greift, die gebundenen einfachen Werte als
Bestätigung anbietet (Namensgleichheit) und nach der Action prüft, ob eine Bestätigung vorliegt.
Fehlt sie, wird die Antwort verworfen (403).

Gebundene **Modelle** werden nicht angeboten — der Name eines Modellparameters sagt nichts über das
geteilte Objekt. Wer aus einem Modell bestätigen will, ruft `Require` selbst; dort ist bekannt,
welche Eigenschaft gemeint ist.

### 53.4 Blazor: `<AssetScope>`

Dort gibt es keinen Ausgang, aber eine Render-Grenze:

```razor
<AssetScope Args="@(new Dictionary<string, object> { ["orderId"] = Id })">
    @* entsteht erst, wenn die Argumente bestätigt sind *@
</AssetScope>
```

Ohne aktive Freigabe ist die Komponente durchsichtig. Ist der Zugriff abgelehnt, bleibt sie per
Vorgabe **leer** — das ist gegenüber dem Besucher ehrlicher als eine Meldung, die verrät, dass es das
Objekt gibt. Über `Refused` lässt sich das überschreiben.

### 53.5 `Confirmed` gegen `Strict` — der Unterschied ist der Circuit

| Grad | Wirkung |
|---|---|
| `Confirmed` | eine Bestätigung gilt für den ganzen Kontext |
| `Strict` | eine Bestätigung verfällt mit dem Vorgang (`ResetConfirmation`) |

In MVC macht das keinen Unterschied: jede Anfrage hat ihren eigenen Scope. **Im Blazor-Circuit
schon** — der lebt länger als ein Vorgang, und unter `Confirmed` würde eine einmalige Bestätigung
alles Weitere mitdecken. `<AssetScope>` und der MVC-Filter rufen `ResetConfirmation` von sich aus;
wer selbst einen Vorgang beginnt, ruft es ebenfalls.

### 53.6 Unter-Objekte: der Auflöser

Kennt ein Endpunkt nur ein Unter-Objekt — eine Position statt des Auftrags, eine Datei statt des
Vorgangs —, dann normalisiert der Host nach oben:

```csharp
public class OrderOfPositionResolver : IAssetArgumentResolver
{
    public string Key => "order-of";

    public bool TryResolve(string targetArgument, string sourceArgument, object sourceValue,
        out object resolvedValue) { /* … */ }
}
```

Registriert als `IAssetArgumentResolver`, benannt am Argument der Vorlage (Feld **Resolver key**).
**Einmal je Argumenttyp, nicht je Endpunkt** — das ist der ganze Grund für dieses Konstrukt.

`false` ist dabei kein Fehler, sondern heisst „nicht zuständig oder kein Bezug". Der Zugriff gilt
dann als nicht bestätigt, und ob trotzdem etwas rausgeht, entscheidet die Strenge.

### 53.7 Ein Argument, das die Freigabe nicht kennt

… ist weder eine Bestätigung noch eine Verletzung — es ist schlicht nicht ihre Ebene. `Require`
liefert dann false, solange noch nicht vollständig bestätigt wurde, setzt aber **nicht** auf
abgelehnt. So kann ein Endpunkt seine Werte bedenkenlos anbieten, ohne die Freigabe zu kennen.

## 54. Teilen und Freigaben verwalten — **kein Schema-Change**

Vierter Schritt. Ab hier ist der Mechanismus **ohne Host-Code bedienbar** — vorher entstanden
Freigaben ausschliesslich über eigenen Code oder direkt in der Datenbank.

**Keine Migration.**

### 54.1 Teilen im Kontext: `<ShareButton />`

```razor
@* auf der Seite, auf der geteilt wird *@
<ShareButton Context="@(new Dictionary<string, string> { ["orderId"] = Id.ToString() })" />
```

Der Knopf **erscheint nur, wenn hier überhaupt etwas zu teilen ist** — welche Vorlagen passen,
entscheidet der Adapter aus Pfad, Berechtigung und Feature. Sonst rendert er nichts. Er entscheidet
das bei **jedem** Seitenwechsel neu (seit PRE198): er hängt am Navigationsereignis, nicht bloss an
seinen Parametern, sonst zeigte er im Mantel die Vorlagen der Seite, auf der man einmal war.

**Beim Einrichten die häufigste Ursache für „der Knopf kommt nicht":** ein **abgelaufenes**
`RequiredFeature` der Vorlage. `GetFeatures` filtert hart auf das Aktivierungsfenster der
`TenantFeatureActivations` — eine abgelaufene Zeile ist im Datenbestand vorhanden und sieht auf den
ersten Blick richtig aus, das Feature gilt aber nicht mehr, die Vorlage fällt aus der Auswahl und
der Knopf rendert nichts. Nicht nur ein *fehlendes* Feature lässt ihn verschwinden, auch ein
abgelaufenes. (`Features.Enabled` steht daneben und meint etwas anderes: den Katalogeintrag, nicht
die Aktivierung beim Mandanten.)

Der Dialog zeigt die Argumente der gewählten Vorlage in *deren* Reihenfolge und belegt sie aus
`Context` vor. Genau dafür gibt es die Konsumenten-Registry aus §51: ohne Vorbelegung müsste der
Benutzer eine Nummer abtippen, die zwei Zentimeter weiter oben auf dem Bildschirm steht.

Wird die Eingabe von der harten Prüfung abgelehnt, **bleibt der Dialog stehen** und zeigt, welches
Argument fehlt oder nicht passt — statt sich zu schliessen und den Benutzer raten zu lassen.

Der fertige Link erscheint in einem eigenen Dialog mit Kopieren-Knopf. Absichtlich nicht als
Meldung, die nach drei Sekunden verschwindet: der Link **ist** das Ergebnis.

**Die Reichweite ist ab PRE199 eine Pflichtangabe im Dialog** — ohne Vorbelegung, weil eine Vorgabe
hier eine unausgesprochene Entscheidung darüber wäre, wer an fremde Daten kommt. Drei Möglichkeiten:

| Auswahl | was gespeichert wird | wer hineinkommt |
|---|---|---|
| *Anyone signed in who has the link* | Benutzerfilter `%` | jeder angemeldete Benutzer mit dem Link, **auch aus fremden Mandanten** |
| *Only these users* | die genannten Benutzerkennungen als Benutzerfilter | nur diese |
| *Only members of these tenants* | die genannten Mandanten als Mandantenfilter | wer für einen davon berechtigt ist |

Der Haken *Works without signing in* ersetzt die Auswahl: dort **ist** „ohne Anmeldung" die Reichweite
(Benutzerfilter `##ANONYMOUS`). Ad-hoc-Tickets brauchen sie ebenfalls nicht — sie werden nirgends
gespeichert und beziehen ihre Rechte aus der Vorlage.

**Merke: der Mandantenfilter wird gegen die Mandanten des AUFRUFERS geprüft**, nicht gegen den der
Freigabe. Wollt ihr, dass jemand aus einem fremden Mandanten hereinkommt, ist *Anyone signed in* die
Wahl — der Mandant der Freigabe ist nicht das Tor, sondern die Wirkung dahinter: wer hereinkommt,
arbeitet für diese Anfrage in ihm.

Die Empfängerangabe ist an alledem **nicht** beteiligt — sie ist eine Notiz und kein Nachweis, und sie
entscheidet über gar nichts. Alle Filter lassen sich in der Übersicht nachträglich ändern.

Eine Freigabe **ohne** jede Reichweite entsteht nicht mehr: der Adapter lehnt sie ab, statt einen Link
auszugeben, den niemand einlösen kann.

**Altbestand: Freigaben aus PRE197/PRE198 haben gar keine Reichweite** und funktionieren deshalb für
niemanden — der Link entsteht, der Aufruf endet im 404. Sie sind nicht kaputt, nur leer: einmal in der
Übersicht bearbeiten und die Filter setzen (oder neu anlegen) genügt. Im Log stand dazu
`Shared asset '…' is not accessible for the current requestor`.

### 54.2 Die Übersicht: `/Account/Shares`

Je Mandant, mit den Angaben, auf die es ankommt:

| Spalte | warum sie da ist |
|---|---|
| **Points at** | die Argumentwerte (`orderId=4711`). Ist die Freigabe **ohne** Objektbindung, steht dort der Pfad in Warnfarbe — sie gilt dann für alles, was die Pfadmuster zulassen |
| **Reach** | `no sign-in` (anonym), `everyone` (Platzhalter `%`), und die Empfängerangabe. Die zwei Zeilen, die in einer Übersicht auffallen müssen |
| **Valid** | das Gültigkeitsfenster, oder „unlimited" |

Drei Aktionen: Link zeigen, Links **ungültig machen**, löschen.

### 54.3 Links zurückziehen, ohne die Freigabe zu löschen

Neu am Adapter: `RotateAnonymousToken(assetKey)`. Es erneuert das Geheimnis der Freigabe — **jeder
bereits verschickte anonyme Link hört auf zu funktionieren**, die Freigabe selbst bleibt mit ihren
Argumenten und Filtern bestehen.

Das ist der einzige Weg, einen verteilten Link zurückzuziehen, ohne alles wegzuwerfen. Deshalb steht
er in der Maske.

### 54.4 Breaking: der Adapter kann mehr

```csharp
// neu in ISharedAssetAdapter
SharedAssetListItem[] ListSharedAssets(string search, int skip, int take, out int total);
bool RotateAnonymousToken(string assetKey);
string CreateLink(AssetInfo info, string origin);
string CreateAnonymousLink(AssetInfo info, string origin);
```

Die beiden Link-Überladungen gibt es, weil ein Blazor-Circuit **keine laufende Anfrage** hat — die
bestehenden `HttpContext`-Fassungen bleiben und delegieren. `RecipientLabel` wird von
`UpdateSharedAsset` jetzt mitgeführt.

Betrifft euch nur, wenn ihr `ISharedAssetAdapter` selbst implementiert.

### 54.5 Eine Freigabe nachträglich ändern

Über den Bearbeiten-Knopf in der Übersicht: Titel, Gültigkeitsfenster, Empfängerangabe und vor allem
**wer sie benutzen darf**. Die Filterlisten zeigen die beiden Platzhalter als eigene Knöpfe:

| Platzhalter | Bedeutung |
|---|---|
| `%` | alle, die die Freigabe erreichen können |
| `##ANONYMOUS` | ohne Anmeldung (nur bei Benutzerfiltern sinnvoll) |

Sie stehen dort als Knopf und nicht als Text zum Abtippen, weil ein Tippfehler in einem dieser Werte
einen Filter ergibt, der auf niemanden passt — also eine Freigabe, die stillschweigend niemanden
hereinlässt. Steht `%` in einer der Listen, warnt der Dialog deutlich.

**Nicht änderbar ist, worauf die Freigabe zeigt.** Die Argumentwerte stehen seit dem Anlegen fest;
sie nachträglich umzubiegen hiesse, einen bereits verschickten Link stillschweigend auf ein anderes
Objekt zu richten. Wer etwas anderes teilen will, teilt etwas anderes.

Die vollen Angaben — Gültigkeit und Filter — bekommt nur zu sehen, wer die Freigabe auch verwalten
darf; das entscheidet der Adapter anhand der Berechtigung der Vorlage.

### 54.6 Zwei Namen, die sich ähnlich sehen

Beim Bauen der Übersicht aufgefallen und hier festgehalten, weil es sonst jemanden Zeit kostet:

| Zeichenkette | wo | wofür |
|---|---|---|
| `##ANONYMOUS` | **Filter am Asset** (`SharedAssetUserFilter.LabelFilter`) | erlaubt den anonymen Zugang |
| `#ANONYMOUS#` | **Name des Besuchers** (`ClaimTypes.Name` des anonymen Prinzipals) | wie er im Protokoll heisst |

Sie werden **nirgends miteinander verglichen**. Wer eine Freigabe anonym zugänglich machen will,
trägt `##ANONYMOUS` in die Benutzerfilter ein.

### 54.5a Die Vorlage bestimmt die Teilen-Maske — **Pflicht-Migration (1 Spalte)**

```
AssetTemplates  + ShareDialogConfig (nvarchar(max) / text, null)
```

`dotnet ef migrations add AssetTemplateShareDialog` → `database update`. **Eine Vorlage ohne diese
Angabe verhält sich unverändert** — alles sichtbar, alles mit den bisherigen Vorgaben.

Der Fall dahinter: eine Vorlage, bei der alles vorher feststeht. Der QR-Code am Ladeneingang ist immer
anonym, immer gespeichert, führt kein Argument und heisst immer gleich — übrig bleibt eine einzige
Entscheidung, nämlich „ja, jetzt ausstellen". Wer dafür eine Meinung über *„Temporary — store nothing"*
bilden muss, kreuzt es irgendwann versehentlich an und druckt einen Aushang, der nach einer Stunde tot
ist.

Gepflegt wird das in der Vorlagen-Maske, je Feld eine Zeile: **wird gezeigt** und **Vorbelegung**. Die
beiden Angaben stehen nebeneinander, weil sie nur zusammen eine Aussage ergeben. Gespeichert wird JSON:

```json
{
  "Title":     { "Value": "Self-Checkout", "Visible": false },
  "AdHoc":     { "Value": false,           "Visible": false },
  "Anonymous": { "Value": true,            "Visible": false },
  "Recipient": { "Visible": false },
  "Lifetime":  { "Value": 60,              "Visible": false },
  "Reach":     { "Visible": false }
}
```

| | |
|---|---|
| `Visible` fehlt | sichtbar, wie heute |
| `Value` fehlt | die bisherige Vorgabe |
| **`Visible: false`** | **fest** — nicht gezeigt und beim Teilen nicht änderbar. Ausgeblendet heisst „die Vorlage hat entschieden", nicht „eingeklappt" |
| Vorbelegung bei sichtbarem Feld | ein Angebot: der Benutzer darf es ändern |

**Merke: ein ausgeblendetes Pflichtfeld ohne Vorbelegung ist ein Konfigurationsfehler** — Titel immer,
Reichweite dann, wenn die Freigabe weder anonym noch temporär ist. Er wird in **beiden** Masken
angezeigt: beim Bearbeiten der Vorlage, wo er entsteht, und beim Öffnen der Teilen-Maske, wo er wirkt.
Nicht erst beim Ausstellen, wo er nur noch „geht nicht" bedeutet.

**Merke: unlesbares JSON verhindert nichts.** Es steuert die *Bedienung*, nicht den Zugriff — wer wegen
eines Tippfehlers die Maske gar nicht mehr öffnen kann, hat ein grösseres Problem als eine fehlende
Vorbelegung. Es gilt dann der heutige Dialog, und der Grund steht im Log.

**Zum Schnitt:** der Kern reicht den Text ungedeutet durch (`AssetTemplateInfo.ShareDialogConfig`);
ausgewertet wird er in den AdminViews (`ShareDialogOptions`). Welche Bedienelemente eine Maske hat, ist
ihre Sache — und eines davon, die **Reichweite**, existiert überhaupt nur dort: sie fasst Benutzer- und
Mandantenfilter zu einer Frage zusammen, die man einem Menschen stellen kann.

### 54.6a Einen laufenden Link weiterreichen: `<ShareCurrentButton />`

```razor
@* im Mantel, neben dem <ShareButton /> *@
<ShareCurrentButton />
```

**Nicht zu verwechseln mit `<ShareButton />`** — der stellt eine **neue** Freigabe aus, dieser reicht
die **bestehende** herum:

| | `<ShareButton />` | `<ShareCurrentButton />` |
|---|---|---|
| Was passiert | `CreateAsync` legt eine Freigabe an | nichts wird angelegt |
| Was der Benutzer sieht | Vorlagenwahl, Titel, Reichweite … | direkt den Link mit QR-Code |
| Sichtbar wenn | an dieser Stelle etwas teilbar ist | hier gerade eine **gültige** Freigabe läuft |
| Braucht Ausstellungsrecht | ja (Vorlage) | nein — wer den Link hat, hat ihn |

Der Fall dahinter: zwei Leute sollen an **demselben** Vorgang arbeiten — derselbe Warenkorb auf einem
zweiten Telefon. Eine zweite Freigabe wäre dafür die falsche Antwort. Sie wäre ein zweites Geheimnis
mit eigener Frist, das beim Aufräumen einzeln eingezogen werden muss; sie stünde als zweite Zeile im
Protokoll, wo ein Vorgang stattgefunden hat; und sie setzte voraus, dass der Weitergebende überhaupt
ausstellen darf — was bei einem anonymen Besucher an der Vorlage hängt und für „hier, mein Link"
niemanden interessiert.

Gezeigt wird die **laufende Adresse** (`NavigationManager.Uri`); sie trägt Abschnitt, Mandant und
Pfad bereits. Der Dialog ist derselbe wie beim Ausstellen, also mit Kopieren, QR-Code, PNG und Druck
(§54.7) — und bei einer befristeten Freigabe **mit der Restlaufzeit**, denn das ist die nächste Frage,
die der Empfänger hat.

**Merke: sichtbar wird der Knopf über `AssetContext`, nicht über `HasAsset`.** Letzteres beantwortet
der Pfad allein und sagt nur, dass ein Abschnitt *da* ist — nicht, dass er noch auf etwas Gültiges
zeigt. Sonst reichte man den Link einer abgelaufenen, widerrufenen oder von der Gültigkeitsregel
beendeten Freigabe weiter, also eine Sackgasse.

### 54.7 Der QR-Code zum Link

Im Link-Dialog — dem beim Anlegen **und** dem aus der Übersicht — steht der Knopf *Show QR code*. Er
zeigt den Code, lässt ihn als **PNG speichern** und **drucken**. Gedacht für den Weg, den ein Link
sonst nicht geht: auf ein Mobilgerät, an dem niemand eine solche URL abtippt, und auf ein Blatt, an
dem nichts anklickbar ist.

**QR zuerst:** Wo der Link einem Gegenüber hingehalten statt verschickt wird (Kasse, Aushang, zweites
Telefon), nehmen `<ShareButton QrFirst="true" />` und `<ShareCurrentButton QrFirst="true" />` die
Reihenfolge um: der Dialog öffnet direkt mit dem Code, das Linkfeld steht hinter *Show link*, *Copy*
bleibt unten. Scheitert der Code oder das Kopieren, klappt das Linkfeld von selbst auf. Wer
`ShareLinkDialog` selbst öffnet, setzt denselben Parameter `QrFirst`. Vorgabe ist `false` — bestehende
Stellen verhalten sich unverändert.

Der Ausdruck trägt den **Titel der Freigabe** und den Link im Klartext unter dem Code — damit ein
Aushang auch dann brauchbar bleibt, wenn die Kamera nicht mitspielt. Der Titel benennt auch die
gespeicherte Datei (`auftrag-4711-lieferschein-qr.png`).

**Kein Schema-Change, keine Registrierung.** Das Bild entsteht auf dem Server (QRCoder, dieselbe
Bibliothek wie in der Authenticator-Maske), das Speichern und Drucken übernimmt ein Modul, das der
Dialog bei Bedarf lädt — es gehört zu den statischen Dateien des AdminViews-Pakets und braucht weder
`AddToolkitClientScript` noch `<ITVentureReferences />`.

**Wie gross wird so ein Code?** Gemessen, nicht geschätzt — die Linklänge folgt aus
`SharedAssetPath.BuildSegment`:

| Linkform | Zeichen | Module | woher die Länge kommt |
|---|---|---|---|
| angemeldeter Empfänger | ~96 | 49 × 49 | Ursprung + `/~` + Base64Url des AssetKey (Guid `"N"` → 43) + Mandant + Pfad |
| anonym | ~250–271 | 69–73 | zusätzlich `.` + das verschlüsselte Token: 2 Byte Längen + 32 Byte Salt + 16 Byte IV + 80 Byte Nutzlast → 174 Zeichen |
| Ad-hoc-Ticket, kleine Nutzlast | ~535 | 97 × 97 | `/~!` + Mandant + das verschlüsselte Ticket-JSON |
| Ad-hoc-Ticket, viele Argumentwerte | ~940 | 125 × 125 | dito, mit grösserem JSON |

**Der anonyme Link ist der Normalfall für ein Mobilgerät, und er ist mit ~70 Modulen völlig
unauffällig.** Die Grenze liegt bei dieser Fehlerkorrekturstufe (ECC M) erst bei rund **2300
Zeichen** — mehr als doppelt so viel, wie das grösste Ticket braucht. Auch Tickets passen also;
ihr Code wird nur dichter und will entsprechend gross gedruckt werden (der Ausdruck setzt 90 mm an,
das sind bei 125 Modulen noch 0,7 mm je Modul).

Reicht es doch einmal nicht — ein Ticket mit sehr vielen oder sehr langen Argumentwerten —, sagt der
Dialog das als Satz und zeigt weiterhin den Link. Er wirft nichts um.

## 55. Freigaben, die nirgends stehen — **Pflicht-Migration (1 Tabelle, 3 Spalten)**

Fünfter Schritt: **Ad-hoc-Tickets**. Eine Freigabe, die nicht in der Datenbank landet, sondern
verschlüsselt in der URL reist. Gedacht für den schmalen Fall — **ein Objekt, ein Empfänger, kurze
Frist**.

Der Anwendungsfall: ein Einstiegspunkt legt einen Auftrag an und gibt einen Schlüssel aus, der auf
genau diesen zeigt und nur so lange gilt, wie der Vorgang dauert. Dafür eine Zeile in der Datenbank
anzulegen, die danach niemand mehr braucht, wäre Ballast.

### 55.1 Die Migration

```
RevokedAssetTicket   RevokedAssetTicketId, Nonce (unique), ExpiresUtc, RevokedUtc

AssetTemplates  + AllowAdHoc (bit, default 0)
                + MaxAdHocMinutes (int, default 60)
                + ValidityRuleKey (nvarchar(128), null)
```

`dotnet ef migrations add AssetAdHocTickets` → `database update`.

**Bestehende Vorlagen erlauben keine Tickets** (`AllowAdHoc` = 0). Das ist Absicht: was sich nicht
einzeln zurückziehen lässt, soll eine Entscheidung sein und keine Voreinstellung.

### 55.2 Die Form

```
/~!{Base64Url(Mandant)}.{verschlüsselte Nutzlast}/{mandant}/rest
```

Der **zweite Marker** `!` sagt dem Parser vor jedem Datenbankzugriff, ob es überhaupt etwas
nachzuschlagen gibt. Der **Mandant steht im Klartext** — ohne ihn liesse sich der Schlüssel zum
Entschlüsseln nicht bestimmen; bei Hosts mit Mandant im Pfad steht er ohnehin in derselben URL.

In der Nutzlast: Vorlage, **Mandant**, Argumentwerte, Pfad, Gültigkeitsfenster, eine Kennung und
optional der Empfänger. Verschlüsselt mit dem Mandantenschlüssel — dasselbe Primitiv wie beim anonymen
Token.

**Merke: „Mandantenschlüssel" ist eine Kette, kein Versprechen.** `EncryptForScope` nimmt
`Tenants.TenantPassword`, wenn es gesetzt ist, und fällt sonst auf die **anwendungsweite**
Verschlüsselung zurück. Ob ein Mandant einen eigenen Schlüssel hat, entscheidet sein Entstehungsweg:
das Onboarding legt immer einen an, die Mandanten-Maske der AdminViews **nie**, die Telerik-Masken nur
mit `UseExplicitTenantPasswords`. Deshalb steht der Mandant seit PRE231 **auch in der Nutzlast** und
wird nach dem Entschlüsseln gegen den Namen aus der URL geprüft — sonst wäre die Zugehörigkeit eines
Tickets im Fallback-Fall gar nicht gesichert (§55.3).

**Rechte reisen nicht mit.** Im Ticket steht nur, *welche Vorlage* gemeint ist; die Rechte stehen an
der Vorlage. Das hält die URL kurz — und gibt einen Grob-Widerruf: **wer `AllowAdHoc` an der Vorlage
abschaltet, entwertet alle Tickets, die auf sie zeigen.**

### 55.3 Was beim Auflösen geprüft wird

| Prüfung | wenn sie fehlschlägt |
|---|---|
| Entschlüsseln und Lesen | abgelehnt — verändert, mit fremdem Schlüssel erzeugt oder kaputt; die Unterscheidung wäre nur für einen Angreifer nützlich |
| **Mandant der Nutzlast = Mandant der URL** | abgelehnt — der Name in der URL hat nur den Schlüssel *gewählt*, bewiesen hat er nichts |
| Ortsbindung — **je nach Frager verschieden**, siehe §55.10 | abgelehnt |
| Gültigkeitsfenster | abgelehnt |
| Sperrliste | abgelehnt |
| Vorlage vorhanden **und** erlaubt Tickets | abgelehnt |
| Gültigkeitsregel des Hosts — **nicht hier**, sondern beim Seitenaufruf, siehe §55.11 | abgelehnt |

Jede Ablehnung schreibt eine Zeile ins Log. Der Empfänger sieht sonst nur eine Seite ohne Inhalt und
meldet „der Link geht nicht".

### 55.4 Gültigkeit als Bedingung statt als Datum

„Bis der Auftrag abgeschlossen ist" ist kein Ablauf. Wer das als Frist nachbaut, liegt immer daneben.
Deshalb benennt die Vorlage eine Regel, die der Host implementiert:

```csharp
public class OpenOrderRule : IAssetValidityRule
{
    public string Key => "order-open";
    public bool IsValid(AssetArgumentValues values) { /* … */ }
}
```

Registriert als `IAssetValidityRule`, benannt im Feld **Validity rule** der Vorlage.

**Eine benannte, aber nicht registrierte Regel führt zur Ablehnung** — mit `LogError`. Sie zu
ignorieren hiesse, eine Freigabe länger gelten zu lassen, als jemand gemeint hat.

### 55.5 Zurückziehen

Ein Ticket steht nirgends, also lässt es sich nicht löschen. Drei Mittel, in dieser Reihenfolge:

1. **Die Frist** — kurz, aus der Vorlage begrenzt. Das ist der Hauptgrund, warum ein nicht
   widerrufbarer Link vertretbar ist.
2. **Die Sperrliste** (`RevokeTicket(nonce, expiresUtc)`) — sie enthält nur *widerrufene* Kennungen,
   nicht ausgegebene. Ein Ticket, das niemand zurückzieht, hinterlässt keine Zeile. `ExpiresUtc` ist
   die Frist des Tickets; danach darf die Zeile weg, sonst wächst die Tabelle nur.
3. **`AllowAdHoc` abschalten** — der Holzhammer, der alle Tickets einer Vorlage entwertet.

### 55.6 In der Maske

Der Teilen-Dialog hat einen Schalter **„Temporary — store nothing"** mit Frist, die Vorlagen-Maske
die drei neuen Einstellungen. Wer ein Ticket erzeugt, sieht den Link **genau einmal**: es gibt
hinterher nichts, was man auflisten oder erneut abrufen könnte — die URL ist die einzige
Ausfertigung. Entsprechend erscheinen Tickets auch **nicht** unter `/Account/Shares`.

### 55.7 Breaking: drei Methoden am Adapter

```csharp
string CreateAdHocTicket(string requestPath, AssetTemplateInfo template,
    IDictionary<string, string> argumentValues, string recipientLabel, TimeSpan? lifetime,
    string origin, out string error);
AssetInfo GetTicketInfo(string tenantName, string payload, ClaimsPrincipal requestor);
bool RevokeTicket(string nonce, DateTime expiresUtc);
```

Ebenso neu am `ISharedAssetContext`: `SegmentKind`, `TicketTenant`, `TicketPayload`. Betrifft euch
nur bei eigener Implementierung.

### 55.8 BEHOBEN (PRE231): anonyme Ad-hoc-Tickets meldeten niemanden an — **alle Tickets neu ausgeben**

Gemeldet aus einem Host beim ersten Durchstich (`BUG-PRE230-AdHocTicket-Anonymous-Authentication.md`).
**Jedes anonyme Ticket endete im 404.** Gespeicherte anonyme Freigaben funktionierten in derselben
Anwendung, mit derselben Vorlage und denselben Rechten — was die Suche in die falsche Richtung schickte.

**Ursache:** `AnonymousAssetAuthenticationHandler` authentifizierte ausschliesslich über
`AssetKey` + `AccessToken`. Bei einem Ticket sind **beide `null`** — der Kontext füllt dort
`TicketTenant`/`TicketPayload`. Der Aufruf lautete also `Execute(null, null)`, fand nichts, meldete
kein `denied`, und der Handler antwortete `NoResult`. `GetTicketInfo` hing allein an
`SharedAssetContext.Info` und lief damit erst *nach* der Anmeldung, die es nie gab.

**Das Tückische war die Stille.** Der `NoResult`-Zweig protokollierte nichts, während `GetTicketInfo`
jeden seiner Fehlerpfade sauber meldet — das Ausbleiben dieser Meldungen las sich wie „Prüfung
bestanden", nicht wie „Methode lief nie". Übrig blieb eine Zeile aus `TenantPathPrefixMiddleware`, die
vier Ursachen nannte, von denen keine zutraf.

Behoben:

| | |
|---|---|
| **Der Handler löst Ticket-Abschnitte selbst auf** | vor dem Zweig für gespeicherte Freigaben; er geht über `ISharedAssetContext.CurrentAsset`, das für ein Ticket `GetTicketInfo` bemüht |
| **Ein ungültiges Ticket ist eine Ablehnung**, kein `NoResult` | `NoResult` hiesse „dieses Schema ist nicht zuständig" und schickt den Suchenden woanders hin |
| **Der Besucher heisst `#ANONYMOUS#`** | **nicht** die Nonce des Tickets, auch wenn die naheliegt: drei Stellen unterscheiden den anonymen Besucher genau an diesem Namen von einem echten Benutzer (`KnownVisitor`, `SharedAssetContext`, `AssetAccessRecorder`). Die Nonce steht ohnehin im Protokoll — `SharedAssetAccess.TicketNonce` trägt sie, dafür war die Spalte da |
| **Der stille Zweig spricht** | der `NoResult` für Links an angemeldete Empfänger schreibt jetzt eine Debug-Zeile, und die Ursachenliste der `TenantPathPrefixMiddleware` nennt den Mandantenfall mit |
| **Der erste Guard in `GetTicketInfo`** | kehrte ohne Logzeile zurück; er unterscheidet jetzt „Übernahme abgeschaltet" (Debug) von „Abschnitt unvollständig" (Warning) |

**Was ihr tun müsst: alle ausgegebenen Ad-hoc-Tickets neu erzeugen.** Nicht wegen des Handlers — der
ändert am Format nichts —, sondern wegen der Mandantenbindung aus §55.2/§55.3: ein Ticket ohne
`TenantName` in der Nutzlast wird ab jetzt abgelehnt. Gespeicherte Freigaben sind **nicht** betroffen,
ihre Links bleiben gültig. Da Tickets ohnehin kurzlebig sind (`MaxAdHocMinutes`), erledigt sich das in
den meisten Anwendungen von selbst.

### 55.9 Vier Dinge, die beim Einrichten Zeit kosten

Alles aus demselben Bericht, alles kein Fehler — aber nirgends zusammenhängend aufgeschrieben:

1. **Ein Feature braucht beide Hälften.** Der anonyme Besucher bringt nur mit, was die Vorlage
   *gewährt*. `AssetTemplates.FeatureId` ist die **Voraussetzung** („hier darf geteilt werden"),
   `AssetTemplateFeatures` die **Gewährung** („der Besucher bekommt es"). Wer nur die erste setzt,
   bekommt einen Link, der sich öffnen lässt und dann an einem Feature-Gate scheitert. Bei
   Berechtigungen ist es dasselbe Paar: `RequiredPermission` gegen `AssetTemplateGrants`.
2. **`SharedAssetInfoProvider` gehört in `TrustedFullAccessComponents`** (mit `ShowAllTenants`). Ohne
   den Eintrag steht je Anfrage *„No Trust Configuration found for the caller … No special permissions
   will be granted."* im Log. Das ist nicht die Ursache eines 404, aber es verrauscht das Log genau
   dann, wenn man es liest.
3. **`origin` ist die Autorität, nicht `BaseUri`.** `CreateAsync(user, request, origin)` hängt seine
   Segmente an, was ihr hereinreicht. Auf einer Seite, die selbst hinter einer Freigabe läuft, ergibt
   `NavigationManager.BaseUri` eine Adresse mit zwei Freigabe- und zwei Mandantensegmenten. Richtig ist
   `new Uri(Navigation.BaseUri).GetLeftPart(UriPartial.Authority)` — so macht es `<ShareButton />`.
4. **Einen Freigabe-Link nicht über den Circuit ansteuern.** `TenantUrlGuard` hält das aktuelle Präfix
   fest, auch gegen `NavigateTo(link, forceLoad: true)`. Das Ergebnis sieht aus wie der `origin`-Fehler
   aus Punkt 3 — doppeltes Präfix, 404 —, hat aber eine andere Ursache. Für den Sprung auf eine
   **andere** Freigabe ist `window.location.replace` der Weg.

### 55.10 BEHOBEN (PRE232): die Anmeldung prüfte zu viel

Direkte Folge von §55.8: der Anmeldeweg lief über `CurrentAsset` und damit durch die **volle**
Prüfung von `GetTicketInfo` — Ortsprüfung gegen den laufenden Pfad und Gültigkeitsregel. Beides kann
dort nicht stehen (`BUG-PRE231-AdHocTicket-Location-And-Scope.md`):

| | |
|---|---|
| Der Pfad ist **noch nicht kanonisch** | `Canonical()` schneidet den Mandanten über `IPermissionScope.PermissionPrefix` ab, und der wird erst von `UseTenantPathPrefix` gesetzt — also **nach** der Anmeldung. Ein Muster wie `^/checkout/\d+$` konnte nie passen |
| Die Anmeldung läuft je **Anfrage**, nicht je Vorgang | `blazor.web.js`, CSS, Bilder tragen denselben Freigabe-Abschnitt und wurden gegen das Pfadmuster **der Seite** geprüft. Sie fielen alle durch: die Seite meldete sich an, ihre Bestandteile nicht — bei `prerender: false` eine **weisse Seite** ohne Fehlermeldung |
| Es gibt noch keinen **Geltungsbereich** | die Gültigkeitsregel des Hosts liest fast immer Fachdaten; ohne Geltungsbereich bleibt die Verbindungskonstante unaufgelöst, und sie bekommt eine **leere Verbindungszeichenfolge** |

Die Aufteilung ab jetzt — **zwei Frager, zwei Fragen**:

| | fragt | prüft |
|---|---|---|
| **Anmeldung** (`AnonymousAssetAuthenticationHandler`, `AssetDrivenClaimsTransformation`) | „ist dieses Ticket echt und gültig?" | entschlüsseln, Mandant, `NotBefore`/`NotAfter`, Widerruf, Vorlage samt `AllowAdHoc` — und den **`RootPath` des Tickets** gegen das Pfadmuster |
| **Riegel** (`IsLegitSharedAssetPath` → `VerifyRequestLocation`, `AssetScope`) | „darf hier und jetzt etwas herausgehen?" | zusätzlich den **laufenden** Pfad und die **Gültigkeitsregel**, einmal je Vorgang |

Der `RootPath` steht im Ticket, ist beim Ausstellen kanonisch gespeichert und hängt nicht an der
laufenden Anfrage. Damit bleibt das Ticket an das gebunden, wofür es ausgestellt wurde, ohne über die
Unterressourcen der Seite zu stolpern — und die Ortsbindung ist **nicht** bloss verschoben, sondern an
beiden Stellen da.

**Dazu eine vierte Blindstelle derselben Familie**, die im Bericht fehlt und den Fix erst tragfähig
macht: **alles, was am `AssetKey` hängt, kannte Tickets nicht.** `VerifyRequestLocation` schlägt über
`AssetIsAccessible` in `SharedAssets` nach — ein Ticket hat dort keine Zeile —, und
`IsLegitSharedAssetPath` baute die Asset-Sicht über `GetAssetInfo(assetKey)`, was für ein Ticket
`null` ergab. Der Riegel konnte den Ort für ein Ticket also gar nicht prüfen; „in den Riegel
verschieben" war das Nachrüsten einer fehlenden Prüfung, nicht das Verschieben einer vorhandenen.
Beide Stellen unterscheiden jetzt nach `SegmentKind`.

**Breaking am Vertrag:** `ISharedAssetAdapter.GetTicketInfo` bekommt `bool forAuthentication = false`,
`ISharedAssetContext` die Eigenschaft `AuthenticationAsset`. Betrifft euch nur bei eigener
Implementierung. **Wer selbst authentifiziert, nimmt `AuthenticationAsset` und nicht `CurrentAsset`** —
für eine gespeicherte Freigabe ist beides dasselbe, bei einem Ticket ist es der Unterschied zwischen
einer Seite und einer weissen Seite.

### 55.11 BEHOBEN (PRE233): die Gültigkeitsregel lief im Plugin-Ladevorgang

Folgefehler von §55.10 (`BUG-PRE232-ValidityRule-Inside-PluginLoad.md`). Die Regel dorthin zu
verschieben, wo Geltungsbereich und Pfad stehen, war richtig — die gewählte Stelle war es nicht:

```
WebPluginHelper   VerifyUserPermissions([plugin.UniqueName], …)   ← beim Laden JEDES Plugins
  → IsLegitSharedAssetPath → VerifyRequestLocation → GetTicketInfo → Gültigkeitsregel
      → Lease() → PluginFactory: "There already is a plugin-load in progress in this thread!"
```

**`IsLegitSharedAssetPath` hängt an jeder Berechtigungs- und Feature-Prüfung des Toolkits**
(`VerifyActivatedFeatures`, `VerifyUserPermissions`, `GetUserPermissions`, `GetUserIds`) — und die
läuft beim Laden jedes Plugins. Die Regel bekam damit 138 Aufrufe je Seitenaufruf ab und lief dabei
**innerhalb** eines Ladevorgangs, wo sie per Bauart selbst kein Plugin leasen kann. Sie muss `false`
liefern (fail closed), und die Freigabe fällt: wieder eine weisse Seite.

**Die Regel wird ab jetzt beim Auflösen einer Freigabe überhaupt nicht mehr gefragt.** Sie ist ein
eigener Schritt am Adapter:

```csharp
// neu in ISharedAssetAdapter
bool VerifyAssetValidity(AssetInfo info);
```

Gerufen wird er von genau einer Stelle — dem seitenzugewandten Weg des `SharedAssetContext`
(`AssetContext` und der Riegel), **einmal je Vorgang**. Dort steht der Geltungsbereich, und es läuft
kein Plugin-Ladevorgang. `AssetInfo` trägt dafür neu `ValidityRuleKey` — nur den *Namen* der Regel;
gefragt wird sie woanders.

**Was das für eine Regel bedeutet — und das ist die eigentliche Zusage:** eine `IAssetValidityRule`
darf ihren Fachkontext auf dem **normalen** Weg leasen (`IFreshInjectablePlugin<T>`) und braucht
weder eigene Verbindung noch eigenen `Npgsql`-Verweis. Sie wird einmal je Vorgang gefragt, nicht je
Anfrage, und **nicht für Unterressourcen** einer Seite. Das steht jetzt auch an der Schnittstelle.

**Die Grenze, die dabei bleibt:** die Regel läuft auf dem Weg, den die Seite geht. Eine Seite, die
weder `AssetContext` liest noch den Riegel bemüht, fragt sie nicht. Unter `ArgumentEnforcement` ab
`Confirmed` kann das nicht passieren — der Riegel hält ohnehin zurück und fragt dabei mit. Bei
`None` ist es möglich; wer sich auf eine Gültigkeitsregel verlässt, sollte die Vorlage deshalb nicht
auf `None` stehen lassen.

**Breaking am Vertrag:** `ISharedAssetAdapter.VerifyAssetValidity`. Betrifft euch nur bei eigener
Implementierung.

## 56. Wer hat eine Freigabe benutzt — **Pflicht-Migration (1 Tabelle, 1 Spalte)**

Sechster und letzter Schritt der Objektsicherheit: das Zugriffsprotokoll.

### 56.1 Die Migration

```
SharedAssetAccess   SharedAssetAccessId, AssetKey?, TicketNonce?, TemplateSystemKey,
                    TenantName, RecipientLabel?, AccessedBy?, RequestPath,
                    ArgumentSummary?, Granted, DenyReason?, Created
                    Index (TenantName, Created), Index (AssetKey)

AssetTemplates  + AuditMode (int, default 2 = All)
```

`dotnet ef migrations add SharedAssetAccessLog` → `database update`.

### 56.2 Geschrieben wird je Vorgang — nicht je Anfrage

Der Riegel aus §53 ist die Stelle, an der ein Vorgang beginnt und endet: eine MVC-Aktion, ein
Parametersatz in `<AssetScope>`. **Unterressourcen einer Seite laufen dort nicht durch** und tauchen
im Protokoll deshalb nicht auf.

Das ist kein Detail: bei einer Zeile pro Anfrage wäre die Tabelle nach einer Woche unbenutzbar —
dieselbe Lektion, die der SystemLog schon einmal erteilt hat.

### 56.3 Zwei Arten von Verweigerung

| `DenyReason` | heisst | Beurteilung |
|---|---|---|
| `NotConfirmed` | niemand hat die Argumente bestätigt | meist ein vergessener `Require`-Aufruf |
| `Denied` | jemand hat auf ein **fremdes** Objekt gezeigt | das Alarmzeichen |

Getrennt gehalten, weil man sonst im Anwendungs-Log nachsehen müsste, um den Unterschied zu
erkennen. In der Ansicht ist `Denied` rot, `NotConfirmed` gelb.

### 56.4 Wieviel mitgeschrieben wird

`AuditMode` an der Vorlage:

| Wert | Wirkung |
|---|---|
| `Off` | nichts |
| `DeniedOnly` | nur die Verweigerungen — die günstigste Einstellung, und die Hälfte, die man hinterher braucht |
| `All` (Vorgabe) | Einstiege und Verweigerungen |

Die Vorgabe ist `All`, weil eine Freigabe etwas ist, das man aus der Hand gibt: ob sie benutzt wurde,
ist genau die Frage, die später gestellt wird.

### 56.5 Die Ansicht

`/Account/ShareLog`, je Mandant, neueste zuerst, mit dem Schalter **„Refusals only"** — der Filter,
den man in einem Zugriffsprotokoll fast immer zuerst will. Über `?asset={key}` lässt sich auf eine
Freigabe einschränken.

### 56.6 Achtung bei eigenen Abfragen

`SharedAssetAccess` liegt als **Systemtabelle** im mandantenfreien Kontext — wie die
Argument-Registry, und aus demselben Grund: die Freigabe selbst ist generisch. **Die Mandantengrenze
zieht deshalb der Aufrufer, nicht die Datenbank.** Wer eigene Abfragen auf diese Tabelle schreibt,
muss `TenantName` selbst einschränken; sonst liest er über Mandanten hinweg.

### 56.7 Ad-hoc-Tickets im Protokoll

Ein Ticket steht nirgends, also gibt es keine Zeile, an der ein Eintrag hängen könnte — im Protokoll
steht die **Nonce** aus seiner Nutzlast. Damit lassen sich Zugriffe *einem* Ticket zuordnen und ein
widerrufenes wiederfinden.

**Was damit nicht geht, ist beabsichtigt:** „welche Tickets gibt es" bleibt unbeantwortbar.
Ausgegebene Tickets werden bewusst nicht gesammelt — sie sind kurzlebig, und sie zu registrieren
würde genau den Vorteil aufgeben, für den es sie gibt.

### 56.8 Breaking: `IAssetAccessLog`

Neu im Kern; die Fassung, die in die Systemtabelle schreibt, kommt mit `UseDbSharedAssets`. Ohne
EF-Paket greift eine Null-Fassung, die nichts schreibt. `ISharedAssetContext` bekommt zusätzlich
`CurrentAsset`. Betrifft euch nur bei eigener Implementierung.

**Ein Ausfall des Protokolls hält keinen Zugriff auf** — aber er wird als `LogError` gemeldet. Ein
Protokoll, von dem niemand weiss, dass es Lücken hat, ist schlimmer als keines.

## 57. Mandanten empfangen Geld von ihren eigenen Kunden — **Pflicht-Migration (4 Tabellen), opt-in**

Das ist die zweite Achse neben dem Abo: bisher zahlte der Mandant euch, jetzt kann der Mandant seinerseits
von seinen Endkunden kassieren. Der ganze Zweig ist **opt-in** — wer ihn nicht einschaltet, bekommt weder
Tabellen noch Endpunkte noch Seiten und muss nichts tun.

### 57.1 Warum ein eigenes Konto je Mandant

Das Geld darf **nicht** über euer Plattformkonto laufen. Geld für Dritte weiterzuleiten ist
Stripe-vertraglich untersagt und in der Schweiz nach GwG bewilligungspflichtig. Der Weg ist deshalb
**Stripe Connect**: jeder Mandant bekommt ein eigenes Connected Account (Typ `express`), die Zahlung
entsteht direkt darauf (**Direct Charges**), und ihr zieht eure Provision als `application_fee_amount` ab.

Folgen, die keine Technik sind:

- Der **Mandant** ist Merchant of Record. Stripe-Gebühren, Chargebacks und die Mehrwertsteuer liegen bei ihm.
- Der Mandant schliesst mit Stripe einen eigenen Vertrag (Connected Account Agreement). Eure AGB müssen
  darauf verweisen.
- Beim Onboarding fliessen Ausweis- und Bankdaten des Mandanten zu Stripe — gehört in die
  Datenschutzerklärung und in die Consent-Schicht.

### 57.2 Die Migration

Vier neue Tabellen, alle neu, **kein Altbestand-Nachtrag**:

```
TenantPaymentAccounts   TenantPaymentAccountId, TenantId, ProviderAccountId, AccountType,
                        Country?, DefaultCurrency?, ChargesEnabled, PayoutsEnabled,
                        DetailsSubmitted, RequirementsJson?, DisabledReason?, Disconnected,
                        Created, Updated
                        Unique (TenantId), Unique (ProviderAccountId)

TenantSales             TenantSaleId, TenantId, ExternalReference, Description, AmountMinor,
                        Currency, ApplicationFeeMinor, Status, ProviderSessionId?,
                        ProviderPaymentIntentId?, ProviderChargeId?, ProviderAccountId?,
                        CustomerEmail?, MetadataJson?, CheckoutUrl?, Created, Updated, PaidUtc?
                        Unique (TenantId, ExternalReference)
                        Index (ProviderPaymentIntentId), Index (ProviderSessionId)

TenantSaleRefunds       TenantSaleRefundId, TenantSaleId, AmountMinor,
                        ApplicationFeeRefundedMinor, ProviderRefundId?, Reason?, Status?, Created
                        Index (ProviderRefundId)

TenantFeeWaivers        TenantFeeWaiverId, TenantId, PeriodStartUtc, PeriodEndUtc, NetVolumeMinor,
                        ThresholdMinor, Currency?, Granted, WaivedAmountMinor, ProviderInvoiceId,
                        ProviderInvoiceItemId?, CarryOverPending, Created
                        Unique (TenantId, ProviderInvoiceId)
```

Am Kontext:

```csharp
public class MyContext : DbContext, IBillingContext, IPaymentsContext
{
    public DbSet<TenantPaymentAccount> TenantPaymentAccounts { get; set; }
    public DbSet<TenantSale> TenantSales { get; set; }
    public DbSet<TenantSaleRefund> TenantSaleRefunds { get; set; }
    public DbSet<TenantFeeWaiver> TenantFeeWaivers { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ConfigureBilling();
        modelBuilder.ConfigurePayments();   // NEU, eigener Aufruf neben ConfigureBilling
    }
}
```

`dotnet ef migrations add TenantConnectPayments` → `database update`.

**`IBillingContext` ist unverändert.** Wer die zweite Achse nicht will, implementiert `IPaymentsContext`
einfach nicht und merkt von diesem Abschnitt nichts.

**Merke: `TenantFeeWaivers` gehört auch dann angelegt, wenn ihr den Gebührenerlass (§57.8) nicht
einschaltet.** Die Tabelle kostet nichts, und ein späteres Einschalten soll keine zweite Migration
verlangen.

### 57.3 Alle Beträge in Minor Units

`AmountMinor`, `ApplicationFeeMinor` und alles Weitere sind **Rappen/Cent als `long`**, nicht Franken als
`decimal`. Stripe rechnet so, und alles andere erzeugt Rundungsdrift genau dort, wo sie am teuersten ist —
in der Provision.

Zum Umrechnen gibt es `CurrencyMinorUnits.ToMinor` / `ToMajor`. **Rechnet nicht selbst `* 100`**: für JPY
und KRW ist das falsch, für KWD und BHD auch, und der Fehler ist still.

### 57.4 Konfiguration: ein GlobalSetting `StripePayments`

Ein einziges JSON-GlobalSetting, gelesen über `IGlobalSettings<StripePaymentsOptions>`:

```json
{
  "Enabled": true,
  "AccountType": "express",
  "ChargeType": "direct",
  "DefaultCurrency": "CHF",
  "DefaultCountry": "CH",
  "ApplicationFee": { "PercentBasisPoints": 100, "FixedMinor": 0, "MinMinor": 0, "MaxMinor": 0 },
  "ConnectWebhookSecret": "whsec_...",
  "RequirePayoutsEnabled": false,
  "RefundApplicationFeeByDefault": true,
  "StatementDescriptorSuffix": null,
  "CheckoutExpiryMinutes": 60,
  "VolumeWaiver": { "Enabled": false }
}
```

**Bewusst global und nicht mandanten-skaliert.** `IScopedSettings` sind über die Mandanten-Einstellungen
schreibbar (`Tenants.WriteSettings`) — ein Mandant könnte sich damit seine eigene Provision auf 0 setzen.

**Der API-Key wird nicht dupliziert**: er kommt weiterhin aus `Billing:Stripe`. Beide Achsen teilen sich
dasselbe Plattformkonto.

### 57.5 Zwei Webhooks, zwei Secrets — die häufigste Fehlkonfiguration

Connect-Ereignisse abonniert man im Stripe-Dashboard über einen **eigenen** Endpunkt-Typ ("Events on
connected accounts"), und der hat ein **eigenes** Signing-Secret.

| Endpunkt | Secret aus | Ereignisse |
|---|---|---|
| `/billing/webhook` (bestehend) | `Billing:Stripe:WebhookSecret` | `customer.subscription.*`, `invoice.payment_failed`, **neu** `invoice.created` |
| `/billing/connect/webhook` (neu) | `StripePayments:ConnectWebhookSecret` | `account.updated`, `account.application.deauthorized`, `checkout.session.completed`, `checkout.session.expired`, `payment_intent.payment_failed`, `charge.refunded` |

Das Plattform-Secret in `ConnectWebhookSecret` einzutragen ist der Fehler, den man macht. Er sieht aus wie
ein Netzwerkproblem: HTTP 400 und nichts kommt an. Die Ablehnung schreibt deshalb ausdrücklich ins Log,
dass es zwei verschiedene Secrets sind.

Dazu die beiden Rückkehr-Endpunkte `/billing/connect/return` und `/billing/connect/refresh`. Sie leiten
nur auf die Verwaltungsseite weiter und erzeugen **absichtlich nicht selbst** einen neuen Onboarding-Link:
Stripe ruft sie im Browser des Besuchers auf, ohne Nachweis, wer das ist — ein Endpunkt, der zu einer
Mandanten-Nummer aus dem Query-String einen Onboarding-Link ausgäbe, gäbe Zugriff auf fremde
Auszahlungskonten aus.

### 57.6 Verdrahtung

WebPart-Konfiguration am bestehenden Stripe-Part:

```json
"ActivateStripeBilling": true,
"ActivatePayments": true,
"ActivateVolumeWaiver": false,
"PaymentsContextType": null,
"ConnectWebhookPath": "/billing/connect/webhook",
"ConnectReturnPath": "/billing/connect/return",
"ConnectRefreshPath": "/billing/connect/refresh",
"PaymentsManagePath": "/Account/Manage/Payments"
```

und am Views-Part der Schlüssel `PaymentViews`:

```json
"PaymentViews": { "ActivatePaymentViews": true }
```

Wer von Hand verdrahtet:

```csharp
services.AddStripePayments<MyContext>();                       // Dienste + Connect-Webhook
services.AddPaymentFeatureGate<MyContext, Tenant, FlatTenantFeatureActivation>();  // PFLICHT
services.AddScoped<ITenantSaleObserver, MyShopObserver>();     // PFLICHT, siehe 57.9
services.AddMudBlazorPaymentViews<MyContext, Tenant>();        // Seiten (optional; TTenant = HierarchyTenant bei hierarchischen Hosts)
app.MapStripeConnectEndpoints();
```

**Ohne `AddPaymentFeatureGate` wird jeder Verkauf abgelehnt.** Das ist Absicht: fail-closed, weil die
Gegenrichtung bedeutet, eine Provision auf ein Geschäft zu erheben, zu dem gar keine Berechtigung bestand.

**`IDbContextFactory<MyContext>` muss registriert sein.** Die Dienste öffnen einen Kontext je Vorgang —
sie laufen auch aus einem Blazor-Circuit, und ein circuit-weiter Kontext plus ein `await` auf eine
Stripe-Runde ist genau das Rezept für die Nebenläufigkeits-Ausnahme.

### 57.7 Feature und Berechtigungen

**Feature `StripePayments`** im Feature-Katalog anlegen (Name exakt so). Ab dann gilt:
Ein `PlanFeature` oder `AddOnFeature` mit dem Schlüssel `StripePayments` führt über den bestehenden
`BillingFeatureProvisioner` automatisch zur `TenantFeatureActivation` — **Achse A schaltet Achse B frei**,
ohne eine Zeile Sonderlogik. Wer die Zahlungsanbindung verschenken will, aktiviert das Feature am Mandanten
von Hand.

**`Enabled` auf der Katalog-Zeile heisst „gilt für ALLE Mandanten", nicht „Hauptschalter an".** Wer die
Kartenzahlung als Zusatzmodul **verkauft**, legt die Zeile mit `Enabled = false` an und lässt die
Aktivierungen je Mandant entscheiden — das ist der Normalfall. `Enabled = true` gehört nur dorthin, wo die
Zahlungsanbindung jedem Mandanten ohne Gegenleistung zusteht. Die Notbremse für die ganze Instanz ist
nicht diese Spalte, sondern `StripePayments:Enabled` im GlobalSetting (§57.4).

> **Bis einschliesslich `5.0.0-PRE233`** verlangte `PaymentFeatureGate` fälschlich `Enabled = true` **und**
> eine Aktivierung und lehnte damit genau die Konfiguration eines verkauften Moduls stumm ab. Wer deswegen
> auf `Enabled = true` ausgewichen ist, stellt die Zeile jetzt auf `false` zurück — sonst geht die Maske
> „Auszahlungskonto" auch bei Mandanten auf, die das Modul nicht haben.

Neue Berechtigungen (die Auto-Registrierung greift, sie erscheinen nach dem ersten Aufruf der Seiten):

| Permission | Zweck |
|---|---|
| `TenantPayments.View` | eigene Verkäufe und Kontostatus sehen |
| `TenantPayments.Manage` | Auszahlungskonto einrichten, Stripe-Dashboard öffnen |
| `TenantPayments.Refund` | Rückerstattungen auslösen |
| `TenantPayments.Admin` | plattformweite Übersicht über alle Connected Accounts |

Neue Seiten: `/Account/Manage/Payments` (Auszahlungskonto), `/Account/Manage/Payments/Sales`
(Verkäufe + Rückerstattung), `/Administration/Payments` (Plattformsicht). Navigationseinträge müsst ihr
wie üblich selbst anlegen.

### 57.8 Die Rückerstattung nimmt die Provision **nicht** von selbst mit

Der teuerste Fallstrick des ganzen Zweigs. Stripe erstattet standardmässig nur den Zahlbetrag; die bereits
abgezweigte Provision bleibt auf eurem Konto liegen:

> Verkauf über 100.— mit 2.5 % Provision. Der Mandant erstattet dem Endkunden die vollen 100.—, hat aber
> nur 97.50 minus Stripe-Gebühr erhalten. **Er zahlt beim Storno drauf, und ihr verdient an einem
> rückabgewickelten Geschäft.**

Deshalb steht `RefundApplicationFeeByDefault` auf **true**, und die Maske hakt das Kästchen vor. Wer die
Provision einbehalten will, muss es aktiv abwählen — dann steht es auch als Warnung im Log. Bei
**Chargebacks** greift das gar nicht: dort trägt der Mandant den Rücklastschriftbetrag, eure Provision
bleibt unberührt. Wer das ausgleichen will, braucht eine eigene Gutschrift.

### 57.9 Der Rückweg zum Shop: `ITenantSaleObserver`

Die Zahlung passiert auf Stripes Bezahlseite. Ohne Beobachter erfährt euer Shop **nie**, dass bezahlt wurde:

```csharp
public class MyShopObserver : ITenantSaleObserver
{
    public Task OnSaleCompletedAsync(TenantSale sale, CancellationToken ct) { … }
    public Task OnSaleRefundedAsync(TenantSale sale, TenantSaleRefund refund, CancellationToken ct) { … }
}
```

Aufgerufen **nur beim echten Statuswechsel** `Pending → Paid`. Stripe liefert mindestens einmal, oft
mehrfach — ein bereits bezahlter Verkauf darf die Bestellung nicht ein zweites Mal freischalten. Wirft ein
Beobachter, wird die Ausnahme protokolliert und der nächste trotzdem gerufen; der Verkauf bleibt bezahlt,
denn das Geld ist geflossen.

### 57.10 Der Verkauf ist ad hoc — es bleibt kein Kundenprofil zurück

`mode: payment`, **kein** `customer`, **kein** `setup_future_usage`. Die E-Mail dient allein dem Beleg. Das
ist eine Entscheidung und keine Nebenwirkung: einen Customer "sicherheitshalber" anzulegen kostet eine
Zeile und macht aus einem anonymen Kauf einen registrierten — mit gespeicherten Zahlungsdaten und einer
Datenschutzfrage, die vorher keine war.

"Karte fürs nächste Mal merken" ist deshalb ausdrücklich **nicht** vorgesehen: das verlangt eine dauerhafte
Identität des Endkunden, die es im anonymen Shop bewusst nicht gibt.

Die Idempotenz trägt **eure** Referenz: `(TenantId, ExternalReference)` ist eindeutig. Zweimal dieselbe
Bestellnummer liefert denselben Verkauf zurück, nicht einen zweiten. Ist der Verkauf noch unbezahlt
(offen, abgelaufen, fehlgeschlagen), bekommt er eine frische Bezahlseite — dasselbe Geschäft, ein zweiter
Versuch. Ist er bezahlt, wird er unverändert zurückgegeben.

### 57.11 Umsatzabhängiger Erlass der Grundgebühr (optional)

Modell: "ab 10'000.— Umsatz ist die Grundgebühr geschenkt". Einschalten über
`StripePayments:VolumeWaiver` plus `ActivateVolumeWaiver` am WebPart:

```json
"VolumeWaiver": {
  "Enabled": true,
  "Mode": "Hard",
  "ThresholdMinor": 1000000,
  "WaiverRampStartMinor": 0,
  "WaivablePlanKeys": [ "Zahlungsanbindung" ]
}
```

Drei Dinge, die vor dem Einschalten klar sein müssen:

**a) Der Erlass ist rückwirkend verdient und wird nach vorne gewährt.** Abo-Rechnungen entstehen im
**Voraus**, und die Periode ist nicht der Kalendermonat. Am Rechnungsdatum weiss niemand, wie der Monat
laufen wird, den die Rechnung deckt. Also: *"Du hast in der eben abgelaufenen Periode über 10'000.—
umgesetzt — deshalb ist der kommende Monat gratis."* **Der erste Monat kann nie erlassen werden.** Das
gehört in eure Kommunikation, sonst kommt die Rückfrage.

**b) `WaivablePlanKeys` ist fail-closed.** Leer heisst *nichts* wird erlassen. Eingetragen wird der **Name**
des Plans bzw. Add-ons, dessen Rechnungsposition erlassen werden darf — nicht der eines grösseren Plans
daneben. Gebucht wird ein **negatives Invoice Item** in genau der Höhe dieser Position, nie ein Coupon (der
träfe die ganze Rechnung).

**c) Die Ertrags-Delle bei `Hard` ist bewusst in Kauf genommen.** Zwischen 10'000 und 12'000 verdient ihr
bei 1 % und 20.— Grundgebühr weniger als knapp darunter. Wer sie nicht will, stellt auf `Sliding` — dann
gilt aber: **`(Schwelle − Bandbeginn) × Satz ≥ Grundgebühr`**, bei 1 % und 20.— also mindestens 2'000.—
Bandbreite. Ein schmaleres Band streckt die Delle bloss. Die Bedingung wird beim Buchen geprüft und bei
Verletzung als Warnung ins SystemLog geschrieben.

**Merke: das Zeitfenster ist real.** Zwischen `invoice.created` und der Finalisierung liegt bei Stripe rund
eine Stunde; danach ist die Rechnung unveränderlich. Bleibt der Webhook aus, wird der Erlass als
`CarryOverPending` festgehalten und auf der **Folgerechnung** nachgeholt. `invoice.created` muss dafür am
**Plattform**-Webhook abonniert sein (§57.5).

Stornos: die Bemessung findet **genau einmal** statt, beim Erstellen der Abo-Rechnung. Eine Stornierung
davor mindert den Umsatz, eine danach lässt die Entscheidung unberührt und wirkt in der Periode, in der sie
**gebucht** wird — nicht in der des stornierten Verkaufs. Es gibt bewusst **keine** Nachbelastung auf
bereits bezahlten Rechnungen; formuliert das in den AGB als "massgebend ist der Stand bei der
Rechnungsstellung".

### 57.12 Fallstricke im Betrieb

- **Der Ländercode ist endgültig.** Stripe lässt `country` nach der Anlage nicht mehr ändern. Falsch
  geraten heisst: Konto wegwerfen und neu. Die Einrichtungsseite fragt ihn deshalb ab, statt still den
  `DefaultCountry` zu nehmen.
- **Ein aktives Konto kann wieder inaktiv werden.** Stripe fordert Unterlagen nach. `ChargesEnabled` wird
  vor **jedem** Verkauf geprüft, nicht nur beim Onboarding.
- **Testmodus.** Connected Accounts aus dem Testmodus existieren im Livemodus nicht. Beim Umschalten der
  Keys sind alle `acct_…` wertlos — `TenantPaymentAccounts` muss dann geleert werden, sonst zeigt die
  Oberfläche Konten an, die es nicht gibt.
- **Beleg über die Provision.** Der Einzug ist automatisch, aber Stripe stellt dem Mandanten **keine
  Rechnung** über eure Provision aus. Die Daten liegen vor (`ApplicationFeeMinor` je Verkauf,
  `ApplicationFeeRefundedMinor` je Erstattung); ein Monatsbeleg daraus ist noch zu bauen. Für den
  Vorsteuerabzug des Mandanten reicht die Bildschirmansicht vermutlich nicht — vor dem ersten Livegang mit
  dem Treuhänder anschauen.
- **Noch nie gegen ein echtes Stripe-Konto gelaufen.** Wie beim Abo-Billing: der Testlauf gegen echte
  Stripe-Testkeys gehört zur Inbetriebnahme. Offen zu prüfen ist insbesondere, ob `customer_creation` sich
  auf einem Connected Account wie erwartet verhält.

## 58. Wer einen anonymen Link benutzt, bleibt er selbst — **kein Schema-Change, nichts zu tun**

Ein anonym geteilter Link durfte bisher jeden Besucher zu `#ANONYMOUS#` machen — auch den, der
angemeldet war. Das war falsch: **dass ein Link ohne Anmeldung benutzt werden darf, heisst nicht,
dass es egal ist, wer ihn benutzt.**

### 58.1 Was war

`AnonymousAssetAuthenticationHandler` sah den aktuellen Benutzer gar nicht an. Sobald Schlüssel und
Token aufgingen, stellte er eine eigene Identität mit dem Namen `#ANONYMOUS#` aus. Das Schema hängt
über den Shared-Heap-Eintrag `SignInSchemes` in `AuthorizationOptions.DefaultPolicy`; die
Autorisierungs-Middleware authentifiziert **jedes** Schema der Policy und verschmilzt die Prinzipale
— und welche Identität dabei vorne landet, entscheidet die Reihenfolge der WebPart-Registrierung.
Stand die anonyme vorne, hiess der Besucher überall `#ANONYMOUS#`: im Zugriffsprotokoll
(`AccessedBy`), im `AssetSecurityRepository` und in allem, was den Namen stempelt.

### 58.2 Was jetzt gilt

Trägt die Anfrage bereits einen **angemeldeten** Prinzipal, gibt das Asset-Schema `NoResult` zurück
— der Besucher bleibt er selbst. Zusätzlich bevorzugt das Protokoll einen benannten Zugreifer
gegenüber der anonymen Identität, damit es nicht von der Schema-Reihenfolge abhängt.

**An den Rechten ändert das nichts.** Die Freigabe bleibt das Gesetz: ihre Permissions, Features und
ihr Mandant sind weiterhin alles, was ein Benutzer dieses Links darf — auch der angemeldete. Die
Rechte kommen unverändert aus `AssetDrivenClaimsTransformation`, und ein Benutzerfilter
`##ANONYMOUS` passt dort auf jeden angemeldeten Aufrufer.

**Was ihr davon merkt:** in `/Account/ShareLog` steht bei angemeldeten Besuchern ab sofort ihr Name
statt `#ANONYMOUS#`. Alte Einträge bleiben, wie sie sind.

> **Wissenswert, unverändert:** für angemeldete Besucher prüft das Zugangs-Token niemand. Ein anonym
> geteilter Link (Filter `##ANONYMOUS`) ist über den Schlüssel allein für jeden Angemeldeten offen,
> auch ohne Token und auch nach `RotateAnonymousToken`. „Geheimnis erneuern" sperrt damit anonyme
> Besucher aus, angemeldete nicht.

### 58.3 `AssetContext` — die Auskunft an die Seite

Neu an `ISharedAssetContext` und, als bequeme Abkürzung, an `IContextUserProvider`:

```csharp
var asset = contextUser.AssetContext;      // null, wenn keine Freigabe läuft
if (asset is { VisitorIsAnonymous: true })
{
    // wirklich niemand dahinter
}
```

| Feld | sagt |
|---|---|
| `AssetKey` / `Segment` / `Kind` | welche Freigabe, und in welcher Form sie in der URL steht |
| `IsAdHoc` | Ad-hoc-Ticket statt gespeicherter Freigabe |
| `RootPath` | der Pfadbereich, auf dem geteilt wurde |
| `TenantName`, `Title`, `TemplateSystemKey`, `RecipientLabel` | Herkunft und Beschriftung |
| `AllowsAnonymousAccess` | die Freigabe **darf** ohne Anmeldung benutzt werden |
| `ViaAnonymousLink` | der benutzte Link trägt sein Geheimnis selbst (Token oder Ticket) |
| `VisitorIsAnonymous` | hinter diesem Zugriff steht **wirklich niemand** |
| `NotBefore` / `NotAfter` | wie lange der Link noch trägt |

Drei Dinge sind daran wichtig:

- **`AllowsAnonymousAccess` und `VisitorIsAnonymous` sind zwei verschiedene Fragen.** Die erste
  gehört der Freigabe, die zweite dem Zugriff.
- **Rechte, Features und die Argumentwerte stehen bewusst nicht drin.** Das ist
  `CurrentAsset` — die Arbeitsfassung für den Riegel und das Protokoll. Ebenso wenig steht der
  Riegel-Zustand drin (`Confirmed`, `MustHoldBack`): der ändert sich während des Vorgangs, ein
  Schnappschuss davon würde lügen. Diese Fragen gehen weiter an `ISharedAssetContext`.
- **Die Property kostet einmal je Scope einen Zugriff auf die Ablage.** Wer nur wissen will, *ob*
  eine Freigabe läuft, fragt `ISharedAssetContext.HasAsset` — das beantwortet der Pfad allein.

`null` heisst „keine Freigabe" — und ebenso „ein Abschnitt, der auf keine gültige Freigabe (mehr)
zeigt". Für eine Seite ist das dasselbe: es sind auch keine Rechte aus einer verliehen worden.

Auf `IContextUserProvider` ist es eine **Default-Implementierung** über `Services` — an euren eigenen
Implementierungen und Test-Attrappen ist deshalb nichts zu tun. Wo kein `ISharedAssetContext`
registriert ist (Hintergrunddienste, Hosts ohne geteilte Assets), ist die Antwort null.

### 58.4 Im Browser gab es das schon

`@Html.ItvClientContext()` setzt `ITVenture.Ajax.assetSegment` (§50.3) — nicht-null heisst „läuft in
einer Freigabe", ein führendes `~!` heisst Ad-hoc. Daran ändert sich nichts. In Blazor braucht es
dafür kein JS: Komponenten injizieren `ISharedAssetContext`, und der Abschnitt steht über
`TenantBaseHref` im `<base href>`.

### 58.5 Verträge

- `ISharedAssetContext` bekommt `AssetContext`. Betrifft euch nur bei eigener Implementierung.
- `AssetInfo` bekommt `IsAnonymous`, `NotBefore`, `NotAfter`. Die beiden Fristen sind dabei von
  `FullAssetInfo` an die Basis **gewandert** — quellkompatibel, `FullAssetInfo` erbt sie. Grund: die
  Gültigkeit ist keine Eigentümer-Auskunft, sondern gehört zu dem, was auch ein Empfänger über
  seinen Link wissen darf.
- `Global.AnonymousAssetUserName` ist jetzt die eine Quelle für `#ANONYMOUS#`;
  `DefaultAnonymousAssetUserResolver.AnonymousUserLabel` bleibt als Alias stehen.

## 59. Datum **und** Uhrzeit in den Aufgaben-Masken — **kein Schema-Change, nichts zu tun**

Die generische Maske (Aufgabe wie Start) kannte bisher nur `Date` — ein Datum ohne Zeitanteil. Neu gibt
es daneben `DateTime`, für die Fälle, in denen die Minute zählt: Termin, Stichzeit, Schnittzeitpunkt.

Gezeichnet wird es als **Datums- und Uhrzeitwähler nebeneinander** (MudBlazor hat keinen kombinierten,
und zwei getrennte sind auf dem Telefon ohnehin die bessere Bedienung); das Feld nimmt dafür die volle
Breite ein. Solange nur eine der beiden Hälften dasteht, bleibt der Wert **leer** — ein Pflichtfeld ist
also erst vollständig, wenn beides gewählt wurde. Wer das Datum zuerst setzt, bekommt Mitternacht, und
die steht sichtbar im Wähler, statt sich still einzuschleichen.

Im Ergebnis steht ein `DateTime` mit der **Wanduhrzeit** der Eingabe (`DateTimeKind.Unspecified`) — die
Maske kann keine Zeitzone behaupten. Wer in UTC rechnet, wandelt im Prozess um, wo der Bezug bekannt ist.

Im Designer erscheint der neue Typ von selbst in der Auswahl „Type" des Feld-Dialogs. Bestehende
Definitionen sind nicht betroffen: `Date` bleibt `Date`, und die Nur-Anzeige-Darstellung eines
`Date`-Feldes zeigt jetzt **kein** „00:00" mehr dahinter — die Nullen waren keine Angabe, sondern das
Fehlen einer.

**Wenn ihr eigene Feldarten ergänzt** (`UserTaskFieldKind`, `DeclaredFieldKind`): der neue Eintrag
gehört ans **Ende** der Aufzählung. Definitionen speichern die Zahlen, nicht die Namen — ein Eintrag in
der Mitte macht aus jedem gespeicherten `Choice` still ein `Date`. Ein Test hält das jetzt fest.

Neuer Sprachschlüssel `TimeOfDay` in `WorkflowTaskMessages` (en/de/fr/it liegen bei).

## 60. Die Teilen-Maske füllt sich selbst — **kein Schema-Change, aber eine Konvention**

Bisher musste die **Seite** dem Teilen-Knopf ihre Argumentwerte mitgeben (`<ShareButton Context="…" />`).
Das ist genau dort unbequem, wo der Knopf üblicherweise sitzt: **im Mantel**. Die Werte kennt die
Detail-Seite, und die beiden sehen sich nicht — der Mantel rendert die Seite, nicht umgekehrt. Wer es
nicht verdrahtete, bekam eine Maske, in der man eine Nummer abtippt, die zwei Zentimeter weiter oben auf
dem Bildschirm steht. **Und ein leer gelassenes Argumentfeld ist der häufigste Weg zu einer Freigabe, die
mehr freigibt als gemeint.**

Neu füllt sich die Maske aus **drei Quellen**, aufsteigend nach Verbindlichkeit — jede spätere
überschreibt die frühere:

| # | Quelle | Mitwirkung der Seite |
|---|---|---|
| 1 | **Der Pfad** — benannte Gruppen im Pfadmuster der Vorlage | keine |
| 2 | **Die Seite** — was sie ihrem `<AssetScope>` erklärt | eine Zeile, die sie ohnehin hat |
| 3 | `<ShareButton Context="…" />` | ausdrücklich |

### Warum die Seite gewinnt und nicht der Pfad

Was die Seite ihrem `AssetScope` erklärt, ist **dasselbe**, was der Riegel später bestätigt. Gewänne der
Pfad, liessen sich Links bauen, die der eigene Riegel ablehnt — der Empfänger bekäme eine leere Seite,
und niemand wüsste warum. Der Pfad ist eine Ablesung, die Seite eine Aussage.

Deshalb ist die zweite Quelle auch die eigentliche: **die Seite erklärt ihre Werte genau einmal**, für
Riegel und Teilen gemeinsam. Link und Riegel können damit nicht mehr auseinanderlaufen.

```razor
@* Diese eine Zeile bedient jetzt beides *@
<AssetScope Args="@(new Dictionary<string, object> { { "CustomerId", CustomerId } })">
    @* Seiteninhalt *@
</AssetScope>
```

`<AssetScope>` meldet die Werte **bevor** es prüft, ob überhaupt eine Freigabe aktiv ist — geteilt wird
ja von einer Seite, auf der noch keine läuft. Beim Wegnavigieren räumt es sie wieder weg, sonst belegte
der Mantel die nächste Freigabe mit dem Datensatz der vorigen Seite vor.

### Die Konvention: benannte Gruppen im Pfadmuster

`AssetTemplatePath.PathTemplate` ist ein **regulärer Ausdruck**, kein Route-Template. Schreibt ihr ihn mit
benannten Gruppen, trägt er die Argumentwerte selbst:

```
^/CustomerCare/Customers/(?<CustomerId>\d+)$
```

Der Gruppenname **ist** der Argumentname. **Nur benannte Gruppen zählen** — aus `(\d+)` lässt sich nicht
ableiten, dass die Zahl eine Kundennummer ist. Ein Muster ohne Gruppen liefert nichts, und `.*` auch
nicht: was keine Stelle bezeichnet, kann keinen Wert benennen.

Bestehende Muster verhalten sich unverändert. Ein **kaputtes** Muster kippt jetzt nicht mehr die ganze
Auswahl, sondern wird protokolliert und übergangen — eine Vorlage, die nie passt, suchte man sonst an der
falschen Stelle.

### Was in der Maske passiert

Schon bekannte Werte stehen **sichtbar, aber nicht editierbar** in der Maske. Der Wert bestimmt, *worauf*
der Link zeigt; ihn dort umbiegen zu können hiesse, von einer Seite aus etwas anderes zu teilen als das,
was man vor sich hat — und der Riegel lehnte es später ohnehin ab. **Was danach noch offen ist, wird wie
bisher abgefragt.**

### Was das NICHT ist

> **Die Vorbelegung ist keine Schranke.** Dass `/Customers/4` nicht durchkommt, entscheidet weiterhin
> allein `AssetTemplate.ArgumentEnforcement` (mindestens `Confirmed`) plus die Bestätigung in der Seite.
> Die Vorbelegung macht nur den häufigsten Fehler unwahrscheinlicher — ein leeres Argumentfeld.
>
> **Merke: `ArgumentEnforcement` steht per Vorgabe auf `None`**, damit sich jede bestehende Vorlage
> unverändert verhält. Solange sie dort steht, ist der Riegel wirkungslos und es gelten allein die
> Pfadmuster: wer „Kunde 5" teilt, gibt alles frei, was das Muster zulässt.

### Neue Vorgabe: das erste Argument schaltet den Riegel scharf

Bekommt eine Vorlage über die Maske ihr **erstes** Argument und steht `ArgumentEnforcement` noch auf
`None`, wird es auf **`Strict`** gehoben — mit einer Zeile im Log, die den Grund und den Weg zurück
nennt.

Der Grund: ab dem ersten Argument ist `None` die gefährlichste Einstellung, die es gibt. Die Argumente
*sehen aus* wie Objektsicherheit, geprüft werden aber weiterhin allein die Pfadmuster.

`Strict` und nicht `Confirmed`: in MVC sind die beiden gleich (jede Anfrage hat ihren Scope), im
Blazor-Circuit deckte `Confirmed` mit **einer** Bestätigung alles Weitere mit ab. Der Unterschied kostet
nichts und schliesst die Lücke, die man am schwersten sieht.

> **Nur beim Übergang, nicht bei jedem Speichern.** Wer später bewusst auf `None` zurückstellt, behält
> das. Hier wird eine Vorgabe gesetzt, keine Regel durchgesetzt.
>
> **Bestehende Vorlagen sind nicht betroffen** — auch solche, die heute schon Argumente führen. Die
> müsst ihr einmal von Hand umstellen.

### Für den Host

Nichts zu registrieren — `IShareArgumentSource` hängt an `UseSharedAssetPathContext()`, das ihr für die
Freigaben ohnehin ruft. Zu tun ist nur:

1. Pfadmuster der Vorlage auf benannte Gruppen umstellen (optional, aber geschenkt)
2. Die Argumente an der Vorlage deklarieren
3. **`ArgumentEnforcement` auf `Confirmed`** — das ist der Riegel
4. Die Detail-Seite in `<AssetScope Args="…">` wickeln

Punkt 3 und 4 schliessen das Loch; 1 und 2 sorgen dafür, dass niemand beim Anlegen daran vorbeikommt.

## 61. Die Sprache in der URL — **kein Schema-Change, aber Pipeline-Reihenfolge**

Die Sprache kann als Präfix mitreisen, ganz vorne, vor Asset und Mandant:

```
/c/de-CH/~QWJjZGVm/ADM/CustomerCare/Customers/3
 └─────┘ └────────┘ └─┘
 Sprache   Asset    Mandant
```

Die Reihenfolge folgt dem, was wovon abhängt: die Sprache gehört zum **Leser** und steht fest, bevor
klar ist, wer er ist (Asset) und wo er hin will (Mandant). Wer einen Link verschickt, kann deshalb jeder
beliebigen URL eine Sprache voranstellen, ohne vom Rest etwas zu wissen.

### 61.1 Verdrahtung

```csharp
builder.Services.AddCulturePath();          // Provider VOR Cookie und Accept-Language
builder.Services.AddCultureSwitcher();      // nur für die Sprachauswahl (Blazor)
builder.Services.Configure<RequestLocalizationOptions>(o =>
{
    o.SetDefaultCulture("de-CH");
    o.AddSupportedCultures("de-CH", "fr", "it");
    o.AddSupportedUICultures("de-CH", "fr", "it");
});

app.UseCulturePath();          // <- NEU, als ALLERERSTES
app.UseSharedAssetPath();      // §50.2
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();
app.UseRequestLocalization();
app.EnableThreadCultures();
app.UseAuthentication();
app.UseTenantPathPrefix();
app.UseRouting();
```

`UseCulturePath()` muss **vor** `UseStaticFiles`, `UseRequestLocalization`, `UseRouting`,
`UseSharedAssetPath` und `UseTenantPathPrefix` stehen. Es schiebt die zwei Segmente aus `Request.Path`
nach `Request.PathBase` — genau der Trick, den Asset und Mandant schon benutzen. Alles dahinter sieht
dadurch **denselben Pfad wie bisher**: die Asset-Middleware findet ihren Abschnitt wieder an erster
Stelle, `/_blazor` kommt als `/_blazor` an, und keine Route ändert sich.

Die Liste der erlaubten Sprachen ist die der `RequestLocalizationOptions` — **eine** Liste, nicht zwei.
`CulturePathOptions.SupportedCultures` gibt es nur, falls in der URL bewusst weniger erlaubt sein soll
als per `Accept-Language`. Den Segmentnamen ändert ihr über `AddCulturePath(o => o.SegmentName = "lang")`.

### 61.2 Was von selbst funktioniert

Weil das Präfix in `PathBase` liegt, tragen **alle relativen Links, Redirects und Sub-Ressourcen** die
Sprache ohne Zutun weiter: `PathBase` ist das, was `IUrlHelper` voranstellt und woraus der Blazor-
`<base href>` gebaut wird (`<TenantBaseHref />` setzt Sprache → Asset → Mandant in dieser Reihenfolge).
Auf der MVC-Seite gilt dasselbe über `ItvClientContext()`. **Nichts davon müsst ihr anfassen.**

Der `TenantUrlGuard` nimmt die Sprache auf allen Wegen mit, die er sieht — auch beim Mandantenwechsel
und auf dem Weg zu einer Auth-Ausnahme (`/Identity/Account/Login`), die beide vorher nur den Mandanten
im Blick hatten.

### 61.3 Die Sprachauswahl

Ein Sprachwechsel ist **keine gewöhnliche Navigation**, und von Hand geschrieben geht dreierlei schief:
das Präfix wird angehängt statt ersetzt (beim zweiten Wechsel steht `/c/de/c/fr/…` da und der Mandant
liegt ein Segment zu tief), Query und Fragment gehen verloren, und die Navigation ist zu weich — der
`<base href>` ändert sich mit der Sprache, das Ziel liegt also ausserhalb des Raums, für den der aktuelle
Circuit gebaut wurde. Deshalb gibt es `ICultureSwitcher` (aus `AddCultureSwitcher()`):

```razor
@inject ICultureSwitcher Cultures

<MudMenu Label="@Cultures.CurrentCulture">
    @foreach (var culture in Cultures.AvailableCultures)
    {
        <MudMenuItem Href="@Cultures.BuildUrlFor(culture.Name)">
            @culture.NativeName
        </MudMenuItem>
    }
</MudMenu>
```

`BuildUrlFor` ist einem `SwitchTo` **vorzuziehen**: echte `<a href>`-Ziele funktionieren ohne Skript und
lassen sich in einem neuen Tab öffnen. Ein `ForceLoad` braucht es dort nicht — das Ziel liegt ausserhalb
des base-URI-Raums, Blazors JS fängt solche Klicks gar nicht erst ab, der Browser lädt also ohnehin neu.
Wer den Wechsel aus Code auslöst, ruft `Cultures.SwitchTo("fr")`; das navigiert mit `forceLoad: true`,
und dort ist es Pflicht und nicht Geschmackssache.

> **Das ist die eine Stelle, an der ein root-absoluter Link richtig ist.** Die Konvention aus §PRE141
> („Navigationsziele immer relativ") zielt darauf, den Mandanten nicht zu verlieren. Beim Sprachwechsel
> ist das Verlassen des base-URI-Raums genau der Zweck. `BuildUrlFor` liefert deshalb bewusst einen
> absoluten Pfad, und der `TenantUrlGuard` lässt ihn unangetastet durch: ein Ziel, das seine eigene
> Sprache mitbringt, ist ein gewollter Wechsel und wird nicht auf die aktuelle zurückgeschrieben.

Ein Eintrag „Systemsprache" mit `BuildUrlFor(null)` entfernt das Präfix wieder — danach entscheiden
wieder Cookie und `Accept-Language`.

### 61.4 Was die Auswahl **nicht** tut

Sie setzt **kein Cookie**, und das ist so gewollt: eine per Link geteilte Sprache soll nicht am
Empfänger kleben bleiben.

Das ist auch kein Verlust, den man ausgleichen müsste. **Kommt eine URL ohne Präfix — gleich ob
`https://mlm.example/` oder `https://mlm.example/ADM/orders` —, entscheidet die gewohnte Aushandlung:**
Cookie, sonst `Accept-Language`, abgeglichen mit den `SupportedUICultures` und dem üblichen
Eltern-Fallback (`de-AT` landet auf `de`, wenn nur `de` konfiguriert ist). Das läuft bei **jedem**
Request neu; es geht nichts verloren. Das Präfix ist der zusätzliche Provider davor und wird nur
gebraucht, wenn jemand eine Sprache *festnageln* will — ein geteilter Link, ein Lesezeichen, eine
bewusste Wahl gegen die Browser-Einstellung.

Wer die Wahl trotzdem über prefixlose Aufrufe hinweg festhalten wollte, bräuchte zusätzlich das übliche
`.AspNetCore.Culture`-Cookie über einen kleinen Endpunkt (aus dem Circuit heraus geht das nicht) — für
das MLM ist das **bewusst nicht vorgesehen**.

### 61.5 Fallstricke

* **Ein Mandant namens `c`** kollidiert nur scheinbar: das Präfix wird ausschliesslich erkannt, wenn das
  **zweite** Segment die Form einer Sprache hat. `/c/orders` bleibt ein Seitenpfad. Echte Kollision
  entstünde erst bei Mandant `c` **plus** oberster Seite `de` — dann `SegmentName` umstellen.
* **Eine nicht unterstützte Sprache** (`/c/es/…`, wenn `es` nicht konfiguriert ist) führt **nicht** zu
  404: das Präfix wird abgestreift, die Seite erscheint in der Standardsprache, und im Log steht eine
  Warnung. Ein alter Link soll die Seite zeigen, nicht ins Leere laufen.
* **Schreibweise:** `PathBase` trägt das Präfix so, wie es in der URL stand (`/c/DE-ch`), nicht in der
  kanonischen Form — sonst wäre der `<base href>` kein Präfix der Browser-Adresse mehr. An die
  Lokalisierung geht die konfigurierte Schreibweise.
* **Unterkultur einer angebotenen Sprache** (`/c/fr-ch/…`, angeboten ist `fr`): gilt als abgedeckt, wenn
  `FallBackToParentUICultures` gesetzt ist (Vorgabe von ASP.NET) — wie bei `Accept-Language`. Weitergereicht wird
  `fr-CH`; den Rückfall macht `UseRequestLocalization()`, getrennt für Format und Texte (§107).
* **`?culture=` wirkt bei interaktivem Blazor nicht auf den Circuit.** Die Sprache eines Circuits entsteht bei
  der Anfrage an `…/_blazor`; dorthin reisen Pfad-Präfix (über den `<base href>`), Cookie und
  `Accept-Language`, der Query-Parameter der ersten Seitenanfrage nicht. Ohne Prerendering bewirkt er nichts,
  mit Prerendering nur die vorgerenderte Fassung. Für einen Sprachwechsel das Präfix oder das Sprach-Cookie
  benutzen.
* **Fehlt `AddCulturePath()`**, während `UseCulturePath()` läuft, sieht die URL richtig aus und die Seite
  bleibt hartnäckig in der falschen Sprache. Genau dafür schreibt die Middleware einmal pro Prozess eine
  `LogError`-Zeile — die erste Stelle, an der man nachsieht.

## 62. Menü-Links tragen die Sprache mit — **kein Schema-Change, aber ein neues Vertragsfeld**

**Der Fehler, den das behebt:** Sprache fest gewählt (`/c/de-CH/…`), über die Navigation in ein anderes
Modul gewechselt — und die Sprache ist weg. Über einen Knopf in dasselbe Modul gesprungen: Sprache bleibt.

**Warum:** Die Menü-Urls wurden von Hand zusammengesetzt, als `/{Mandant}/{Url}` — root-absolut. Unter
einem `<base href="/c/de-CH/T001/">` liegt ein root-absoluter Link **ausserhalb** des base-URI-Raums.
Blazor fängt den Klick deshalb nicht ab, der Browser lädt das Dokument ganz neu, und alles, was in
`PathBase` lag, ist aus der Anfrage verschwunden. Der Mandant überlebte das nur, weil ihn jemand von Hand
vorangestellt hatte; für die Sprache tat das niemand, und die Aushandlung (Cookie, `Accept-Language`)
übernahm wieder. Ein Knopf dagegen ist ein `NavigateTo` im Circuit — der `TenantUrlGuard` sieht ihn, und
der base href erledigt den Rest.

**Was jetzt passiert:** Die Links baut nicht mehr der Navigations-Builder, sondern der Host — über den
neuen Dienst `IAppLink`:

* **Blazor** (`CircuitAppLink`): der Link ist **relativ** (`Workflow/Tasks`, ohne führenden Schrägstrich).
  Der base href trägt Sprache, Asset und Mandant, der Link erbt alle drei, ohne einen davon zu kennen —
  und bleibt im base-URI-Raum, wird also als Navigation im Circuit abgefangen statt als Neuladen.
* **MVC / Razor Pages** (`HttpAppLink`): dort gibt es keinen base href, ein relativer Link löste gegen die
  **aktuelle Seite** auf. Deshalb bleibt er root-absolut und trägt den vollen Präfix: `PathBase` (Sprache +
  Asset) plus Mandant, falls der nicht schon darin steckt. Das ist auch der Weg, den die Nicht-Blazor-
  Endpunkte eines Blazor-Hosts nehmen (Identity-Seiten) — die Entscheidung fällt **je Aufruf**, nicht je
  Registrierung.

**Zu tun:** nichts, wenn ihr `AddBlazorContextUser()` aufruft — dort wird `CircuitAppLink` mitregistriert.
Der Kern registriert `HttpAppLink` als Vorgabe (`UseAppLinks()`, hängt an `UseNavigator()` und
`UseUrlFormatter()`).

**Merke: `NavigationMenu` hat ein zweites Url-Feld.** `Url` ist ab jetzt *der Link, wie dieser Host ihn
braucht* — im Blazor-Fall **relativ**. Wer ihn irgendwo mit einem Request-Pfad **vergleicht** oder einen
Präfix davorsetzt, muss auf das neue `ModuleUrl` wechseln: die gespeicherte Url, frei von jedem Präfix,
mit genau einem führenden Schrägstrich. Sie ist die stabile Identität des Eintrags und ändert sich nicht,
wenn Sprache, Asset oder Mandant wechseln. **Rendern: `Url`. Vergleichen: `ModuleUrl`.**

**Nebenwirkung, die damit verschwindet:** `INavigator.SelectedNavigationItem` verglich die gerenderte Url
gegen den Request-Pfad. Sobald eine Sprache fest gewählt war, passte nichts mehr zusammen — die
Aktiv-Markierung im Menü blieb aus, und der `<HelpButton />`, der am ausgewählten Eintrag hängt,
verschwand still. Verglichen wird jetzt `ModuleUrl` gegen `IAppLink.CurrentModuleUrl`, beide präfixfrei.

**Ebenfalls gerichtet:** `[SlashPermissionScope]` / `[permissionScope]` in `IUrlFormat` führten den
root-absoluten Präfix ohne die Sprache an. Jetzt steht sie vorne — Sprache, Asset, Mandant, in der
Reihenfolge der URL. **`[scopeUnderBase]` bleibt unverändert:** hinter einem `~` löst der Aufrufer gegen
die Basis auf, und die trägt die Sprache bereits; sie dort einzusetzen hiesse, sie doppelt zu schreiben.

**Warum nicht einfach die Sprache auch von Hand voranstellen:** Das war die kleinere Änderung und hätte
diesen einen Fehler behoben. Es hätte aber (a) den Menüklick weiterhin zu einem vollen Neuladen gemacht,
statt ihn im Circuit zu halten, und (b) beim nächsten Präfix dieselbe Runde erzwungen — die Sprache war
schon das dritte. Ein relativer Link kennt keinen Präfix und muss deshalb bei keinem nachgezogen werden.

## 63. Hilfe-Ordner tragen eine Kennung — **Pflicht-Migration (1 Spalte), wenn ihr das Hilfesystem nutzt**

Die Ordner der Ressourcen-Bibliothek reisten im Konfigurations-Export bisher über ihren **Pfad**
(`handbuecher/screenshots`). Über einen Pfad-Schlüssel sind „umbenannt" und „verschoben" aber nicht von
„ein anderer Ordner" zu unterscheiden: nach einer Umbenennung im Quellsystem legte der Import drüben den
neuen Pfad an, die Ressourcen zogen um — und der alte Ordner blieb leer stehen. Ordner werden bewusst nie
gelöscht, also blieb er auch.

Ordner haben jetzt dieselbe Kennung wie die Navigationseinträge: `RefTag`.

### 63.1 Die Migration

```
HelpResourceFolders  + RefTag (nvarchar(1024), NULL)
```

`dotnet ef migrations add HelpResourceFolderRefTag` → `database update`.

**Kein Backfill von Hand nötig.** Der erste Export trägt fehlende Kennungen nach und speichert sie —
genau wie `EnsureNavUniqueness` es für das Menü tut. Neue Ordner bekommen ihre Kennung schon beim Anlegen.

### 63.2 Was sich am Dateiformat ändert

| Feld | vorher | jetzt |
|---|---|---|
| `ResourceFolders[]` | `Path` | `RefTag`, `Name`, `ParentRef`, dazu `Path` (nur zum Lesen) |
| `Resources[].FolderPath` | der Schlüssel | nur noch Anzeige |
| `Resources[].FolderRef` | — | der Schlüssel |

**Eine Datei aus einem älteren Stand trägt keine Kennungen.** Solche Ordner werden nicht angelegt, und
Ressourcen aus ihnen behalten ihre bisherige Ablage; der Vergleich nennt sie in einem Sammel-Hinweis
(„help resource folder(s) without a reference tag"). Der Ausweg ist eine neue Ausgabe aus dem Quellsystem
— dort werden die Kennungen beim Exportieren nachgetragen.

### 63.3 Reihenfolge

Der Export gibt die Ordner nach Tiefe aus, Wurzel zuerst, und der Vergleich sortiert die Anlagen ebenso —
sonst suchte ein Kind seinen Elternteil, den es noch nicht gibt. Dieselbe Regel gilt im selben Abschnitt
schon für den Themenbaum.

### 63.4 Nebenbei behoben

Die Ordnernamen standen bisher **im Suchausdruck**, mit dem der Import den Elternordner auflöste. Ein Name
mit einem Anführungszeichen hätte den Ausdruck zerlegt, deshalb wurde so ein Ordner still übersprungen.
Über die Kennung — eine GUID — steht kein Name mehr in einem Ausdruck, und der Sonderfall entfällt.

Weiterhin **kein Eindeutigkeits-Index** auf `(ParentId, Name)`: über eine NULL-Spalte verhalten sich SQL
Server und PostgreSQL dabei verschieden. Die Prüfung bleibt im Handler.

## Schnellübersicht der Breaking Changes

| # | Was | Aktion |
|---|---|---|
| 128 | **Pfad-Modus: Default-Mandant, Mischbetrieb MVC + Blazor, Mandantenwechsler** | Kein Schema-Change. **Verhaltensänderung:** `/` leitet auf die `DefaultScopeExpression` um; `AddBlazorPermissionScope` ersetzt einen vorher registrierten `IPermissionScope`; `{tenant:permissionScope}`-Routen matchen im Pfad-Modus nicht mehr; `POST /SwitchTenant` antwortet im Pfad-Modus 409. Neu: `UnknownSegmentHandling`, `ITenantSwitcher`/`AddTenantSwitcher`, Komponente `TenantSwitcher` (§128). |
| 127 | **Mandantenschlüssel mit dem Anwendungsschlüssel geschützt** | **Schema-Change (manuelles SQL, VOR dem Update):** `Tenants.TenantPassword` auf 512 Zeichen (§127.1). Alle Prozesse brauchen denselben `PasswordSecurity`-Schlüssel, mehrere Server nur im AES-Modus. Eigener Code: `TenantKeys.KeyBytes`/`Unprotect`/`CreateProtected` statt direktem Spaltenzugriff (§127.2). Start-Umzug schützt Bestand. |
| 126 | **`AesEncryptor`: Format Version 2 (AES-GCM, PBKDF2-SHA256 600k, Variante für Zufallsschlüssel)** | Kein Schema-Change. Version 1 wird weiter gelesen, geschrieben wird Version 2. **Ältere Prozesse lesen Version 2 nicht** — gemeinsam aktualisieren. Getrennter IV/Salt: IV 14 statt 16 Bytes, Salt länger (§126.1). Warnungen beim Lesen alter Werte nachgehen (§126.2). |
| 125 | **JSON: `EnvelopePolymorphism` ersetzt `AssistedPolymorphism` (Laufzeittyp jeder offenen Stelle, auf jeder Ebene)** | Kein Schema-Change. **BREAKING (Datenformat):** `AssistedPolymorphism` entfällt, altes Format wird nicht gelesen. IPC-Prozesse gemeinsam aktualisieren; laufende Workflow-Instanzen vor dem Update abschliessen (§125.4). Eigene Task-Klassen: `CompleteObjectData`/`ApplyObjectData` entfallen (§125.8). |
| 124 | **Module beim Publish paketieren (neues Paket `ITVComponents.UpdateService.ModuleBuild`)** | Kein Schema-Change. Opt-in im Modul-Projekt: Paket referenzieren, `<ItvModulePackage>true</ItvModulePackage>`. |
| 123 | **Benutzerdatei der nativen Einstellungen auf Abschnitte beschränken** | Kein Schema-Change. Opt-in; **empfohlen** für jede Benutzerdatei, die mehr Konten schreiben dürfen als die Anwendung (Agent unter `ProgramData`). |
| 122 | **Protokollziele: Ausfälle werden gemeldet, ein kaputtes Ziel nimmt den anderen nichts weg** | Kein Schema-Change, nichts zu tun. **Verhaltensänderung:** `FileLogWriter` versucht einen gescheiterten Dateiwechsel erst nach einer Minute wieder; die Datei wächst bis dahin über die Grenze. |
| 121 | **Mandantenauswahl: direkt schlägt geerbt; Server-Cookies ohne Zeile, Gültigkeit in UTC** | Kein Schema-Change, nichts zu tun. **Verhaltensänderung:** Server-Cookies laufen nach UTC ab (vorher um den Zeitzonen-Versatz des Servers verschoben). |
| 120 | **Fehlerdetails über IPC; Update-Downloads werden fortgesetzt** | Kein Schema-Change. **BREAKING (nur bei direktem Zugriff):** `SerializedException.CollectedInformation` ist `SerializedExceptionInformation[]` statt `KeyValuePair<string,string>[]`. |
| 119 | **Update-Dienst (Phase 5c): Masken für Freigaben, Vorlagen und Kassen** | Kein Schema-Change. Neu: `ITVComponents.WebCoreToolkit.Blazor.MudBlazor.UpdateServiceViews`, `AddUpdateServiceAdministration`, Rechte `Updates.Releases.View/.Write`. |
| 118 | **Update-Dienst (Phase 5b): Zuweisung und Stand zwischen Web und Kasse** | Kein Schema-Change (Tabellen aus §117). Neu: `IAgentUpdateBridge`/`AgentUpdateBridge`, `IClientAppUpdateSync`, `IModuleAssignmentAdministration`. Voraussetzung: `AddAgentServices`. |
| 117 | **Update-Dienst (Phase 5a): Freigaben, Paketablage und Feed im Web** | **Pflicht-Migration (6 Tabellen), nur wer das neue Paket einbindet.** Neu: `ITVComponents.WebCoreToolkit.EntityFramework.UpdateService`. |
| 116 | **Update-Dienst (Phase 4): Module installieren, zuweisen, zurückschalten** | Kein Schema-Change. **BREAKING (nur Phase-1-Nutzer):** `IUpdateServiceFacade` hat `AssignModulesAsync` und `ReportModulesLoadedAsync`. |
| 115 | **Plugin-Module: ein Ladekontext je Modul; Vertragsmarke der Pakete** | Kein Schema-Change. Neu: `Directory.Build.targets` (markiert jedes veröffentlichte Paket). Opt-in: `PluginFactory.AssemblyContextSelector`. |
| 114 | **Update-Dienst (Phase 3): Signatur des Feeds** | Kein Schema-Change. Opt-in: `FeedSigningThumbprints`, `RequireFeedSignature`. |
| 113 | **Update-Dienst (Phase 2): eine aktive Instanz, Übergabe zwischen Sitzungen** | Kein Schema-Change. **BREAKING (nur Phase-1-Nutzer):** `IUpdateServiceFacade.RegisterAsync` hat den Parameter `currentlyActive`, neu sind `ReportReleasedAsync` und `RoleChanged`. |
| 112 | **Update-Dienst (Phase 1); Korrektur der Typbeschränkung aus §110** | Kein Schema-Change. Neu: `ITVComponents.UpdateService(.Abstractions/.Client)`. **Korrektur:** `RestrictArgumentTypes` (§110) liess Proxy-Aufrufe leer ankommen und war über den deklarierten Parametertyp zu umgehen (§112.2). |
| 111 | **GenericService: Sitzungswechsel, Startfehler** | Kein Schema-Change, nichts zu tun. Neu: `ITVComponents.GenericService.Windows`. Opt-in: Einstellung `FailOnStartupError`. |
| 110 | **IPC über Named Pipe (neues Paket); Identität und Typen am Message-Server** | Kein Schema-Change. Neu: `ITVComponents.InterProcessCommunication.NamedPipe`. **Verhaltensänderung:** `JsonSettingsSecurityRepository` vergleicht Benutzer- und Rollennamen ohne Gross-/Kleinschreibung, ein Benutzer ohne Authentifizierungsart gilt auch bei den Berechtigungen für alle Arten (§110.4). Opt-in am `MessageServer`: `TrustClientIdentity`, `RestrictArgumentTypes`. |
| 109 | **Abmelden unter `/c/{sprache}`; Sprache und Zeitzone im Firmenprofil** | Kein Schema-Change. **Verhaltensänderung:** mit `AddCulturePath()` lässt der Pfad der Anmelde-Cookies das Kultur-Präfix weg (§109). **BREAKING (nur eigene Implementierungen):** `IOnboardingAdminHandler.NewBillingProfileAsync` ist neu. |
| 108 | **Sprach-JSON zeigt nie mehr den Rohwert; Auszahlungs-Reiter in vier Sprachen** | Kein Schema-Change, nichts zu tun. **Verhaltensänderung:** fehlt einem `{"de":…}`-Datensatz die Sprache und ein `Default`, erscheint `en` bzw. der erste Eintrag statt des JSON (einmal je Datensatz als Warnung im Log); bei invarianter Kultur gilt `Default` (§108). |
| 107 | **Kultur-Präfix fällt auf die Elternsprache zurück** | Kein Schema-Change, nichts zu tun. `/c/fr-ch/…` ergibt bei angebotenem `fr` jetzt Französisch statt der Vorgabe, sofern `FallBackToParentUICultures` gesetzt ist (Vorgabe). **Verhaltensänderung:** die Warnung „not among the supported ones“ fällt für solche Adressen weg (§107). |
| 106 | **Sprache je Mandant (`Tenants.Culture`), Zeitzone wird im Baum vererbt** | **Pflicht: Schema-Change** (Spalte `Tenants.Culture`, manuelles SQL §106.4) und beim **Baum**-Kontext Neuausrollen der Prozeduren/Funktionen (`ConfigureViews`). **Breaking:** `ISecurityRepository.GetTenantLocale(scope)` ohne Default-Umsetzung — eigene Repositories und Testattrappen müssen sie umsetzen. **Verhaltensänderung:** `GetTimeZoneHelper` vererbt im Baum. |
| 96 | **Konfigurierbares DB-Schema (Security- und Plugin-Kontexte)** | Kein Schema-Change. `ActivationSettings.CustomSchema` bzw. `CustomSchemaOptionsLoader`; Laufzeit-SQL schema-qualifiziert (SQL Server und PostgreSQL). **BREAKING:** Baum-Migrationen mit `ConfigureViews(mb)` schreiben `__SCHEMA__`. Wer sie auf eine neue DB anwendet oder skriptet, braucht `UseSchemaAwareMigrations(...)` (`EFRepo.SqlServer`/`EFRepo.PostgreSql`), auch ohne eigenes Schema. `SchemaAwareMigrationsOptionsExtension` → `ITVComponents.EFRepo.Migrations` (§96) |
| 95 | **MudBlazor-Admin-Maske: neuer Mandant bekommt eigenen Schlüssel** | Kein Schema-Change. `TenantAdminHandler.CreateTenantAsync` setzt `TenantPassword` wie die Onboarding-Handler. Abschaltbar über `TenantOptions.GenerateTenantPassword` (Vorgabe `true`). Ändern fasst den Schlüssel nie an; Altbestand wird nicht nachgetragen. Blazor-Plugin-Konstanten mit `encrypt:` jetzt mit dem Mandantenschlüssel. **Telerik: `UseExplicitTenantPasswords` Vorgabe jetzt `true`** (§95) |
| 94 | **Weitergabe von Dienst-Definitionen pflegbar; Baum-ViewModels ohne Konfiguration** | Kein Schema-Change. `Inheritable` an der Dienst-Definition (Baum) in Blazor und Telerik pflegbar. Telerik: ViewModel-Typargumente folgen dem Entitätstyp (`[ViewModelForEntity]`, `CustomGenericTypeArg.EntityParameter`); `ViewConfig:CustomViewGenericArgs` für die Baum-Masken nicht mehr nötig. **Verhaltensänderung im Telerik-Baum:** `Inheritable`/`ParentTenantId` werden jetzt gebunden (§94) |
| 93 | **ExternalServices: Zugangsdaten nur noch aus der Zeile** | **Verhaltensänderung.** Kein Schema-Change. Beim Start zieht `ExternalServiceCredentialMigrationService` Benutzer/Geheimnisse von den Definitionen in die Zeilen ihrer Besitzer; danach wirkt ein Geheimnis an der Definition nicht mehr (kein Rückfall in Auflösung, Token-Dienst und Zahlungs-Speicher). Direkt-Grants brauchen den `TokenEndpoint`. Telerik: Reiter „Zugangsdaten“ (§93) |
| 92 | **Eigene Anbieter-Zugänge in der Zugangsdaten-Zeile** | Kein Schema-Change. `ExternalServiceProviderCredentialStore` schreibt Geheimnisse in die Zeile des Mandanten statt an die Definition; liest zuerst dort, sonst noch das alte Geheimnis der Definition (§92) |
| 91 | **ExternalServices: Masken für Zugangsdaten** | Kein Schema-Change. Blazor: Reiter „Credentials“ (eigene/Plattform-Zugangsdaten, Weitergabe an Untermandanten, Widerruf auch beim Anbieter); Definition nur noch mit App/Header-Name. `IOAuthTokenService.RevokeAsync` neu, `IExternalServiceAdminHandler` erweitert. Telerik: Token-Endpunkt, Plattform-Schalter (§91) |
| 90 | **ExternalServices: Zugangsdaten auflösen** | **Pflicht: Daten-Updates.** Zugangsdaten und Token aus der nächsten Zeile im Baum (`Inheritable` an der Zeile, wie Settings), Plattform-Zeile nur mit `AllowPlatformCredentials`; direkte Grants am `TokenEndpoint`. Baum: stille Mitbenutzung des Eltern-Logins nur noch mit `Inheritable` (§90) |
| 89 | **ExternalServices: Zugangsdaten-Zeile (Schema)** | **Pflicht: Schema.** `ExternalOAuthServiceTenantLogins`: `TenantId` nullable, `CredentialJson`, `Inheritable`, zwei eindeutige Indizes (vorher Doppel bereinigen); `ExternalOAuthServices.AllowPlatformCredentials`. Noch ohne Verhaltensänderung (§89) |
| 88 | **ExternalServices: globale Dienste im flachen Modell, Schreibrechte Telerik** | Kein Schema-Change. Globale Dienste sind im flachen Modell zur Laufzeit wieder auffindbar; der Baum wirft bei einem unbekannten Dienstnamen keine NullReferenceException mehr; die Telerik-Maske lässt Mandanten-Admins nur noch eigene Dienste ändern/löschen und schaltet `Global` nicht mehr um (§88) |
| 87 | **Geheime Token-Parameter** | **Pflicht: 1 Spalte** `ExternalOAuthServiceParameters.IsSecret` (manuelles SQL, Vorgabe aus). Markierte Parameter werden wie das `ClientSecret` verschlüsselt, nicht mehr angezeigt, nicht exportiert und erst vor der Token-Anfrage entschlüsselt. Bestehende geheime Werte (z. B. `client_secret`) markieren (§87) |
| 86 | **Achse C: verlässlich, auch wenn die Kasse weg ist** | Kein Schema-Change. `OnSaleCompletedAsync` jetzt wirklich genau einmal (`TenantSale.PaidUtc` ist Concurrency-Token); Stripe/wallee speichern ihre Kennung vor dem Gerätestart; neuer Abgleich offener Terminalverkäufe im Hintergrund (3 Optionen, Vorgabe an); Verkaufsübersicht mit Terminal und „offen seit“, offene Terminalverkäufe von Hand abschliessen (neues Recht `TenantPayments.Settle`); Stripe-Terminal erstattet über die Belastung. `IPaymentsHandler` erweitert (§86) |
| 85 | **Eine Freigabe je Ort** | **Pflicht: 1 Spalte** `AssetTemplates.ReuseStoredShare` (manuelles SQL, Vorgabe aus). Mit Schalter zeigt `<ShareButton />` bzw. `CreateAsync` die bestehende anonyme Freigabe von Mandant + Vorlage + Pfad + Argumenten, statt eine zweite auszustellen; „Renew“ im Link-Dialog. **Behoben:** Besitzerrecht ohne Mandantengrenze, Vorlage bearbeiten löschte `ShareDialogConfig`. Nur bei eigener Implementierung: `ISharedAssetAdapter.FindReusableSharedAsset` (§85) |
| 74 | **Terminal-Verwaltung über die WebParts** | Kein Schema-Change, nicht breaking. Neue Schalter `PaymentViews:ActivateTerminalViews` (BillingViews), `ActivateStripeTerminals` (Stripe), `ActivateAgentTerminals` + `TerminalsContextType` (Billing). Die Texte `Terminals_*` liefert das Toolkit jetzt mit. **Wer die Terminals bisher im Code registriert, nimmt das heraus, bevor er die Schalter setzt** (§74) |
| 75 | **Terminal-Belege am Verkauf** | **Pflicht: 3 nullbare Spalten an `TenantSale`** (`TerminalReceiptJson`, `TipMinor`, `CompletionPendingSince`). Der Beobachter findet den Beleg jetzt am Verkauf vor; meldet ein Webhook vor dem Terminal, wird `OnSaleCompletedAsync` bis zum Beleg (höchstens `ReceiptWaitSeconds`) zurückgehalten. Neuer Hintergrunddienst, wallee Cloud mit Beleg, Schalter „Trinkgeld auf den Beleg“ (§75) |
| 73 | **Koppeln: das Web wählt die Anwendung** | **Pflicht-Migration für alle mit Sicherheitskontext**: `ClientAppTemplates.TypeKey` (eindeutig, nullbar), `DevicePairings.TenantId`/`ClientAppId` nullbar, `DevicePairings.ClientAppTemplateId`. **Breaking am Vertrag**: `IDevicePairingService.StartAsync(clientKey, typeKey, deviceLabel)`, `ConfirmAsync(userCode, clientAppId)`. Neu: **höchstens eine aktive Instanz je Client-Anwendung** — Bestand vorher mit der Abfrage aus §73.2 prüfen. Agent koppelt mit `typeKey` und übernimmt den `ClientKey` aus `PairingResult` (§73) |
| 71 | **Handler prüfen ihre Rechte selbst** | Kein Schema-Change, aber **breaking am Vertrag**: `IBillingHandler.CanAdminister` ist entfallen — dafür `CanView(BillingArea)` / `CanWrite(BillingArea)`. Der Konstruktor von `PaymentsHandler` nimmt zusätzlich `IEnumerable<IPaymentFeatureGate>` (über DI nichts zu tun). Die sechs `Billing.*`-Rechte waren tote Buchstaben und **gelten jetzt wirklich** — wer die Katalogpflege nicht über `Sysadmin` fährt, muss sie vergeben. Ein Host **ohne** `AddPaymentFeatureGate` bekommt jetzt auch die Anzeige zu, nicht mehr nur die Verkäufe (§71) |
| 70 | **Kassieren am Zahlungsterminal (Achse C)** | **Pflicht-Migration, wenn ihr `IPaymentsContext` implementiert**: Tabelle `TenantPaymentTerminals` + Spalte `TenantSales.TenantPaymentTerminalId` (nullable). Der Vertrag hat ein DbSet mehr — **breaking auch für Test-Attrappen**. Beim Host fehlen `ITerminalChoiceProvider` für `RemoteObjects` und die Sprachressourcen `Terminals_*`. **Merke: eine ausbleibende Antwort ist NICHT „nicht bezahlt“** — `Unknown` ist ein eigener Zustand, sonst baut man die Doppelbelastung ein (§70) |
| 69 | **Zahlungen sind nicht mehr „Stripe“** | **Pflicht: 3 UPDATEs an gespeicherten Daten** — `GlobalSettings.SettingsKey`, das **JSON** dieses Settings (sechs Felder nach `"Stripe"`) und `Features.FeatureName` + `PlanFeatures.FeatureKey`, je von `StripePayments` auf `TenantPayments`. **Schritt 2 vergessen = die Webhook-Geheimnisse sind still leer; Schritt 3 vergessen = das Modul ist für alle aus.** Dazu `Provider` an `TenantPaymentAccounts` **und** an `TenantSales` — das zweite ist beim Anlegen eingefroren, sonst geht eine Erstattung nach einem Anbieterwechsel an den falschen (§69) |
| 63 | **Hilfe-Ordner tragen eine Kennung** | **Pflicht-Migration, wenn ihr das Hilfesystem nutzt**: `HelpResourceFolders + RefTag (nvarchar(1024), NULL)`. Der Konfigurations-Export vergleicht Ordner ab jetzt über diese Kennung statt über den Pfad — damit reisen Umbenennen und Verschieben als das, was sie sind, statt als zweiter Ordner neben dem alten. Kennungen werden beim ersten Export nachgetragen, kein Backfill von Hand. **Dateiformat geändert**: `ResourceFolders[]` trägt `RefTag`/`Name`/`ParentRef` statt `Path`, die Ressource `FolderRef` statt `FolderPath` — eine ältere Ausgabe legt keine Ordner mehr an und sagt das im Vergleich (§63) |
| 62 | **Menü-Links tragen die Sprache** | Kein Schema-Change. `NavigationMenu.Url` ist ab jetzt der Link **in der Form, die dieser Host braucht** - unter Blazor **relativ**, weil ein root-absoluter Link den base-URI-Raum verlässt und dabei jeden Praefix aus `PathBase` verliert (so ging die fest gewählte Sprache bei jedem Menüklick verloren). Neu daneben `NavigationMenu.ModuleUrl`: die gespeicherte Url ohne jeden Präfix. **Rendern: `Url`. Vergleichen: `ModuleUrl`** - wer `Url` gegen einen Request-Pfad prüft oder etwas davorsetzt, muss umstellen. Gebaut wird über den neuen `IAppLink`; unter `AddBlazorContextUser()` ist er mitregistriert, sonst über `UseAppLinks()`. `[SlashPermissionScope]` führt jetzt die Sprache mit, `[scopeUnderBase]` bewusst nicht (§62) |
| 61a | **Sprache als URL-Präfix** | Kein Schema-Change. `AddCulturePath()` + `app.UseCulturePath()` **als allererste Middleware**, vor `UseSharedAssetPath`/`UseStaticFiles`/`UseRequestLocalization`/`UseRouting`/`UseTenantPathPrefix`. Ohne die Registrierung bleibt die Seite in der falschen Sprache (Log sagt es, einmal pro Prozess). Optional — wer kein Präfix will, ändert nichts (§61.1) |
| 61b | **Sprachauswahl** | `AddCultureSwitcher()` + `ICultureSwitcher.BuildUrlFor(...)` in der Dropdown. **Nicht von Hand bauen**: Präfix muss ersetzt statt angehängt werden, Query/Fragment müssen überleben, und der Wechsel muss ein voller Seitenladevorgang sein. Die Wahl setzt **kein Cookie** — sie lebt in der URL (§61.3, §61.4) |
| 57a | **Zahlungen an den Mandanten** | **Pflicht-Migration, wenn ihr `IPaymentsContext` implementiert**: `TenantPaymentAccounts`, `TenantSales`, `TenantSaleRefunds`, `TenantFeeWaivers` + `modelBuilder.ConfigurePayments()`. Wer den Zweig nicht will, implementiert den Vertrag nicht — `IBillingContext` ist unverändert (§57.2) |
| 57b | **Zweiter Webhook, zweites Secret** | `/billing/connect/webhook` mit `StripePayments:ConnectWebhookSecret` — **nicht** das Plattform-Secret. Zusätzlich `invoice.created` am bestehenden Plattform-Endpunkt abonnieren, wenn ihr den Gebührenerlass nutzt (§57.5) |
| 57c | **`AddPaymentFeatureGate`** | ohne diese Registrierung wird **jeder Verkauf abgelehnt** (fail-closed). Dazu Feature `StripePayments` im Katalog anlegen und mindestens einen `ITenantSaleObserver` registrieren, sonst erfährt der Shop nie von einer Zahlung (§57.6, §57.9) |
| 57h | **`Features.Enabled` heisst „gilt für alle"** | Kein Schema-Change, aber **Konfiguration prüfen**: `PaymentFeatureGate` verlangte bis `5.0.0-PRE233` `Enabled = true` **und** eine Aktivierung — genau die Konfiguration eines je Mandant **verkauften** Moduls (`Enabled = false` + Aktivierung) lehnte es stumm ab. Ab jetzt gilt dieselbe ODER-Regel wie in `SecureView`/`HasFeature`. Wer deshalb auf `Enabled = true` ausgewichen ist, stellt die Katalog-Zeile auf `false` zurück, sonst öffnet sich die Maske „Auszahlungskonto" auch ohne Modul. Instanzweite Notbremse bleibt `StripePayments:Enabled` (§57.7) |
| 57d | **Rückerstattung und Provision** | Stripe gibt die Provision **nicht** von selbst zurück. Vorgabe `RefundApplicationFeeByDefault: true` — auf `false` verdient die Plattform an rückabgewickelten Geschäften und der Mandant zahlt beim Storno drauf (§57.8) |
| 57e | Beträge in Minor Units | `AmountMinor`/`ApplicationFeeMinor` sind `long` in Rappen. Eigene Umrechnung über `CurrencyMinorUnits` — `* 100` ist für JPY, KRW, KWD und BHD still falsch (§57.3) |
| 57f | Gebührenerlass (optional) | rückwirkend verdient, nach vorne gewährt; erster Monat nie gratis. `WaivablePlanKeys` ist fail-closed; bei `Sliding` muss `(Schwelle − Bandbeginn) × Satz ≥ Grundgebühr` gelten (§57.11) |
| 57g | Ländercode am Konto | bei der Anlage fixiert und **nie mehr änderbar**; die Einrichtungsseite fragt ihn ab. Testmodus-Konten existieren im Livemodus nicht — beim Key-Wechsel `TenantPaymentAccounts` leeren (§57.12) |
| 60a | **Teilen-Maske füllt sich selbst** | Kein Schema-Change. Die Seite meldet ihre Argumentwerte über `<AssetScope Args="…">` — **dieselbe Zeile, die der Riegel schon braucht**; der `<ShareButton />` im Mantel liest sie beim Klick. Zusätzlich liest er benannte Gruppen aus dem Pfadmuster der Vorlage (`^/CustomerCare/Customers/(?<CustomerId>\d+)$`) — **nur benannte**, nummerierte tragen keine Bedeutung. Rangfolge aufsteigend: Pfad → Seite → `Context`. **Merke: die Seite gewinnt gegen den Pfad**, sonst baut man Links, die der eigene Riegel ablehnt. Bekannte Werte stehen in der Maske sichtbar, aber nicht editierbar; offene werden wie bisher abgefragt. **Merke: das ist KEINE Schranke** — dass ein fremder Datensatz nicht durchkommt, entscheidet weiterhin `ArgumentEnforcement` (Vorgabe `None`!) plus die Bestätigung in der Seite |
| 60b | **Erstes Argument setzt `Strict`** | Verhaltensänderung ohne Schema-Change: bekommt eine Vorlage über die Maske ihr ERSTES Argument und steht `ArgumentEnforcement` auf `None`, wird es auf `Strict` gehoben (mit Log-Zeile). **Nur beim Übergang** — ein späteres bewusstes `None` bleibt. **Bestehende Vorlagen mit Argumenten sind NICHT betroffen und bleiben auf `None`**, die müsst ihr von Hand umstellen. Ausserdem: die XML-Doku von `Strict` beschrieb bis hierher die verworfene Bedeutung („jede weitere Bestätigung muss dieselben Werte liefern" — kann nie auslösen); wirksam ist „die Bestätigung verfällt mit dem Vorgang" |
| 54g | **Vorlage bestimmt die Teilen-Maske** | **Pflicht-Migration**: `AssetTemplates + ShareDialogConfig` (nullable). Je Feld „wird gezeigt" und „Vorbelegung", gepflegt in der Vorlagen-Maske. **Eine Vorlage ohne die Angabe verhält sich unverändert.** `Visible: false` heisst **fest**, nicht eingeklappt; ein ausgeblendetes Pflichtfeld ohne Vorbelegung ist ein Konfigurationsfehler und wird in beiden Masken angezeigt. Unlesbares JSON gibt nichts vor, verhindert aber nichts (§54.5a) |
| 54f | **Laufenden Link weiterreichen** | Kein Schema-Change, keine Registrierung. `<ShareCurrentButton />` zeigt die laufende Adresse als QR-Code — **ohne** neue Freigabe, ohne Vorlagenwahl, ohne Ausstellungsrecht. Für „derselbe Vorgang auf einem zweiten Gerät". Sichtbar nur, wenn hier eine **gültige** Freigabe läuft (§54.6a) |
| 54e | QR-Code zum Link | Kein Schema-Change, keine Registrierung. Der Link-Dialog zeigt den Code auf Knopfdruck, speichert ihn als PNG und druckt ihn mit Titel und Link im Klartext. Die Länge ist unkritisch: angemeldet ~96 Zeichen (49 Module), anonym ~270 (73), Ad-hoc-Ticket ~535–940 (97–125); die Grenze liegt bei ~2300 (§54.7) |
| 54d | Freigaben bearbeiten | Titel, Gültigkeit, Empfänger und Filter lassen sich nachträglich ändern — **worauf eine Freigabe zeigt, nicht** (§54.5) |
| 56a | **Zugriffsprotokoll** | **Pflicht-Migration**: `SharedAssetAccess` + `AssetTemplates.AuditMode` (Vorgabe `All`). Geschrieben wird je VORGANG, nicht je Anfrage; Ansicht `/Account/ShareLog` (§56) |
| 56b | **`IAssetAccessLog`** | neu im Kern; die DB-Fassung kommt mit `UseDbSharedAssets`, sonst greift eine Null-Fassung. `ISharedAssetContext` neu `CurrentAsset`. Nur bei eigener Implementierung (§56.8) |
| 56c | Eigene Abfragen auf `SharedAssetAccess` | die Tabelle ist **mandantenfrei** — `TenantName` selbst einschränken, sonst liest man über Mandanten hinweg (§56.6) |
| 55g | **BEHOBEN: Gültigkeitsregel im Plugin-Ladevorgang** | Kein Schema-Change. Die Regel hing über `IsLegitSharedAssetPath` hinter JEDER Berechtigungsprüfung — also auch im Laden jedes Plugins, wo sie selbst nichts laden kann (138 Aufrufe je Seitenaufruf, Wiedereintrittssperre, weisse Seite). Sie ist jetzt ein eigener Schritt `ISharedAssetAdapter.VerifyAssetValidity`, gerufen einmal je Vorgang vom seitenzugewandten Weg. **Eine Regel darf damit `IFreshInjectablePlugin<T>` benutzen** — kein Notbehelf mit eigener Verbindung nötig. `AssetInfo` trägt neu `ValidityRuleKey` (§55.11) |
| 55f | **BEHOBEN: die Ticket-Anmeldung prüfte zu viel** | Kein Schema-Change. Ortsprüfung gegen den laufenden Pfad und Gültigkeitsregel liefen je ANFRAGE — also auch für `blazor.web.js`, CSS und Bilder, und vor Kanonisierung und Geltungsbereich: **weisse Seite** plus leere Verbindungszeichenfolge in der Gültigkeitsregel. Anmeldung prüft jetzt das Ticket samt seinem `RootPath`, der Riegel den laufenden Pfad und die Regel. **Breaking am Vertrag**: `GetTicketInfo(..., bool forAuthentication)` und `ISharedAssetContext.AuthenticationAsset`; wer selbst authentifiziert, nimmt `AuthenticationAsset` statt `CurrentAsset` (§55.10) |
| 55d | **BEHOBEN: anonyme Tickets meldeten niemanden an** | Kein Schema-Change. `AnonymousAssetAuthenticationHandler` kannte nur `AssetKey`+`AccessToken`; bei einem Ticket sind beide `null`, also endete **jeder** anonyme Ticket-Link lautlos im 404. Der Handler löst Ticket-Abschnitte jetzt selbst über `CurrentAsset` auf, ein ungültiges Ticket ist eine Ablehnung statt `NoResult`, und der Besucher heisst `#ANONYMOUS#` — **nicht** die Nonce (§55.8) |
| 55e | **Tickets tragen ihren Mandanten** | Kein Schema-Change, aber **alle ausgegebenen Tickets neu erzeugen**: `AssetTicket.TenantName` ist Pflicht und wird gegen den Mandanten aus der URL geprüft. Nötig, weil `EncryptForScope` ohne `Tenants.TenantPassword` auf die anwendungsweite Verschlüsselung zurückfällt — dann entschlüsselt dieselbe Nutzlast unter JEDEM Mandantennamen. Gespeicherte Freigaben sind nicht betroffen (§55.2, §55.3) |
| 55a | **Ad-hoc-Tickets** | **Pflicht-Migration**: `RevokedAssetTicket` + `AssetTemplates.AllowAdHoc` / `MaxAdHocMinutes` / `ValidityRuleKey`. Bestehende Vorlagen erlauben KEINE Tickets (§55) |
| 55b | **`ISharedAssetAdapter`** | neu `CreateAdHocTicket`, `GetTicketInfo`, `RevokeTicket`; `ISharedAssetContext` neu `SegmentKind`, `TicketTenant`, `TicketPayload`. Nur bei eigener Implementierung (§55.7) |
| 55c | `IAssetValidityRule` | optional — für "gilt, bis der Auftrag abgeschlossen ist". **Merke: eine benannte, aber nicht registrierte Regel lehnt ab** (§55.4) |
| 54a | **Teilen bedienbar** | `<ShareButton />` auf der teilenden Seite, Übersicht `/Account/Shares`. Kein Schema-Change; vorher entstanden Freigaben nur über Host-Code (§54) |
| 54b | **`ISharedAssetAdapter`** | neu `ListSharedAssets`, `RotateAnonymousToken` und je eine Link-Überladung mit `origin` statt `HttpContext` (der Circuit hat keine Anfrage). Nur bei eigener Implementierung (§54.4) |
| 54c | `##ANONYMOUS` vs. `#ANONYMOUS#` | **nicht dasselbe**: der Filter am Asset heißt `##ANONYMOUS`, der Name des Besuchers `#ANONYMOUS#` — sie werden nie verglichen (§54.5) |
| 53a | **Riegel am Ausgang** | `services.UseSharedAssetGuard()` (MVC) bzw. `<AssetScope>` (Blazor). Ohne Vorlage mit Argumenten passiert nichts; mit einer solchen wird eine unbestätigte Antwort **verworfen** (§53) |
| 53b | **`ISharedAssetContext`** | neu `Require`, `Confirmed`, `Denied`, `MustHoldBack`, `Enforcement`, `ResetConfirmation`. Nur bei eigener Implementierung (§53.2) |
| 53c | `IAssetArgumentResolver` | optional — nötig, wenn ein Endpunkt nur ein Unter-Objekt kennt (Position statt Auftrag, Datei statt Vorgang) (§53.6) |
| 52a | **Asset-Argumente** | **Pflicht-Migration**: `AssetTemplateArgument`, `AssetTemplateConsumer` + `AssetTemplates.ArgumentEnforcement`, `SharedAssets.ArgumentValuesJson`, `SharedAssets.RecipientLabel`. Verhalten unverändert, solange eine Vorlage keine Argumente führt (§52) |
| 52b | **`ISharedAssetAdapter`** | neue Überladung `CreateSharedAsset(…, argumentValues, recipientLabel, out error)`; die alte bleibt. Nur bei eigener Implementierung (§52.4) |
| 52c | Vorlagen löschen | Argumente und Endpunkte verweisen **ohne Fremdschlüssel** auf die Vorlage — wer selbst Vorlagen löscht, muss sie mitnehmen (§52.1) |
| 51a | **Asset-Argument-Registry** | **Pflicht-Migration**: 2 neue Systemtabellen (`AssetConsumer`, `AssetConsumerArgument`), mandantenfrei. Kein Verhaltenswechsel, neue Seite `/Security/AssetConsumers` (§51) |
| 50a | **`UseSharedAssetPath()`** | Pflicht, wenn ihr geteilte Assets benutzt: **ganz vorne** in der Pipeline, vor `UseStaticFiles`/`UseAuthentication`/`UseRouting`/`UseTenantPathPrefix` (§50.2) |
| 50b | **`IGetAnonymousAssetQuery.Execute`** | `(IQueryCollection, out bool)` → `(string assetKey, string accessToken, out bool)`; `IAnonymousAssetLinkProvider.CreateAnonymousLink` → `CreateAnonymousToken(FullAssetInfo)` — nur bei eigener Implementierung (§50.4) |
| 50c | **`~[SlashPermissionScope]`** | in Views auf `~[SlashScopeUnderBase]` umstellen, sonst steht der Präfix doppelt in der URL (§50.5) |
| 50d | **`ITVenture.Ajax.baseUrl`** | `@Html.ItvClientContext()` ins MVC-Layout (setzt `baseUrl` aus `PathBase` + `assetSegment`); eigenes hart gesetztes `"/"` entfernen (§50.3) |
| 50e | `SharedAssets.RootPath` | prüfen, ob Altwerte ein Mandantensegment enthalten — geprüft wird gegen die präfixfreie Form (§50.7) |
| 42a | **`HasPermission`** | Parameter `ClaimsPrincipal user` entfällt — Aufrufstellen kürzen; eigene `I…AdminHandler`-Implementierungen nachziehen (§42.1) |
| 42b | **Workflow: Fault** | ein gescheiterter Vorgang läuft **nicht mehr** von selbst weiter — nur noch per `RetryFaulted`. Kein Schema-Change, aber Monitoring prüfen (§42.2) |
| 42c | `UserTaskCompletionStatus` | neuer Wert `InstanceNotResumable` (hinten angehängt) — nur relevant für eigene Aufgaben-Masken (§42.3) |
| 42d | **Pakete** | `…Blazor.MudBlazor` und `…Blazor.MudBlazor.AdminViews` zusammen hochziehen (§42.4) |
| 43a | **`PagedResult<T>` / `ListQuery`** | zusammengelegt nach `ITVComponents.WebCoreToolkit.Blazor.Paging` (Paket `…Blazor.MudBlazor`); `UserListQuery`→`ListQuery`, `UserListContext`→`AdminContext` (§43) |
| 43b | **Workflow-Abfrage** | `…WorkflowViews.Common.ListQuery` heisst jetzt `WorkflowListQuery` — sie trägt `Status` statt `TenantId` und war nie derselbe Typ (§43.1) |
| 48a | **`WorkflowDefinition.Id`** | heisst `TechnicalName` — hart umbenannt, kein Alias. JSON-Format und DB-Spalte unverändert, also **keine Migration** (§48.1) |
| 48b | **Definitions-URLs** | `/Workflow/Definitions/{name}/{version}` → `/Workflow/Definitions/{key}`; fest verdrahtete Links nachziehen (§48.2) |
| 48c | `IWorkflowDesignHandler` | neu `GetDefinitionByKeyAsync`; `WorkflowDefinitionListItem.Id`→`TechnicalName` plus `Key` — nur bei eigener Implementierung (§48.3) |
| 1 | `IFileHandler.AddFile` | `ModelStateDictionary` raus, `FileOperationResult` zurück; Namespace → `ServiceShared.FileHandling` |
| 1b | `IFileHandler.ReadFile` (sync) | `ref`/`out byte[]` → `FileReadResult ReadFile(id, identity)` (Stream-basiert, wie async) |
| 2 | `IRespondingFileHandler.GetUploadResult` | `IResult` → `FileReadResult`; Namespace → `ServiceShared.FileHandling` |
| 3 | DiagnosticsQuery-Texte | `context.User`→`User`, `context.RequestServices`→`Services` |
| 4 | `IContextUserProvider` | `HttpContext`-Member → `IHttpContextUserProvider` |
| 5 | `CookieScopeOptions.DefaultScopeExpression` | `Func<HttpContext,…>` → `Func<IContextUserProvider,…>` |
| 6 | Blazor-Host | `AddBlazorContextUser()` + `<ContextUserInitializer/>` + `<TenantUrlGuard/>` + `AddBlazorPermissionScope(…)` + `AddWebCoreToolkitServiceShared()` |
| 7 | **Onboarding EF** (2a/2b) | **`modelBuilder.ConfigureOnboardingModel()` bedingungslos im `OnModelCreating`** (Keys/FKs, design-time-relevant) + `dotnet ef migrations add` → neue Tabellen `PendingOnboarding` + `TenantInvitation` (unique `Token`); `InvitationStatus.Expired` = kein Schema-Change |
| 8 | **Onboarding Config** (2c) | optional `TenantSetup`-GlobalSetting um `AllowRootTenantCreation` / `DefaultParentTenant` erweitern |
| 9 | **Onboarding Mail/Nav** (2b) | `IAppMailSender` via `UseDefaultMailSender` (auto) oder eigene Impl; Nav-Link auf `/Account/Onboarding/Invitations` |
| 10 | **EntityWriteTracker** (FK-Cache) | optional `ActivationSettings.UseEntityTracker = true` für sofortige FK-Label-Cache-Invalidierung; alter `IForeignKeyWriteTracker` entfallen → `IEntityWriteTracker` |
| 10a | **Permissions/Navigation sofort** | gleicher Schalter invalidiert Cookie-Permission-Cache, Navigator & `isAuthenticatedCache` automatisch; für sofortiges UI-Re-Render optional `<EntityChangeRefresher>` (Blazor) um das Menü legen |
| 11 | **Per-Op-Context** (opt-in, §8) | falls ihr den System-Context als `"sys"`-Dependency konfiguriert: `AddDependency(…, p=>p.GetService<IDbContextFactory<AppCtx>>().CreateDbContext(), disposeWithScope:true)`; Plugin-Konsumenten `using var s = pluginHelper.CreateOperationScope()`; Diag/FK-`RegisterService` ggf. `ScopedDataSource` zurückgeben. **FileHandler** sind automatisch abgedeckt (§8.4) — sobald „sys" scope-owned ist, greift der per-Op-Context im Up-/Download ohne weitere Verdrahtung. Ohne Änderung = bisheriges (geteiltes) Verhalten |
| 12 | **Auto-Permission-Registration** (opt-in, §9, neu `PRE098`) | `ActivationSettings.AutoRegisterRequestedPermissions = true` + `AutoRegisterPermissionsGrantRole = "<globale Admin-Rolle>"` → angeforderte Permissions werden on-the-fly angelegt und der Admin-Rolle gegrantet; danach `Program.cs`-„ensure permissions"-Block entfernen (Sync-Pflicht). Ohne Änderung = bisheriges Verhalten (statischer Seed nötig) |
| 13 | **Onboarding Tenant-Anlage** (§10, neu `PRE108`) | **Pflicht-Migration ab `5.0.0-PRE108`** für neue Spalte `PendingOnboarding.CreatedTenantId` (`dotnet ef migrations add PendingOnboardingCreatedTenantId` → `database update`), sonst Runtime-Crash. Behebt IDENTITY_INSERT-Crash beim Template-Apply + macht den Blazor-Abschluss atomar (keine halben/doppelten Tenants). Keine Config-/API-Änderung. MVC-Flow: nur Crash-Fix, keine Tx-Härtung |
| 14 | **Rollendefinitionen-Tab** (§10.4, `PRE108`) | Automatisch: Haupt-Grid zeigt nur bearbeitbare Zeilen (Kind-Write-gated), Anzeigename bevorzugt (Translate). Optional: `TenantSetup.ForceDedicatedRoleForMappings = true` erzwingt Neu-Rolle beim RoleMapping-Anlegen (kein Picker für bestehende Rollen). Keine Migration |
| 15 | **Delegation-Rolle** (§10.4, `PRE108`) | Dritter RoleMapping-Typ (Enum additiv, keine Migration). **Zwei neue Permissions seeden:** `Onboarding.Admin.RoleMappings.Delegation` (Voll-Edit) + `Onboarding.Admin.RoleMappings.DelegationAssign` (nur sehen + PermissionSets zuweisen). Via Auto-Permission-Registration (§9) sonst automatisch |
| 16 | **Paket-Versionen** (§12, `PRE118`) | NuGet-Refs auf `ITVComponents 5.0.0-PRE118`; Framework/3rd-party mitziehen (EFCore/AspNetCore/Extensions/System.* `10.0.9`, Npgsql `10.0.2`, MudBlazor `9.6.0`, BlazorMonaco `3.5.0`, Scriban `7.2.5`, OpenApi `3.8.0`, Saml `8.19.1`, Azure.Blobs `12.29.1`, protobuf `3.35.1`/grpc.tools `2.82.0`, PrettyPrompt `6.0.4`, PS.Automation `7.6.3`, WPF-Toolkit `5.1.2`, Stripe `52.1.0`). **NICHT** anheben: `Microsoft.CodeAnalysis.*` (bleibt `5.0.0`, sonst NU1107 mit EFCore.Design), Test-Stack (Test.Sdk 17, MSTest 3) |
| 17 | **ItvErrorBoundary** (§13, opt-in) | `<ItvErrorBoundary>@Body</ItvErrorBoundary>` im Host-Layout (`@using …Blazor.SharedComponents`) → Komponenten-Fehler reißen den SignalR-Circuit nicht mehr ab. Override-Slots `Notification`/`Actions` mit `ItvErrorContext` |
| 18 | **PermissionSet cross-tenant** (§14, `PRE118`) | **Pflicht:** neue Migration mit `SqlColumnsSyntaxHelper.ConfigureViews(migrationBuilder)` (deployt neue TVF `GetEffectiveTenantUserRoles` + regenerierte Rollen-Tree-Procs). Ohne = Downline-Propagation aktivierter PermissionSets greift nicht. Kein Schema-Change, LINQ-Zwilling ohne Migration |
| 19 | **Tenant-Template** (§15, opt-in) | optional `TenantSetup.BasicTenantType` (Template über TenantType statt Name); per-Bereich Apply-Modes `Auto`/`Additive`/`Forced` (Default = altes Forced-Verhalten); `Extensions`-Modell geändert (Payload seit §18 typisiert-polymorph, **nicht** mehr back-compat — s. Zeile 22); Re-apply via `services.ApplyTenantTypeTemplate(...)` bzw. Grid-Button. Kein Schema-Change |
| 20 | **Billing Add-ons n:m** (§16) | **Pflicht:** im App-Context DbSet `AddOnPrices` → **`PlanAddOns`** + **`PlanAddOnPrices`** (`IBillingContext` geändert, sonst Compile-Break); **neue Migration** `BillingAddOnPlanLink` (dropt `AddOnPrices` + `AddOn.BillingInterval`, legt `PlanAddOns`/`PlanAddOnPrices` an). Add-on-Preis/Buchbarkeit jetzt pro Plan, Interval vom Plan geerbt. UI/Checkout/Sync automatisch. Ersetzt das Add-on-Multi-Currency-Delta |
| 21 | **Config-Export erweiterbar + Billing-Sektion** (§17, opt-in) | Kein Schema-Change. Für Billing im Export: `services.AddBillingConfigExtension()` beim Startup + Config-Handler-Plugin bekommt `IServiceProvider` in den Ctor (optionaler 2. Param) + Context implementiert `IBillingContext`. Ohne = Billing fehlt im System-Config (kein Crash). Provider-IDs/Subscriptions bewusst ausgeschlossen. Neue Erweiterungspunkte in `EFRepo.DataSync` (`IConfigExtension`/`AddSystemConfigExtension`) |
| 22 | **TenantTemplate-Extensions typisiert** (§18) | Payload `string` → polymorpher `TemplateExtensionPayload`; `ITenantTemplatePartHandler.Extract/Apply` typisiert; Legacy-string-Converter entfällt. **Clean Cut:** in DB gespeicherte Templates **mit** Extensions (EmployeeRoleMappings) brechen beim Deserialisieren → betroffene Templates neu extrahieren. Templates ohne Extensions unberührt. Keine Migration. Library-seitig erledigt |
| 23 | **Navigations-Metadata** (§19, `PRE130`) | **Pflicht-Migration** für neue Spalte `NavigationMenu.Metadata` (`dotnet ef migrations add NavigationMenuMetadata` → `database update`), sonst schlägt jede Navigations-Query mit *„Invalid column name 'Metadata'"* fehl. Nur additive nullable Spalte, keine Datenmigration. Bestehende Einträge = NULL |
| 24 | **Help-Button + maximierbare Dialoge** (§19, `PRE130`, opt-in/automatisch) | Opt-in: `HelpSlug` als Metadata am Nav-Eintrag + `<HelpButton />` (`@using …AdminViews.HelpViews`) ins Host-Layout → Seiten-Hilfe als Popup (fail-silent). Automatisch: maximierbare Detail-/CodeEditor-Dialoge, Hilfe tenant-präfixiert + Medien-Skalierung, Config-Export-Härtung; Billing-Export-Sektion jetzt via WebPart-Flag `BillingConfigExportPartOptions.ActivateBillingConfigExport` (statt manuellem `AddBillingConfigExtension()`, §17) |
| 25 | **System-Log „Eintrag verfolgen" + Index** (§20) | Kein Breaking Change, keine Config, keine neue Permission — der Augen-Button in `/Util/SystemLog` zeigt je 20 Einträge vor/nach einer Nachricht (einstellbar). **Empfohlen:** Index `IX_SystemLogEventTime` auf `SystemLog (EventTime, SystemEventId)` **manuell** nachziehen (SQL in §20) — **nicht** via `dotnet ef migrations add`, der Snapshot driftet und würde fremde Änderungen mitschleppen. Ohne Index läuft alles, sortiert aber über die ganze Tabelle |
| 26 | **Zustimmungen im Onboarding** (§21) | **Pflicht:** DbSet `ConsentRecords` im Onboarding-Context (beide Context-Interfaces erweitern neu `IOnboardingConsentContext`, sonst Compile-Break) + Tabelle `ConsentRecord` **manuell** anlegen (SQL in §21.1) + Spalte `HelpTopic.ShowInMenu bit NOT NULL DEFAULT 1` (§21.4). Beide Onboarding-Handler haben `IConsentProvider` als neuen Ctor-Parameter (über `AddMudBlazor*OnboardingViews` automatisch). `BillingProfileViewModel.AcceptTos` hat seine Pflicht-Annotation verloren, `BillingProfileForm` braucht neu den Parameter `ConsentPoints` — wer beides ohne die mitgelieferten Seiten verwendet, muss selbst prüfen bzw. setzen. **`Scope` je Punkt (`User`/`Tenant`/`Both`, Default `User`) entscheidet, ob eine Zustimmung einmalig der Person gilt oder mit jedem Mandanten neu fällt** (§21.2.1). Ohne GlobalSetting `Consent` bleibt es beim einen eingebauten Schalter (Verhalten wie bisher, weiterhin ohne Nachweis). **Neue Permission `Onboarding.Admin.Consents.View` seeden** (§21.6) für den Reiter *Zustimmungen*; ein Schreib-Gegenstück gibt es bewusst nicht. Neue Konto-Seite `/Account/Onboarding/MyConsents` (nur Anmeldung nötig) — dort lassen sich freiwillige Zustimmungen ändern, Pflicht-Punkte nur nachlesen |
| 27 | **Selbstregistrierung + Standard-Mandant** (§22) | Kein Schema-Change. `/Account/Register` existiert neu (der Verweis auf der Anmeldeseite lief bisher ins Leere) und ist **standardmässig abgeschaltet**. Freigeben mit `TenantSetup.AllowSelfRegistration = true` **plus** `DefaultUserTenant` (+ `DefaultUserTenantRole`) — sonst landet der Registrierte in einer leeren Mandanten-Übersicht. Zuweisung nach der Mailbestätigung, nur wenn der Benutzer nirgends Mitglied ist und keine Einladung wartet. `IOnboardingHandler` hat ein neues Member (`AssignDefaultTenantAsync`) — **eigene Implementierungen des Interfaces brechen**. Der Verweis auf der Anmeldeseite hängt jetzt zusätzlich an `ISelfRegistrationPolicy` (neu in `WebCoreToolkit/Security`, optional aufgelöst — ohne Onboarding-Paket unverändert). `JoinRegister` ist unverändert erreichbar und braucht das Flag nicht |
| 28 | **Zusatzangaben-Module** (§23) | Kein Schema-Change, opt-in. Ohne GlobalSetting `CustomCompanyInfo` passiert nichts. Module sind globale Plugins nach `ICustomCompanyInformationHandler` (Blazor-frei); Reiter erscheinen im Onboarding **und** neu im Firmenprofil (Tab 1), dort gated durch `EditPermission` des Moduls — geprüft beim Anzeigen **und** beim Schreiben. Der Feld-Renderer ist nach `Blazor.MudBlazor/SharedComponents/DeclaredFieldsForm.razor` gewandert (`UserTaskFieldsForm` = Adapter, API unverändert); zwei Verhaltenskorrekturen betreffen auch die Workflow-Aufgabenmasken (Ja/Nein-Pflichtfeld startet auf `false`, Vorbelegung ohne `ResetKey`) |
| 29 | **Anonym ladbare Plugins** (§24) | **Pflicht:** Spalte ``WebPlugins.AllowAnonymous bit NOT NULL DEFAULT 0`` **manuell** anlegen (SQL in §24.1) — **nicht** via ``dotnet ef migrations add`` (Snapshot-Drift, s. §20). Sonst schlägt jede Plugin-Query mit *„Invalid column name 'AllowAnonymous'"* fehl. Danach je Plugin setzen, das **vor** der Anmeldung greifen soll — allen voran die Zusatzangaben-Module aus §23, sonst fehlt ihr Reiter im anonymen Onboarding. Nur für **globale** Plugins wirksam (Mandanten-Zeilen liefern immer ``false``). Greift nur im Anonym-Fall; für angemeldete Benutzer entscheidet weiter die Berechtigung. Neue ``VerifyUserPermissions``-Überladung mit ``out bool isUserAuthenticated`` (additiv) |
| 30 | **Blazor-Dashboard** (§25) | **Pflicht:** vier Spalten **manuell** anlegen (SQL in §25.1) — `Widgets.InitiallyActive bit NOT NULL DEFAULT 0`, `Widgets.SortOrder int NOT NULL DEFAULT 0`, `UserWidgets.ColSpan int NOT NULL DEFAULT 0`, `UserWidgets.ParamValues nvarchar(max) NULL`; **nicht** via `dotnet ef migrations add` (Snapshot-Drift, s. §20). Sonst schlägt jede Widget-Query mit *„Invalid column name 'InitiallyActive'"* fehl. Neu: Fläche `<DashboardHost>` + fertige Seite `/Dashboard`, Daten über `IDiagnosticsQueryService` **ohne** HTTP-Umweg. Standard-Sammlung über **Initially active** + **Sort order** im Widget-Editor; wer noch keine eigenen Widgets hat sieht sie ungespeichert, beim ersten Bearbeiten wird sie kopiert. **Template-Bruch:** gerendert wird mit **Scriban**, `{{ ->Key }}` und `{{ $expr }}`/`{{ !$expr }}` aus `processMessage` funktionieren **nicht** mehr (Tabelle in §25.4); Modell ist `Rows`/`Row`/`Count`/`Params`/`Title`. `InputConfig` hat eine neue, neutrale Form (§25.5) — alte Kendo-Configs werden ignoriert statt zu brechen, `MaskedText` wird Textfeld. Parameter-Eingaben werden neu mitgespeichert und sind später änderbar. `/DBW` schleift `ColSpan`/`ParamValues` mit; eigene Kopien dieser Endpunkte müssen das auch (§25.6). **Mobil** (§25.7): Spaltenzahl folgt dem Viewport (Xs = 1, Sm = Hälfte), gespeicherter `ColSpan` bleibt die Absicht des Benutzers; **Umsortieren per Ziehen geht auf Touch nicht** (HTML5-Drag-Ereignisse) → dafür „nach vorn/nach hinten" im Kachel-Menü |
| 31 | **Fortlaufender Aufgaben-Dialog** (§26) | Kein Schema-Change, opt-in. `UserTaskDialog` kann mit `Continuous=true` (und leerer `TokenId` = „nächste Aufgabe dieser Instanz") einen mehrstufigen Vorgang in **einem** Dialog durcharbeiten; wartet zwischen zwei Benutzer-Schritten auf automatische Aktivitäten (`WaitTimeout`, Standard 30 s). `IWorkflowTaskHandler` hat ein neues Member `FindNextAsync` — **eigene Implementierungen des Interfaces brechen**. Welche Schritte geführt werden, sagt das **Modell**: neue Knotenfelder `RunsInAssistant` (Schalter) und `EndsAssistant` (CScript, beim Abschluss nach dem Übernehmen der Ergebniswerte ausgewertet), beide im Editor-Reiter *General*; Ergebnisse in `UserTaskDescriptor.RunsInAssistant` bzw. `UserTaskCompletionResult.EndsAssistant` (Ctor additiv erweitert). Der Dialog-Parameter `Continuous` ist deshalb **`bool?`** (null = Modell entscheidet) — ein Assistent, den man zwischendurch schließt, kommt aus der Arbeitsliste heraus als Assistent zurück. Bestehende Definitionen unberührt. **Empfohlen:** `EntityWriteTrackerInterceptorOptionsLoader<WorkflowContext>` über den vorhandenen Options-Loader legen (§26.2), sonst wartet der Dialog im 3-s-Takt statt auf Weckruf. **Umzug:** `EntityChangeSignal<TContext>` → `ITVComponents.WebCoreToolkit.EntityFramework.Caching` (Vertrag/Registrierung/Verhalten unverändert, nur `using` anpassen, wenn die Klasse namentlich verwendet wird). **Neu, optional:** Sammelfenster je Thema für den Weckruf (`EntitySignalDebounceSettings`, §26.3) — über `ActivationSettings.EntityChangeSignal`, `services.Configure` oder den GlobalSettings-Eintrag `EntityChangeSignal` (der gewinnt). Verzögert **nur** die aktive Benachrichtigung, nie den Zeitstempel; vorbelegt ist einzig `WorkflowProgress` mit 250 ms, `Security`/`Navigation` melden wie bisher sofort |
| 32 | **Export-Profile für den System-Config** (§27) | Kein Schema-Change, opt-in. Ohne Konfiguration unverändert (eingebaut sind `Full` und `BasicOnly`). Profile über `services.Configure<ConfigExportProfileOptions>(…)` — **nicht** über GlobalSettings, die Profile werden gebraucht, bevor eine Neuinstallation Settings hat. `ActiveExtensions` benennt **Section-Keys**, nicht Handler-Typen; weggelassen = alle registrierten. Der Download trägt das Profil im Bezeichner (`sysCfg@Help`), der **Upload bleibt auf `sysCfg`** (neuer, optionaler `ConfigUploadIdentifier`; ohne ihn wird der Profil-Anteil automatisch abgeschnitten). **Wichtigster Teil ist die Absicherung:** die Basis-Sektionen des Vergleichs sind jetzt alle null-geschützt, und ein Teil-Export erklärt seine Absicht per `OmitBasicData` **in der Datei** — sonst käme eine Datei ohne Grunddaten als vorausgewählter Löschlauf über Plugins, Permissions, Rollen, Navigation und Settings aus dem Diff. Ältere Exportdateien profitieren mit |
| 33 | **Hilfesystem im Config-Export** (§28) | Kein Schema-Change, opt-in, standardmässig aus. Einschalten per WebPart-Flag `HelpConfigExportPartOptions.ActivateHelpConfigExport = true` (WebPart `…EntityFramework.HelpSystem.WebPartInit`) oder `services.AddHelpConfigExtension()`. Voraussetzung wie bei Billing: Context implementiert `IHelpSystemContext` **und** das Config-Handler-Plugin bekommt den `IServiceProvider` in den Ctor — sonst bleibt die Sektion still wirkungslos (kein Crash). Übertragen werden Themen (Schlüssel `Slug`), Inhalte je Kultur, Ordner, Ressourcen-Einträge **und die Dateien samt Inhalt** (Base64 inline, vorbelegt 2 MB je Datei / 20 MB gesamt, einstellbar über `Contents` in den WebPart-Optionen). **Nur aus dem eingebauten EF-Blob-Store** — bei eigenem `IHelpResourceStore` reisen Metadaten, und der Diff meldet gesammelt, welche Dateien deshalb fehlen. Beim Import wird der `FileIdentifier` **neu vergeben**; SHA-256 je Datei verhindert, dass unveränderte Blobs neu geschrieben werden. Ordner werden nur angelegt, nie geändert oder gelöscht (bewusst, s. §28). Neue ProjectReference `HelpSystem → EFRepo` |
| 34 | **`ChangeDetail`: Anzeige ≠ Nutzlast** (§28.2) | Kein Breaking Change, rein additiv: `DisplayValue`, `DisplayCurrentValue`, `ReadOnly`. Ist `DisplayValue` gesetzt, zeigt der Diff-Dialog diese Zusammenfassung statt des Rohwerts (und kein Eingabefeld); `NewValue` bleibt die Nutzlast, `SimpleDataApplyer` unverändert. Nötig für Base64-Inhalte — **ohne `ReadOnly` zerstört ein Tastendruck im Feld die Datei**. Bestehende Extensions und Dialoge verhalten sich unverändert (alles null/false vorbelegt); eigene `IConfigExtension`s können die Felder ohne Vertragsänderung am Ergebnis von `MakeDetail(...)` setzen |
| 35 | **Workflows laufen von selbst an** (§29) | **Pflicht-Migration:** `dotnet ef database update` für den `WorkflowContext` (Migration `WorkflowStartTriggers`, für SQL Server **und** PostgreSQL mitgeliefert; Snapshot geprüft, keine Fremd-Änderungen). Alternativ das gleichwertige SQL in §29.1. Ohne die Tabelle schlägt jedes Speichern einer Workflow-Definition mit *„Invalid object name 'WorkflowStartTriggers'"* fehl. Neu am Start-Knoten: **Nachrichten-Start** (Name + Modus `AlwaysStart`/`CorrelateOrStart`/`StartIfNoneRunning`) und **Zeitplan-Start** (Muster + feste Startwerte + „überspringen, solange der vorige Lauf läuft"). Beides gilt für den **Mandanten der Definition**; öffentliche Definitionen lösen bewusst nicht aus. Bestehende Definitionen sind unberührt und bekommen ihre Auslöser erst beim nächsten Speichern. `IWorkflowStore` hat **fünf neue Member** (`FindMessageTriggers`, `ClaimDueScheduleTriggers`, `UpdateScheduleTrigger`, `PeekNextScheduleDueUtc`, `HasRunningInstance`) — **eigene Store-Implementierungen brechen**. Betrieb: fällige Zeitpläne werden mit **Anspruch** aufgegriffen (sonst liefe derselbe Auftrag je Cluster-Knoten einmal an); verpasste Termine werden **einmal** nachgeholt, und ein gescheiterter oder übersprungener Start schiebt den Termin trotzdem weiter |
| 36 | **`TimeTable` umgezogen** (§29.4) | **Breaking:** `ITVComponents.ParallelProcessing.TaskSchedulers.TimeTable` → **`ITVComponents.Scheduling.TimeTable`** (Kernpaket `ITVComponents`, kein neues Paket). Nur `using` anpassen, Verhalten und Muster-Format unverändert. Grund: ausser dem Aufgaben-Verteiler brauchen sie inzwischen auch der Web-Hintergrunddienst und die Workflow-Auslöser — keiner davon soll deswegen auf `ParallelProcessing` verweisen müssen. Neu additiv: `TimeTable.RunsImmediately`/`Pattern` (lesend) und `ITVComponents.Scheduling.ScheduleEvaluator` — rechnet in Ortszeit, liefert **UTC**, prüft Muster mit Klartext-Meldung (auch solche, die formal stimmen und nie zutreffen) und liefert eine Termin-Vorschau |
| 37 | **Nachrichten-Empfang am Schritt** (§30) | Kein Schema-Change, opt-in, rein additiv. Neuer Knoten `BoundaryMessageNode` (Diskriminator `boundarymessage`) — hängt wie der Fristen-Timer an einem parkenden Schritt und feuert auf eine eintreffende Nachricht, unterbrechend oder als Nebenpfad. **Merke: ein nicht unterbrechender Empfang bleibt scharf und feuert wieder** (anders als der Timer, dessen Fristenliste einmal durchläuft) — `CountVariable` zählt mit. Nutzdaten gehen beim Nebenpfad in dessen Scope-Kopie, beim Abbruch in den Hauptfluss. Bestehende Definitionen unberührt; wer eigene Knoten-Editoren pflegt, bekommt den Typ erst mit der Designer-Erweiterung angeboten |
| 38 | **Vorgänge anhalten/fortsetzen** (§31) | **Pflicht-Migration:** `dotnet ef database update` für den `WorkflowContext` (Migration `SuspendAndFaultCode`, beide Provider, Snapshot geprüft) — legt `WorkflowInstances.Suspended`, `SuspendedReason`, `FaultCode` an und ersetzt `IX_WorkflowInstances_Status_Priority` durch `IX_WorkflowInstances_Status_Suspended_Priority`. Ohne die Spalten schlägt jede Instanz-Query fehl. `IWorkflowMonitorHandler` hat ein neues Member `SetSuspendedAsync` — **eigene Implementierungen des Interfaces brechen**. **Merke: angehalten ist ein eigenes Feld, KEIN `WorkflowStatus`-Wert** (der Vortrieb setzt den Status ständig auf Running zurück und hätte es still aufgehoben); die Instanz behält ihren Status und trägt das Kennzeichen daneben. Nachrichten und Fristen erreichen eine angehaltene Instanz weiterhin — sie laufen nur nicht los. `Faulted` ist ausdrücklich anhaltbar, `Completed`/`Cancelled` nicht |
| 39 | **Fehler-Code** (§32) | Rein additiv, kein Breaking Change. `ctx.Fail(message)` bekommt eine zweite Form `ctx.Fail(message, code)`; neue Knotenfelder `ErrorCodeVariable` an Aktivität und Subworkflow-Aufruf (Editor: *Error code → variable*), neues `WorkflowInstance.FaultCode` (Spalte kommt mit der Migration aus §31). **Damit kommt die Fehlerart aus einem Subworkflow heraus** — bisher erfuhr der Aufrufer nur eine Meldung und hätte sie parsen müssen. Eine abgestürzte Aktivität lässt den Code leer; er wird bei jedem Fehlerlauf gesetzt (auch auf leer), damit nicht der Code von vorhin stehen bleibt |
| 40 | **Kommentare am Vorgang** (§33) | **Pflicht-Migration:** `WorkflowComments` (beide Provider) — neue Tabelle, FK auf `WorkflowInstances` kaskadierend, Index `(InstanceId, CreatedUtc)`. `IWorkflowTaskHandler` hat zwei neue Member (`ListCommentsAsync`, `AddCommentAsync`) — **eigene Implementierungen brechen**. UI: aufklappbarer Faden unter der Aufgaben-Maske, Texte in allen vier Sprachen. Es genügt `Workflow.Tasks`. **Merke: der Faden hängt am VORGANG, nicht an der Aufgabe** (die verschwindet mit ihrem Abschluss, der Faden soll bleiben), und die Engine kennt ihn nicht — ein Kommentar ist kein Prozess-Zustand. **Anhänge sind bewusst nicht dabei** (eigener Schritt, braucht den Datei-Handler) |
| 41 | **Post-Hook für Aufgaben-Masken** (§34, MLM-Antrag) | Kein Schema-Change, opt-in, **nicht breaking**: `IUserTaskView.PostResolveActivityAsync(UserTaskCompletionResult)` ist eine **Default-Interface-Methode** — bestehende Masken merken nichts. Gerufen nach dem Abschluss am einen Abschlussweg und **vor** dem Umhängen im geführten Ablauf. **Merke: das Ergebnis auswerten** — bei `AlreadyCompleted` hat jemand anderes abgeschlossen, dann darf die Maske nicht auch noch schreiben. Ein Fehlschlag hält nichts auf, wird dem Benutzer aber angezeigt und bleibt stehen, bis er ihn wegklickt |
| 42 | **Muster-Designer + strengere Muster-Prüfung** (§35) | Kein Schema-Change. Neu `ITVComponents.Scheduling.SchedulePattern` (zerlegen/zusammensetzen) und ein Kalender-Knopf am Zeitplan-Feld mit Termin-Vorschau. **Achtung, Verhaltensänderung:** der Muster-Regex ist nicht verankert, deshalb wurde ein Muster mit vertauschten Teilen bisher still verkürzt gelesen (und der Plan lief zu einer anderen Zeit als angezeigt). Zerlegung und `ScheduleEvaluator.TryValidate` verankern jetzt selbst — ein solches Muster **meldet der Validator künftig als Fehler**, was eine bestehende Definition beim nächsten Speichern als fehlerhaft markieren kann |
| 43 | **Anhänge am Vorgang** (§36) | **Pflicht-Migration:** `WorkflowAttachments` (beide Provider) — zwei Tabellen (Beschreibung mit FK+Index, Blobs ohne FK). `IWorkflowTaskHandler` bekommt **vier** weitere Member (`ListAttachmentsAsync`, `AddAttachmentAsync`, `OpenAttachmentAsync`, `DeleteAttachmentAsync`) — **eigene Implementierungen brechen**. Grösse über `WorkflowViewsOptions.MaxAttachmentBytes` (10 MB; **0 schaltet Anhänge ab**). **Merke: NICHT über den `IFileHandler`** — dessen Vertrag gibt keine Datei-Kennung zurück, mit der sich ein Anhang später lesen liesse; stattdessen `IWorkflowAttachmentStore` mit eingebauter Datenbank-Ablage, austauschbar wie beim Hilfesystem. Löschen nur den eigenen Anhang |
| 44 | **Zentrale Abläufe per Aktivierung** (§37) | **Pflicht-Migration:** neue Tabelle `WorkflowStartTriggerActivations` + 7 Spalten an `WorkflowStartTriggers`, **Datenumzug des Lauf-Zustands** (`NextDueUtc`/`LastRunUtc`/`LastInstanceId`/Lease ziehen von der Auslöser- auf die Aktivierungs-Zeile), erst danach die alten Spalten fallen lassen. **Regelweg ist die mitgelieferte Migration `TriggerActivations` (beide Provider) — sie bewegt Daten, nicht nur Schema; Handarbeit-SQL gleichwertig in §37.5.** Nicht neu scaffolden: beide Migrationen sind nachbearbeitet (das Gerüst deutete `LeaseOwner`/`LastInstanceId` als Umbenennung nach `RequiredPermission`/`RequiredFeature` und liess den Datenumzug weg). `IWorkflowStore` bekommt 6 neue Member und ändert 2 Signaturen (`FindMessageTriggers`, `ClaimDueScheduleTriggers`) — **eigene Store-Implementierungen brechen**. **Verhaltensänderung (§37.4): Nachrichten tragen jetzt einen Ursprungs-Mandanten**, und nur der lässt etwas anlaufen; ohne Ursprung feuert nur, was `AllowTenantlessStart` erlaubt. Wer aus Host-Code ohne Mandanten-Kontext sendet, startet danach nichts mehr (wird protokolliert). Das schliesst eine Flanke, die es schon vorher gab: eine mandantenlose Nachricht eröffnete bei hundert Mandanten hundert Vorgänge. **Merke: die Aktivierung hängt an der fachlichen Identität, NICHT am `TriggerKey`** — der wird bei jedem Speichern der Definition neu vergeben. Feature/Permission an der Definition (nur Sysadmin) gaten die Verwendung; das **Feature wird bei jedem Feuern** nachgeprüft (`IWorkflowTenantFeatureGate`, ohne Verdrahtung erlaubt es alles), die Permission nur beim Anhaken und beim Start von Hand. Fehlt das Feature: überspringen + protokollieren, Fälligkeit trotzdem fortschreiben, **nicht** abhaken. Ein-Mandanten-Betrieb unberührt |
| 45 | **Passkeys sind opt-in** (§38) | **Pflicht, wenn ihr Passkeys benutzt** — sonst verschwindet der Abschnitt aus der Kontoverwaltung. Zwei Dinge müssen zusammenkommen: euer eigener Passkey-Block im `ApplicationDbContext` (der **muss auch etwas über `Data` sagen**, sonst kommt `IdentityPasskeyData requires a primary key` zurück) **und** neu `IdentityUiOptions.UsePasskeys = true` (**Standard `false`**). Hintergrund: .NET 10 schliesst den Passkey-Typ ausdrücklich aus, und `TableNamesFromProperties` hat diesen Ausschluss bisher überstimmt — dadurch scheiterte **jeder** Identity-Kontext der Bibliothek beim Bauen des Modells, auf SQL Server genauso, in `dotnet ef` **und** zur Laufzeit. Kein Schema-Change. **Merke: `UserManager.SupportsUserPasskey` taugt nicht als Schalter** — der EF-Speicher meldet immer `true`, auch ohne abgebildete Entität. Prüfen mit `dotnet ef dbcontext info --context ApplicationDbContext` |
| 46 | **PostgreSQL für den Mandanten-Baum** (§39, optional) | **Wer bei SQL Server bleibt, muss nichts tun.** Die Ausprägung `CoreIdentityTree` gibt es jetzt auch für PostgreSQL (Initialmigration + 5 Views + 10 Funktionen). Beim Wechsel: WebPart auf `Identity = CoreIdentity`, `Strategy = Tree`, dann Initialmigration und eine Migration mit `PostgreSqlColumnsSyntaxHelper.ConfigureViews(migrationBuilder)` (wiederholbar). **Euer eigener Kontext ist damit nicht erledigt** — dessen PostgreSQL-Migrationen kommen aus eurem Repo. Zwei Verhaltensunterschiede: der Zyklen-Abbruch meldet `SQLSTATE 54001` mit Klartext statt Fehler 530 (bewusst eine Ausnahme statt der still abbrechenden `CYCLE`-Klausel), und `GetChildTenantsWithPermsProc` ist dort eine **Funktion** — eigenes SQL ruft `select * from "…"(…)` statt `exec`. Geprüft: dieselbe Hierarchie beidseitig, 95 Zeilen Zeile-für-Zeile ohne Unterschied. **Inzwischen auch das Laufzeitverhalten unter Last** — siehe §40, die dort gefundene Lücke ist geschlossen |
| 47 | **Mandanten-Baum: Anker-Fix** (§40) | **Pflicht-Migration für BEIDE Provider:** eine Migration, die `ConfigureViews(migrationBuilder)` des jeweiligen Providers erneut ausführt (wiederholbar). Kein Schema-Change, keine Vertragsänderung — ohne sie bleiben schlicht die alten, langsamen Objekte stehen. Ein Filter auf ein Baum-Blatt kam bisher **nach** der Rekursion zum Zug; wo er aus einem **Join** stammt (Blickpunkt aus einer Tabellenvariablen in den beiden Rollenbaum-Prozeduren), baute **jede** der beiden Datenbanken den ganzen Baum. Bei 10 000 Mandanten: Rollen-Baum nach unten 5 007 → **166 ms** (SQL Server) bzw. 4 703 → **68 ms** (PostgreSQL), Kind-Mandanten mit Berechtigung 4 839 → **151 ms** bzw. 5 087 → **71 ms**; der Mandantenfilter auf PostgreSQL 280 → **1 ms**. Ergebnisse unverändert: alte gegen neue Fassung auf beiden Datenbanken und beiden Fixtures **null Unterschiede**, Gleichheitstest und Zyklen-Wächter unverändert. Einziger Preis: ein Durchlauf des ganzen Baums **ohne** Filter kostet auf PostgreSQL mehr (286 → 800 ms) — im Toolkit-Code kommt er nicht vor |
| 48 | **Token-Zeilen mandantengefiltert** (§41) | **Pflicht-Migration `TokenTenantBackfill`** (beide Provider), **vor** dem ersten Start mit der neuen Fassung. Kein Schema-Change — sie trägt den denormalisierten Mandanten an Token-Zeilen nach, die ihn noch nicht haben. Betroffen sind Vorgänge, die seit vor der Migration `UserTasks` **parken**: die wurden seither nie gespeichert und tragen `NULL`. Ohne den Nachtrag verschluckt der neue Filter deren Tokens — und **die Fehlerart ist hier eine andere als sonst: nicht „sieht zu viel", sondern „sieht nichts", also ein Vorgang, der ohne Meldung stehen bleibt.** Für eigenen Code: `db.Tokens` liefert ab jetzt nur die Zeilen des aktiven Mandanten (bewusst; wer darüber hinaus lesen will, setzt `IgnoreQueryFilters()`). Der Runner muss filterfrei bleiben — sein Suchlauf geht jedem `WorkflowExecutionScope` voraus |
| 49 | **Aufbewahrung: die Ablage** (§45) | **Pflicht-Migration `RetentionOverrides`** (beide Provider) — eine neue Tabelle `WorkflowRetentionOverrides`, kein Datenumzug, keine Änderung an bestehenden Tabellen. `IWorkflowStore` bekommt **drei** neue Member (`GetRetentionOverrides`, `GetRetentionOverridesForDefinition`, `SaveRetentionOverride`) — **eigene Store-Implementierungen brechen**. **Es wird noch nichts aufgeräumt:** hier kommen nur die Regel und die Ablage an; Aufbewahrungslauf, Archiv und Oberfläche folgen. **Sagt niemand etwas, wird nicht aufgeräumt** — wer nichts einstellt, verliert nichts. Die sieben neuen Felder an der Definition (`RetentionDays`, `AttachmentRetentionDays`, `AllowTenantRetentionOverride`, vier Grenzen) kosten **keine** Migration, sie liegen im `DefinitionJson`. **Merke: der Widerspruch hängt an Besitzer + `DefinitionId` + widersprechendem Mandanten, NICHT am `DefinitionKey`** (der wird je Version neu vergeben). **Merke: ohne `AllowTenantRetentionOverride` wirkt ein Widerspruch nicht — er wird aber trotzdem gespeichert** und wirkt, sobald die Definition ihn erlaubt. Eine Rücknahme (beide Fristen null) **löscht die Zeile nicht**; einen Lösch-Weg gibt es bewusst nicht. Für PostgreSQL trägt der eindeutige Index `NULLS NOT DISTINCT` — alle drei Spalten sind nullable |
| 50 | **Aufbewahrungslauf + Archiv** (§46) | **Pflicht-Migration `InstanceEndedAndArchive`** (beide Provider): neue Spalte `WorkflowInstances.EndedUtc` + Index, **Nachtrag für den Altbestand** (`EndedUtc = UpdatedUtc` für alles schon Beendete) und die Tabelle `WorkflowArchivedInstances`. **Ohne den Nachtrag trägt jeder bestehende Vorgang `NULL` und fällt für immer aus der Aufbewahrung heraus.** `IWorkflowStore` bekommt **vier** neue Member (`ListEndedInstanceGroups`, `FindEndedInstances`, `ArchiveInstanceTree`, `GetArchivedInstance`) — **eigene Store-Implementierungen brechen**. **Von selbst passiert nichts:** ohne eingestellte Frist wird nichts archiviert, und den Lauf (`WorkflowRetentionRunner.Run`) muss jemand anstossen. **Merke: eine eigene Spalte fürs Ende, nicht `UpdatedUtc`** — ein gescheiterter Vorgang ist anhaltbar, und jedes Anhalten setzte die Uhr sonst still zurück; ein Wiederaufsatz nimmt das Ende dagegen ausdrücklich zurück. **Merke: der Prozessbaum geht als Ganzes, mit der Frist der Wurzel** — läuft irgendwo noch ein Subworkflow, passiert gar nichts (protokolliert, als `TreesRefused` gezählt). Das Archiv ist **flach** und hat seine eigene Ansicht (kein Union in der Live-Liste), ohne FK auf die Definition und mit ihrem Namen als Text. **Die Anhang-Bytes bleiben liegen** (eigene Frist); nicht zugestellte Outbox-Einträge und liegengebliebene Sperren gehen mit — mit Protokolleintrag, nicht stillschweigend |
| 51 | **Eigene Frist für die Anhang-Inhalte** (§46.6) | **Pflicht-Migration `AttachmentRetention`** (beide Provider): `WorkflowAttachments.BytesPurgedUtc` (+ Index) und `WorkflowArchivedInstances.AttachmentCount`. **Kein Breaking Change für eigene Store-Implementierungen** — die drei Ablage-Methoden liegen bewusst nur auf `EfWorkflowStore`, nicht im `IWorkflowStore`-Vertrag: Anhänge gibt es allein in der Datenbank-Fassung. Der Lauf ist `WorkflowAttachmentRetentionRunner.RunAsync` (async, eigene Klasse — die Inhalte liegen hinter der austauschbaren `IWorkflowAttachmentStore`). **Merke: er greift auch bei noch AKTIVEN, beendeten Vorgängen** — sonst bisse eine kurze Anhang-Frist neben einer langen Aufbewahrungsfrist nie, und das ist der ganze Sinn zweier Fristen. **Die Beschreibung bleibt in jedem Fall** (Name, Grösse, wer, wann, samt `FileIdentifier`), weg sind nur die Bytes. **Merke: gelöscht wird zuerst, markiert danach** — andersherum bliebe bei einem Abbruch eine Datei liegen, die niemand mehr sucht. Scheitert das Löschen, bleibt der Vorgang unmarkiert, wird als `ProcessesFailed` gezählt und beim nächsten Lauf erneut versucht |
| 52 | **Aufbewahrung einschalten** (§46.7) | Kein Schema-Change, **opt-in, per Vorgabe AUS**. Der `WorkflowWorkerService` hat einen vierten, sehr langsamen Zyklus für beide Läufe; er startet nur mit `WorkflowWorkerOptions.RetentionInterval > TimeSpan.Zero` (dazu optional `RetentionDefaults` als letzte Stufe der Kette und `MaxRetentionBatch`, Vorgabe 200). **Warum aus:** das ist der einzige Lauf im Worker, der Daten **löscht** — einen solchen mitlaufen zu lassen, weil ein Paket aktualisiert wurde, wäre die falsche Richtung. Ist er aus, sagt der Worker das **einmal im Log**, damit niemand vergeblich sucht, warum seine Fristen nichts bewirken. **Merke: er fährt je UMGEBUNG, nicht je Deskriptor** (mandantengebundene Deskriptoren täten sonst alle dieselbe Arbeit) und **immer filterfrei** — mit Mandantenfilter sähe er `TenantId IS NULL` und liefe leer, ohne Meldung. Der erste Lauf kommt nach dem Intervall, nicht beim Start |
| 53 | **Fristen bedienen** (§47) | Kein Schema-Change. Definitions-Editor: Abschnitt **Retention** (die Grenzen erscheinen erst mit dem Schalter). Validator: negative Frist und `min > max` sind **Fehler**, Grenzen ohne Erlaubnis eine **Warnung** — der Grund ist, dass die Regel an all diesen Stellen nicht wirft, sondern schweigend das Richtige tut. Neue Seite **`/Workflow/Retention`** (`Workflow.Operate`, Feature `ITVWorkflow`, lokalisiert en/de/fr/it) — **der Menüeintrag kommt aus eurer Navigations-Tabelle, den legt ihr an**. Sie zeigt je Ablauf die geltende Frist **und ihre Herkunft**, den Rahmen, und ob ein Wunsch begrenzt wurde. `IWorkflowMonitorHandler` bekommt **zwei** neue Member (`ListRetentionSettingsAsync`, `SetRetentionObjectionAsync`) — **eigene Implementierungen des Interfaces brechen**. **Merke: `AddWorkflowWebWorker` registriert gesetzte `RetentionDefaults` jetzt auch als eigenen Singleton** — betreibt ihr die Oberfläche ohne Worker im selben Prozess, registriert sie dort selbst, sonst zeigt die Ansicht „niemand hat eine Frist gesetzt", während der Worker aufräumt |
| 54 | **Archiv-Ansicht** (§47.4) | Kein Schema-Change. Neue Seite **`/Workflow/Archive`** (`Workflow.Monitor`, Feature `ITVWorkflow`, lokalisiert en/de/fr/it) — **Menüeintrag legt ihr an**. `IWorkflowMonitorHandler` bekommt **zwei** weitere Member (`ListArchivedInstancesAsync`, `GetArchivedInstanceAsync`) — **eigene Implementierungen brechen** (zusammen mit §47 also vier neue Member). **Verhaltensänderung ohne Migration:** `WorkflowArchivedInstances` bekommt einen **Mandanten-Query-Filter** — wer eigenen Code direkt auf `db.WorkflowArchivedInstances` schreibt, sieht ab jetzt nur die Zeilen des aktiven Mandanten (die Aufräum-Läufe setzen durchgängig `IgnoreQueryFilters()`). **Merke: eigene Ansicht statt Filter in der Instanz-Liste** — sonst bräuchte jede Übersichts-Abfrage eine Union, und die Eingriffs-Knöpfe hätten dort nichts zu tun. Die Liste liest nur Spalten, die Nutzlast erst im Detail; der Dialog zeigt bewusst **keinen Graphen** (die Definition kann längst weg sein) |

---

## 64. Stripe Connect spricht v2 — **Pflicht-Migration (1 Tabelle, 4 Spalten) + ein neues Ereignisziel, wenn ihr Achse B nutzt**

Stripe legt für **neu eingerichtete** Plattformen keine `Accounts v1`-Konten mehr an. Eine Plattform, die vor
der Umstellung entstanden ist, merkt davon nichts; die erste Installation, die ihr Stripe-Konto neu aufsetzt,
bekommt beim ersten *Einrichten* eines Auszahlungskontos eine Absage mit Verweis auf `POST /v2/core/accounts`.
Das Toolkit legt Connect-Konten deshalb jetzt über die v2-API an. **Ein Rückfallpfad auf v1 existiert nicht** —
er würde genau den Installationen helfen, die ihn nicht brauchen.

### 64.1 Was sich am Datenmodell ändert

`TenantPaymentAccount`:

| alt | neu | warum |
|---|---|---|
| `AccountType` (`express`/`standard`) | `DashboardType` (`express`/`full`/`none`) | v2 kennt keinen Kontotyp mehr; ein Konto ist, was seine Konfigurationen sagen, und das Dashboard folgt daraus |
| — | `CardPaymentsStatus` | roher Status der Zahlungs-Fähigkeit: `active`/`pending`/`restricted`/`unsupported` |
| — | `PayoutsStatus` | dasselbe für Auszahlungen |
| — | `RequirementsDeadline` | wann die erste offene Anforderung überfällig wird |

`ChargesEnabled` und `PayoutsEnabled` **bleiben** und bedeuten unverändert „darf kassieren" / „darf ausgezahlt
werden". Sie werden strikt aus `Status == "active"` gefüllt: `pending` und `restricted` sind beide *noch nicht*,
so verschieden sie sich für einen Menschen auch lesen. Genau dafür stehen die rohen Status daneben — die Maske
soll „wir prüfen" von „wir brauchen etwas von Ihnen" unterscheiden können, das Bool-Feld darf es nicht
versuchen.

`DetailsSubmitted` und `DisabledReason` bleiben ebenfalls, sind aber jetzt **abgeleitet**: v2 hat für beides
keine Entsprechung. „Angaben vollständig" heisst, dass keine Anforderung mehr auf den *Mandanten* wartet; der
Grund kommt aus den `StatusDetails` derjenigen Fähigkeit, die gerade blockiert.

SQL Server:

```sql
EXEC sp_rename 'TenantPaymentAccounts.AccountType', 'DashboardType', 'COLUMN';
ALTER TABLE [TenantPaymentAccounts] ADD [CardPaymentsStatus] nvarchar(32) NULL;
ALTER TABLE [TenantPaymentAccounts] ADD [PayoutsStatus] nvarchar(32) NULL;
ALTER TABLE [TenantPaymentAccounts] ADD [RequirementsDeadline] datetime2 NULL;

CREATE TABLE [TenantPaymentProfiles] (
    [TenantPaymentProfileId] int IDENTITY(1,1) NOT NULL PRIMARY KEY,
    [TenantId] int NOT NULL,
    [Country] nvarchar(2) NULL,
    [EntityType] nvarchar(32) NULL,
    [ContactEmail] nvarchar(320) NULL,
    [DisplayName] nvarchar(256) NULL,
    [BusinessUrl] nvarchar(512) NULL,
    [Created] datetime2 NOT NULL,
    [Updated] datetime2 NOT NULL
);
CREATE UNIQUE INDEX [IX_UniqueTenantPaymentProfile] ON [TenantPaymentProfiles] ([TenantId]);
```

PostgreSQL:

```sql
ALTER TABLE "TenantPaymentAccounts" RENAME COLUMN "AccountType" TO "DashboardType";
ALTER TABLE "TenantPaymentAccounts" ADD COLUMN "CardPaymentsStatus" character varying(32) NULL;
ALTER TABLE "TenantPaymentAccounts" ADD COLUMN "PayoutsStatus" character varying(32) NULL;
ALTER TABLE "TenantPaymentAccounts" ADD COLUMN "RequirementsDeadline" timestamp with time zone NULL;

CREATE TABLE "TenantPaymentProfiles" (
    "TenantPaymentProfileId" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    "TenantId" integer NOT NULL,
    "Country" character varying(2) NULL,
    "EntityType" character varying(32) NULL,
    "ContactEmail" character varying(320) NULL,
    "DisplayName" character varying(256) NULL,
    "BusinessUrl" character varying(512) NULL,
    "Created" timestamp with time zone NOT NULL,
    "Updated" timestamp with time zone NOT NULL
);
CREATE UNIQUE INDEX "IX_UniqueTenantPaymentProfile" ON "TenantPaymentProfiles" ("TenantId");
```

> **Bestehende `acct_`-Konten laufen damit nicht weiter.** Das ist bewusst so entschieden, weil es zum
> Zeitpunkt der Umstellung noch keine produktiven Connect-Konten gab. Wer welche hat, darf diesen Schritt
> **nicht** ungeprüft machen: die Spiegelung liest v2-Felder, die ein v1-Konto nicht liefert.

### 64.2 Was der Host im Code nachziehen muss

`IPaymentsContext` hat ein neues Mitglied — **breaking**:

```csharp
public DbSet<TenantPaymentProfile> TenantPaymentProfiles { get; set; }
```

`TenantPaymentAccountService` und `StripeConnectWebhookHandler` nehmen im Konstruktor neu den **konkreten**
`Stripe.StripeClient` statt `IStripeClient`. Grund: die v2-Services haben keinen öffentlichen Konstruktor und
sind nur über `StripeClient.V2` erreichbar, und diese Eigenschaft trägt die Schnittstelle nicht. Wer die beiden
über `AddStripePayments<…>()` bezieht, merkt nichts — die Registrierung legt jetzt den konkreten Client ab und
lässt `IStripeClient` auf dieselbe Instanz zeigen. Nur wer sie von Hand konstruiert, muss nachziehen.

### 64.3 Neue Einstellungen in `StripePayments`

```json
{ "DashboardType": "express", "FeesCollector": "stripe", "LossesCollector": "stripe",
  "ConnectV2WebhookSecret": "whsec_…" }
```

`AccountType` heisst neu `DashboardType`. `FeesCollector` und `LossesCollector` sind **neu und eine
Geldentscheidung**: wer die Gebühren des Anbieters bezahlt und wer eine Rückbuchung trägt. In v1 ergab sich das
stillschweigend aus dem Kontotyp; v2 verlangt die Angabe. Die Vorgaben (`stripe`) entsprechen dem, was ein
Express-Konto bisher tat. Mit `application` landet beides auf der **Plattform**.

> **Wer die Preise macht, haftet auch:** `FeesCollector = "stripe"` verlangt `LossesCollector = "stripe"`. Die
> umgekehrte Kombination (Anbieter-Gebühren, Plattform-Haftung) lehnt das Toolkit ab, bevor der Aufruf rausgeht.
> `DashboardType = "express"` mit `LossesCollector = "stripe"` geht ab `5.0.0-PRE302` (§152, `Stripe.net 53.2.1`,
> `2026-11-18.endive`); bis dahin war es gesperrt, siehe 64.7.

`ConnectV2WebhookSecret` ist das Geheimnis des v2-Ereignisziels — siehe 64.6. Ohne das Ziel merkt der
lokale Spiegel nicht mehr, wenn Stripe einem Laden die Zahlungsfähigkeit entzieht.

> **`RequirePayoutsEnabled` vor dem Einschalten prüfen.** Die Auszahlungs-Fähigkeit lässt sich bei der
> Kontoanlage gar nicht anfordern — nur `stripe_transfers` —, ob sie je `active` meldet, entscheidet der
> Anbieter. Auf einer Installation, wo sie stumm bleibt, sperrt diese Option jeden Laden vom Verkauf aus.

### 64.4 Der Reiter „Auszahlungen" im Firmenprofil

Was Stripe je Mandant braucht — Land, Rechtsform, Kontaktadresse, Anzeigename, Web-Adresse —
wird **nicht** beim Onboarding erfragt, sondern im Firmenprofil nachgetragen. Anmelden und Kartenzahlung
anbieten sind zwei verschiedene Tage; die meisten Mandanten schalten Zahlungen nie ein.

Technisch ist das ein gewöhnliches Zusatzangaben-Modul (§23), `TenantPayoutProfileModule<TContext>` aus
`EntityFramework.Billing.TenantSecurity`. Sein `AppliesTo` antwortet nur bei `Mode == Edit` mit Ja — deshalb
erscheint es im Firmenprofil und nicht in der Anlage.

**Anmelden:** eine globale `WebPlugins`-Zeile (kein Mandant, siehe §23.2), Konstruktor mit dem Scope-eigenen
Kontext als benannter Abhängigkeit, und **eine Zeile in den generischen Parametern**:

| `GenericTypeName` | `TypeExpression` |
|---|---|
| `TContext` | der konkrete Host-Kontext |

`TContext` **braucht diese Zeile**: abgeleitet wird nur über Interfaces mit Typparametern, und `IPaymentsContext`
ist geschlossen — dieselbe Lage wie bei `TEmployee`/`TBillingProfile` in §26 des Workflow-Leitfadens. Danach der
Name des Plugins in die GlobalSettings:

```json
{ "Handlers": [ "…bisherige…", "PayoutProfileModule" ] }
```

Und die Berechtigung `Payments.Profile.Write` an die Rolle, die Auszahlungsdaten pflegen darf. Ohne sie ist der
Reiter unsichtbar — und wird beim Speichern ein zweites Mal geprüft (§23.3).

> **Der Branchenschlüssel (MCC) wird bewusst NICHT erfasst.** Stripe ermittelt ihn selbst — aus der Branche,
> die der Ladeninhaber in Stripes eigenem Onboarding-Formular angibt, in seiner Sprache und mit dessen
> Auswahlliste. Das trifft es zuverlässiger als ein vierstelliger Code, den niemand für sein eigenes
> Unternehmen auswendig kennt. Dazu kommt: ein von der Plattform gesetzter MCC wird ohnehin gegengeprüft, und
> hat Stripe ihn einmal korrigiert, **lässt er sich von der Plattform nicht mehr ändern** — ein Versuch ist ein
> Fehler. Einen Lookup gibt es anbieterseitig nicht; die Liste steht nur in der Dokumentation.

### 64.5 Fehlt etwas, sagt es das jetzt selbst

Fehlen Land, Kontakt-E-Mail oder Rechtsform, lehnt der Dienst **vor** dem Aufruf an Stripe ab, mit dem neuen
Code `Payments_Error_ProfileIncomplete` und einem Satz, der die fehlende Angabe nennt und wo sie erfasst wird.
Vorher reichte Stripes Originaltext bis zum Ladeninhaber durch — der dort las, er solle etwas im Dashboard
aktivieren, das er nicht hat.

**Nachträgliche Änderungen am Reiter erreichen ein bestehendes Konto nicht.** Die Angaben fliessen genau einmal,
bei der Anlage; das Land liegt beim Anbieter danach für immer fest. Wird der Reiter geändert, während ein Konto
besteht, steht eine Warnung im Protokoll.

### 64.6 Das v2-Ereignisziel — **ohne das bleibt der Spiegel stehen**

Ein v2-Konto meldet sich **nicht** mehr über `account.updated`. Stripes eigene Dokumentation nennt für
Accounts v2 ausdrücklich `v2.core.account[configuration.merchant].updated` und `account.updated` nur noch
für Accounts v1. Wer nur den bisherigen Connect-Endpunkt hat, erfährt also nie, dass ein Laden eingeschränkt
wurde — der lokale Spiegel stünde auf „darf kassieren", bis jemand die Seite öffnet und auffrischt.

Nötig sind deshalb **zwei** Abonnements. Der bestehende Connect-Endpunkt bleibt, wie er ist (Verkäufe und
Rückerstattungen sind weiterhin v1-Ereignisse). Dazu kommt im Stripe-Dashboard ein **Event destination** für
die v2-Ereignisse:

- Ziel-URL: **derselbe** Endpunkt wie bisher (`/billing/connect/webhook`) — der Handler erkennt die Gestalt
  an der Nutzlast selbst und wählt den passenden Parser.
- Ereignisarten, mindestens:

```
v2.core.account.updated
v2.core.account.closed
v2.core.account[configuration.merchant].updated
v2.core.account[configuration.merchant].capability_status_updated
v2.core.account[configuration.recipient].updated
v2.core.account[configuration.recipient].capability_status_updated
v2.core.account[requirements].updated
v2.core.account[identity].updated
```

- Sein Signaturgeheimnis nach `StripePayments:ConnectV2WebhookSecret`. **Das ist nicht dasselbe Geheimnis
  wie beim v1-Endpunkt.** Bleibt die Einstellung leer, wird `ConnectWebhookSecret` versucht — das geht nur
  gut, wenn beide Abonnements zufällig dasselbe Geheimnis haben. Schlägt die Prüfung fehl, steht der Grund
  im Protokoll unter `StripeConnect`.

Die übrigen v2-Arten (Personen, künftige Anforderungen, Ereignisziel-Pings) darf das Ziel ruhig mitschicken:
was dieses Toolkit nicht auswertet, wird protokolliert und verworfen, nicht als Fehler behandelt.

### 64.7 Express **und** Haftung beim Anbieter: ging bis §152 nicht — und warum es kein Schalter war

> **Überholt durch §152.** Ab `5.0.0-PRE302` (`Stripe.net 53.2.1`, `2026-11-18.endive`) bedient Stripe Express mit Haftung beim
> Anbieter allgemein, und das Toolkit lässt es zu. Der Rest dieses Abschnitts beschreibt den Stand davor; er
> bleibt stehen, weil er erklärt, warum Installationen aus dieser Zeit `full`-Konten haben.

Zwei Einstellungen aus 64.3 vertragen sich zurzeit nicht miteinander:

```json
{ "DashboardType": "express", "LossesCollector": "stripe" }
```

Jede für sich ist allgemein verfügbar. **Zusammen** sind sie bei Stripe in der öffentlichen Vorschau und
verlangen die Vorschau-API-Version `2026-08-26.preview`. Genau diese Kombination bildet aber nach, was ein
Express-Konto unter `Accounts v1` ohne Zutun tat — sie ist also der naheliegende Wunsch beim Umstieg.

**Die Version lässt sich nicht anfordern.** `Stripe.net` pinnt sie fest: `StripeConfiguration.ApiVersion` hat
keinen Setter, `RequestOptions.StripeVersion` ist `internal`, und weder `StripeClient` noch
`StripeClientOptions` bieten etwas an. Der Unterschied steckt im **Paket**:

| Paket | gepinnte API-Version |
|---|---|
| `Stripe.net 52.4.x` (stabil) | `2026-08-26.dahlia` |
| `Stripe.net 52.5.0-beta.1` | `2026-08-26.preview` |
| `Stripe.net 53.1.0` (stabil, seit 2026-11-04 im Toolkit) | `2026-10-28.endive` |
| `Stripe.net 53.2.1` (stabil, ab `5.0.0-PRE302`, §152) | `2026-11-18.endive` |

Dasselbe Datum, zwei Kanäle. Auch die Endive-Linie (`2026-09-30`, `2026-10-28`) führt die Kombination
nur im Vorschau-Kanal; die Sperre bleibt also nötig.

**Umstieg auf `Stripe.net 53.1.0` (2026-11-04)** — nur innerhalb von `Billing.Stripe`, kein Schema-Change,
kein Code für Hosts ohne eigenen Stripe-Code. **Die Webhook-Endpunkte müssen aber umgestellt werden, siehe 64.9:**
- v2-Adressen haben je Operation einen eigenen Typ (`V2.Core.AccountCreateIdentityBusinessDetailsAddressOptions`,
  `…IndividualAddressOptions`) statt des gemeinsamen `AddressJapanOptions`.
- Der Onboarding-Link nennt keine `Configurations` mehr; er gilt für die Konfigurationen, die das Konto trägt.
- `PaymentIntentCreateOptions.PaymentMethodTypes` heisst jetzt `AllowedPaymentMethodTypes` (Terminal-Zahlung).
- Wer im Host selbst gegen Stripe.net programmiert, beachtet das vollständige Breaking-Change-Verzeichnis von
  53.0.0 im [Changelog](https://github.com/stripe/stripe-dotnet/blob/master/CHANGELOG.md); `Stripe.net` setzt jetzt
  .NET 8 oder neuer voraus. Das Toolkit auf die Beta zu ziehen würde die Vorschau **allen** Installationen
aufzwingen — eine Vorschau-API auf dem Geldpfad jeder Installation, damit eine sie nutzen kann. Deshalb gibt
es hier bewusst keinen Schalter: es gäbe nichts zu schalten.

**Was das Toolkit stattdessen tut:** Es lehnt die Kombination ab, *bevor* der Aufruf rausgeht, mit dem Code
`Payments_Error_UnsupportedAccountConfiguration` und einer Meldung, die beide Auswege nennt. Stripes eigene
Antwort darauf lautet nämlich nur *„This account configuration is not supported"* — sie sagt weder, welche der
beiden Einstellungen gemeint ist, noch dass es eine dritte Möglichkeit gibt, und sie landet ungefiltert beim
Ladeninhaber.

**Die zwei Auswege, und was sie kosten:**

| | `LossesCollector = "application"` | `DashboardType = "full"` |
|---|---|---|
| Dashboard | Express bleibt (schlank, Branding der Plattform) | vollwertiges Stripe-Konto, der Laden meldet sich dort selbst an |
| Login-Link | funktioniert | **entfällt** — `CreateDashboardLinkAsync` liefert bei `full` bewusst `null` |
| Haftung für negative Salden | **die Plattform** | der Anbieter |
| Rechnen | eine ungedeckte Rückbuchung von 200.– frisst bei 0.1 % Kommission die Marge aus 200'000.– Umsatz | — |

**Der Dashboard-Typ ist je Konto unveränderlich.** Wer heute mit `full` startet, kann später nicht einzelne
Konten auf Express umstellen — das wäre eine Neuanlage. Umgekehrt genauso. Die Entscheidung fällt also
einmal, vor dem ersten produktiven Konto.

**Es ist ein Warten, kein Bauen.** Wird die Kombination allgemein verfügbar, trägt das nächste stabile
`Stripe.net` sie, und am Toolkit ändert sich **keine Zeile** — die Ablehnung oben greift dann schlicht nicht
mehr. Bis dahin ist `full` der Weg, der die Haftung dort lässt, wo sie unter v1 war.

### 64.8 Stripe mit dem versorgen, was wir schon wissen — **optional, eine Registrierung**

Im `full`-Modus macht der Ladeninhaber das Onboarding in Stripes eigenem Formular. Alles, was das Toolkit
dabei mitgibt, ist dort schon ausgefüllt — und jedes Feld, das er nicht in einem fremdsprachigen Formular
mit anderen Feldnamen noch einmal eintippen muss, ist eines weniger, an dem er abspringt.

**Registrieren** (nach `AddStripePayments<…>()`):

```csharp
services.AddBillingProfileIdentity<AppContext>();            // flaches Mandantenmodell
services.AddHierarchyBillingProfileIdentity<AppContext>();   // hierarchisches
```

Zwei Methoden statt einer Erkennung zur Laufzeit: welche Ausprägung ihr fahrt, wisst ihr selbst, und ein
falsch geratener Kontext fiele sonst erst beim ersten Kontoanlegen auf. Der Kontext braucht eine
registrierte `IDbContextFactory<…>`.

**Ohne die Registrierung ändert sich nichts** — das Konto entsteht aus dem, was der Auszahlungs-Reiter
trägt, und Stripe fragt den Rest wie bisher. Es ist eine Bequemlichkeit, keine Voraussetzung; fällt die
Abfrage aus, steht eine Warnung im Protokoll und die Anlage läuft weiter.

**Was mitgeht** — alles aus dem Firmenprofil, nichts davon neu zu erfassen:

| Stripe | Quelle |
|---|---|
| `Identity.BusinessDetails.RegisteredName` | `BillingProfile.CompanyName` |
| `Identity.BusinessDetails.Phone` | `BillingProfile.PhoneNumber` |
| `Identity.BusinessDetails.Address` | Rechnungs- oder Standardadresse, je nach `UseInvoiceAddr` |
| `Identity.Individual` (Vorname, Nachname, E-Mail, Telefon, Adresse) | der **Eigentümer** des Mandanten |
| `ContactEmail`, `DisplayName` | Auszahlungs-Reiter, sonst Firmenprofil |

Strasse und Hausnummer werden zu einer Zeile zusammengefasst, der Adresszusatz wird die zweite. **Das Land
kommt vom Konto**, nicht von der Adresse — das Adressmodell des Toolkits führt gar keines, und das
Kontoland ist ohnehin die rechtlich massgebliche Angabe.

**Der Eigentümer, in dieser Reihenfolge:** zuerst sein Mitarbeiter-Datensatz, falls es einen gibt — nur der
trägt bei einem Firmenprofil einen Personennamen. Sonst, und **nur bei einem Personal-Profil**, die
Namensfelder des Profils; bei einem Firmenprofil beschreiben die die Firma, und sie heranzuziehen hiesse,
Stripe eine GmbH als Vornamen zu melden. Steht am Ende kein Name fest, wird die Person **gar nicht**
gesendet: ein Datensatz ohne Namen erzeugt drüben sofort eine Rückfrage.

**Drei Dinge gehen bewusst NICHT mit** — sie sind nicht vergessen:

- **Rechtsform (`Structure`).** 26 Werte, von `sole_proprietorship` bis `registered_charity`. Aus
  „Firma oder Einzelperson" lässt sich keiner davon bestimmen — eine GmbH und ein Verein sind beide eine
  Firma. Geraten kostet eine Prüfrunde.
- **Steuernummer.** `IdNumbers` verlangt einen länderspezifischen Typ als Zeichenkette (`ch_uid`,
  `ch_vat`, `de_vat`, `de_stn`, …). Für die Schweiz allein stehen zwei zur Wahl, und unser Feld heisst
  schlicht `VatNumber` — welcher Typ gemeint ist, hängt davon ab, was der Mandant eingetippt hat. Das
  bräuchte ein zweites Feld im Reiter, und damit wäre aus der Erleichterung wieder eine Frage geworden.
- **Zustimmung zu Stripes Bedingungen** (`Identity.Attestations`). Technisch möglich und es spart einen
  ganzen Schritt — aber es ist ein Rechtsakt im Namen des Mandanten. Das muss der Benutzer selbst tun.

> **Vorbelegen ist kein Bestätigen.** Was mitgeht, prüft Stripe wie jede andere Angabe. Falsch übernommene
> Daten sind darum teurer als gar keine: sie erzeugen eine Anforderung, statt eine zu ersparen. Leere
> Felder werden deshalb weggelassen und nicht als Leerstring gesendet, und eine Adresse ohne Strasse, PLZ
> und Ort gilt als keine.

> **Noch nie gegen ein echtes Stripe-Konto gelaufen.** Das galt schon für Achse B insgesamt und für den
> v2-Weg erst recht. Ein Vorbehalt bleibt bis zum ersten Live-Lauf: ob die Auszahlungs-Fähigkeit aktiv wird,
> obwohl sie sich bei der Anlage nicht anfordern lässt. Die zweite Annahme — dass `account.updated` weiter
> gesendet wird — hat sich als **falsch** herausgestellt; was daraus folgt, steht in 64.6.

---

### 64.9 Webhooks beim Wechsel der Stripe-Linie: neue Endpunkte, feste Reihenfolge

`Stripe.net` liest nur Ereignisse seiner eigenen Linie. `53.1.0` nimmt `*.endive` an und weist `*.dahlia` ab. Innerhalb
einer Linie spielt das Datum keine Rolle. Das gilt für den Plattform- und den Connect-Endpunkt. Die v2-Benachrichtigungen
der Konten sind nicht betroffen, sie tragen keine Version.

Eine Option zum Abschalten der Prüfung gibt es bewusst nicht: `Stripe.net` würde das Ereignis trotzdem lesen und könnte
es falsch lesen. Auf diesem Weg hiesse das ein falsch gebuchter Verkauf.

**Lokal mit der Stripe-CLI:** `stripe listen --latest` statt `stripe listen`. Ohne `--latest` kommen die Ereignisse in der
Standard-Version des Kontos. Die CLI signiert weiter mit ihrem eigenen Secret, es ändert sich also nichts daran.

**Mit eingerichteten Endpunkten:** Stripes Anleitung sieht für den Versionswechsel einen neuen Endpunkt vor, und der hat
ein eigenes `whsec_`. Je Endpunkt:

1. Neuen Endpunkt anlegen: gleiche Ereignisse, die Version aus der Tabelle in 64.7, gleiche URL mit `?version=endive`,
   und aktiviert lassen. Der laufende Host weist dessen Ereignisse mit 400 ab (falsches Secret), Stripe wiederholt sie.
2. Toolkit mit dem neuen Secret einspielen. Neue Ereignisse und die offenen Wiederholungen laufen jetzt durch.
3. Alten Endpunkt deaktivieren, sobald der neue sauber läuft. Bis dahin bleibt der Rückweg offen: alter Stand und altes
   Secret. Nach dem Deaktivieren wiederholt Stripe dessen abgewiesene Ereignisse nicht mehr.

- **Zeitfenster:** Zwischen Schritt 1 und 2 dürfen im Livebetrieb höchstens 3 Tage liegen, in einer Sandbox nur wenige
  Stunden. So lange wiederholt Stripe die Zustellung.
- **Doppelte Zustellung:** Was der alte Stand vor dem Einspielen verarbeitet hat, kommt über den neuen Endpunkt noch
  einmal. Das Toolkit bucht es nicht doppelt und löst die Freigabe nur einmal aus.

**Im Log:** Eine falsche Version steht als `Error` im Log, mit der gelieferten und der erwarteten Version und mit dem
Hinweis, dass das Secret stimmt. Die Antwort bleibt 400, damit Stripe wiederholt. Eine falsche Signatur bleibt eine
`Warning` und wird zuerst geprüft.

## 65. ClientApps werden eine tragfähige Funktion — **Pflicht-Migration (1 Tabelle neu, 1 umbenannt, 1 gelöscht), wenn ihr ClientApps nutzt**

Das ClientApp-Konzept war **hinten fertig und vorne gar nicht gebaut**. `DbSecurityRepository` löst
App-Zugänge seit je vollständig auf — Claim → UserMapper → `##APPUSER##<Label>#` → `ClientAppUsers.Label`
→ `ClientApp.AppPermissions` → Rechte. Nur schrieb **keine einzige Zeile im ganzen Toolkit** je eine
ClientApp, einen Zugang oder eine Rechtezuordnung; `ClientKey` und `ClientSecret` waren seit 2022 tote
Spalten, und der Template-Zweig hatte als Einziges eine vollständige Maske, ohne dass ein Template je
angewandt worden wäre.

Genau deshalb ist dieser Schnitt jetzt günstig: **es gibt keinen Altbestand ausser von Hand angelegtem.**

### 65.1 Was sich ändert und warum

| Was | Vorher | Jetzt | Warum |
|---|---|---|---|
| `ClientAppUsers` | Tabelle | **umbenannt** in `ClientAppAccesses` | Sobald `TenantUserId` optional ist, ist der Eintrag ein *Zugang*, kein Benutzer. Ein Kassenterminal ist keine Person. |
| `ClientAppAccesses.TenantUserId` | Pflicht | **optional** | Die Weiche: ohne Benutzer eine **Maschine** (Rechte direkt aus den Bündeln der App), mit Benutzer eine **Delegation** (Schnitt mit den Rechten des Benutzers). |
| `ClientApps` | mandantenlos | `TenantId` **Pflicht** | Eine mandantenlose App hätte in *jedem* Mandanten Rechte gehabt, ohne dass sie dort je ein Administrator vergeben hätte. Jetzt bestimmt die Plattform über das Template, was zur Auswahl steht — der Mandanten-Administrator, welchen Freiheitsgrad er zugesteht. |
| `ClientApps.ClientKey` | `nvarchar(max)`, kein Index | `nvarchar(128)`, **systemweit eindeutig** | War als Nachschlagefeld unbrauchbar — `nvarchar(max)` ist in SQL Server nicht einmal indizierbar. Systemweit und nicht je Mandant, weil es beim Anmelden noch **keinen** Mandantenkontext gibt: das Gerät legt seinen Schlüssel vor, und daraus muss der Mandant erst gefunden werden. |
| `AppPermissionSets` | global geteilt, Name systemweit eindeutig | gehören **einem Template**, Name **je Template** eindeutig | Rechtebündel sind anwendungsspezifisch: „Vollzugriff" heisst bei einem Kassen-Agenten etwas anderes als bei einem Archiv-Dienst. Nebenwirkung: die **Obergrenze** ist damit eine Fremdschlüssel-Invariante statt einer Rechenregel — eine App kann nur Bündel ihres eigenen Templates führen. |
| `ClientAppTemplatePermissions` | Verknüpfungstabelle | **entfällt** | Wird durch den Fremdschlüssel aus der Zeile darüber ersetzt. Wurde nie beschrieben. |
| `DevicePairings` | — | **neu** | Die Zwischenzustände der Geräte-Kopplung. |

`ClientApp.ClientSecret` **bleibt unverändert stehen** — reserviert für den vertraulichen
Anwendungs-Fluss (JWT), der separat nachgezogen wird. Das Geheimnis eines *Geräts* hängt dagegen am
einzelnen Zugang (`ClientAppAccesses.SecretHash`), **damit ein Widerruf ein Gerät trifft und nicht alle**.

### 65.2 Zwei Fehler im Bestand, die mitrepariert wurden

**Der Rechte-Deckel ignorierte den Label-Filter.** In `DbSecurityRepository.GetPermissions` wurde
`preFilteredPerms` über *alle* App-Zugänge des Mandanten gebildet statt über den gesuchten — die
Obergrenze war damit die Vereinigung der Bündel **aller** Apps mit einem Zugang in diesem Mandanten.
App A hob den Deckel für App B. Stand in beiden `GetPermissions`-Fassungen und im Tree-Pendant.

**Der Mandantenfilter der Zugänge lief über `TenantUser`.** Seit `TenantUserId` optional ist, wäre damit
jeder Maschinenzugang unsichtbar gewesen — der Umweg lieferte `null` und filterte ihn restlos weg. Der
Mandant kommt jetzt über `ClientApp.Tenant`, und `ClientApps` bekommt einen eigenen Filter; die Tabelle
war bisher für alle Mandanten sichtbar.

### 65.3 SQL Server

> **Reihenfolge einhalten.** Die Spaltenänderungen an `ClientAppAccesses` gehen nur, wenn die Indizes
> vorher weg sind.

```sql
-- A) Die Verknuepfungstabelle faellt weg (wurde nie beschrieben)
DROP TABLE [ClientAppTemplatePermissions];

-- B) Tabelle und Schluesselspalte UMBENENNEN, nicht neu anlegen.
--    EF generiert hier ein Drop+Create, weil der Snapshot Entitaeten nur als Zeichenketten kennt -
--    das wuerde den Bestand verlieren.
EXEC sp_rename 'ClientAppUsers', 'ClientAppAccesses';
EXEC sp_rename 'ClientAppAccesses.ClientAppUserId', 'ClientAppAccessId', 'COLUMN';
EXEC sp_rename 'PK_ClientAppUsers', 'PK_ClientAppAccesses';

-- C) Indizes weg, Spalten aendern, Indizes neu
DROP INDEX [UQ_ClientAppUser] ON [ClientAppAccesses];
DROP INDEX [UQ_TUserPerApp] ON [ClientAppAccesses];
DROP INDEX [IX_ClientAppUsers_ClientAppId] ON [ClientAppAccesses];

ALTER TABLE [ClientAppAccesses] ALTER COLUMN [TenantUserId] int NULL;
ALTER TABLE [ClientAppAccesses] ALTER COLUMN [Label] nvarchar(128) NOT NULL;

ALTER TABLE [ClientAppAccesses] ADD [SecretHash] nvarchar(512) NULL;
ALTER TABLE [ClientAppAccesses] ADD [DeviceLabel] nvarchar(200) NULL;
ALTER TABLE [ClientAppAccesses] ADD [CreatedUtc] datetime2 NOT NULL DEFAULT SYSUTCDATETIME();
ALTER TABLE [ClientAppAccesses] ADD [ExpiresUtc] datetime2 NULL;
ALTER TABLE [ClientAppAccesses] ADD [RevokedUtc] datetime2 NULL;
ALTER TABLE [ClientAppAccesses] ADD [LastUsedUtc] datetime2 NULL;

CREATE INDEX [IX_ClientAppAccesses_ClientAppId] ON [ClientAppAccesses] ([ClientAppId]);
CREATE UNIQUE INDEX [UQ_ClientAppAccess] ON [ClientAppAccesses] ([Label]);
-- Der Filter ist PFLICHT und genau der, den EF selbst erzeugt: ohne ihn behandelt SQL Server die
-- NULLs als gleich und liesse genau EINEN Maschinenzugang pro Datenbank zu.
CREATE UNIQUE INDEX [UQ_TUserPerApp] ON [ClientAppAccesses] ([TenantUserId], [ClientAppId])
    WHERE [TenantUserId] IS NOT NULL;

-- D) ClientApps
ALTER TABLE [ClientApps] ADD [TenantId] int NOT NULL DEFAULT 0;
ALTER TABLE [ClientApps] ADD [ClientAppTemplateId] int NOT NULL DEFAULT 0;
ALTER TABLE [ClientApps] ADD [Enabled] bit NOT NULL DEFAULT 1;
ALTER TABLE [ClientApps] ADD [CreatedUtc] datetime2 NOT NULL DEFAULT SYSUTCDATETIME();
ALTER TABLE [ClientApps] ALTER COLUMN [ClientKey] nvarchar(128) NOT NULL;

CREATE UNIQUE INDEX [UQ_ClientAppKey] ON [ClientApps] ([ClientKey]);
CREATE INDEX [IX_ClientApps_TenantId] ON [ClientApps] ([TenantId]);
CREATE INDEX [IX_ClientApps_ClientAppTemplateId] ON [ClientApps] ([ClientAppTemplateId]);

-- E) AppPermissionSets gehoeren einem Template
ALTER TABLE [AppPermissionSets] ADD [ClientAppTemplateId] int NOT NULL DEFAULT 0;
DROP INDEX [UQ_AppPermissionSetName] ON [AppPermissionSets];
CREATE UNIQUE INDEX [UQ_AppPermissionSetName] ON [AppPermissionSets] ([ClientAppTemplateId], [Name]);

-- F) ClientAppPermissions: der fehlende Unique-Index
DROP INDEX [IX_ClientAppPermissions_ClientAppId] ON [ClientAppPermissions];
CREATE UNIQUE INDEX [UQ_SetPerClientApp] ON [ClientAppPermissions] ([ClientAppId], [AppPermissionSetId]);

-- G) Die Kopplungsvorgaenge
CREATE TABLE [DevicePairings] (
    [DevicePairingId] int IDENTITY(1,1) NOT NULL,
    [TenantId] int NOT NULL,
    [ClientAppId] int NOT NULL,
    [DeviceCodeHash] nvarchar(512) NOT NULL,
    [UserCode] nvarchar(32) NOT NULL,
    [DeviceLabel] nvarchar(200) NULL,
    [CreatedUtc] datetime2 NOT NULL,
    [ExpiresUtc] datetime2 NOT NULL,
    [State] int NOT NULL,
    [ConfirmedByTenantUserId] int NULL,
    [ConfirmedUtc] datetime2 NULL,
    [ClientAppAccessId] int NULL,
    [SecretDeliveredUtc] datetime2 NULL,
    [PollCount] int NOT NULL,
    [LastPollUtc] datetime2 NULL,
    CONSTRAINT [PK_DevicePairings] PRIMARY KEY ([DevicePairingId]),
    -- Mandant OHNE Kaskade: der Mandant raeumt seine Vorgaenge ueber ClientApps ab; eine zweite, direkte
    -- Kaskade waeren zwei Loeschpfade Tenants -> DevicePairings (Fehler 1785). Siehe §73.1.
    CONSTRAINT [FK_DevicePairings_Tenants_TenantId] FOREIGN KEY ([TenantId])
        REFERENCES [Tenants] ([TenantId]),
    CONSTRAINT [FK_DevicePairings_ClientApps_ClientAppId] FOREIGN KEY ([ClientAppId])
        REFERENCES [ClientApps] ([ClientAppId]) ON DELETE CASCADE,
    CONSTRAINT [FK_DevicePairings_TenantUsers_ConfirmedByTenantUserId] FOREIGN KEY ([ConfirmedByTenantUserId])
        REFERENCES [TenantUsers] ([TenantUserId]),
    CONSTRAINT [FK_DevicePairings_ClientAppAccesses_ClientAppAccessId] FOREIGN KEY ([ClientAppAccessId])
        REFERENCES [ClientAppAccesses] ([ClientAppAccessId])
);

CREATE UNIQUE INDEX [UQ_DevicePairingDeviceCode] ON [DevicePairings] ([DeviceCodeHash]);
CREATE INDEX [IX_DevicePairingUserCode] ON [DevicePairings] ([UserCode]);
CREATE INDEX [IX_DevicePairings_TenantId] ON [DevicePairings] ([TenantId]);
CREATE INDEX [IX_DevicePairings_ClientAppId] ON [DevicePairings] ([ClientAppId]);
CREATE INDEX [IX_DevicePairings_ConfirmedByTenantUserId] ON [DevicePairings] ([ConfirmedByTenantUserId]);
CREATE INDEX [IX_DevicePairings_ClientAppAccessId] ON [DevicePairings] ([ClientAppAccessId]);

-- H) ERST JETZT die Fremdschluessel der neuen Pflichtspalten - siehe 65.5, wenn ihr Altbestand habt
ALTER TABLE [AppPermissionSets] ADD CONSTRAINT [FK_AppPermissionSets_ClientAppTemplates_ClientAppTemplateId]
    FOREIGN KEY ([ClientAppTemplateId]) REFERENCES [ClientAppTemplates] ([ClientAppTemplateId]) ON DELETE CASCADE;
ALTER TABLE [ClientApps] ADD CONSTRAINT [FK_ClientApps_Tenants_TenantId]
    FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([TenantId]) ON DELETE CASCADE;
-- Restrict, nicht Cascade: ein Template zu loeschen, an dem noch Anwendungen haengen, ist ein Fehler
-- und kein Aufraeumen.
ALTER TABLE [ClientApps] ADD CONSTRAINT [FK_ClientApps_ClientAppTemplates_ClientAppTemplateId]
    FOREIGN KEY ([ClientAppTemplateId]) REFERENCES [ClientAppTemplates] ([ClientAppTemplateId]);
```

### 65.4 PostgreSQL

Gleiche Reihenfolge, gleiche Wirkung. **Achtet auf die Anführungszeichen** — ohne sie faltet PostgreSQL
die Bezeichner auf Kleinschreibung und trifft die Spalten nicht.

```sql
DROP TABLE "ClientAppTemplatePermissions";

ALTER TABLE "ClientAppUsers" RENAME TO "ClientAppAccesses";
ALTER TABLE "ClientAppAccesses" RENAME COLUMN "ClientAppUserId" TO "ClientAppAccessId";
ALTER INDEX "PK_ClientAppUsers" RENAME TO "PK_ClientAppAccesses";

DROP INDEX "UQ_ClientAppUser";
DROP INDEX "UQ_TUserPerApp";
DROP INDEX "IX_ClientAppUsers_ClientAppId";

ALTER TABLE "ClientAppAccesses" ALTER COLUMN "TenantUserId" DROP NOT NULL;
ALTER TABLE "ClientAppAccesses" ALTER COLUMN "Label" TYPE character varying(128);

ALTER TABLE "ClientAppAccesses" ADD COLUMN "SecretHash" character varying(512) NULL;
ALTER TABLE "ClientAppAccesses" ADD COLUMN "DeviceLabel" character varying(200) NULL;
ALTER TABLE "ClientAppAccesses" ADD COLUMN "CreatedUtc" timestamp with time zone NOT NULL DEFAULT now();
ALTER TABLE "ClientAppAccesses" ADD COLUMN "ExpiresUtc" timestamp with time zone NULL;
ALTER TABLE "ClientAppAccesses" ADD COLUMN "RevokedUtc" timestamp with time zone NULL;
ALTER TABLE "ClientAppAccesses" ADD COLUMN "LastUsedUtc" timestamp with time zone NULL;

CREATE INDEX "IX_ClientAppAccesses_ClientAppId" ON "ClientAppAccesses" ("ClientAppId");
CREATE UNIQUE INDEX "UQ_ClientAppAccess" ON "ClientAppAccesses" ("Label");
-- PostgreSQL zaehlt NULLs ohnehin als verschieden; der WHERE-Teil macht die Absicht nur ausdruecklich
-- und haelt den Index klein.
CREATE UNIQUE INDEX "UQ_TUserPerApp" ON "ClientAppAccesses" ("TenantUserId", "ClientAppId")
    WHERE "TenantUserId" IS NOT NULL;

ALTER TABLE "ClientApps" ADD COLUMN "TenantId" integer NOT NULL DEFAULT 0;
ALTER TABLE "ClientApps" ADD COLUMN "ClientAppTemplateId" integer NOT NULL DEFAULT 0;
ALTER TABLE "ClientApps" ADD COLUMN "Enabled" boolean NOT NULL DEFAULT TRUE;
ALTER TABLE "ClientApps" ADD COLUMN "CreatedUtc" timestamp with time zone NOT NULL DEFAULT now();
ALTER TABLE "ClientApps" ALTER COLUMN "ClientKey" TYPE character varying(128);

CREATE UNIQUE INDEX "UQ_ClientAppKey" ON "ClientApps" ("ClientKey");
CREATE INDEX "IX_ClientApps_TenantId" ON "ClientApps" ("TenantId");
CREATE INDEX "IX_ClientApps_ClientAppTemplateId" ON "ClientApps" ("ClientAppTemplateId");

ALTER TABLE "AppPermissionSets" ADD COLUMN "ClientAppTemplateId" integer NOT NULL DEFAULT 0;
DROP INDEX "UQ_AppPermissionSetName";
CREATE UNIQUE INDEX "UQ_AppPermissionSetName" ON "AppPermissionSets" ("ClientAppTemplateId", "Name");

DROP INDEX "IX_ClientAppPermissions_ClientAppId";
CREATE UNIQUE INDEX "UQ_SetPerClientApp" ON "ClientAppPermissions" ("ClientAppId", "AppPermissionSetId");

CREATE TABLE "DevicePairings" (
    "DevicePairingId" integer GENERATED BY DEFAULT AS IDENTITY NOT NULL,
    "TenantId" integer NOT NULL,
    "ClientAppId" integer NOT NULL,
    "DeviceCodeHash" character varying(512) NOT NULL,
    "UserCode" character varying(32) NOT NULL,
    "DeviceLabel" character varying(200) NULL,
    "CreatedUtc" timestamp with time zone NOT NULL,
    "ExpiresUtc" timestamp with time zone NOT NULL,
    "State" integer NOT NULL,
    "ConfirmedByTenantUserId" integer NULL,
    "ConfirmedUtc" timestamp with time zone NULL,
    "ClientAppAccessId" integer NULL,
    "SecretDeliveredUtc" timestamp with time zone NULL,
    "PollCount" integer NOT NULL,
    "LastPollUtc" timestamp with time zone NULL,
    CONSTRAINT "PK_DevicePairings" PRIMARY KEY ("DevicePairingId"),
    CONSTRAINT "FK_DevicePairings_Tenants_TenantId" FOREIGN KEY ("TenantId")
        REFERENCES "Tenants" ("TenantId"),
    CONSTRAINT "FK_DevicePairings_ClientApps_ClientAppId" FOREIGN KEY ("ClientAppId")
        REFERENCES "ClientApps" ("ClientAppId") ON DELETE CASCADE,
    CONSTRAINT "FK_DevicePairings_TenantUsers_ConfirmedByTenantUserId" FOREIGN KEY ("ConfirmedByTenantUserId")
        REFERENCES "TenantUsers" ("TenantUserId"),
    CONSTRAINT "FK_DevicePairings_ClientAppAccesses_ClientAppAccessId" FOREIGN KEY ("ClientAppAccessId")
        REFERENCES "ClientAppAccesses" ("ClientAppAccessId")
);

CREATE UNIQUE INDEX "UQ_DevicePairingDeviceCode" ON "DevicePairings" ("DeviceCodeHash");
CREATE INDEX "IX_DevicePairingUserCode" ON "DevicePairings" ("UserCode");
CREATE INDEX "IX_DevicePairings_TenantId" ON "DevicePairings" ("TenantId");
CREATE INDEX "IX_DevicePairings_ClientAppId" ON "DevicePairings" ("ClientAppId");
CREATE INDEX "IX_DevicePairings_ConfirmedByTenantUserId" ON "DevicePairings" ("ConfirmedByTenantUserId");
CREATE INDEX "IX_DevicePairings_ClientAppAccessId" ON "DevicePairings" ("ClientAppAccessId");

ALTER TABLE "AppPermissionSets" ADD CONSTRAINT "FK_AppPermissionSets_ClientAppTemplates_ClientAppTemplateId"
    FOREIGN KEY ("ClientAppTemplateId") REFERENCES "ClientAppTemplates" ("ClientAppTemplateId") ON DELETE CASCADE;
ALTER TABLE "ClientApps" ADD CONSTRAINT "FK_ClientApps_Tenants_TenantId"
    FOREIGN KEY ("TenantId") REFERENCES "Tenants" ("TenantId") ON DELETE CASCADE;
ALTER TABLE "ClientApps" ADD CONSTRAINT "FK_ClientApps_ClientAppTemplates_ClientAppTemplateId"
    FOREIGN KEY ("ClientAppTemplateId") REFERENCES "ClientAppTemplates" ("ClientAppTemplateId");
```

### 65.5 Wenn ihr von Hand angelegte Zeilen habt

Die neuen Pflichtspalten kommen mit `DEFAULT 0` herein. Bestehende Zeilen zeigen damit auf Mandant 0 und
Template 0 — **beides existiert nicht, und der Fremdschlüssel in Schritt H schlägt fehl.** Vor Schritt H
also:

```sql
-- Beispiel: alle bestehenden Apps dem Template 'Alt' und einem Mandanten zuordnen
UPDATE [ClientApps] SET [TenantId] = <euer TenantId>, [ClientAppTemplateId] = <euer TemplateId]
    WHERE [TenantId] = 0;
UPDATE [AppPermissionSets] SET [ClientAppTemplateId] = <euer TemplateId>
    WHERE [ClientAppTemplateId] = 0;
```

**Ein Rechtebündel gehört jetzt genau einem Template.** War dasselbe Bündel vorher mehreren Templates
zugeordnet, müsst ihr es je Template **kopieren** — die Zuordnungstabelle, die das erlaubte, gibt es nicht
mehr. Das war der Preis dafür, dass die Obergrenze ohne Prüfregel auskommt.

### 65.6 Am Code

`ClientAppUser` heisst überall `ClientAppAccess`, samt Typparameter (`TClientAppUser` →
`TClientAppAccess`) und DbSet (`ClientAppUsers` → `ClientAppAccesses`). **Der Wert des Claims
(`urn:ITV:IWCT:App:UserId`) und das Label-Format `##APPUSER##…#` bleiben unverändert** — bestehende
Token und UserMapper sind nicht betroffen.

`ClientAppTemplate` verliert `AppPermissions` und bekommt `PermissionSets` (die Bündel selbst statt der
Zuordnungen). Die beiden Template-Masken kannten „Bündel zuordnen / entziehen"; das gibt es nicht mehr,
und aus *entziehen* wird **löschen**. Die Methode heisst deshalb jetzt
`DeletePermissionSetFromTemplateAsync` — gelöscht wird nur, was keine ClientApp mehr führt, sonst verlöre
eine laufende Anwendung still ihre Rechte.

> **Das DDL oben ist aus einer Probe-Migration** gegen den `AspNetSecurityContext` abgeleitet (erzeugt,
> gelesen, wieder entfernt) — es entspricht dem, was EF aus dem Modell macht. Angewandt wurde es nie;
> siehe 65.9.

### 65.7 Was ihr einschalten müsst, damit es läuft

Ohne diese drei Schritte passiert nichts — weder die Masken noch die Geräte-Anmeldung.

#### 1. Die drei neuen Rechte

| Recht | wofür |
|---|---|
| `Apps.View` | die Anwendungen des Mandanten sehen (Liste, Bündel, Geräte) |
| `Apps.Write` | anlegen, ändern, Bündel zustehen, Geräte widerrufen |
| `Apps.Pairing.Confirm` | eine Gerätekopplung bestätigen |

Sie ergänzen die bestehenden `Apps.Templates.View`, `Apps.Templates.Write` und
`Apps.PermissionSets.Write`, die **global** bleiben: das Template ist Sache der Plattform, die Anwendung
Sache des Mandanten. Die längeren Namen gehören deshalb zur Plattform-Seite.

Habt ihr die **Auto-Registrierung** angeforderter Rechte eingeschaltet
(`AutoPermissions:Enabled`), entstehen sie beim ersten Aufruf von selbst und werden der in
`GrantToGlobalRole` genannten Rolle zugeteilt. Verlasst euch nicht darauf, wenn ihr sie einer bestimmten
Rolle zuordnen wollt — dann legt sie an:

```sql
-- global (TenantId NULL), wie die uebrigen Apps-Rechte
INSERT INTO [Permissions] ([PermissionName], [Description], [TenantId])
VALUES ('Apps.View', 'See the client applications of the tenant', NULL),
       ('Apps.Write', 'Manage client applications, their permission sets and their devices', NULL),
       ('Apps.Pairing.Confirm', 'Confirm a device pairing', NULL);
```

Danach der jeweiligen Rolle zuweisen (`RolePermissions`), wie bei jedem anderen Recht auch.

`Apps.Pairing.Confirm` ist nur die **Vorgabe** — welches Recht das Bestätigen verlangt, steht in der
globalen Einstellung `DevicePairing` (siehe unten) und kann auf ein bestehendes Recht gezeigt werden.

#### 2. Zwei Schalter in der WebPart-Konfiguration

```jsonc
{
  // Der Kern: schaltet die vier Kopplungs-Endpunkte ein.
  "UseDevicePairingEndpoints": true,
  "DevicePairingEndpointPrefix": "/DevicePairing",

  // Im ApiKey-Abschnitt: loest Schluessel gegen die ClientApp-Zugaenge auf statt gegen Users.UserName.
  "ApiKey": {
    "AuthenticationType": "API Key",
    "UseClientAppResolver": true
  }
}
```

**Beide stehen auf `false`, wenn ihr nichts tut** — aus verschiedenen Gründen:

- Die **Endpunkte**, weil zwei der vier (`start`, `poll`) anonym laufen. Das gehört eingeschaltet, weil
  jemand es will, nicht weil das Paket referenziert wurde.
- Der **Resolver**, weil er eine Umsetzung von `IClientAppAccessQuery` voraussetzt. Die EF-Schicht bringt
  sie mit; ein Host ohne sie bekäme sonst beim ersten Schlüssel einen Auflösungsfehler.

> **Der Resolver ist eine Sicherheitsentscheidung, und ohne diesen Schalter trefft ihr sie unbewusst.**
> Der mitgelieferte Standard vergleicht den API-Schlüssel im **Klartext** gegen `Users.UserName` — er
> steht damit lesbar in der Benutzertabelle. Wer sie lesen kann (Datenbanksicherung, Auskunftsabfrage, ein
> zu weit gefasster Verwaltungszugang), kann sich als dieses Gerät ausgeben. Anders als bei einem Passwort
> fällt es nicht auf, weil niemand ihn je tippt.

#### 3. Die Stellschrauben der Kopplung (optional)

Globale Einstellung `DevicePairing`, alle mit brauchbaren Vorgaben:

| Feld | Vorgabe | |
|---|---|---|
| `LifetimeMinutes` | 10 | wie lange ein offener Kopplungsvorgang gilt |
| `PollIntervalSeconds` | 5 | wie oft das Gerät frühestens nachfragen darf |
| `MaxPolls` | 240 | wie oft insgesamt, bevor der Vorgang abgelehnt wird |
| `UserCodeLength` | 8 | Länge des abzutippenden Codes |
| `ConfirmPermission` | `Apps.Pairing.Confirm` | welches Recht das Bestätigen verlangt |

### 65.8 Der Ablauf, einmal von Anfang bis Ende

1. **Template anlegen** (`/Connectivity/AppTemplates`, global) — z. B. „POS-Agent".
2. **Rechtebündel darin anlegen** — z. B. „Vollzugriff" und „Nur Druck". **Nur globale Rechte**
   (`Permission.TenantId IS NULL`): das Template wird in jeden Mandanten angewandt, ein
   mandantengebundenes Recht liesse sich dort nicht auflösen.
3. **Anwendung anlegen** (`/Connectivity/ClientApps`, im Mandanten) — Name und Template. Der `ClientKey`
   entsteht dabei und ändert sich nie mehr.
4. **Bündel zustehen** — in der Unterzeile der Anwendung. Es stehen nur die Bündel ihres Templates zur
   Auswahl; das ist die Obergrenze. **Eine Anwendung ohne zugestandenes Bündel lässt ihre Geräte herein,
   erlaubt ihnen aber nichts** — die Bestätigungsmaske weist darauf hin.
5. **Gerät koppeln** (seit §73 im Regelfall mit `{ typeKey, deviceLabel }` — die Anwendung wählt dann, wer bestätigt): der Agent ruft `POST /DevicePairing/start` mit `{ clientKey, deviceLabel }` und
   bekommt `deviceCode` (geheim, bleibt bei ihm), `userCode` (zum Vorlesen) und das Poll-Intervall.
6. **Bestätigen** (`/Connectivity/DevicePairing`): Code eintippen, sehen **welche Bündel** erteilt werden,
   bestätigen.
7. **Abholen**: der Agent fragt `POST /DevicePairing/poll` mit `{ deviceCode }`. Sobald bestätigt, kommt
   dort **genau einmal** der fertige Schlüssel `<ClientKey>.<Label>.<Geheimnis>` zurück.
8. **Anmelden**: der Agent schickt ihn fortan als `X-Api-Key`. Er ist damit im Mandanten der Anwendung
   angemeldet und hat die Rechte ihrer Bündel.

> **Das Geheimnis entsteht in Schritt 7, nicht in Schritt 6.** Wäre es beim Bestätigen erzeugt worden,
> müsste es bis zum Abholen irgendwo im Klartext liegen. So gibt es den Klartext genau einmal — in der
> Antwort, die ihn ausliefert. Zwischen 6 und 7 zeigt die Geräteliste den Zustand **„pairing
> incomplete"**; so ein Zugang kann sich nicht anmelden.

### 65.9 Was am Host noch niemand geprüft hat

Nichts davon ist je gelaufen — weder das SQL aus 65.3/65.4 noch eine Kopplung noch eine Anmeldung. Die
Stellen, an denen ich beim ersten Lauf zuerst nachsehen würde:

- **Der Mandantenkontext beim Anmelden.** Der Resolver setzt `ClaimTypes.FixedUserScope` aus dem Mandanten
  der Anwendung. Ob die Reihenfolge von Authentifizierung und Mandanten-Auflösung im konkreten Host dazu
  passt, entscheidet sich erst dort.
- **`PollAsync` sucht linear.** Der Gerätecode steht nur als Hash in der Ablage, und ein Hash trägt sein
  eigenes Salz — man kann nicht danach suchen. Die offenen Vorgänge werden deshalb der Reihe nach
  geprüft. Die Liste ist kurz (Vorgänge verfallen nach Minuten), aber bei sehr vielen gleichzeitigen
  Kopplungen wäre das die erste Stelle, die weh tut.
- **Die Mandantenprüfung beim BESTÄTIGEN** — eine andere Stelle als die darüber. `ConfirmAsync`
  vergleicht `IPermissionScope.PermissionPrefix` mit dem Mandantennamen der Anwendung. Ist der
  Geltungsbereich in eurem Host nicht der blanke Mandantenname, weist die Bestätigung mit „this pairing
  belongs to another tenant" ab. **Das ist mein Hauptverdacht, falls die Kopplung klemmt** — die Meldung
  steht so auch im Protokoll, sie führt also nicht in die Irre.
- **Die Masken** sind übersetzt, aber nie bedient worden.

#### Zwei Lücken, die bewusst offen sind

- **`start` hat keine Bremse.** `poll` hat zwei (Mindestintervall und Zählwerk), `start` keine: wer die
  Kennung einer Anwendung kennt, kann Kopplungsvorgänge erzeugen. Sie verfallen nach zehn Minuten und
  geben ohne den Gerätecode nichts her, der Schaden ist also begrenzt — sauber ist es trotzdem nicht.
  Wenn euer Endpunkt öffentlich erreichbar ist, setzt eine Begrenzung davor.
- **Es gibt keinen Client-seitigen Helfer.** Der Agent ruft `start` und `poll` selbst, so wie in 65.8
  beschrieben. Das war die Annahme, dass ihr den Agenten ohnehin baut — aber es ist eine Auslassung und
  kein Entwurf.

### 65.10 Transport zwischen Umgebungen — zwei Wege, und warum

Die Zweiteilung des Modells fällt genau auf die Zweiteilung der beiden Transportmechanismen:

| Was | Wie | Warum |
|---|---|---|
| `ClientAppTemplate` samt `AppPermissionSet`s und deren Rechten | **Konfigurations-Austausch** (`sysCfg`) | Das ist die Vokabelliste der Plattform: was eine Anwendung dieser Art überhaupt können darf. Global, also Systemkonfiguration. |
| `ClientApp` samt zugestandenen Bündeln | **Mandanten-Vorlage** | Das ist die Entscheidung *eines Mandanten*. Mandantendaten. |
| `ClientAppAccess`, `DevicePairing` | **gar nicht** | Ein Zugang hängt an einem konkreten Gerät, sein `SecretHash` hat in einer anderen Umgebung nichts zu suchen. Ein Gerät wird dort neu gekoppelt — das ist der Sinn des Verfahrens. |

> **Der Konfigurations-Austausch trägt grundsätzlich nur globale Zeilen.** Alle mandantenfähigen
> Entitäten sind dort auf `TenantId IS NULL` eingeschränkt — `WebPlugins`, `Permissions`,
> `WebPluginConstants`, `ExternalOAuthServices`. Der Mechanismus ist für Systemkonfiguration gebaut. Wer
> dort Mandantendaten erwartet, sucht am falschen Ort.

**Die Reihenfolge ist damit vorgegeben:** erst die Systemkonfiguration einspielen, dann die
Mandanten-Vorlage anwenden. Fehlt beim Anwenden das genannte Anwendungs-Template, bricht der Lauf nicht
ab — die betroffene Anwendung wird übersprungen und es landet eine Fehlerzeile im Protokoll, die genau
das sagt.

#### Was in der Mandanten-Vorlage steht

```jsonc
{
  "ClientApps": [
    {
      "ClientName": "POS-Agent",
      "TemplateName": "POS-Agent",        // das globale Template
      "Enabled": true,
      "PermissionSets": [ "Nur Druck" ]   // Bündel DIESES Templates
    }
  ],
  "ApplyModeForClientApps": "Additive"
}
```

**Der `ClientKey` steht dort nicht und kann dort nicht stehen.** Er ist systemweit eindeutig; eine Kopie
kollidierte beim zweiten Mandanten, der aus derselben Vorlage entsteht. Er wird je Mandant **neu
erzeugt**. Genau daran scheitert eine naive Übernahme.

#### `Forced` verhält sich hier anders — mit Absicht

Sonst heisst `Forced`: „die Vorlage gewinnt, Überzähliges wird entfernt". Bei den Anwendungen gilt das
**nur für die Bündel-Zuordnungen**:

- Eine Anwendung, die die Vorlage nicht nennt, **verliert ihre Bündel** — sie darf danach nichts mehr.
- **Gelöscht wird sie nicht.** Eine Anwendung zu löschen nimmt ihre Zugänge mit und legt damit jedes
  gekoppelte Gerät still. Das ist nicht rücknehmbar und darf nicht die Nebenwirkung eines
  Vorlagen-Laufs sein.

Jeder solche Fall landet als Warnung im Protokoll. Wer eine Anwendung wirklich loswerden will, tut es in
der Verwaltung, wo die Maske die daran hängenden Geräte zeigt.

#### Nachtrag zum SQL aus 65.3/65.4

Die beiden Fremdschlüssel auf `ClientAppTemplates` haben inzwischen ein **ausdrückliches** Löschverhalten,
weil `AppPermissionSet` und `ClientApp` jetzt eine echte Navigation zum Template führen (nötig, damit der
Import ein Template referenzieren kann, das im selben Lauf entsteht — zum Zuweisungszeitpunkt hat es noch
keine Id):

```sql
-- statt der Zeile in 65.3/65.4: die Buendel gehen mit dem Template
ALTER TABLE [AppPermissionSets] ADD CONSTRAINT [FK_AppPermissionSets_ClientAppTemplates_ClientAppTemplateId]
    FOREIGN KEY ([ClientAppTemplateId]) REFERENCES [ClientAppTemplates] ([ClientAppTemplateId]) ON DELETE CASCADE;

-- unveraendert: die Anwendungen halten das Template fest
ALTER TABLE [ClientApps] ADD CONSTRAINT [FK_ClientApps_ClientAppTemplates_ClientAppTemplateId]
    FOREIGN KEY ([ClientAppTemplateId]) REFERENCES [ClientAppTemplates] ([ClientAppTemplateId]);
```

Ein Template nimmt also seine **Bündel** mit, darf aber nicht gelöscht werden, solange **Anwendungen**
daran hängen. Das eine ist Aufräumen, das andere ein Fehler.

---

### 65.11 Nachtrag (PRE242): Rechtebündel liessen sich gar nicht anlegen

In PRE240 bekam `AppPermissionSet` die Pflichtspalte `ClientAppTemplateId` — **die Masken zogen sie aber
nicht mit**. Das Ergebnis war in beiden Oberflächen dasselbe und fiel nur an unterschiedlicher Stelle auf:

- Im Kindgitter einer Vorlage (`/Connectivity/AppTemplates`) gab es **keinen Knopf** zum Anlegen; die
  Maske konnte auflisten und löschen.
- Auf der Bündel-Maske (`/Connectivity/PermissionSets`) gab es den Knopf, aber angelegt wurde mit
  `ClientAppTemplateId = 0` — der Fremdschlüssel hat das abgewiesen.

Es gab damit **keinen Weg**, ein App-Rechtebündel anzulegen. Wer in PRE240 eine Vorlage aufgebaut hat,
musste die Bündel von Hand in die Datenbank schreiben.

**Seit PRE242:**

- **Angelegt wird an der Vorlage** — dort steht die Vorlage fest, es gibt nichts zu wählen und nichts
  falsch zu wählen. Umbenennen und Löschen ebenfalls.
- **Die Bündel-Maske bleibt die Übersicht** über alle Vorlagen hinweg: mit Vorlagen-Spalte in der Liste
  und Pflicht-Auswahl im Dialog.
- **Die Vorlage eines Bündels lässt sich wechseln**, aber nicht, solange eine ClientApp das Bündel führt:
  der Wechsel verschöbe sonst die Obergrenze einer laufenden Anwendung. Dieselbe Regel gilt schon beim
  Löschen.
- Namenskonflikt und fehlende Vorlage werden **vorab** geprüft und als solche protokolliert, statt als
  anonymer Index- oder Fremdschlüssel-Fehler aus der Datenbank zu kommen. `UQ_AppPermissionSetName
  (ClientAppTemplateId, Name)` bleibt die eigentliche Absicherung.

In der Telerik-Oberfläche war zusätzlich das Kindgitter der Vorlage eine **wortgleiche Kopie der
Bündel-Maske**: es zeigte ein Berechtigungs-Raster und las es vom `PermissionSet`-Controller mit einem
`parentId`, das dort niemand setzt. Aufgeklappt sah man die falsche, leere Tabelle, und
`AppTemplateController.ReadPermissions` — genau für diese Stelle geschrieben — rief niemand auf. Auch das
ist mit PRE242 gerade gezogen.

**Zu tun ist nichts**: kein Schema-Change, keine Migration. Wer in PRE240 Bündel von Hand angelegt hat,
sollte nur prüfen, ob sie an der richtigen Vorlage hängen.

---

## 66. Ein Gerät holt sich einen Bearer — **kein Schema-Change, aber ein neuer Endpunkt**

Baut auf Abschnitt 65 auf: derselbe Schlüssel, den die Gerätekopplung ausgibt, lässt sich jetzt gegen
ein JWT tauschen. Das braucht ihr, wenn euer Agent sich am **ServiceHub** anmeldet — der will einen
Bearer, keinen `X-Api-Key`.

### 66.1 Was es vorher nicht gab

Das Toolkit kannte genau eine Token-Route: `/UserToken/Refresh`. Das ist „ein **Benutzer** erneuert sein
Token". **Eine Maschine hatte keinen Weg, überhaupt an ein erstes zu kommen** — und `JwtAuthInit`, der
Client-seitige Baustein, war eine Attrappe: `GetCurrentBearer()` gab eine leere Zeichenkette zurück.
Jeder Aufruf ging mit `Authorization: Bearer ` hinaus, und am Hub endete das als Zurückweisung, die von
**fehlenden Rechten** sprach statt von einem fehlenden Token.

### 66.2 Der neue Endpunkt

```
POST /ClientAppToken
X-Api-Key: <ClientKey>.<Label>.<Geheimnis>

200 → { "token": "...", "expiresUtc": "2026-09-15T14:32:10Z" }
401 → unbekannt, widerrufen, abgelaufen, abgeschaltet oder falsches Geheimnis
```

`AllowAnonymous`, weil der Schlüssel **selbst** der Ausweis ist. Die 401 unterscheidet die Fälle nach
aussen nicht — wer rät, soll daraus nichts lernen; im Protokoll steht die Kennung.

Das Token trägt den Bezeichner als `Name` und den Mandanten als `FixedUserScope` — damit greift dieselbe
Rechteauflösung wie beim API-Schlüssel.

> **Kein Refresh-Token, mit Absicht.** Ein Gerät hält ein langlebiges Geheimnis und holt sich jederzeit
> ein neues Token. Ein Refresh-Token wäre ein zweites Geheimnis mit eigener Ablage, eigenem Widerruf und
> eigenem Ablauf — alles doppelt, ohne etwas zu können, was der Geräteschlüssel nicht schon kann.
> Refresh-Token bleiben die Sache der *Benutzer*-Delegation.

### 66.3 Die Client-Seite

`JwtAuthConfig` trug bis PRE239 **nur** einen Namen. Jetzt:

```jsonc
{
  "Name": "HubAuth",
  "TokenEndpoint": "https://…/ClientAppToken",
  "ApiKey": "<ClientKey>.<Label>.<Geheimnis>",   // ein GEHEIMNIS - verschlüsselt ablegen
  "RenewBeforeSeconds": 60,
  "TimeoutSeconds": 30
}
```

`JwtAuthInit` hält das Token, erneuert es vor dem Ablauf und ist nebenläufigkeitssicher — an einem
Hub-Client hängen mehrere gleichzeitige Aufrufe, und ein Erneuerungssturm ist genau der Fehler, den man
dann sucht. Schlägt die Erneuerung fehl, bleibt das alte Token gültig, solange es das ist: sonst würde
aus einer vorübergehenden Störung sofort ein Ausfall.

**Es wirft jetzt, statt einen leeren Bearer zu schicken** — beim Hochfahren, wenn kein erstes Token zu
bekommen ist, und beim Aufruf, wenn keines mehr gilt.

### 66.4 Eine eigene Token-Quelle

Wer sein Token anders bekommt, setzt eine eigene `ITokenSource` ein, statt die Klasse zu kopieren:

```csharp
public interface ITokenSource
{
    Task<BearerToken> AcquireAsync(CancellationToken ct = default);
}
```

Sie wird dem `JwtAuthInit` als **Plugin in den Konstruktor** gereicht — der Weg, den das Plugin-System
dafür ohnehin vorsieht. Zwischenspeichern muss sie nicht; das tut `JwtAuthInit`.

### 66.5 Was weiterhin nicht umgesetzt ist

Die **Delegations-Achse** — eine Anwendung handelt im Auftrag eines *Benutzers* — bleibt eine Attrappe.
`IApplicationTokenService` hat keine Umsetzung und es gibt keine Ablage für Refresh-Token. Neu ist nur,
dass die vier Methoden das jetzt **ins Protokoll schreiben**, statt stillschweigend `null` bzw. `false`
zu liefern. `/UserToken/Refresh` gibt deshalb weiterhin ausnahmslos `Unauthorized` zurück.

Für Maschinen ist das kein Mangel: ein Gerät handelt für niemanden, es *ist* die Identität.
---

## 67. Ein Bump kann geseedete Vertrauens-Einträge entwerten — **kein Schema-Change, aber eine Prüfung, die ihr laufen lassen solltet**

Dieser Abschnitt gehört eigentlich schon zu §65 — dort steht er nur nicht, und genau das hat einen
Konsumenten eine Stunde gekostet. Er gilt **nicht nur für PRE240**, sondern für jeden künftigen Bump.

### 67.1 Warum die Einträge brechen

`TrustedFullAccessComponents` hält **assembly-qualifizierte Typnamen** — Zeichenketten, und das
Nachschlagen vergleicht sie zeichengenau. Im Namen eines generischen Typs steckt die **Stelligkeit**:

```
…TreeShared.Security.DbSecurityRepository`45, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity, …
                                         ^^^ die Zahl der Typparameter
```

Die Typen rund um den Sicherheitskontext führen ihn generisch — mit **einem Typparameter je Entität**.
Bekommt oder verliert der Kontext eine Entität, verschiebt sich diese Zahl bei **allen** diesen Typen.
In PRE240 ist genau das passiert (§65.2: `ClientAppUsers` ist weg, `ClientAppAccesses` und
`DevicePairings` kamen dazu):

| Typ | vorher | seit PRE240 |
|---|---|---|
| `DbSecurityRepository` (Shared und TreeShared) | `` `46 `` | `` `45 `` |
| `SharedAssetInfoProvider` | `` `47 `` | `` `46 `` |
| `TenantTemplateHelperBase` | `` `47 `` | `` `46 `` |

### 67.2 Warum das teuer ist

Der Bruch zeigt sich **nirgends dort, wo man ihn erwartet**:

- Der **Build ist grün** — die Zahl steht in einer Datenbankzeile, nicht im Code.
- Die **Migration läuft durch** — sie prüft die Zeile nicht gegen die Assembly.
- Die **Anmeldung gelingt**. Erst danach ist der Mandant leer.

Und die Meldung, die ein Betreiber meldet, ist die **falsche**: er sieht *„No eligible scopes for user
labels …"* und meldet ein Rechte- oder Mandantenproblem. Dort ist alles richtig. Die Antwort steht eine
Meldung weiter oben — nur liest man `` `45 `` als Rauschen, nicht als Nutzlast.

Der Mechanismus fällt dabei **zu**, nicht auf: ein gebrochener Eintrag gewährt keine Rechte, er entzieht
sie. Das ist ein Verfügbarkeits-, kein Sicherheitsproblem.

### 67.3 Was das Toolkit seit PRE242 dazu tut

**Die Meldung sagt jetzt, was sie vorfand.** Findet der Provider keinen Eintrag, sucht er in der bereits
geladenen Tabelle nach einem Eintrag für **denselben Typ mit anderer Stelligkeit** und schreibt ihn
dazu:

```
No Trust Configuration found for the caller (…DbSecurityRepository`45, …) on …
 A trust entry for the SAME type exists, but with different generic arity (expected `45, the entry
 says `46): '…DbSecurityRepository`46, …'. This usually means the entry predates a toolkit upgrade
 that changed the entity set of the security context. …
```

Der Zusatz wird **nur beim ersten Nichttreffer je Paar** geschrieben — er nennt vollständige
assembly-qualifizierte Namen, und tausendfach wiederholt wäre die Diagnose das nächste Problem.

**Es gibt eine Prüfung zum bewussten Aufrufen.** `ISecurityAccessProvider.ValidateTrustEntries()` löst
jede Zeile gegen die geladenen Assemblies auf:

```csharp
using var scope = app.Services.CreateScope();
var result = scope.ServiceProvider
    .GetRequiredService<ISecurityAccessProvider>()
    .ValidateTrustEntries();

if (!result.AllValid)
{
    // Im Protokoll steht der Befund bereits; hier entscheidet ihr nur noch, ob das Hochfahren
    // daran scheitern soll. result.Describe() nennt jede Zeile mit Grund, result.Broken einzeln.
    throw new InvalidOperationException(result.Describe());
}
```

Sie protokolliert das Ergebnis selbst (Warnung bei Befunden, Bericht bei sauberem Stand), ist aber
**bewusst nicht automatisch** verdrahtet: sie durchsucht im Fehlerfall geladene Assemblies und gehört
nicht in einen Anfrage-Pfad. Ruft sie beim Hochfahren auf — dann seht ihr den Fehler beim **Deployment**
statt beim ersten Benutzer.

Geprüft wird dabei **nicht bloss, ob sich der Typ laden lässt**, sondern ob der gespeicherte Name
zeichengenau dem entspricht, was der geladene Typ als `AssemblyQualifiedName` führt. Ein Typ kann sich
laden lassen (die Bindung ist versionstolerant) und der Eintrag trotzdem nie greifen — das ist der Fall,
den eine naive Prüfung übersieht.

**Die Maske zeigt eine Spalte „Resolvable".** `/Security/TrustedComponents` führt je Zeile ein Häkchen
oder ein rotes Zeichen; der Tooltip nennt den Grund. Das ist dieselbe Prüfung, nur für die angezeigte
Seite.

### 67.4 Was ihr tun müsst

**Nach jedem Bump**, der Entitäten am Sicherheitskontext bewegt: `ValidateTrustEntries()` laufen lassen
oder die Maske anschauen. Findet sie etwas, **die bestehende Zeile korrigieren** — nicht eine zweite
anlegen, das Paar (`FullQualifiedTypeName`, `TargetQualifiedTypeName`) ist eindeutig.

Eine Migration, die die Zeilen über den Namens-**Präfix** (nicht über die alte Zahl) nachzieht, ist der
robuste Weg — sie überlebt auch den übernächsten Bump:

```sql
UPDATE TrustedFullAccessComponents
SET FullQualifiedTypeName = '…DbSecurityRepository`45, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity, …'
WHERE FullQualifiedTypeName LIKE '%.DbSecurityRepository`%';
```

### 67.5 Und für die Dokumente

Jede Stelligkeit, die in einem dieser Dokumente steht, ist eine **Momentaufnahme**. Sie gehört
abgeschrieben aus der eigenen Assembly, nie aus einem Dokument — ältere Abschnitte nennen zwangsläufig
Zahlen, die inzwischen überholt sind (etwa `BUG-PRE230`, das ``SharedAssetInfoProvider`47`` nennt).
---

## 68. Die ClientApp-Masken gehören dem Kunden — **kein Schema-Change, aber ein neues Feature, das ihr anlegen solltet**

### 68.1 Der Befund

`ITVAdminViews` ist das Feature der **System-Administration**. Hinter ihm lagen bisher auch die beiden
Masken, die der **Kunde** bedient:

| Maske | Wer bedient sie |
|---|---|
| `/Connectivity/ClientApps` | der Kunde — er verwaltet die Anwendungen **seines eigenen** Mandanten |
| `/Connectivity/DevicePairing` | der Kunde — er bestätigt die Kopplung **seiner** Geräte |
| `/Connectivity/AppTemplates` | der Systemverwalter — Vorlagen sind global |
| `/Connectivity/PermissionSets` | der Systemverwalter — die Bündel legen fest, was überhaupt möglich ist |

Die oberen zwei hinter dem Admin-Feature zu verstecken hiess: entweder bekommt der Kunden-Mandant
`ITVAdminViews` — und damit den Zugang zu **allem** —, oder er kann seine eigenen Kassen nicht koppeln.

### 68.2 Das neue Feature

```
ITVAdminViews       -> System-Administration (unverändert)
ITVCustomerViews    -> Masken, die Kunden-Mandanten bedienen dürfen
```

Die beiden Masken prüfen ab PRE242 **beide** Features mit ODER-Semantik:

```razor
<SecureView RequiredPermissions="Apps.View,Apps.Write"
            RequiredFeatures="ITVCustomerViews,ITVAdminViews">
```

**Beim Upgrade müsst ihr also nichts tun** — wer die Masken heute sieht, sieht sie weiterhin, und ein
Admin-Mandant behält sie automatisch. Neu ist nur, dass ihr sie einem Kunden-Mandanten geben **könnt**,
ohne ihm die Systemverwaltung mitzugeben:

```sql
INSERT INTO Features (FeatureName, FeatureDescription, Enabled)
VALUES ('ITVCustomerViews', 'Masken, die Kunden-Mandanten selbst bedienen', 0);
```

`Enabled = 0` heisst „gilt **nicht** für alle" — dann entscheidet die Aktivierung je Mandant
(`TenantFeatureActivations`). Genau so ist es gemeint: ihr gebt es den Mandanten, die es haben sollen.
Die beiden Wege sind mit **ODER** verknüpft, nie mit UND.

Zwei Dinge, die hier regelmässig überraschen: **Aktivierungen werden im Mandantenbaum nicht vererbt** —
ein Untermandant braucht seine eigene Zeile. Und wer die Masken einem Mandanten gibt, muss ihm auch die
**Berechtigungen** geben (`Apps.View`/`Apps.Write`, für die Kopplung `Apps.Pairing.Confirm`); das Feature
schaltet die Maske frei, nicht die Rechte darin.

**Weitere Masken gehören mit der Zeit dort hinein.** Das Feature ist als Sammelpunkt gedacht, nicht als
Einzelfall für ClientApps.

### 68.3 Mehrsprachigkeit

Was der Kunde bedient, ist übersetzt. Die vier Masken (Liste, Dialog, die beiden Unterraster) und die
Kopplungs-Maske ziehen ihre Texte aus `ClientAppMessages` — Englisch als neutrale Sprache, dazu
**Deutsch, Französisch und Italienisch**, wie beim Onboarding:

```
Resources/ClientAppMessages.resx        (en)
Resources/ClientAppMessages.de.resx
Resources/ClientAppMessages.fr.resx
Resources/ClientAppMessages.it.resx
```

Die Begriffe folgen dem, was der Kunde im Onboarding schon sieht — ein Rechtebündel heisst in der
Oberfläche **„Berechtigungs-Set"** (fr: *Ensemble d'autorisations*, it: *Set di autorizzazioni*), auch
wenn dieser Leitfaden intern von Bündeln spricht.

Überschreiben lässt sich jeder Schlüssel wie gewohnt über die **DB-Ressourcen** (`DbResources`); der
`ContextLocalizerFactory` schaltet sich vor die eingebetteten resx.

### 68.4 Eine Stelle, die noch englisch bleibt

`PairingResult.Reason` — der Grund, aus dem eine Kopplung abgelehnt wurde (etwa „gehört einem anderen
Mandanten") — entsteht im **Dienst**, nicht in der Maske, und ist nicht übersetzt. Die Maske zeigt ihn
unverändert an.

Das ist bewusst offen gelassen: die Texte lägen sonst im EF-Projekt, das keine Ressourcen führt, und
eine halbe Lösung (Schlüssel im Dienst, Auflösung in der Maske) wäre teurer als der Nutzen — der Fall
ist selten und der englische Satz eindeutig. Wenn ihr ihn übersetzt braucht, sagt Bescheid; dann wird
aus `Reason` ein Schlüssel.

## 69. Zahlungen sind nicht mehr „Stripe" — **Pflicht: 3 UPDATEs + 2 Spalten, wenn ihr Achse B nutzt**

Achse B (der Mandant kassiert bei seinen eigenen Endkunden) war an einen Anbieter gebunden — im Code
wie in den Datenschlüsseln. Das ist aufgelöst: **Stripe, Payrexx und wallee können nebeneinander
laufen, je Mandant einer.**

Der Anlass war eine Kostenfrage. Stripe kostet in der Schweiz bei den Verkäufen der Kunden 2.9 % + 0.30
(Karte) bzw. 1.9 % + 0.30 (TWINT); Schweizer Anbieter liegen bei ~1.25–1.65 %. Für das **Abo** (Achse A)
bleibt Stripe unbestritten — dieser Abschnitt betrifft ausschliesslich Achse B.

> **Nichts davon ist je gegen ein echtes Konto gelaufen.** Builds und Tests beweisen die Logik, nicht die
> Anbindung. Plant eine Verifikation im Testmodus jedes Anbieters ein, den ihr wirklich benutzt.

### 69.1 Die drei UPDATEs — und was passiert, wenn ihr eines vergesst

`StripePayments` heisst überall `TenantPayments`. Das betrifft **gespeicherte Daten**, nicht nur Code:

| # | Wo | Von | Nach |
|---|---|---|---|
| 1 | `GlobalSettings.SettingsKey` | `StripePayments` | `TenantPayments` |
| 2 | das **JSON** dieses Settings | sechs Felder auf oberster Ebene | dieselben sechs unter `"Stripe"` |
| 3 | `Features.FeatureName` **und** `PlanFeatures.FeatureKey` (und `AddOnFeatures.FeatureKey`, falls benutzt) | `StripePayments` | `TenantPayments` |

Die sechs Felder aus Schritt 2 sind die anbietereigenen: `ConnectWebhookSecret`,
`ConnectV2WebhookSecret`, `DashboardType`, `ChargeType`, `FeesCollector`, `LossesCollector`. Die zehn
neutralen (Provision, Gebührenerlass, Währung, Land, Ablaufzeit, Erstattungs- und Belegverhalten)
bleiben, wo sie sind. Ein zweiter Anbieter stellt seinen eigenen Block daneben.

> **Schritt 2 vergessen heisst: die Webhook-Geheimnisse sind still leer.** Die Signaturprüfung scheitert
> dann bei jeder Meldung, und das sieht aus wie ein falsch konfiguriertes Ziel beim Anbieter — gesucht
> wird dann an der falschen Stelle.
>
> **Schritt 3 vergessen heisst: das Modul ist für alle aus.** Kein Mandant hält ein Feature, das es
> nicht mehr gibt; `PaymentFeatureGate` antwortet fail-closed mit Nein.

Dass eine Umbenennung gespeicherter Schlüssel überhaupt zumutbar ist, liegt daran, dass es zurzeit
**eine** Plattform gibt und die noch in Entwicklung ist.

### 69.2 Zwei neue Spalten — und warum es zwei sein müssen

```sql
ALTER TABLE TenantPaymentAccounts ADD Provider nvarchar(64) NULL;
ALTER TABLE TenantSales           ADD Provider nvarchar(64) NULL;
```

**64 Zeichen, und zwar dieselben wie an `TenantPaymentTerminals.Provider`.** Derselbe Wertebereich
gehört in dieselbe Grenze — sonst geht ein Anbieterschlüssel am Konto durch und scheitert am Gerät.
Die echten Schlüssel sind `stripe`, `payrexx`, `wallee` und `agent`; Reserve ist reichlich da.

**Zwei Felder, zwei Quellen** — und das zweite ist der Punkt, der sonst später weh tut:

| Feld | Bedeutet |
|---|---|
| `TenantPaymentAccount.Provider` | was für **neue** Vorgänge gilt |
| `TenantSale.Provider` | wer **diesen** Verkauf abgewickelt hat — **beim Anlegen eingefroren** |

Nach einem Anbieterwechsel sind alte Verkäufe weiterhin beim **alten** Anbieter zu erstatten. Läse die
Erstattung das Konto, ginge sie an den neuen und träfe dort nichts oder eine fremde Transaktion.

**Backfill:** `NULL` heisst „der einzige registrierte Anbieter". Wer nur Stripe fährt, muss nichts
nachtragen. Wer umstellt, setzt die Bestandszeilen vorher explizit:
`UPDATE TenantSales SET Provider = 'stripe' WHERE Provider IS NULL;` — sonst entscheidet die Weiche
später anhand dessen, was gerade registriert ist.

### 69.3 Registrierung

Genau **ein** Anbieter registriert → wird automatisch genommen. **Mehrere** → jeder muss sich benennen,
sonst ist es ein Fehler und kein Zufallsentscheid. `AddStripePayments()` ruft die Weiche inzwischen
selbst; `AddPayrexxPayments()` und `AddWalleePayments()` stellen sich daneben.

> Bis zu diesem Stand meldete **Stripe sich nicht an der Weiche an**, sondern registrierte
> `ITenantSaleService` direkt. `AddStripePayments` + `AddPayrexxPayments` zusammen hätte Stripes Dienst
> verdrängt, ohne ihn zu kennen: jeder Verkauf mit Provider `stripe` wäre als unbekannter Anbieter
> abgewiesen worden.

### 69.4 Was die drei können — und was nicht

| | Achse A Abo | Portal | Achse B Verkauf | Achse B Konto | Provision |
|---|---|---|---|---|---|
| Stripe | ✓ | ✓ | ✓ | ✓ | **wird einbehalten** |
| Payrexx | ✓ | kein API-Weg | ✓ | ✓ | nur Buchgrösse |
| wallee | ✓ | **gibt es nicht** | ✓ | **kein Marktplatz** | nur Buchgrösse |

**Nur Stripe zieht die Provision wirklich ein.** Bei den anderen entsteht die Marge aus der Differenz
der Konditionen oder muss getrennt verrechnet werden — beide Dienste melden das zur Laufzeit, damit es
nicht stillschweigend in die Buchhaltung läuft.

### 69.5 Webhooks — je Anbieter ein eigener Weg

Die **Buchung** ist neutral (`TenantSaleWebhookSink` im Billing-Kern): nur einmal freigeben, einen
bezahlten Verkauf nie zurücknehmen, eine Erstattung nicht doppelt zählen. Das **Auspacken** ist es nicht:

- **Payrexx:** `X-Webhook-Signature` ist ein kleingeschriebener **Hex**-HMAC-SHA256 über den rohen Rumpf,
  Schlüssel als UTF-8-Text — nicht Base64, in keiner Richtung. Zwei Rumpfformate (JSON und
  `transaction[...]`), im Portal einstellbar; beide werden gelesen. **Eine Erstattung ist dort eine
  eigene Transaktion mit eigener UUID** — wer die blind als `ProviderChargeId` speichert, richtet die
  nächste Erstattung gegen die vorige.
- **wallee:** ECDSA statt gemeinsamem Geheimnis; es gibt deshalb **kein** `WebhookSecret`, nur
  `VerifyWebhookSignatures`. **Zwei Listener nötig** (Transaction *und* Refund) — ohne den zweiten kommen
  im Portal ausgelöste Erstattungen nie an. Nur `FULFILL`/`COMPLETED` sind bezahlt, `AUTHORIZED` nicht.
- **Stripe** läuft durch dieselbe Senke; dort bleibt nur, was wirklich Stripe gehört: die Kontoprüfung,
  das Nachlesen der Session und die Provision.

**Alle Endpunkte lehnen im Fehlerfall ab, statt zu bestätigen.** Jeder Anbieter wiederholt dann; eine
angenommene und verworfene Meldung wäre endgültig weg.

### 69.6 Checkliste

- [ ] `GlobalSettings.SettingsKey` umbenennen (Schritt 1)
- [ ] JSON umbauen: sechs Felder nach `"Stripe"` (Schritt 2) — **sonst stille leere Geheimnisse**
- [ ] `Features.FeatureName` + `PlanFeatures.FeatureKey` umbenennen (Schritt 3) — **sonst Modul für alle aus**
- [ ] `Provider`-Spalten an `TenantPaymentAccounts` und `TenantSales`
- [ ] Bestandszeilen auf den bisherigen Anbieter setzen, wenn ihr umstellt
- [ ] je genutztem Anbieter: Endpunkt einhängen und **beim Anbieter hinterlegen**
- [ ] bei wallee: **zwei** Listener
- [ ] im Testmodus verifizieren

---

## 70. Kassieren am Zahlungsterminal (Achse C) — **Pflicht-Migration (1 Tabelle, 1 Spalte), wenn ihr `IPaymentsContext` implementiert**

Neu ist eine dritte Achse: der Kunde steht **vor dem Mandanten** und zahlt am Gerät. Achse B endet in
einer URL für den Kunden — ein Terminal dagegen will einen Befehl und meldet asynchron zurück.

**`IPaymentsContext` hat ein DbSet mehr. Das ist breaking für jeden, der den Vertrag implementiert — auch
für Test-Attrappen.** Wer Achse C nicht nutzt, hat eine leere Tabelle; den Vertrag gar nicht zu
implementieren ist weiterhin möglich, dann entfällt Achse B mit.

### 70.1 Die Migration

```sql
CREATE TABLE TenantPaymentTerminals (
    TenantPaymentTerminalId int IDENTITY(1,1) NOT NULL PRIMARY KEY,
    TenantId                int            NOT NULL,
    Provider                nvarchar(64)   NOT NULL,
    ProviderTerminalId      nvarchar(256)  NOT NULL,
    Route                   nvarchar(256)  NULL,
    DisplayName             nvarchar(128)  NOT NULL,
    ConfigurationJson       nvarchar(max)  NULL,
    Enabled                 bit            NOT NULL DEFAULT 1,
    Created                 datetime2      NOT NULL,
    Updated                 datetime2      NOT NULL,
    LastSeenUtc             datetime2      NULL
);
CREATE UNIQUE INDEX IX_UniqueProviderTerminal ON TenantPaymentTerminals (Provider, ProviderTerminalId);
CREATE INDEX IX_TenantPaymentTerminal_Tenant ON TenantPaymentTerminals (TenantId);

ALTER TABLE TenantSales ADD TenantPaymentTerminalId int NULL;
```

Ein Terminalverkauf **ist** ein `TenantSale` — derselbe Vorgang, nur mit einem anderen Auslöser, gebucht
über dieselbe Senke wie ein Webhook. Die Spalte sagt bloss, an welchem Gerät er entstand.

**Drei Spalten statt einem JSON**, und das mit Absicht: `ProviderTerminalId` (wie das Gerät beim Anbieter
heisst) und `Route` (wo es steht — beim Agenten der Dienstname) sind eigene Spalten, weil die
Zugehörigkeitsprüfung über die Kennung läuft, der Unique-Index eine Doppelregistrierung verhindert und
„Gerät xy ist offline" in einer Fehlersuche auffindbar sein muss.

### 70.2 Die Betriebsregel, die alles trägt: `Unknown` ist kein Luxus

`TerminalPaymentState` hat einen Zustand **`Unknown`**, und das ist der Grund, warum es kein `bool` ist.
Alle drei Anbieter haben dafür eine Vorkehrung, weil alle drei dasselbe Problem haben:

- **Stripe:** `terminal_reader_timeout` kann ausdrücklich **falsch negativ** sein — der Fehler kommt
  zurück, das Gerät hat den Befehl bekommen.
- **wallee:** `trxSyncNumber` gegen Doppelbelastung bei Kommunikationsfehlern.
- **Payrexx:** führt `UNKNOWN` selbst als Status, neben `UNDERPAID` (Geld geflossen, aber zu wenig).

**Für euch heisst das:** wirft der Start eine Ausnahme, wird **nie** auf `Failed` gebucht. Keine Antwort
heisst nicht „nichts passiert". Der Verkauf bleibt offen, und Nachfragen ist bei `Unknown` genauso
richtig wie bei `InProgress`. Wer hier auf „Fehler = kein Geld" abkürzt, baut die Doppelbelastung ein.

### 70.3 Die vier Wege

| Weg | Womit | Grenzen |
|---|---|---|
| `stripe` | PaymentIntent (`card_present`) + `process_payment_intent` | **nicht jedes Gerät kann server-driven**: WisePOS E, S700/S710, Verifone ja — der **WisePad 3 verlangt ein SDK, das es für .NET nicht gibt** |
| `wallee` | `PostPaymentTerminalsIdPerformTransaction` | kein Abbruch am Gerät; nur `VoidOnline` versuchen |
| `payrexx` | ECR über die Cloud, Gerät per Seriennummer + Pairing-OTP | **kein lokaler Weg**; `payment/refund` kann NexGo nicht |
| `agent` | reicht an `ITerminalDevice` durch (eure Kasse) | nur der Vertrag `ITerminalAgentLocator`, **keine mitgelieferte Umsetzung** |

Der Weg steht am **Gerät**, nicht am Konto.

### 70.4 Was ihr beim Agenten-Weg wissen müsst

> **Überholt durch §72:** die Einstellungen der Geräte liegen inzwischen beim Agenten und reisen nicht
> mehr mit jedem Aufruf. Was hier über Dienstname und Vertrauensgrenze steht, gilt weiter.

**Der Agent hält nichts.** `TerminalTarget` (Kennung + `ConfigurationJson`) reist bei **jedem** Aufruf
mit — auch beim Nachfragen und Abbrechen. Das ist Absicht: ausgerechnet das Nachfragen (der Weg
herauszufinden, ob die Karte belastet wurde) hätte sonst eine zweite Pflegestelle vorausgesetzt.
Plugins schaltet ihr über das Web ein und aus, die Einstellungen sitzen im Web.

**Festlegung: der Dienstname ist der `ClientKey` der ClientApp.** Ein Agent meldet sich am ServiceHub
unter diesem Schlüssel an. Grund: `UQ_ClientAppKey` gilt **systemweit** — ein Anzeigename täte es nicht,
„Kasse 1" gibt es oft, und der Verteiler hat einen flachen Namensraum mit einem Gewinner.

**Die Kasse schickt immer euren Schlüssel, nie die Anbieter-Kennung.** Käme die aus der Anfrage, liesse
sich auf einem fremden Gerät kassieren.

Nebenwirkung, die ihr kennen solltet: die Vertrauensgrenze ist damit vollständig der Kanal zum Agenten —
er kennt kein „meine Geräte".

### 70.5 Was beim Host noch fehlt

> **Überholt durch §74:** die Texte `Terminals_*` liefert das Toolkit mit, und
> `AddMudBlazorTerminalViews` registriert den Anbieter für `RemoteObjects` selbst
> (`RemoteObjectTerminalChoiceProvider`). Einschalten lässt sich alles über die WebParts.

Ursprünglich stand hier: **`ITerminalChoiceProvider` für `RemoteObjects`** (die Auswahlliste „welches
Objekt auf diesem Dienst", nach Vertrag `typeof(ITerminalDevice)` gefiltert) und die **Sprachressourcen
`Terminals_*`** seien Sache des Hosts. Beides ist nicht mehr so. Einen eigenen Anbieter für
`RemoteObjects` entfernt ihr — der zuerst registrierte gewinnt, und das ist der mitgelieferte.

Die Geräte-Verwaltung selbst (`/Account/Manage/Payments/Terminals`) und der Assistent „Gerät
hinzufügen" liegen im Toolkit, nicht bei euch.

### 70.6 Checkliste

- [ ] Tabelle `TenantPaymentTerminals` + Spalte `TenantSales.TenantPaymentTerminalId`
- [ ] `IPaymentsContext`-Implementierung um das DbSet ergänzen — **auch Test-Attrappen**
- [ ] Terminal-Ansichten und Wege einschalten (§74)
- [ ] **gegen ein echtes Gerät prüfen** — nichts davon ist je an einem gelaufen
- [ ] im eigenen Code: eine ausbleibende Antwort **nie** als „nicht bezahlt" buchen

---

## 71. Die Handler prüfen ihre Rechte selbst — **kein Schema-Change, aber ein geänderter Vertrag und vergebene Rechte**

Die Handler hinter den Abo- und Zahlungsmasken boten `Can…`-Mitglieder an — benutzt hat sie **nur die
Maske**. Die Methoden selbst prüften nichts. Da diese Handler im DI liegen und von jeder Komponente aus
erreichbar sind, hielt die Absicherung genau so lange, bis jemand einen zweiten Aufrufer schreibt.

Der schwerste Fall: `PaymentsHandler.RefreshAccountAsync(int tenantId)` nahm den Mandanten **vom
Aufrufer** statt aus dem Sicherheitsbereich. Eine geratene Id genügte, um das Konto eines fremden
Mandanten anzufassen. Die allgemeine Regel daraus, auch für euren eigenen Code:

> **Wo eine Methode eine Mandanten-Id als Parameter nimmt, ist die Zugehörigkeitsprüfung der
> Dienstschicht wirkungslos** — die prüft ja genau diese übergebene Id. Solche Überladungen brauchen das
> Plattformrecht, nicht das des Mandanten.

Ebenso prüfte in der Geräte-Verwaltung der Weg, der **das Gerät befragt**, nichts — und die Adresse dafür
kommt aus der übergebenen Konfiguration. Jeder angemeldete Benutzer konnte die Anwendung so eine
Verbindung zu einem frei gewählten Ziel aufbauen lassen.

### 71.1 Breaking: `IBillingHandler.CanAdminister` ist entfallen

An seiner Stelle stehen `CanView(BillingArea)` und `CanWrite(BillingArea)` mit
`enum BillingArea { Plans, AddOns, Subscriptions }`. Wer den alten Namen ruft, muss umstellen.

Ein Aufzählungstyp statt sechs Methoden, damit ein siebter Bereich mit einem Wert und einem Zweig
auskommt statt mit zwei weiteren Methoden im Vertrag.

Ausserdem nimmt der Konstruktor von `PaymentsHandler<TContext, TTenant>` zusätzlich
`IEnumerable<IPaymentFeatureGate>`. Über DI löst sich das von selbst auf — betroffen ist nur, wer die
Klasse von Hand instanziert.

### 71.2 Die `Billing.*`-Rechte gelten jetzt wirklich — ihr müsst sie vergeben

Bis hierher waren sie **tote Buchstaben**: die sechs Namen standen in drei `SecureView`-Attributen und
sonst nirgends. Sie liessen auf die Seite, und dahinter fragte jede Maske `CanAdminister`, das
ausschliesslich `Sysadmin` prüft. Wer `Billing.Plans.Write` hatte, sah die Seite und darauf eine
Warnung. Der View/Write-Unterschied war zusätzlich dekorativ — beide Namen standen in derselben
ODER-Liste.

| Recht | Was es jetzt öffnet |
|---|---|
| `Billing.Plans.View` | die Planliste inklusive **zurückgezogener** Pläne (Autoring-Daten) |
| `Billing.Plans.Write` | Pläne anlegen, ändern, zum Zahlungsanbieter schieben; dazu der Feature-Katalog |
| `Billing.AddOns.View` / `.Write` | dasselbe für Zusatzleistungen |
| `Billing.Subscriptions.View` | die Abos **aller** Mandanten |
| `Billing.Subscriptions.Write` | keine eigene Wirkung — die Liste ist nur lesend; zählt als Lesen mit |

**Schreiben schliesst Lesen ein.** `Sysadmin` ist in jeder Liste — sonst müsste die Plattform sich selbst
Rechte erteilen, bevor sie den ersten Plan anlegen kann. **`TenantAdmin` bewusst nicht:** der Katalog,
aus dem alle Mandanten buchen, gehört keinem einzelnen von ihnen.

> **Für euch ändert sich nichts, solange eure Katalogpflege über `Sysadmin` läuft** — das ist der
> bisherige Zustand und er funktioniert unverändert. Wollt ihr die feinere Vergabe nutzen, weist die
> Rechte einer Rolle oder einem `PermissionSet` zu; die Namen entstehen über die Auto-Registrierung beim
> ersten Aufruf der Seiten.

Unberührt bleibt `/Account/Manage/Subscription`: die Kundenseite steht auf `ManageSubscription` und setzt
als einzige Selbstbedienungsseite **kein** Feature voraus — sie ist der Weg, auf dem ein Mandant
überhaupt erst bucht. Ein Feature-Gate davor wäre ein Henne-Ei-Problem.

### 71.3 Eine Nebenwirkung, die ihr spüren könnt

Ein Host **ohne** registriertes `IPaymentFeatureGate` bekommt jetzt auch die **Anzeige** zu, nicht mehr
nur die Verkäufe. Das ist die dokumentierte fail-closed-Richtung von `AddPaymentFeatureGate` (§57.6) —
neu ist bloss, dass sie früher greift. Wer die Registrierung hat, merkt nichts.

Die Rechte-Absage ist ein eigener Fehlercode (`Payments_Error_NotPermitted`) und **keine
Anbieterstörung**: wer sie als solche ausgibt, schickt die Fehlersuche zum Anbieter, während in Wahrheit
eine Berechtigung fehlt. Die Übersetzungen liegen im Toolkit bei.

### 71.4 Checkliste

- [ ] eigene Aufrufe von `IBillingHandler.CanAdminister` auf `CanView`/`CanWrite(BillingArea)` umstellen
- [ ] `PaymentsHandler` von Hand instanziert? Konstruktor-Argument ergänzen
- [ ] `IPaymentFeatureGate` registriert? (sonst ist die Zahlungsmaske jetzt zu)
- [ ] `Billing.*`-Rechte vergeben, **falls** ihr die Katalogpflege nicht über `Sysadmin` fahrt
- [ ] im eigenen Code: Methoden, die eine Mandanten-Id **als Parameter** nehmen, brauchen eine eigene
      Rechteprüfung — die Dienstschicht kann sie nicht liefern

---

## 72. Geräte am Agenten: das Web wählt, der Agent hält die Einstellungen — **Pflicht: 2 Spalten; opt-in: 1 Tabelle; breaking für Agent-Terminals**

Anstoss: `docs/ISSUE-MiniStore-AgentServiceActivation.md`, Plan: `docs/Plan-Agent-ServiceActivation.md`.

Bisher konnte nur ein Zahlterminal am Agenten hängen, und dessen Einstellungen reisten mit jedem Aufruf
(§70.4). Jetzt gilt für **alle** Geräte am Agenten (Bondrucker, Schublade, Terminal):

- **Die Konstruktion bleibt im Agenten.** Seine Geräte sind Bereichs-Plugins in seiner lokalen
  Konfiguration; das Web sieht nie eine Konstruktionszeile.
- **Der Agent sagt, was er anbietet** — über einen Katalog (`IAgentObjectCatalog`) unter dem Objektnamen
  `AgentCatalog` (oder dem, der am ClientApp-Template steht). Der Katalog **baut kein Gerät**: Aufzählen
  und Beschreiben laufen über den Typ.
- **Das Web wählt** je Kasse und Rolle ein Gerät aus (`ClientAppServiceBinding`) und richtet es ein.
- **Die Einstellungen liegen beim Agenten**, in seinen nativen Einstellungen unter
  `ITVenture:AgentServices:Devices:<Name>`. Das Gerät bekommt sie im Konstruktor. Die Aufrufe tragen danach nur
  noch das Was. **Wird der Laden-PC neu aufgesetzt, wird neu eingerichtet** — einen Spiegel im Web gibt es
  bewusst nicht.

### 72.1 Pflicht für alle mit Sicherheitskontext: zwei nullbare Spalten

Gilt auch, wenn ihr keinen Agenten habt — die Spalten stehen an `ClientApp` und `ClientAppTemplate`.
Keine neue Entität am Sicherheitskontext, die Vertrauens-Einträge (§67) bleiben gültig.

SQL Server:

```sql
ALTER TABLE [ClientAppTemplates] ADD [CatalogObjectName] nvarchar(128) NULL;
ALTER TABLE [ClientApps]         ADD [LastSeenUtc]       datetime2      NULL;
```

PostgreSQL:

```sql
ALTER TABLE "ClientAppTemplates" ADD "CatalogObjectName" character varying(128) NULL;
ALTER TABLE "ClientApps"         ADD "LastSeenUtc"       timestamp with time zone NULL;
```

`CatalogObjectName` reist im Konfigurations-Austausch mit dem Template mit. Ein leerer Wert in einer
Import-Datei **löscht nichts** (ältere Exporte kennen das Feld nicht). Gepflegt wird er in der
Template-Maske („Agent catalog object", leer = Standard).

### 72.2 Breaking — Compile-Fehler, mechanisch zu beheben

| Alt | Neu |
|---|---|
| `TerminalSettingKind` | `SettingKind` (`ITVComponents.AgentServices.Abstractions`), gleiche Werte |
| `TerminalSettingChoice` | `SettingChoice` (dito) |
| `TerminalSettingDescriptor` (eigene Klasse) | erbt jetzt von `SettingDescriptor`; nur `StoredIn` steht noch dort |
| `ITerminalDevice.DescribeSettingsAsync` | **entfällt** — das Gerät deklariert `IHasDeviceSettings<TSettings>` |
| `ITerminalPaymentService.DescribeDeviceSettingsAsync(string? json)` | `(TerminalDefinition draft)`, dazu `GetDeviceSettingsAsync`, `GetDeviceChoicesAsync`, `ApplyDeviceSettingsAsync` — gleich in `ITerminalProviderCatalog` und `ITerminalsHandler` |
| `AgentTerminalPaymentService(…, ITerminalAgentLocator)` | zusätzlich `IAgentConnector` |
| `TerminalFieldProjection` (BillingViews) | reicht an `SettingFieldProjection` (Blazor-Toolkit) weiter; Parameter sind jetzt `SettingDescriptor` |
| `ISecurityContext.ClientApps` / `.ClientAppTemplates` | stehen jetzt in `IClientAppContext<TClientApp, TClientAppTemplate>`, den `ISecurityContext` erbt — wer über `ISecurityContext` zugreift, merkt nichts |

Wer `ITerminalPaymentService` oder `ITerminalProviderCatalog` selbst implementiert (auch Test-Attrappen):
die vier Geräte-Methoden nachziehen. Wer von `TerminalPaymentServiceBase` erbt, bekommt sie geschenkt.

### 72.3 Breaking für Agent-Zahlterminals: die Einstellungen ziehen um

Auf dem Agenten-Weg wird `ConfigurationJson` **nicht mehr an das Gerät geschickt**. Dort steht nur noch,
was das Web braucht (`objectName`); `TerminalTarget.ConfigurationJson` bleibt leer.

**Für jedes bestehende Agent-Terminal einmal:** in der Geräte-Verwaltung öffnen, Schritt „Gerät" prüfen,
speichern — damit gehen die Werte an den Agenten. Die alten Geräte-Werte in `ConfigurationJson` dürfen
stehen bleiben, gelesen werden sie nicht mehr.

Das mitgelieferte `WalleeLtiTerminalDevice` hat jetzt einen Konstruktor-Parameter. Agent-Konfiguration:

```json
{ "Name": "walleeTerminal", "LoadType": "Scope", "DisplayName": "wallee an der Theke",
  "ConstructionString": "[ITVComponents.WebCoreToolkit.Billing.Terminals.dll]<ITVComponents.WebCoreToolkit.Billing.Terminals.WalleeLti.WalleeLtiTerminalDevice>$DeviceSettings" }
```

> **Achtung, Schreibweise:** Konstruktor-Parameter stehen **ohne Klammern** direkt hinter `>`, durch
> Kommas getrennt. `<Typ>($DeviceSettings)` wird zu einem Parameter mit dem unbekannten Kennzeichen `(` —
> der kam bisher **still als `null`** an. Das wird jetzt als Warnung protokolliert, am Verhalten ändert
> sich nichts.

§70.4 („der Agent hält nichts") gilt damit nicht mehr für die Einstellungen der Geräte — nur noch für die
Buchführung, die weiterhin am Server liegt.

### 72.4 Am Agenten

Paket `ITVComponents.AgentServices`. Den Katalog als Plugin laden und am Dienst-Verteiler bereitstellen;
er schaltet zugleich `$DeviceSettings` frei:

```json
{ "Name": "AgentCatalog",
  "ConstructionString": "[ITVComponents.AgentServices.dll]<ITVComponents.AgentServices.PluginAgentObjectCatalog>$factory" }
```

`$factory` verlangt `PluginFactory.AllowFactoryParameter = true`.

**Die Benutzerdatei registrieren** — beim Start, vor dem ersten Lesen der Einstellungen:

```csharp
NativeSettings.AddUserSettings(Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "<Firma>", "<App>", "appsettings.json"));
```

Das ersetzt ein eigenes `NativeSettings.Builder.AddJsonFile(…, reloadOnChange: true)` und merkt sich die
Datei (`NativeSettings.UserSettingsFile`). Dorthin schreibt der Katalog mit `JsonUserSettings`; gelesen wird
über `NativeSettings.GetSection` aus **allen** Quellen — ein Gerät lässt sich also auch von Hand in der
`appsettings.json` des Agenten vorbelegen:

```json
{ "ITVenture": { "AgentServices": { "Devices": {
    "epson": { "printerName": "EPSON TM-T20III", "columns": 48 } } } } }
```

> **Liegt die Datei dort, wo mehr Konten schreiben dürfen als die Anwendung selbst** (z.B. `ProgramData`), auf
> die Geräte beschränken: `NativeSettings.AddUserSettings(file, NativeDeviceSettingsStore.SectionPath)`. Sonst
> übersteuert jedes dieser Konten auch `ITVenture:AssemblyResolving` für den Agenten des nächsten (§123).

Ohne registrierte Benutzerdatei lehnt der Katalog jedes Einrichten mit einer Meldung ab. Ein Gerätename mit
`:` wird abgelehnt — er wäre in der Konfiguration ein weiterer Abschnitt.

> **Wer selbst mit `JsonUserSettings` in dieselbe Datei schreibt:** eine Instanz, die lange lebt, schreibt
> beim `Save()` den Stand zurück, den sie beim Laden gelesen hat — und überschreibt damit, was der Katalog
> seither abgelegt hat. Vor dem Schreiben neu laden (`JsonUserSettings.LoadFrom`), wie es der Katalog tut.

`JsonUserSettings` selbst wurde dabei repariert: `GetSubSection` / `GetSubSection<T>` scheiterten an einem
Abschnitt, der **schon in der Datei** stand (`GetValue<T>` kann nur einfache Werte), und ein zweites `Save()`
auf derselben Instanz an bereits eingehängten Knoten. Neu ist `SetSubSection(name, value)`.

Ein Gerät mit Einstellungen:

```csharp
public sealed class EscPosPrinterSettings
{
    [DeviceSetting("Drucker", Required = true, ChoiceSource = "windowsPrinters")] public string PrinterName { get; set; } = "";
    [DeviceSetting("Papierbreite (Zeichen)")]                                     public int Columns { get; set; } = 42;
}

public class EscPosPrinter : IReceiptPrinter, IHasDeviceSettings<EscPosPrinterSettings>, IPlugin
{
    public EscPosPrinter(EscPosPrinterSettings settings) { … }
}
```

Konstruktionszeile `…<EscPosPrinter>$DeviceSettings`. Was kein `[DeviceSetting]` trägt, ist kein Feld
und lässt sich vom Web nicht setzen — ein unbekannter Schlüssel wird abgelehnt. Auswahlwerte, die nur der
Laden-PC kennt (installierte Drucker, Ports), liefert ein **eigenes** Plugin, das `IDeviceChoiceProvider`
implementiert, unter dem Namen aus `ChoiceSource`. Das Gerät selbst ist **nie** seine eigene Quelle.
Diese Anbieter liefert ihr; das Toolkit bleibt plattformneutral.

`PluginConfigurationItem.DisplayName` ist neu und optional — so heisst das Gerät in der Auswahl im Web.
Ein lokal abgeschaltetes Plugin (`Disabled`) erscheint gar nicht erst im Katalog.

### 72.5 Im Web — opt-in, eine Tabelle

Paket `ITVComponents.WebCoreToolkit.EntityFramework.AgentServices` (+ `…Blazor.MudBlazor.AgentServiceViews`
für die Maske). Euer Kontext implementiert zusätzlich
`IAgentServiceContext<TTenant, …, TTrustConfig, TClientApp, TClientAppTemplate>` (= `IBaseTenantContext` +
`IClientAppContext` + `DbSet<ClientAppServiceBinding> ClientAppServiceBindings`) und ruft im
`OnModelCreating` **`modelBuilder.ConfigureAgentServices<TTenant, TClientApp>()`** auf.

SQL Server:

```sql
CREATE TABLE [ClientAppServiceBindings] (
    [ClientAppServiceBindingId] int IDENTITY(1,1) NOT NULL,
    [TenantId]                  int           NOT NULL,
    [ClientAppId]               int           NOT NULL,
    [Slot]                      nvarchar(64)  NOT NULL,
    [ObjectName]                nvarchar(128) NOT NULL,
    [Enabled]                   bit           NOT NULL,
    CONSTRAINT [PK_ClientAppServiceBindings] PRIMARY KEY ([ClientAppServiceBindingId]),
    CONSTRAINT [FK_ClientAppServiceBindings_ClientApps_ClientAppId] FOREIGN KEY ([ClientAppId])
        REFERENCES [ClientApps] ([ClientAppId]) ON DELETE CASCADE,
    CONSTRAINT [FK_ClientAppServiceBindings_Tenants_TenantId] FOREIGN KEY ([TenantId])
        REFERENCES [Tenants] ([TenantId])
);
CREATE UNIQUE INDEX [UQ_ClientAppServiceBinding_Slot] ON [ClientAppServiceBindings] ([ClientAppId], [Slot]);
CREATE INDEX [IX_ClientAppServiceBinding_Tenant] ON [ClientAppServiceBindings] ([TenantId]);
```

PostgreSQL:

```sql
CREATE TABLE "ClientAppServiceBindings" (
    "ClientAppServiceBindingId" integer GENERATED BY DEFAULT AS IDENTITY,
    "TenantId"                  integer                NOT NULL,
    "ClientAppId"               integer                NOT NULL,
    "Slot"                      character varying(64)  NOT NULL,
    "ObjectName"                character varying(128) NOT NULL,
    "Enabled"                   boolean                NOT NULL,
    CONSTRAINT "PK_ClientAppServiceBindings" PRIMARY KEY ("ClientAppServiceBindingId"),
    CONSTRAINT "FK_ClientAppServiceBindings_ClientApps_ClientAppId" FOREIGN KEY ("ClientAppId")
        REFERENCES "ClientApps" ("ClientAppId") ON DELETE CASCADE,
    CONSTRAINT "FK_ClientAppServiceBindings_Tenants_TenantId" FOREIGN KEY ("TenantId")
        REFERENCES "Tenants" ("TenantId")
);
CREATE UNIQUE INDEX "UQ_ClientAppServiceBinding_Slot" ON "ClientAppServiceBindings" ("ClientAppId", "Slot");
CREATE INDEX "IX_ClientAppServiceBinding_Tenant" ON "ClientAppServiceBindings" ("TenantId");
```

Der Mandanten-Fremdschlüssel ist **ohne** Kaskade: sonst gäbe es zwei Löschpfade (Mandant → ClientApp →
Bindung und Mandant → Bindung), und SQL Server lehnt die Tabelle ab. Tabellen- und Schlüsselnamen der
Mandanten- und ClientApp-Tabelle vor dem Ausführen gegen euer Schema prüfen.

Registrierung (das WebPart tut das von selbst, sobald euer Kontext `IAgentServiceBindingContext` trägt):

```csharp
services.AddAgentServices<TContext, TClientApp, TClientAppTemplate>();
services.AddAgentServiceSlot<IReceiptPrinter>("receiptPrinter", "Bondrucker")
        .AddAgentServiceSlot<ICashDrawer>("cashDrawer", "Schublade");
services.AddSingleton<IAgentClientFactory, EuerAgentClientFactory>();
```

**`IAgentClientFactory` stellt ihr:** sie liefert zu einem Dienstnamen (dem `ClientKey`) den
`IBaseClient`, über den eure Anwendung den Dienst-Verteiler erreicht. Ohne sie meldet jede Auflösung
„not configured" — laut, nicht still.

Die Fachaufrufe gehen über `IAgentServiceResolver.GetAsync<IReceiptPrinter>(clientAppId, "receiptPrinter")`.
Jeder Abbruchgrund hat einen eigenen Status (`NotBound`, `Disabled`, `Unreachable`, …) — „kein Drucker
eingerichtet" ist ein anderer Fehler als „Kasse aus".

Die Rollen einer Kasse und die Einstellungen ihrer Geräte pflegt der neue Reiter **„Geräte"** in der
Detailzeile von *Connectivity → ClientApps* (Rechte `Apps.View` / `Apps.Write`, wie die ClientApp-Verwaltung;
lokalisiert de/en/fr/it über `AgentServiceMessages`). Am Template steht nur der Katalogname. Weitere Reiter
lassen sich mit `AddClientAppDetailTab<TComponent>(title, titleResource)` einhängen.

### 72.6 Mitgeliefert, was bisher der Host bauen musste

- **`ITerminalAgentLocator`**: `AgentConnectorTerminalLocator` (über den `IAgentConnector`). Ein eigener
  bleibt möglich und hat dann Vorrang.
- **`ITerminalChoiceProvider` für `RemoteObjects`**: `RemoteObjectTerminalChoiceProvider`. **Einen eigenen
  Anbieter für diese Quelle entfernen** — der zuerst registrierte gewinnt, und das ist jetzt dieser.
- **`IRemoteObjectCatalog`**: `AgentRemoteObjectCatalog` fragt den Katalog des Agenten im aktiven Mandanten.
- **`LastSeenUtc`**: schreibt ein Beobachter aus den An-/Abmeldungen am Dienst-Verteiler
  (`IServiceRegistrationEvents` am `EndPointBroker`) — sofern der Verteiler im selben Prozess läuft.
  Sonst bleibt die Spalte leer; das steht beim Start im Protokoll.

Der Mandant ist bei allem **Teil der Auflösung**: eine Kasse eines anderen Mandanten gibt es für den
Connector nicht, auch wenn ihr `ClientKey` stimmt.

### 72.7 Checkliste

- [ ] 2 Spalten (`ClientAppTemplates.CatalogObjectName`, `ClientApps.LastSeenUtc`) — alle
- [ ] Compile-Fehler aus 72.2 beheben, Attrappen von `ITerminalPaymentService`/`ITerminalProviderCatalog` nachziehen
- [ ] Agent: `PluginAgentObjectCatalog` laden und bereitstellen, Geräte auf `$DeviceSettings` umstellen
- [ ] Agent-Terminals: je einmal im Assistenten speichern (72.3)
- [ ] eigenen `RemoteObjects`-Anbieter und eigenen `ITerminalAgentLocator` entfernen, sofern vorhanden
- [ ] opt-in: `IAgentServiceContext`, `ConfigureAgentServices`, Tabelle, `IAgentClientFactory`, Rollen
- [ ] **gegen einen echten Agenten prüfen** — gelaufen ist das Ganze bisher nur im Test über den
      InMemory-Verteiler

## 73. Koppeln: das Gerät sagt, was es ist — das Web wählt die Anwendung — **Pflicht: 1 Spalte neu, 2 Spalten nullbar, 1 Spalte am Vorgang; breaking am Kopplungs-Vertrag**

Bisher musste ein Agent den `ClientKey` **seiner** Client-Anwendung kennen, bevor er koppeln konnte (§65.8,
Schritt 5). Bei einer Anwendung je Kasse hiess das: Anwendung im Web anlegen, Schlüssel abschreiben, auf dem
Laden-PC eintragen — und wer zweimal denselben einträgt, hat zwei Kassen an einer Anwendung. Jetzt gilt:

- **Das Gerät sagt nur, was es ist**: `POST /DevicePairing/start` mit `{ typeKey, deviceLabel }`. Der
  `typeKey` ist ein neuer, fester Schlüssel am ClientApp-Template (z. B. `pos-agent`).
- **Wer bestätigt, wählt die Anwendung** (`/Connectivity/DevicePairing`): angeboten werden die Anwendungen
  dieses Templates im eigenen Mandanten — oder, mit `Apps.Write`, gleich eine **neue** samt Rechtebündeln.
- **Höchstens eine aktive Instanz je Anwendung.** Hängt schon ein anderes Gerät daran, wird abgewiesen; es
  muss zuerst unter *Client-Anwendungen → Verbundene Instanzen* widerrufen werden. Dasselbe Gerät (gleicher
  `deviceLabel`) erneut zu koppeln ersetzt wie bisher seinen Zugang.
- **Der Agent bekommt den `ClientKey` mit dem Schlüssel**: `PairingResult.ClientKey`. Er merkt sich beides und
  meldet sich mit dem `ClientKey` am Dienst-Verteiler an — auf dem Laden-PC wird nichts mehr eingetragen.
- `start` mit `clientKey` geht weiter; die Anwendung ist dann festgelegt und lässt sich beim Bestätigen
  nicht umbiegen.

**Warum eine Instanz:** der Agent meldet sich unter dem `ClientKey` der Anwendung am Hub an, und der nimmt je
Dienstname genau eine Anmeldung. Die Geräte-Rollen (§72) hängen an der Anwendung, nicht an der Instanz. Eine
zweite Kasse an derselben Anwendung würde am Hub abgewiesen — oder, wenn die erste gerade nicht verbunden ist,
mit deren Geräten arbeiten. **Für mehrere Kassen also mehrere Client-Anwendungen desselben Templates.**

An der Anmeldung ändert sich nichts: `X-Api-Key` = `<ClientKey>.<Label>.<Geheimnis>`, erzeugt beim Abholen,
gespeichert nur als Hash.

### 73.1 Pflicht für alle mit Sicherheitskontext

`ClientAppTemplates` bekommt den Typ-Schlüssel, `DevicePairings` kennt die Anwendung erst beim Bestätigen.
Keine neue Entität am Sicherheitskontext — die Vertrauens-Einträge (§67) bleiben gültig.

SQL Server:

```sql
ALTER TABLE [ClientAppTemplates] ADD [TypeKey] nvarchar(64) NULL;
CREATE UNIQUE INDEX [UQ_ClientAppTemplateTypeKey] ON [ClientAppTemplates] ([TypeKey]) WHERE [TypeKey] IS NOT NULL;

-- Offene Vorgaenge haben noch keine Anwendung (und damit keinen Mandanten). SQL Server aendert die
-- Nullbarkeit nicht, solange Index und Fremdschluessel an der Spalte haengen - also abbauen, aendern,
-- unveraendert wieder aufbauen (Namen wie in 65.3).
DROP INDEX [IX_DevicePairings_TenantId] ON [DevicePairings];
DROP INDEX [IX_DevicePairings_ClientAppId] ON [DevicePairings];
ALTER TABLE [DevicePairings] DROP CONSTRAINT [FK_DevicePairings_Tenants_TenantId];
ALTER TABLE [DevicePairings] DROP CONSTRAINT [FK_DevicePairings_ClientApps_ClientAppId];

ALTER TABLE [DevicePairings] ALTER COLUMN [TenantId] int NULL;
ALTER TABLE [DevicePairings] ALTER COLUMN [ClientAppId] int NULL;

-- Mandant OHNE Kaskade (die Vorgaenge gehen ueber ClientApps mit; zwei Pfade = Fehler 1785),
-- Anwendung MIT Kaskade (sonst scheitert das Loeschen jeder je gekoppelten Anwendung)
ALTER TABLE [DevicePairings] ADD CONSTRAINT [FK_DevicePairings_Tenants_TenantId] FOREIGN KEY ([TenantId])
    REFERENCES [Tenants] ([TenantId]);
ALTER TABLE [DevicePairings] ADD CONSTRAINT [FK_DevicePairings_ClientApps_ClientAppId] FOREIGN KEY ([ClientAppId])
    REFERENCES [ClientApps] ([ClientAppId]) ON DELETE CASCADE;
CREATE INDEX [IX_DevicePairings_TenantId] ON [DevicePairings] ([TenantId]);
CREATE INDEX [IX_DevicePairings_ClientAppId] ON [DevicePairings] ([ClientAppId]);

ALTER TABLE [DevicePairings] ADD [ClientAppTemplateId] int NULL;
CREATE INDEX [IX_DevicePairings_ClientAppTemplateId] ON [DevicePairings] ([ClientAppTemplateId]);
-- SET NULL: ein Template zu loeschen darf nicht an einem abgelaufenen Vorgang scheitern
ALTER TABLE [DevicePairings] ADD CONSTRAINT [FK_DevicePairings_ClientAppTemplates_ClientAppTemplateId]
    FOREIGN KEY ([ClientAppTemplateId]) REFERENCES [ClientAppTemplates] ([ClientAppTemplateId]) ON DELETE SET NULL;
```

> Habt ihr die Tabelle nicht mit dem SQL aus §65.3 angelegt, heissen Index und Fremdschlüssel womöglich
> anders — `sp_helpindex 'DevicePairings'` und `sp_fkeys @fktable_name = 'DevicePairings'` zeigen die Namen.

PostgreSQL:

```sql
ALTER TABLE "ClientAppTemplates" ADD "TypeKey" character varying(64) NULL;
CREATE UNIQUE INDEX "UQ_ClientAppTemplateTypeKey" ON "ClientAppTemplates" ("TypeKey");

ALTER TABLE "DevicePairings" ALTER COLUMN "TenantId" DROP NOT NULL;
ALTER TABLE "DevicePairings" ALTER COLUMN "ClientAppId" DROP NOT NULL;

-- Loeschregeln wie im Modell: Mandant ohne, Anwendung mit Kaskade (siehe unten)
ALTER TABLE "DevicePairings" DROP CONSTRAINT "FK_DevicePairings_Tenants_TenantId";
ALTER TABLE "DevicePairings" ADD CONSTRAINT "FK_DevicePairings_Tenants_TenantId" FOREIGN KEY ("TenantId")
    REFERENCES "Tenants" ("TenantId");
ALTER TABLE "DevicePairings" DROP CONSTRAINT "FK_DevicePairings_ClientApps_ClientAppId";
ALTER TABLE "DevicePairings" ADD CONSTRAINT "FK_DevicePairings_ClientApps_ClientAppId" FOREIGN KEY ("ClientAppId")
    REFERENCES "ClientApps" ("ClientAppId") ON DELETE CASCADE;

ALTER TABLE "DevicePairings" ADD "ClientAppTemplateId" integer NULL;
CREATE INDEX "IX_DevicePairings_ClientAppTemplateId" ON "DevicePairings" ("ClientAppTemplateId");
ALTER TABLE "DevicePairings" ADD CONSTRAINT "FK_DevicePairings_ClientAppTemplates_ClientAppTemplateId"
    FOREIGN KEY ("ClientAppTemplateId") REFERENCES "ClientAppTemplates" ("ClientAppTemplateId") ON DELETE SET NULL;
```

**Löschregeln an `DevicePairings`** (seit 5.0.0-PRE254 ausdrücklich im Modell): `ClientAppId` **mit**
Kaskade, `TenantId` **ohne**. Mandant und Anwendung werden immer zusammen gesetzt, aus derselben Anwendung
— ein gelöschter Mandant räumt seine Vorgänge also über `ClientApps` ab. Eine zweite, direkte Kaskade wären
zwei Löschpfade von `Tenants` nach `DevicePairings`, und die weist SQL Server mit Fehler 1785 ab
(PostgreSQL nähme sie, aber beide Datenbanken sollen dasselbe Schema haben).

- **Per EF migriert mit PRE253** (EF hatte für die nun nullbaren Spalten `NO ACTION` abgeleitet): die
  nächste `migrations add` stellt `FK_DevicePairings_ClientApps_ClientAppId` wieder auf `CASCADE`, der
  Mandanten-Fremdschlüssel bleibt `NO ACTION`. Nichts von Hand.
- **Per SQL migriert:** das SQL oben setzt beide Regeln richtig. Wer §73.1 schon in der alten Fassung
  (Mandant mit `ON DELETE CASCADE`) ausgeführt hat, baut den Mandanten-Fremdschlüssel noch einmal ohne
  Kaskade auf — sonst meldet die nächste EF-Migration eine Abweichung.
- **SQL Server mit dem SQL aus §65.3 in der alten Fassung:** dort scheiterte `FK_ClientApps_Tenants_TenantId`
  an Fehler 1785; jetzt ist der Mandanten-Fremdschlüssel an `DevicePairings` ohne Kaskade.

Bestehende Vorgänge brauchen keine Nacharbeit — sie verfallen nach Minuten, und wer sie mit `clientKey`
angelegt hat, hat seine Anwendung ohnehin schon.

Der `TypeKey` wird in der Template-Maske gepflegt („Device type key", leer = Geräte dieses Templates koppeln
nur mit ihrem `ClientKey`) und reist im Konfigurations-Austausch mit. Wie beim Katalognamen **löscht ein
leerer Wert in einer Import-Datei nichts**. Wer ihn ändert, lässt ausgerollte Geräte beim nächsten Koppeln ins
Leere laufen — das steht dann als Warnung im Protokoll.

### 73.2 Vor dem Update: Anwendungen mit mehreren aktiven Instanzen finden

Die neue Regel greift **beim Koppeln**, sie räumt den Bestand nicht auf. Wer schon mehrere Geräte an einer
Anwendung hat, findet sie so (SQL Server; in PostgreSQL `now()` statt `SYSUTCDATETIME()` und Anführungszeichen
statt Klammern):

```sql
SELECT a.[ClientAppId], c.[ClientName], COUNT(*) AS [ActiveInstances]
FROM [ClientAppAccesses] a
JOIN [ClientApps] c ON c.[ClientAppId] = a.[ClientAppId]
WHERE a.[TenantUserId] IS NULL AND a.[RevokedUtc] IS NULL
  AND (a.[ExpiresUtc] IS NULL OR a.[ExpiresUtc] > SYSUTCDATETIME())
GROUP BY a.[ClientAppId], c.[ClientName]
HAVING COUNT(*) > 1;
```

Je Treffer: für jede weitere Kasse eine eigene Client-Anwendung anlegen, ihre Geräte-Rollen einrichten und die
Kasse dort neu koppeln, danach den alten Zugang widerrufen. Bis dahin bleibt alles, wie es ist — nur ein
**neues** Gerät lässt sich an eine solche Anwendung nicht mehr koppeln.

### 73.3 Breaking am Vertrag — Compile-Fehler, mechanisch

| Vorher | Jetzt |
|---|---|
| `IDevicePairingService.StartAsync(clientKey, deviceLabel, ct)` | `StartAsync(clientKey, typeKey, deviceLabel, ct)` — eins von beiden muss gesetzt sein |
| `IDevicePairingService.ConfirmAsync(userCode, ct)` | `ConfirmAsync(userCode, clientAppId, ct)` — `clientAppId` Pflicht, wenn das Gerät keine Anwendung festgelegt hat |
| `PairingPreview(Found, ClientAppName, DeviceLabel, PermissionSets)` | zusätzlich `ClientAppId`, `ClientAppTemplateId`, `TemplateName`, `Candidates` (`PairingCandidate`), `TemplatePermissionSets` — alle optional, die bisherige Konstruktion kompiliert weiter |
| `PairingResult(State, ApiKey, PollIntervalSeconds)` | zusätzlich `ClientKey` (optional) |
| `IClientAppTemplateCore` | neu `TypeKey` — eigene Attrappen nachziehen |
| `DevicePairing.TenantId` / `.ClientAppId` | `int?` |
| `DbDevicePairingService<…>` | neue Einschränkung `TClientAppTemplate : ClientAppTemplate<…>` — betrifft nur, wer davon ableitet |

Über REST: `start` nimmt zusätzlich `typeKey`, `confirm` zusätzlich `clientAppId`; die Antwort von `describe`
trägt die Auswahl. **Eine neue Anwendung anlegen gibt es nur in der Maske**, nicht als Endpunkt.

### 73.4 Am Agenten

1. **Typ-Schlüssel statt `ClientKey`**: `start` mit `{ "typeKey": "pos-agent", "deviceLabel": "<Rechnername>" }`.
   Den `typeKey` kennt der Agent fest (er weiss, was er ist); am Template muss derselbe stehen.
2. **Beim Abholen beides speichern**: `ApiKey` (für `X-Api-Key`) und `ClientKey` (für die Anmeldung am
   Dienst-Verteiler). Eine `ClientKey`-Einstellung auf dem Laden-PC entfällt.
3. **Ein fester Terminal-Name ist nicht mehr nötig**: welche Kasse es ist, sagt die Client-Anwendung. Hängt
   fachlich etwas an der Kasse (Belege, Abschlüsse), gehört es an die `ClientAppId`, nicht an einen auf dem
   PC eingetragenen Namen.
4. **Erneut koppeln** (neuer PC, verlorener Schlüssel): derselbe `deviceLabel` ersetzt den alten Zugang; ein
   anderer verlangt, den alten zuerst zu widerrufen.

### 73.5 Was sich sonst ändert

- **Label des Zugangs**: der Präfix ist jetzt der Name der **Anwendung** (nur ASCII-Buchstaben/Ziffern, `-`,
  `_` — das Label steht im Header `X-Api-Key`), nicht mehr der des Rechners: `Kasse1-3f9a…`. Der Rechnername
  bleibt als `DeviceLabel` am Zugang sichtbar. Bestehende Schlüssel bleiben gültig.
- **Reiter umbenannt**: in *Connectivity → ClientApps* heisst der Reiter mit den gekoppelten Zugängen jetzt
  **„Verbundene Instanzen"** (die Spalte im Gitter „Instanzen"); „Geräte" ist der Reiter aus §72.
- Die Ersetzung desselben Geräts widerruft nicht mehr per `ExecuteUpdate`, sondern lädt die (wenigen) Zeilen
  und speichert sie zusammen mit dem neuen Zugang.

**Nicht durch die Datenbank gesichert:** zwei *gleichzeitige* Bestätigungen für dieselbe Anwendung können
beide durchgehen. Dafür müssten zwei Personen im selben Moment zwei Codes an dieselbe Anwendung hängen.

### 73.6 Checkliste

- [ ] SQL aus 73.1 — alle mit Sicherheitskontext
- [ ] Löschregeln an `DevicePairings` prüfen: `ClientAppId` CASCADE, `TenantId` NO ACTION (73.1) — wer per EF migriert, erzeugt eine neue Migration
- [ ] Abfrage aus 73.2 laufen lassen, Mehrfach-Instanzen auf eigene Anwendungen verteilen
- [ ] am Template der Agenten einen `TypeKey` setzen
- [ ] Agent: `start` mit `typeKey`, `ClientKey` aus `PairingResult` speichern, `ClientKey`-/Terminal-Name-Einstellung entfernen
- [ ] eigene Aufrufer/Attrappen von `IDevicePairingService` und `IClientAppTemplateCore` nachziehen (73.3)
- [ ] **gegen einen echten Agenten und eine echte Datenbank prüfen** — gelaufen ist das bisher nur im Test (InMemory)

---

## 74. Terminal-Verwaltung über die WebParts — **kein Schema-Change, nicht breaking**

Bis PRE255 hat kein WebPart die Terminal-Verwaltung (§70) registriert. Die Seite
`/Account/Manage/Payments/Terminals` war trotzdem erreichbar, weil sie im selben Assembly liegt wie die
Abo- und Zahlungs-Ansichten. Beim Öffnen stürzte sie dann ab, weil `ITerminalsHandler` fehlte. Dazu
fehlten alle Texte `Terminals_*`, und an sie kam ein Host auch nicht heran: der `ResourceManager` von
`PaymentMessages` hängt am Toolkit-Assembly.

### 74.1 Die Schalter

| WebPart | Schalter | ruft |
|---|---|---|
| BillingViews | `PaymentViews:ActivateTerminalViews` | `AddMudBlazorTerminalViews<TContext, TClientApp>` — `TClientApp` wird nach Namen aus dem Sicherheitskontext gebunden |
| Billing.Stripe | `ActivateStripeTerminals` (nur zusammen mit `ActivatePayments`) | `AddStripeTerminals<TContext>` über den Payments-Kontext |
| EntityFramework.Billing | `ActivateAgentTerminals` + `TerminalsContextType` | `AddAgentTerminals<TContext>` — braucht den `IAgentConnector` aus dem AgentServices-WebPart |

`AddPayrexxTerminals` und `AddWalleeTerminals` haben weiterhin kein WebPart; die registriert ihr im Code.

Die Ansichten und die Wege sind getrennt schaltbar: die Seite ohne einen Weg zeigt einen Assistenten
ohne Auswahl, ein Weg ohne Seite ist der Fall „Kasse mit eigener Oberfläche".

### 74.2 Was ihr tun müsst

- **Habt ihr die Terminals bisher im Code registriert** (`AddMudBlazorTerminalViews`, `AddStripeTerminals`,
  `AddAgentTerminals`), nehmt diese Aufrufe heraus, bevor ihr die Schalter setzt. Beides zusammen trägt
  die Wege doppelt ein, und der Assistent zeigt jeden Anbieter zweimal.
- **Eigene Texte `Terminals_*`**, etwa über eine eigene `IStringLocalizerFactory`, entfallen.

### 74.3 Startprüfung

Sobald die Abo- oder Zahlungs-Ansichten registriert sind, prüft das Toolkit beim Start, ob es einen
`ITerminalsHandler` gibt. Fehlt er, steht eine **Warnung** im Log. Geprüft wird am fertigen Container,
eine Registrierung im eigenen Code zählt also mit.

### 74.4 Checkliste

- [ ] eigene Terminal-Registrierungen im Code entfernen oder die Schalter weglassen, nicht beides
- [ ] `PaymentViews:ActivateTerminalViews` setzen, wenn ihr die Seite wollt
- [ ] je Weg den Schalter setzen (Stripe, Agent) oder im Code registrieren (Payrexx, Wallee)
- [ ] Startlog auf die Warnung zum fehlenden `ITerminalsHandler` prüfen

## 75. Terminal-Belege am Verkauf, Meldung erst mit Beleg — **Pflicht: 3 Spalten am `TenantSale`; Verhalten der Beobachter ändert sich**

Ab PRE259. Bis dahin kamen die Belegangaben eines Terminals (`TerminalReceipt`: Marke, maskierte Nummer,
Autorisierung, AID, …) nur bis in den Rückgabewert von `StartPaymentAsync`/`GetPaymentAsync`. Gespeichert
wurden sie nirgends, und der `ITenantSaleObserver`, der beim Host den Beleg bucht, sah sie nie: er wurde
gerufen, **bevor** das Ergebnis zurückkam. Ausserdem konnte ein Webhook (Payrexx, wallee) die Zahlung vor
der Antwort des Terminals melden — dann buchte der Beobachter ganz ohne Kartendaten.

### 75.1 Pflicht: Migration für den Kontext mit `IPaymentsContext`

Drei nullbare Spalten an `TenantSale`:

| Spalte | Typ | Zweck |
|---|---|---|
| `TerminalReceiptJson` | Text, nullbar | die Belegangaben als JSON eines `TerminalReceipt` |
| `TipMinor` | `bigint`, nullbar | das am Terminal erfasste Trinkgeld |
| `CompletionPendingSince` | Zeitpunkt, nullbar, **Nebenläufigkeits-Merkmal** | Meldung an die Beobachter steht noch aus |

```
dotnet ef migrations add TerminalReceipts --context <EuerKontext>
```

Bestehende Zeilen bleiben `NULL` — damit wird **nichts nachträglich gemeldet**. Ein SQL-Nachtrag ist
nicht nötig.

### 75.2 Was sich am Verhalten ändert

- **Der Beobachter findet den Beleg am Verkauf vor.** `sale.TerminalReceiptJson` ist gesetzt, bevor
  `OnSaleCompletedAsync` läuft. Lesen über `TerminalReceiptStore.Of(sale)` — kein eigenes JSON-Deuten.
  `sale.TipMinor` trägt das Trinkgeld.
- **Meldet ein Webhook einen Terminal-Verkauf vor dem Terminal, wird die Meldung zurückgehalten.** Der
  Status wird sofort `Paid` (Erstattung, Abgleich funktionieren), aber `OnSaleCompletedAsync` kommt erst,
  wenn die Antwort des Terminals mit dem Beleg da ist — oder nach `ReceiptWaitSeconds` ohne Beleg (mit
  Warnung im Log). **Wer im Beobachter nur auf `Status == Paid` schaut, merkt davon nichts**; wer Paid-Zeilen
  selbst abfragt und daraus bucht, muss `CompletionPendingSince == null` mitprüfen.
- **Ein späteres `GetPaymentAsync`** liefert `Receipt` und `TipMinor` aus der Zeile, auch ohne das Gerät
  zu fragen.
- **Gemeldet wird genau einmal**, auch über mehrere Instanzen: das Leeren von `CompletionPendingSince`
  ist der Anspruch, und nur einer bekommt ihn.

### 75.3 Der Hintergrunddienst

`AddTenantTerminalRouting` (also jeder Terminal-Weg) registriert `TerminalCompletionSweeper<TContext>`
als `IHostedService`. Er sucht Verkäufe mit offener Meldung, fragt über die Weiche das Gerät nach dem
Beleg (anbindungsneutral, auch beim Agenten) und meldet nach der Frist ohne Beleg. Er sucht **ohne
Mandantenfilter**.

Einstellungen in `TenantPaymentsOptions`:

| Einstellung | Vorgabe | Bedeutung |
|---|---|---|
| `ReceiptWaitSeconds` | 60 | Frist ab „bezahlt“, nach der ohne Beleg gemeldet wird |
| `ReceiptPollSeconds` | 5 | Abstand der Durchläufe |

### 75.4 Anbindungen

- **wallee Cloud liefert jetzt einen Beleg** — den von wallee fertig gesetzten Text (Kundenbeleg bevorzugt)
  in `TerminalReceipt.PreformattedText`, nicht in Felder zerlegt. Breite: `WalleeOptions.TerminalReceiptWidth`
  (Vorgabe 40). Dazu das Trinkgeld aus der Position `TIP`.
- **Stripe Terminal liefert jetzt das Trinkgeld** (`amount_details.tip`).
- **„Trinkgeld auf den Beleg“** ist ein Schalter am Gerät (`tipOnReceipt`), den der Assistent bei Payrexx,
  Stripe, wallee und dem wallee-LTI-Agenten anbietet. Gesetzt, steht das Trinkgeld in
  `TerminalReceipt.TipMinor`. Gespeichert wird es am Verkauf in jedem Fall.
- **Kartennummern werden geprüft**: eine Nummer mit mehr als zehn Ziffern gilt als unmaskiert, wird
  verworfen und als Fehler protokolliert.

### 75.5 Checkliste

- [ ] Migration für den Kontext mit `IPaymentsContext` (3 Spalten an `TenantSale`)
- [ ] im `ITenantSaleObserver` den Beleg über `TerminalReceiptStore.Of(sale)` übernehmen
- [ ] eigene Abfragen auf bezahlte Verkäufe: `CompletionPendingSince == null` mitprüfen
- [ ] bei wallee: `TerminalReceiptWidth` an den Bondrucker anpassen, falls nicht 40

## 76. Offenen Verkauf abbrechen (`ITenantSaleService.CancelSaleAsync`) — **kein Schema-Change; breaking nur für eigene Implementierungen**

Ab PRE260. Bis dahin gab es keinen Weg, eine ausgestellte Zahlungsseite vor ihrem Ablauf
(`CheckoutExpiryMinutes`, mindestens 30 Minuten) ungültig zu machen. Wer den alten Link noch hatte, konnte
weiter bezahlen, auch nachdem der Kunde an einer Kasse oder mit einem geänderten Korb bezahlt hatte.

### 76.1 Der neue Aufruf

```csharp
var result = await sales.CancelSaleAsync(tenantSaleId);
```

Entscheidend ist die Antwort:

| `result.Status` | Bedeutung | Was der Host tut |
|---|---|---|
| `Canceled` | Die Seite ist tot, auf ihr kann nicht mehr bezahlt werden. | anderswo kassieren (Kasse, neue Seite) |
| `Paid` | Der Kunde war schneller. Der Verkauf ist gebucht, die Beobachter sind **einmal** gerufen. | **nicht** ein zweites Mal kassieren |
| `Pending` | Eine Zahlung ist unterwegs, oder der Anbieter kann die Seite nicht schliessen. Nichts geändert. | die Seite als weiterhin zahlbar behandeln |

Ein Verkauf, der nicht mehr `Pending` ist, kommt unverändert zurück; ein zweiter Aufruf ist harmlos. Ein
späteres `CreateSaleAsync` mit derselben Referenz stellt eine **neue** Seite aus (wie nach einem Ablauf).
Terminal-Verkäufe werden weiterhin über `ITerminalPaymentService.CancelPaymentAsync` abgebrochen; hier
werfen sie `InvalidOperationException`.

Je Anbieter:

- **Stripe:** `checkout.sessions.expire`. Lehnt Stripe ab, wird die Session gelesen: `complete` + `paid`
  → `Paid` (mit Charge), `expired` → `Canceled`, sonst `Pending`.
- **Payrexx:** Die Zahlungsseite wird gelesen und bei `waiting` gelöscht (`DELETE Gateway/{id}/`). Ist sie
  `confirmed`, kommt `Paid`. Die Transaktions-UUID trägt der nachfolgende Webhook ein. Noch nicht gegen ein
  echtes Konto gelaufen.
- **wallee:** Eine offene Transaktion lässt sich **nicht** schliessen, sie läuft erst mit ihrer Frist ab.
  Darum gibt es dort nur `Paid` (schon bezahlt), `Canceled` (schon gescheitert oder storniert) oder
  `Pending`.

### 76.2 Breaking — nur wer selbst implementiert

- Eigene Implementierungen von `ITenantSaleService` (auch Test-Attrappen) brauchen `CancelSaleAsync`.
- Eigene Ableitungen von `TenantSaleServiceBase<TContext>` brauchen
  `protected override Task<ProviderCancel> CancelCheckoutAsync(TenantSale sale, CancellationToken)`.
  Dabei gilt: nie raten. `ProviderCancelOutcome.Canceled` nur zurückgeben, wenn sicher ist, dass auf der
  Seite nicht mehr bezahlt werden kann.

### 76.3 Was sich am Verhalten ändert

- **Eine Zahlung auf einen `Failed`-, `Expired`- oder `Canceled`-Verkauf wird gebucht.** Bisher wurde sie
  stillschweigend übergangen. Das betraf auch einen gewöhnlichen Fall: Bei Stripe setzt ein abgelehnter
  Kartenversuch den Verkauf über `payment_intent.payment_failed` auf `Failed`. Zahlt der Kunde danach auf
  derselben Seite mit einer anderen Karte, ging diese Zahlung bisher verloren. Bei `Canceled` steht
  zusätzlich ein Fehler im Log (mögliche Doppelzahlung).
- **Die Absage einer ersetzten Seite trifft den Verkauf nicht mehr.** `TenantSaleWebhookSink.MoveToAsync`
  nimmt optional die Seite entgegen, von der die Meldung handelt. Ist inzwischen eine neue ausgestellt,
  wird die Meldung übergangen. Stripe (`checkout.session.expired`), Payrexx und wallee reichen sie mit.
  Ohne diese Prüfung hätte das `expired` der abgebrochenen Seite die neue für tot erklärt.
- **Stripe, Idempotenz-Schlüssel ab dem zweiten Anlauf:** `sale:{Mandant}:{Referenz}:after:{vorige Session}`
  statt `…:1`. Mit dem alten Schlüssel bekam ein dritter Anlauf innerhalb von 24 Stunden die tote Seite
  des zweiten zurück.

### 76.4 Checkliste

- [ ] eigene `ITenantSaleService`-Implementierungen und Attrappen um `CancelSaleAsync` ergänzen
- [ ] eigene Ableitungen von `TenantSaleServiceBase` um `CancelCheckoutAsync` ergänzen
- [ ] Übergabe an Kasse oder Station: statt bei `Pending` abzulehnen, `CancelSaleAsync` rufen und nach
      `result.Status` entscheiden

## 77. ExternalServices: OAuth-Weg repariert — **kein Schema-Change, nicht breaking**

Ab `05015c5d`. Betrifft jeden Host, der Dienste unter `/Connectivity/Services` mit OAuth, Basic, ApiKey
oder BearerToken anbindet.

- **Flaches Mandantenmodell:** `GetExternalService` lieferte weder Client-Secret noch
  `GlobalUniqueConnectionName`. Folgen: `/XSvcAuth/connect/…` warf schon beim Aufbau der Redirect-URI, beim
  Code-Tausch fehlte `client_secret`, und Basic, ApiKey und BearerToken schickten ein leeres Geheimnis. Die
  Baum-Variante war nicht betroffen. Wer im flachen Modell einen solchen Dienst „vergeblich“ eingerichtet
  hat, sollte ihn jetzt erneut prüfen.
- **Token-Ablauf:** Ein Token wird bis eine Minute *vor* Ablauf verwendet (vorher bis eine Minute danach).
- **401 mit einem behaltenen Token:** Der Client wiederholt einmal mit frischem Token und schickt dabei eine
  Kopie der Anfrage. Vorher warf genau dieser Weg („already sent“).
- **Callback:** `error=…` vom Anbieter und eine abgelehnte Code-Einlösung ergeben 400 bzw. 502 mit
  Protokolleintrag statt einer 500. Das Client-Secret steht nicht mehr im Debug-Log. Wer Logs mit diesem
  Eintrag aufbewahrt, sollte das Secret beim Anbieter neu ausstellen.

## 78. Eigener Zugang des Mandanten bei einem Anbieter (`TenantProviderAccess`) — **Schema-Change, breaking für `IPaymentsContext`**

Grundlage für den „Plan B“ bei Online-Verkauf (Achse B) und Terminals (Achse C): ein Mandant, der schon ein
eigenes Konto bei wallee, Payrexx oder SumUp hat, bindet dieses an, statt über das Plattform-Konto zu
laufen. In diesem Stand ist erst das Gerüst da. **Noch keine Anbindung kann einen eigenen Zugang
verwenden.** Hat ein Mandant einen, wird jeder Vorgang bei diesem Anbieter abgelehnt
(`Payments_Error_OwnAccessUnavailable`). Er läuft nie still über den Plattform-Zugang.

### 78.1 Schema

- Neue Tabelle `TenantProviderAccesses`: Mandant, Anbieter, `ConnectionName` (verweist auf den
  ExternalService des Mandanten mit den Geheimnissen), `ProviderAccountId` (Payrexx-Instanz,
  wallee-Space, SumUp-Händlercode), `SettingsJson`, `Disabled`, Prüfstand. Eindeutig über
  (Mandant, `ConnectionName`).
- `TenantSales.TenantProviderAccessId` (int, nullable). Leer heisst Plattform-Zugang, also alle bestehenden
  Zeilen.

### 78.2 Breaking

- `IPaymentsContext` bekommt `DbSet<TenantProviderAccess> TenantProviderAccesses`. Das betrifft jeden
  Implementierer, auch Test-Attrappen.
- `TenantSaleServiceBase.CreateCheckoutAsync` nimmt `TenantPaymentAccount? account`. Leer ist es nur bei
  Ableitungen, die `SupportsOwnAccess` melden. Eigene Ableitungen passen die Signatur an, sonst ändert sich
  nichts.

### 78.3 Regeln

- Für einen **neuen** Vorgang gilt der aktive eigene Zugang des Mandanten bei diesem Anbieter, sonst die
  Plattform. Zwei aktive Zugänge beim selben Anbieter werden abgelehnt.
- Ein **bestehender** Verkauf bleibt bei dem Zugang, über den er lief, auch abgeschaltet. Das gilt für
  Erstattungen, Abbrechen und Nachfragen. Ist der Zugang nicht mehr da, ist das ein Fehler und kein Anlass,
  es über die Plattform zu versuchen.
- Ein eigener Zugang braucht kein Plattform-Konto. Ohne Plattform-Konto wählt die Anbieter-Weiche für den
  Online-Verkauf den Anbieter des eigenen Zugangs, sofern er dafür angemeldet ist. Gibt es ein
  Plattform-Konto, bleibt dessen Anbieter massgeblich.
- Ein neues Konto ist eine neue Zeile mit eigenem `ConnectionName`; die alte wird abgeschaltet, nicht
  gelöscht.

### 78.4 Zugangsdaten

`IProviderCredentialStore` liest die Geheimnisse **nach Mandanten-Id**, nicht über den aktuellen Bereich
(Webhooks und der Beleg-Sweeper haben keinen). Registrierung im Brückenpaket
`EntityFramework.Billing.TenantSecurity`:

```csharp
services.AddFlatProviderCredentialStore<MySecurityContext>();       // flaches Modell
services.AddHierarchyProviderCredentialStore<MySecurityContext>();  // Baum-Modell
```

Voraussetzung ist eine registrierte `IDbContextFactory` für den Sicherheitskontext. Feste Schlüssel
(ApiKey, BearerToken, Basic) sind ein Dienst des Mandanten selbst. Eine OAuth-Anmeldung darf an einem
globalen Dienst (der App der Plattform) hängen, die Anmeldung muss aber die des Mandanten sein. Im
Baum-Modell erbt ein Kind-Mandant keinen Zugang seines Elternteils.

### 78.5 Checkliste

- [ ] Migration: Tabelle `TenantProviderAccesses`, Spalte `TenantSales.TenantProviderAccessId`
- [ ] `IPaymentsContext`-Implementierungen und Attrappen um `TenantProviderAccesses` ergänzen
- [ ] eigene Ableitungen von `TenantSaleServiceBase`: Signatur von `CreateCheckoutAsync`
- [ ] Sprachressource `Payments_Error_OwnAccessUnavailable`
- [ ] `AddFlatProviderCredentialStore` bzw. `AddHierarchyProviderCredentialStore` registrieren (erst nötig,
      sobald eine Anbindung eigene Zugänge kann)

## 79. SumUp-Terminals (`ITVComponents.WebCoreToolkit.Billing.SumUp`) — **neues Paket, kein Schema-Change**

Kassieren an einem **SumUp Solo** über die Cloud API, als vierter Cloud-Weg neben Stripe, Payrexx und wallee.
Die übrigen SumUp-Geräte (Air, 3G, PIN+) lassen sich nur aus einer App steuern und bleiben aussen vor.
**Noch nicht gegen die SumUp-Sandbox gelaufen**: gebaut nach Doku und OpenAPI-Beschreibung (Oktober 2026).

### 79.1 Grundsatz: nur mit eigenem Zugang

SumUp führt kein Konto für die Plattform. Jeder Mandant bringt sein SumUp-Konto mit, als
`TenantProviderAccess` (§78) mit `Provider = "sumup"`, dem **Händlercode** als `ProviderAccountId` und
einem ExternalService des Mandanten. Darin steht vorerst ein API-Key (`sup_sk_…`) als `BearerToken`, am
besten ein eingeschränkter. Ohne diesen Zugang wird jeder Vorgang abgelehnt
(`Payments_Error_OwnAccessUnavailable`). OAuth ist vorbereitet (der Zugangsdaten-Speicher erneuert Tokens),
es ist aber offen, ob SumUp einer Fremd-App die Scopes `readers.read`/`readers.write` gibt.

### 79.2 Einrichten

```csharp
services.AddSumUpTerminals<MyPaymentsContext>();
services.AddFlatProviderCredentialStore<MySecurityContext>();   // bzw. AddHierarchy…
app.MapSumUpWebhook<MyPaymentsContext>();                        // Vorgabe: /billing/sumup/webhook
```

GlobalSetting `SumUpPayments`: `AffiliateAppId` und `AffiliateKey` der Plattform (Pflicht: ohne sie wird
vor dem Gerät abgelehnt), `WebhookUrl` (volle öffentliche HTTPS-Adresse des Endpunkts; leer heisst, es gibt
nur das Nachfragen) und `ApiBaseUrl`.

**Kopplung:** Am Solo abmelden, WLAN einrichten, *Connections → API → Connect*. Den angezeigten Code
(5 Minuten gültig) an `SumUpTerminalPaymentService.PairReaderAsync(tenantId, code, name)` geben; das
Ergebnis über `ITerminalAdministration.SaveAsync` anlegen. Im Assistenten ist dieser Schritt noch nicht
eingebaut. Geräte-Einstellungen: `tipRates` (Prozent, durch Komma getrennt) und `tipOnReceipt`.

### 79.3 Verhalten

- **Kennungen:** unsere Vorgangskennung geht als `affiliate.foreign_transaction_id` mit, darüber wird
  immer nachgefragt. Die `client_transaction_id` steht in `ProviderSessionId` (die Meldung nennt nur sie),
  die `checkout_id` in `ProviderPaymentIntentId` und die bezahlte Transaktion in `ProviderChargeId`.
- **Beträge:** Der Checkout rechnet in Rappen. Transaktion und Erstattung rechnen in Franken.
- `READER_BUSY` beim Start bleibt offen (`Unknown`), weil es auch der eigene frühere Versuch sein kann.
  `READER_OFFLINE` ist sicher nicht gestartet und gilt als gescheitert.
- **Abbrechen** (`terminate`) wird von SumUp nicht bestätigt. Der Vorgang gilt als laufend, bis das
  Nachfragen etwas anderes sagt.
- **Meldung an `return_url`:** Sie trägt keine Signatur und gilt nur als Anstoss; gebucht wird, was SumUp
  auf Nachfrage sagt. Unbekannte Kennung → 404, fremder Händler → 400, damit SumUp wiederholt bzw. die
  Meldung verworfen wird.
- **Beleg:** SumUp liefert die Felder zerlegt (Karte, Autorisierungscode, TID). Der Beleg wird aus diesen
  Feldern gefüllt und `PreformattedText` bleibt leer. Fehlt der Beleg-Abruf, entsteht er aus der Transaktion.
- **Erstattung:** läuft über `ITenantSaleService`. Ohne Antwort ist **nicht** bekannt, ob sie durchging, und
  SumUp kennt keinen Idempotenz-Schlüssel. Vor einem zweiten Versuch im SumUp-Dashboard nachsehen.
- **Provision:** SumUp behält nichts für die Plattform ein. Die Provision ist nur eine Buchgrösse.

### 79.4 Änderung an der Weiche (nicht breaking)

`IPaymentProviderAdapter` hat `SupportsOnlineSales` (Vorgabe `true`), und `PaymentProviderAdapter` nimmt es
optional entgegen. SumUp meldet sich nur wegen der Erstattungen bei der Weiche der Online-Verkäufe an, und
zwar mit `false`. Ohne diese Angabe hätte ein Host mit einem einzigen Online-Anbieter und ohne Vorgabe nach
dem Hinzufügen der SumUp-Terminals zwei Anbieter, und jeder Online-Verkauf scheiterte an „mehrere
registriert“.

### 79.5 Checkliste

- [ ] Paket referenzieren, `AddSumUpTerminals` und `MapSumUpWebhook` einhängen
- [ ] GlobalSetting `SumUpPayments` mit Affiliate Key, App-Id und `WebhookUrl`
- [ ] Zugangsdaten-Speicher registrieren (§78.4)
- [ ] je Mandant: `TenantProviderAccess` (`sumup`, Händlercode) + ExternalService mit dem API-Key
- [ ] je Solo: koppeln (`PairReaderAsync`) und als Gerät anlegen

## 80. Payrexx mit eigener Instanz des Mandanten (Achse B + C) — **kein Schema-Change; Fehlerbehebung bei der Webhook-Zuordnung**

Ein Mandant mit eigenem Payrexx-Konto bindet seine Instanz als `TenantProviderAccess` (§78) an:
`Provider = "payrexx"`, die **Instanz** als `ProviderAccountId`, im ExternalService `ConnectionName` das
API-Secret der Instanz (`ApiKey`). Online-Verkauf und Terminals laufen dann über seine Instanz. **Noch nicht
gegen ein echtes Konto gelaufen.**

### 80.1 Was es braucht

- `ConnectionName`: das API-Secret (`IProviderCredentialStore.SaveSecretAsync(…, ApiKey, "X-API-KEY", secret)`)
- `<ConnectionName>-webhook`: der **Signierschlüssel der Webhooks** aus dem Payrexx-Portal des Mandanten.
  Payrexx signiert mit einem eigenen Schlüssel, nicht mit dem API-Secret. **Ohne ihn werden die Meldungen
  dieses Mandanten abgelehnt** (Payrexx wiederholt über Tage). Beim Plattform-Endpunkt bleibt die Signatur
  wie bisher optional.
- Im Portal des Mandanten als Webhook-Adresse: `{Webhook-Pfad}/{TenantProviderAccessId}`, also mit der
  Vorgabe `/billing/payrexx/webhook/17`. `MapPayrexxWebhook` hängt diese Route mit ein.
- Optional in `SettingsJson`: `apiBaseUrl` (Vorgabe `https://api.payrexx.com/v1.0/`) und `paymentMeans`.
- Ein Terminal muss mit der Instanz **des Mandanten** gekoppelt sein.

### 80.2 Verhalten

- Ohne Plattform-Konto wählt die Weiche für den Online-Verkauf Payrexx, wenn der Mandant dort einen eigenen
  Zugang hat (§78.3).
- **Erstattung** läuft auf der eigenen Instanz über die **Händler-API** (`POST Transaction/{Nummer}/refund/`,
  Betrag in Rappen). Die Service-API der Plattform reicht nicht in eine fremde Instanz. Darum legt der
  Webhook-Weg eines eigenen Zugangs die **Nummer** der Transaktion als `ProviderChargeId` ab, nicht die UUID
  wie auf dem Plattform-Konto.
- Eine Provision behält Payrexx auch hier nicht ein.

### 80.3 Fehlerbehebung: Zahlungsmeldungen trafen fremde Verkäufe

`TenantSaleWebhookSink.FindSaleAsync` suchte die Kennung der Zahlungsseite **über alle Anbieter und
Konten**. Payrexx-Gateways und wallee-Transaktionen sind beide fortlaufende Nummern: eine wallee-Meldung zur
Transaktion 123 konnte einen Payrexx-Verkauf mit Gateway 123 als bezahlt buchen. Neu gibt es die Überladung
mit `SaleSearchScope` (Anbieter + Zugang). Payrexx und wallee verwenden sie. Der Plattform-Endpunkt sieht
dabei nur Verkäufe ohne eigenen Zugang, ein Mandanten-Endpunkt nur die seines Zugangs. Zeilen ohne Anbieter
(Altbestand) werden weiter gefunden. **Eigene Webhook-Handler sollten auf die neue Überladung umstellen.**

### 80.4 Checkliste

- [ ] je Mandant mit eigener Instanz: `TenantProviderAccess` + zwei ExternalServices (API-Secret,
      `-webhook`-Signierschlüssel)
- [ ] Webhook-Adresse mit Zugangs-Kennung im Payrexx-Portal des Mandanten eintragen
- [ ] eigene Webhook-Handler: `FindSaleAsync(db, SaleSearchScope…, …)`

## 81. wallee mit eigenem Konto des Mandanten (Achse B + C) — **kein Schema-Change**

Ein Mandant mit eigenem wallee-Konto bindet einen **Space in seinem Konto** als `TenantProviderAccess`
(§78) an: `Provider = "wallee"`, die **Space-Id** als `ProviderAccountId`, im ExternalService
`ConnectionName` einen **Anwendungsbenutzer seines Kontos** als `Basic`. Dabei ist die Benutzer-Id der
ClientId und der Schlüssel das Geheimnis. Online-Verkauf und Cloud-Terminals laufen dann über sein Konto.
wallee LTI über den Kassen-Agenten war schon vorher unabhängig vom Konto. **Noch nicht gegen ein echtes
Konto gelaufen.**

### 81.1 Was es braucht

- `IProviderCredentialStore.SaveSecretAsync(tenantId, connectionName, Basic, "<Benutzer-Id>", "<Schlüssel>")`
- Im Space des Mandanten: eine Webhook-URL `{Webhook-Pfad}/{TenantProviderAccessId}` (Vorgabe
  `/billing/wallee/webhook/17`) und **zwei Listener** darauf, `Transaction` und `Refund`, mit
  **„payload signing and state“**. Die Signatur wird am Mandanten-Endpunkt **immer** geprüft, der Schalter
  `VerifyWebhookSignatures` gilt nur für den Plattform-Endpunkt. `MapWalleeWebhook` hängt die Route mit ein.
- Optional in `SettingsJson`: `apiBaseUrl` und `paymentMethodConfigurations`.
- Cloud-Terminals müssen im Space **des Mandanten** angelegt sein.

### 81.2 Verhalten

- Konto und Space eines Verkaufs werden beim Anlegen eingefroren (§78). Erstattung, Abbrechen und
  Nachfragen laufen über dieses Konto. Den Gerätestatus fragt der Dienst mit dem Zugang, der gerade für
  den Mandanten gilt.
- Eine Meldung am Mandanten-Endpunkt wird mit dem Anwendungsbenutzer des Mandanten in seinem Space
  zurückgelesen. Nennt sie einen anderen Space, wird sie abgelehnt. Gesucht wird nur unter den Verkäufen
  dieses Zugangs (§80.3).
- Ist der Zugang nicht verwendbar (kein Zugangsdaten-Speicher, keine Benutzer-Id, kein Space), wird
  abgelehnt und als Fehler protokolliert. Auf das Plattform-Konto wird nie ausgewichen.

### 81.3 Noch offen

Webhook-URL und Listener muss der Mandant heute selbst im Portal anlegen. Sie mit seinem
Anwendungsbenutzer über die API anzulegen, gehört zum Assistenten „Eigenen Zugang verbinden“.

### 81.4 Checkliste

- [ ] je Mandant mit eigenem Konto: `TenantProviderAccess` (Space-Id) + ExternalService (Anwendungsbenutzer, `Basic`)
- [ ] im Space des Mandanten: Webhook-URL mit Zugangs-Kennung, zwei Listener mit „payload signing and state“

## 82. Eigene Zugänge einrichten: Verwaltung und Anbieter-Beiträge — **kein Schema-Change, nicht breaking**

Bisher entstand ein eigener Zugang (§78–§81) nur von Hand: Zeile anlegen, Geheimnisse über
`IProviderCredentialStore` ablegen. Neu gibt es die Verwaltung dafür und je Anbieter einen Beitrag.

### 82.1 Verträge

- `IOwnAccessProvider` je Anbieter (Payrexx, wallee, SumUp): beschreibt die Felder der Maske (`OwnAccessField`,
  mit `Secret` für Kennwortfelder und `PartOfCredential` für das Erneuern), teilt die Angaben in Zeile und
  Geheimnisse auf, prüft den Zugang mit einem harmlosen Aufruf und richtet, wo möglich, die Meldungen ein.
- `IProviderAccessAdministration`: anlegen, Schlüssel erneuern, prüfen, an/aus, Meldungen einrichten.
  Geprüft wird nur die Zugehörigkeit zum Mandanten; Rechte, Hauptschalter und Feature prüft der Handler der
  Oberfläche.
- `ITerminalPairing`: ein Terminal-Weg, dessen Gerät über einen angezeigten Code gekoppelt wird (SumUp Solo).
- Neuer Fehlercode `Payments_Error_InvalidSettings`.

Die Anbieter-Pakete melden ihren Beitrag selbst an (`AddPayrexxPayments`/`AddPayrexxTerminals`,
`AddWalleePayments`/`AddWalleeTerminals`, `AddSumUpTerminals`) und rufen `AddProviderAccessAdministration`.

### 82.2 Regeln

- **Ein neues Konto ist eine neue Zeile** mit eigenem Dienstnamen `payments-{anbieter}-{zufall}`. Ein bisher
  aktiver Zugang beim selben Anbieter wird abgeschaltet und behält seine Geheimnisse, damit seine Verkäufe
  darüber erstattbar bleiben.
- **Erneuern** ersetzt die Geheimnisse derselben Zeile. Das ist für einen neuen Schlüssel am selben Konto
  gedacht.
- Wieder einschalten geht nur, wenn beim Anbieter kein anderer Zugang aktiv ist.
- Jede Prüfung landet an der Zeile (`LastVerifiedUtc` bzw. `LastVerificationError`).

### 82.3 Je Anbieter

| | Felder | Prüfung | Meldungen |
|---|---|---|---|
| Payrexx | Instanz, API-Secret, Signierschlüssel der Webhooks, opt. API-Adresse | `GET SignatureCheck/` | der Mandant trägt `/billing/payrexx/webhook/{id}` in seinem Portal ein |
| wallee | Space-Id, Anwendungsbenutzer (Id), Schlüssel, opt. API-Adresse | `GetSpacesId` | **von hier aus:** Webhook-URL + Listener Transaction/Refund im Space des Mandanten |
| SumUp | Händlercode, API-Schlüssel | Geräteliste | keine; SumUp bekommt die Adresse je Checkout |

**wallee:** Das SDK kann „payload signing and state“ am Listener nicht setzen, weder beim Anlegen noch danach;
es lässt sich nur lesen. Ist es nach dem Anlegen aus, meldet die Einrichtung einen Fehlschlag mit dem
Hinweis, es im Portal einzuschalten. Bis dahin werden die Meldungen dieses Mandanten abgelehnt. Die
Kennungen der Entitäten (Transaction 1472041829003, Refund 1472041839405) stammen aus der wallee-Doku und
sind **noch nicht gegen ein echtes Konto geprüft**.

### 82.4 Checkliste

- [ ] Sprachressource `Payments_Error_InvalidSettings`
- [ ] Zugangsdaten-Speicher registriert (§78.4), sonst lehnt das Anlegen ab

## 83. Seite „Eigene Anbieter-Konten“ und SumUp-Kopplung im Terminal-Assistenten — **nicht breaking**

### 83.1 Neue Seite `/Account/Manage/Payments/OwnAccess`

Die Seite listet die eigenen Zugänge des Mandanten mit Konto, Zustand (geprüft, abgelehnt, abgeschaltet)
und der **vollständigen Meldeadresse**, die er bei Payrexx bzw. wallee einträgt. Zur Verfügung stehen
**Konto verbinden**, **Verbindung prüfen**, **Schlüssel erneuern**, **Meldungen im Konto einrichten** (nur
wallee) und **An/Aus**. Geheimnisse werden als Kennwortfelder abgefragt und nie angezeigt.

- Rechte wie bei den Terminals (`TenantPayments.View` / `TenantPayments.Manage`, `TenantAdmin`,
  `Sysadmin`). Prüfen, Erneuern und Einrichten verlangen das Verwaltungsrecht. Der Handler
  (`IOwnAccessHandler`) prüft in jeder Methode selbst Recht, Hauptschalter und Feature; der Mandant kommt
  aus dem Bereich.
- Registriert mit `AddMudBlazorPaymentViews` **und** `AddMudBlazorTerminalViews` (je `TryAdd`). Fehlt der
  Handler, steht beim Start eine Warnung im Log.
- Ein Navigationseintrag wird nicht mitgeliefert; der Host hängt die Seite dort ein, wo auch die Terminals
  stehen.

### 83.2 Terminal-Assistent: Kopplung

Bei einem neuen Gerät eines Weges mit `ITerminalPairing` (heute SumUp) fragt der erste Schritt nach dem
**Kopplungscode**, den das Gerät anzeigt, statt nach der Gerätekennung. Gekoppelt wird beim Speichern.
Gelingt die Kopplung und scheitert danach das Speichern, bleibt die Kennung im Assistenten stehen, und ein
zweiter Versuch koppelt nicht noch einmal. `ITerminalsHandler` hat dafür `SupportsPairing` und `PairAsync`.
Beide sind im Vertrag vorbelegt, eigene Umsetzungen brechen also nicht.

### 83.3 Checkliste

- [ ] Navigationseintrag für `/Account/Manage/Payments/OwnAccess` (Rechte wie bei den Terminals)
- [ ] Sprachressourcen `OwnAccess_*`, `Terminals_Field_PairingCode*`, `Payments_Error_OwnAccessUnavailable`,
      `Payments_Error_InvalidSettings` sind in BillingViews für de/en/fr/it enthalten. Nur ein Host mit
      eigenen Texten muss nachziehen.

## 84. ExternalServices: Password-Grant, zusätzliche Token-Parameter, Token-Diagnose — **Schema-Change, nicht breaking**

Nachzug der DEV-Commits `b4115c6a`, `03b13c8e` und `f10d9f81` (20.10.2026). Betrifft jeden Host mit Diensten
unter `/Connectivity/Services`, in der Kendo- und in der Blazor-Oberfläche.

### 84.1 Neu

- **`OAuthPasswordFlow`** (Resource Owner Password Credentials, RFC 6749 4.3): POST an den
  `AuthorizationEndpoint` mit `grant_type=password`, `username` = ClientId, `password` = ClientSecret und, falls
  gesetzt, `scope`. Der Enum-Wert ist hinten angehängt (6), bestehende Zeilen bleiben gültig.
- **Zusätzliche Token-Parameter** je Dienst (Name/Wert, z. B. `client_id` oder `organization` beim
  Password-Grant). Sie werden bei `OAuthClientCredentialsFlow`, `OAuthBasicClientCredentialsFlow` und
  `OAuthPasswordFlow` an die Token-Anfrage gehängt. Namen, die der Flow selbst setzt (`grant_type`,
  Zugangsdaten, `scope`), werden nie überschrieben, sondern mit Warnung übersprungen. In beiden Oberflächen
  pflegt man sie in der Detailzeile des Dienstes; globale Dienste nur als Sysadmin.
- **Token-Puffer:** Tokens ohne Refresh-Token (Client-Credentials, Password) werden jetzt ebenfalls
  gespeichert. Vorher holte jeder neue Client einen neuen Token. Liefert ein Refresh keinen neuen
  Refresh-Token, bleibt der alte.
- **Diagnose:** Ein abgelehnter Token-Request protokolliert Dienst, Flow, Endpunkt, Status, die gesendeten
  Feldnamen (ohne Werte, leere markiert) und die Antwort des Servers (höchstens 2000 Zeichen). Dasselbe steht
  in der `HttpRequestException`. Nicht lesbares Token-JSON und ein fehlendes `access_token` werden ebenfalls
  protokolliert.
- `EncryptForScope`/`DecryptForScope` (string) reichen null/leer unverändert durch. Mit Mandanten-Schlüssel
  warf `AesEncryptor` sonst auf dem fehlenden Refresh-Token.

### 84.2 Schema

Neue Tabelle `ExternalOAuthServiceParameters`, Navigation `ExternalOAuthService.TokenParameters`. Die Entität
ist **bewusst nicht generisch** und hat kein eigenes `DbSet`. Die Stelligkeit der Sicherheitskontext-Typen
ändert sich also nicht, geseedete `TrustedFullAccessComponents` bleiben gültig (siehe §67). Sie hat keinen
eigenen Mandantenfilter; der Zugriff läuft immer über den (gefilterten) Dienst.

Wie bei allen Änderungen am Sicherheitskontext als manuelles SQL (die Repo-Snapshots sind veraltet):

```sql
-- SQL Server
CREATE TABLE [ExternalOAuthServiceParameters] (
    [OAuthServiceParameterId] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ExternalOAuthServiceParameters] PRIMARY KEY,
    [OAuthServiceId] int NOT NULL CONSTRAINT [FK_ExternalOAuthServiceParameters_ExternalOAuthServices_OAuthServiceId]
        FOREIGN KEY REFERENCES [ExternalOAuthServices] ([OAuthServiceId]) ON DELETE CASCADE,
    [ParameterName] nvarchar(255) NOT NULL,
    [ParameterValue] nvarchar(max) NULL);
CREATE UNIQUE INDEX [UQ_ExternalOAuthServiceParameter] ON [ExternalOAuthServiceParameters] ([OAuthServiceId], [ParameterName]);
```

```sql
-- PostgreSQL
CREATE TABLE "ExternalOAuthServiceParameters" (
    "OAuthServiceParameterId" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    "OAuthServiceId" integer NOT NULL REFERENCES "ExternalOAuthServices" ("OAuthServiceId") ON DELETE CASCADE,
    "ParameterName" character varying(255) NOT NULL,
    "ParameterValue" text NULL);
CREATE UNIQUE INDEX "UQ_ExternalOAuthServiceParameter" ON "ExternalOAuthServiceParameters" ("OAuthServiceId", "ParameterName");
```

Ohne die Tabelle scheitert jeder Abruf eines Dienstes, weil `ToServiceDefinition` die Parameter mitliest.

### 84.3 Oberflächen

- **Kendo:** Die Erfassungsmaske ist breiter (960px, ein Feld pro Zeile). Labels gelten je Typ
  („Token-Endpunkt“ bei 01/02/06, Benutzername/Passwort beim Password-Flow). Pflichtfelder greifen jetzt
  tatsächlich, das Scope-Feld wird eingeblendet, und der `encrypt:`-Hinweis steht als Hilfetext
  (`IWCN_ES_EncryptHint`). `ExternalServiceController.Delete` speichert jetzt (Löschen hatte vorher keine
  Wirkung). `viewScripts.min.js` ist neu gebaut.
- **Blazor:** Der Dialog blendet Felder und Labels je Typ ein, wie die Kendo-Maske. Neu ist der Tab „Token
  parameters“, und die Detailansicht kennt den Password-Flow und die Parameter.
- **Blazor, Rechte:** `ExternalServiceAdminHandler` arbeitet mit `ShowAllTenants` und prüfte bei
  Bearbeiten, Löschen, Details und Test nur die Id. Ein Mandanten-Admin konnte so fremde und globale
  Dienste ändern. Jetzt gilt eine Regel für alle Methoden: Sysadmin alles; sonst lesen eigene und globale,
  schreiben nur eigene. Tenant-Logins sieht und widerruft ein Mandanten-Admin nur für den eigenen Mandanten.
  Der Handler nimmt dafür einen `ILogger<IExternalServiceAdminHandler>` (kommt aus der DI, keine Änderung an der
  Registrierung).

### 84.4 Checkliste

- [ ] Tabelle `ExternalOAuthServiceParameters` anlegen (SQL oben)
- [ ] Kendo-Host mit eigenen Texten: Ressourcen `IWCN_ES_EncryptHint`, `IWCN_ES_Param*`,
      `IWCN_Titles_Services` (in AdminViews für de/en/fr/it enthalten)
- [ ] Dienste mit Password-Grant oder Zusatzparametern einrichten und einmal per „Test request“ prüfen

## 85. Eine Freigabe je Ort (`AssetTemplates.ReuseStoredShare`) — **Schema-Change (1 Spalte); breaking nur für eigene `ISharedAssetAdapter`**

Anlass: der Laden-QR an der Kasse (MiniStore). `<ShareButton />` stellte bei jedem Druck eine neue,
unbefristete anonyme Freigabe aus; wer den Aushang nur nachdrucken wollte, hatte danach zwei gültige
Geheimnisse im Umlauf.

### 85.1 Verhalten

Neuer Schalter an der Vorlage, **Vorgabe aus** (bestehende Vorlagen unverändert), gepflegt in der
Vorlagen-Maske („One share per place“). Ist er gesetzt, gibt es je **Mandant + Vorlage + Pfad +
Argumentwerte** nur eine gespeicherte, anonyme Freigabe:

- **`<ShareButton />`:** passt an der Stelle genau eine Vorlage, und hat sie den Schalter und schon eine
  Freigabe, öffnet der Knopf direkt den Link-Dialog (mit `QrFirst`, wie gesetzt) und überspringt den
  Teilen-Dialog. Die Argumentwerte setzt er dabei so zusammen wie der Dialog (Pfad, Seite, `Context`).
- **`ISharedAssetAdminHandler.CreateAsync`** wendet dieselbe Regel selbst an, damit ein Host, der im Code
  ausstellt, keine zweite anlegt. `ShareResultViewModel.Created = false` heisst: das ist die bestehende.
  Neu dazu `FindReusableAsync(...)` (nur suchen) sowie `Anonymous` und `Title` am Ergebnis.
- Nur **gespeicherte, anonyme Freigaben ohne Empfänger** zählen (Benutzerfilter genau `##ANONYMOUS`, kein
  Mandantenfilter). Ad-hoc-Tickets und Freigaben mit Empfängern sind nie „dieselbe“. Kandidaten müssen
  **jetzt** gelten: `NotBefore`/`NotAfter` und die Gültigkeitsregel der Vorlage.
- Die Argumentwerte werden **kanonisch** verglichen (`AssetArgumentValues.SameAs`), nicht als JSON-Text: „007“
  und 7 sind dieselbe Kasse, die Reihenfolge der Argumente spielt keine Rolle.
- **Zwei gleichzeitige Klicks:** Doppelte sind erlaubt, gezeigt wird die jüngste. Die ältere wird **nicht**
  widerrufen (sie hängt womöglich gedruckt an der Tür), aber nie mehr gezeigt. Das Log meldet es als
  Warnung mit allen Schlüsseln; aufräumen über „Meine Freigaben“.
- **Erneuern:** Der Link-Dialog hat für gespeicherte anonyme Freigaben den Knopf „Renew“ (`RotateAsync`, mit
  Rückfrage). Danach zeigt er den neuen Link und QR-Code. Das ist der Weg, einen missbrauchten Aushang zu
  entwerten, denn eine zweite Freigabe lässt sich mit dem Schalter nicht mehr ausstellen.

### 85.2 Behoben nebenbei

- **Mandantengrenze beim Besitzerrecht:** `GetAssetInfo(…, asOwner: true)` prüfte nur Recht und Feature der
  Vorlage, nicht den Mandanten der Freigabe. `GetLinkAsync` und `GetForEditAsync` gaben so das anonyme
  Geheimnis und die Filter einer **fremden** Freigabe heraus, wenn jemand das Vorlagenrecht im eigenen
  Mandanten hatte und den Schlüssel kannte (er steht in jedem angemeldeten Link). Jetzt gilt dieselbe
  Grenze wie beim Ändern, Löschen und Erneuern: nur Freigaben des aktiven Mandanten.
- **Vorlage bearbeiten löschte die Vorgaben der Teilen-Maske:** Die Blazor-Vorlagenliste gab dem
  Bearbeiten-Dialog `DialogOptions` nicht mit. Jedes Speichern schrieb `ShareDialogConfig = null`. Wer Vorlagen
  nach §54.5a eingerichtet und danach bearbeitet hat, prüft `ShareDialogConfig` und setzt es neu.

### 85.3 Schema

Wie bei allen Änderungen am Sicherheitskontext als manuelles SQL:

```sql
-- SQL Server
ALTER TABLE [AssetTemplates] ADD [ReuseStoredShare] bit NOT NULL
    CONSTRAINT [DF_AssetTemplates_ReuseStoredShare] DEFAULT CAST(0 AS bit);
```

```sql
-- PostgreSQL
ALTER TABLE "AssetTemplates" ADD "ReuseStoredShare" boolean NOT NULL DEFAULT FALSE;
```

Ohne die Spalte scheitert jede Abfrage auf `AssetTemplates`, also auch jedes Teilen.

### 85.4 Eigene Implementierungen

- `ISharedAssetAdapter`: neu `FindReusableSharedAsset(requestPath, template, argumentValues, requestor)`. Wer
  nicht wiederverwenden will, liefert `null`.
- `ISharedAssetAdminHandler`: neu `FindReusableAsync(...)`; `CreateAsync` muss die Regel aus §85.1 anwenden.
- `ShareLinkDialog`: neuer optionaler Parameter `Renew` (`Func<Task<string?>>`, liefert den neuen Link).

### 85.5 Checkliste

- [ ] Spalte `AssetTemplates.ReuseStoredShare` anlegen (SQL oben)
- [ ] Vorlagen für Aushänge (Laden-QR, Station) auf „One share per place“ stellen, z. B.
      `UPDATE AssetTemplates SET ReuseStoredShare = 1 WHERE SystemKey IN ('pos-start', 'pos-kiosk')`
- [ ] Eigene Umgehungen entfernen (gemerkte Schlüssel, eigene Suche in `SharedAssets`) und über
      `CreateAsync` bzw. `<ShareButton QrFirst="true" />` gehen
- [ ] `ShareDialogConfig` der Vorlagen prüfen, die in der Blazor-Maske bearbeitet wurden (§85.2)


## 86. Achse C: verlässlich, auch wenn die Kasse weg ist — **kein Schema-Change; Fehlerbehebungen, neuer Hintergrund-Abgleich**

Anlass: Anfrage von MiniStore (`docs/ISSUE-MiniStore-Terminal-PaymentCompletion.md`). Die Zahlung ist am Terminal
gestartet, dann ist die Kasse weg (Browser zu, PC abgestürzt, Netz weg). Bis jetzt hing es vom Weg ab, ob der
Verkauf je gebucht wurde, und „genau einmal“ galt nur zum Teil.

### 86.1 Genau einmal melden, auch bei Gleichzeitigkeit

§75.2 sagte „gemeldet wird genau einmal“. Das galt aber nur für die **zurückgehaltene** Meldung (Webhook vor
Terminal). Der Übergang von unbezahlt auf `Paid` speicherte ohne Anspruch und meldete sofort. Zwei Wege, die den
Verkauf beide noch als `Pending` gelesen hatten, meldeten **beide**: zwei Terminal-Nachfragen zur selben Zeit
(Kasse und SumUp-Rückmeldung, zwei offene Fenster), zwei Zustellungen desselben Webhooks, Terminal-Antwort und
Webhook (dabei setzte der Webhook zusätzlich `CompletionPendingSince`, und der Sweeper meldete später ein drittes
Mal). Umgekehrt bekam die Kasse eine `DbUpdateConcurrencyException`, wenn der Webhook zuerst zurückgehalten hatte.
Und `MoveToAsync` (Abbruch, Fehlschlag, Ablauf) konnte mit einem veralteten `Pending` eine gerade gebuchte
Zahlung auf `Canceled` überschreiben.

Jetzt:

- `TenantSale.PaidUtc` ist ein **Concurrency-Token** (`[ConcurrencyCheck]`). Gesetzt wird es nur beim Übergang auf
  bezahlt, also genau einmal. Wer die Zeile vorher gelesen hat, scheitert danach beim Speichern.
- `MarkPaidAsync`, `MarkTerminalPaidAsync` und `MoveToAsync` laden nach einem verlorenen Wettlauf neu und
  entscheiden auf dem Stand des Gewinners neu. Kennungen, E-Mail und Beleg des Verlierers landen trotzdem auf der
  Zeile; eine zurückgehaltene Meldung gibt der Verlierer mit seinem Beleg frei; eine Absage auf einen inzwischen
  bezahlten Verkauf entfällt.
- Damit gilt „`OnSaleCompletedAsync` genau einmal“ für **jede** Reihenfolge von Webhook, Terminal-Antwort,
  Nachfragen der Kasse und Hintergrund-Durchlauf, auch über mehrere Instanzen.

### 86.2 Kennung des Anbieters vor dem Gerätestart

Stripe (PaymentIntent) und wallee (Transaktion) legen den Vorgang beim Anbieter an und stossen das Gerät erst
danach an. Die Kennung kam aber erst mit der **Antwort** des Geräts auf die Zeile. Blieb die aus, war der Verkauf
nicht mehr nachzufragen (jede Nachfrage `Unknown`), der wallee-Webhook fand ihn nicht, und ein neuer Start legte
einen **zweiten** Vorgang an.

- Neu `TerminalPaymentServiceBase.RememberProviderPaymentIdAsync(sale, id, ct)`: schreibt die Kennung in einem
  eigenen Kontext sofort auf die Zeile. Stripe und wallee rufen es zwischen Anlegen und Gerätestart. Gelingt es
  nicht, wird das Gerät nicht angestossen.
- Payrexx ECR legt an und stösst an in **einem** Aufruf; dort gibt es diesen Zwischenschritt nicht (siehe 86.6).
  SumUp und der Agent fragen über unsere eigene Vorgangskennung nach und brauchen ihn nicht.
- Stripe: Ein Fehler **ohne** Antwort von Stripe (Netz, Zeitüberschreitung) oder mit 5xx wird jetzt `Unknown`
  statt `Failed`. Nur eine ausdrückliche Ablehnung ist ein Fehlschlag.

### 86.3 Abgleich offener Terminalverkäufe im Hintergrund

Der `TerminalCompletionSweeper` hat eine zweite Aufgabe: Terminalverkäufe, die `Pending` sind und nach denen
niemand mehr fragt, fragt er über die Weiche nach, also genau wie die Kasse und für **jeden** Weg (Agent, Stripe,
wallee, Payrexx, SumUp, künftige). Was das Gerät oder der Anbieter sagt, wird gebucht wie eine Antwort an der Kasse.

| Option (`TenantPaymentsOptions`) | Vorgabe | Bedeutung |
|---|---|---|
| `TerminalReconcileAfterSeconds` | 120 | so lange ohne Nachfrage, bevor der Hintergrund fragt; `0` schaltet den Abgleich ab |
| `TerminalReconcileIntervalSeconds` | 60 | Abstand zwischen zwei Fragen zum selben Verkauf |
| `TerminalReconcileMaxAgeHours` | 24 | so lange ab Start wird gefragt |

- „Ohne Nachfrage“ misst `TenantSale.Updated`: jede Nachfrage der Kasse frischt es auf. Solange die Kasse fragt,
  bleibt der Hintergrund weg.
- Antwortet das Gerät nicht (Agent getrennt), bleibt der Verkauf `Pending` und wird nach dem Abstand wieder
  gefragt. Ist der Agent wieder verbunden, beantwortet er die nächste Frage.
- Nach `TerminalReconcileMaxAgeHours` bleibt der Verkauf **`Pending`**. Er wird weder abgebrochen noch als
  fehlgeschlagen gebucht, denn ob die Karte belastet wurde, ist weiterhin nicht bekannt. Es wird einmal ein
  **Fehler** protokolliert, und der Verkauf bleibt in der Verkaufsübersicht sichtbar (86.4).
- Ein inzwischen **abgeschaltetes** Gerät wird nach seinen laufenden Verkäufen weiterhin gefragt (Nachfragen und
  Abbrechen). Neu kassiert wird an einem abgeschalteten Gerät nach wie vor nicht.

### 86.4 Verkaufsübersicht

`/Account/Manage/Payments/Sales`: neue Spalte „Terminal“, Filter „Nur Terminal“ und „Offen seit (Min.)“ (nur
`Pending`, mindestens so lange gestartet). In der Detailansicht eines offenen Terminalverkaufs gibt es „Jetzt
nachfragen“ (Recht `TenantPayments.Manage`, Mandant wird geprüft).

**Von Hand abschliessen** (neu): Für offene Terminalverkäufe zeigt die Detailansicht „Als bezahlt abschliessen“
und „Als nicht bezahlt abschliessen“. Das ist der letzte Ausweg, wenn weder Gerät noch Anbieter das Ergebnis
liefern können (86.6), und erst nachdem jemand am Gerät oder beim Anbieter nachgesehen hat.

| Permission | Zweck |
|---|---|
| `TenantPayments.Settle` | offene Terminalverkäufe von Hand als bezahlt / nicht bezahlt abschliessen |

- **Eigenes Recht, bewusst nicht in `TenantAdmin` enthalten** (nur `Sysadmin` hat es implizit). Es bucht Geld oder
  schreibt es ab, ohne dass der Anbieter es sagt. Wer das darf, wird ausdrücklich zugewiesen, z. B. nur der
  Rolle des Mandanten-Administrators. Die Auto-Registrierung legt das Recht beim ersten Aufruf der Seite an.
- **Begründung ist Pflicht**, die Kennung beim Anbieter ist optional. Ohne Kennung lässt sich ein von Hand
  bezahlter Verkauf später nicht über den Anbieter erstatten.
- **Bezahlt** geht durch denselben Übergang wie eine Terminal-Antwort: Die Beobachter werden genau einmal
  benachrichtigt, ohne Beleg. **Nicht bezahlt** wird `Canceled`. Kommt die Zahlung danach doch an, wird sie gebucht
  und als Fehler gemeldet, wie bei jedem abgebrochenen Verkauf.
- Hat inzwischen ein anderer Weg entschieden (Abgleich, Kasse, Webhook), gilt dessen Ergebnis. Die Maske sagt es,
  von Hand wird nichts geändert.
- **Die Spur ist das Protokoll** (Warnung, Kontext `TenantPayments`): wer, welcher Verkauf, welches Ergebnis,
  Begründung, Kennung. Am Verkauf selbst gibt es dafür keine Spalte.
- API: `IPaymentsHandler.CanSettle()` / `SettleTerminalSaleAsync(user, …)`, darunter
  `TenantSaleWebhookSink.SettleTerminalSaleByHandAsync(…)`. Neuer Fehlercode `PaymentErrorCodes.ReasonRequired`.

### 86.5 Stripe Terminal: Erstattung über die Belastung

Bei Stripe-Terminalverkäufen stand die Zahlungsabsicht (`pi_…`) als `ProviderChargeId` auf dem Verkauf. Die
Erstattung schickte sie als Belastung, und `charge.refunded` fand den Verkauf nicht.

- Neu `TerminalPaymentOutcome.ProviderChargeId` (optional). Stripe liefert dort `LatestChargeId`; die Basis
  bucht sie als Belastung. Andere Anbieter lassen es leer, für sie gilt weiter `ProviderPaymentId`.
- Steht auf einem bestehenden Verkauf noch eine `pi_…`, erstattet Stripe über die Zahlungsabsicht.
- `charge.refunded` findet Terminalverkäufe auch über die Zahlungsabsicht.

### 86.6 Was je Weg gilt

| Weg | Ohne Kasse gebucht durch | Bemerkung |
|---|---|---|
| `stripe` | Hintergrund-Abgleich (86.3) | kein Terminal-Webhook nötig; das Stripe-Abonnement braucht dafür keine weiteren Ereignisse |
| `wallee` (auch eigenes Konto) | Transaktions-Webhook, sonst Hintergrund-Abgleich | Webhook findet den Verkauf jetzt immer (86.2) |
| `payrexx` (ECR) | Hintergrund-Abgleich | bleibt die Antwort schon auf den **Start** aus, gibt es keine Kennung und damit nichts nachzufragen: Verkauf bleibt `Pending`, wird nach 86.3 gemeldet |
| `sumup` | `return_url`-Rückmeldung, sonst Hintergrund-Abgleich | |
| `agent` | Hintergrund-Abgleich, sobald derselbe Agent wieder erreichbar ist | Route = `ClientKey`; wallee LTI kennt nur die **letzte** Transaktion des Geräts |

### 86.7 Für eigenen Code

- **Kein Schema-Change.** Das Token ändert nur die `WHERE`-Klausel der Updates; der Modell-Snapshot einer eigenen
  Migration zeigt die Änderung, eine Migration ist dafür nicht nötig.
- Wer selbst einen `TenantSale` lädt und speichert, während gleichzeitig eine Zahlung eingehen kann, sieht in
  diesem Fall jetzt eine `DbUpdateConcurrencyException`, statt die Zahlung still zu überschreiben (etwa
  `Status = Pending` beim Neuausstellen einer Zahlungsseite). Neu laden, auf dem frischen Stand entscheiden.
- Zahlungen bucht eigener Code weiterhin nur über `TenantSaleWebhookSink`, nie durch Setzen von `Status`.
- `IPaymentsHandler` (BillingViews): `GetSalesAsync` hat zwei neue optionale Parameter (`terminalOnly`,
  `openForMinutes`) vor dem `CancellationToken`, neu `QueryTerminalSaleAsync`, `CanSettle` und
  `SettleTerminalSaleAsync`. Eigene Implementierungen ziehen nach;
  Aufrufer, die das Token **positionell** übergeben, nennen es jetzt beim Namen.
- Eigene Terminal-Anbindungen auf `TerminalPaymentServiceBase`, die den Vorgang in einem eigenen Schritt anlegen,
  rufen `RememberProviderPaymentIdAsync` vor dem Gerätestart.

### 86.8 Checkliste

- [ ] Eigene Stellen suchen, die `TenantSale` speichern, und prüfen, ob sie eine Concurrency-Ausnahme im Wettlauf
      mit einer Zahlung vertragen
- [ ] Abgleich-Optionen prüfen (Vorgabe: an, nach 120 s, alle 60 s, 24 h)
- [ ] `TenantPayments.Settle` gezielt zuweisen (z. B. nur der Mandanten-Admin-Rolle); ohne Zuweisung sieht niemand
      ausser `Sysadmin` die Knöpfe zum Abschliessen von Hand
- [ ] Wer bisher selbst einen Abgleich offener Terminalverkäufe gebaut hat: entfernen oder abschalten, sonst wird
      doppelt gefragt (gebucht wird trotzdem nur einmal)


## 87. Geheime Token-Parameter (`ExternalOAuthServiceParameter.IsSecret`), Token-Parameter im Konfigurations-Export — **Schema-Change (1 Spalte), nicht breaking**

Anlass: Die zusätzlichen Token-Parameter aus §84 lagen ausnahmslos im **Klartext** in der Datenbank. Bei einem
Password-Grant stehen dort typischerweise `client_id` und `client_secret` der App. Nicht jeder Parameter ist geheim
(`audience`, `resource`, `organization`), darum ein Flag je Parameter statt pauschaler Verschlüsselung.

### 87.1 Verhalten

- Neue Spalte `IsSecret`. Ein geheimer Wert wird **verschlüsselt wie das `ClientSecret`**: bei einem globalen Dienst
  mit dem Systemschlüssel, sonst mit dem des Mandanten.
- **Entschlüsselt wird erst unmittelbar vor der Token-Anfrage**, an denselben Stellen wie das `ClientSecret` (flaches
  und Baum-Repository). Neu dafür `ExternalServiceConnection.SecretTokenRequestParameters` (Namen) und
  `DecryptTokenRequestParameters(…)`. Diese baut ein **neues** Feld, damit der Puffer der Verbindungen nie Klartext
  enthält.
- **Masken** (Blazor und Telerik): Schalter „Geheim“. Ein geheimer Wert wird nie wieder angezeigt, auch nicht
  verschlüsselt. Die Detailansicht zeigt `--ENCRYPTED` bzw. `--EMPTY--` wie beim `ClientSecret`.
  - **Leer speichern behält** den gespeicherten Wert.
  - **Klartext auf geheim:** Ohne neuen Wert wird der bestehende Klartext verschlüsselt.
  - **Geheim auf Klartext:** Nur mit neu eingegebenem Wert. Ein Geheimnis wird nie still in Klartext zurückverwandelt.
- Die Regel steht an **einer** Stelle (`OAuthExtensions.ApplyValue`), beide Masken rufen sie.
- **Konfigurations-Export:** Die Token-Parameter globaler Dienste reisen jetzt mit (`ExternalOAuthServiceTemplateMarkup.TokenParameters`).
  Offene Parameter mit Wert, **geheime nur mit Name und Flag**, wie das `ClientSecret`. Beim Abgleich am Ziel:
  - fehlende Parameter werden angelegt (geheime **leer**, sie sind am Ziel zu setzen; das Log meldet es als Warnung),
  - überzählige werden entfernt,
  - offene Werte werden übernommen,
  - ein geheimer Wert am Ziel wird **nie** überschrieben,
  - hat die Quelle einen am Ziel offenen Parameter als geheim markiert, wird der Wert am Ziel mit dem Systemschlüssel
    verschlüsselt.
  Eine ältere Konfiguration ohne Parameter-Angabe lässt die Parameter am Ziel unverändert. Technisch reisen die
  Parameter als ein Detail des Dienstes (sie haben kein eigenes DbSet). Dafür bietet der Abgleich die Variable
  `TokenParameterSync` an, neu überschreibbar über `SysConfigurationHandler.ExtendApplyVariables`.

### 87.2 Schema

```sql
-- SQL Server
ALTER TABLE [ExternalOAuthServiceParameters] ADD [IsSecret] bit NOT NULL
    CONSTRAINT [DF_ExternalOAuthServiceParameters_IsSecret] DEFAULT CAST(0 AS bit);
```

```sql
-- PostgreSQL
ALTER TABLE "ExternalOAuthServiceParameters" ADD "IsSecret" boolean NOT NULL DEFAULT FALSE;
```

Ohne die Spalte scheitert jede Abfrage auf die Token-Parameter, also auch jede Token-Anfrage eines Dienstes mit
Parametern.

### 87.3 Checkliste

- [ ] Spalte `ExternalOAuthServiceParameters.IsSecret` anlegen (SQL oben)
- [ ] Bestehende geheime Parameter (`client_secret`, API-Schlüssel, Passwörter) in der Maske auf „Geheim“ stellen.
      Der bestehende Wert wird dabei verschlüsselt, neu eingeben ist nicht nötig.
- [ ] Bei einem Wechsel eines Dienstes zwischen global und Mandant: geheime Parameter neu eingeben (wie das
      `ClientSecret`, der Schlüssel wechselt mit)
- [ ] Nach einem Konfigurations-Import: neu angelegte geheime Parameter am Ziel setzen (Warnung im Log)


## 88. ExternalServices: globale Dienste im flachen Modell, Schreibrechte der Telerik-Maske — **kein Schema-Change; Fehlerbehebungen**

Phase 0 von `docs/Plan-ExternalServices-Credentials.md`.

### 88.1 Flaches Modell: globale Dienste waren zur Laufzeit unsichtbar

Der Mandantenfilter für `ExternalOAuthService` im flachen Modell lautete nur `Tenant.TenantNameLower ==
CurrentTenant`. Ein globaler Dienst (`TenantId` null) fiel damit heraus. `GetExternalService` und
`GetBufferedToken` lesen ohne Trust-Override und fanden ihn nie. Ein Mandant konnte sich so nicht an die App der
Plattform anschliessen (§78.4 setzt genau das voraus).

Jetzt hat der Filter denselben Zweig wie Plugins und Konstanten: `TenantId == null && !HideGlobals`. Ein eigener
Dienst gleichen Namens verdeckt den globalen weiterhin (`GetExternalServiceInternal`).

**Wirkung über die Laufzeit hinaus:** In der **Telerik**-Maske sehen Mandanten-Admins globale Dienste jetzt auch
im flachen Modell (im Baum taten sie das schon). Ändern dürfen sie sie nicht (88.3).

### 88.2 Baum: unbekannter Dienstname

`GetExternalService` und `GetBufferedToken` warfen bei einem unbekannten Namen eine `NullReferenceException`: Der
Puffer legte einen Eintrag ohne Dienst ab und griff auf dessen Namen zu. Jetzt wie im flachen Modell:
`GetExternalService` liefert `null`, `GetBufferedToken` wirft eine `InvalidOperationException` („No appropriate
Token found …“). Ein unbekannter Name wird nicht gepuffert.

### 88.3 Telerik-Maske: wer welchen Dienst ändern darf

- **Ändern, Löschen, Parameter:** nur ein Sysadmin jeden Dienst, ein Mandanten-Admin nur Dienste des **eigenen**
  Mandanten. Vorher entschied allein der Datenbankfilter. Im Baum lässt der globale Dienste immer durch, ein
  Mandanten-Admin konnte dort also **globale Dienste ändern und löschen**.
- **Ändern schaltet `Global` (und `TenantId`) nicht mehr um.** `Global` bestimmt den Schlüssel des Geheimnisses. Ein
  Umschalten ohne Neuverschlüsselung machte es unlesbar. Wer es ändern will, legt den Dienst neu an.
- **Anlegen:** Ein Mandanten-Admin legt immer für den eigenen Mandanten an, ein mitgeschickter `tenantId` zählt
  nicht. Ein globaler Dienst hat nie eine `TenantId`.

Die Blazor-Maske hielt das schon so (§84).

### 88.4 Checkliste

- [ ] Im **Baum-Modell**: prüfen, ob globale Dienste von Mandanten-Admins verändert wurden (Telerik), und ggf.
      zurücksetzen
- [ ] Dienste mit `Global = 1` **und** gesetzter `TenantId` suchen (`SELECT … WHERE Global = 1 AND TenantId IS NOT
      NULL`) und bereinigen: Das Geheimnis liegt mit dem Systemschlüssel, gelesen wird es als Mandantendienst


## 89. ExternalServices: die Login-Zeile wird zur Zugangsdaten-Zeile (Schema) — **Schema-Change; noch keine Verhaltensänderung**

Phase 1 von `docs/Plan-ExternalServices-Credentials.md`. Diese Phase legt nur das Schema an. **Gelesen werden die neuen
Spalten noch nicht**, das Verhalten bleibt wie unter §88. Erst Phase 2 (Auflösung) benutzt sie.

### 89.1 Modell

`ExternalOAuthServiceTenantLogin` (Tabelle `ExternalOAuthServiceTenantLogins`):

| Spalte | Änderung | Bedeutung |
|---|---|---|
| `TenantId` | **nullable** | `null` = Zugangsdaten der Plattform |
| `CredentialJson` | neu, nullable | feste Zugangsdaten (Benutzer/Client, Geheimnis), verschlüsselt mit dem Schlüssel des Besitzers der Zeile |
| `Inheritable` | neu, `bit`/`boolean`, Vorgabe `false` | Nachkommen im Mandantenbaum ohne eigene Zeile benutzen diese (Mechanismus der Settings/Plugins) |

`ExternalOAuthService`: neu `AllowPlatformCredentials` (`bit`/`boolean`, Vorgabe `false`).

Neue Indizes:

- `UQ_ExternalOAuthServiceTenantLogin`: eindeutig (`OAuthServiceId`, `TenantId`). Als Attribut am Modell, SQL Server
  filtert ihn selbst auf `TenantId IS NOT NULL`.
- `UQ_ExternalOAuthServicePlatformLogin`: eindeutig (`OAuthServiceId`) **gefiltert** auf `TenantId IS NULL`, also
  höchstens eine Plattform-Zeile je Dienst. Providerabhängig, darum in den `SyntaxHelper` von SqlServer und PostgreSql
  (Basic, CoreIdentity, CoreIdentityTree).

**Eigene Migrationen** (`dotnet ef migrations add` auf eurem Kontext) erzeugen das alles, sofern die SyntaxHelper wie
üblich registriert sind. Das SQL unten ist Referenz bzw. für Installationen ohne eigene Migrationen. Die
Repo-Snapshots des Sicherheitskontexts sind veraltet, darum hier keine Migration.

### 89.2 Vorher: doppelte Logins bereinigen (Pflicht)

Bisher gab es keinen eindeutigen Index. Doppelte Zeilen je Dienst und Mandant lassen das Anlegen von
`UQ_ExternalOAuthServiceTenantLogin` scheitern, **auch in einer generierten Migration**:

```sql
-- finden
SELECT OAuthServiceId, TenantId, COUNT(*) AS Anzahl
FROM ExternalOAuthServiceTenantLogins
GROUP BY OAuthServiceId, TenantId
HAVING COUNT(*) > 1;
```

Die gültige Zeile behalten (nicht widerrufen, sonst die jüngste) und die übrigen löschen. Die Spaltennamen sind
auf SQL Server und PostgreSQL gleich, unter PostgreSQL in doppelte Anführungszeichen setzen:

```sql
-- SQL Server: je Dienst und Mandant nur die beste Zeile behalten
WITH r AS (
    SELECT ExternalOAuthServiceTenantLoginId,
           ROW_NUMBER() OVER (PARTITION BY OAuthServiceId, TenantId
                              ORDER BY Revoked, ExternalOAuthServiceTenantLoginId DESC) AS n
    FROM ExternalOAuthServiceTenantLogins)
DELETE FROM ExternalOAuthServiceTenantLogins
WHERE ExternalOAuthServiceTenantLoginId IN (SELECT ExternalOAuthServiceTenantLoginId FROM r WHERE n > 1);
```

### 89.3 Schema

```sql
-- SQL Server
-- Ein Index auf TenantId blockiert ALTER COLUMN; der Name folgt der EF-Konvention, vorher pruefen.
DROP INDEX [IX_ExternalOAuthServiceTenantLogins_TenantId] ON [ExternalOAuthServiceTenantLogins];
ALTER TABLE [ExternalOAuthServiceTenantLogins] ALTER COLUMN [TenantId] int NULL;
CREATE INDEX [IX_ExternalOAuthServiceTenantLogins_TenantId] ON [ExternalOAuthServiceTenantLogins] ([TenantId]);
ALTER TABLE [ExternalOAuthServiceTenantLogins] ADD [CredentialJson] nvarchar(max) NULL;
ALTER TABLE [ExternalOAuthServiceTenantLogins] ADD [Inheritable] bit NOT NULL
    CONSTRAINT [DF_ExternalOAuthServiceTenantLogins_Inheritable] DEFAULT CAST(0 AS bit);
ALTER TABLE [ExternalOAuthServices] ADD [AllowPlatformCredentials] bit NOT NULL
    CONSTRAINT [DF_ExternalOAuthServices_AllowPlatformCredentials] DEFAULT CAST(0 AS bit);
CREATE UNIQUE INDEX [UQ_ExternalOAuthServiceTenantLogin] ON [ExternalOAuthServiceTenantLogins] ([OAuthServiceId], [TenantId])
    WHERE [TenantId] IS NOT NULL;
CREATE UNIQUE INDEX [UQ_ExternalOAuthServicePlatformLogin] ON [ExternalOAuthServiceTenantLogins] ([OAuthServiceId])
    WHERE [TenantId] IS NULL;
```

```sql
-- PostgreSQL
ALTER TABLE "ExternalOAuthServiceTenantLogins" ALTER COLUMN "TenantId" DROP NOT NULL;
ALTER TABLE "ExternalOAuthServiceTenantLogins" ADD "CredentialJson" text NULL;
ALTER TABLE "ExternalOAuthServiceTenantLogins" ADD "Inheritable" boolean NOT NULL DEFAULT FALSE;
ALTER TABLE "ExternalOAuthServices" ADD "AllowPlatformCredentials" boolean NOT NULL DEFAULT FALSE;
CREATE UNIQUE INDEX "UQ_ExternalOAuthServiceTenantLogin" ON "ExternalOAuthServiceTenantLogins" ("OAuthServiceId", "TenantId");
CREATE UNIQUE INDEX "UQ_ExternalOAuthServicePlatformLogin" ON "ExternalOAuthServiceTenantLogins" ("OAuthServiceId")
    WHERE "TenantId" IS NULL;
```

Ein generierter Migrationsschritt kann zusätzlich den bisherigen Index auf `OAuthServiceId` allein entfernen, weil der
neue zusammengesetzte Index ihn abdeckt. Das ist harmlos.

### 89.4 Für eigenen Code

- `ExternalOAuthServiceTenantLogin.TenantId` ist jetzt `int?`. Vergleiche und Joins gegen `int` brauchen einen Cast
  (`(int?)tenant.TenantId`). Eine Zeile mit `null` ist eine Plattform-Zeile: Die Mandantenfilter blenden sie aus, wer
  ohne Filter liest, muss sie bewusst behandeln.
- Login-Liste (Blazor, `ExternalOAuthServiceTenantLoginViewModel.TenantId`) ebenfalls `int?`.

### 89.5 Checkliste

- [ ] Doppelte Logins finden und bereinigen (89.2), **vor** der Migration
- [ ] Migration erzeugen bzw. SQL einspielen (89.3)
- [ ] Eigenen Code mit `ExternalOAuthServiceTenantLogin.TenantId` auf `int?` anpassen


## 90. ExternalServices: Zugangsdaten werden aufgelöst — Vererbung an der Zeile, Plattform-Rückfall, Token-Endpunkt — **Verhaltensänderung im Baum; Pflicht: Daten-Updates**

Phase 2 und 3 von `docs/Plan-ExternalServices-Credentials.md`, zusammen ausgeliefert.

### 90.1 Wie Zugangsdaten jetzt gefunden werden

Für einen Dienst und den aktuellen Mandanten (Token und feste Zugangsdaten kommen aus **derselben** Zeile):

1. **Baum:** über `UpwardsTenantTreeView` bis zur Wurzel die **nächste** Zeile mit `ParentLevel == 1 || Inheritable`.
   Das ist derselbe Mechanismus wie bei Settings und Plugins:
   - Eine vererbbare Zeile beim obersten Mandanten gilt für alle Nachkommen.
   - Eine eigene vererbbare Zeile bricht die Vererbung für den Teilbaum.
   - Eine eigene **nicht** vererbbare Zeile gilt nur für diesen Mandanten; seine Kinder erben weiter von oben.

   **Flach:** nur die eigene Zeile.
2. Sonst, wenn die Definition `AllowPlatformCredentials` hat: die Plattform-Zeile (`TenantId` null).
3. Trägt die gefundene Zeile `CredentialJson`, legt sie Benutzer/Client und Geheimnis auf die Verbindung, je nach
   Anmeldetyp:
   - Authorization-Code: nichts, die App steht an der Definition.
   - ApiKey: nur der Schlüssel, der Header-Name bleibt an der Definition.
   - Bearer: nur das Token.
   - Basic, Password-Grant, Client-Credentials: Benutzer bzw. Client und Geheimnis.
4. **Übergang:** Ohne solche Zeile gelten `ClientId`/`ClientSecret` der Definition wie bisher. Echte
   Zugangsdaten-Zeilen entstehen erst durch die neue Maske (Phase 4) bzw. den Zahlungs-Speicher (Phase 5).

Entschlüsselt wird mit dem Schlüssel des **Besitzers** der Zeile, bei der Plattform mit dem Systemschlüssel. Ein
neues Token gehört dem anfragenden Mandanten. Eine geerbte oder die Plattform-Zeile wird beim Erneuern **an Ort und
Stelle** aktualisiert: Wer dieselben Zugangsdaten benutzt, teilt sich das Token. Widerrufen kann ein Mandant nur
seine eigene Zeile. Eine Plattform-Zeile entsteht nie nebenbei aus einer Token-Anfrage.

### 90.2 Was sich ändert — Baum-Modell

**Bisher** benutzte ein Kind bei einem **globalen** oder vererbbaren Dienst still das Token (den Login) des nächsten
Elternteils. **Jetzt** nur noch, wenn dessen Zeile `Inheritable = 1` ist. Damit der Bestand gleich weiterläuft, setzt
das Update unten das Flag für die heutigen Fälle. Danach lässt sich die Weitergabe je Zeile verschärfen.

### 90.3 Token-Endpunkt

Client-Credentials (1), Basic-Client-Credentials (2) und Password-Grant (6) holen ihr Token jetzt am
**`TokenEndpoint`** (RFC 6749), nicht mehr am `AuthorizationEndpoint`. Die Telerik-Maske bot für diese Typen nur
das Feld `AuthorizationEndpoint` an, bestehende Daten tragen die Token-URL also dort. Übergang: Ist der
`TokenEndpoint` leer, gilt der `AuthorizationEndpoint`, mit einer Warnung im Log. Das Update unten verschiebt die URL.

### 90.4 Daten-Updates (Pflicht, einmalig, nach §89)

```sql
-- 1) Baum: heutige stille Mitbenutzung beibehalten (Logins globaler oder vererbbarer Dienste)
UPDATE l SET Inheritable = 1
FROM ExternalOAuthServiceTenantLogins l
JOIN ExternalOAuthServices s ON s.OAuthServiceId = l.OAuthServiceId
WHERE s.TenantId IS NULL OR s.Inheritable = 1;

-- 2) Globale Dienste mit Geheimnis: Plattform-Rückfall erlauben (vorbereitend; gilt für Plattform-Zeilen)
UPDATE ExternalOAuthServices SET AllowPlatformCredentials = 1
WHERE TenantId IS NULL AND ISNULL(ClientSecret, '') <> '' AND AuthenticationType <> 0;

-- 3) Token-URL der direkten Grants in den Token-Endpunkt
UPDATE ExternalOAuthServices SET TokenEndpoint = AuthorizationEndpoint
WHERE AuthenticationType IN (1, 2, 6) AND ISNULL(TokenEndpoint, '') = '';
```

```sql
-- PostgreSQL
UPDATE "ExternalOAuthServiceTenantLogins" l SET "Inheritable" = TRUE
FROM "ExternalOAuthServices" s
WHERE s."OAuthServiceId" = l."OAuthServiceId" AND (s."TenantId" IS NULL OR s."Inheritable" = TRUE);

UPDATE "ExternalOAuthServices" SET "AllowPlatformCredentials" = TRUE
WHERE "TenantId" IS NULL AND COALESCE("ClientSecret", '') <> '' AND "AuthenticationType" <> 0;

UPDATE "ExternalOAuthServices" SET "TokenEndpoint" = "AuthorizationEndpoint"
WHERE "AuthenticationType" IN (1, 2, 6) AND COALESCE("TokenEndpoint", '') = '';
```

Update 1 betrifft nur Baum-Installationen, im flachen Modell gibt es keine Vererbung (und `Inheritable` an
`ExternalOAuthServices` existiert dort nicht: dann nur `WHERE s.TenantId IS NULL`).

### 90.5 Für eigenen Code

- Wer `GetExternalOAuthServiceLogin` (Baum, `protected virtual`) überschreibt: Es liefert jetzt die Zeile nach
  90.1, gegebenenfalls die Plattform-Zeile, und liest ohne Mandantenfilter.
- Eigene Abfragen auf `ExternalOAuthServiceTenantLogins` ohne Filter müssen Plattform-Zeilen (`TenantId` null)
  bewusst behandeln (§89).

### 90.6 Checkliste

- [ ] Daten-Updates 90.4 einspielen (nach dem Schema aus §89)
- [ ] Baum: prüfen, welche Logins durch Update 1 vererbbar wurden, und die Weitergabe verschärfen, wo sie nicht gewollt
      ist
- [ ] Log nach „has no token endpoint“ durchsuchen: Diese Dienste noch auf den Token-Endpunkt umstellen


## 91. ExternalServices: Masken für Zugangsdaten — **kein Schema-Change; Schnittstellen erweitert**

Phase 4 von `docs/Plan-ExternalServices-Credentials.md`.

### 91.1 Blazor

- **Definition** (`ExternalServiceDialog`):
  - Nur noch, was zur Definition gehört: Endpunkte, Scope, die **App** bei Authorization-Code (Client-ID und
    -Secret) und der **Header-Name** bei ApiKey.
  - Die Direkt-Grants (Client-Credentials, Basic-Client-Credentials, Password) zeigen nur „Token endpoint“. Steht
    beim Öffnen nur der alte Authorization-Endpunkt, wird er übernommen.
  - Neu „Tenants without own credentials use the platform's“ (`AllowPlatformCredentials`), nur für Sysadmins und
    nur bei globalen Diensten.
  - Beim Ändern bleiben `ClientId`/`ClientSecret` der übrigen Typen an der Definition unangetastet. Sie gelten bis
    Phase 6 als Rückfall (§90).
- **Reiter „Credentials“** (ersetzt „Tenant logins“, `ExternalServiceCredentialsGrid`):
  - Je Zeile Besitzer (Mandant oder Plattform), ob Zugangsdaten gespeichert sind, ob ein Token da ist, ob die Zeile
    an Untermandanten weitergegeben wird (nur im Baum) und ob sie widerrufen ist.
  - „Set own credentials“ für den eigenen Mandanten, auch bei einem **globalen** Dienst; „Set platform credentials“
    nur für Sysadmins bei globalen Diensten.
  - Werte sind nur schreibbar: Leer lassen behält das Geheimnis. Geänderte Zugangsdaten verwerfen das
    zwischengespeicherte Token.
  - **Widerrufen** widerruft die eigene Zeile jetzt auch beim Anbieter (`IOAuthTokenService.RevokeAsync`). Die Zeile
    eines anderen Mandanten setzt ein Sysadmin nur lokal auf widerrufen.
  - Löschen entfernt Token und Zugangsdaten der Zeile.
  - Authorization-Code-Dienste haben keine festen Zugangsdaten. Dort zeigt der Reiter nur Tokens.

### 91.2 Telerik

- Die Direkt-Grants zeigen den Token-Endpunkt statt des Authorization-Endpunkts. Beim Speichern wird eine alte URL
  übernommen, wenn der Token-Endpunkt leer ist.
- Schalter „Plattform-Zugangsdaten als Rückfall“ (Sysadmin).
- **Kein Reiter für Zugangsdaten.** In Telerik bleiben `ClientId`/`ClientSecret` an der Definition pflegbar; die
  Auflösung liest sie als Rückfall (§90). Eigene, Plattform- und vererbte Zugangsdaten pflegt man in der Blazor-Maske.

### 91.3 Für eigenen Code

- `IOAuthTokenService` hat neu `RevokeAsync(string connectionName)` (bisher nur an `OAuthTokenService`). Eigene
  Implementierungen und Test-Attrappen ziehen nach.
- `IExternalServiceAdminHandler`: neu `SupportsCredentialInheritance`, `SaveCredentialsAsync`, `DeleteCredentialsAsync`;
  `ExternalOAuthServiceTenantLoginViewModel` mit `HasCredentials`, `HasToken`, `Inheritable`, `Editable`, `IsPlatform`;
  `ExternalOAuthServiceViewModel.AllowPlatformCredentials`.
- Die Komponente `ExternalServiceLoginsGrid` gibt es nicht mehr; an ihrer Stelle `ExternalServiceCredentialsGrid`.

### 91.4 Checkliste

- [ ] Eigene `IOAuthTokenService`-Implementierungen um `RevokeAsync` ergänzen
- [ ] Wer `ExternalServiceLoginsGrid` direkt eingebunden hat: auf `ExternalServiceCredentialsGrid` umstellen


## 92. Eigene Anbieter-Zugänge: Geheimnisse in der Zugangsdaten-Zeile — **kein Schema-Change**

Phase 5 von `docs/Plan-ExternalServices-Credentials.md`. Betrifft `ExternalServiceProviderCredentialStore` (eigene
Zugänge bei Payrexx, wallee, SumUp; §78–§83).

- **Speichern** (`SaveSecretAsync`): Der Dienst des Mandanten bleibt als Definition bestehen, trägt aber nur noch, was
  zu ihr gehört, nämlich den **Header-Namen** bei ApiKey. Benutzer (Basic) und Geheimnis gehen in die
  **Zugangsdaten-Zeile genau dieses Mandanten**, verschlüsselt mit seinem Schlüssel, `Inheritable = false`. Ein
  altes Geheimnis an der Definition wird dabei **geleert**, damit es nur eine Quelle gibt.
- **Lesen** (`GetCredentialAsync`): nur diese Zeile. Der Übergang über das Geheimnis an der Definition ist seit §93
  entfernt; der Start-Umzug (§93) zieht alte Geheimnisse vorher in die Zeile.
- **Unverändert:** nur genau der Mandant, nichts Geerbtes, keine Plattform-Zeile (§78.4). Eine OAuth-Anmeldung an der
  App der Plattform liest weiterhin das Token aus der Zeile des Mandanten.
- Die neue Blazor-Maske (§91) zeigt diese Zeilen im Reiter „Credentials“ des jeweiligen Dienstes.

**Für eigenen Code:** Wer `IProviderCredentialStore` selbst implementiert, ändert nichts. Wer die Geheimnisse dieser
Dienste selbst aus `ClientSecret` liest, liest künftig über den Speicher, denn nach einem erneuten Speichern ist
`ClientSecret` leer.


## 93. ExternalServices: Zugangsdaten nur noch aus der Zeile — Umzug beim Start, Telerik-Reiter — **Verhaltensänderung; kein Schema-Change**

Phase 6 von `docs/Plan-ExternalServices-Credentials.md`. Voraussetzung sind die Migrationen und Daten-Updates aus
§89/§90.

### 93.1 Umzug beim Start

`ExternalServiceCredentialMigrationService` (ein `BackgroundService`) läuft bei jedem Start einmal. Er wird mit jeder
Ausprägung des Sicherheitskontexts (flach, Identity, Baum) automatisch registriert, zusammen mit der
`IToolkitContextFactory`. Wer diese Factory selbst registriert, ruft `services.AddExternalServiceCredentialMigration()`.

Für jeden Dienst, an dessen Definition noch ein Konto hängt:

- **Besitzer:** Ein Dienst eines Mandanten zieht in die Zeile dieses Mandanten; ein globaler Dienst in die Zeile der
  **Plattform**. Beim globalen Dienst wird `AllowPlatformCredentials = true` gesetzt, denn die Mandanten haben das
  Geheimnis bisher mitbenutzt und tun es weiter.
- **Was umzieht:** das Geheimnis (`ClientSecret`) und bei Basic, Password-Grant und Client-Credentials auch der
  Benutzer bzw. Client (`ClientId`). Bei ApiKey bleibt `ClientId` als Header-Name an der Definition, bei
  Authorization-Code bleibt alles (das ist die App).
- **Schlüssel:** entschlüsselt wie bisher (global bzw. ohne Mandant mit dem Systemschlüssel, sonst mit dem des
  Mandanten), verschlüsselt mit dem Schlüssel des Besitzers der Zeile.
- **Baum:** Ein vererbbarer Dienst gibt sein Konto weiter; die neue Zeile bekommt dann `Inheritable = true`.
- **Vorhandene Zugangsdaten** einer Zeile werden nie überschrieben. Das Feld an der Definition wird trotzdem geleert.
- **Idempotent:** Was umgezogen ist, steht nicht mehr an der Definition. Ein Fehler wird geloggt (Error) und beim
  nächsten Start wiederholt; ein Konflikt beim Speichern (z.B. zwei Instanzen gleichzeitig) als Warnung.

### 93.2 Kein Rückfall mehr

- Die Auflösung (`ExternalServiceCredentials.Assign`) **leert** die Konto-Felder der Verbindung und legt nur die
  Zugangsdaten der Zeile darauf. Ein Rest an der Definition, etwa von einem älteren Import oder einer alten Maske,
  wirkt nicht mehr.
- `OAuthTokenService`: Direkt-Grants (Client-Credentials, Basic-Client-Credentials, Password) brauchen den
  `TokenEndpoint`. Fehlt er, wird das als Fehler geloggt und eine `InvalidOperationException` geworfen; der alte
  Rückfall auf den Authorization-Endpunkt ist weg. Die Daten-Updates aus §90 haben ihn bereits umgesetzt.
- `ExternalServiceProviderCredentialStore` liest nur die Zeile des Mandanten (§92).

### 93.3 Masken

- **Gemeinsamer Baustein** `ExternalServiceCredentialAdministration` (TenantSecurity, `Shared.ExternalOAuthServices`):
  Auflisten, Speichern und Finden einer Zeile nach denselben Regeln für Blazor und Telerik. Der Blazor-Handler nutzt
  ihn; sein Verhalten ändert sich nicht.
- **Telerik:**
  - Das Detail eines Dienstes in der Verwaltung ist jetzt ein Reiter-Paar „Parameter“ / „Zugangsdaten“
    (`ServiceAdminTabs`, `CredentialTable`).
  - „Zugangsdaten“ zeigt die eigene Zeile (Sysadmin: alle, auch die der Plattform), legt eigene bzw. Plattform-Zugangsdaten
    an (Plattform nur Sysadmin bei globalem Dienst), ändert, löscht und widerruft sie. Die eigene Zeile wird auch beim
    Anbieter widerrufen. Gespeicherte Werte kommen nie zurück in die Maske; ein leeres Geheimnis behält das gespeicherte.
  - Weitergabe an Untermandanten nur im Baum.
  - Der Definitions-Editor zeigt `ClientId` nur noch bei Authorization-Code und ApiKey, `ClientSecret` nur bei
    Authorization-Code, sonst einen Hinweis auf den Reiter.

### 93.4 Für eigenen Code

- Wer `ClientId`/`ClientSecret` eines Dienstes direkt aus der Tabelle liest (statt über `GetExternalService`), findet
  dort nach dem Umzug nur noch App bzw. Header-Name.
- Wer Dienste per Konfig-Export/-Import oder SQL anlegt, setzt das Konto nicht mehr an der Definition. Ein so
  gesetztes Geheimnis zieht der nächste Start in die Zeile.

### 93.5 Checkliste

- [ ] §89/§90 (Migrationen, Daten-Updates) sind eingespielt
- [ ] Nach dem ersten Start das Log auf Meldungen von `ExternalServiceCredentialMigrationService` prüfen
- [ ] Stichprobe: ein Dienst je Anmeldetyp liefert weiterhin ein Token bzw. eine Antwort
- [ ] Globale Dienste: prüfen, ob die Plattform-Zeile (und `AllowPlatformCredentials`) gewollt ist; sonst eigene
      Zugangsdaten je Mandant setzen und den Schalter abstellen
- [ ] Eigene Registrierung der `IToolkitContextFactory`: `AddExternalServiceCredentialMigration()` ergänzen


## 94. Weitergabe von Dienst-Definitionen pflegbar; Baum-ViewModels in Telerik ohne Konfiguration — **kein Schema-Change; Verhaltensänderung im Telerik-Baum**

### 94.1 `Inheritable` an der Dienst-Definition

Im Baum gibt `HierarchyExternalOAuthService.Inheritable` eine Definition an Untermandanten weiter: sie **sehen den
Dienst**. Bisher war das Flag nur über Tenant-Templates setzbar. Jetzt ist es in beiden Masken pflegbar:

- **Blazor:** Schalter im Dienst-Dialog („Sub-tenants see this service …“), nur im Baum und nur bei Diensten eines
  Mandanten. `IExternalServiceAdminHandler.SupportsDefinitionInheritance` ist neu, `ExternalOAuthServiceViewModel.Inheritable`
  ebenfalls.
- **Telerik:** Schalter „Für Untermandanten sichtbar“ im Definitions-Editor (`ExOsvcEdit`), gesteuert über
  `ViewData["DefinitionInheritance"]`, das `Index` und `ServicesTable` setzen.
- Ein globaler Dienst ist ohnehin für alle da; dort wird das Flag beim Speichern auf `false` gesetzt.
- **Zwei Schalter, zwei Bedeutungen:** Das Flag an der **Definition** entscheidet, ob Untermandanten den Dienst sehen.
  Das Flag an der **Zugangsdaten-Zeile** (§90) entscheidet, ob sie auch das Konto mitbenutzen.

Erkannt wird der Baum jetzt am Typ der Definition (`ExternalServiceCredentialAdministration.SupportsInheritance<TService>()`:
trägt sie eine Eigenschaft `Inheritable`?) und nicht mehr am Namen des Kontext-Interfaces. Das gilt für jede eigene
Ableitung der Baum-Entitäten. Die Methode `SupportsInheritance(Type contextType)` ist dadurch ersetzt.

### 94.2 Telerik: ViewModel-Typargumente folgen dem Entitätstyp

Die generischen Telerik-Controller (Plugins, Plugin-Konstanten, Mandanten, Mandanten-Settings) haben neben den
Entitätstypen ein ViewModel-Typargument. Die Entitätstypen kommen aus dem Sicherheitskontext. Das ViewModel kam bisher
nur aus `ViewConfig:CustomViewGenericArgs`, sonst galt die flache Vorgabe. Die Baum-Ansichten (`ANCTTUserView`)
erwarten aber die Baum-ViewModels. Ohne diesen Konfigurationseintrag wurden `Inheritable` bzw. `ParentTenantId` darum
weder angezeigt noch gespeichert.

Neu:

- `CustomGenericTypeArg(..., EntityParameter = "TWebPlugin")` bindet das ViewModel-Argument an den Typparameter der
  Entität.
- Ein ViewModel bekennt sich mit `[ViewModelForEntity(typeof(HierarchyWebPlugin<,,>))]` zu seiner Entität. Ein offener
  generischer Typ passt auf jede Schliessung, und es zählen auch Ableitungen der Entität.
- Reihenfolge der Auflösung (`AssemblyPartWithGenerics`): Kontext-Argumente, dann `CustomViewGenericArgs`, dann das
  nächstgelegene bekennende ViewModel, zuletzt die Vorgabe.
  - Gesucht wird in den geladenen Assemblies, die die Assembly der Vorgabe referenzieren.
  - Bekennen sich zwei ViewModels gleich nah zur selben Entität, wird ein Fehler geloggt und die Vorgabe genommen.
- Die vier Baum-ViewModels in `ANCTTUserView` tragen die Erklärung: `HierarchyWebPluginViewModel`,
  `HierarchyWebPluginConstantViewModel`, `HierarchyTenantSettingViewModel`, `HierarchyTenantViewModel`.

**Verhaltensänderung:** Wer die Telerik-Baum-Ansichten ohne `CustomViewGenericArgs` betreibt, bekommt jetzt die
Baum-ViewModels. `Inheritable` (Plugins, Konstanten, Settings) und `ParentTenantId` werden damit gelesen und beim
Speichern gebunden. Vorher blieben sie unverändert.

### 94.3 Für eigenen Code

- Eigene `IExternalServiceAdminHandler`-Implementierungen und Test-Attrappen ergänzen `SupportsDefinitionInheritance`.
- Wer `ExternalServiceCredentialAdministration.SupportsInheritance(Type)` aufgerufen hat, nimmt
  `SupportsInheritance<TService>()` mit dem Typ der Dienst-Definition.
- Eigene ViewModels für eigene Entitäten lassen sich mit `[ViewModelForEntity]` ebenso ohne Konfiguration einhängen.

### 94.4 Checkliste

- [ ] Telerik-Baum: einen vorhandenen Eintrag in `ViewConfig:CustomViewGenericArgs` prüfen. Er hat Vorrang und kann
      entfallen.
- [ ] Telerik-Baum: beim Bearbeiten eines Plugins, einer Konstante oder eines Settings bleibt `Inheritable` erhalten.
      Beim Mandanten bleibt der Eltern-Mandant erhalten.
- [ ] Baum: Dienste, die Untermandanten sehen sollen, auf „weitergegeben“ stellen. Die Vorgabe ist `false`.


## 95. MudBlazor-Admin-Maske: neuer Mandant bekommt einen eigenen Schlüssel — **kein Schema-Change**

### 95.1 Was sich ändert

`CipherExtensions.GetEncryptionKey` nimmt `Tenants.TenantPassword` als Schlüssel des Mandanten und fällt ohne ihn
auf den anwendungsweiten Schlüssel zurück. Ein Mandant ohne eigenen Schlüssel teilt ihn darum mit allen anderen
solchen Mandanten (anonyme Freigabe-Tickets, Plugin-Konstanten, verschlüsselte JSON-Settings).

Die Onboarding-Handler und die Telerik-Onboarding-Seiten setzen den Schlüssel immer. Die MudBlazor-Admin-Maske
(`/Security/Tenants`, `TenantAdminHandler.CreateTenantAsync`) hat ihn bisher nie gesetzt. Jetzt setzt sie ihn beim
**Anlegen** (`AesEncryptor.CreateKey()`, Base64), falls `TenantOptions.UpdateTenant` keinen gesetzt hat.

- Neuer Schalter `TenantOptions<TTenant>.GenerateTenantPassword`, Vorgabe `true`. Ein Host, der bewusst den
  gemeinsamen Schlüssel will, setzt ihn auf `false`.
- `UpdateTenantAsync` fasst den Schlüssel weiterhin nie an. Ein nachträglich gesetzter Schlüssel würde ausgegebene
  Tickets und verschlüsselte Werte unlesbar machen.
- Bestehende Mandanten ohne Schlüssel bleiben, wie sie sind.

### 95.2 Plugin-Konstanten mit `encrypt:` (Blazor)

`DbPluginFormatter` entschlüsselt die Konstante eines Mandanten mit eigenem Schlüssel zur Laufzeit mit diesem
Schlüssel. Die Blazor-Maske (`PlugInAdminHandler`) hat `encrypt:`-Werte aber immer mit dem anwendungsweiten
Schlüssel verschlüsselt. Bei einem Mandanten mit Schlüssel (Onboarding, jetzt auch Admin-Maske) war ein so
gespeicherter Wert zur Laufzeit nicht lesbar. Jetzt verschlüsselt die Maske wie Telerik: Mandant mit Schlüssel →
Mandantenschlüssel, global oder Mandant ohne Schlüssel → anwendungsweit. Der Handler bekommt dafür einen
`ILogger<IPlugInAdminHandler>` (per DI, nichts zu tun).

### 95.3 Telerik: `UseExplicitTenantPasswords` Vorgabe `true`

`SecurityViewsOptions.UseExplicitTenantPasswords` (`ViewConfig`) steht jetzt auf `true`. Damit:

- bekommt ein in der Telerik-Admin-Maske angelegter Mandant einen eigenen Schlüssel;
- verschlüsselt `PlugInConstController` `encrypt:`-Werte eines Mandanten mit Schlüssel mit diesem Schlüssel. Mit
  `false` wurden sie bisher anwendungsweit verschlüsselt und waren bei einem Mandanten mit Schlüssel (z.B. aus
  dem Onboarding) zur Laufzeit nicht lesbar.

Wer das alte Verhalten bewusst will, setzt `"UseExplicitTenantPasswords": false` in `ViewConfig`.

### 95.4 Checkliste

- [ ] Wer in `UpdateTenant` selbst einen Schlüssel setzt: er bleibt erhalten, nichts zu tun.
- [ ] Wer den gemeinsamen Schlüssel für neue Mandanten will: `GenerateTenantPassword = false` (Blazor) bzw.
      `UseExplicitTenantPasswords: false` (Telerik).
- [ ] Verschlüsselte Plugin-Konstanten von Mandanten mit Schlüssel, die bisher über die Blazor-Maske oder Telerik
      mit `false` gespeichert wurden, sind zur Laufzeit nicht lesbar gewesen. Einmal neu mit `encrypt:` eingeben.
- [ ] Altbestand: Mandanten ohne `TenantPassword` (ausser bewusst wie ADM) prüfen. Ein Nachtragen ist eine bewusste
      Entscheidung, weil alles bisher Verschlüsselte dann neu verschlüsselt werden muss.


## 96. Konfigurierbares DB-Schema für Security- und Plugin-Kontexte — **kein Schema-Change; BREAKING beim Anwenden der Baum-Migrationen**

Übernommen aus DEV (Schema-Support 01–12, `docs/issue-schema-*.md`), für Future_10 auf die konsolidierten Projekte
angepasst und um PostgreSQL ergänzt.

### 96.1 Was sich ändert

- Die Migrationen bleiben **schemalos**. Das Schema wird erst beim Anwenden bzw. zur Laufzeit gesetzt, so passt
  dieselbe Migration auf `dbo`/`public` und auf jedes pro Installation konfigurierte Schema.
- Handgeschriebenes SQL in Migrationen (Sichten, Funktionen, Prozeduren des Baum-Modells) verweist auf den
  Platzhalter `MigrationSchema.Placeholder` (`__SCHEMA__`). Ersetzt wird er vom schema-bewussten
  Migrations-Generator: `UseSchemaAwareMigrations(...)` aus `ITVComponents.EFRepo.SqlServer.Migrations` bzw.
  `ITVComponents.EFRepo.PostgreSql.Migrations`. Ohne konfiguriertes Schema ersetzt er durch `dbo` bzw. `public`.
- Laufzeit-SQL (Rollenbaum, Kind-Mandanten, Sequenzen) wird mit dem Schema des Kontexts qualifiziert, auf SQL Server
  wie auf PostgreSQL.
- Die Schema-Optionsklasse `SchemaAwareMigrationsOptionsExtension` liegt jetzt in `ITVComponents.EFRepo.Migrations`
  (statt `ITVComponents.EFRepo.SqlServer.Migrations`), weil beide Anbieter sie teilen.

### 96.2 Wer `UseSchemaAwareMigrations` braucht

| Fall | Nötig? |
|---|---|
| Host wendet die Migrationen des **Baum**-Security-Kontexts (`CoreIdentityTree`) auf eine Datenbank an, die sie noch nicht hat (neue DB, oder ein Stand vor `SetViewCode`/`RedeployAnchoredUpwardsRoleTree` bzw. PG `InitialTreeTenantBuild`) | **Ja, auch ohne eigenes Schema.** Diese Migrationen rufen `ConfigureViews(mb)` auf; ohne Generator bleibt `[__SCHEMA__]` bzw. `"__SCHEMA__"` im SQL und das Anwenden scheitert. |
| Bestehende DB, auf der diese Migrationen schon gelaufen sind | Nein. Bereits angewendete Migrationen laufen nicht erneut. |
| `dotnet ef migrations script` ab 0 für den Baum-Kontext | Ja, die Design-Time-Factory des Hosts muss den Generator einhängen. |
| Flacher Security-Kontext (`CoreIdentity`, `Basic`) ohne eigenes Schema | Nein, dort gibt es keinen Platzhalter. |
| **Eigenes Schema** für einen Security- oder Plugin-Kontext | Ja, sonst legen die Migrationen Tabellen und History-Tabelle in `dbo`/`public` an, während der Kontext im eigenen Schema sucht. |
| Eigene Kontexte/Datenbanken des Clients ohne eigenes Schema und ohne `__SCHEMA__` im eigenen Migrations-SQL | Nein, für sie ändert sich nichts. |

Eingehängt wird er überall, wo der Host Migrationen anwendet oder skriptet: im eigenen `Migrate()`-Pfad und in der
`IDesignTimeDbContextFactory`. Die Library wendet selbst keine Migrationen an.

```csharp
options.UseSqlServer(connectionString)
       .UseSchemaAwareMigrations(schema);          // ITVComponents.EFRepo.SqlServer.Migrations

options.UseNpgsql(connectionString)
       .UseSchemaAwareMigrations(schema);          // ITVComponents.EFRepo.PostgreSql.Migrations
```

- `schema`: `null`/leer = `dbo` bzw. `public`. Erlaubt ist ein Name oder ein Verweis (`->Pfad`, `:-->Pfad`).
- `ensureSchema: true` legt das Schema an, falls es fehlt. Vorgabe ist `false`, das Schema legt also der DBA an.
- Die History-Tabelle wandert ins konfigurierte Schema. Eine bestehende Installation, die auf ein eigenes Schema
  umzieht, muss `__EFMigrationsHistory` mitnehmen.
- In der Design-Time-Factory ist die Entry-Assembly das EF-Tooling. Verweise lösen dort in der Regel nicht auf:
  den Wert selbst aus der Konfiguration lesen und aufgelöst übergeben.
- Beide `UseSchemaAwareMigrations` haben dieselbe Signatur. In einer Datei nur den Namespace des jeweiligen Anbieters
  importieren.

### 96.3 Konfiguration zur Laufzeit

- **Security-Kontext:** `ActivationSettings.CustomSchema` (`"partner"`, `"->Database:Schema"` oder
  `":-->Database:Schema"`). Angewendet wird es im TenantSecurity-WebPart. Die Provider-WebParts und Onboarding lösen
  den Wert nur gleich auf. Ein Verweis ohne Wert wird als Warnung protokolliert, der Kontext läuft dann im
  Standard-Schema. Ohne `ContextSettings.ContextType` wird ein konfiguriertes Schema nicht angewendet (Warnung).
- **Plugin-Kontexte:** `CustomSchemaOptionsLoader<TContext>` in die `DbModelBuilderOptionsProvider`-Kette hängen.
  Verweise lösen über `NativeSettings` auf. Der `WebPartManager` hängt die App-Konfiguration dort an
  (`NativeSettings.AttachConfiguration`), so sehen beide Seiten dieselben Werte. Die App-Konfiguration hat dabei
  Vorrang vor `<EntryAssembly>.appsettings.json`.
- PostgreSQL: Der Schemaname wird im SQL in Anführungszeichen gesetzt und ist damit gross-/kleinschreibungsgenau.
  Am einfachsten Kleinbuchstaben verwenden.

### 96.4 Für eigenen Code

- Raw-SQL gegen einen Kontext mit eigenem Schema: `context.QualifiedObjectName(name)` (T-SQL-Schreibweise) oder
  anbieterneutral `context.DelimitedObjectName(name)` verwenden, nicht den nackten Namen.
- Eigenes Migrations-SQL mit Objektverweisen: `[__SCHEMA__].[Objekt]` (SQL Server) bzw. `"__SCHEMA__"."Objekt"`
  (PostgreSQL) schreiben. Dann braucht auch dieser Kontext den Generator.
- `SqlColumnsSyntaxHelper.ConfigureViews(mb)` / `PostgreSqlColumnsSyntaxHelper.ConfigureViews(mb)` / `DropViews(mb)`
  schreiben den Platzhalter. Ausserhalb einer Migration (Skript-Erzeugung, Tools) die Überladung mit
  ausdrücklichem Schema verwenden.

### 96.5 Checkliste

- [ ] Jeden `Migrate()`-Pfad und jede Design-Time-Factory des Baum-Security-Kontexts mit `UseSchemaAwareMigrations(...)`
      versehen, auch ohne eigenes Schema.
- [ ] Eigenes Schema gewünscht: `ActivationSettings.CustomSchema` setzen, Plugin-Kontexte mit
      `CustomSchemaOptionsLoader`, Migrationen mit demselben (aufgelösten) Schema anwenden.
- [ ] Schema existiert in der DB (oder `ensureSchema: true`).
- [ ] Umzug einer bestehenden Installation in ein anderes Schema: Objekte samt `__EFMigrationsHistory` verschieben,
      Baum-Sichten/-Funktionen per `ConfigureViews` im Zielschema neu anlegen.

## 97. Diagramm-Kacheln: Felder an der Serie — **kein Schema-Change; Verhaltensänderung bei unbekannten Serienfeldern**

Herkunft: `docs/ISSUE-MiniStore-ChartSeries-TooltipYValueFormat.md`.

### 97.1 Was sich ändert

Ein Eintrag in `series` darf neben `name` und `data` jetzt auch diese Felder tragen. Sie gelten für `chart.scriban`
und `chart.cscript`:

| Feld | Wirkung |
|---|---|
| `visible` | `false` blendet die Serie zu Beginn aus. |
| `tooltipYValueFormat` | Zahlenformat des Werts beim Überfahren, z. B. `N2`. Folgt der aktuellen Kultur. |
| `tooltipTitleFormat` | Titel beim Überfahren. Fehlt das Feld, gilt der Wert aus `chartOptions`. |
| `tooltipSubtitleFormat` | Untertitel beim Überfahren. Fehlt das Feld, gilt der Wert aus `chartOptions`. |

### 97.2 Verhaltensänderung

Diese Fälle ergeben jetzt eine Fehlermeldung in der Kachel. Das betroffene Diagramm wird dann **nicht** gezeichnet:

- Ein unbekanntes Feld in einer Serie. Bisher wurde es ohne Meldung ignoriert.
- Ein ungültiges Zahlenformat in `tooltipYValueFormat`, z. B. `X`.
- `tooltipYValueFormat` auf `pie`, `donut`, `rose` oder `radar`. MudBlazor 9.9.0 formatiert den Wert dort selbst, das
  Feld hätte keine Wirkung.
- Ein Formatfeld, das kein Text ist, oder ein `visible`, das weder `true` noch `false` ist.

### 97.3 Checkliste

- [ ] Bestehende Diagramm-Kacheln öffnen und prüfen, ob eine Serie andere Felder trägt als die oben genannten. Solche
      Felder hatten bisher keine Wirkung und können entfernt werden.
- [ ] Beträge in `bar`, `stackedBar` und `line`: je Serie `"tooltipYValueFormat": "N2"` ergänzen.

## 98. Dashboard: Kacheln laden einzeln — **kein Schema-Change; Verhaltensänderung in `DashboardHost`**

### 98.1 Was sich ändert

- Das Raster erscheint, sobald die Widget-Definitionen gelesen sind. Jede Kachel zeigt bis zu ihren Daten einen
  Platzhalter und wird einzeln gezeichnet, sobald ihre Abfrage fertig ist.
- Die Abfragen laufen weiterhin **nacheinander**. Zwischen zwei Kacheln werden Klicks bearbeitet, während einer
  einzelnen Abfrage bleibt der Circuit belegt.
- Eine Kachel mit fehlgeschlagener Abfrage hält die übrigen nicht auf.
- Speichern der Anordnung (Umsortieren, Breite, Entfernen) führt die Abfragen nicht mehr neu aus. Kacheln mit
  unveränderten Parametern behalten ihre Daten bis zum nächsten Laden der Seite.
- Neuer Parameter `PlaceholderHeight` (Vorgabe `160px`).

### 98.2 Zeitmessung im Log

`DashboardHost` schreibt auf Stufe `Information`:

- die Dauer für das Lesen der Widget-Definitionen,
- je Kachel die Dauer der Abfrage und des Zeichnens,
- die Gesamtdauer aller Kacheln.

### 98.3 Für eigenen Code

Keine Anpassung nötig. Eine Anwendung, die sich darauf verlassen hat, dass nach dem Speichern neue Zahlen dastehen,
muss die Seite neu laden.

## 99. Kompilierte Skripte bleiben gepuffert — **kein Schema-Change; Verhaltensänderung in `NativeConfiguration`**

### 99.1 Was falsch war

`NativeConfiguration` wertete jeden wiederholten Aufruf mit demselben Label als Änderung und leerte den Puffer der
ganzen Konfiguration. Diagnose-Abfragen wurden dadurch (etwa beim Dashboard und im Datei-Handler) fast bei jedem
Aufruf neu kompiliert. Jede Kompilierung kostet Zeit und lässt eine Assembly bis zum Prozessende im Speicher.

### 99.2 Was jetzt gilt

- Gleicher Text unter gleichem Label bleibt gepuffert.
- Ändert sich der Text unter einem Label, fällt nur die alte Fassung dieses Labels aus dem Puffer. Die Änderung wirkt
  beim nächsten Lauf.
- `CompileExpression` (`LinqFilter`) setzt bei einem wiederholten oder geänderten Label Usings und Referenzen nicht
  mehr zurück.
- Eine neue Referenz oder ein neues Using leert den Puffer weiterhin.
- Eine fehlgeschlagene Kompilierung wird beim nächsten Aufruf wiederholt. Das frühere Leeren hat das nebenbei bewirkt,
  jetzt ist es ausdrücklich so gebaut.

### 99.3 Weiterhin so

Kompilierte Skripte lassen sich nicht aus dem Speicher entfernen: `InteractiveAssemblyLoader.Dispose()` gibt in Roslyn
Scripting 5.9.0 nichts frei, und sein `AssemblyLoadContext` ist nicht entladbar. Der Speicher wächst jetzt nur noch mit
jeder geänderten Fassung einer Abfrage.

### 99.4 Für eigenen Code

Wer sich darauf verlassen hat, dass ein wiederholtes Label bei `CompileExpression` Usings oder Referenzen verwirft, muss
`NativeScriptHelper.ResetNativeScripts(configuration)` aufrufen. Sonst ist nichts anzupassen.

## 100. Der Plugin-Puffer wirkt auch ohne `IMemoryCache` — **kein Schema-Change; Verhaltensänderung in der Plugin-Fabrik**

### 100.1 Was falsch war

Die Plugin-Fabrik puffert je Mandant, was sie beim Auflösen eines Plugins liest: Init-Sequenzen aus `GlobalSettings`
und `TenantSettings`, die `WebPlugins`-Zeile, die generischen Parameter und die Konstanten. Dieser Puffer lag
ausschliesslich im `IMemoryCache` des Hosts. Ohne `IMemoryCache` war er abgeschaltet, und es gab dazu keine Meldung.

Ob ein Host einen `IMemoryCache` hat, hängt von seiner Einrichtung ab: `AddControllersWithViews`/`AddRazorPages` bringen
einen mit, `AddRazorComponents` nicht. In einem reinen Blazor-Host kostete deshalb jede Auflösung eines Fachkontexts
über die Plugin-Fabrik weit über hundert Datenbank-Abfragen. Beim Dashboard fiel das auf (je Kachel rund 130 ms), es
traf aber jede Maske und jeden Dienst, der einen Fachkontext least.

### 100.2 Was jetzt gilt

- Der Puffer liegt je Mandant in einem Singleton, das `InitializePluginSystem` registriert, in MVC- und Blazor-Hosts
  gleich. Er lebt so lange wie der DI-Container, nicht statisch im Prozess: Zwei Container in einem Prozess
  (Integrationstests, mehrere Hosts) teilen sich keine Plugin-Definitionen.
- Der `IMemoryCache` ist nur noch der Rückfall für Fabriken, die ohne `InitializePluginSystem` gebaut werden. Ein Host
  mit `IMemoryCache` puffert also nicht mehr dort. Damit fällt auch weg, dass der Puffer einmal am Tag verworfen wurde,
  und `Set` wirft nicht mehr, wenn der Host am Memory-Cache ein `SizeLimit` gesetzt hat.
- Ohne beides puffert die Fabrik wie bisher nicht. Das steht jetzt einmal je Prozess als `Warning` im Log.
- Ein Eintrag gilt weiterhin 30 Minuten, auch „gibt es nicht“ wird gepuffert.
- **Neu:** Ist der Schreib-Verfolger aktiv (`UseEntityTracker`, damit `IEntityChangeSignal`), wird ein Eintrag neu
  gelesen, sobald sich seit dem Lesen etwas am neuen Thema `EntityChangeTopics.PluginConfiguration` geändert hat:
  `WebPlugins`, generische Parameter, Konstanten, `GlobalSettings`, `TenantSettings` und `Tenants` (wegen der Vererbung
  im Mandantenbaum). Eine Änderung über die Masken wirkt dann beim nächsten Auflösen.
- Ohne Schreib-Verfolger wirkt eine solche Änderung erst nach Ablauf der 30 Minuten oder nach einem Neustart.

Die Ablage für serverseitige Cookies (`DefaultCookieService`) ist nicht betroffen. Sie braucht weiterhin einen
`IMemoryCache` und meldet ohne ihn `ServerCookiesSupported = false`.

### 100.3 Fabriken mit ausdrücklichem Mandanten

Eine Fabrik aus `GetFactory(explicitScope)` (z.B. in `ScriptedHealthCheck`) liest jetzt durchgehend mit dem genannten
Mandanten:

- `DbPluginsSelector` (flach und Baum) und `DbPluginFormatter` fragen den ausdrücklichen Mandanten **vor** dem Filter
  des Kontexts ab. Bisher gewann der Filter, sobald ein Benutzer angemeldet war, und die Fabrik las die Plugins und
  Konstanten des Benutzer-Mandanten statt des genannten. `GetFactory(explicitScope)` lehnt einen angemeldeten Benutzer
  schon ab (`ExplicitScopeSupported`); die Reihenfolge hängt jetzt aber nicht mehr an dieser Prüfung.
- Eine solche Fabrik hat ihren eigenen Puffer (`explicit:{Mandant}`) und teilt ihn nicht mit den normalen Anfragen
  dieses Mandanten. So kann eine abweichend gelesene Zeile nie bei Anfragen eines anderen Mandanten landen.

### 100.4 Für den Host

Nichts zwingend. Wer bisher `AddMemoryCache()` nur als Umgehung für diesen Fehler aufgerufen hat, kann den Aufruf
behalten oder entfernen.

Wer ohne Schreib-Verfolger arbeitet und bisher keinen `IMemoryCache` hatte, sieht eine neue Wirkung: Änderungen an
Plugins und Settings über die Masken greifen nicht mehr sofort, sondern spätestens nach 30 Minuten. Wer sofortige
Wirkung braucht, schaltet `UseEntityTracker` ein.

### 100.5 Für eigenen Code

Wer eigene Tabellen hat, deren Änderung die Plugin-Auflösung beeinflusst, hängt sie an das Thema:

```csharp
services.Configure<EntitySignalOptions<MySecurityContext>>(o =>
    o.Add(EntityChangeTopics.PluginConfiguration, typeof(MyPluginSetting)));
```

## 101. Server-Cookies werden je Container gepuffert — **kein Schema-Change; Verhaltensänderung in `DbCookieService`**

### 101.1 Was falsch war

Mit `UseServerCookies` legt `DbCookieService` lange Cookie-Werte in der Tabelle `ServerCookies` ab und schickt dem
Browser nur einen Verweis. Bei jeder Anfrage, die das Cookie liest, holte der Dienst die Zeile erneut aus der
Datenbank. Auf einem Dashboard waren das rund 20 gleiche Abfragen je Aufruf.

### 101.2 Was jetzt gilt

- Eine Server-Cookie-Zeile wird einmal geschrieben und nie geändert; ein neuer Wert bekommt einen neuen Schlüssel.
  Der Inhalt wird deshalb im neuen Singleton `ServerCookieBuffer` je (`Key`, `ValidThrough`) gepuffert. Er kann nicht
  veralten.
- `UseServerCookies` (flach und Baum) registriert den Puffer. Er lebt je DI-Container, nicht statisch im Prozess.
- Ein Eintrag fällt heraus, wenn das Cookie abläuft oder 30 Minuten nicht benutzt wurde. Ein nicht gefundenes Cookie
  wird nicht gepuffert.
- Ersetzt der Dienst ein Cookie, löscht er die alte Zeile per `ExecuteDelete` und nimmt sie aus dem Puffer.
- Ohne registrierten Puffer arbeitet `DbCookieService` wie bisher.

### 101.3 Für den Host

Nichts. Mehrere Instanzen eines Hosts sind unkritisch: Eine Instanz, die ein Cookie noch im Puffer hat, das eine
andere gelöscht hat, liefert nur einen Wert, auf den der Browser nicht mehr verweist.

## 102. Externe Anmeldung per Link; Rücksprungadressen nur noch innerhalb der Anwendung — **kein Schema-Change; Verhaltensänderung in den Identity-Seiten**

### 102.1 Start per Link

`Account/ExternalLogin` (Blazor) und `Identity/Account/ExternalLogin` (MVC) starten eine externe Anmeldung jetzt auch
per GET:

```
/Account/ExternalLogin?provider=MySecretProvider&returnUrl=/Kunden
```

Das ist für Anbieter gedacht, die nicht auf der Login-Seite aufgelistet sind, aber trotzdem funktionieren müssen.
Der Form-Post der Login-Seite funktioniert unverändert. Ein GET ohne `provider` führt wie bisher auf die Login-Seite.

Für beide Wege gilt jetzt dieselbe Prüfung (`ExternalLoginGuard.IsRemoteSchemeAsync` in IdentityShared): Der Anbieter
muss ein registriertes Remote-Schema sein (OpenId Connect, OAuth, WS-Federation usw.). Ob er auf der Login-Seite
erscheint, spielt keine Rolle. Lokale Schemata wie die Identity-Cookies werden abgelehnt. Ein unbekannter Anbieter
führt mit einer `Warning` im Log auf die Login-Seite.

### 102.2 Rücksprungadressen

Über einen Link kann jeder eine beliebige `returnUrl` mitgeben. Deshalb gelten jetzt nur noch Adressen innerhalb der
Anwendung: app-relative Pfade (`/x`, `~/x`) und absolute Adressen unterhalb der Basisadresse. Alles andere,
auch `//fremder-host`, führt mit einer `Warning` im Log auf die Startseite.

- **MVC:** `ExternalLogin` prüft per `Url.IsLocalUrl`, bevor es zum Anbieter geht. Der Rückweg nutzte schon
  `LocalRedirect`.
- **Blazor:** Die Seiten leiteten bisher ungeprüft weiter, auch ohne den neuen Link-Start. Das war eine offene
  Weiterleitung. Jetzt prüfen `Login`, `LoginWith2fa`, `LoginWithRecoveryCode`, `Logout`, `ExternalLogin` und
  `ExternalLoginCallback` die Adresse. `Logout` ohne `returnUrl` führt wie bisher auf `Account/Logout`.

### 102.3 Für den Host

Nichts. Wer Rücksprungadressen auf eine andere Anwendung oder Domäne gesetzt hat, landet jetzt auf der Startseite.
Das Log zeigt dann die abgelehnte Adresse.

## 103. `SecurityModificationInterceptor` löscht nichts doppelt und räumt nach Fehlschlägen auf — **kein Schema-Change; Fehlerbehebung**

### 103.1 Was falsch war

Der Interceptor merkt sich beim Speichern die Abhängigen gelöschter Rollen, Vererbungen, Rechte und TenantUser und
löscht sie in einem zweiten `SaveChanges`. Er löschte dabei auch Zeilen, die schon weg waren:

- Löschte der Aufrufer die Abhängigen selbst im selben Speichern (z.B. `TenantUserRoles` und `TenantUsers` beim
  Abgleich eines externen Logins), hängte das Nach-Speichern die bereits gelöschten Zeilen wieder an.
- Bei mehrstufiger Vererbung (A → B → C) erfasste das Nach-Speichern die Kinder ein zweites Mal.

In beiden Fällen endete das Nach-Speichern mit einer `DbUpdateConcurrencyException`, obwohl das eigentliche
Speichern schon durch war. Der Aufrufer bekam trotzdem den Fehler. Ausserdem blieben nach einem gescheiterten
`SaveChanges` die gesammelten Aktionen liegen und liefen beim nächsten, unabhängigen Speichern mit.

### 103.2 Was jetzt gilt

- Lösch-Aktionen überspringen Einträge, die schon `Detached` (im vorigen Speichern gelöscht) oder `Deleted` sind.
- Scheitert ein `SaveChanges` oder wird es abgebrochen, verwirft der Interceptor alles Gesammelte. Wurde dabei etwas
  verworfen, steht eine `Warning` im Log.
- Nachgespeichert wird nur noch, wenn die Aktionen tatsächlich etwas geändert haben.
- Das verschachtelte Nach-Speichern bleibt: Erst darüber wandern neue Ableitungen über mehrere Stufen weiter.

### 103.3 Für den Host

Nichts. Wer als Umgehung nur noch den Principal gelöscht und die Abhängigen dem Interceptor überlassen hat, kann
das so lassen oder wieder selbst löschen; beides funktioniert.

## 104. Der Mandantenbaum wird je Kontext einmal gelesen — **kein Schema-Change; Performance**

### 104.1 Was falsch war

Die globalen Filter des Baum-Kontexts bekommen `CurrentTenantTree` (Mandant und übergeordnete Mandanten) als
Parameter. Die Eigenschaft war eine Abfrage auf `UpwardsTenantTree`, und EF zählt eine Parameter-Sammlung bei jeder
Ausführung neu auf. Jede gefilterte Abfrage kostete dadurch eine zusätzliche Rundreise zur Datenbank. Im
MiniStore-Log waren das 115 `ParentTenantId`-Abfragen für einen Seitenaufruf.

### 104.2 Was jetzt gilt

- Der Kontext liest die Ids einmal und merkt sie sich, getrennt nach Mandant, `FilterAvailable` und `ShowAllTenants`.
  Davon hängt der Filter der Baum-Sicht ab.
- `SaveChanges` und `SaveChangesAsync` verwerfen den Merker, weil ein Schreibvorgang einen Mandanten angelegt oder
  verschoben haben kann.
- Das erzeugte SQL bleibt gleich. Der Merker lebt so lange wie der Kontext, also einen Vorgang lang (Lease aus der
  Context-Factory).
- Liest ein anderer Kontext den Baum um, sieht ein bereits laufender Kontext das erst nach seinem nächsten
  `SaveChanges` oder als neuer Kontext.

### 104.3 Für den Host

Nichts.

## 106. Sprache je Mandant; Zeitzone und Sprache werden im Baum vererbt — **Schema-Change; Breaking; Verhaltensänderung**

### 106.1 Was neu ist

- **`Tenants.Culture`** (`nvarchar(16)`, nullbar): die Kultur, in der ein Mandant Dokumente ausgibt (Belege,
  Abschlüsse, Mails, Rechnungen). Gespeichert wird sie, **wie gewählt**: spezifisch (`de-CH`, `de-DE`) oder nur als
  Sprache (`de`). Zur Ortseinstellung eines Mandanten gehört auch sein Format — ein Laden in Zürich und einer in
  München auf demselben Host unterscheiden sich darin, und das kann `CultureOptions.MapCulture` als Zuordnung des
  ganzen Hosts nicht leisten. Leer heisst: geerbt. Eine Datenmigration ist nicht nötig.
- **`ISecurityRepository.GetTenantLocale(scope)`** liefert die *gespeicherten* Werte `TimeZone` und `Culture`.
  Ist ein Wert am Mandanten leer, gilt der des nächsten übergeordneten Mandanten, der einen hat; jeder Wert wird
  für sich vererbt. `null` heisst: nirgends gesetzt.
  - Baum (`TreeShared`): **eine** Abfrage über `UpwardsTenantTreeView` ⨝ `Tenants`, sortiert nach `ParentLevel`,
    die Auswahl je Wert im Speicher. Ob die Zeitzone von ganz oben und die Sprache von der Filiale kommt, kostet
    nichts zusätzlich.
  - Flach (`Shared`): nur der Mandant selbst.
  - DB-los (`SettingsSecurityRepository`, `JsonSettingsSecurityRepository`): nichts gespeichert, beide `null`.
  - Ein unbekannter Mandant wirft, wie bisher `GetTimeZoneHelper`.
- **`ITenantLocaleResolver`** (neu, `ITVComponents.WebCoreToolkit.Localization`, scoped, registriert über
  `WebPartInit` bzw. `services.AddTenantLocaleResolver()`): ergänzt die Vorgaben des Hosts.
  - `GetTimeZone(scope)` — gespeichert/geerbt, sonst `TimeZoneInfo.Local`.
  - `GetUICulture(scope)` — gespeichert/geerbt, **wie gespeichert**, sofern der Host ihre *Sprache* unter den
    `SupportedUICultures` der `RequestLocalizationOptions` führt. Auch eine Ausprägung, die er nicht eigens führt,
    gilt (`de-AT` bei `de-CH`/`de-DE`): die Texte findet der Localizer über seinen Rückfall `de-AT` → `de` →
    neutrale Ressource → Schlüssel, das Format bleibt das des Mandanten. Sonst `DefaultRequestCulture`, sonst die
    erste unterstützte. Eine gespeicherte Sprache, die der Host gar nicht anbietet, oder ein ungültiger Wert wird
    geloggt.
  - `GetCulture(scope)` — `GetUICulture` durch `CultureOptions.MapCulture`, für Zahlen und Datum. Nur als Sprache
    gespeichert bekommt so sein Format (`de` → `de-CH`); eine spezifische Kultur ohne Zuordnung bleibt, wie sie
    ist (die Anpassungen aus `ConfigureCulture` greifen trotzdem).
  - `SupportedCultures` — die wählbaren Kulturen: die `SupportedUICultures` des Hosts, wie konfiguriert, ohne
    Doppelte. Wer `de-CH` und `de-DE` anbietet, lässt beide wählen; wer nur `de` anbietet, nur `de`.
  - `FindSupportedCulture(culture)` — der passende Eintrag daraus (gleichnamig, sonst gleiche Sprache), zum
    Vorbelegen einer Auswahl mit der UI-Kultur.
  - Braucht keinen angemeldeten Benutzer: tauglich für Webhooks, anonyme Freigaben, Hintergrunddienste.
- **Erfassung:** MudBlazor-Onboarding (`BillingProfileForm`: Sprache, vorbelegt mit der passenden UI-Kultur, und Zeitzone),
  Telerik-Onboarding (`_RegisterCompany`: Sprache neu; die Zeitzone wurde dort schon abgefragt, aber **nie
  gespeichert** — behoben). Nachträglich in der MudBlazor-Mandantenverwaltung (`TenantDialog`). Beide Werte landen
  am **Tenant**, nicht am Firmenprofil.

### 106.2 Breaking

`ISecurityRepository.GetTenantLocale` hat **bewusst keine Default-Umsetzung**: ein Repository, das sie vergisst,
soll nicht übersetzen, statt still „nichts gesetzt“ zu melden. Wer ein eigenes `ISecurityRepository` (oder einen
Decorator, eine Testattrappe) hat, setzt sie um — ein Decorator reicht durch.

### 106.3 Verhaltensänderung

`GetTimeZoneHelper` im **Baum**-Kontext vererbt jetzt: eine Filiale ohne eigene Zeitzone bekam bisher die des
Servers, jetzt die des nächsten übergeordneten Mandanten mit Zeitzone.

### 106.4 Für den Host — manuelles SQL

Die Security-Snapshots im Repo hinken hinterher; deshalb SQL statt generierter Migration.
Die Spalte gehört in **jeden** Security-Kontext (Basic, CoreIdentity, CoreIdentityTree).

```sql
-- SQL Server
ALTER TABLE [Tenants] ADD [Culture] nvarchar(16) NULL;
```

```sql
-- PostgreSQL
ALTER TABLE "Tenants" ADD "Culture" character varying(16) NULL;
```

**Nur Baum-Kontext (`CoreIdentityTree`), Pflicht:** `GetChildTenantsWithPermsProc` und
`GetChildTenantsWithPermsByVpIdProc` (PostgreSQL: die gleichnamigen Funktionen) lesen `Tenants` mit fester
Spaltenliste und werden über `Tenants.FromSqlRaw(…)` materialisiert. Ohne Neuausrollen fehlt `Culture` im Ergebnis
und die Abfrage scheitert. Neu ausrollen mit einer eigenen, leeren Migration, die
`SqlColumnsSyntaxHelper.ConfigureViews(migrationBuilder)` bzw. `PostgreSqlColumnsSyntaxHelper.ConfigureViews(migrationBuilder)`
aufruft (wiederholbar; mit eigenem Schema wie in §96 über `UseSchemaAwareMigrations`). Die Reihenfolge ist egal,
solange beides vor dem ersten Start mit dem neuen Paket passiert.

### 106.5 Verwenden

```csharp
// z.B. beim Erzeugen eines Belegs, ohne angemeldeten Benutzer
var culture = localeResolver.GetUICulture(tenantScope);      // Texte/Ressourcen
var format  = localeResolver.GetCulture(tenantScope);        // Zahlen/Datum
var zone    = localeResolver.GetTimeZone(tenantScope);
```

## 107. Kultur-Präfix fällt auf die Elternsprache zurück — **kein Schema-Change; Verhaltensänderung**

### 107.1 Der Fall

Ein Host mit den Sprachen `de`, `fr`, `it`, `en` brachte `Accept-Language: fr-FR` richtig nach `fr`, die
Adresse `/c/fr-ch/…` aber nicht: `CulturePathMiddleware` verglich das Segment nur genau mit den unterstützten
Kulturen, verwarf `fr-ch` und schrieb eine Warnung; die Seite kam in der Sprache von Cookie,
`Accept-Language` oder Vorgabe. Den Rückfall auf die Elternkultur macht ASP.NET erst in
`RequestLocalizationMiddleware`, und dort kam der Kandidat nie an.

### 107.2 Was jetzt gilt

- Ein genauer Treffer (ohne Rücksicht auf Gross-/Kleinschreibung) gilt wie bisher, in der konfigurierten
  Schreibweise.
- Sonst gilt eine Kultur als **abgedeckt**, wenn `RequestLocalizationOptions.FallBackToParentUICultures`
  gesetzt ist (Vorgabe von ASP.NET: `true`) und ein Glied ihrer Elternkette (`fr-CH` → `fr`) in der Liste
  steht. Derselbe Schalter, dem `Accept-Language` folgt — wer ihn abschaltet, bekommt den Rückfall auch über
  den Pfad nicht.
- Weitergereicht wird die **angefragte** Kultur in üblicher Schreibweise (`fr-CH`), nicht die Elternsprache.
  Den Rückfall macht `UseRequestLocalization()`, und zwar für Format (`Culture` gegen `SupportedCultures`)
  und Texte (`UICulture` gegen `SupportedUICultures`) getrennt. Ein Host, der `fr-CH` als Format führt und
  für Texte nur `fr`, bekommt damit Schweizer Zahlen mit französischen Texten — bei einem Kürzen auf `fr`
  in der Middleware ginge das Format verloren.
- `PathBase` trägt das Präfix weiterhin, wie es geschrieben war (`/c/fr-ch`).
- Gewarnt wird nur noch, wenn auch die Elternkette nichts trifft (`/c/es-ES/…` bei `de, fr`).

### 107.3 Für den Host

Nichts zu tun. Wer `FallBackToParentUICultures`/`FallBackToParentCultures` ausdrücklich auf `true` setzt,
kann das lassen oder streichen — es ist die Vorgabe.

## 108. Sprach-JSON zeigt nie mehr den Rohwert; Auszahlungs-Reiter in vier Sprachen — **kein Schema-Change; Verhaltensänderung**

### 108.1 Der Fall

Der Auszahlungs-Reiter im Firmenprofil (`TenantPayoutProfileModule`) führte seine Texte als Sprach-JSON mit
`en` und `de`, ohne `Default`. Wer die Seite auf Französisch oder Italienisch öffnete, sah statt der Texte das
JSON: `StringExtensions.Translate` gab den Rohwert zurück, wenn weder die Sprache noch `Default` im Datensatz
stand.

### 108.2 Was jetzt gilt

- **`Translate` (Sprach-JSON):** genaue Kultur → Sprache (`de-CH` → `de`) → `Default` → **`en` → erster
  Eintrag**. Der Rohwert erscheint nur noch bei einem Datensatz, der sich nicht lesen lässt oder leer ist. Der
  Rückfall über `en`/den ersten Eintrag steht einmal je Datensatz und Prozess als Warnung im Log — der
  Datensatz braucht dann ein `Default` oder die fehlende Sprache.
- **Invariante Kultur** (leerer Kulturname): gilt jetzt als `Default`, statt den Übersetzungspfad zu
  überspringen.
- **`DictionaryExtensions.TryTranslate`** (neu) unterscheidet einen Treffer (Kultur, Sprache, `Default`) vom
  Rückfall; `Translate<T>` nimmt den Rückfall dazu und gibt den mitgegebenen Vorgabewert nur noch für ein leeres
  Dictionary zurück.
- **`TenantPayoutProfileModule`** liest seine Texte aus Ressourcen (`Resources/PayoutProfileMessages`, en
  neutral, de, fr, it) und gibt sie fertig übersetzt heraus. Das Sprach-JSON bleibt die Konvention für Texte
  aus der Konfiguration (Navigation, Aufgaben-Masken, Module eines Hosts); Code in einer Assembly nimmt
  gewöhnliche Ressourcen und bekommt deren Rückfall `fr-CH` → `fr` → neutral mit.

### 108.3 Für den Host

Nichts zu tun. Wer eigene Module mit Sprach-JSON führt, gibt ihnen am besten ein `Default` mit — oder, wenn das
Modul Code in einer eigenen Assembly ist, gleich Ressourcen.

## 109. Abmelden unter `/c/{sprache}`; Sprache und Zeitzone im Firmenprofil — **kein Schema-Change; Verhaltensänderung**

### 109.1 Abmelden unter einem Kultur-Präfix

**Der Fall:** Wer unter `/c/de/…` unterwegs war, blieb nach `/Account/Logout` angemeldet.

**Ursache:** `UseCulturePath()` läuft vor `UseAuthentication()` und schiebt das Präfix nach `PathBase`. Der
Pfad eines Anmelde-Cookies richtet sich nach `PathBase`: Das Abmelden unter `/c/de` löschte das Cookie mit
`Path=/c/de`, während das bei einer Anmeldung ohne Präfix geschriebene Cookie unter `/` stehen blieb. Umgekehrt
galt eine Anmeldung unter `/c/de` nur unter diesem Präfix.

**Was jetzt gilt:** `AddCulturePath()` gibt jedem Cookie-Anmeldeschema (auch Identitys Application-,
External- und 2FA-Cookies) einen `CulturePathCookieBuilder`. Der Cookie-Pfad folgt weiter `PathBase`,
nur ohne das Kultur-Präfix (`/c/de` → `/`, `/app/c/de-CH` → `/app`). Beim Abmelden unter einem Präfix wird
zusätzlich ein früher dort geschriebenes Cookie gelöscht. So bleibt niemand an einem Altbestand angemeldet.

- Ein ausdrücklich gesetzter `Cookie.Path` bleibt unangetastet (Debug-Meldung).
- Ein eigener Cookie-Builder bleibt ebenfalls unangetastet. Dazu steht eine Warnung im Log: Unter einem Präfix
  kann sein Pfad das Präfix enthalten. Abhilfe ist ein ausdrücklicher `Cookie.Path`.
- Mit `EventsType` (Ereignisse aus DI) entfällt nur das Aufräumen alter Cookies beim Abmelden (Debug-Meldung).
  Der Pfad stimmt trotzdem.
- Das Antiforgery-Cookie ist nicht betroffen. Es bleibt je Präfix, und das stört nicht, weil Formular und
  Cookie immer unter demselben Präfix entstehen.

### 109.2 Sprache und Zeitzone im Firmenprofil

`/Onboarding/BillingProfile` zeigt jetzt dieselben Felder für Sprache und Zeitzone wie die Erfassung beim
Onboarding (gemeinsame Komponente `TenantLocaleFields`). Gespeichert werden sie am **Mandanten**, mit dem
Speichern des Profils und unter derselben Berechtigung (`Onboarding.Admin.BillingProfile.Write`). Gezeigt
wird der gespeicherte Wert, nicht der aufgelöste: Leer heisst geerbt.

- `BillingProfileAdminViewModel.Culture` / `.TimeZone` sind neu und nur in der Detail-Projektion gefüllt.
- `IOnboardingAdminHandler.NewBillingProfileAsync` (neu) liefert das leere Profil eines Mandanten ohne
  Profil, samt seiner Sprache und Zeitzone. Sonst würde das erste Speichern sie leeren.
- Ungültige Werte werden wie beim Onboarding nicht gespeichert (Warnung im Log, der Mandant erbt).

### 109.3 Für den Host

Nichts zu tun. Wer `IOnboardingAdminHandler` selbst implementiert, ergänzt `NewBillingProfileAsync`. Nach dem
Update meldet man sich am besten einmal ab und wieder an. Ein unter einem Präfix gespeichertes Alt-Cookie
verschwindet beim nächsten Abmelden unter diesem Präfix.

## 110. IPC über Named Pipe; Identität und Typen am Message-Server — **kein Schema-Change; Verhaltensänderung**

Auslöser ist der Update-Dienst für Client-Anwendungen (`docs/ISSUE-MiniStore-UpdateService.md`). Das ist ein
Windows-Dienst unter LocalSystem, mit dem sich die Anwendung lokal verbindet. Dieser Abschnitt beschreibt nur den
Transport. Den Update-Dienst selbst gibt es noch nicht.

### 110.1 Neues Paket `ITVComponents.InterProcessCommunication.NamedPipe`

Ein weiterer Hub-Transport neben InMemory und gRPC. Die Hub-Verbindung läuft über eine lokale Named Pipe, die
Objekt-Kommunikation bleibt in MessagingShared. Der Endpunkt hängt wie die anderen an einem `IServiceHubProvider`
(`MessageServiceHub`), die Transporte lassen sich also kombinieren: Ein Pipe-Client erreicht einen InMemory- oder
gRPC-Dienst und umgekehrt, auch mit Events.

- **`NamedPipeHubEndPoint`** (Plugin) öffnet die Pipe. Hält schon ein anderer Prozess den Namen, startet der Hub
  nicht und schreibt einen Fehler ins Log.
- **ACL der Pipe:** Vorgabe sind alle angemeldeten Konten (`S-1-5-11`), also Benutzer, Dienste, geplante Aufgaben
  und Web-Anwendungen. Neue Pipe-Instanzen anlegen darf kein Client, Zugriff über das Netzwerk ist gesperrt.
  `allowedClients` nimmt SIDs oder Namen. Für eingebaute Gruppen besser SIDs verwenden: Ihre Namen hängen von der
  Sprache von Windows ab.
- **Identität:** Der Hub liest sie beim Betriebssystem, nicht beim Client: Benutzer, Gruppen (SID und Name),
  Sitzung, Prozess-Id und Programmpfad (`PipeClaimTypes`). Der Client verbindet sich anonym und immer unter dem
  Konto seines Prozesses, auch wenn der Thread gerade jemanden impersoniert. Der Hub impersoniert nie.
- **Berechtigung:** Optional über `IPipeHubAuthorizer`. Die Standard-Umsetzung `SecurityRepositoryPipeAuthorizer`
  liest Benutzer, Rollen und Berechtigungen aus der Service-Konfiguration, wie die angemeldeten InMemory- und
  gRPC-Hubs. Benutzer und Gruppen kommen als Labels (`PipeUserNameMapper`).
  - Aufrufen, Suchen und einen Rückkanal registrieren: `ConnectAnyService` oder eine Berechtigung mit dem Namen
    des Dienstes.
  - Einen eigenen Dienst registrieren: `ActAsService`, und nur mit `AllowRemoteServices`.
  - Ein unbekannter Client wird sofort getrennt.
- **Regeln je Verbindung:**
  - Ein Pipe-Client registriert nur einen Rückkanal, mit einer GUID als Namen.
  - Einen fremden Rückkanal ruft nur der Dienst auf, für den er antwortet.
  - Alles, was ein Client registriert hat, verschwindet mit seiner Verbindung.
- **`NamedPipeClient` / `NamedPipeServer`:** Der Server ist ab Werk streng (§110.2). Ein Client kann prüfen, wem
  die Pipe gehört (`ExpectedServerOwner`, z. B. `S-1-5-18` für einen Hub unter LocalSystem).

### 110.2 `MessageServer`: Identität und Argumenttypen (Opt-in)

- **`TrustClientIdentity`**, Vorgabe `true`. Bisher galt immer: Eine Identität, die der Client in seiner Anfrage
  mitschickt, schlägt die des Hubs. Mit `false` zählt nur die Identität des Hubs. `NamedPipeServer` setzt `false`.
- **`RestrictArgumentTypes`**, Vorgabe `false`. Mit `true` lädt der Server nur Argumenttypen, die per
  `JsonHelper.RegisterManualType` angemeldet sind; die Grundtypen sind es ab Werk. Ein anderer Typ kommt als `null`
  an. `NamedPipeServer` setzt `true`.
- **`MayUseEventChannel`** (virtuell, Vorgabe: immer erlaubt). Damit kann ein Transport verhindern, dass jemand
  Events für den Rückkanal eines anderen bestellt oder abbestellt.
- Eine Anfrage, die sich nicht lesen lässt, wird jetzt mit Warnung im Log abgelehnt. Bisher ging die Exception in
  den Transport.

**Wichtig beim Kombinieren:** Die Identität aus der Pipe kommt bei jedem Dienst an. Ein InMemory- oder gRPC-Server
übernimmt aber weiterhin eine Identität, die der Client mitschickt, solange er nicht selbst
`TrustClientIdentity = false` setzt.

### 110.3 `SerializedException`: Zusatzangaben ohne Namen

Die Zusatzangaben einer Server-Exception (`CollectedInformation`) können beim Client ohne Schlüssel ankommen.
Bisher warf der Client dann eine `ArgumentNullException` und zeigte die eigentliche Fehlermeldung des Servers
nicht, z. B. bei einer `SecurityException`. Jetzt überspringt er solche Einträge mit Warnung im Log. Meldung, Typ
und Stacktrace kommen an. Die Zusatzangaben selbst gehen weiterhin verloren. Das zu beheben, ändert das Format auf
der Leitung und ist offen.

### 110.4 `JsonSettingsSecurityRepository`: einheitlicher Vergleich

Alle Abfragen über Labels (angemeldet, Berechtigungen, eigene Angaben, Benutzer-Ids) laufen jetzt durch eine
Stelle:
- Benutzer- und Rollennamen werden ohne Gross-/Kleinschreibung verglichen. Bisher konnte ein Benutzer als nicht
  angemeldet gelten, obwohl er Berechtigungen gehabt hätte.
- Ein Benutzer ohne `AuthenticationType` in der Konfiguration gilt auch bei den Berechtigungen für jede
  Authentifizierungsart. Bisher galt das nur für „angemeldet“.

**Für den Host:** Prüfen, ob die Service-Konfiguration Benutzer ohne `AuthenticationType` enthält, die bisher
bewusst keine Berechtigungen bekommen sollten. Sie bekommen jetzt die ihrer Rollen.

## 111. GenericService: Sitzungswechsel, Startfehler — **kein Schema-Change**

Vorarbeit für den Update-Dienst (`docs/ISSUE-MiniStore-UpdateService.md`, Phase 1).

### 111.1 Sitzungswechsel für Plugins

- **`ITVComponents.GenericService`** (plattformneutral, ohne neue Abhängigkeit) bietet `IServiceSessionEvents` an:
  Anmelden und Abmelden, Sperren und Entsperren, Konsole und Remote verbunden bzw. getrennt (`ServiceSessionChange`).
  Ein Plugin bekommt das Objekt über einen Konstruktorparameter namens `serviceSessionEvents`. Unter Linux, in der
  Konsole und beim Debuggen ist `Active` false, und es kommt nichts.
- **Neues Paket `ITVComponents.GenericService.Windows`** liefert die Benachrichtigungen:
  `Service.Run(args, h => h.UseGenericWindowsService())` statt `h.UseWindowsService()`. Ausserhalb eines
  Windows-Dienstes ändert es nichts.
- GenericService selbst bleibt bewusst ohne `Microsoft.Extensions.Hosting.WindowsServices`, damit es unter Linux
  bzw. im Container lauffähig bleibt. Ein Dienst, der auch dort laufen soll, ruft `UseGenericWindowsService()` nur
  unter Windows auf.

### 111.2 Startfehler

- Scheitert das Einrichten der Plugins beim Start, steht das jetzt als Fehler im Log. Bisher stand es nur auf der
  Konsole, die ein Dienst nicht hat.
- **Neue Einstellung `FailOnStartupError`** in der Service-Konfiguration, neben `ServiceName` usw. Vorgabe ist
  `false`: Der Dienst läuft wie bisher ohne Plugins weiter. Mit `true` schlägt der Start fehl. Nur dann greifen die
  Wiederherstellungsaktionen von Windows (bzw. `Restart=on-failure` unter systemd) und starten den Dienst neu.
  Gedacht ist das für Dienste, die sich ohne Eingriff vor Ort selbst erholen müssen.

## 112. Update-Dienst (Phase 1); Korrektur der Typbeschränkung aus §110 — **kein Schema-Change**

Grundlage: `docs/ISSUE-MiniStore-UpdateService.md`, Abschnitt „Plan der Toolkit-Seite“.

### 112.1 Neue Pakete

| Paket | Inhalt |
|---|---|
| `ITVComponents.UpdateService.Abstractions` | Feed (`UpdateFeed`, `UpdatePackage`, Paketliste), `IUpdateServiceFacade`, Stand und Aufforderungen. Ohne Abhängigkeiten. |
| `ITVComponents.UpdateService` | Der Dienst als Plugin von GenericService (`UpdateServicePlugin`), nur für Windows. |
| `ITVComponents.UpdateService.Client` | `UpdateServiceClient` für die Anwendung. |

**Was der Dienst tut:**

- **Feed:**
  - Er liest das Manifest `<FeedUrl>/<Channel>.json`, nur über HTTPS und mit `ETag`.
  - Ohne SHA-256 je Paket ist das Manifest unbrauchbar.
  - Ein älteres Grundpaket installiert er nur mit `AllowDowngrade`.
- **Download:**
  - Er lädt in `DataDirectory\packages`. Dort dürfen nur SYSTEM und die Administratoren schreiben, der Dienst setzt
    die ACL selbst.
  - Übernommen wird die Datei erst, wenn Grösse und Hash stimmen.
- **Prüfung des MSI:**
  - Authenticode (`WinVerifyTrust`, die Sperrprüfung nur mit `CheckRevocation`).
  - Der Herausgeber über `PublisherThumbprints` oder `PublisherSubject`.
  - `UpgradeCode` gleich der Konfiguration, `ProductVersion` gleich der Fassung im Manifest.
- **Installation:**
  - Den Zustand schreibt er vor dem Start auf die Platte (`DataDirectory\state.json`), dann läuft
    `msiexec /i … /qn /norestart /l*v`.
  - Wird der Dienst dabei selbst neu gestartet, wartet er auf das Ende von `msiexec` und liest das Ergebnis aus
    dessen Log.
  - Bei 1618 versucht er es nach `RetryMinutes` wieder. 3010 gilt als „Neustart von Windows nötig“, bis Windows neu
    gestartet ist.
  - Eine gescheiterte oder abgelehnte Fassung versucht er erst mit einer neueren Fassung oder auf „jetzt prüfen“ wieder.
- **Wann installiert wird:**
  - Ohne verbundene Anwendung: sofort.
  - Mit verbundener Anwendung: Sie wird gebeten, sich zu beenden, sobald sie untätig ist.
  - Bei einer dringenden Fassung bekommt sie eine Frist (`UrgentDeadlineMinutes`), danach beendet der Dienst sie.
    Dringend ist eine Fassung mit `urgent`, eine Fassung, wenn die installierte unter `minimumVersion` liegt, und
    jede Fassung nach `MaximumDeferralDays` ab der Veröffentlichung.
  - Aufschieben geht höchstens bis zu dieser Grenze.
- **Danach** startet der Dienst die Anwendung wieder in den Sitzungen, in denen sie lief (`CreateProcessAsUser`).
  Das tut er in jedem Ausgang, auch nach einem Fehlschlag.
- **Anmelden** kann sich nur eine Anwendung, die über die Pipe kommt. Sie muss aus dem Ordner von `ApplicationPath`
  laufen, was sich mit `RequireApplicationPath` abschalten lässt. Aufschieben und „jetzt prüfen“ darf nur eine
  angemeldete Anwendung.

**Einrichtung** (Plugins des generischen Dienstes; der Dienst läuft als LocalSystem, mit `FailOnStartupError` aus §111):

```
hub      [ITVComponents.InterProcessCommunication.MessagingShared]<ITVComponents.InterProcessCommunication.MessagingShared.MessageServiceHub>()
pipe     [ITVComponents.InterProcessCommunication.NamedPipe]<ITVComponents.InterProcessCommunication.NamedPipe.Hub.NamedPipeHubEndPoint>("MiniStore.Updates", $hub, "", false, false)
updates  [ITVComponents.UpdateService]<ITVComponents.UpdateService.UpdateServicePlugin>($hub, $pipe, "ITVenture:UpdateService")
```

```json
"ITVenture": { "UpdateService": {
  "ProductId": "MiniStore.PosAgent",
  "FeedUrl": "https://shop.example/updates/ministore",
  "Channel": "stable",
  "DataDirectory": "C:\\ProgramData\\MiniStore\\Updates",
  "ApplicationPath": "C:\\Program Files\\MiniStore\\PosAgent.exe",
  "PublisherThumbprints": [ "…" ],
  "UpgradeCode": "{…}"
} }
```

**In der Anwendung:**

```csharp
var updates = new UpdateServiceClient(new UpdateServiceClientOptions
{
    PipeName = "MiniStore.Updates", ProductId = "MiniStore.PosAgent", Version = "1.4.1"
});
updates.ShutdownRequested += r => { /* untätig? dann beenden; sonst DeferAsync */ };
updates.StatusChanged += s => { /* Anzeige im Tray, Meldung ans Backend */ };
updates.Start();
```

Ohne Dienst arbeitet die Anwendung weiter. Der Client meldet das einmal im Log und versucht es im Hintergrund wieder.
Eine Ablehnung, z. B. wegen eines falschen Ordners, steht in `RefusalReason`.

**Noch nicht gegen ein echtes MSI erprobt:** Signatur- und MSI-Prüfung, `msiexec`, der Neustart des Dienstes durch
das MSI und das Starten in der Sitzung sind nur mit Stellvertretern getestet. Die Abnahme braucht ein signiertes
Test-MSI mit eingebautem Dienst, auch für den Fall „Installation bricht mittendrin ab“.

### 112.2 Korrektur: `RestrictArgumentTypes` (§110)

Zwei Fehler in §110:

1. **Aufrufe über einen Proxy kamen leer an.** Ein Proxy verpackt jedes Argument in den Transporttyp `TypedParam`.
   Unter der Beschränkung war dieser Typ nicht zugelassen, jedes Argument kam als `null` an. Aufrufe mit
   `CallRemoteMethod` waren nicht betroffen.
2. **Der deklarierte Parametertyp umging die Beschränkung.** `TypedParam` trägt den Typ des Parameters als
   `TypeDescriptor`, und den löste der Server per `Type.GetType` auf. Der Wert wurde dann als dieser Typ gelesen. Ein
   Client konnte so weiterhin jeden Typ vorgeben.

**Jetzt gilt:**

- **`ManualTypeRegistry.Allow(type)`** (neu) lässt einen Typ unter der Beschränkung zu, ohne ihm einen Kurznamen zu
  geben. Er wird weiter mit vollem Namen geschrieben, das Format auf der Leitung bleibt gleich. Die IPC lässt so ihre
  Transporttypen zu: `TypedParam`, `TypeDescriptor` und `ProxyResult`.
- **Unter der Beschränkung** löst die Registry Typnamen nur noch gegen angemeldete und zugelassene Typen auf, nach
  Typ- und Assembly-Name, ohne Version. Per Name geladen wird nichts mehr.
- **`TypeDescriptor`** nimmt unter der Beschränkung nur angemeldete oder zugelassene Typen an, generische gar nicht.
  Alles andere lehnt er mit Warnung im Log ab, das Argument kommt dann als `null` an.

**Für den Host:** Nichts zu tun. Wer `NamedPipeServer` oder `RestrictArgumentTypes` schon verwendet, bekommt mit
diesem Stand erst die beabsichtigte Wirkung. Ohne Beschränkung ändert sich nichts.

## 113. Update-Dienst (Phase 2): eine aktive Instanz, Übergabe zwischen Sitzungen — **kein Schema-Change**

Grundlage: `docs/ISSUE-MiniStore-UpdateService.md`, Abschnitte 6 und 7.

### 113.1 Die Regel

Auf einer Maschine können mehrere Sitzungen die Anwendung ausführen: schneller Benutzerwechsel, Konsole und Remote
Desktop. Das Backend lässt aber nur eine aktive Instanz je ClientApp zu. Deshalb entscheidet der Dienst, denn nur er
sieht alle Sitzungen (`RoleCoordinator`):

- **Eine Instanz ist aktiv**, alle anderen warten. Eine wartende Instanz ist mit dem Dienst verbunden, aber nicht mit
  dem Hub, und hält keine Geräte.
- **Sperren allein ist kein Grund für einen Wechsel.** Eine gesperrte Kasse ohne andere Sitzung bleibt verbunden.
- **Wird eine andere Sitzung interaktiv** (Anmelden, Entsperren, Konsole oder Remote verbunden), übernimmt deren
  Instanz.
- **Sind mehrere Sitzungen interaktiv, hat die Konsole Vorrang.**
- **Die Übergabe läuft geordnet ab:**
  1. Die aktive Instanz bekommt `RoleChanged` mit `Waiting`.
  2. Sie trennt sich vom Hub, gibt die Geräte frei und bestätigt mit `ReportReleasedAsync`.
  3. Erst danach bekommt die neue Instanz `Active`. Bleibt die Bestätigung aus, übergibt der Dienst nach 15 s
     trotzdem.
- **Endet die aktive Instanz**, übernimmt eine wartende.
- **Wird eine Sitzung interaktiv, ohne dass dort eine Instanz läuft**, startet der Dienst eine. Nach einer Anmeldung
  wartet er dafür 60 s, damit der Autostart zuerst zum Zug kommt. Nach Entsperren oder Verbinden wartet er 15 s.
  Solange ein Update die Anwendung unten hält, startet er keine.
- **Eine zweite Instanz in derselben Sitzung** wird abgelehnt (`AlreadyRunning`, dazu Sitzung und Benutzer der
  laufenden Instanz). Sie soll sich beenden. Das ersetzt den globalen Mutex.
- **Nach einem Neustart des Dienstes** kennt der Dienst die aktive Instanz nicht mehr. Bei der erneuten Anmeldung sagt
  jede Instanz, ob sie aktiv war (`currentlyActive`). Das ist nur ein Hinweis: Er verhindert, dass eine zweite
  Instanz übernimmt, solange die erste noch die Geräte hält.

### 113.2 Voraussetzungen

- Der Dienst läuft mit `UseGenericWindowsService()` (§111), damit er die Sitzungswechsel erfährt.
- Das Plugin bekommt `$serviceSessionEvents` als vierten Parameter:
  `[ITVComponents.UpdateService]<ITVComponents.UpdateService.UpdateServicePlugin>($hub, $pipe, "ITVenture:UpdateService", $serviceSessionEvents)`.
- Fehlen die Sitzungsmeldungen, schreibt der Dienst eine Warnung ins Log. Ohne sie gibt es keine Übergabe zwischen
  Sitzungen: Eine Instanz ist aktiv, bis sie endet.

### 113.3 In der Anwendung

```csharp
updates.RoleChanged += role =>
{
    if (role == AgentRole.Waiting)
    {
        // vom Hub trennen, Geräte freigeben, dann:
        _ = updates.ReportReleasedAsync();
    }
    else
    {
        // mit dem Hub verbinden, Geräte übernehmen
    }
};
updates.Start();
if (updates.AlreadyRunning)
{
    // "läuft schon unter Benutzer X" anzeigen und beenden
}
```

- `RoleChanged` geht über die IPC an alle Instanzen. Der Client reicht nur die Meldung weiter, die an den eigenen
  Prozess gerichtet ist.
- Ohne Dienst gilt die Instanz als aktiv.

## 114. Update-Dienst (Phase 3): Signatur des Feeds — **kein Schema-Change**

Grundlage: `docs/ISSUE-MiniStore-UpdateService.md`, P3. Die Signatur ist optional, der Hash jedes Pakets Pflicht.

### 114.1 Format

- **Signiert wird das Manifest Byte für Byte**, so wie es ausgeliefert wird. Es gibt keine Kanonisierung, das
  Manifest kann eine statische Datei bleiben.
- **Die Signatur liegt daneben** (`<Kanal>.json.sig`), als JSON mit Algorithmus, Zertifikat und Signatur.
- **Das Zertifikat** des Unterzeichners steht darin nur mit seinem öffentlichen Teil. Der Dienst vertraut ihm über den
  Fingerabdruck in seiner Konfiguration. Eine Zertifikatskette braucht es nicht, ein selbst ausgestelltes Zertifikat
  genügt.
- **Algorithmen:** Ein RSA-Schlüssel signiert mit PSS und SHA-256, ein EC-Schlüssel mit ECDSA und SHA-256.

### 114.2 Signieren (Web)

`ITVComponents.UpdateService.Abstractions` liefert `IFeedSigner` und `CertificateFeedSigner`:

```csharp
using var signer = new CertificateFeedSigner(pfxPath, pfxPassword); // Passwort aus den Secrets
File.WriteAllText(manifestPath + ".sig", signer.Sign(File.ReadAllBytes(manifestPath)));
// signer.Thumbprint gehört in FeedSigningThumbprints der Update-Dienste
```

Das Zertifikat gehört nicht in die Datenbank, sonst steckt es in jedem Backup. Die Verwaltung der Freigaben im Web
(Phase 5) signiert über `IFeedSigner`. Ein Zertifikat aus einem Key Vault übergibt man als `X509Certificate2`.

### 114.3 Prüfen (Dienst)

| `RequireFeedSignature` | `FeedSigningThumbprints` | Verhalten |
|---|---|---|
| `true` | gesetzt | Ein Manifest ohne gültige Signatur wird abgelehnt. |
| `true` | leer | Konfigurationsfehler, der Dienst startet nicht. |
| `false` | gesetzt | Eine vorhandene Signatur wird geprüft. Eine falsche wird abgelehnt, denn sie deutet auf Manipulation hin. Fehlt die Signatur, wird das Manifest angenommen. |
| `false` | leer | Die Signatur wird nicht angeschaut. |

- Es werden zwei Fingerabdrücke angenommen, damit sich das Zertifikat ohne Unterbruch wechseln lässt.
- Eine Ablehnung steht im Stand als Fehler beim Feed. Das Manifest wird beim nächsten Durchlauf neu geladen.
- **Empfehlung:** `RequireFeedSignature` im Laden einschalten, in der Entwicklung ausschalten. Ohne Signatur hängt die
  Echtheit der Module (Phase 4) allein an HTTPS und am Webserver. Das MSI des Grundpakets prüft der Dienst
  unabhängig davon immer per Authenticode.

## 115. Plugin-Module: ein Ladekontext je Modul; Vertragsmarke der Pakete — **kein Schema-Change**

Grundlage: `docs/ISSUE-MiniStore-UpdateService.md`, P4/P5 und M2. Erster Teil von Phase 4: das Laden. Die Installation
der Module durch den Update-Dienst folgt.

### 115.1 Vertragsmarke

Ein **Vertrag** ist eine Assembly, die ein Modul mit seinem Host teilt, statt eine eigene Kopie zu laden. Andernfalls
wären die Typen des Moduls nicht die des Hosts (`InvalidCastException`). Erkannt wird ein Vertrag an

```xml
<AssemblyMetadata Include="ITVComponents.PluginContract" Value="true" />
```

also an `[assembly: AssemblyMetadata("ITVComponents.PluginContract", "true")]`. Das Attribut ist ein Typ des Frameworks,
deshalb kann es auch eine Assembly ohne Abhängigkeiten tragen. Gelesen wird es aus den Metadaten, ohne die Assembly
zu laden (`PluginContract.IsContract`).

- **Neu im Repository:** `Directory.Build.targets` setzt die Marke für jedes Projekt mit
  `GeneratePackageOnBuild=true`, also für alle veröffentlichten ITVComponents-Pakete. Zuvor gab es keine
  `Directory.Build.*`.
- **Eine Anwendung** markiert ihre eigenen Abstraktionen mit der Zeile oben in deren csproj, z. B. die
  Geräte-Schnittstellen des Agenten.
- **Bauanleitung für ein Modul:** Das Modul-Projekt wird mit `<EnableDynamicLoading>true</EnableDynamicLoading>`
  gebaut, damit eine `.deps.json` entsteht. Verweise auf Verträge tragen `<Private>false</Private>` (Projekte) bzw.
  `ExcludeAssets="runtime"` (Pakete). So gelangen Verträge gar nicht erst ins Modul.

### 115.2 Ein Ladekontext je Modul

- **`PluginFactory.AssemblyContextSelector`** (neu, optional): Vor dem Laden einer Plugin-Assembly fragt die Factory,
  in welchen Ladekontext sie gehört. **Ohne Selektor ändert sich nichts**, alles kommt wie bisher in den
  Standard-Kontext.
- **`ModuleContextSelector(modulesRoot)`**: Jede Assembly unter `modulesRoot\<id>\` kommt in den Ladekontext dieses
  Moduls, je Modul genau einer. Alles andere bleibt im Standard-Kontext. Der Ort entscheidet, nicht ein Eintrag in
  der Konfiguration. Haupt-Assembly, Id und Fassung stehen in `module.json` im Modulordner.
- **`ModuleLoadContext`:**
  - Einen Vertrag, den der Host hat, nimmt er immer vom Host, auch wenn das Modul eine Kopie mitbringt.
  - Alles andere löst er über die `.deps.json` des Moduls auf, ersatzweise aus dem Modulordner. So kann jedes Modul
    seine Abhängigkeiten in der eigenen Fassung laden, auch wenn ein anderes Modul dieselbe Assembly in einer anderen
    Fassung mitbringt.
  - Native DLLs lädt er aus dem Modulordner. Restrisiko: Deren eigene Abhängigkeiten löst Windows nach dem Namen auf.
  - Der Kontext ist nicht entladbar, ein Modul wird mit dem nächsten Start des Hosts wirksam.
- **Konstruktionszeilen der Module** bleiben gewöhnliche Plugin-Zeilen, immer mit Pfad:
  `[modules\<id>\X.dll]<Typ>`. Ein blosser Dateiname könnte mit einem anderen Modul kollidieren.
- **Was über die IPC geht**, muss in einem Vertrag definiert sein. Die IPC löst Typnamen im Standard-Kontext auf,
  einen Typ aus einem Modul fände sie dort nicht. Die Suche der Methode selbst funktioniert auch an Typen aus einem
  Modul.
- **Lade-Scopes und Transient-Plugins** sind nicht betroffen: Sie regeln die Lebensdauer von Instanzen, nicht das
  Laden von Assemblies.

**Für den Host:** Nichts zu tun. Ein Agent, der Module ausführt, setzt
`factory.AssemblyContextSelector = new ModuleContextSelector(<Installationsordner>\modules)`.

## 116. Update-Dienst (Phase 4): Module installieren, zuweisen, zurückschalten — **kein Schema-Change**

Grundlage: `docs/ISSUE-MiniStore-UpdateService.md`, P4, M1–M3. Das Laden der Module steht in §115.

### 116.1 Pakete im Feed

Ein Modul ist ein ZIP mit `"kind": "module"`. Es enthält die Haupt-Assembly und ihre `.deps.json` (gebaut mit
`EnableDynamicLoading`, siehe §115.1), dazu die eigenen Abhängigkeiten. Optional liegt ein `module.json` mit
`mainAssembly` bei. `requires` nennt die Fassungen der Anwendung, zu denen das Modul passt, in NuGet-Schreibweise:

```json
{ "id": "MiniStore.Printer.EpsonTM", "kind": "module", "version": "2.0.1",
  "url": "packages/MiniStore.Printer.EpsonTM-2.0.1.zip", "sha256": "…", "size": 812345,
  "requires": { "MiniStore.PosAgent": "[2.0.0,3.0.0)" } }
```

### 116.2 Was der Dienst tut

- **Zuweisung:** Die Anwendung gibt die Ids der zugewiesenen Module weiter (`AssignModulesAsync`). Über die Pipe gehen
  nur Ids, was sie bedeuten, bestimmt allein der Feed. Nur eine angemeldete Anwendung aus ihrem Installationsordner
  darf zuweisen.
- **Ablage:** `modules\<id>\` neben der Anwendung, mit `ModulesDirectory` änderbar.
  - Neu entpackt wird nach `<id>.new`. Ein Eintrag, der aus dem Ordner hinausführt, lehnt das ganze Paket ab
    (Zip-Slip).
  - Bringt ein Modul einen Vertrag mit, der auch im Ordner der Anwendung liegt, wird es abgelehnt (M2).
- **Wann:** Gearbeitet wird nur, solange die Anwendung beendet ist. Ein Durchgang nur mit Modulen fordert sie wie ein
  Update zum Beenden auf, aber nie dringend. Er lässt sich aufschieben.
- **M1, Anwendung und Module in einem Durchgang:**
  - Eine neuere Fassung der Anwendung wird nur installiert, wenn jedes zugewiesene Modul eine Fassung hat, deren
    `requires` sie einschliesst. Sonst wartet sie, und der Stand meldet `BlockedBy` („waits for EpsonTM for 2.0.0“).
    Auch `urgent` und die Wochenfrist überstimmen das nicht.
  - Alle Module des Durchgangs werden heruntergeladen, geprüft und entpackt, bevor `msiexec` startet.
  - Umgeschaltet wird erst nach einem erfolgreichen MSI. Scheitert es, werden die vorbereiteten Module verworfen.
- **M3, Rückweg:**
  - Die vorherige Fassung bleibt als `<id>.old`, bis die Anwendung meldet, dass sie das Modul geladen hat
    (`ReportModulesLoadedAsync`).
  - Meldet sie einen Ladefehler, wird sie beendet, und der Dienst schaltet zurück. Ein neues Modul ohne vorherige
    Fassung wird dabei entfernt.
  - Endet sie innerhalb von `ModuleConfirmMinutes` (Vorgabe 5) nach dem Umschalten ohne Meldung, gilt das als Absturz,
    und der Dienst schaltet ebenfalls zurück. Hatte der Dienst sie selbst zum Beenden aufgefordert, gilt es nicht als
    Absturz.
  - Die zurückgeschaltete Fassung versucht er erst wieder, wenn eine neuere erscheint.
- **Nicht mehr zugewiesen:** Das Modul wird entfernt.
- **Stand:** `UpdateStatus.Modules` je Modul: installierte Fassung, zugewiesen ja/nein, letzter Fehler.

### 116.3 In der Anwendung

```csharp
factory.AssemblyContextSelector = new ModuleContextSelector(Path.Combine(AppContext.BaseDirectory, "modules"));
// … Module laden …
await updates.ReportModulesLoadedAsync(loaded.Select(m => new ModuleLoadReport { ModuleId = m.Id, Loaded = m.Ok, Error = m.Error }).ToArray());

// nach dem Start und bei jeder Änderung aus dem Backend:
await updates.AssignModulesAsync(assignedModuleIds);
```

**Noch nicht gegen ein echtes Modul erprobt.** Getestet ist der Ablauf mit nachgebauten Paketen.

## 117. Update-Dienst (Phase 5a): Freigaben, Paketablage und Feed im Web — **Pflicht-Migration (6 Tabellen), opt-in**

Grundlage: `docs/ISSUE-MiniStore-UpdateService.md`, P5. Neues Paket `ITVComponents.WebCoreToolkit.EntityFramework.UpdateService`.
Wer es nicht einbindet, hat nichts zu tun.

### 117.1 Modell

Freigaben gelten plattformweit, Zuweisung und Stand je Mandant:

| Tabelle | Inhalt | Ebene |
|---|---|---|
| `UpdateProducts` | Anwendung (`kind = base`) oder Modul (`kind = module`, mit `BaseProductKey`) | Plattform |
| `UpdateReleases` | Fassung je Produkt und Kanal: `Urgent`, `MinimumVersion`, `Requires`, `Withdrawn`, `Sha256`, `Size`, `StorageKey` | Plattform |
| `UpdatePackageChunks` | Paketinhalt in Blöcken zu 1 MB (nur Datenbank-Ablage) | Plattform |
| `ClientAppTemplateModuleAssignments` | Module, die jede Kasse einer Vorlage bekommt | Plattform |
| `ClientAppModuleAssignments` | zusätzliche Module einer einzelnen Kasse | Mandant |
| `ClientAppUpdateStates` | zuletzt gemeldeter Stand je Kasse (Fassung, Phase, `BlockedBy`, Fehler, Module) | Mandant |

Eine Fassung lässt sich je Produkt und Kanal nur einmal veröffentlichen. Gelöscht wird sie nicht, sondern
zurückgezogen (`Withdrawn`), dann bietet der Feed wieder die vorherige an.

### 117.2 Verdrahtung

```csharp
// OnModelCreating des Kontexts (implementiert IUpdateServiceContext und IClientAppContext<…>):
modelBuilder.ConfigureUpdateService<Tenant, ClientApp, ClientAppTemplate>();

// Dienste – Pakete in der Datenbank …
services.AddUpdateServiceWithDatabaseStore<MyContext, ClientApp, ClientAppTemplate>();
// … oder als Dateien (Ordner muss Neustarts überleben und von allen Instanzen geteilt werden):
services.AddUpdateServiceWithFileStore<MyContext, ClientApp, ClientAppTemplate>("/data/update-packages");

// optional: Feed signieren (§114)
services.AddSingleton<IFeedSigner>(new CertificateFeedSigner(certificate));

// Endpunkte (anonym)
app.MapUpdateFeed<MyContext>();   // Präfix "/updates"
```

Der Kontext braucht ein `IDbContextFactory<MyContext>`. Danach eine Migration erzeugen. **Die Abbildung auf SQL Server
ist noch nicht gegen eine echte Datenbank geprüft**, die Tests laufen gegen den InMemory-Provider.

### 117.3 Feed

| Pfad | Inhalt |
|---|---|
| `/updates/{product}/{channel}.json` | Manifest mit `ETag`, `If-None-Match` ergibt 304 |
| `/updates/{product}/{channel}.json.sig` | Signatur, 404 ohne `IFeedSigner` |
| `/updates/{product}/packages/{releaseId}/{fileName}` | Paket mit HTTP-Range, `ETag` = SHA-256 |

Das Manifest enthält die neueste nicht zurückgezogene Fassung der Anwendung und alle Fassungen der Module dazu, damit
der Dienst für jede Anwendungsfassung das passende Modul wählen kann (§116). Ein Paket wird nur unter dem Produkt
ausgeliefert, zu dessen Feed es gehört. Im Dienst wird `FeedUrl = https://host/updates/{product}` eingetragen.

### 117.4 Verwaltung

`IUpdateReleaseAdministration` (scoped):

- `EnsureProductAsync`: legt ein Produkt an oder aktualisiert es.
- `UploadReleaseAsync(ReleaseUpload, Stream)`: speichert das Paket, berechnet Hash und Grösse und prüft `Requires`
  auf lesbare NuGet-Bereiche.
- `SetWithdrawnAsync`, `SetUrgentAsync`.
- `CleanupAsync(product, channel, keep)`: behält die neuesten `keep` Fassungen, löscht die übrigen samt Paket.
- `CheckModulesForAsync(base, channel, version)`: **M1** – vor dem Veröffentlichen einer Anwendungsfassung die
  zugewiesenen Module ohne passende Freigabe, mit den betroffenen Kassen. Ohne Freigabe würde der Dienst die neue
  Fassung auf diesen Kassen zurückhalten.

Masken dazu und die Übergabe von Zuweisung und Stand zwischen Web und Agent folgen in Phase 5b/5c.

## 118. Update-Dienst (Phase 5b): Zuweisung und Stand zwischen Web und Kasse — **kein Schema-Change**

Das Web ruft die Kasse, nie den Update-Dienst: Der Dienst ist nur auf dem Rechner erreichbar (Named Pipe), die Kasse
ist die Instanz, die das Web kennt. Es reisen nur Ids, was ein Modul ist, bestimmt allein der Feed.

### 118.1 Auf der Kasse

`ITVComponents.UpdateService.Client` bringt `AgentUpdateBridge` mit (Vertrag `IAgentUpdateBridge` in den
Abstractions). Die Kasse bietet sie am Dienst-Verteiler unter `UpdateBridge` an
(`UpdateContractTypes.BridgeObjectName`), z.B. als Plugin:

```
[ITVComponents.UpdateService.Client.dll]<ITVComponents.UpdateService.Client.AgentUpdateBridge>($updates)
```

`$updates` ist der `UpdateServiceClient` der Kasse. Die Brücke:

- `GetReportAsync`: Fassung der Kasse, ob ein Update-Dienst verbunden ist, Stand des Dienstes.
- `AssignModulesAsync`: gibt die Zuweisung an den Dienst weiter. Ist er noch nicht erreichbar, hält
  `UpdateServiceClient` sie zurück und liefert sie beim Verbinden nach (`AssignmentPending`). Das Ereignis
  `ModulesAssigned` erlaubt der Kasse einen Hinweis an den Benutzer, installiert wird erst, wenn sie beendet ist.
- `CheckNowAsync`: lässt den Dienst sofort nach einer neuen Fassung suchen.

Neue Paket-Abhängigkeit des Clients: `ITVComponents.Plugins` (für `IPlugin`).

### 118.2 Im Web

Mit `AddUpdateServiceWith…Store` (§117) registriert, braucht `AddAgentServices` (den `IAgentConnector`):

- `IClientAppUpdateSync`:
  - `GetAssignedModulesAsync`: Module der Vorlage plus die eigenen der Kasse.
  - `SynchronizeAsync`: schiebt die Zuweisung und speichert den gemeldeten Stand in `ClientAppUpdateStates`.
  - `RefreshStateAsync`, `CheckNowAsync`.
  - Der Mandant ist Teil jedes Aufrufs, eine Kasse eines anderen Mandanten ist „nicht vorhanden“.
  - Ohne Update-Dienst auf der Kasse steht als Phase `NoService`
    (`ClientAppUpdateStateExtensions.NoServicePhase`), sonst der Name der `UpdatePhase`. `ReadModules()` liest den
    Stand der Module.
  - Ist die Kasse nicht erreichbar, bleibt der gespeicherte Stand stehen, das Ergebnis nennt den Grund.
- `IModuleAssignmentAdministration`:
  - `SetTemplateModulesAsync` (Plattform) schiebt an jede aktive Kasse der Vorlage, über alle Mandanten.
  - `SetClientAppModulesAsync` (Mandant) schiebt an die eine Kasse.
  - Nur bekannte Module (`kind = module`) sind zulässig, sie werden in der Schreibweise des Produkts gespeichert.
  - Nicht erreichte Kassen kommen im Ergebnis zurück, sie erhalten die Zuweisung beim nächsten Verbinden.
- `ClientAppUpdateObserver`: Meldet sich eine Kasse am Verteiler an, der in diesem Prozess läuft, gleicht er nach
  `UpdateAgentOptions.ConnectDelay` (Vorgabe 15 s) ab. Da die Kasse nach jedem Update neu startet, kommt so auch die
  neue Fassung ins Web. Läuft der Verteiler anderswo, sagt er das beim Start einmal.

`UpdateAgentOptions.BridgeObjectName` ändert den Objektnamen, falls die Kasse die Brücke anders nennt.

### 118.3 Korrektur aus §117

`CheckModulesForAsync` liest die Felder der Kasse jetzt über `EF.Property`, wie `AgentConnector`. Ein Zugriff über die
Schnittstelle des generischen Typs wird nicht von jedem Provider übersetzt.

**Noch nicht gegen einen echten Verteiler und eine echte Kasse erprobt.** Getestet mit nachgebauten Kassen gegen den
InMemory-Provider, die Nachlieferung der Zuweisung über eine echte Pipe.

## 119. Update-Dienst (Phase 5c): Masken für Freigaben, Vorlagen und Kassen — **kein Schema-Change**

Neues Paket `ITVComponents.WebCoreToolkit.Blazor.MudBlazor.UpdateServiceViews`.

### 119.1 Verdrahtung

```csharp
services.AddUpdateServiceWithDatabaseStore<MyContext, ClientApp, ClientAppTemplate>();   // §117
services.AddAgentServices<MyContext, ClientApp, ClientAppTemplate>();                    // §118
services.AddUpdateServiceAdministration<MyContext, ClientApp, ClientAppTemplate>();     // neu, Kontext mit ITenantScopeContext
services.AddMudBlazorUpdateServiceViews();   // nur ohne WebPart-Lader; sonst registriert das WebPart den Reiter
```

Die Seite ist routbar und braucht keine Registrierung. Sie muss nur in die Navigation.

### 119.2 Masken

- **`/Connectivity/Updates` (Plattform, Englisch wie die übrigen Plattform-Seiten):**
  - Reiter **Releases**: Produkte anlegen (Anwendung oder Modul mit „Extends“). Freigaben je Produkt mit Kanal,
    Fassung, Grösse, Bereich bzw. Mindestfassung. Schalter für dringend und zurückgezogen. Hochladen eines Pakets
    (`.msi` bzw. `.zip`, bis 2 GB). Aufräumen eines Kanals bis auf die neuesten N.
  - Vor dem Veröffentlichen einer Anwendungsfassung zeigt die Seite die zugewiesenen Module ohne passende Freigabe
    mit den betroffenen Kassen (M1). Veröffentlicht wird dann erst nach „Publish anyway“.
  - Reiter **Modules of templates**: Module je Vorlage. Speichern schiebt an alle aktiven Kassen der Vorlage und meldet,
    wie viele erreicht wurden.
- **Reiter „Updates“ in der Detailzeile der ClientApps (Mandant, en/de/fr/it):**
  - Stand der letzten Meldung mit Zeitpunkt, installierte und verfügbare Fassung, „wartet auf“, Fehler und
    Aufschub.
  - Module mit installierter Fassung. Module der Vorlage sind als solche markiert, weitere lassen sich je Kasse
    anhaken.
  - „Stand abholen“ und „Jetzt nach Updates suchen“ sprechen die Kasse direkt an. Ist sie aus, bleibt der letzte Stand
    sichtbar, und ein Hinweis sagt, dass sie die Zuweisung beim Verbinden erhält.

### 119.3 Rechte

`IUpdateAdminHandler` prüft selbst (`UpdatePermissions`), die Masken blenden nur aus:

| Recht | wofür |
|---|---|
| `Updates.Releases.View` | Produkte, Freigaben, Module der Vorlagen lesen |
| `Updates.Releases.Write` | veröffentlichen, zurückziehen, aufräumen, Module der Vorlagen setzen |
| `Apps.View` | Reiter „Updates“ lesen, Stand abholen |
| `Apps.Write` | Module einer Kasse setzen, Suche anstossen |

Der Reiter arbeitet nur im aktiven Mandanten. Eine Kasse eines anderen Mandanten ist „nicht vorhanden“.

**Nur kompiliert, nicht im Browser erprobt.** Getestet ist der Handler (Rechte, Mandantengrenze, Meldungen).

## 120. Fehlerdetails über IPC; Update-Downloads werden fortgesetzt — **kein Schema-Change**

### 120.1 `SerializedException.CollectedInformation`

Die Zusatzangaben eines Fehlers auf der Gegenseite (öffentliche Eigenschaften wie `ParamName`) kamen nie an. Die
JSON-Strategie der IPC (`DefaultJsonStrategy`) schreibt mit `IgnoreReadOnlyProperties = true`. Die Einträge waren
`KeyValuePair<string,string>`, deren `Key`/`Value` nur lesbar sind, deshalb ging jeder Eintrag als `{}` über die Leitung.
Seit §112 verwirft der Empfänger solche Einträge, statt mit `ArgumentNullException` den eigentlichen Fehler zu verdecken.

Jetzt ist `CollectedInformation` ein Array von `SerializedExceptionInformation` (setzbares `Key`/`Value`). Die JSON-Form
ist dieselbe (`{"Key":…,"Value":…}`). Eine ältere Gegenstelle schickt weiterhin leere Einträge, die verworfen werden.

**Zu tun nur**, wer `CollectedInformation` direkt liest oder setzt: auf den neuen Typ umstellen. Der Indexer
`exception["ParamName"]` und `InformationKeys` bleiben.

**Allgemein:** Alles, was über `JsonHelper` bzw. die IPC reist, braucht setzbare Eigenschaften. Nur lesbare werden still
weggelassen.

### 120.2 Update-Dienst: abgebrochene Downloads

`PackageDownloader` lässt einen abgebrochenen Download als `<paket>.partial` liegen, daneben `<paket>.partial.meta` mit
dem erwarteten SHA-256 und dem `ETag` der ersten Antwort. Der nächste Durchgang

- holt per `Range` (und `If-Range` mit dem `ETag`) nur noch den Rest;
- ersetzt den Teil, wenn der Server die ganze Datei schickt (anderes `ETag`, kein Range-Support);
- verwirft den Teil, wenn er zu einem anderen Paket gehört (anderer Hash) oder der Server den Bereich ablehnt.

Am Ende entscheiden wie bisher Grösse und SHA-256. Der Feed aus §117 liefert Range und `ETag` bereits.

## 121. Mandantenauswahl: direkt schlägt geerbt; Server-Cookies ohne Zeile, Gültigkeit in UTC — **kein Schema-Change**

### 121.1 Mandanten, die direkt und geerbt erreichbar sind (aus DEV `4b7bb2790`)

Erreicht ein Benutzer denselben Mandanten auf mehreren Wegen, behielt `Distinct(new ScopeInfoComparer())` den zuerst
gesehenen Eintrag, also zufällig `Direct` oder `Inherited`. Neu: `DistinctPreferDirectAccess()`
(`ITVComponents.WebCoreToolkit.Models.Comparers.ScopeInfoEnumerableExtensions`), ein Eintrag je Mandant ohne Rücksicht
auf Gross-/Kleinschreibung, `Direct` vor `Inherited`. Verwendet in `ResolvingPermissionScope` und `TenantHandler`.
Wer selbst wählbare Mandanten zusammenführt, nimmt dieselbe Erweiterung.

### 121.2 „Failed to unpack UserScope: unsupported compression method“

Kam nach einem Neustart oder Aufräumen vor: Das UserScope-Cookie zeigte auf ein Server-Cookie (`ServerCookies`), das es
nicht mehr gab. `DbCookieService` gab dann den verschlüsselten Platzhalter roh als Inhalt zurück, und das Entpacken
scheiterte. Jetzt gilt ein solches Cookie als nicht vorhanden, und das Token wird ohne Fehlermeldung neu gebaut.

Dazu:

- `CookieBufferHelper.IsBufferCookie`: Der leere `catch` beim Entschlüsseln protokolliert jetzt (Debug). Ein Wert, der
  sich nicht entschlüsseln lässt, gilt sofort als kein Platzhalter.
- `CookiePermissionScope`: Ein nicht lesbares Token wird mit der vollständigen Exception protokolliert, als Warning statt
  Error, weil es sich selbst behebt.

### 121.3 Gültigkeit der Server-Cookies in UTC

`ValidThrough` wird in UTC geschrieben (`CookieBufferHelper`) und von `CleanupOutdatedCookies` in UTC aufgeräumt.
`DbCookieService` und `ServerCookieBuffer` verglichen aber mit `DateTime.Now`. Ein Server-Cookie lief deshalb auf einem
Server östlich von UTC zu früh ab (bei uns eine bis zwei Stunden), westlich davon zu spät (USA: fünf bis acht Stunden).
Beide vergleichen jetzt mit `DateTime.UtcNow`.

### 121.4 Tests

Das Testprojekt `ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Test` initialisiert `PasswordSecurity` per
`[AssemblyInitialize]` mit AES. Vorher legte der erste Test, der ohne Einrichtung verschlüsselte, DPAPI fest, und Tests
mit AES scheiterten je nach Reihenfolge.

## 122. Protokollziele: Ausfälle werden gemeldet, ein kaputtes Ziel nimmt den anderen nichts weg — **kein Schema-Change**

Gemeldet aus MiniStore (`docs/ISSUE-MiniStore-FileLogWriter-SilentRotation.md`), hergeleitet aus dem Code, im Betrieb
noch nicht beobachtet.

### 122.1 `LogEnvironment`: jedes Ziel für sich

Ein `try` mit leerem `catch` lag um die ganze Verteilung. Warf ein Ziel, bekamen die Ziele dahinter, die Zonen-Ziele
und der `TemporaryLoggingHook` die Meldung nicht, ohne Spur. Neu hat jedes Ziel und der Hook ein eigenes `try`/`catch`.
Ein Ziel, das wirft, wird einmal je Ausfall per `Trace.TraceError` gemeldet und nach Erholung per
`Trace.TraceInformation`. Bewusst nicht über `LogEnvironment`, denn die Meldung liefe zurück in dasselbe Ziel. Die
übrigen leeren `catch` in `LogEnvironment` melden ebenfalls an `Trace`.

Wer die Fehler der Protokollierung selbst sehen will, hängt einen `TraceListener` an (z.B. Datei oder Konsole).

### 122.2 `FileLogWriter`: Dateiwechsel und Schreiben

- **Wechsel scheitert, die Datei geht wieder auf** (Sperre durch Virenscanner, Editor, Sicherung): Eine Zeile
  `--Log rotation of … failed …--` mit der vollständigen Exception kommt in die Datei. Der nächste Versuch erfolgt erst
  nach einer Minute statt bei jeder Zeile. Bis dahin wächst die Datei über die Grenze.
- **Die Datei lässt sich nicht öffnen oder beschreiben** (Rechte, Datenträger voll): Der Stream wird verworfen, statt
  geschlossen in `innerStream` zu bleiben. Vorher folgte bei jeder Meldung eine `ObjectDisposedException`. Das Ziel
  meldet sich über `IsEnabled()` ab und versucht das Öffnen jede Minute erneut. Der Ausfall geht einmal an
  `Trace.TraceError`. Nach der Erholung steht in der Datei, dass Meldungen fehlen.
- `Abandon` sperrte auf `innerStream`, der `null` sein kann, und nicht auf dasselbe Objekt wie `Log`. Jetzt sperren
  beide auf `syncher`. Der Timer wird wie bisher nicht gestartet.

Das Windows-Ereignisprotokoll als letzte Stufe ist verworfen: Es braucht eine Quelle, die nur ein Administrator anlegen
kann.

### 122.3 Tests

`ITVComponents.Tests/LoggingFailureTests.cs` prüft drei Fälle: eine gesperrte Datei beim Wechsel (eine Zeile, alle
Meldungen da), einen Wechsel ohne Sperre und ein werfendes Ziel vor einem funktionierenden (alle Meldungen kommen an,
eine `Trace`-Meldung). Der Fall „Öffnen scheitert“ ist nicht automatisch getestet.

## 123. Benutzerdatei der nativen Einstellungen auf Abschnitte beschränken — **kein Schema-Change, opt-in**

Gemeldet aus MiniStore (`docs/ISSUE-MiniStore-UserSettings-SectionScope.md`).

### 123.1 Die Lücke

`NativeSettings.AddUserSettings(file)` hängt die Datei an die **ganze** Konfiguration. Liegt sie dort, wo jedes Konto
des Rechners schreiben darf (ein Agent, der pro Maschine installiert ist, unter `ProgramData`), übersteuert jedes
dieser Konten jeden Abschnitt für den Agenten, der als Nächstes unter einem anderen Konto startet. Zwei davon liest
das Toolkit selbst, und der Host kann sie nicht schützen:

- `ITVenture:AssemblyResolving` (`ResolverConfig`): ordnet einem Assembly-Namen eine beliebige DLL zu.
- `ITVenture:Plugins:Constants` (`PluginConstSection`): Werte, die in Konstruktionszeilen eingesetzt werden.

### 123.2 Neu: `AddUserSettings(file, params string[] allowedSections)`

```csharp
// wie bisher: die Datei übersteuert alles
NativeSettings.AddUserSettings(file);

// nur die Geräte des Agenten-Katalogs
NativeSettings.AddUserSettings(file, NativeDeviceSettingsStore.SectionPath);
```

- Mit Abschnitten übernimmt `SectionFilteredJsonConfigurationSource` nur Schlüssel, die einem Abschnitt gleichen
  oder darunter liegen. Verglichen wird an der `:`-Grenze und ohne Rücksicht auf Gross-/Kleinschreibung, deshalb
  liegt `…:DevicesX` nicht in `…:Devices`. Das gilt auch bei jedem Neuladen (`reloadOnChange` bleibt).
- Verworfenes wird je Laden einmal als Warning protokolliert, mit Datei und Abschnitten, **nie mit Werten**. Aus der
  Datei gelöscht wird nichts.
- `NativeSettings.UserSettingsSections` nennt die Abschnitte, `NativeSettings.UserSettingsAllow(path)` sagt, ob ein
  Pfad beigesteuert werden darf. Ohne Abschnitte ist beides offen (`null` bzw. `true`).
- Nur leere Angaben (`" "`, `":"`) werfen `ArgumentException`. Stillschweigend „alles“ zu erlauben wäre das
  Gegenteil des Gewollten.
- `NativeDeviceSettingsStore.Write` lehnt ein Gerät ab, das ausserhalb der erlaubten Abschnitte läge. Sonst wäre es
  geschrieben und beim nächsten Lesen wieder weg. Der Fehler fällt so beim Einrichten auf.

**Zeitpunkt:** `ResolverConfig` liest seinen Abschnitt nur einmal, beim ersten Auflösen einer Assembly. Die Datei
muss also vorher angehängt sein. Das galt für `AddUserSettings` schon bisher (vor dem ersten Lesen).

Eine Sperrliste (`AssemblyResolving`, `Plugins` …) ist verworfen: Jeder neue sicherheitsrelevante Abschnitt müsste
dort nachgetragen werden, und ein vergessener fällt nicht auf.

### 123.3 Für Agenten

Hosts, deren Benutzerdatei nur das eigene Konto schreiben kann (`%LOCALAPPDATA%`), ändern nichts. Hosts mit einer
Datei für alle Konten stellen um auf `AddUserSettings(file, NativeDeviceSettingsStore.SectionPath)`, plus eigene
Abschnitte, die wirklich dorthin gehören. Eine eigene „vertrauenswürdige“ Zweitkonfiguration als Umgehung
(MiniStore: `Program.TrustedConfiguration`) kann danach entfallen.

### 123.4 Tests

`ITVComponents.AgentServices.Test/SectionScopedUserSettingsTest.cs` prüft:

- ohne Abschnitte unverändert;
- Filter an der `:`-Grenze und ohne Rücksicht auf Gross-/Kleinschreibung;
- erneutes Filtern beim Neuladen;
- Warnung ohne Werte;
- Schreiben ausserhalb abgelehnt, innerhalb möglich;
- nur leere Angaben werfen.

## 124. Module beim Publish paketieren — **kein Schema-Change, neues Paket, opt-in**

Ein Modul für den Update-Dienst (§116) ist der Publish-Ordner eines Plugin-Projekts als Zip. Neu erzeugt das Paket
`ITVComponents.UpdateService.ModuleBuild` dieses Zip am Ende von `dotnet publish` bzw. des Publish in Visual
Studio. Es prüft das Modul dabei so, wie es der Dienst beim Installieren tut. Was der Dienst ablehnen würde, lässt
schon den Publish scheitern und nicht erst die Installation auf der Kasse.

### 124.1 Im Modul-Projekt

```xml
<PropertyGroup>
  <EnableDynamicLoading>true</EnableDynamicLoading>
  <ItvModulePackage>true</ItvModulePackage>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="ITVComponents.UpdateService.ModuleBuild" Version="…" PrivateAssets="all" />
  <!-- Verträge nicht mitkopieren -->
  <PackageReference Include="ITVComponents.AgentServices.Abstractions" Version="…" ExcludeAssets="runtime" />
</ItemGroup>
```

Ergebnis: `<PublishDir>\..\<ItvModuleId>-<Version>.zip`, also z.B. `bin\Release\net10.0\Shop.Printer-1.2.3.zip`.
Die Build-Ausgabe nennt Pfad, Anzahl Dateien, Grösse, Haupt-Assembly und SHA-256. Hochgeladen wird das Zip wie
bisher in der Maske `/Connectivity/Updates`. Id und Fassung des Moduls legt die Freigabe im Web fest, nicht das Zip.

| Eigenschaft | Vorgabe | Bedeutung |
|---|---|---|
| `ItvModulePackage` | – | `true` schaltet das Paketieren ein |
| `ItvModuleId` | `$(AssemblyName)` | Namensteil des Zips |
| `ItvModulePackagePath` | `<PublishDir>\..\<Id>-<Version>.zip` | Ziel; darf nicht im Publish-Ordner liegen |
| `ItvModuleAllowedContracts` | leer | `;`-getrennte Dateinamen von Verträgen, die das Modul trotzdem mitbringt, weil der Host sie nicht hat |
| `ItvModuleBuildTaskAssembly` | aus dem Paket | nur beim Einbinden der `.targets` aus dem Quellcode |

### 124.2 Was geprüft wird (Build-Fehler `ITVMOD001`–`003`)

- **Genau eine Haupt-Assembly:** aus `module.json` (`mainAssembly`) oder der einzigen `.deps.json`. Ohne
  `EnableDynamicLoading` fehlt die `.deps.json`.
- **Framework-abhängig:** Ein Modul läuft in der Runtime seines Hosts. `SelfContained=true` bzw. eine
  mitgebrachte Runtime (`hostfxr.dll`, `coreclr.dll` …) ist ein Fehler.
- **Haupt-Assembly kein Vertrag:** Ein Modul lädt in einem eigenen Kontext, ein Vertrag nie.
- **Unlesbare DLL** im Publish-Ordner.
- Das Zip darf nicht im Publish-Ordner liegen, sonst packt es sich selbst.

### 124.3 Verträge werden weggelassen

Vertrags-Assemblies (`ITVComponents.PluginContract`, also jedes ITVComponents-Paket und markierte Abstraktionen
der Anwendung) lässt das Paketieren weg, samt `.pdb`, `.xml`, `.dll.config` und Satelliten-Assemblies. Der Host
hat sie, `ModuleLoadContext` nimmt sie immer von ihm, und `ModuleFiles.Stage` lehnt ein Modul mit eigener Kopie ab.
Die weggelassenen werden in der Build-Ausgabe genannt.

Weglassen statt Fehler hat einen Grund: Der Publish kopiert sie auch bei richtiger Referenz mit. Bei einer
**Projekt**referenz halten `<Private>false</Private>` und `<ExcludeAssets>runtime</ExcludeAssets>` nur die
referenzierte Assembly selbst draussen, ihre eigenen Projektreferenzen nicht (im Probe-Publish nachgewiesen). Wie
weit `ExcludeAssets="runtime"` bei einer **Paket**referenz die Abhängigkeiten erfasst, ist nicht geprüft. Das
Weglassen deckt beides ab. Andere Abhängigkeiten eines Vertrags (z.B. Roslyn über `ITVComponents.Scripting.CScript`)
sind keine Verträge und bleiben im Zip. Sie belegen Platz, schaden aber nicht.

Hat der Host einen Vertrag ausnahmsweise nicht, gehört dessen Dateiname in `ItvModuleAllowedContracts`. Sonst
fehlt er dem Modul zur Laufzeit.

### 124.4 Technik

- `netstandard2.0`, damit der Task auch im MSBuild von Visual Studio (.NET Framework) läuft.
- Er läuft per `TaskHostFactory` in einem eigenen Prozess. Sonst halten die MSBuild-Knoten die Task-DLL nach dem
  Publish gesperrt.
- Das Paket ist eine Entwicklungsabhängigkeit (`developmentDependency`) und landet nicht im Modul.
- `Directory.Build.targets`: `ItvNoPluginContract=true` nimmt ein Paket von der Vertragsmarke aus. Das gilt hier,
  denn das Build-Paket wird nie geladen.
- Die Logik steht in `ModulePackager` (`Validate`, `Pack`) und lässt sich ohne MSBuild verwenden.

### 124.5 Tests

`ITVComponents.UpdateService.Test/ModulePackagerTest.cs`:

- Ein gepacktes Modul geht durch `ModuleFiles.Stage`.
- Verträge werden mit allem Zugehörigen weggelassen, oder per Name behalten.
- Fehlerfälle: Haupt-Assembly, `self-contained`, Zip im Publish-Ordner, leerer Ordner.

Dazu kommt ein Probe-Publish eines Plugin-Projekts mit Projektreferenz auf `ITVComponents.Plugins`.

## 125. JSON: `EnvelopePolymorphism` ersetzt `AssistedPolymorphism` — **kein Schema-Change, BREAKING (Datenformat)**

`SerializationTypingMode.AssistedPolymorphism` hat einen Wert in einen `SimpleContract`-Container gesteckt. Polymorph
war damit nur die Wurzel. Darunter schrieb System.Text.Json nach dem deklarierten Typ: Eine abgeleitete Klasse in
einer Property vom Basistyp verlor ihre Felder, und ein `object` kam als `JsonNode` zurück. Neu trägt jede offene
Stelle ihren Laufzeittyp selbst, auf jeder Ebene (Issue `docs/issue-json-01-envelope-converter-fuer-offene-polymorphie.md`).

### 125.1 Das Format

```json
{
  "Name": "Monatsstatistik",
  "Filter": { "$type": "ssv.dateFilter", "$value": { "From": "2026-01-01", "To": "2026-01-31" } },
  "Args":   [ { "$type": "long", "$value": 42 }, "Text", true, { "$type": "list<ssv.item>", "$value": [ … ] } ]
}
```

- **Offene Stellen** sind `object`, abstrakte Klassen und Interfaces, die keine Sammlungen sind. Nur dort steht eine
  Hülle. Ein konkreter Typ wird als normales JSON geschrieben.
- **Primitive sind exakt.** Ohne Hülle stehen nur `string`, `bool` und `null`. Zahlen, `char`, `DateTime`,
  `DateTimeOffset`, `TimeSpan`, `Guid` und Enums werden umhüllt.
- **Typnamen** kommen aus `ManualTypeRegistry`. Ein Kurzname wird bevorzugt, sonst steht `Namespace.Typ, Assembly`
  **ohne Version**. Gelesen wird versionstolerant: Die Assembly wird über den einfachen Namen gesucht, zuerst unter
  den geladenen, in allen Load-Contexts.
- **Sammlungen** kommen in ihrem genauen Typ zurück. `List<>`, `HashSet<>` und `Dictionary<,>` sind ab Werk als
  `list`, `set` und `dict` angemeldet, daraus entstehen Namen wie `list<x>` oder `dict<string,x>`. `x[]` steht nur
  noch für echte Arrays.
- **Referenzen** (`preserveReferences: true`) funktionieren über Hüllgrenzen hinweg, Zyklen eingeschlossen.
- **Polymorphe Wurzel:** `ToJson<object>(…)` oder `ToJson(value, mode, null)` umhüllt die Wurzel. Eine umhüllte
  Wurzel, die in einen konkreten Typ gelesen wird, wird ausgepackt und gegen ihn geprüft.
- **Unbekannter Typ:** In einer `object`-Stelle kommt der Wert als `JsonNode` zurück. Ist der Typ nur nicht
  angemeldet, wird das als Report geloggt, sonst (umbenannt, entfernt) als Error. In jeder anderen Stelle gibt es eine
  `JsonException`. Ein aufgelöster Typ, der nicht zum deklarierten passt, ergibt ebenfalls eine `JsonException`.
- **Native Polymorphie** (`[JsonPolymorphic]`, `ExtendNativeProtocolType`) bleibt bei System.Text.Json.
  `AllowOutOfOrderMetadataProperties` ist jetzt in allen Modi gesetzt: Discriminator und `$id`/`$ref` müssen nicht
  mehr zuerst stehen.

### 125.2 Was entfällt (BREAKING)

- **`SerializationTypingMode.AssistedPolymorphism`.** Wer den Wert benutzt, bekommt einen Compile-Fehler. Die Zahlen
  der übrigen Werte bleiben: `StaticTyping = 0`, `NativePolymorphism = 2`, `EnvelopePolymorphism = 3`.
- **Daten im alten Format werden nicht gelesen.** Eine Wurzel oder Stelle mit `"$$Type"` und einer `"Data"`-Liste
  ergibt eine `JsonException` mit Hinweis auf die Migration.
- `SimpleContract`, `TypedArray` (IPC) und `WorkflowVariableBag` sind entfernt, ebenso
  `ManualSerializationData.ReadValues`/`UnresolvedPayload` und die `IManualSerializer`-Sonderbehandlung im
  `DynamicContractResolver`. `ConfigureType` selbst bleibt.
- `IManualSerializer` ist `[Obsolete]` und kein `IJsonOnSerializing`/`IJsonOnSerialized` mehr. Im neuen Modus läuft
  er über eine Brücke: Die Einträge werden als Objekt mit einer Property je Eintrag geschrieben. Ausserhalb des neuen
  Modus wird ein solcher Typ wie jede andere Klasse serialisiert. Neue Typen nehmen eine normale Klasse mit
  `object`-Feldern.
- `TypedParam`, `ResolvableArray<T>`, `TypeDescriptor` (IPC) und `IterationFailure` (Workflow) sind normale Klassen
  und keine `IManualSerializer` mehr.
- **Kurznamen** dürfen die Zeichen `< > , [ ]` nicht enthalten. `object`, `list`, `set` und `dict` sind ab Werk
  vergeben.

### 125.3 Was sich für IPC und Workflow ändert

- **IPC:** Methodenargumente und Rückgabewerte reisen im neuen Format. Damit kommen eine Ableitung in einem Parameter
  vom Basistyp, eine `List<T>` als Liste und ein `int` als `int` an. Bisher kamen sie verkürzt, als Array bzw. als
  `long` an. **Client und Server müssen denselben Stand haben.** Unter `RestrictArgumentTypes` kommt ein Argument
  unregistrierten Typs weiterhin als `null` an (§110.2).
- **Workflow-Variablen** (`WorkflowJson.SerializeVariables`) sind ein JSON-Objekt mit einer Property je Variable, jeder
  Wert umhüllt. Das betrifft Instanzen, Tokens, Kompensationen, Nachrichten-Nutzlasten, Zeitpläne und das Archiv.
  Gelesen wird weiter nur mit Positivliste. Ein nicht angemeldeter Typ kommt untypisiert zurück (Liste,
  Dictionary, Primitive) und steht im Log.
- **Workflow-Definitionen** (`WorkflowJson.Serialize`/`Deserialize`, Export/Import) behalten ihr Format mit den
  `kind`-Discriminatoren. Nur die offenen Stellen (`Literal` einer Bindung, Knoten-`Configuration`, Startwerte des
  Zeitplans) werden umhüllt. Bisher kamen dort `long`, `double`, `DateTime`, `Guid` und Enums verfälscht zurück.
  **Bestehende Definitionen bleiben lesbar:** Eine blanke Zahl wird wie bisher nach der Staffel int, long, decimal,
  double gelesen. Neu wird unter der Positivliste gelesen. Ein nicht angemeldeter Datensatz kommt als `JsonNode`
  statt als `JsonElement` zurück, `WorkflowJson.Materialize` nimmt beides.

### 125.4 Für den Host

1. Alle Prozesse, die miteinander über IPC reden, gleichzeitig aktualisieren.
2. **Workflow:** Laufende und geparkte Instanzen können ihre Variablen nach dem Update nicht mehr lesen. Sie müssen
   vor dem Update abgeschlossen werden. Wo das nicht geht, werden sie verworfen und neu gestartet. Dasselbe gilt für
   offene Kompensationen, Zeitpläne mit festen Startwerten, Nachrichten in der Outbox und das Archiv.
   Definitionen brauchen nichts.
3. Eigene Ablagen, die mit `AssistedPolymorphism` geschrieben wurden, einmalig umschreiben oder verwerfen.
4. Aufrufe mit `AssistedPolymorphism` auf `EnvelopePolymorphism` umstellen. Wer bisher den Wert aus dem
   `SimpleContract` las, liest jetzt mit dem Zieltyp oder mit `object`.
5. Typen, die länger liegen als ein Prozessaufruf, mit `JsonHelper.RegisterManualType<T>("kurzname")` anmelden. Ein
   Typname ohne Kurzname bricht beim Umbenennen oder Verschieben der Klasse oder der Assembly.

### 125.5 Neu

- **`JsonHelper.UseEnvelopePolymorphism(options)`** hängt die Hülle an eigene `JsonSerializerOptions` an und lässt
  alles andere, wie es ist. Preserve geht auf diesem Weg nicht, weil es den Scope der JsonHelper-Aufrufe braucht.
- `NewtonsoftStrategy` lehnt `EnvelopePolymorphism` mit `NotSupportedException` ab.

### 125.6 Behoben

- `DefaultJsonStrategy.WriteObject` mit eigenen Options (Datei und Stream) warf nach erfolgreichem Schreiben eine
  `NotSupportedException`, weil ein `return` fehlte. Das betraf u.a. `JsonSettings.SaveSettingsToStream`.

### 125.7 Tests

- `ITVComponents.Tests/EnvelopePolymorphismTests.cs`: Ebenen, Primitive, Sammlungen, Typnamen, Positivliste,
  Referenzen, Nebenläufigkeit, Brücke, altes Format.
- `ITVComponents.InterProcessCommunication.NamedPipe.Test/InMemoryHubTest.cs`: Argumente über den echten IPC-Weg.
- `ITVComponents.Workflow.Test/WorkflowVariableJsonTest.cs`: Variablen, `IterationFailure`, Kompensationen,
  Definitionen, bestehender Bestand.

### 125.8 Die übrigen `IManualSerializer`-Typen sind normale Klassen (BREAKING für eigene Tasks)

`DynamicResult`, `LinqParameter`, `RemoteDataParameter`, `LogMessageEventArgs`, `TaskBase`, `ProcessTaskBase`,
`ProcessPackageBase` und `TaskScheduler.ScheduleRequest` (samt `DeferredScheduleRequest`/`PeriodScheduleRequest`)
implementieren `IManualSerializer` nicht mehr:

- **Datenklassen** werden über ihre Felder serialisiert (`[JsonInclude]`), offene Werte wie `Value` behalten ihren
  Typ. `DynamicResult` hat einen eigenen Converter: Er schreibt eine Property je Spalte, `DBNull` als `null`.
- **Tasks:** `TaskBase.CompleteObjectData()` und das überschreibbare `ApplyObjectData()` entfallen, ebenso
  `ProcessPackageBase.CompleteObjectData()`. **Eine eigene Task- oder Paket-Klasse** entfernt diese Überschreibungen
  und macht ihre Felder stattdessen mit `[JsonInclude]` oder als öffentliche Properties sichtbar. Sie braucht einen
  parameterlosen Konstruktor, er darf privat sein, dann mit `[JsonConstructor]`. Ein Feld, dessen Name schon in einer
  Basisklasse vorkommt, bekommt `[JsonPropertyName]` (z.B. `priority`).
- `ProcessPackageBase` setzt nach dem Lesen das Paket an seinen Tasks wieder (`IJsonOnDeserialized`).
  `ScheduleRequest` schreibt seinen Prozessor per Name und sucht ihn beim Lesen wieder.
- **Neu: `[TransferByValue]`** (`ITVComponents.Json`). Bisher hat die IPC ein `IManualSerializer` als Wert
  zurückgegeben, auch wenn die Methode ein Interface liefert (z.B. `IDbDataParameter CreateParameter(…)`), statt einen
  Proxy dafür auszugeben. Diese Rolle übernimmt jetzt das Attribut. Die oben genannten Typen tragen es. Ein eigenes
  `IManualSerializer` gilt weiterhin als „per Wert".

## 126. `AesEncryptor`: Format Version 2 (authentifiziert) — **kein Schema-Change, Verhaltensänderung**

Neu verschlüsselte Werte haben ein neues Format. Bestehende Werte bleiben lesbar (Issue
`docs/issue-security-01-aes-format-v2.md`).

### 126.1 Was sich ändert

- **Verfahren:** AES-256-GCM statt AES-256-CBC. Veränderte oder abgeschnittene Daten fallen jetzt auf, vorher gab es
  keinen Integritätsschutz.
- **Schlüssel aus einer Passphrase:** PBKDF2-HMAC-SHA256 mit **600'000** Runden statt PBKDF2-HMAC-SHA1 mit 10'000. Der
  abgeleitete Hauptschlüssel wird pro Prozess gepuffert, und jeder Wert bekommt über HKDF einen eigenen Schlüssel. Die
  erste Ver- oder Entschlüsselung eines Prozesses dauert deshalb spürbar (Bruchteile einer Sekunde), die weiteren nicht.
- **Neu: Variante für Zufallsschlüssel** (`EncryptWithKey`, `GetEncryptStreamWithKey`) ohne Schlüsselstreckung. Sie
  verlangt mindestens 128 Bit. Mandantenschlüssel (`TenantPassword`) werden damit verschlüsselt (`CipherExtensions`,
  Plugin-Konstanten). Ein von Hand gesetztes `TenantPassword` unter 16 Bytes führt beim Verschlüsseln zu einem Fehler.
- **Streams** werden in Segmenten von 64 KiB verschlüsselt, jedes geprüft. Ein Stream muss nach dem Schreiben
  `Dispose()` erhalten, wie bisher.
- **Getrennt gespeicherte Parameter** (`Encrypt(…, out iv, out salt)`, `GetEncryptStream(…, out iv, out salt)`): Der IV
  ist in Version 2 **14 Bytes** lang (bisher 16), das Salt **länger** als 32 Bytes (es trägt die Schlüsselparameter).
  Feste Feldgrössen beim Konsumenten müssen das aufnehmen; Text- bzw. Base64-Felder ohne Grenze sind unproblematisch.
- **Fehler:** Jeder Fehler beim Entschlüsseln (falscher Schlüssel, veränderte Daten, kaputtes Base64, beide Versionen)
  ist dieselbe `CryptographicException` „The value could not be decrypted (wrong key or modified data)". Der Grund
  steht im Debug-Log.

### 126.2 Bestehende Werte

- Werte in Version 1 werden weiter gelesen. Wer einen Wert neu speichert, schreibt Version 2.
- **Beim Lesen eines Strings in Version 1** steht eine Warnung mit Stacktrace im Log, einmal pro Aufrufstelle und
  Prozess. Ihr nachgehen und den Wert neu verschlüsseln, z.B. die Einstellung neu speichern.
- **`AesEncryptor.IsLegacyFormat(string)`** bzw. `(byte[])` findet Werte im alten Format gezielt, z.B. beim Durchsuchen
  von Einstellungen nach `encrypt:`-Werten.
- **Ältere Prozesse können Version 2 nicht lesen.** Alle Prozesse, die verschlüsselte Werte teilen (Web, Worker,
  Agent), gleichzeitig aktualisieren.

### 126.3 Behoben

- `CryptDecoratorStream` las den Kopf eines Streams mit `Stream.Read`, ohne die gelesene Länge zu prüfen. Bei
  Netzwerk- oder gepufferten Streams konnten IV und Salt dadurch falsch gelesen werden. Jetzt `ReadExactly`.

### 126.4 Tests

`ITVComponents.Tests/AesEncryptorTests.cs`: Rundreisen (Passphrase, Schlüssel, Streams über Segmentgrenzen, getrennte
Parameter), Lesen von Version 1 über eine unabhängige Referenzimplementierung, Warnung einmal pro Stelle, einheitliche
Exception, gefälschte Iterationszahl, veränderte, gekürzte und umsortierte Streams.

## 127. Mandantenschlüssel mit dem Anwendungsschlüssel geschützt — **Schema-Change (Spalte breiter, manuelles SQL)**

Ein Mandantenschlüssel (`Tenants.TenantPassword`) verschlüsselt die Daten seines Mandanten. Bisher lag er im Klartext
in derselben Datenbank wie diese Daten, ein Datenbank-Abfluss gab also beides preis. Neu wird er mit dem Schlüssel der
Anwendung (`PasswordSecurity`, ausserhalb der Datenbank konfiguriert) verschlüsselt abgelegt (Issue
`docs/issue-security-01-aes-format-v2.md`, Teil C).

### 127.1 Schema: Spalte verbreitern — **vor dem Update ausführen**

Der geschützte Wert ist länger als die bisherigen 125 Zeichen. Die Spalte bekommt 512 Zeichen (`[MaxLength(512)]` am
Modell). Für den Security-Kontext gibt es keine generierte Migration, das SQL ist von Hand auszuführen (Schema anpassen,
Vorgabe `dbo` bzw. `public`):

```sql
-- SQL Server
ALTER TABLE [dbo].[Tenants] ALTER COLUMN [TenantPassword] nvarchar(512) NULL;
```

```sql
-- PostgreSQL
ALTER TABLE "public"."Tenants" ALTER COLUMN "TenantPassword" TYPE character varying(512);
```

**Reihenfolge:** zuerst das SQL, dann das Update. Ohne breitere Spalte scheitert das Anlegen eines Mandanten mit eigenem
Schlüssel („String or binary data would be truncated" bzw. „value too long"), und der Start-Umzug (127.3) meldet bei
jedem Start einen Fehler, ändert aber nichts.

### 127.2 Was sich ändert

- **Gespeichert** wird `tk1:` plus der mit `PasswordSecurity` verschlüsselte Schlüssel.
- **Eine Stelle für alles:** `TenantKeys` (`…TenantSecurity.Shared.Security`) erzeugt (`CreateProtected`), schützt
  (`Protect`) und liest (`Unprotect` als Text, `KeyBytes` als Bytes). Alle Leser und Schreiber im Toolkit gehen darüber:
  `CipherExtensions`, die beiden `DbPluginFormatter`, die Admin-Masken (MudBlazor und Telerik), Onboarding (MudBlazor
  und Telerik).
- **Eigener Code, der `TenantPassword` direkt liest** (z.B. `Convert.FromBase64String(tenant.TenantPassword)`), muss auf
  `TenantKeys.KeyBytes(tenant.TenantPassword)` bzw. `TenantKeys.Unprotect(…)` umgestellt werden. Eigener Code, der einen
  Schlüssel erzeugt, nimmt `TenantKeys.CreateProtected()`.
- Ein noch ungeschützter Schlüssel wird weiter gelesen, mit einer Warnung pro Schlüssel im Log.

### 127.3 Start-Umzug

`TenantKeyProtectionService` schützt beim Start alle noch ungeschützten Schlüssel. Er wird von allen Ausprägungen (flach,
Identity, Baum) registriert, ist idempotent und ändert den Schlüssel selbst nicht: Bestehende verschlüsselte Daten
bleiben lesbar. Scheitert er (Spalte noch zu schmal, `PasswordSecurity` nicht konfiguriert), steht ein Fehler im Log,
und er versucht es beim nächsten Start wieder.

### 127.4 Für den Host

1. SQL aus 127.1 ausführen.
2. Sicherstellen, dass **alle Prozesse**, die Mandantenschlüssel brauchen (Web, Worker, Agent), `PasswordSecurity` mit
   **demselben** Anwendungsschlüssel initialisieren. Im DPAPI-Modus ist der Schlüssel an Maschine bzw. Benutzer
   gebunden: Für mehrere Server ist der AES-Modus (`PasswordSecurity.InitializeAes`) nötig.
3. Update einspielen. Nach dem ersten Start steht im Log „Protected N tenant key(s) with the application key".
4. **Den Anwendungsschlüssel sichern.** Ohne ihn sind die Mandantenschlüssel, und damit alle Mandantendaten, nicht mehr
   lesbar.

### 127.5 Behoben

- `StringDecryptor` (`ITVComponents.Formatting`) verschluckte Entschlüsselungsfehler mit einem leeren `catch`. Jetzt
  steht der Grund im Debug-Log, bevor er auf den Anwendungsschlüssel ausweicht.

### 127.6 Tests

`ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Test/TenantKeysTest.cs`: neuer Schlüssel geschützt und
passend zur Spalte, `Protect` idempotent, ungeschützter Schlüssel mit einer Warnung lesbar, Start-Umzug schützt nur
ungeschützte Schlüssel und ist idempotent.

## 128. Pfad-Modus: Default-Mandant, Mischbetrieb MVC + Blazor, Mandantenwechsler — **kein Schema-Change, Verhaltensänderung**

Aus den Archibald-Issues `docs/ISSUE-Archibald-TenantPathPrefix-RootRedirect-DefaultScope.md`,
`…-PermissionScope-DoubleRegistration.md`, `…-TenantPathPrefix-MvcMixedHost.md` und `…-TenantSwitcher-Toolkit.md`.

### 128.1 `/` leitet auf den Default-Mandanten um

`UseTenantPathPrefix()` leitete `/` immer auf den ersten berechtigten Mandanten um. Neu fragt die Middleware die
`ScopedPermissionScopeOptions.DefaultScopeExpression`, wie es die Doku schon versprach. Im Pfad-Modus ist das die
einzige Stelle, an der die Expression überhaupt zum Zug kommt: Danach steht der Mandant in der URL.

- Die Antwort gilt nur, wenn sie einer der berechtigten Mandanten ist (Gross-/Kleinschreibung egal, umgeleitet wird
  auf die Schreibweise des Mandanten). Sonst geht es auf den ersten, mit einer Warnung im Log.
- Wirft die Expression, steht ein Fehler im Log, und es geht auf den ersten. Dasselbe gilt jetzt auch in der
  Scope-Auflösung (`ResolvingPermissionScope`), wo eine werfende Expression bisher die Anfrage scheitern liess.
- Die Expression wird mit dem `IContextUserProvider` gefragt (`AddBlazorContextUser()`); ausserhalb eines Circuits
  liefert er `HttpContext.User`. Ohne registrierten Provider geht es auf den ersten, mit Warnung. Die mitgelieferte
  Vorgabe (`ScopedPermissionScopeOptions.FirstEligibleScope`) braucht keinen.

### 128.2 Eine `IPermissionScope`-Strategie

`UseCookiePermissionScope` und `AddBlazorPermissionScope` registrieren beide `IPermissionScope`, bisher gewann still
die letzte Registrierung.

- **`AddBlazorPermissionScope` ersetzt** einen vorher registrierten `IPermissionScope`, analog zu
  `AddBlazorContextUser`. Eine Strategie, die **danach** registriert wird, gewinnt weiterhin.
- **Beim Start** steht im Log, welche Strategie aktiv ist (`PermissionScopeRegistrationReport`, Information), bei
  mehreren Registrierungen eine Warnung mit allen.
- **Eine Abfrage pro Anfrage:** Die Middleware gibt die berechtigten Mandanten, die sie für die Prüfung des Segments
  ohnehin liest, an die Scope-Auflösung derselben Anfrage weiter (`RequestEligibleScopes`, einmalig und nur für
  dieselben Identitäten). `ScopedPermissionScope` fragt bei einem vollen MVC-Request also nicht ein zweites Mal.

Im Mischbetrieb bedient `ScopedPermissionScope` beide Welten: Ein voller MVC-Request ist ein eigener DI-Scope und löst
seinen Mandanten aus der URL auf, wie ein Tab. Zwei Tabs mit verschiedenen Mandanten bleiben damit auch in MVC getrennt.
`UseCookiePermissionScope` und das Cookie `CurrentTenant` werden dann nicht mehr gebraucht.

### 128.3 Mischbetrieb MVC + Blazor im Pfad-Modus

Ein MVC-Host mit Mandanten-Routen kann die Blazor-AdminViews im Pfad-Modus betreiben:

```csharp
services.AddBlazorContextUser();
services.AddBlazorPermissionScope(o =>
{
    o.RouteOverrideParam = "tenant";
    o.TenantSource = TenantSource.PathSegment;
    o.UnknownSegmentHandling = UnknownTenantSegmentHandling.PassThrough;   // NEU, siehe unten
    o.DefaultScopeExpression = /* wie bisher in den Cookie-Optionen */;
});
services.AddTenantSwitcher();
// UseCookiePermissionScope entfällt; UseTenantSwitch auf false
```

- **`UnknownSegmentHandling = PassThrough`:** Ein erstes Segment, das kein berechtigter Mandant ist, beantwortet die
  Middleware nicht mehr mit 404, sondern lässt den Pfad stehen. `/swagger`, Controller-Routen ohne Mandant, Hubs und
  Callbacks laufen damit ohne Pflege von `AuthPathExclusions`. Vorgabe bleibt `Reject` (reiner Blazor-Host).
- **`{tenant:permissionScope}`-Routen matchen im Pfad-Modus nicht mehr**, sobald die Middleware die Anfrage geprüft hat
  (`Global.TenantPathParameterItemKey`). Der Mandant ist dann schon aus dem Pfad genommen; was an seiner Stelle steht,
  ist ein Seitenpfad oder ein fremder Mandant. Ein fremder Mandant endet so im 404 von MVC, gleich wie ein Mandant, den
  es nicht gibt. Gilt nur für eingehende Anfragen, die Link-Erzeugung ist unverändert. **Für den Host:** Routen, die es
  **nur** mit Mandant gibt (`[Route("/{tenant:permissionScope}/…")]`), brauchen die Variante ohne Mandant.
- **`DefaultContextUserProvider.RouteData`** (also `IHttpContextUserProvider`) liefert den Mandanten jetzt auch im
  Pfad-Modus: Das von der Middleware geprüfte Segment wird über eine Kopie der Routenwerte gelegt. Die Schlüssel liegen
  neu im Kern: `Global.TenantSegmentItemKey` (`TenantPathPrefixMiddleware.TenantSegmentItemKey` bleibt, gleicher Wert)
  und `Global.TenantPathParameterItemKey`.
- **`POST /SwitchTenant`** antwortet im Pfad-Modus mit 409 und einer Warnung im Log, statt still ein Cookie zu setzen,
  das niemand mehr liest. Der Wechsel ist dort eine Navigation (128.4).

**Einschränkung:** Code, der den Mandanten über `GetRouteData()` direkt liest (ohne `IContextUserProvider`), sieht ihn
im Pfad-Modus weiterhin nicht.

### 128.4 Mandantenwechsler: `ITenantSwitcher` und Komponente `TenantSwitcher`

- **`ISecurityRepository.GetRootTenants` im flachen Repository:** liefert die berechtigten Mandanten als Wurzeln ohne
  Kinder, dieselbe Auswahl und Reihenfolge wie `GetEligibleScopes`. `GetChildTenants` ist dort leer. Eine Komponente
  braucht damit keine Fallunterscheidung flach/Baum mehr.
- **`ITenantSwitcher`** (`AddTenantSwitcher()`, Paket `ITVComponents.WebCoreToolkit.Blazor`, Implementierung
  `DefaultTenantSwitcher`), das Gegenstück zu `ICultureSwitcher`: `CurrentTenant`, `GetRootsAsync`/`GetChildrenAsync`
  (Baum stufenweise, die Rollen-Ids bleiben im Dienst), `BuildUrlFor(tenant)` (Mandant ersetzt statt vorangestellt;
  Kultur, Asset, virtuelles Verzeichnis, Query und Fragment bleiben; Query-Modus setzt `?tenant=`),
  `BuildStartUrlFor(tenant)`, `SwitchTo(tenant)` (voller Seitenladevorgang). Funktioniert ohne Circuit, dann aus dem
  Request: Ein MVC-View kann damit eigene Links bauen.
- **Komponente `TenantSwitcher`** (Paket `ITVComponents.WebCoreToolkit.Blazor.MudBlazor`, Namespace
  `ITVComponents.WebCoreToolkit.Blazor.SharedComponents`): Chip mit dem aktuellen Mandanten, Menü mit `MudTreeView`.
  Jeder Eintrag ist ein echter Link. Die Mandanten werden beim ersten Öffnen geladen. Parameter: `SearchThreshold`
  (Suchfeld ab N Einträgen), `SwitchToStartPage`, `RenderPopoverProvider`, Texte (`Label`, `EmptyText`,
  `SearchPlaceholder`) und Darstellung.
- **Nur interaktiv.** Im MVC-Layout läuft sie als interaktive Insel:

  ```cshtml
  <base href="@baseHref" />   @* wie <TenantBaseHref />: Kultur + Asset + Mandant + "/" *@
  …
  <component type="typeof(TenantSwitcher)" render-mode="ServerPrerendered" param-RenderPopoverProvider="true" />
  …
  <script src="_framework/blazor.web.js"></script>
  ```

  Vorher prüfen: Der `<base href>` verändert relative URLs in allen Views (mit `~/`/`Url.Content` unkritisch), und das
  CSS von MudBlazor muss sich mit dem Theme des Hosts vertragen. Jede MVC-Seite startet einen eigenen Circuit.

### 128.5 Tests

`ITVComponents.WebCoreToolkit.Tests`: `TenantPathPrefixMiddlewareTests` (Default-Redirect in allen Fällen, Weitergabe
der berechtigten Mandanten, Markierung, `PassThrough`), `PermissionScopeMixedHostTests` (Ersetzen, Start-Log,
einmalige Weitergabe), `TenantPathRequestDataTests` (`DefaultContextUserProvider`, Routen-Constraint),
`TenantSwitcherTests` (Adressen in Pfad- und Query-Modus, Startseite, Baum, Fehler).
`ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Test/ClientAppMachineAccessTest.cs`: flaches
`GetRootTenants` gleich `GetEligibleScopes`, Maschinenzugang, keine Kinder.

## 129. `DeclaredFieldsForm`: Breite, Prüfregeln, Feldarten, Mehrfachauswahl — **kein Schema-Change, additiv**

Aus dem MiniStore-Issue `docs/ISSUE-MiniStore-DeclaredFieldsForm-Layout-Validation.md`. Alle neuen Eigenschaften
sind optional, ohne sie zeichnet und prüft die Maske wie bisher.

### 129.1 Neu an `DeclaredField`

| Eigenschaft | Wirkung |
|---|---|
| `ColumnSpan` | Breite ab `sm` in Spalten von 12, ausserhalb 1–12 auf den Rand gesetzt. Leer = bisherige Regel. |
| `MaxLength` | Text, Mehrzeilig, E-Mail, Telefon, URL. Begrenzt die Eingabe (mit Zähler) und fängt zu lange Vorbelegungen. |
| `Min`/`Max` | Zahl. Bewusst nicht am Regler, der einen Wert still auf den Rand setzen würde: Die Prüfung meldet ihn. |
| `MinDate`/`MaxDate` | Datum (nur der Tag zählt) und Datum+Uhrzeit. Der Kalender sperrt Tage ausserhalb. |
| `Pattern`, `PatternSyntax`, `PatternMessage` | Muster auf den **ganzen invarianten** Wert, nicht für Ja/Nein und Mehrfachauswahl. Eigene Meldung als Klartext oder Kultur-JSON. |

`PatternSyntax` (Vorgabe `Wildcard`):
- **`Wildcard`** für Endbenutzer: `*` beliebig viele beliebige Zeichen, `?` genau eines, `#` eine Ziffer 0–9, `@` ein
  Buchstabe (auch Umlaute) oder eine Ziffer. `\` macht das nächste Zeichen wörtlich (`\#`, `\`). Gross-/Kleinschreibung
  zählt nicht. Beispiel `CH-####`. Ein Platzhalter-Muster ist nie ungültig.
- **`Regex`**: .NET-Ausdruck, ebenfalls auf den ganzen Wert. Ein ungültiger Ausdruck markiert das Feld als fehlerhaft
  (`InvalidRuleMessage`) und steht einmal als Fehler im Log. Ein leeres, freiwilliges Feld blockiert er nicht.
- Jeder Vergleich läuft mit 250 ms Zeitlimit (`DeclaredFieldPattern.MatchTimeout`). Läuft es ab, gilt die Regel als
  kaputt: Fehler am Feld und im Log, ohne den Wert.
- `DeclaredFieldPattern.TryCreate` prüft ein Muster schon im Editor der Felddefinitionen.

### 129.2 Neue Feldarten (am Ende angehängt)

`Email`, `Phone`, `Url` sind Textfelder mit passender Tastatur (`InputType`) und Prüfung: eine nackte Adresse;
Ziffern, Leerzeichen und `+ ( ) - / .` mit mindestens drei Ziffern; absolute `http`/`https`-Adresse.
`MultiChoice` liefert in `TryGetResult` eine `IReadOnlyList<string>`, in `TryGetInvariantResult` eine JSON-Liste
(`["a","ä"]`, Umlaute roh). Als Vorbelegung gehen eine Liste, eine JSON-Liste (Text oder `JsonElement`) oder ein
einzelner Wert.

`SettingKind` (AgentServices) bleibt bei sieben Arten: Seine Werte sind ein Anfangsstück von `DeclaredFieldKind`, die
Umwandlung als Zahl bleibt richtig. Die Projektionen von `CustomInfoField` und `UserTaskField` reichen die neuen
Eigenschaften nicht durch.

### 129.3 Meldungen

Neue Textparameter an `DeclaredFieldsForm`: `InvalidFieldMessage` (über der Maske, Feldnamen angehängt, wie
`RequiredFieldMessage`), `TooLongMessage`, `BelowMinimumMessage`, `AboveMaximumMessage` (`{0}` = die Grenze),
`InvalidFormatMessage`, `InvalidRuleMessage`. Ohne Parameter stehen englische Vorgaben da. Die Maske prüft jetzt alle
Felder auf einmal, statt nach fehlenden Pflichtfeldern aufzuhören.

**Verhalten:** Eine unlesbare Zahl oder ein unlesbares Datum gilt nur dann als Fehler, wenn das Feld eine Grenze hat.
Ohne Regeln bleibt alles wie bisher.

`DeclaredFieldsForm` injiziert neu `ILogger<DeclaredFieldsForm>`. In bUnit-Tests braucht es dafür `Services.AddLogging()`.

### 129.4 Tests

`ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test`: `DeclaredFieldPatternTest` (Platzhalter, Escape,
Umlaute/Normalisierung, Regex verankert, ungültige Ausdrücke) und `DeclaredFieldsFormRulesTest` (ungültiges Muster
markiert und einmal protokolliert, Muster gegen invarianten Wert, Länge, Bereich, Datumsgrenze, E-Mail/Telefon/URL,
Mehrfachauswahl, Breite, bisheriges Verhalten ohne Regeln).

## 130. Mandanten-Einstellungen: Seite `/TenantSettings` mit Reitern aus den Modulen — **kein Schema-Change, additiv**

**Einbau in einer Anwendung:** Schritt-für-Schritt-Anleitung samt Liste aller Reiter in
`docs/ISSUE-TenantSettings-Module.md`, Abschnitt „Einbau in einer Anwendung (Host)". §130–§133 beschreiben die
Änderungen im Einzelnen.

Aus `docs/ISSUE-TenantSettings-Module.md`, Schritt 1 (Grundlage). Die Einstellungen, die ein Mandant für sich selbst
pflegt, kommen auf eine Seite. Jedes Modul, ob aus dem Toolkit oder aus der Anwendung, steuert Reiter bei. Nur Blazor;
MVC bleibt, wie es ist. Die Toolkit-Reiter selbst (Onboarding-Admin, Abo, Zahlungen, Freigaben, Geräte) folgen in
den nächsten Schritten. Mit diesem Abschnitt kann eine Anwendung schon ihre eigenen Reiter anmelden.

### 130.1 Reiter anmelden

`ITVComponents.WebCoreToolkit.Blazor.TenantSettings`:

```csharp
services.RegisterSettingsModule<StoreReceiptSettings>(m =>
{
    m.Key = "store.receipt";                 // Deep-Link /TenantSettings/store.receipt
    m.TitleResource = typeof(StoreMessages); // oder m.Title als Klartext
    m.TitleKey = "Settings_Receipt";
    m.Icon = Icons.Material.Filled.Receipt;
    m.Order = 500;
    m.RequiredPermissions = "Store.Settings.Write";
    m.RequiredFeatures = "MiniStore.Core";
});
```

- **Key:** stabil, weil er im Deep-Link und in der Abschaltliste steht. Erlaubt sind ASCII-Buchstaben, Ziffern,
  `.`, `-` und `_`, er darf nicht auf `.` enden. Gross-/Kleinschreibung zählt nicht. Ein ungültiger Key wirft
  schon bei der Anmeldung. Bei einem doppelten Key gewinnt der erste, der zweite steht als Fehler im Log.
- **Rechte und Features:** dieselbe Regel wie bei `SecureView`, also IRGENDEINES der Rechte und IRGENDEINES der
  Features. Ohne beides ist der Reiter für jeden angemeldeten Benutzer sichtbar. Feinere Rechte prüft die Komponente
  selbst.
- **Die Komponente** injiziert ihre Dienste selbst und speichert selbst. Ein gemeinsames Speichern gibt es nicht.
  Über `[CascadingParameter] TenantSettingsContext? SettingsContext` bekommt sie den Key, `IsNarrow` (xs) und den
  Mandanten (`PermissionPrefix`). Auf ihrer eigenen Route ist der Kontext `null`.
- **Titel:** Zuerst `TitleResource`/`TitleKey`, dann `Title`, zuletzt der Key. Ein fehlender Resource-Key oder ein
  fehlender Titel steht einmal als Warnung im Log.
- Die Anmeldung kostet nichts, wenn die Seite aus ist. Module melden ihre Reiter deshalb immer an, sobald ihre Views
  aktiv sind.

### 130.2 Einschalten und einzelne Reiter abschalten

Im WebPart von AdminViews, neben `Onboarding` und `Help`:

```json
"TenantSettings": {
  "Activate": true,
  "DisabledModules": [ "payments.terminals", "connectivity.*" ]
}
```

- `DisabledModules` blendet Reiter über ihren Key aus. Ein Eintrag mit `.*` am Ende deckt alle Keys darunter ab:
  `payments.*` erfasst `payments.account`, aber nicht `paymentsx.foo`. Gedacht ist das für Anwendungen, die
  Systemansichten in eigenen Seiten zusammenfassen.
- Ein Eintrag, der auf keinen angemeldeten Reiter passt, steht beim Start als **Warnung** im Log, zusammen mit der
  Liste der angemeldeten Keys. Ebenfalls beim Start meldet sich ein doppelter Key (Startprüfung `IHostedService`).
- Im Code geht dasselbe mit `services.DisableSettingsModule("key")` und `services.ConfigureTenantSettings(o => …)`.
  Mehrere Quellen addieren sich: `Activate` ist ein ODER, die Abschaltlisten werden zusammengelegt.
- **Menü:** Der Host legt den Navigationseintrag `/TenantSettings` selbst an.

### 130.3 Die Seite

- `/TenantSettings` und `/TenantSettings/{Section}`, InteractiveServer, `[Authorize]`. Ein eigenes Recht hat die
  Seite nicht: Sichtbar ist, was die Reiter erlauben. Ist kein Reiter sichtbar, erscheint ein Hinweis. Ist die Seite
  nicht eingeschaltet, erscheint ein Hinweis und eine Warnung im Log.
- Ein unbekannter, abgeschalteter oder nicht sichtbarer Key öffnet den ersten sichtbaren Reiter. Der Reiterwechsel
  ersetzt die Adresse (`replace`). Nur der offene Reiter wird gebaut (`KeepPanelsAlive=false`).
- Ab `md` stehen die Reiter links, darunter oben. Auf `xs` zeigt ein Reiter nur sein Icon, wenn er eines hat.
- Ändert sich an Rechten oder Features etwas, werden die Reiter neu geprüft, wie bei `SecureView`.
- Wirft ein Reiter beim Zeichnen, zeigt er eine Fehlermeldung, und der Fehler steht mit dem Key im Log. Die Seite und
  die anderen Reiter bleiben bedienbar.
- Die Logik steckt in `TenantSettingsView` (ohne Route und Render-Modus). Ein Host kann sie auch in eine eigene Seite
  einbetten.

### 130.4 Alte Routen: `SettingsModuleRedirect`

Eine bisherige Einzelseite behält ihre Route und hüllt ihren Inhalt ein:

```razor
@page "/Account/Manage/Subscription"
<SettingsModuleRedirect Key="billing.subscription">
    <SubscriptionSettings />
</SettingsModuleRedirect>
```

Umgeleitet wird mit `replace` auf `/TenantSettings/<key>`, und zwar nur, wenn alle drei Bedingungen zutreffen:
1. die Seite ist eingeschaltet,
2. der Reiter ist angemeldet und nicht abgeschaltet,
3. der Benutzer darf ihn sehen.

Die Abfrage-Parameter gehen mit, so landen Rücksprünge externer Abläufe samt Parametern im Reiter. In jedem anderen
Fall zeigt die Hülle den Inhalt wie bisher. Ein abgeschalteter Reiter bleibt also über seine Route erreichbar, und wer
die Seite über ein anderes Recht nutzt, bleibt dort. Ein Key, unter dem nichts angemeldet ist, steht als Warnung im
Log, weil das ein Tippfehler in der Hülle ist.

### 130.5 Tests

`ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test/TenantSettings`:
- `SettingsModuleRegistryTest`: Reihenfolge, doppelter Key, Abschaltliste mit Muster, Warnung bei Eintrag ohne
  Treffer, Key-Regeln, Startprüfung einmal.
- `TenantSettingsViewTest`: nicht aktiv, Rechte, abgeschaltet, Deep-Link, unbekannter Key, Reiterwechsel ändert die
  Adresse, kaputter Reiter, Titel aus der Resource.
- `SettingsModuleRedirectTest`: alle drei Bedingungen einzeln, Abfrage-Parameter, Tippfehler im Key.

## 131. Mandanten-Administration als Reiter der Mandanten-Einstellungen; Sprache & Zeitzone getrennt — **BREAKING für eigene `IOnboardingAdminHandler`, kein Schema-Change**

`docs/ISSUE-TenantSettings-Module.md`, Schritt 2. Die Reiter von `/Onboarding/BillingProfile` sind eigene
Komponenten und werden als Reiter der Mandanten-Einstellungen (§130) angemeldet, sobald der Onboarding-Admin-Handler
registriert ist (`AddMudBlazorOnboardingViews` / `AddMudBlazorHierarchyOnboardingViews`).

### 131.1 Die Reiter

| Key | Komponente | Rechte (IRGENDEINES) | Order |
|---|---|---|---|
| `tenant.address` | `TenantAddressSettings` | `Onboarding.Admin.BillingProfile.View/Write` | 100 |
| `tenant.locale` | `TenantLocaleSettings` (**neu**) | dieselben wie das Rechnungsprofil | 110 |
| `tenant.users` | `TenantUsersSettings` | `Onboarding.Admin.Employees.View/Write` | 200 |
| `tenant.rolemappings` | `TenantRoleMappingsSettings` | alle Lese-Rechte der Rollendefinitionen | 210 |
| `tenant.subtenants` | `TenantSubTenantsSettings` (nur Baum) | `Onboarding.Admin.SubTenants.View/Write` | 220 |
| `tenant.consents` | `TenantConsentsSettings` | `Onboarding.Admin.Consents.View` | 300 |

Jeder Reiter löst Benutzer und Mandanten selbst auf und prüft seine Rechte selbst (`SecureView`). Er funktioniert also
in `/TenantSettings` genauso wie auf der bisherigen Seite. Abschalten geht wie in §130.2, z.B. `"tenant.consents"` oder
`"tenant.*"`.

### 131.2 `/Onboarding/BillingProfile`

Die Seite bleibt bestehen und hüllt ihre Reiter in `SettingsModuleRedirect Key="tenant.address"`. Ist
`/TenantSettings` aktiv und der Adress-Reiter für den Benutzer sichtbar, leitet sie dorthin um. Sonst zeigt sie die
Reiter wie bisher, jetzt mit dem zusätzlichen Reiter „Sprache & Zeitzone“. Die Zeile „Mandant: …“ über den Reitern
entfällt.

### 131.3 Sprache & Zeitzone getrennt vom Rechnungsprofil

Bisher wurden Sprache und Zeitzone des Mandanten mit dem Rechnungsprofil gespeichert. Jetzt hat jede Seite ihren
eigenen Reiter und ihr eigenes Speichern:
- `BillingProfileAdminViewModel` verliert `Culture` und `TimeZone`. `Get/New/SaveBillingProfileAsync` lesen und
  schreiben die Werte nicht mehr. Ein gespeichertes Profil lässt die Sprache des Mandanten also in Ruhe.
- **Neu an `IOnboardingAdminHandler`:** `GetTenantLocaleAsync(admin)` und `SaveTenantLocaleAsync(admin,
  TenantLocaleViewModel)`, mit denselben Rechten wie das Rechnungsprofil (Lesen bzw. Schreiben). Leer heisst geerbt.
  Ein unlesbarer Wert wird leer gespeichert und protokolliert, wie bisher (`TenantLocaleInput`).
- Der Reiter zeigt unter einem leeren Feld, was ohne eigenen Wert gilt (übergeordneter Mandant, sonst Vorgabe des
  Hosts, über `ITenantLocaleResolver`). Scheitert das Auflösen, fehlt nur der Hinweis, und eine Warnung steht im Log.
- Das Onboarding (Anlegen eines Mandanten) ist davon nicht betroffen: Es nimmt Sprache und Zeitzone weiterhin mit dem
  Profil auf.

**Breaking:** Wer `IOnboardingAdminHandler` selbst implementiert, muss die beiden Methoden ergänzen. Wer
`BillingProfileAdminViewModel.Culture/TimeZone` benutzt hat, nimmt jetzt `GetTenantLocaleAsync`.

**Neue Texte** (`OnboardingMessages`, en/de/fr/it): `OnbAdm_Tab_Locale`, `OnbAdm_Locale_EffectiveCulture`,
`OnbAdm_Locale_EffectiveTimeZone`, `OnbAdm_Locale_LoadFailed`.

### 131.4 Tests

`OnboardingSettingsModulesTest`: Keys und Reihenfolge flach und im Baum, Komponenten und Rechte, alle Titel in der
Resource vorhanden. Die Reiter selbst und die beiden Handler-Methoden haben keinen eigenen Test. Sie brauchen einen
Onboarding-Kontext, und den hat das Testprojekt nicht.

## 132. Abo und Zahlungen als Reiter der Mandanten-Einstellungen — **kein Schema-Change, additiv**

`docs/ISSUE-TenantSettings-Module.md`, Schritt 3. Die Inhalte der Mandanten-Seiten von BillingViews sind eigene
Komponenten. Die bisherigen Seiten sind Hüllen darum (`SettingsModuleRedirect`, §130.4).

| Key | Komponente | Bisherige Seite (bleibt) | Angemeldet mit | Order |
|---|---|---|---|---|
| `billing.subscription` | `SubscriptionSettings` | `/Account/Manage/Subscription` | `AddMudBlazorBillingViews` | 400 |
| `payments.account` | `PaymentAccountSettings` | `/Account/Manage/Payments` | `AddMudBlazorPaymentViews` (`ActivatePaymentViews`) | 500 |
| `payments.ownaccess` | `OwnAccessSettings` | `/Account/Manage/Payments/OwnAccess` | Zahlungs- **oder** Terminal-Ansichten | 510 |
| `payments.terminals` | `TerminalsSettings` | `/Account/Manage/Payments/Terminals` | `AddMudBlazorTerminalViews` (`ActivateTerminalViews`) | 520 |

- **Rechte und Features** wie bisher auf den Seiten: Das Abo braucht `ManageSubscription`, `TenantAdmin` oder
  `Sysadmin`. Die Zahlungs-Reiter brauchen das Feature `TenantPayments` und eines von `TenantPayments.View/Manage`,
  `TenantAdmin` oder `Sysadmin`.
- **Rücksprünge:** Stripe-Checkout (`?checkout=…`) und Stripe-Connect (`/billing/connect/return` →
  `PaymentsManagePath` mit `?connect=…`) springen weiterhin auf die bisherigen Routen. Ist die Seite aktiv, leiten
  diese samt Abfrage-Parametern auf den Reiter weiter. Die Reiter lesen die Parameter wie vorher
  (`[SupplyParameterFromQuery]`). An `PaymentsManagePath` und den Rücksprung-URLs ändert sich nichts.
- **Überschrift:** Die Seitenüberschrift (h5) und `PageTitle` stehen in der Hülle, nicht im Reiter. In
  `/TenantSettings` trägt der Reiter seinen Titel.
- **Bleibt eigenständig:** `/Account/Manage/Payments/Sales` (ein Bericht; der Verweis darauf steht weiter im
  Zahlungs-Reiter), `/Administration/Payments` und die Abo-Verwaltung der Plattform (`/Billing/*`).
- **Doppelte Anmeldung:** Meldet ein zweiter Weg dieselbe Komponente unter demselben Key an, ist das jetzt ein
  Leerlauf (`RegisterSettingsModule`, Nachtrag zu §130.1). Eine **andere** Komponente unter einem bekannten Key bleibt
  ein Fehler im Log.
- Beispiel MiniStore (die Kasse fasst Terminals und Geräte zusammen): `"DisabledModules": [ "payments.terminals" ]`.
  Die Seite `/Account/Manage/Payments/Terminals` bleibt dann direkt erreichbar.

**Tests:** `BillingSettingsModulesTests` (BillingViews.Test): welche Ansicht welche Reiter mitbringt, ein gemeinsamer
Reiter für die eigenen Zugänge, Rechte und Feature, Titel in der Resource. Dazu `SettingsModuleRegistryTest`: gleiche
Komponente unter gleichem Key ist kein Fehler. `BillingViews` gibt seine Interna für das Testprojekt frei
(`InternalsVisibleTo`).

## 133. Freigaben, Client-Anwendungen, Geräte-Kopplung und Zugangsdaten externer Dienste als Reiter — **kein Schema-Change; neues Recht**

`docs/ISSUE-TenantSettings-Module.md`, Schritt 4. Gleiches Muster wie §132: Der Inhalt ist eine eigene Komponente,
die Seite eine Hülle mit `SettingsModuleRedirect`.

| Key | Komponente | Seite | Angemeldet mit | Rechte / Features | Order |
|---|---|---|---|---|---|
| `sharing.shares` | `SharedAssetsSettings` | `/Account/Shares` (bisher) | Handler der Freigaben (`AddTSVCoreServices`) | keine (wie die Seite) | 600 |
| `connectivity.clientapps` | `ClientAppsSettings` | `/Connectivity/ClientApps` (bisher) | Handler der Client-Anwendungen | `Apps.View`/`Apps.Write`; `ITVCustomerViews` oder `ITVAdminViews` | 700 |
| `connectivity.devicepairing` | `DevicePairingSettings` | `/Connectivity/DevicePairing` (bisher) | wie oben | `Apps.Pairing.Confirm`; wie oben | 710 |
| `connectivity.credentials` | `ExternalServiceCredentialsSettings` | `/Connectivity/Credentials` (**neu**) | Handler der externen Dienste | `Services.Connections.ManageCredentials` oder `.Write`; wie oben | 720 |

- Die Reiter werden angemeldet, wo auch der Handler der Seite angemeldet wird. Ein Host, der den Handler über
  `AssemblyPartTypeLoadBehaviorOptions` ausschliesst, bekommt also auch den Reiter nicht.
- Die Freigaben hatten nie eine SecureView. Der Reiter erscheint darum für jeden angemeldeten Benutzer, sobald
  `/TenantSettings` aktiv ist. Was die Liste zeigt, entscheidet wie bisher der Freigabe-Adapter (`ListSharedAssets`).
  Wer den Reiter dort nicht will: `"DisabledModules": [ "sharing.shares" ]`.
- Detail-Reiter, die Pakete über `AddClientAppDetailTab` einhängen, erscheinen im Reiter genauso wie auf der Seite.
- Beispiel MiniStore (die Kasse verwaltet Geräte selbst):
  `"DisabledModules": [ "connectivity.clientapps", "connectivity.devicepairing", "payments.terminals" ]`.

### 133.1 Externe Dienste: Portal-Pflege und eigene Zugangsdaten getrennt

`/Connectivity/Services` bleibt die Portal-Administration (Feature `ITVAdminViews`, unverändert): Definitionen,
Token-Parameter, Testanfragen, Plattform-Zugänge. Neu ist der Kunden-Reiter `connectivity.credentials` mit eigener Seite
`/Connectivity/Credentials`. Er zeigt die Dienste, die der Mandant sieht (eigene und globale), und je Dienst nur:

- bei Authorization-Code den Verbindungsstand samt Herkunft (eigenes Login oder von oben) und „Connect" bzw. „Add own
  login" (OAuth-Anmeldung, Rücksprung wie bisher über den Callback),
- die Zugangsdaten-Zeile des eigenen Mandanten: hinterlegen, Token widerrufen, löschen.

Keine Definitionsfelder, keine Token-Parameter, kein Knopf für Plattform-Zugänge.

**Neues Recht `Services.Connections.ManageCredentials`** (Konstanten in `ExternalServicePermissions`). Im Blazor-Handler
`ExternalServiceAdminHandler`:

| Methode | bisher | jetzt |
|---|---|---|
| `ListAsync`, `GetDetailsAsync`, `ListLoginsAsync` | View oder Write | View, Write **oder ManageCredentials** |
| `SaveCredentialsAsync`, `RevokeLoginAsync`, `DeleteCredentialsAsync` | Write | Write **oder ManageCredentials** |
| Definitionen, Token-Parameter, `PerformTestAsync` | unverändert (Write bzw. View/Write) | unverändert |

Die Mandantengrenze bleibt `AccessibleServices` bzw. die Zeilen-Prüfung im Handler: ManageCredentials schreibt nur die
Zeile des eigenen Mandanten, die Plattform-Zeile weiterhin nur ein Sysadmin. Das Recht muss den Rollen der
Mandanten-Admins zugewiesen werden. Wer bisher `Services.Connections.Write` hat, sieht den Reiter ohne Weiteres. Die
Telerik-Ansicht (MVC) kennt das neue Recht nicht.

**Verbindungsstand und Herkunft:** `GetDetailsAsync` meldete einen Authorization-Code-Dienst als verbunden, sobald
irgendeine Zeile ein Login hatte (der Kontext läuft mit `ShowAllTenants`). Jetzt gilt für Nicht-Sysadmins, was der
Mandant zur Laufzeit bekäme: die eigene Zeile, sonst die nächste vererbte eines übergeordneten Mandanten, sonst die der
Plattform, falls der Dienst es erlaubt. Der Handler fragt dafür `ISecurityRepository.GetBufferedToken` (nur lesen). Ein
Fehler dort wird protokolliert und als „nicht verbunden" gezeigt. Ein Sysadmin sieht beim Verbindungsstand wie bisher, ob
irgendjemand verbunden ist.

Neu `ExternalServiceDetailsViewModel.ConnectionSource` (`None`, `Own`, `Inherited`):

- **Kunden-Reiter:** zeigt „Connected from above". Im Baum heisst das: Login eines übergeordneten Mandanten oder der
  Plattform; flach: der Plattform. Dazu „Add own login". Das eigene Login landet in der Zeile des Mandanten (der Callback
  schreibt immer dorthin) und geht danach vor.
- **Portal-Ansicht:** Der Knopf erscheint, solange kein eigenes Login besteht (bisher nur ohne jedes Login). Ein Login von
  oben wird vermerkt.

Den Aufbau der Anmelde-Adresse teilen sich `ServiceDetailsPanel` und der neue Reiter (`AuthorizeFlowLink`).

**Tests:** `ConnectivitySettingsModulesTest`: Keys, Reihenfolge, Komponenten, Rechte und Features, Titel in der
Resource. `ExternalServiceAdminHandlerAccessTest`: ManageCredentials sieht die Dienste und pflegt die eigene Zeile,
ändert keine Definition, keinen Parameter und keine Plattform-Zeile. Lesen allein erlaubt keine Zugangsdaten.
Verbindungsstand und Herkunft (eigen, von oben über das Repository, keins; Fehler der Auflösung = nicht verbunden). Die
echte Baum-Auflösung prüft der Test nicht (InMemory kennt die Baum-Sicht nicht), nur dass der Handler ihr folgt.

## 134. Mandanten-Einstellungen: Reiterleiste links mitlaufend, Inhalt in voller Breite — **kein Schema-Change, nur Darstellung**

Quelle: `docs/ISSUE-MiniStore-TenantSettings-Layout.md`. Betrifft nur `TenantSettingsView` mit Reitern links (ab `md`).
Reiter oben (bis `sm`) und die Icon-Leiste (`xs`) bleiben MudBlazor-Standard.

- **Ein Wurzelelement je Reiter:** Der Inhalt jedes Reiters liegt jetzt in `<div class="itv-tenant-settings-section">`
  (`flex: 1 1 auto; min-width: 0`). Das aktive Panel von `MudTabs` ist `display: contents` in einer Flex-Zeile. Eine
  Komponente mit mehreren Wurzelelementen stand deshalb mit Reitern links nebeneinander statt untereinander. Jetzt
  bekommt der Inhalt die volle Breite; breite Tabellen scrollen im Reiter.
- **Linksbündig:** Titel und Icons stehen linksbündig, die Icons in einer Spalte. Reiter ohne Icon rücken ihren Text in
  dieselbe Spalte. Lange Titel brechen um, die Leiste ist höchstens `18rem` breit.
- **Leiste läuft mit:** `position: sticky` unterhalb der App-Leiste. **Ersetzt durch §137** (Seite füllt das Fenster,
  Leiste und Inhalt scrollen getrennt).
- **Abstand:** Inhalt `px-6 py-4`, Reiter mit etwas mehr Innenabstand. Der Innenabstand des Inhalts hat bisher nie
  gewirkt: `PanelClass` ist kein Parameter von `MudTabs` (MudBlazor 9, Analyzer-Warnung MUD0002) und landete als
  HTML-Attribut am Wurzelelement. Richtig ist `TabPanelsClass`. Andere Ansichten verwenden noch `PanelClass` und sind
  hier nicht angefasst.

Umsetzung als isoliertes CSS (`TenantSettingsView.razor.css`). Es kommt über das Bundle der Anwendung
(`<Anwendung>.styles.css`) an, wie das schon vorhandene CSS des Code-Editors in AdminViews.

## 135. Zuschaltbare Reiter der Mandanten-Einstellungen; „Meine Mandanten" als Reiter — **kein Schema-Change, additiv**

**Zuschaltbare Reiter:** Neu `SettingsModuleDescriptor.OptIn`. Ein solcher Reiter ist aus, bis der Host seinen Key in
`TenantSettingsOptions.EnabledModules` nennt (WebPart `TenantSettings:EnabledModules`, im Code
`services.EnableSettingsModule(key)`; Key oder `prefix.*`). `DisabledModules` geht vor. Einträge, die auf keinen
zuschaltbaren Reiter passen, stehen beim Start als Warnung im Log. Für bestehende Reiter ändert sich nichts.

**`account.mytenants`:** Der Inhalt von `/Account/Onboarding/MyTenants` liegt jetzt in `MyTenantsSettings` (Liste,
Einladung annehmen, neuen Mandanten anlegen). Er ist als zuschaltbarer Reiter angemeldet, zusammen mit dem
`IOnboardingHandler` (flach und Baum; Order 230, ohne Rechte: die Liste zeigt nur die Mandanten des Benutzers). Im Grunde
ist das eine Benutzersicht. Wer weitere Filialen anlegt, sucht sie aber oft in den Einstellungen; darum zuschaltbar.

- Die Seite selbst bleibt und leitet **nicht** um. Sie ist die erste Landung nach Registrierung und Mailbestätigung
  (Abschluss des Onboardings, Standard-Mandant), liegt unter `/Account/` ausserhalb des Mandanten-Pfads und muss auch für
  Benutzer ohne Mandanten gehen. Die Liste lädt jetzt erst nach diesen Schritten.
- `/Account/Onboarding/CreateTenant` nimmt `returnUrl` an. Der Reiter übergibt seine eigene Adresse (mit
  Mandanten-Segment). Abbrechen und Anlegen führen dorthin zurück, nach dem Anlegen mit vollem Neuladen. Adressen
  ausserhalb der Anwendung werden verworfen (Warnung im Log); dann gilt wie bisher MyTenants.

**Tests:** `SettingsModuleRegistryTest` (aus bis zugeschaltet, Muster, Abschalten geht vor, Warnung bei einem Eintrag
ohne zuschaltbaren Reiter), `OnboardingSettingsModulesTest` (Key, Komponente, ohne Rechte, Reihenfolge, Titel).

## 136. Neuer Mandant im Baum: oberste Ebene oder unter einem eigenen Mandanten — **kein Schema-Change; Verhalten bei `DefaultParentTenant` geändert**

Beim Anlegen eines Mandanten (`/Account/Onboarding/CreateTenant`, Baum-Modus, ohne Einladung) wählt der Benutzer jetzt:

- **Mandant der obersten Ebene:** Es gelten weiter die Systemeinstellungen. Mit `DefaultParentTenant` landet der Mandant
  darunter (z. B. ADM), und die Maske sagt das. Ohne steht er an der Wurzel.
- **Unter einem Mandanten, den ich verwalte:** Auswahl in einem Baum im Aufklappmenü (`ParentTenantPicker`). Gezeigt
  werden, ausgehend vom aktuellen Mandanten, dieser selbst und die Mandanten darunter, in denen der Benutzer das Recht
  `TenantAdmin` hat. Das gilt direkt oder über Rollen, die er von übergeordneten Mandanten erbt
  (`IHierarchySecurityContext.ChildTenantsWith`). Jeder Eintrag hängt am nächsten Vorfahren, der selbst in der Liste
  steht; Zwischenstufen ohne das Recht werden übersprungen, nie gezeigt. Beim Wechsel auf diese Option ist der erste
  Mandant vorgewählt.
- **Ausgangsmandant:** `/Account/Onboarding/CreateTenant` liegt ausserhalb des Mandanten-Pfads; der aktuelle Mandant
  wäre dort im Pfad-Modus der erste berechtigte. Darum nimmt die Seite `tenant` als Abfrage-Parameter an, und der
  Reiter `account.mytenants` gibt seinen Mandanten mit. Ohne Parameter gilt `IPermissionScope.PermissionPrefix`. Der
  Parameter ist nur ein Ausgangspunkt, die Rechteprüfung bleibt. Ein anderer Ausgangsmandant zeigt nur Mandanten, die
  der Benutzer dort auch verwaltet.

Ist die oberste Ebene nicht erlaubt (`AllowRootTenantCreation = false` ohne `DefaultParentTenant`), gibt es nur den Baum.
Verwaltet der Benutzer von dort aus keinen Mandanten, ist die zweite Option gesperrt.

**Geändert:** Bisher blendete ein gesetzter `DefaultParentTenant` die Auswahl aus, und jeder neue Mandant landete dort.
Jetzt erscheint die Auswahl auch dann. Wer den Mandanten unter einen eigenen stellt, weicht damit vom Standard ab; die
Systemvorgabe gilt nur noch für „oberste Ebene".

**Sicherheit:** Der Handler prüft jetzt, dass der Benutzer im gewählten Elternmandanten `TenantAdmin` hat
(`ChildTenantsWith` mit dem Elternmandanten als Ausgangspunkt). Sonst lehnt er die Anlage ab (Warnung im Log). Vorher
übernahm er jede `ParentTenantId` aus dem Formular, und die Auswahl bot jeden Mandanten an, an dem der Benutzer
beteiligt war. Kann `ChildTenantsWith` nicht gelesen werden, wird der Fehler protokolliert, und es gibt weder Angebot
noch Annahme. Mit Einladung gilt wie bisher deren Elternmandant.

**Verträge (additiv):** `TenantPickerItem` hat ein optionales drittes Feld `ParentTenantId` (Stellung im Baum der
Liste), `OnboardingParentPolicy` ein optionales drittes Feld `TopLevelParent` (der konfigurierte Standard).
`IOnboardingHandler.ListEligibleParentsAsync(user, viewpointTenant, ct)` ist neu, mit einer Vorgabe-Umsetzung, die die
bisherige Überladung ruft. Eigene `IOnboardingHandler` müssen nichts ändern; ohne `ParentTenantId` erscheint die Liste
flach. `HierarchyOnboardingHandler` nimmt optional `IPermissionScope` an.

**Texte:** `Onb_ParentPlacement`, `Onb_Parent_TopLevel`, `Onb_Parent_UnderOwn`, `Onb_Parent_TopLevelHint`,
`Onb_Parent_TopLevelDefault`, `Onb_Parent_NoneAvailable` (en/de/fr/it). `Onb_ParentHint` wird nicht mehr verwendet.

**Tests:** `ParentTenantPickerTest`: Baum aus der Liste (Elternteil ausserhalb = oben, ein Zyklus bricht nichts), oberste
Ebene als Vorgabe mit Hinweis auf den Standard, Pflicht ohne oberste Ebene mit Vorwahl, ohne eigene Mandanten gesperrt.
Den Aufbau der Liste und die Prüfung des Elternmandanten im Handler deckt kein Test ab: Für `HierarchyOnboardingHandler`
gibt es keine Testumgebung mit Identity, und `ChildTenantsWith` läuft über Prozeduren, die InMemory nicht kennt.

## 137. Mandanten-Einstellungen füllen das Fenster; Leiste und Inhalt scrollen getrennt — **kein Schema-Change, nur Darstellung; ersetzt die mitlaufende Leiste aus §134**

Mit Reitern links (ab `md`) scrollte bisher die ganze Seite. Beim Wechsel zwischen einem kurzen und einem langen Reiter
änderte sich die Seitenhöhe, und die Seite sprang. Jetzt reicht der Reiter-Container von seiner Oberkante bis an den
unteren Fensterrand (`100dvh`). Die Leiste und der Inhalt haben je eine eigene Scrollleiste. Die Seite selbst steht still.

- **Oberkante:** Das Modul `tenant-settings.js` (AdminViews, `_content/…/tenant-settings.js`) misst, wo der Container
  beginnt (App-Leiste, Seitentitel, Abstände des Hosts). Es folgt Änderungen der Fenstergrösse und des Seitenkörpers
  und setzt `--itv-tenant-settings-measured`. `TenantSettingsView` lädt es nach dem ersten Zeichnen und gibt es beim
  Verlassen frei. Schlägt das fehl, wird es protokolliert, und es gilt eine Schätzung (App-Leiste + 5rem).
- **Übersteuern:** `--itv-tenant-settings-offset` setzt die Oberkante fest und geht der Messung vor.
  `--itv-tenant-settings-bottom` ist der Abstand zum unteren Rand (Vorgabe 16px). Mindesthöhe 20rem.
- **Leiste:** Die Leiste scrollt selbst. Ihr Inhalt behält die volle Höhe, deshalb zeigt `MudTabs` keine eigenen
  Blätter-Knöpfe.
- Reiter oben (bis `sm`) und die Icon-Leiste (`xs`) sind unverändert, die Seite scrollt dort wie bisher.

**Im Host prüfen:** Auswahllisten und Datumsfelder in einem gescrollten Reiter öffnen an der richtigen Stelle
(MudBlazor-Popover in einer inneren Scrollfläche).

**Tests:** `TenantSettingsViewTest`: Container und eigenes Element je Reiter. Die Messung selbst läuft nur im Browser.

## 138. Reihenfolge der Reiter per Konfiguration — **kein Schema-Change, additiv**

Neu `TenantSettingsOptions.ModuleOrder` (Key → Position), im WebPart von AdminViews:

```json
"TenantSettings": {
  "Activate": true,
  "ModuleOrder": { "store.receipt": 50, "account.mytenants": 150, "billing.subscription": 120 }
}
```

Im Code: `services.OrderSettingsModule("store.receipt", 50)`. Ein Eintrag ersetzt die `Order`, die das Modul bei der
Registrierung mitgegeben hat. Weicht die Konfiguration davon ab, gewinnt sie. Nicht genannte Reiter behalten ihre
registrierte `Order`; bei gleichem Wert entscheidet der Key. Die Registrierung selbst bleibt unverändert
(`SettingsModuleDescriptor.Order`). Keys gelten ohne Rücksicht auf Gross-/Kleinschreibung. Ein Key ohne registrierten
Reiter steht beim Start als Warnung im Log. Mehrere Quellen (Konfiguration, Code) ergänzen sich; bei gleichem Key gilt
die zuletzt angewandte.

**Tests:** `SettingsModuleRegistryTest`: Konfiguration gewinnt, andere behalten ihre Position; Binden aus dem Abschnitt
mit Keys, die Punkte enthalten; Warnung bei unbekanntem Key.

## 139. Mandanten-Einstellungen: Layout-Regeln nur für die eigene Reiterleiste — **kein Schema-Change, Fehlerbehebung zu §134/§137**

Quelle: `docs/ISSUE-MiniStore-TenantSettings-NestedTabs.md`. Die Regeln aus `TenantSettingsView.razor.css` waren
Nachfahren-Selektoren über `::deep` und trafen deshalb auch jedes `MudTabs` **im Inhalt** eines Reiters. Mit Reitern
links waren eigene Reiter einer Anwendung nur noch 18rem breit, linksbündig, mit eigener Höhe und Scrollfläche. Ebenso
betroffen waren Reiter aus dem Toolkit, etwa die Zusatzangaben.

Jetzt gilt:
- Der äussere `MudTabs` trägt die Klasse `itv-tenant-settings-tabs`; Höhe 100 % nur dort.
- Leiste, Reiter, Panels: `:not(.itv-tenant-settings-section *)`. Alles im Element eines Reiters ist ausgenommen.
  Das hängt nicht von der DOM-Struktur von MudTabs ab, denn jeder Reiter-Inhalt liegt in `.itv-tenant-settings-section`
  (§134).

Ein Host, der dafür eine Umgehung eingebaut hat (MiniStore `ms-nested-tabs`), kann sie entfernen.

**Tests:** `TenantSettingsViewTest` prüft die Klasse am äusseren `MudTabs`. Ob die Selektoren greifen, zeigt nur der
Browser.

## 140. Abo: parallele Stripe-Abos nach ausbleibendem Webhook; Kündigung eines Duplikats sperrt nicht mehr — **kein Schema-Change; Vertrag `IBillingHandler` erweitert**

Quelle: `docs/ISSUE-MiniStore-Subscription-DuplicateCheckout.md`. Kam `/billing/webhook` nicht an, blieb die Abo-Seite
auf „ausstehend“ und bot die Kasse erneut an. Jeder Versuch legte bei Stripe ein weiteres Abo an. Wurde danach ein
Duplikat gekündigt, entzog `CancelAsync` dem Mandanten alle Features (Rückfall auf `metadata.tenantId`), obwohl sein
echtes Abo weiterlief.

Jetzt gilt:
- **Gemeinsamer Abgleich:** `StripeSubscriptionMirror<TContext>` (neu, Billing.Stripe) führt den Spiegel. Webhook,
  Kassen-Sperre und Rückkehrseite nutzen dieselben Regeln aus `SubscriptionMirrorRules` (EntityFramework.Billing,
  ohne I/O). Der bisherige Code aus `StripeWebhookHandler` (Upsert/Cancel) ist dorthin umgezogen.
- **Kasse:** Bevor eine neue `subscription`-Kasse entsteht, fragt die Factory bei Stripe nach den Abos des Kunden
  (`ProviderCustomerId`). Ist eines live (`trialing`/`active`/`past_due`/`incomplete`/`unpaid`), wird es in den Spiegel
  übernommen, und die Factory gibt die `successUrl` zurück statt einer Kassen-URL (Vertrag
  `ISubscriptionCheckoutFactory` dokumentiert das).
- **Rückkehrseite:** `SubscriptionSettings` ruft bei `?checkout=success` und beim Knopf „Aktualisieren“
  `IBillingHandler.RefreshOverviewFromProviderAsync` (neu). Der Handler gleicht über `ISubscriptionReconciler` (neu,
  optional; Stripe registriert ihn) ab. Fehler beim Anbieter werden protokolliert, die Seite zeigt dann den Spiegel.
  Der Webhook ist damit Beschleunigung, nicht Voraussetzung.
- **Ereignis eines fremden Abos:** Ein `updated`/`created` eines Abos, das nicht im Spiegel steht, übernimmt die Zeile
  nur, wenn das gespiegelte Abo beendet ist (lokal, oder nach Rückfrage bei Stripe). Sonst Warnung „parallel live
  subscription … Cancel the duplicate at Stripe.“, Spiegel und Features bleiben.
- **Kündigung:** Entzieht die Features nur, wenn das gekündigte Abo das gespiegelte ist oder der Mandant kein Abo im
  Spiegel hat. Läuft beim Kündigen des gespiegelten Abos noch ein paralleles, übernimmt dieses den Spiegel, und die
  Features bleiben.
- Mehrere live Abos eines Kunden stehen als Warnung im Log (alle werden verrechnet).

**Breaking:** Eigene Implementierungen von `IBillingHandler` brauchen `RefreshOverviewFromProviderAsync`.
`StripeCheckoutSessionFactory` und `StripeWebhookHandler` haben neue Konstruktoren (DI löst sie auf);
`StripeCheckoutSessionFactory` braucht damit einen registrierten `IFeatureProvisioner`, wie der Webhook schon bisher.

**Offen:** `MarkPastDueAsync` (fehlgeschlagene Rechnung) markiert alle Zeilen des Kunden, auch wenn die Rechnung
zu einem Duplikat gehört. Features bleiben dabei (PastDue ist live).

**Tests:** `SubscriptionMirrorRulesTests`. Die Stripe-Aufrufe selbst sind ohne Sandbox nicht abgedeckt.

## 141. Onboarding ohne Konto: Weiterleitung zum Abschluss, Rückweg auf der Bestätigungsseite — **kein Schema-Change; Host: `app.UsePendingSignInSteps()`; Vertrag `IOnboardingHandler` erweitert**

Quelle: `docs/ISSUE-MiniStore-Onboarding-PendingNotCompletedAfterLogin.md`. Den Mandanten eines Direkt-Onboardings
legt nur „Meine Mandanten“ an. Dorthin führte nur das Auto-Login im selben Browser. Wer den Link anderswo öffnete und
sich später anmeldete, landete ohne Mandant auf `/`, und das Log zeigte nur „No eligible scopes“.

Jetzt gilt:
- **Kern:** `IPendingSignInStep` (WebCoreToolkit.Security) und die Middleware hinter `app.UsePendingSignInSteps()`.
  Bei Seitenaufrufen angemeldeter Benutzer (GET, `Accept: text/html`, ohne Dateiendung) fragt sie die registrierten
  Schritte und leitet auf das erste genannte Ziel um (`PathBase` bleibt). Ausgenommen sind die Präfixe aus
  `PendingSignInStepOptions.ExcludedPathPrefixes` (Vorgabe `/Account`, `/Identity`, `/_blazor`, `/_framework`,
  `/_content`, `/api`). Nicht-lokale Ziele und fehlschlagende Schritte werden protokolliert und übergangen.
- **Onboarding:** `PendingOnboardingSignInStep` (beide Strategien registrieren ihn) nennt
  `/Account/Onboarding/MyTenants`, solange `IOnboardingHandler.HasPendingOnboardingAsync` (neu) eine offene
  `PendingOnboarding` meldet. Log: „Pending onboarding for … not completed yet …“. „Nichts offen“ wird je Benutzer
  30 min gepuffert (`IMemoryCache`, falls registriert). Umgeleitet wird höchstens alle 5 min. Scheitert der Abschluss
  dauerhaft, bleibt der Benutzer so nicht auf der Seite gefangen, und das Log meldet weiter das offene Onboarding.
- **Bestätigungsseite** (`ConfirmEmail.razor`, MudBlazor-IdentityPages): nimmt den `returnUrl` auf, den der Mailer
  schon anhängt, und zeigt nach Erfolg einen Knopf „Continue“ (über `LocalReturnUrl.Sanitize`). Ohne Anmeldung führt
  das Ziel (`[Authorize]`) über das Login dorthin.

**Im Host:**
```csharp
app.UseAuthentication();
app.UseAuthorization();
app.UsePendingSignInSteps();   // nach der Authentifizierung, vor den Endpunkten
```
Die MiniStore-Umgehung (`PendingOnboardingCheck` in `Home.razor`) kann danach weg.

**Breaking:** Eigene Implementierungen von `IOnboardingHandler` brauchen `HasPendingOnboardingAsync`.

**Nicht umgesetzt:** Die Razor-Pages-Variante (`ConfirmEmail.cshtml`, TelerikUi) zeigt weiter nur die Meldung.

**Tests:** `PendingSignInStepMiddlewareTests` (Umleitung, `PathBase`, Ausnahmen, Fehler, nicht-lokale Ziele),
`PendingOnboardingSignInStepTest` (Ziel, Puffer je Benutzer, Umleitungs-Pause).

## 142. Datei-Schnittstelle: anonymer Zugriff nur noch über `/AnonymousFile/`, Zweck erreicht den Handler, nur verschlüsselte Tokens — **kein Schema-Change; BREAKING für `withAuthorization:false` und selbst gebaute Klartext-Tokens**

Quelle: Nebenbefund zu `docs/ISSUE-MiniStore-Markdown-PickerAndViewer.md`. Mit `UseFileServices(withAuthorization:
false)` lief `/File/` ohne jede Prüfung: anonyme Aufrufer bremste nur das Laden des Plugins, angemeldete gar nichts
mehr (`PermissionsForReason` wurde übersprungen). Unabhängig davon bekam der Handler nur den Identifier, nicht den
Zweck, und `/File/` nahm auch **unverschlüsselte** Tokens an. Wer das Recht für einen Zweck hatte, konnte sich ein
Token mit diesem Zweck und dem Identifier einer beliebigen anderen Datei des Handlers bauen.

Jetzt gilt:
- **Routen:** `UseFileServices(withAuthorization: true)` legt `/File/…` an wie bisher (Anmeldung, Zweck-Rechte).
  `withAuthorization: false` legt **statt** dessen `/AnonymousFile/…` an (Upload, Download, Query-Variante, jeweils mit
  Mandanten-Präfix; `.AllowAnonymous()`). Wer beides anbieten will, ruft die Methode zweimal auf. Im Net-WebPart
  entspricht das `WithSecurity` (→ `/File/`) und `WithoutSecurity` (→ `/AnonymousFile/`); sind beide gesetzt, gibt es
  beide Wege (bisher wurde `/File/` dann zweimal angelegt). Freigaben (SharedAsset) laufen weiter über
  `/File/` unter dem Asset-Segment, sie brauchen keinen anonymen Weg.
- **Schranken für anonyme Anfragen** (`DefaultFileServiceHandler`, vor dem Handler; jede Ablehnung = 404 mit Warnung
  im Log):
  1. das Plugin lädt ohne Anmeldung (Kennzeichnung `WebPlugin.AllowAnonymous`, Mandanten-Plugins nie, unverändert);
  2. die Handler-Klasse trägt `[AllowAnonymous]` (`Microsoft.AspNetCore.Authorization`);
  3. der Zweck steht in `LegalAnonymousReasons` (neu auf `IFileReasonPermissionProvider`, Vorgabe leer, ordinaler
     Vergleich);
  4. der Handler übernimmt die neue Überladung selbst (siehe unten). Die Standard-Umsetzung lehnt anonym mit
     `NotSupportedException` ab, die Schnittstelle antwortet darauf mit 404.
  Prüfung: `AnonymousFileAccess.IsPermitted(handler, reason, out denial)`.
- **Der Handler kennt Zweck und Weg:** Neue Überladungen mit Standard-Umsetzung auf `IFileHandler` und
  `IAsyncFileHandler`:
  ```csharp
  ReadFile(string fileIdentifier, ClaimsPrincipal principal, FileAccessContext access)
  AddFile(string name, byte[] content, string uploadHint, ClaimsPrincipal principal,
          FileAccessContext access, Func<string, byte[], bool> verifyNestedFile)
  ```
  `FileAccessContext` trägt `Reason`, `IsAnonymous` und `AssetKey`. Die Schnittstelle ruft nur noch diese beiden. Ihre
  Standard-Umsetzung leitet angemeldete Anfragen an die bisherigen Überladungen weiter (mit/ohne Hint, mit/ohne Asset),
  **bestehende Handler laufen unverändert**. Wer prüfen will, ob der Identifier zum Zweck passt, oder anonym bedienen
  will, übernimmt die Überladung (bei einer Basisklasse: Schnittstelle in der abgeleiteten Klasse erneut nennen).
- **Nur verschlüsselte Tokens:** Der Download (`/File/` und `/AnonymousFile/`) lehnt Tokens ohne Präfix `c.` ab
  (Warnung „A clear-text file token … was rejected“, 404). Alle Token-Erzeuger im Toolkit verschlüsseln
  (`CompressToken()` ohne `encrypt:false`). Prüfung: `TokenHelper.IsEncryptedToken`.
- Ein Upload an einen nicht ladbaren Handler endet mit 404 und Warnung statt mit einer `NullReferenceException`.

**Ein anonymer Handler, Skizze:**
```csharp
[AllowAnonymous]
public class OfferingImageHandler : IAsyncFileHandler
{
    public string[] LegalAnonymousReasons => new[] { "OfferingImage" };

    public async Task<FileReadResult> ReadFile(string fileIdentifier, ClaimsPrincipal principal, FileAccessContext access)
    {
        // Zweck und Identifier gegeneinander pruefen; anonym nur, was oeffentlich sein darf.
        ...
    }
    // ... uebrige Mitglieder; AddFile mit FileAccessContext NICHT uebernehmen = kein anonymer Upload
}
```
Dazu in der Plugin-Konfiguration die Kennzeichnung `AllowAnonymous` (nur globale Plugins) und im Host
`UseFileServices(..., withAuthorization: false)` bzw. `NetPartOptions.WithoutSecurity = true`.

**Breaking:**
- Hosts mit `withAuthorization:false` verlieren `/File/` ohne Anmeldung; Links müssen auf `/AnonymousFile/` zeigen, und
  die Handler brauchen Attribut, Zwecke und die Überladung. (Nach heutigem Stand gibt es keine anonymen Up- oder
  Downloads.)
- Selbst erzeugte Klartext-Tokens für `/File/` werden abgelehnt.

**Tests:** `AnonymousFileAccessTests` (Schranke, Weiterleitung der Standard-Umsetzung, anonymer Download/Upload durch
den `DefaultFileServiceHandler`, fehlender Handler, Token-Präfix).

## 143. Markdown außerhalb der Hilfe: Ablage je Feld über einen FileHandler, gemeinsame Anzeige `MarkdownView` — **kein Schema-Change; additiv, Markdig zieht in die Basis**

Quelle: `docs/ISSUE-MiniStore-Markdown-PickerAndViewer.md`. Der `MarkdownEditor` kannte nur die eine registrierte
Bild-Ablage (mit den HelpViews die Hilfe-Bibliothek), und gerendert wurde Markdown nur im Hilfesystem.

Jetzt gilt:
- **Ablage je Feld:** `MarkdownEditor` hat den Parameter `ResourcePicker`. Gesetzt hat er Vorrang vor dem registrierten
  `IMarkdownResourcePicker`, ungesetzt bleibt alles wie bisher. Wechselt die Instanz (anderer Datensatz im selben
  Dialog), baut sich der Editor mit dem aktuellen Text neu auf.
- **Vertrag `IMarkdownResourcePicker`** (alle neuen Mitglieder mit Standard-Umsetzung, bestehende Ablagen laufen
  unverändert):
  - `ReferenceFor(name)`: der Verweis für ein hochgeladenes Bild. Standard `resource:{name}`; bisher war das im
    Skript fest verdrahtet.
  - `ResolvedSchemes`: Präfixe, die nur der Server auflösen kann. Der Editor fragt dafür `ResolveResourceUrl`.
  - `ResolveUrlAsync(reference)`: Verweis → Adresse für die Anzeige. Standard über `UrlPrefixes`
    (`MarkdownResourceUrls.ResolveByPrefix`, dieselbe Regel wie im Skript).
- **`FileHandlerMarkdownResourcePicker`** (Basis): Bilder über einen FileHandler der Datei-Schnittstelle.
  ```razor
  <MarkdownEditor @bind-Value="customer.Notes"
                  ResourcePicker="@(new FileHandlerMarkdownResourcePicker(Services, "CustomerImages", "CustomerImage", $"customer:{customer.Id}"))" />
  ```
  - Im Text steht `file:{Modul}/{Zweck}/{Identifier}`, **ohne Token**. Ein Token ist mit dem Server-Schlüssel
    verschlüsselt und überstünde weder Schlüsselwechsel noch Export oder Umzug. Beim Anzeigen entsteht ein frisches
    Token für `/File/{token}` bzw. `/File?FileToken={token}`, unter einer Freigabe mit deren `AssetKey`
    (`SharedAssetCallContext`). Die Form folgt `UseFileTokenFromQuery` des Hosts (§144).
  - Hochladen (eingefügt, hineingezogen oder über den Knopf mit Dateiauswahl `MarkdownFilePickDialog`) läuft im
    Circuit über `IFileServiceHandler.ProcessFileUpload`, also mit `UploadOptions` und Rechteprüfung. Der Bezug geht
    als Upload-Hint mit.
  - Ob der Knopf erscheint, entscheidet `IFileServiceHandler.CanAccessAsync` (neu): Handler ladbar und ein Recht des
    Zwecks vorhanden.
  - Voraussetzung im Host: das Net-WebPart mit `UseFileServices` (für die Anzeige über `/File/`).
- **Was der FileHandler dafür liefern muss:**
  - beim Hochladen den Identifier: `return FileOperationResult.Stored(id);` (neu; die Schnittstelle sammelt ihn in
    `FileOperationResult.StoredFileIdentifiers`, auch `FileUpload.FileUploadResult` gibt ihn weiter). Ohne Identifier
    meldet die Ablage einen Fehler ins Log;
  - beim Lesen die Prüfung, ob der Identifier zum Zweck passt (`ReadFile(…, FileAccessContext access)`, §142);
  - SVG nicht inline ausliefern oder über `UploadOptions` ausschließen (ein direkt geöffnetes SVG führt Skript aus).
- **Anzeige `MarkdownView`** (Basis) über `IMarkdownRenderer` / `MarkdownRenderer` (Basis, Markdig):
  ```razor
  <MarkdownView Value="@offering.Description" ResourcePicker="@picker" AllowExternalImages="false" />
  ```
  Parameter: `Value`, `ResourcePicker` (sonst der registrierte, abschaltbar mit `UseRegisteredResourcePicker`),
  `AllowImages`, `AllowExternalImages`, `AllowLinks`, `ExternalLinksInNewTab`, `Features`, `Class`, `Style`.
  Bilder werden über `itv-mudblazor.css` auf die Breite begrenzt.
- **Sicherheitsregeln des Renderers (nicht abschaltbar):**
  - rohes HTML ist aus;
  - Verweise nur relativ oder `http`/`https`/`mailto`/`tel`, Bilder nur relativ oder `http`/`https`. Alles andere,
    auch `javascript:` in Autolinks und Link-Definitionen, erscheint als Text. Steuerzeichen zählen dabei nicht
    (`java&#9;script:`);
  - `GenericAttributes` gibt es nicht (`{onclick=…}`);
  - `MediaEmbeds` (`iframe` für YouTube/Vimeo) nur auf Wunsch über `Features`;
  - auch was ein Auflöser zurückgibt, durchläuft dieselbe Prüfung.
- **Hilfe:** `HelpContentRenderer` baut darauf auf und ergänzt nur `resource:`, `/resource/` und `module:`. Neu im
  Verhalten:
  - `javascript:`- und andere unsichere Verweise in Hilfetexten werden zu Text;
  - `{…}`-Attribute wirken nicht mehr;
  - die Medien-Einbettungen der Hilfe funktionieren wieder (das Ersetzen des Link-Renderers hatte sie bisher still
    verloren).
- **Paket:** `Markdig` hängt jetzt an `ITVComponents.WebCoreToolkit.Blazor.MudBlazor`, die AdminViews beziehen es von
  dort.

**Breaking:**
- `IHelpContentRenderer`/`HelpContentRenderer` gibt unsichere Adressen und `{…}`-Attribute nicht mehr aus.
- `MarkdownEditor.UploadResource` (JSInvokable) liefert `{ url, text }` statt des Namens; wer das Skript selbst
  anspricht, muss das nachziehen.
- `ITVComponents.WebCoreToolkit.Net.ViewModel.DownloadToken` erbt jetzt von `FileDownloadToken` (ServiceShared) und
  hat keine eigenen Mitglieder mehr. Quelltext, der es benutzt, bleibt gültig.

**Tests:** `MarkdownRendererTest` (rohes HTML, gefährliche Adressen, Attribute, Bilder, Einbettungen, Auflöser,
Verweisformat, Hilfe-Schemata), `MarkdownEditorStateTest` (Vorrang des Parameters, Neuaufbau bei Wechsel, Auflösung
über den Server).

## 144. Datei-Links folgen `UseFileTokenFromQuery` auch außerhalb des Net-Projekts — **kein Schema-Change; Fehlerbehebung zu §143**

**Befund (Test MiniStore, Bild in einer Notiz):** Der `FileHandlerMarkdownResourcePicker` baute `/File/{token}`,
obwohl der Host mit `UseFileTokenFromQuery` nur `/File?FileToken={token}` anlegt — das Bild lud nicht. Die Einstellung
stand bisher nur in `NetFileLinkOptions` (Net-Projekt), das die Blazor-Basis nicht kennt; der Picker hatte deshalb einen
eigenen Schalter `TokenAsQuery`, der standardmässig aus war.

**Änderung:**
- Neu `ITVComponents.WebCoreToolkit.ServiceShared.Options.FileLinkOptions` (`FileTokenAsQuery`). Das Net-WebPart setzt
  sie mit `UseFileServices` aus `NetPartOptions.UseFileTokenFromQuery`, zusätzlich zu `NetFileLinkOptions` (bleibt
  unverändert).
- `FileHandlerMarkdownResourcePicker.TokenAsQuery` ist jetzt `bool?`: ohne Angabe gilt `FileLinkOptions`, ohne
  Net-WebPart der Pfad. Eine ausdrückliche Angabe hat Vorrang.
- Ein `file:`-Verweis, der sich nicht zerlegen lässt, wird mit einer Warnung protokolliert (bleibt Text).

**Host:** nichts zu tun, sofern die Datei-Schnittstelle über das Net-WebPart kommt. Wer sie selbst mit
`UseFileServices(..., fromQuery: true)` anlegt, setzt `FileLinkOptions.FileTokenAsQuery = true` selbst.

**Tests:** `MarkdownRendererTest.FileLinksUseTheRouteFormOfTheHost` (Query, Pfad, ohne Net-WebPart, Vorrang am Picker).

## 145. Markdown-Editor: Verweise (`file:`, `resource:`) werden nicht mehr als Bild-Adresse geladen — **kein Schema-Change; Fehlerbehebung zu §143, nur Skript**

**Befund (Test MiniStore):** Im Editor erschien das Bild richtig, trotzdem ging je Bild eine Anfrage an
`file://customerimages/CustomerImage/{id}`. Der WYSIWYG-Modus des TOAST-UI-Editors legt das `<img>` mit
`src = imageUrl` an, und der Browser lädt sofort. Die Ersetzung durch die echte Adresse kam erst danach (der
MutationObserver ist über `requestAnimationFrame` gebündelt). `file:Modul/…` liest der Browser als `file://modul/…`,
also als Host. Bei `resource:` lief es genauso, die Anfrage scheiterte dort nur unauffälliger.

**Änderung (`wwwroot/markdown-editor.js`):** Ist eine Bild-Ablage gesetzt, registriert der Editor ein Plugin.
- WYSIWYG: eine eigene NodeView für `image`. Ein Verweis kommt nur als `data-itv-src` ins DOM. `src` bekommt das Bild
  erst, wenn die Adresse bekannt ist, sofort (Präfix-Tabelle, Cache) oder nach der Antwort des Servers (`fixImages`).
- Markdown-Vorschau: ein eigener HTML-Renderer für Bilder, nach derselben Regel.
- Der gespeicherte Text bleibt unverändert. Serialisiert wird aus den Knoten-Attributen, nicht aus dem DOM.
- Ein Verweis, den der Server nicht auflöst, zeigt den Alternativtext und erzeugt keine Anfrage.

**Host:** nichts zu tun (Skript der Basis, mit dem Paket ausgeliefert; ggf. Browser-Cache leeren).

## 146. Markdown: Bildgrösse in Stufen (25/50/75 %, Original) — **kein Schema-Change; additiv**

**Wunsch (Test MiniStore):** Bilder erschienen immer in Originalgrösse (höchstens feldbreit); grosse Fotos in einer
Notiz wirkten unpassend.

**Schreibweise im Text:** ein Anhang an der Bild-Adresse, `![Foto](file:CustomerImages/CustomerImage/abc.png#size=50)`.
- Erlaubt sind `25`, `50`, `75` (Prozent der Feldbreite). Ohne Anhang Originalgrösse, höchstens feldbreit.
- Unbekannte Werte (`#size=33`) bleiben unverändert Teil der Adresse und wirken nicht.
- Gilt für jede Bildquelle (`file:`, `resource:`, relativ, `https:`). Andere Markdown-Programme zeigen das Bild einfach
  in voller Grösse.
- Die Anzeige setzt nur eine CSS-Klasse (`itv-md-img-25|50|75`), nie ein `style` aus dem Text. Attribute wie
  `{width=…}` bleiben abgeschaltet (§143).

**Wo es wirkt:**
- `MarkdownRenderer`/`MarkdownView` und damit die Hilfe: neu `MarkdownImageSize` (`Split`, `WithSize`, `CssClass`).
  Ein Verweis wird ohne Anhang aufgelöst; der Auflöser sieht `file:M/R/a.png`, nicht `…#size=50`.
- Editor, WYSIWYG: Klick auf ein Bild öffnet an der Mausposition eine kleine Leiste mit `25 %`, `50 %`, `75 %`, `Original`. Die Wahl
  ändert die Adresse am Bild, also den gespeicherten Text. Im Nur-Lesen-Modus gibt es die Leiste nicht.
- Editor, Markdown-Modus: den Anhang von Hand schreiben; die Vorschau zeigt die Grösse.
- CSS in `itv-mudblazor.css`; im Editor sind Bilder jetzt ebenfalls auf die Feldbreite begrenzt.

**Hinweis:** Die eigene Bild-Darstellung im WYSIWYG (§145) gilt jetzt für jeden Editor, nicht nur für solche mit
Bild-Ablage. Bilder mit Verweis-Link verlieren dort die eingebaute Link-Bearbeitung per Klick aufs Bild.

**Tests:** `MarkdownRendererTest` (Klasse statt Anhang, unbekannte Werte, Auflösung ohne Anhang, Verweise behalten
ihr Fragment, `WithSize`).

## 147. Markdown-Editor: Vollbild-Knopf in der Werkzeugleiste — **kein Schema-Change; additiv, nur Skript/CSS**

- Neuer Knopf ganz rechts in der Leiste jedes `MarkdownEditor`: legt den Editor über das ganze Browserfenster.
  Der Knopf selbst oder `Esc` bringt ihn zurück (ist die Grössen-Leiste eines Bildes offen, schliesst `Esc` zuerst
  diese). Die Seite dahinter scrollt solange nicht.
- Es ist das Browserfenster, nicht die Vollbild-Funktion des Browsers: Dialoge der Seite (Bild-Auswahl) müssen
  sichtbar bleiben. Ebene 1350, also über AppBar und Navigation, unter den Mud-Dialogen.
- Der Text bleibt derselbe Editor (nur eine CSS-Klasse am Wirtselement); nichts wird neu aufgebaut.

**Grenze:** Liegt der Editor selbst in einem Mud-Dialog, bleibt das Vollbild innerhalb dessen Ebene; sollte der
Dialog ein `transform` tragen, füllt der Editor nur den Dialog statt des Fensters.

## 148. Markdown-Editor: Vollbild im Dialog vergrössert an Ort und Stelle — **kein Schema-Change; additiv (zwei Parameter), Fehlerbehebung zu §147**

**Befund (Test):** In einem Mud-Dialog füllte das Vollbild nur den Dialog. Bei einem Dialog, der sich an seinen Inhalt
anpasst, wurde der Editor sogar kleiner: `position: fixed` hängt unter einem Vorfahren mit `transform` an diesem fest,
und der Editor fiel dabei aus dem Fluss, sodass der Dialog schrumpfte.

**Änderung:**
- Vor dem Umschalten prüft das Skript, ob ein Vorfahre `fixed` einfängt (`transform`, `filter`, `perspective`,
  `contain`, `will-change`).
  - Nein: wie bisher über das ganze Browserfenster.
  - Ja: an Ort und Stelle. Der Editor bleibt im Fluss und bekommt eine Mindestgrösse. Die Breitenbegrenzung des
    umgebenden `.mud-dialog` (`MaxWidth`) wird solange aufgehoben, damit der Dialog mitwächst. Beim Verlassen wird
    alles zurückgesetzt.
- Neue Parameter am `MarkdownEditor`, beide CSS-Längen, absolut (`900px`) oder relativ zum Fenster (`80vw`/`75vh`):
  - `FullscreenMinWidth`, Vorgabe `80vw`;
  - `FullscreenMinHeight`, Vorgabe `75vh` (nie kleiner als die bisherige Höhe).

  Über das ganze Fenster gelegt spielen sie keine Rolle.

## 149. Markdown-Editor: Höhe im Vollbild — **kein Schema-Change; Fehlerbehebung zu §147/§148, nur Skript**

**Befund (Test):** Im Vollbild wurde der Editor niedriger statt höher, im Dialog wie ausserhalb.
- Der Editor setzt seine Höhe selbst am Wirtselement (`setHeight`) und überschrieb damit die Mindesthöhe aus §148.
- Mit `setHeight('100%')` leitete er seine innere Mindesthöhe aus `parseInt('100%') - 75` ab, also 25px. In einem
  Dialog ohne feste Höhe bedeutet 100 % aber „so hoch wie der Inhalt“.

**Änderung:** Die Höhe geht immer in Pixel an den Editor.
- Über dem Fenster: die Fensterhöhe.
- An Ort und Stelle: `FullscreenMinHeight`, vom Browser in Pixel umgerechnet (`vh`, `px` und `calc()` gehen), nie
  weniger als die bisherige Höhe. Eine ungültige Angabe wird mit einer Warnung in der Konsole übergangen.

Bei einer Änderung der Fenstergrösse wird die Höhe nachgezogen; beim Verlassen gilt wieder die ursprüngliche.

## 150. Billing: Add-ons setzen Features voraus — **Schema-Change (neue Tabelle); BREAKING für eigene `IBillingContext`; Verhaltensänderung beim Checkout**

**Zweck:** Ein Add-on, das ohne ein anderes Feature nichts nützt (Kalender ohne Kundenverwaltung), soll nicht allein
gekauft werden können.

### 150.1 Modell

- **`AddOnRequirement`** (`AddOnRequirementId`, `AddOnId`, `RequiredFeatureKey` `nvarchar(256)`): eine Zeile je
  vorausgesetztes Feature. Unique-Index `IX_UniqueAddOnRequirement` (`AddOnId`, `RequiredFeatureKey`), Cascade mit dem
  Add-on. Navigation `AddOn.Requirements`. Abgebildet in `ConfigureBilling()`.
- Vorausgesetzt wird ein **Feature**, kein Add-on. Erfüllt ist die Voraussetzung, wenn das Feature
  - aus dem gewählten **Plan** kommt oder
  - aus einem **anderen** Add-on derselben Buchung.

  Ein Add-on erfüllt seine eigene Voraussetzung nie. Feature-Schlüssel werden ohne Gross-/Kleinschreibung verglichen.
  Pakete bleiben möglich: ein Add-on mit mehreren Features.

**Pflicht für den Host:**
1. In jedem Kontext, der `IBillingContext` umsetzt, `DbSet<AddOnRequirement> AddOnRequirements` ergänzen (sonst
   kompiliert er nicht).
2. Migration erzeugen, z.B. `BillingAddOnRequirements`. Datenmigration ist nicht nötig: ohne Zeilen gilt
   „keine Voraussetzungen“, das Verhalten bleibt wie bisher.

### 150.2 Regel und Checkout

- `AddOnRequirementRules` (`ITVComponents.WebCoreToolkit.EntityFramework.Billing.Models`):
  - `FindUnmet(planFeatureKeys, addOns)` (rein, im Speicher);
  - `FindUnmetAsync(db, planId | planIds, addOnIds)` und `LoadFeatureSetsAsync(db, addOnIds)`;
  - `EnsureRequirementsMetAsync(db, planId, addOnIds)` wirft `AddOnRequirementException`
    (`: InvalidOperationException`, mit `Unmet`).
- Alle drei Checkout-Fabriken (Stripe, Wallee, Payrexx) rufen `EnsureRequirementsMetAsync` auf, bevor beim Anbieter
  etwas entsteht (Wallee: vor dem Anlegen des Abonnenten).
- **Grenze:** Der Checkout gilt nur für ein **neues** Abo. Änderungen laufen über das Portal des Anbieters und lassen
  sich nicht sperren. Sie werden nachträglich gemeldet (150.4).

### 150.3 Oberflächen

- `/Billing/AddOns`: Mehrfachauswahl **Requires** aus dem Feature-Katalog, Spalte in der Liste. Ein Feature, das das
  Add-on selbst gewährt, ist dort gesperrt und wird beim Speichern abgelehnt (auch im Handler). `AddOnViewModel`
  hat dafür `RequiredFeatureKeys`.
- `/Billing/Plans`: Ein verknüpftes Add-on, dessen Voraussetzung weder der Plan (so wie er gerade bearbeitet wird)
  noch ein anderes verknüpftes Add-on erfüllt, bekommt eine Warnung. Es wäre angeboten, aber nie kaufbar.
- Abo-Seite (`SubscriptionSettings`): `PlanAddOnViewModel` trägt jetzt `FeatureKeys` und `RequiredFeatureKeys`.
  - Hinweis „Benötigt: X“ für Voraussetzungen, die der Plan nicht schon deckt.
  - Hinweis „Bereits im Plan enthalten: X“, wenn das Add-on Features des Plans doppelt.
  - Beim Anwählen: Gibt es genau **ein** anderes buchbares Add-on, das die Voraussetzung erfüllt, wird es mit einer
    Snackbar mitgewählt, auch über mehrere Stufen. Bei mehreren Kandidaten wählt der Kunde. Bis dahin steht eine
    Warnung da und **Bestellen** ist gesperrt.
  - Beim Abwählen (und wenn ein Währungswechsel ein Add-on entfernt) werden die Add-ons mit abgewählt, die damit
    ihre Voraussetzung verlieren, kaskadierend und mit Snackbar. Add-ons, die schon vorher offen waren, bleiben.
  - Texte in `BillingMessages` (de/fr/it): `AddOnRequires`, `AddOnOverlapsPlan`, `AddOnAutoSelected`,
    `AddOnDeselectedDependent`, `AddOnRequirementUnmet`, `AddOnNeverBookable`.

### 150.4 Spiegel

- Stripe (der einzige Anbieter mit Abo-Spiegel): Nach dem Spiegeln eines laufenden Abos wird geprüft. Jede offene
  Voraussetzung wird als **Warnung** mit Abo, Mandant, Add-on und Feature geloggt. Die Features werden **nie**
  abgeschaltet, sie bleiben wie gebucht. Scheitert die Prüfung selbst, wird das als Fehler geloggt und die
  Feature-Zuteilung läuft trotzdem.
- `/Billing/Subscriptions`: `SubscriptionAdminViewModel.UnmetRequirements`, in der Spalte Items als Hinweis „Unmet: …“.
- Der Kunde sieht dazu keinen Hinweis.

### 150.5 Config-Export

- `BillingAddOnMarkup.Requires` (`string[]`). Ein fehlendes Feld (ältere Exporte) heisst „keine“ und wird auch so
  verglichen. Ein Import ohne das Feld entfernt also vorhandene Voraussetzungen.
- Changes auf `AddOnRequirements` (Schlüssel `RequiredFeatureKey` + `AddOn` über den Namen), wie `AddOnFeatures`.

**Tests:** `AddOnRequirementTests` (Regel-Fälle, Prüfung gegen den Katalog, Payrexx-Checkout lehnt ohne
Anbieter-Aufruf ab, Config-Rundlauf, älterer Export ohne `Requires`).

## 151. Authentication-WebPart: Verweise in den Einstellungen — **kein Schema-Change; additiv**

- Die Optionen `OpenId`, `Microsoft`, `Google`, `Facebook`, `Bearer`, `LogoConfig` und `ApiKey` lösen jetzt Verweise auf:
  `:-->Pfad:Zum:Wert` (optional mit `??Vorgabe`) und `$-->Ausdruck`. Geheimnisse wie `ClientSecret` können damit an
  einer Stelle stehen.
- Bei `Bearer` gilt das auch für `TokenValidationParameters` (z.B. `IssuerSigningKey`) und `Claims`.
- Nicht aufgelöst werden die Einträge von `Scope` (Liste aus Texten).
- Der Host muss nichts tun. Nur Werte, die mit `:-->` oder `$-->` beginnen, ändern ihre Bedeutung.

**Tests:** `AuthenticationWebPartRefResolveTests`.

## 152. Stripe Connect: Express mit Haftung beim Anbieter geht jetzt (`5.0.0-PRE302`) — **kein Schema-Change; Paket-Update, Prüfung gelockert**

Ab `5.0.0-PRE302` steht `Stripe.net` auf **53.2.1** und spricht damit `2026-11-18.endive`. In dieser Version hat Stripe Express-Konten mit
Haftung beim Anbieter aus der Vorschau in die stabile API übernommen
([Changelog](https://docs.stripe.com/changelog/endive/2026-11-18/express-accounts-v2-stripe-owned-pricing-negative-balance-liability)).
Die Sperre aus 64.7 entfällt.

**Was das Toolkit jetzt prüft:** nicht mehr das Dashboard, sondern nur noch die Verantwortlichkeiten. Wer die Preise
macht, haftet auch:

| `FeesCollector` | `LossesCollector` | |
|---|---|---|
| `stripe` | `stripe` | geht (auch mit `express`) — die Vorgabe |
| `application` | `stripe` | geht (auch mit `express`) |
| `application` | `application` | geht |
| `stripe` | `application` | **abgelehnt**, Code `Payments_Error_UnsupportedAccountConfiguration`, bevor der Aufruf rausgeht |

Die Werte werden getrimmt und klein geschrieben, genau so geprüft, wie sie zu Stripe gehen. Die Haftung beim Anbieter
gilt nur für **Direct Charges** — die einzige Art, die das Toolkit umsetzt. Mit Haftung beim Anbieter sind im
Express-Dashboard „Zahlungen ansehen, Rückerstattungen, Streitfälle, Aufladen" Pflicht und lassen sich nicht abschalten.

**Bestehende Konten bleiben, wie sie sind.** Dashboard-Typ und Verantwortlichkeiten werden bei der Anlage festgelegt
und lassen sich nicht ändern. Wer die Einstellungen von `full` auf `express` umstellt, bekommt Express nur für **neue**
Konten. Ein Mischbestand aus `full` und `express` ist damit normal. Das Toolkit liest den Typ deshalb überall vom Konto
(`TenantPaymentAccount.DashboardType`), nicht aus den Einstellungen: der Dashboard-Link funktioniert für die
Express-Konten und liefert für die `full`-Konten weiter `null`.

**Webhooks:** keine Umstellung. `53.1.0` und `53.2.1` liegen beide auf der Linie `endive`, und nach 64.9 zählt nur die
Linie, nicht das Datum. Die bestehenden Endpunkte (`?version=endive`) laufen weiter.

**Vor dem Umstellen in der Sandbox prüfen:** Stripes API-Referenz zu `POST /v2/core/accounts` nennt in ihrer
Fehlertabelle noch `account_controller_express_dash_without_application_losses_or_fees` („express verlangt
application/application"). Das ist vermutlich ein Überbleibsel älterer Versionen, aber nicht getestet. Einmal ein
Konto mit `express` + `stripe`/`stripe` (Land CH) und eines mit `express` + `application`/`stripe` anlegen und den
Dashboard-Link aufrufen. Kommt `account_controller_unsupported_configuration_private_preview` oder
`account_creation_losses_collector_unavailable`, fehlt der Plattform eine Freischaltung bei Stripe.

**Weitere Änderungen aus 53.2.x**, für Hosts mit eigenem Stripe-Code: `PaymentLinkPaymentIntentDataOptions.CaptureMethod`
ist jetzt leerbar, `BaseOptions.Expand` ist als nullable annotiert. Platform-Ereignisse ohne `Context` werden ohne
`Stripe-Account` nachgeladen. Das Toolkit selbst ist davon nicht betroffen.

**Tests:** `ConnectResponsibilitiesTests`.

## 153. Navigationszähler unter Blazor + mandantenbezogene Änderungsmeldungen — **kein Schema-Change; additiv, zwei Verhaltensänderungen**

Unter Blazor zeigte das Menü bisher keine Zahlen: Die `counter4…`-Abfragen liefen nur in der MVC-Variante
(Notifications.js). Jetzt füllt das Toolkit die Zahl auch unter Blazor und hält sie aktuell. Dafür gibt es eine neue,
**mandantenbezogene** Schiene für Änderungsmeldungen. Die bisherigen globalen Meldungen bleiben unverändert.

### 153.1 Die Zahl am Menüeintrag

- **Abfrage:** Eine Diagnose-Abfrage namens `counter4` + Modul-Url, wobei `/` zu `_` wird (`/Calendar/Bookings` →
  `counter4_Calendar_Bookings`, siehe `DbNavigationBuilder.CounterQueryNameFor`). Das ist dieselbe Namensregel wie
  unter MVC, eine bestehende Abfrage gilt also für beide Oberflächen.
- **Wert:** Die **erste Zeile** wird als Text zur Zahl. Gibt es keine Zeile, steht keine Zahl. Schlägt die Abfrage
  fehl, steht ebenfalls keine Zahl, und der Fehler landet als Error im Log.
- **Berechtigung:** Gezählt wird nur, wenn der Benutzer die Berechtigung der Abfrage hat.
- **Eltern:** `"..."`, solange ein nicht aktives Kind eine Zahl hat. Das `"..."` verschwindet wieder, wenn keines
  mehr eine hat (`NavigationMenu.CounterIsAggregate`). Die eigene Zahl eines Eintrags wird nie überschrieben.
- **Zeichnen:** Das Toolkit **setzt** `NavigationMenu.CounterVal` nur. Ob und wie die Zahl erscheint, entscheidet die
  Menü-Komponente des Hosts.
- **Datenquelle:** Läuft die Abfrage gegen einen eigenen Kontext, sollte dessen Diagnose-Fabrik pro Abfrage eine
  eigene Instanz liefern (`ScopedDataSource`). Das Nachzählen (153.3) kommt sonst von einem fremden Thread in den
  Kontext der Verbindung.

### 153.2 Mandanten-Schiene im Änderungssignal

Der `EntityWriteTrackerInterceptor` meldet jetzt pro Tabelle auch die **Mandanten** der geschriebenen Zeilen:

- **Eigene Spalte `TenantId`:** Beim Ändern und Löschen zählt der alte Wert, beim Anlegen und Ändern der neue.
  `null` bedeutet global.
- **Ohne eigene Spalte:** Der Mandant kommt über Navigationen, die mit **`[WritePartitionSource]`**
  (ITVComponents.EFRepo.DataAnnotations) markiert sind. Dabei gilt zuerst ein bereits geladenes Gegenstück. Sonst
  liest eine eigene, frische Kontext-Instanz nach; der schreibende Kontext wird nie abgefragt. An den Verknüpfungen
  des Sicherheitskontexts ist das bereits gesetzt (UserRole, RoleRole, GRoleLRole, SharedAsset-Filter, ClientApp-Zugriffe,
  WebPluginGenericParameter).
- **Nicht auflösbar:** Die Meldung gilt global. Lieber einmal zu viel benachrichtigen als eine veraltete Zahl.

`IEntityChangeSignal` (und `IEntityChangeSignal<TContext>`) hat dafür neu `TenantChanged` (Topic + Mandanten-Ids,
mit demselben Sammelfenster wie `Changed`) und `SupportsTenantChanges`.

**Vererbung nach unten:** Bestimmte Topics gelten auch für die Kinder eines Mandanten. Ändert sich die Navigation
im Elternmandanten, betrifft das auch seine Kinder. Welche Topics das sind, legt
`EntitySignalOptions.InheritsDownwards(...)` fest. Vorgabe am Sicherheitskontext: `Security`, `Navigation` und
`PluginConfiguration`. Der Empfänger prüft dafür seine eigenen Vorfahren. Den Mandantenbaum hält der Singleton
`ITenantHierarchy`; er lädt sich nach jeder `Security`-Änderung neu.

> **Verhaltensänderung 1:** Der Interceptor meldet nur noch Einträge im Zustand **Added/Modified/Deleted**. Bisher
> meldete er auch unveränderte, mitgeladene Einträge. Die Folge: weniger überflüssiges Neurendern.
>
> **Verhaltensänderung 2:** `EntityChangeRefresher`, `ContextEntityChangeRefresher` und `SecureView` hören jetzt
> standardmäßig auf die Mandanten-Schiene (`TenantScoped="true"`). Eine Rollenzuweisung in Mandant X rendert also
> nur noch die Circuits von X und seinen Kindern neu, nicht mehr alle. Mit `TenantScoped="false"` gilt das alte
> Verhalten. Ohne mandantenfähigen Tracker fallen sie von selbst auf die globale Schiene zurück.

### 153.3 „Die Daten hinter Modul X haben sich geändert"

Neu im Kern (`ITVComponents.WebCoreToolkit.Navigation.ModuleData`) ist der Verteiler `IModuleDataNotifier`.
`UseNavigator()` registriert ihn mit. Melden:

```csharp
services.NotifyModuleDataChanged("/Calendar/Bookings", tenantName,
    requiredPermissions: new[] { "Bookings.View" }, listName: "bookings", escalateUpwards: false);
```

- **`escalateUpwards`** (Vorgabe `false`): Mit `true` werden auch die **Vorfahren** des Mandanten benachrichtigt. Das
  braucht ein Elternmandant, der die Daten seiner Kinder mitzählt. Der Absender kennt seinen Mandanten, also ist der
  Weg nach oben günstig, und niemand muss nach unten horchen. Modul-Daten **vererben nicht nach unten**.
- **Ohne Aufruf an jeder Schreibstelle:**

  ```csharp
  services.AddNavigationCounterRefresh<MyContext>("Bookings", new[] { "/Calendar/Bookings" }, escalateUpwards: true);
  ```

  Das zählt bei jedem Schreiben ins Topic `Bookings` neu (Topic wie üblich über `EntitySignalOptions<MyContext>`
  zuordnen). Voraussetzung ist, dass `MyContext` den `EntityWriteTrackerInterceptor` hat. Damit nur der betroffene
  Mandant nachzählt, brauchen die Entitäten eine `TenantId` oder `[WritePartitionSource]`; sonst zählen alle Mandanten.
- **Kontexte, die nicht in der DI stehen** (Plugin-Fabrik): Ab `5.0.0-PRE303` geht das ohne Zutun. Der Interceptor
  übergibt dem Tracker beim ersten Speichern das EF-Modell, und das Signal ordnet Tabellen darüber den Topics zu.
  Bis `PRE302` fand das Signal das Modell nur über die DI und merkte sich eine leere Zuordnung bis zum Neustart.
  Jetzt sucht es weiter: sofort, sobald der Tracker ein Modell hat, sonst höchstens alle 30 s. Nur wo Schreibvorgänge
  ankommen können, bevor die Instanz selbst einmal gespeichert hat (wiedereingespielte über die Backplane, 153.4),
  braucht es eine Modellquelle:

  ```csharp
  services.UseEntitySignalModel<CustomersDbContext>(_ => CustomersDbContext.DesignTimeInstance().Model);
  ```

  Fehlt das Modell, meldet das Signal das einmal als **Warning** mit den Topic-Namen. Ebenso meldet es Topics, die
  auf keine Tabelle des Modells passen.

**Blazor-Empfänger** (`ITVComponents.WebCoreToolkit.Blazor.SharedComponents`):

```razor
<NavigationCounterRefresher>
    @* das Menü des Hosts *@
</NavigationCounterRefresher>

<ModuleDataWatcher Url="/Calendar/Bookings" ListName="bookings" OnChanged="ReloadAsync" />
```

- `NavigationCounterRefresher` führt nur die Zählabfrage des betroffenen Moduls neu aus
  (`INavigator.RefreshCounters`). Das Menü wird dabei nicht neu aufgebaut. Gezeichnet wird nur, wenn sich eine Zahl
  geändert hat.
- `ModuleDataWatcher` ist das Gegenstück zu `ListUpdate4<listName>`. Er reagiert nur, wenn der Benutzer die
  `requiredPermissions` der Meldung hat.
- Beide sammeln pro Circuit Meldungen über `DebounceMilliseconds` (Vorgabe 500) und reagieren dann einmal.
- `INavigator` hat dafür neu `RefreshCounters`, `HasCounter` und `CountersChanged`. Das sind Standard-Implementierungen,
  eigene Implementierungen brechen also nicht. Ein eigener `INavigationBuilder` kann `INavigationCounterSource`
  implementieren, damit nachgezählt werden kann.

**MVC-Brücke** (TelerikUi.AdminViews, aktiv mit `NetUi:RegisterHub`), in beide Richtungen:

- `NotifyDataChangeAsync(...)` meldet zusätzlich an die Blazor-Empfänger.
- Meldungen von der Blazor-Seite gehen als Topic `ModuleData` an den `GlobalNotificationHub`, einmal pro Mandant.
  Eine globale Meldung wird als Broadcast gesendet.
- Was über MVC hereinkam, wird nicht zurückgespiegelt (`ModuleDataChange.Origin`).

### 153.4 Mehrere Instanzen (Load Balancer)

Ohne weiteres Zutun wirken Änderungssignal und Modul-Meldungen nur **innerhalb eines Prozesses**. Läuft die
Anwendung auf mehreren Knoten, verbindet sie ein Transport, den der **Host** liefert: Redis Pub/Sub, Service Bus,
Postgres `NOTIFY` oder Ähnliches. Das Toolkit bringt bewusst keine Abhängigkeit darauf mit.

```csharp
services.AddSingleton<IChangeBackplane, MyRedisBackplane>();   // ITVComponents.WebCoreToolkit.Backplane
services.UseEntityWriteBackplane<MySecurityContext>();          // je Kontext, dessen Schreibvorgänge zählen
services.AddModuleDataBackplane();                              // NotifyModuleDataChanged über alle Knoten
```

- **`IChangeBackplane`** braucht drei Mitglieder: `Publish(channel, text)`, `Subscribe(channel)` und das Ereignis
  `Received(channel, text)`. Mehr muss der Transport nicht können. Liefert er die eigenen Nachrichten zurück, ist
  das in Ordnung, denn jede Nachricht trägt die Knoten-Kennung (`BackplaneNode`) und eigene werden verworfen.
  `Publish` läuft direkt nach dem Speichern, darf also nicht lange auf das Netz warten.
- **`UseEntityWriteBackplane<TContext>`** schickt die Schreibvorgänge des Kontexts mit ihren Mandanten an die
  anderen Knoten. Dort werden sie in den lokalen Tracker eingespielt, als wäre lokal geschrieben worden. Damit
  werden auch Puffer, Menü, Berechtigungs-Caches und Neurendern knotenübergreifend ungültig, also nicht nur die
  Zähler. Wiedereingespieltes wird nicht zurückgeschickt. Mindestens für den **Sicherheitskontext** einschalten.
- **`AddModuleDataBackplane`** ersetzt den lokalen Verteiler. Was von einem anderen Knoten kommt, ist mit
  `ModuleDataChange.IsRemote` markiert und wird nicht weitergereicht.
- **MVC-Hub:** `NetUi:HubHasBackplane` sagt, ob der SignalR-Hub selbst skaliert ist (Redis-Backplane, Azure SignalR).
  - **Aus** (Vorgabe, sticky sessions): Jeder Knoten bedient die Browser, die an ihm hängen. Meldungen anderer
    Knoten gehen deshalb auch an den eigenen Hub.
  - **An:** Nur der Knoten, auf dem die Meldung entstand, sendet an den Hub. Sonst kämen die Meldungen im Browser
    mehrfach an.
- Die Zustellung ist „best effort“. Geht eine Nachricht verloren, bleibt ein Wert bis zur nächsten Änderung veraltet,
  oder bis die Lebensdauer der Puffer abläuft. Kaputt geht dabei nichts.

## 154. Native Skripte geben ihren Speicher wieder frei — **kein Schema-Change; BREAKING nur für direkte Nutzer von `NativeConfiguration.GetOrAddScript`; Verhaltensänderung im Puffer**

### 154.1 Was falsch war

Jede Kompilierung über `NativeScriptHelper` (Diagnose-Abfragen, Fremdschlüssel-Abfragen, CScript-`<native>`-Blöcke,
`LinqFilter` im EFRepo) erzeugte eine Assembly, die bis zum Prozessende geladen blieb (vgl. §99.3). Auch
`ResetNativeScripts` gab nichts frei. Zusätzlich hielt der C#-Laufzeit-Binder (`Microsoft.CSharp`, also alles, was
über `dynamic` läuft) jedes Skript dauerhaft fest: Er trägt die Skriptklasse als Aufrufkontext in seine internen
Symboltabellen ein und entfernt sie dort nie. Der Speicher wuchs deshalb mit jeder geänderten Fassung einer Abfrage.

### 154.2 Was jetzt gilt

- **Entladbar:** Jedes Skript wird in einen eigenen, entladbaren `AssemblyLoadContext` geladen
  (`Core.Native.Collectible`). Fällt es aus dem Puffer, wird es entladen, sobald kein Lauf mehr darin steckt.
- **Obergrenze:** Der Puffer hält je Konfiguration höchstens `NativeConfiguration.DefaultCapacity` (512) Skripte und
  verdrängt das am längsten nicht benutzte. Anpassen mit `NativeScriptHelper.SetCacheCapacity(configuration, n)`,
  Stand abfragen mit `NativeScriptHelper.GetCacheStatistics(configuration)`.
- **`Global.X` typisiert:** `RunLinqQuery` schreibt beim Kompilieren jeden lesenden Zugriff `Global.X` auf den
  Laufzeittyp des übergebenen Werts um (`((T)GetGlobalArgument("X"))`). Ist dieser Typ nicht benennbar (intern, privat,
  anonym) oder ist der Wert `null`, wird der Typ genommen, in den das Skript den Wert umwandelt
  (`IServiceProvider Services = Global.Services;`). Solche Skripte brauchen den Laufzeit-Binder nicht mehr.
  - Dasselbe Skript mit anderen Argumenttypen ist eine eigene Variante im Puffer. Ein geänderter Text unter demselben
    Label ersetzt alle Varianten.
  - `dynamic` bleibt in diesen Fällen: Werte, die selbst dynamisch sind (`ExpandoObject`, CScript-Objekt- und
    Funktionsliterale), Namen, die das Skript schreibt oder aufruft, und Skripte, die `Global` als Ganzes benutzen
    (casten, weiterreichen, indizieren).
  - Kompiliert die umgeschriebene Fassung nicht, läuft das Original unverändert. Im Log steht dann eine
    `Report`-Zeile „… does not compile with typed Global-reads …“ mit dem Compilerfehler.
- **Bereinigen bei `dynamic`:** Wo `dynamic` bleibt, entfernt `DynamicBinderPurge` die Einträge entladener Skripte
  aus den internen Tabellen von `Microsoft.CSharp` (per Reflection, unter der Sperre des Binders). Fehlt dort ein
  erwartetes Mitglied, schaltet sich das Bereinigen mit einer Warnung ab. Die Skripte laufen dann weiter, bleiben aber
  wie bisher im Speicher.
- **Wachhund:** Einmal pro Minute prüft `CollectibleScriptWatchdog`, ob entladene Skripte wirklich frei sind. Hängt
  eines nach zwei vollen Garbage Collections noch, kommt einmal die Warnung „The code of script … is still loaded
  after it was retired“. Ein Objekt aus dem Skript (z.B. ein anonymer Typ im Ergebnis), das der Aufrufer noch hält,
  hält auch das Skript – das ist richtig so und vergeht, sobald es losgelassen wird.
- **Versionsprüfung:** Das Bereinigen kennt die internen Tabellen von `Microsoft.CSharp` aus einer geprüften Version
  (`DynamicBinderPurge.VerifiedBinderVersions`, derzeit `10.0.1626.57010` = .NET 10.0.16). Mit einer anderen Version
  läuft es weiter, solange alles Erwartete da ist, meldet aber einmal eine Warnung
  „Microsoft.CSharp … has not been checked against the purge …“. Der Test `BinderVersionIsVerified` wird nach einem
  Runtime-Update rot. Dann die Tabellen neu vergleichen (`Microsoft.CSharp.dll` mit ilspycmd dekompilieren) und die
  Version eintragen.
- **Zu kleiner Puffer:** Fallen Skripte aus dem Puffer, bevor sie laufen konnten (mehr gleichzeitig benutzte Skripte
  als Plätze), werden sie privat kompiliert, ausgeführt und gleich wieder entladen. Je Konfiguration kommt höchstens
  einmal pro Minute die Warnung „… leave the cache before they can run …“.

### 154.3 Kosten

- Die erste Kompilierung eines Skripts (bzw. einer Variante) wird etwas teurer, weil sie zusätzlich die
  `Global`-Zugriffe analysiert. Analyse und Ausgabe laufen auf derselben Compilation. Läufe aus dem Puffer sind nicht
  betroffen.
- Optionale Parameter einer Diagnose-Abfrage, die mal `null` und mal gesetzt sind, ergeben je Kombination eine
  eigene Variante.

### 154.4 Für eigenen Code

- **Nichts anzupassen**, wer nur `NativeScriptHelper` benutzt (`RunLinqQuery`, `RunCustomCode`, `CompileExpression`,
  `ResetNativeScripts`). Die Signaturen sind unverändert.
- **BREAKING:** `NativeConfiguration.GetOrAddScript` nimmt jetzt `Lazy<ICollectibleScript>` statt
  `Lazy<ScriptRunner<object>>`. Es gibt eine Überladung mit Variante (`GetOrAddScript(label, hash, variant, lazy)`).
  `LambdaHolder` und die internen Eigenschaften `AssemblyLoader`, `Scripts` und `ExpressionBuilders` sind entfallen.
- Ein Ergebnis eines Skripts lange zu halten, ist erlaubt, hält aber das Skript im Speicher. Wo das auffällt, nennt
  der Wachhund das Skript im Log.
- Beim Testen im Host lohnt ein Blick ins Log auf die drei Meldungen „still loaded after it was retired“,
  „leave the cache before they can run“ und „does not compile with typed Global-reads“.

## 155. Native Skripte ohne Assembly: direkte Übersetzung in Expression-Trees — **kein Schema-Change; additiv, Vorgabe unverändert**

### 155.1 Was neu ist

Der `NativeScriptHelper` kann ein Skript statt zu kompilieren direkt in einen `System.Linq.Expressions`-Baum übersetzen
(`Core.Native.Direct.ScriptTranslator`). Roslyn bindet den Text wie bisher; erzeugt und geladen wird aber kein
Assembly. Der Delegat ist eine dynamische Methode, die der GC von selbst einsammelt. Lambdas, die zu
`Expression<T>` werden, baut die Übersetzung so, wie der C#-Compiler sie baut: Entity Framework sieht denselben Baum.

Drei Stufen (`NativeScriptMode`):

| Stufe | Verhalten |
|---|---|
| `Compile` | wie bisher (§154): kompiliert, entladbar. **Vorgabe.** |
| `PreferDirect` | direkt übersetzt; geht das nicht, wird kompiliert. Im Log steht dann eine `Report`-Zeile „Script … is compiled, it cannot run directly: …“ mit dem Konstrukt, das es verhindert hat. |
| `DirectOnly` | nur direkt; geht das nicht, schlägt der Aufruf mit `NotTranslatableException` fehl. |

### 155.2 Wo die Stufe gewählt wird

- **Diagnose-Abfragen:** im Direktiven-Block neben `U:` und `R:`, z.B. `/*#@#{M:PreferDirect}#@#*/`. Anders als
  `U:`/`R:` gilt `M:` nur für **diese** Abfrage und leert keinen Puffer. Unbekannte Werte ergeben eine Warnung, die
  Abfrage wird dann kompiliert.
- **Eigener Code:** neue Überladungen `RunLinqQuery(…, serviceProvider, mode)` (beide Formen) und
  `CompileExpression<T>(configuration, label, expression, mode)`. Die bisherigen Signaturen bleiben und bedeuten
  `Compile`.
- Die Stufe gehört zum Pufferschlüssel: dieselbe Abfrage mit `Compile` und mit `PreferDirect` sind zwei Einträge.

Hinweis: Die generischen FK-Abfragen laufen schon lange nicht mehr über Skripte, sondern über `QueryAndSort` mit
fertigen Expression-Trees. Für sie gibt es nichts umzustellen.

### 155.3 Was direkt geht

Felder und lokale Variablen, Zuweisungen (auch zusammengesetzte, `++`/`--`), Methoden- und Erweiterungsaufrufe
(auch mit `out`), Eigenschaften und Indexer, Operatoren (auch benutzerdefinierte, `decimal`, `DateTime`, Enums,
Nullable), Umwandlungen, `??`, `?.`, `?:`, `is`-Muster (Typ, Deklaration, Konstante, `not`, `and`/`or`,
Vergleich), interpolierte Strings, Objekt-, Listen- und Array-Initialisierer, Tupel, Lambdas (als Delegat und als
`Expression<T>`, auch geschachtelt), Abfrage-Syntax, `if`, `while`/`do`, `for`, `foreach`, `break`/`continue`,
`throw`, `typeof`/`default`/`nameof`, `Inject<T>()`, typisiertes `Global.X` (§154) und **anonyme Typen**.

Für anonyme Typen baut `Direct.AnonymousTypes` je Form (Namen und Typen der Eigenschaften) eine Klasse wie der
C#-Compiler: Konstruktor in Deklarationsreihenfolge, schreibgeschützte Eigenschaften, Gleichheit über die Werte,
`ToString` als `{ A = 1 }`, Name `<>f__AnonymousType…` und `[CompilerGenerated]` (daran erkennt EF Core anonyme
Typen). Projektionen werden wie beim Compiler mit benannten Mitgliedern gebaut. Jede Form liegt in einer eigenen
entladbaren Assembly; behalten werden höchstens `AnonymousTypes.Capacity` (512) Formen, eine verdrängte wird
freigegeben, sobald nichts sie mehr benutzt.

### 155.4 Was (noch) nicht direkt geht

`dynamic` (also auch CScript-Objektliterale in `Global`), `await`, lokale Funktionen, `try`/`using`/`lock`/`switch`, `goto`, `yield`, Methoden- oder Typdeklarationen im
Skript. Mit `PreferDirect` werden solche Skripte kompiliert, mit `DirectOnly` schlagen sie fehl.

### 155.5 Für eigenen Code

Nichts anzupassen. Wer eine Diagnose-Abfrage ohne Assembly laufen lassen will, setzt `M:PreferDirect` und prüft im
Log, ob sie direkt läuft.


## 156. Berechtigte Mandanten von den Mitgliedschaften nach unten gerechnet — **Datenbank-Objekte neu aufbauen (`ConfigureViews`); kein Modell-Change**

### 156.1 Anlass

Ohne gültiges Scope-Cookie lief `GetEligibleScopes` (Baum) in einen SQL-Timeout (30 s), gemeldet aus
`ResolvingPermissionScope.ReadScopeToken`. Die Abfrage verknüpfte `GetUpwardsRoleTreeForLabels(labels, NULL)` mit
Users/TenantUsers/Tenants. Diese Funktion startet ihre Rekursion ohne Blatt bei **jeder Rolle der Datenbank**, baut
für jede die Kette nach oben, verknüpft sie mit `UpwardsTenantTree` und filtert erst ganz am Schluss auf den
Benutzer. Ihre Kosten hängen deshalb an der Grösse des ganzen Baums, nicht am Benutzer: Bei 13 000 Mandanten und
39 000 Rollen kostete sie **für jeden Benutzer** rund 0,9 Mio. Lesezugriffe und 1,3 s, auch für einen Benutzer mit
einem einzigen Mandanten. In die EF-Abfrage gefaltet und mit parallelem Plan wurden daraus über 30 s. Das ist kein
Rückschritt von 5.x: Die 4.x-Funktion kostet auf denselben Daten genau gleich viel; das Cookie hat den Aufruf bisher
auf einmal pro Sitzung beschränkt.

### 156.2 Was sich ändert

- **Neue Tabellenfunktion `GetEligibleTenantsForTenantUsers(json)`** (SQL Server und PostgreSQL, Name in
  `GlobalDbObjectNaming.EligibleTenantsFunction`). Sie startet bei den übergebenen **Mitgliedschaften** mit ihren
  wirksamen Rollen (`GetEffectiveTenantUserRoles`) und läuft nach unten: Rolle P in Mandant T gibt Rolle C in einem
  **direkten** Unter-Mandanten von T, wenn `RoleRoles(PermittedRoleId = P, PermissiveRoleId = C)` besteht. Das ist
  dieselbe Kante, die die Aufwärts-Funktionen in der Gegenrichtung gehen. Ergebnis: (MemberTenantId, LeafTenantId).
- **`GetEligibleScopes` (Benutzerzweig) in zwei Schritten:** zuerst die Mitgliedschafts-Ids über EF, mit dem
  bisherigen Benutzerfilter (Name, Anmeldetyp) und den Filtern des Kontexts; dann die neue Funktion über
  `IHierarchySecurityContext.GetEligibleTenants(int[])` bzw. die Methode `GlobalDbObjectNaming.EligibleTenantsMethod`.
  Je Mandant eine Zeile, `Direct`, wenn eine Mitgliedschaft auf ihm selbst sitzt; Sortierung nach Anzeigename durch
  die Datenbank wie bisher.
- Das Ergebnis wird mit `Database.SqlQueryRaw<EligibleTenant>` gelesen. `EligibleTenant` gehört **nicht** zum Modell:
  Snapshot und Modell-Migrationen ändern sich nicht.
- `GetUpwardsRoleTreeForLabels` und ihre Schwestern bleiben unverändert; die übrigen Aufrufer übergeben ein Blatt.

### 156.3 Gemessen

- Echte Datenbank (13 014 Mandanten, 39 044 Rollen, 3 621 Mitgliedschaften): gleiche Mandanten für alle 8
  geprüften Benutzer. Admin an der Spitze (13 045 Mandanten) 1 250 → 480 ms, Benutzer mit einem Mandanten
  1 308 → 185 ms (Prüf-Funktion mit Kennzeichen statt Ids, sonst gleich).
- Prüfstand `tools/TreeSecurityBench`, neu `eligible.sql` (beide Datenbanken): keine Abweichung auf `treecheck`
  (Rollenweitergabe im Mandanten, Benutzer in der Mitte, Verzweigung) und `loadcheck` (10 000 Mandanten, Tiefe 100).
  SQL Server 2 831 → 3 ms, PostgreSQL 28 → 4 ms.
- Nebenbei behoben am Prüfstand: die Testdaten kannten `Tenants.Culture` (§106) noch nicht, und `tsqlcheck/dump.sql`
  griff die `CT…`-Prozeduren per geschachteltem `INSERT … EXEC` ab (gehört nach `procs.sql`).

### 156.4 Was zu tun ist

Eine Migration im Konsumenten, die `ConfigureViews` neu ausführt (wie bei §96/§106). Ohne sie fehlt die Funktion,
und **jede Mandanten-Auflösung ohne Cookie schlägt fehl** (`Invalid object name …GetEligibleTenantsForTenantUsers`).

### 156.5 Was offen bleibt

Ein Admin an der Spitze bekommt weiterhin **alle** erreichbaren Mandanten als Liste ins Scope-Token (hier 13 045),
die bei jeder Prüfung durchsucht wird. Die Abfrage ist jetzt billig, die Listengrösse nicht. Abhilfe wäre, statt
„alle laden und nachschauen“ gezielt „darf er in diesen einen?“ zu fragen und im Token nur Mitgliedschaften und
aktuellen Mandanten zu halten (eigener Umbau in `ResolvingPermissionScope`, Token und Middleware).


## 157. CScript: der Inline-Cache unterläuft keine Policy mehr — **Sicherheitskorrektur; `IScriptSymbol` geändert (BREAKING nur für eigene Implementierungen)**

### 157.1 Anlass

Mit dem Pragma `"@@LAZYINVOKATION ON"` merkt sich ein Knoten des Interpreters den aufgelösten Aufruf (`LazyMethod`,
`LazyIndexer`, `LazyConstructor`, `LazyOp`) und ruft ihn beim nächsten Mal direkt auf. `ScriptValue.GetValue` nahm
diesen Weg **vor** jeder Policy-Prüfung. Der übersetzte Baum ist über Läufe hinweg gepuffert, der Cache hängt am
Knoten: Lief derselbe Skripttext zuerst unter einer freizügigen Policy und danach unter einer strengeren, rief der
zweite Lauf den gespeicherten Aufruf ungeprüft auf. Das Pragma setzt das Skript selbst, also genau derjenige, gegen
den die Policy schützen soll. Nachgewiesen mit `InterpreterSecurityTest.InlineCacheDoesNotBypassPolicy` (vor der
Korrektur rot).

### 157.2 Was sich ändert

- Ein gespeicherter Executor greift nur noch, wenn er unter **derselben Policy-Instanz** entstanden ist
  (`ReferenceEquals(executor.Policy, policy)`). Sonst nimmt der Aufruf den normalen, geprüften Weg und legt einen
  neuen Executor an.
- `IScriptSymbol.InvokeExecutor` und `CanInvokeExecutor` bekommen die geltende `ScriptingPolicy` als zusätzlichen
  Parameter. Angepasst sind `ExpressionNode` (Interpreter) und die ANTLR-Kontexte in `ITVScriptingParserExtensions`.
- Neue Tests `InlineCacheDoesNotBypassPolicy` (Methoden) und `InlineCacheDoesNotBypassConstructPolicy`
  (Konstruktoren; war schon vorher dicht, bleibt als Absicherung).

### 157.3 Was zu tun ist

Nichts, außer wer `IScriptSymbol` selbst implementiert oder aufruft: dort den Policy-Parameter ergänzen und
weiterreichen. Wer viele Läufe mit wechselnden Policy-Instanzen hat, verliert bei jedem Wechsel den Cache des
Knotens; eine fest gebaute, gesperrte Policy (`Lock()`) wiederverwenden.

### 157.4 Was offen bleibt

`LazyMethod.CanExecute` prüft nur die Zahl der Argumente, nicht den Typ des Ziels. Unter derselben Policy kann ein
gespeicherter Methodenaufruf deshalb auf ein Objekt eines abgeleiteten Typs treffen, dessen Typ-Regeln
(`TypeAccessRestriction` auf den Laufzeittyp) dann nicht erneut geprüft werden.


## 158. Policy für direkt übersetzte Skripte (Regelwerk-Mechanismus) — **additiv; kein Schema-Change; Matching etwas strenger**

### 158.1 Was neu ist

Die bestehende `ScriptingPolicy` aus CScript gilt jetzt auch für den Direkt-Übersetzer (§155). Geprüft wird beim
Übersetzen, also bevor etwas läuft, und zwar auf dem, was Roslyn gebunden hat: Methoden (auch Erweiterungsmethoden
hinter `.Where(...)`), benutzerdefinierte Operatoren und Umwandlungen, Properties und Indexer, Felder, Konstruktoren und
`typeof`. Lesen und Schreiben sind getrennt (Zuweisung = Schreiben, `+=`/`++`/`ref` = beides, `out` = Schreiben). Ein
Verbot wirft `ScriptSecurityException` mit Fundstelle.

Eine Whitelist ist `new ScriptingPolicy { PolicyMode = PolicyMode.Deny }` plus Allow-Regeln, danach `Lock()`.

Aufruf: neue Überladungen `NativeScriptHelper.RunLinqQuery(…, mode, policy)` (beide Formen),
`CompileExpression<T>(…, mode, policy)` und `ScriptTranslator.Translate/TranslateToLambda(…, policy)`. Mit Policy gilt:

- Es wird immer direkt übersetzt, **nie kompiliert**: `Compile` ergibt `ArgumentException`, `PreferDirect` verhält sich
  wie `DirectOnly`. Nicht Übersetzbares schlägt mit `NotTranslatableException` fehl.
- Die Policy muss gesperrt sein (`Lock()`), sonst `ArgumentException`.
- Die Policy steht im Pufferschlüssel (`ScriptingPolicy.Identity`, neu; eine Kopie hat eine eigene). Derselbe Text
  unter einer anderen Policy wird neu übersetzt und geprüft.

Nicht geprüft: Member anonymer Typen, Tupel, Arrays und das Lesen über typisiertes `Global.X`
(`NativeScriptObjectHelper.GetGlobalArgument`). `Inject<T>()` und `ServiceProvider` werden geprüft wie jeder andere
Member.

### 158.2 Reihenfolge der Prüfung

`ScriptingPolicy.IsDeniedFor(…)` (neu, für Methoden, Properties und Felder) prüft gegen den statischen Typ statt gegen
ein Laufzeitobjekt: zuerst der deklarierende Typ (bei Erweiterungsmethoden als `StaticMethod`), dann der Typ, auf dem
zugegriffen wird (bei Erweiterungen als `Extension`), dann die Regeln auf dem Member selbst. Die spezifischste
ausdrückliche Regel gewinnt; innerhalb einer Stufe die zuletzt hinzugefügte.

Achtung: Eine `TypeAccessRestriction` gilt auch für alle abgeleiteten Typen (`IsAssignableFrom`). Ein Allow auf
`object` gibt damit alles frei.

### 158.3 Regeln auf generischen Definitionen

Eine Regel auf einer generischen Methodendefinition (`Queryable.Where<>`) oder auf einem Member einer generischen
Typdefinition (`List<>.Count`) gilt für **jede** Konstruktion. Eine Regel auf einem konstruierten Member
(`Where<Order>`) gilt nur genau dafür. Neue Builder: `WithMethodAccessRestriction(MethodInfo, PolicyMode)` und
`WithPropertyAccessRestriction(PropertyInfo, PropertyAccessMode, PolicyMode)`. Das gilt auch im Interpreter.

### 158.4 Was sich am Interpreter ändert

- `MethodHelper.IsDerivedMethodOf` warf bei einer Regel auf einer Interface-Methode eine `ArgumentException`, sobald
  ein Member eines Typs geprüft wurde, der das Interface nicht implementiert (`GetInterfaceMap`). Jetzt trifft die Regel
  dort einfach nicht zu.
- `MethodHelper.IsDerivedPropertyOf` meldete „abgeleitet“, wenn die beiden Properties keinen gemeinsamen Accessor
  hatten. Eine Regel auf einer get-only-Property traf so jede set-only-Property. Das ist behoben.
- Der Test-Helfer `InterpreterSecurityTest.AssertThrows` verlangt jetzt `ScriptSecurityException` statt irgendeiner
  `ScriptException`, damit ein Folgefehler nicht als Sperre durchgeht.

### 158.5 Was zu tun ist

Nichts. Die bisherigen Signaturen bleiben und bedeuten „ohne Policy“.

### 158.6 Was offen bleibt

- Operatoren und Umwandlungen werden wie statische Methoden ihres Typs geprüft. Unter einer Whitelist müssen sie
  freigegeben sein (z.B. `DateTime`/`decimal`). Ob sie für erlaubte Typen automatisch gelten sollen, wird beim
  Report-Designer entschieden.
- Im Interpreter prüfen die bisherigen Methoden-, Property-, Feld- und Event-Prüfungen bei abweichendem Zieltyp den
  **Zieltyp ein zweites Mal** statt des deklarierenden Typs (`if (targetType != X.DeclaringType) CheckAccess(targetType, …)`).
  Regeln auf dem deklarierenden Typ (z.B. der Klasse einer Erweiterungsmethode) greifen dort deshalb nicht. Das ist
  unverändert geblieben, weil eine Korrektur das Verhalten bestehender Policies ändert.


## 159. Policy: Operatoren mit ihrem Typ, Erweiterungsklassen im Interpreter, Cache an den Zieltyp gebunden — **Verhaltensänderung für bestehende Policies**

Erledigt die offenen Punkte aus §157.4 und §158.6.

### 159.1 Operatoren kommen mit ihrem Typ (Direkt-Übersetzer)

Benutzerdefinierte Operatoren und Umwandlungen (`op_GreaterThan`, `op_Implicit`, …) prüft der Übersetzer über
`ScriptingPolicy.IsOperatorDeniedFor` (neu). Eine ausdrückliche Regel auf dem Operator entscheidet. Sonst ist er
erlaubt, sobald sein deklarierender Typ für **irgendeine** Zugriffsart erlaubt ist (`ScriptingPolicy.IsTypeAllowed`,
neu). Wer `DateTime` oder eine Entität freigibt, braucht keine Regel je Operator. Gibt es keine Freigabe des Typs, wird
der Operator wie eine statische Methode geprüft.

### 159.2 Interpreter prüft den deklarierenden Typ

Die Prüfungen für Methoden, Properties, Felder und Events prüften bei abweichendem Zieltyp den Zieltyp ein zweites Mal
statt des deklarierenden Typs. Jetzt gilt im Interpreter dieselbe Reihenfolge wie beim Übersetzen (§158.2): zuerst der
deklarierende Typ (bei Erweiterungsmethoden als `StaticMethod`), dann der Laufzeittyp des Ziels (bei
Erweiterungsmethoden als `Extension`), dann die Regel auf dem Member.

Damit greifen Regeln auf der **Klasse einer Erweiterungsmethode**, z.B.
`WithTypeRestriction(typeof(EntityFrameworkQueryableExtensions), TypeAccessMode.StaticMethod, PolicyMode.Deny)`.

**Verhaltensänderung:** Regeln auf deklarierenden Typen und deren Assemblies greifen jetzt auch dort, wo sie bisher
übergangen wurden. Eine Policy mit `PolicyMode.Deny`, die bisher nur die Zieltypen freigab, kann Aufrufe von Membern
verlieren, die auf einer nicht freigegebenen Basisklasse oder in einer nicht freigegebenen Assembly deklariert sind.
Eine ausdrückliche Regel auf dem Zieltyp oder dem Member geht weiterhin vor.

### 159.3 Gespeicherte Aufrufe sind an den Zieltyp gebunden

`LazyMethod`, `LazyIndexer` und `LazyConstructor` merken sich den Typ, für den sie geprüft wurden: den Laufzeittyp des
Ziels bzw. bei statischen Aufrufen und Konstruktoren den Typ selbst (`ITargetBoundExecutor`, intern). Trifft der Knoten
auf ein Ziel eines anderen Typs, nimmt er wieder den geprüften Weg. Das gilt auch, wenn die
Kompatibilitätsprüfung mit `@@LAZYINVOKATIONSTATICBIND` umgangen wird. Ein für eine Basisklasse gespeicherter Aufruf
läuft so nicht ungeprüft auf einer gesperrten abgeleiteten Klasse.

### 159.4 Tests

`InterpreterSecurityTest.RuleOnExtensionClassApplies`, `InlineCacheRechecksOnOtherTargetType` (mit und ohne
STATICBIND), `DirectTranslationPolicyTest.Operators_ComeWithTheirType`. CScript-Tests 173/173.

### 159.5 Was zu tun ist

Bestehende Policies mit `PolicyMode.Deny` prüfen (siehe 159.2). Sonst nichts.

## 160. Neues Paket ITVComponents.Reporting: Berichtsmodell und Layout-Engine

Neues Projekt `ITVComponents.Reporting` (net10, ohne UI und EF) mit Testprojekt `ITVComponents.Reporting.Test`, beide in
`ITVComponents.sln`. Es ist die Grundlage des Report-Designers: ein Berichtsmodell, das als JSON gespeichert wird, eine
Layout-Engine und die Ausgabe über `ITVComponents.SimpleReporting` (z.B. PDF).

### 160.1 Modell und Markup

- `ReportDefinition`: `FormatVersion`, `Page` (Grösse, Ränder, `Mode`), `Layers`, `PageHeader`, `PageFooter`, `Body`.
  Alle Masse in **mm**.
- `IDocumentElement` mit `IFlowElement` (vertikaler Fluss) und `IPositionedElement` (feste Position in einem Band).
- Mitgelieferte Elemente: `band`, `loop`, `switch`, `section`, `pageBreak`, `text`, `image`, `line`, `frame`; abstrakte
  Basis `DataSourceElement` für Erweiterungen, die Daten laden.
- Im JSON trägt jedes Element `"kind"`. Die Zuordnung macht eine **Instanz** von `ReportElementRegistry`:
  `registry.Register<MeinElement>("meinKind")` schaltet eine Erweiterung ein. Gelesen werden nur registrierte Kinds,
  und nur an passender Stelle; ein Markup kann keine anderen Typen erzeugen lassen.
- `ReportMarkup.Write`/`Read`; Fehler als `ReportMarkupException`. Ein Markup einer neueren `FormatVersion` wird
  abgewiesen.

### 160.2 Ausführung

`ReportExecutionContext` trägt `IServiceProvider`, `IPluginFactory`, den `IExpressionEvaluator`, die Textmessung, die
Kultur, die Parameter und ein `CancellationToken`. Jedes ausführende Element bekommt ihn. Vorerst gibt es nur den
`PathExpressionEvaluator` (Pfade, Literale, `!`; ruft nichts auf). Texte enthalten Platzhalter `{Ausdruck}` bzw.
`{Ausdruck:Format}`, dazu `{#Page}` und `{#PageCount}`.

Der Body läuft vor Seitenkopf und -fuss, im selben Scope: Kopf und Fuss sehen die Daten des Body.

### 160.3 Layout

- **Band:** wächst mit seinem Inhalt; ein wachsendes Element schiebt nur, was horizontal darunter liegt. Optional
  `MinHeight`/`MaxHeight`.
- **Text:** `CanGrow`/`CanShrink`, optional `MinHeight`/`MaxHeight`. Was nicht passt, wird nach dem letzten ganzen
  Wort abgeschnitten und endet mit `Ellipsis` (Vorgabe `...`). Elemente, die über die Maximalhöhe eines Bands gedrückt
  würden, fallen weg.
- **Loop:** Kopf wird auf Folgeseiten wiederholt und bleibt mit dem ersten Eintrag zusammen; `Loop.Number`, `Count`,
  `IsFirst`, `IsLast`, `IsEven`, `IsOdd`; `Empty` bei leerer Quelle.
- **`PageMode.Continuous`** (Endlospapier): genau eine Seite, so lang wie der Inhalt (`Height` = Mindesthöhe), keine
  Umbrüche, Fuss direkt nach dem Body.
- Ein Block, der höher ist als eine Seite, wird nicht geteilt: eigene Seite, unten abgeschnitten, Eintrag in
  `LayoutDocument.Warnings`.

### 160.4 Ausgabe

`SimpleReportingOutput.RenderAsync(report, context, document)` initialisiert das Dokument, misst mit ihm
(`DocumentTextMeasurer`) und setzt die Seitengrösse je Seite. `Flush` macht der Aufrufer.

**Falle:** SimpleReporting ersetzt `%pc` und `%cp` in jedem Text, wenn davor ein Leer- oder Satzzeichen steht. Ein
Benutzertext mit dieser Zeichenfolge wird verfälscht.

### 160.5 Tests

`ITVComponents.Reporting.Test`: 26/26, darunter zwei Ausgaben über den PDF-Generator (seitenweise und endlos).

### 160.6 Was zu tun ist

Nichts. Neues Paket.

## 161. Report-Designer (Blazor) und benannte Bereiche

Neues Projekt `ITVComponents.WebCoreToolkit.Blazor.MudBlazor.ReportViews` (Razor, MudBlazor), in `ITVComponents.sln`.
Dazu in `ITVComponents.Reporting` die UI-unabhängige Designer-Logik und ein neues Element `area`.

### 161.1 Komponente

`<ReportDesigner @bind-Markup="markup" />` mit den Parametern `Markup`/`MarkupChanged`, `Registry` (Vorgabe: eine neue
`ReportElementRegistry` mit den mitgelieferten Elementen), `FileName`, `Height` und `Grid` (Raster in mm).
`GetMarkup()`/`GetMarkupAsync()` geben das aktuelle Markup. Gespeichert wird nichts: wohin, entscheidet der Host.
Export und Import der JSON-Datei sind eingebaut. Braucht einen interaktiven Render-Modus.

- Gliederung links (Seitenkopf, Body, Seitenfuss; Loop, Switch und Section verschachtelt), Bänder als Zeichenfläche in mm,
  Eigenschaften rechts.
- Elemente ziehen und in der Grösse ändern (Raster, mit Alt frei), Bandhöhe am unteren Rand; Pfeiltasten (Shift = 5 mm),
  Entf, Ctrl+Z/Ctrl+Y.

### 161.2 Designer-Logik (`ITVComponents.Reporting.Design`)

- `ReportDesignModel`: Auswahl, Hinzufügen, Entfernen, Verschieben (auch in eine andere Liste), Duplizieren,
  Undo/Redo über Markup-Stände (höchstens 100).
- `DesignReflection` findet die Listen und editierbaren Eigenschaften über den Typ: ein registriertes
  Erweiterungselement erscheint ohne eigenen Designer-Code in Menüs, Gliederung und Eigenschaften.
  `[Browsable(false)]` blendet eine Eigenschaft aus.

### 161.3 Benannte Bereiche (`area`)

`AreaElement` zeichnet nichts. Nach dem Layout steht seine Lage in `LayoutDocument.Areas` (`LayoutArea`: Name, Seite
ab 1, X/Y/Breite/Höhe in mm ab der linken oberen Seitenecke, Layer); `AreasNamed(name)` filtert. Zweck: etwas, das
später dazukommt (Unterschrift, Datum der Unterschrift, Stempel), genau dorthin setzen, wohin das Layout das Feld
geschoben hat.

- `AreaName` ist eine Textvorlage (`Check_{Line.Article}`); leer = `Name` des Elements; ohne beides ein Fehler.
- Ein Bereich erscheint einmal je Platzierung (Schleife, wiederholter Kopf, Seitenkopf/-fuss je Seite).
- Unterhalb der Seite (in einem zu hohen Block) wird er abgeschnitten oder weggelassen, beides mit Warnung. Aus einem
  Band mit Maximalhöhe gedrückt, fehlt er (jetzt geloggt, wie jedes weggelassene Element).

SimpleReporting könnte Ähnliches über einen unsichtbaren Layer und `GetLayerObjects`; das liefert aber erst nach dem
Zeichnen, in 1/100 Zoll und mit einem Layer je Name. `Areas` ist unabhängig von der Ausgabe.

### 161.4 Weiteres

`ColorText.TryParse`; `FormatVersion` ist `[Browsable(false)]`.

### 161.5 Tests

`ITVComponents.Reporting.Test`: 40/40 (neu `DesignModelTest`, `AreaTest`).

### 161.6 Was zu tun ist

Nichts. Neues Paket bzw. neues Element.

## 162. Report-Designer: Vorschau mit Beispieldaten und PDF

Der `ReportDesigner` (§161) schaltet in der Toolbar zwischen „Design“ und „Preview“ um. Die Vorschau legt eine Kopie des
Berichts aus und zeichnet die Seiten als SVG, mit Warnungen, Fehlern und der Liste der benannten Bereiche (§161.3,
einblendbar). Nach jeder Änderung wird neu ausgelegt; Zoom zeichnet nur neu. Ausgeblendete Layer (`Show = false`)
erscheinen nicht.

### 162.1 Beispieldaten

`ReportDefinition.SampleData` (JSON-Objekt, im Markup gespeichert, im Designer nicht im Eigenschaften-Panel): seine
Eigenschaften werden Parameter des Berichts. Objekte werden Dictionaries, Arrays Listen (speisen Schleifen), Zahlen `long`
bzw. `decimal`, Texte im ISO-Datumsformat `DateTime`. Nur Vorschau und PDF-Knopf verwenden sie (`ReportPreview.ApplySampleData`).

### 162.2 Parameter für den Host

- `DocumentFactory` (`Func<Stream, IDocument>`, z.B. `s => new PdfDocumentGenerator { TargetStream = s }`): die Vorschau
  misst Texte damit wie die Ausgabe; zusätzlich erscheint der Knopf „PDF“ (rendert mit den Beispieldaten und lädt herunter).
  Ohne: Näherungsmessung (`ApproximateTextMeasurer`), die Vorschau sagt das, kein PDF-Knopf. ReportViews hängt damit nicht
  von PDFsharp ab.
- `PreviewContext` (`Func<ReportExecutionContext>`): Services, PluginFactory, Kultur, feste Parameter - so laufen auch
  Datenquellen-Erweiterungen in der Vorschau.

### 162.3 Reporting

- `ITextLineBreaker`: eine Messung, die sagt, wo sie umbricht. `DocumentTextMeasurer` implementiert es mit
  `TextLayout.WrapLines` wie SimpleReporting beim Zeichnen.
- `ApproximateTextMeasurer`: Messung ohne Schriftmaschine (Durchschnittsbreiten einer Arial-ähnlichen Schrift).
- `ReportPreview.CreateAsync`: Layout mit Beispieldaten und den Zeilen jedes Textes.

**Falle (Razor):** eine Variable `page` macht aus `@page.Number` die `@page`-Direktive (RZ2005); `<text>` ist ein
Razor-Pseudotag - SVG-Texte entstehen deshalb im RenderFragment-Builder.

### 162.4 Tests

`ITVComponents.Reporting.Test`: 48/48 (neu `PreviewTest`).

### 162.5 Was zu tun ist

Nichts.

## 163. Reporting: Zeilenumbruch in der Engine, speicherbares Zwischenformat, Layer beim Zeichnen — **Verhaltensänderung: Zeilenabstand im PDF**

Das `LayoutDocument` ist jetzt die vollständige Beschreibung des fertigen Dokuments: einmal gegen die Daten ausgelegt,
lässt es sich speichern und ohne den Bericht in beliebig viele Ausgaben zeichnen (z.B. PDF und Drucker).

### 163.1 Zeilen

- `ITextMeasurer` misst nur noch eine Zeile (`MeasureWidth`) und den Zeilenabstand einer Schrift (`LineHeight`); der
  Umbruch gehört der Engine (`TextMeasurement.WrapLines`, dieselbe Funktion `TextLayout.WrapLines` wie SimpleReporting).
  `ITextLineBreaker` (§162) entfällt.
- `TextPrimitive.Lines`: die Zeilen mit ihrer Grundlinie relativ zum Kasten, vertikale Ausrichtung angewendet.
  `TextPrimitive.VerticalAlignment` entfällt; `LineHeight` ist der Abstand der Zeilen. Seitenzahlen werden auch in den
  Zeilen eingesetzt (je Seite eine eigene Liste).
- `SimpleReportingOutput` zeichnet Zeile für Zeile, SimpleReporting bricht nicht mehr selbst um. Die Vorschau zeichnet
  dieselben Zeilen.

**Verhaltensänderung:** Bisher zeichnete SimpleReporting die Zeilen im Abstand der Schriftgrösse, gemessen wurde aber mit
dem Zeilenabstand der Schrift. Jetzt gilt beides der Zeilenabstand der Schrift: mehrzeilige Texte stehen etwas weiter
auseinander und füllen ihren Kasten genau. Engere Zeilen: `LineSpacing` am Text-Element (Faktor auf die
Schriftgrösse, `1.0` = alter Abstand; wächst mit der Schrift) oder `LineHeight` (feste mm, gewinnt vor `LineSpacing`).

### 163.2 Speicherbares Format

`LayoutMarkup.Write`/`Read`: JSON mit `formatVersion` (neuere werden abgewiesen), Grundformen mit `kind` (`text`, `image`,
`line`, `frame`), Farben als `#RRGGBB`/`#AARRGGBB`. Erweiterungen melden eigene Grundformen mit
`Register<T>("kind")` an; gelesen werden nur angemeldete. Fehler als `ReportMarkupException`.

### 163.3 Layer

`SimpleReportingOutput.Render(layout, document)`: trägt die Layer des Layouts ein, initialisiert und zeichnet.
`AddLayers(document, layers)` einzeln; Layer, die das Dokument schon hat, bleiben unverändert. `Draw` setzt weiterhin
voraus, dass die Layer eingetragen sind.

### 163.4 Tests

`ITVComponents.Reporting.Test`: 56/56 (neu `LayoutMarkupTest`, Zeilen im Layout, `LineSpacing`, ein Layout in zwei PDFs).

### 163.5 Was zu tun ist

Eigene `ITextMeasurer` auf `MeasureWidth`/`LineHeight` umstellen. Wer `TextPrimitive` selbst zeichnet, nimmt `Lines`.

## 164. Report-Designer: Ausdrücke mit Monaco und Autovervollständigung

Ausdrücke (Bedingungen, Quellen) und Texte mit Platzhaltern werden im Eigenschaftsfeld mit Monaco bearbeitet: Vorschläge
der an diesem Element sichtbaren Variablen und ihrer Members, Formate nach dem `:` eines Platzhalters, Markierungen für
Unbekanntes.

### 164.1 Welche Felder

`[ReportExpression]` (Ausdruck) bzw. `[ReportExpression(ReportExpressionKind.Template)]` (Text mit Platzhaltern) an der
Eigenschaft. Markiert sind `TextElement.Text`, `AreaElement.AreaName` (Template), `ImageElement.Source`,
`VisibleWhen`, `LoopElement.Source`, `SwitchCase.When`. Elemente von Erweiterungen markieren ihre Eigenschaften
genauso; die bisherige Erkennung am Namen entfällt.

### 164.2 Was sichtbar ist

`ExpressionScope.At(report, element, parameterTypes)` folgt der Ausführung: Parameter (Typen vom Host über
`ReportDesigner.ParameterTypes`, sonst aus der Form der Beispieldaten), in einer Schleife `Loop`/`{Item}Loop` überall, das
Element nur im Rumpf, Datenquellen ab ihrer Stelle; Seitenkopf und -fuss sehen die des Body. Members kommen aus .NET-Typen
oder aus den Beispieldaten (`DesignType`; Arrays: die Felder aller Einträge). Datenquellen von Erweiterungen melden ihren
Typ mit `DataSourceElement.GetDesignType()`.

`ExpressionCompletion.Complete`/`Check` sind ohne UI testbar. Unbekannte Namen sind Warnungen (der Host kann Werte
mitgeben, die der Designer nicht kennt), ein offener oder leerer Platzhalter ist ein Fehler.

### 164.3 Einbindung

Der Host braucht die Skripte von BlazorMonaco: `services.AddReportViews()` oder das WebPart von
`ITVComponents.WebCoreToolkit.Blazor.MudBlazor.ReportViews`. Fehlen sie, bleiben die Felder einfache Textfelder (Warnung
im Debug-Log). Ein Ausdruck ist einzeilig; übernommen wird beim Verlassen des Feldes (rückgängig machbar).

### 164.4 Tests

`ITVComponents.Reporting.Test`: 63/63 (neu `ExpressionCompletionTest`). Im Browser noch nicht geprüft.

### 164.5 Was zu tun ist

Hosts mit dem Designer: `AddReportViews()` aufrufen oder das WebPart laden; wo bekannt, `ParameterTypes` übergeben.

## 165. Neues Paket ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries: gespeicherte Queries als Datenquelle — **additiv; neues Schema (eigener Kontext)**

Gespeicherte, parametrisierte Queries, die der System-Admin pflegt und Mandanten zuweist. Im Report wählt man sie über das
Element `StoredQuerySource` (Kind `storedQuery`) und bindet die Argumente an Ausdrücke; ändern lassen sie sich dort nicht.
Bewusst getrennt von den Diagnose-Queries und ohne Abhängigkeit vom SecurityContext.

### 165.1 Modell

`ReportQueryContext` mit `ReportQuery` (Name eindeutig, `DataSource`, `QueryText`, `AutoReturn`, optional
`RequiredPermission`, `RequiredFeature`, `SampleResult`), `ReportQueryParameter` (Typ wie `QueryParameterTypes`,
`SortOrder`) und `ReportQueryAssignment` (`TenantId` als Id, `Inheritable`, Vorgabe true). Das Schema steht in
`modelBuilder.ConfigureReportQueries()` (läuft auch zur Design-Time). Migrationen liegen in eigenen Provider-Projekten (siehe 165.5).

### 165.2 Wer was sieht

`IReportQueryCatalog` (`GetAvailableAsync`, `GetAsync`, `ExecuteAsync`): sichtbar ist eine Query, wenn sie dem aktuellen
Mandanten zugewiesen ist oder einem Vorfahren mit `Inheritable`, **und** der aktuelle Mandant das Feature hat (falls
verlangt; Feature-Aktivierungen erben nicht, also prüft jeder Untermandant selbst), **und** der Benutzer das Recht hat
(falls verlangt). Mandant und Baum über `IPermissionScope` + `ITenantHierarchy`, Recht/Feature über
`VerifyUserPermissions`/`VerifyActivatedFeatures`, gebündelt in `IReportQueryAccess` (austauschbar).

### 165.3 Ausführung

Über die Datenquellen des Toolkits: ein DbContext führt den Text als Linq aus (wie die Diagnose-Queries, `M:`-Direktive
gilt), ein DynamicDataAdapter als SQL. Quellen per `ReportQuerySourceOptions` (Schlüssel bzw. `*`), sonst Rückfall auf
die Quellen der Diagnose-Queries (`FallbackToDiagnosticsSources`, Vorgabe true). Argumente werden in den Typ des
Parameters umgewandelt; Texte liest die Definition mit dem Format des Parameters. Das Skript-Label ist
`ReportQuery:<Name>`, damit eine gleichnamige Diagnose-Query keinen Puffereintrag teilt.

Neu in `ITVComponents.WebCoreToolkit.EntityFramework`: `ServicesExtensions.WrapDataSource(options, key, area)` (öffentlich;
`ContextForDiagnosticsQuery` nutzt ihn jetzt, Verhalten unverändert).

### 165.4 Tests

`ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Test`: 9/9 (Baum, Feature, Recht, Parameter, Linq-Lauf mit
Umwandlung, fehlendes Argument, Element in einer Schleife).

### 165.5 Was zu tun ist

Host: `services.AddDbContextFactory<ReportQueryContext>(…)` mit Provider und Migrations-Assembly,
`services.AddReportQueries()` (optional eigene Quellen), `ITenantHierarchy` registriert (`AddTenantHierarchy`), und in der
Registry des Designers `registry.UseReportQueries()`.

Migrationen: `ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.SqlServer` bzw. `.PostgreSql` (Migration
`InitialReportQueries`, Tabellen `ReportQueries`, `ReportQueryParameters`, `ReportQueryAssignments`). Der Host
referenziert das passende Paket und setzt beim Provider `MigrationsAssembly(...)` auf dessen Assembly, etwa
`UseNpgsql(cs, o => o.MigrationsAssembly("ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.PostgreSql"))`;
angewendet wird wie gewohnt per `Database.Migrate()` oder Migrations-Bundle.

## 166. Report-Designer: Auswahlwerte vom Host, Datenquellen als Beispiel laden — **additiv; kleine Verhaltensänderung der Vorschau ohne PreviewContext**

### 166.1 Auswahlwerte (`[ReportChoices]`)

Eine Text-Eigenschaft eines Elements kann ihre Werte vom Host beziehen: `[ReportChoices(typeof(MyProvider))]` mit
`MyProvider : ReportChoiceProvider` (`ITVComponents.Reporting.Design`). Der Designer erzeugt den Provider mit
`ActivatorUtilities` aus seinen Design-Services (Konstruktor-Injektion), zeigt `GetChoicesAsync` als Auswahlliste (Text,
Beschreibung, Suche über beides) und ruft beim Wählen `ChooseAsync`. Die Vorgabe setzt nur die Eigenschaft; ein Provider
kann mehr ändern, dann in `ReportDesignModel.Batch(...)`, damit es ein einziger Undo-Schritt bleibt. `AllowFreeText`
(Vorgabe true) erlaubt Werte ausserhalb der Liste.

Neu im Kern: `ReportDesignModel.Batch` (mehrere Änderungen = ein Schritt; bei Fehler wird der Report wiederhergestellt und
die Exception weitergegeben), `ReportDesignModel.SetSampleData(name, value)`, `ReportPreview.WithSampleValue`/`HasSampleValue`.

### 166.2 Gespeicherte Queries im Designer

`StoredQuerySource.QueryName` trägt `[ReportChoices(typeof(StoredQueryChoices))]`: angeboten werden die Queries, die der
aktuelle Benutzer ausführen darf (Mandantenbaum, Feature, Recht wie in §165). Beim Wählen:
- Argumente in der Reihenfolge der Parameter; Ausdrücke von Argumenten gleichen Namens bleiben, andere fallen weg.
- Ohne Variablennamen wird er aus dem Query-Namen gebildet (`Open invoices` -> `OpenInvoices`).
- `SampleResult` der Query (JSON) wird unter dem Variablennamen in die Beispieldaten übernommen, wenn dort noch nichts
  steht; ungültiges JSON wird mit Warnung im Log übergangen.
- Ein unbekannter oder nicht freigegebener Name setzt nur den Namen.

### 166.3 „Beispiel laden“

Bei jeder Datenquelle (`DataSourceElement`, auch von Erweiterungen) hat das Eigenschaften-Panel einen Knopf, der die Quelle
mit den Beispieldaten als Parametern ausführt (`ReportPreview.LoadSampleAsync`) und ihr Ergebnis unter dem Variablennamen
in die Beispieldaten schreibt (Undo möglich). `SampleJson` kürzt dabei Listen (20 Einträge), Verschachtelung (4 Ebenen),
bricht Zyklen ab und lässt Eigenschaften weg, deren Getter scheitert (z.B. Lazy-Navigation nach Ende des Kontexts); Datum
wird ISO-Text und in der Vorschau wieder Datum. Argumente, die auf Schleifen oder andere Datenquellen verweisen, lassen
sich dort nicht auswerten -> Meldung.

### 166.4 Verhaltensänderung / was zu tun ist

`ReportDesigner` hat den neuen Parameter `Services` (Vorgabe: die Services des Circuits). **Ohne `PreviewContext`**
bekommen Vorschau und PDF jetzt einen Ausführungskontext **mit** diesen Services statt einem leeren; Datenquellen von
Erweiterungen (z.B. `StoredQuerySource`) laufen damit in der Vorschau tatsächlich. Wer das nicht will, gibt
`PreviewContext` explizit vor. Für die Query-Auswahl muss `AddReportQueries()` im selben Scope wie der Designer verfügbar
sein (Blazor: Circuit-Scope).

Tests: `ITVComponents.Reporting.Test/DesignSampleTest.cs`, `ReportQueries.Test/StoredQueryChoicesTest.cs`.

## 167. Report-Queries verwalten und ad hoc ausführen — **additiv; neues Paket ITVComponents.WebCoreToolkit.Blazor.MudBlazor.ReportQueryViews**

### 167.1 Backend (`ReportQueries`)

- `IReportQueryAdministration` (registriert mit `AddReportQueries()`): Liste mit Suche/Paging, Laden (Id/Name), Speichern
  (Anlegen/Ändern samt Parametern in Reihenfolge und Zuweisungen; Prüfung: Name eindeutig, Datenquelle bekannt — ausser
  bei `*`-Quelle —, Text nicht leer, Parameter/Mandanten nicht doppelt, `SampleResult` gültiges JSON), Löschen,
  Datenquellen-Schlüssel, Mandantenliste (über `IAllTenantsReader`, ohne ihn leer + Warnung) und **Ad-hoc-Lauf**.
- Rechte (`ReportQueryPermissions`): `ReportQueries.View`, `ReportQueries.Write`, `ReportQueries.AdHoc`. Jedes Mitglied
  prüft selbst und wirft sonst `UnauthorizedAccessException` (mit Warnung im Log). Die Queries gehören **allen** Mandanten
  und Ad hoc führt beliebigen Code auf den Datenquellen aus: **nur System-Administratoren** geben.
- Ad hoc: liest höchstens `ReportQuerySourceOptions.MaxAdHocRows` (Vorgabe 10000) bzw. weniger auf Wunsch, meldet
  „mehr vorhanden“, flacht die Zeilen zu einer Tabelle ab (Dictionaries nach Schlüsseln, Objekte nach öffentlichen
  Eigenschaften, Listen/Objekte als Kurztext, nicht ladbare Navigationen als „(not loaded)“) und liefert die ersten 20
  Zeilen als JSON für `SampleResult`. Jeder Lauf wird mit Benutzer, Quelle, Zeilen und Dauer protokolliert (Information).
- Die Ausführung (Datenquelle öffnen, Definition bauen, Zeilen lesen) liegt jetzt gemeinsam in `ReportQueryRunner`;
  Katalog und Verwaltung nutzen sie. Verhalten des Katalogs unverändert.
- Hinweis Speicher: jeder neue Linq-Text wird einmal kompiliert und bleibt (NativeScriptHelper), wie bei den
  Diagnose-Queries.

### 167.2 Oberfläche

Seite `/Util/ReportQueries` mit zwei Reitern:
- **Queries**: Liste (Suche, Paging auf dem Server), Anlegen/Bearbeiten im Dialog (Query mit Monaco und Linq/SQL-Umschalter,
  Parameter mit Reihenfolge, Mandanten mit „Untermandanten auch“, Beispiel-JSON), Löschen, „im Ad-hoc-Reiter öffnen“.
- **Ad hoc**: Datenquelle, Auto-Return, max. Zeilen, Text, optional Parameter + Argumente; Ergebnis als Raster mit Sortieren,
  Filter und Paging (im Speicher). Eine geöffnete Query lässt sich mit Text und Ergebnis als Beispiel zurückspeichern oder
  als neue Query anlegen.

### 167.3 Was zu tun ist

Host: Paket `ITVComponents.WebCoreToolkit.Blazor.MudBlazor.ReportQueryViews` referenzieren und den WebPart laden (oder
`services.AddReportQueryViews()`), `AddReportQueries()` wie in §165, die drei Rechte an System-Administratoren geben und
einen Navigationseintrag auf `Util/ReportQueries` anlegen. Für die Mandantenauswahl muss ein `IAllTenantsReader`
registriert sein (bringt der Sicherheitskontext mit), sonst werden Mandanten-Ids eingetippt.

### 167.4 Fehlerbehebung `DiagnoseQueryHelper.VerifyArguments` (WebCoreToolkit.EntityFramework)

Beim Aufruf mit Argumenten als `IDictionary<string, object>` (`RunDiagnosticsQuery(..., IDictionary<string, object>)`) wurde
ein **Text**-Argument zwar mit Typ und Format des Parameters gelesen, im Wörterbuch blieb aber der Text stehen. Das Skript
deklariert die Variable typisiert (`int MinAge = Global.MinAge;`): die typisierte Übersetzung scheiterte, der dynamische
Rückfall warf zur Laufzeit „cannot convert string to int“. Jetzt steht der gelesene Wert im Wörterbuch. Betroffen waren
gespeicherte Report-Queries mit Text-Argumenten (§165) und jeder Host, der Texte über diese Überladung übergibt; die
Überladung mit `IDictionary<string, string>` war nie betroffen.

Tests: `ReportQueries.Test/ReportQueryAdministrationTest.cs`.

## 168. Erweiterungsfelder im Toolkit (Definition, Ablage, Katalog, Abfrage-Funktionen) — **additiv**

Entitäten mit einer JSON-Spalte, deren Felder jeder Mandant selbst definiert (MiniStore: Kunden). Bisher lag das komplett im
Host; jetzt liegen Modell, Prüfung, Ablage und die Abfrage-Funktionen im Toolkit. Diese Stufe bringt noch keine Oberfläche
(Editor der Definition, Werte-Maske über `DeclaredFieldsForm`) und noch keine Anbindung an Query-Designer/Autocomplete.

### 168.1 Bausteine

- **Kern** (`ITVComponents.WebCoreToolkit.ExtensionFields`):
  - `ExtensionFieldsDefinition` → Reiter → Gruppen → `ExtensionField`. Das JSON ist **dasselbe wie MiniStores
    `CustomerFieldsDefinition`**, Enums als Namen. Bestehende Definitionen gelten ohne Datenmigration.
  - `ExtensionFieldKind` / `ExtensionFieldPatternSyntax` haben dieselben Namen und Zahlenwerte wie `DeclaredFieldKind` /
    `DeclaredFieldPatternSyntax`. Neue Arten kommen an beiden Stellen ans Ende; ein Test prüft die Gleichheit.
  - `ExtensionFieldsValidator`: Feldname = Buchstabe + bis 39 Buchstaben/Ziffern/`_`, eindeutig. Auswahlen sind
    vorhanden und eindeutig, Bereiche und Muster gültig. Gegen die geltende Definition gilt: kein Feld fehlt, keine Art
    ändert sich (Felder werden nur `Retired`).
  - `ExtensionFieldPattern`: die Muster-Logik. `DeclaredFieldPattern` (Blazor.MudBlazor) delegiert dorthin, das
    Verhalten ist unverändert.
  - `ExtensionFieldValues`: Werte lesen und schreiben (flaches JSON-Objekt, Texte invariant, Mehrfachauswahl als
    JSON-Liste im Text).
- **Ablage** `IExtensionFieldDefinitionStore`:
  - Die Definition liegt als vererbbares JSON-TenantSetting unter dem Schlüssel der Registrierung.
  - Es gilt die erste Definition vom Mandanten aufwärts. Das ist ein Türstopper, auch wenn sie kaputt ist (dann gilt
    keine, mit Fehler im Log). Nicht vererbbare Zeilen von Vorfahren zählen nicht.
  - `ExtensionFieldsOptions.StopBelowTenant` (z. B. der Betreiber) beendet die Suche darunter. Der Betreiber selbst
    sieht nur seine eigene Definition.
  - Gelesen wird nach Mandanten-Id ohne den Filter des Aufrufers: Der Besitzer einer Entität kann ein anderer Mandant
    sein als der aktuelle.
  - Gespeichert wird am aktuellen Mandanten über `IScopedSettingsProvider`, nur mit dem `WritePermission` der
    Registrierung. Ohne Recht in der Registrierung ist die Definition über den Toolkit nicht änderbar.
- **Katalog** `IExtensionFieldCatalog`: liefert die registrierten Entitäten (`For(type)` findet auch Proxies) und deren
  Felder im Mandanten. Ausgemusterte Felder sind dabei und markiert; `ValueType` gibt den Lesetyp an. Grundlage für
  Designer und Autocomplete.
- **Neu im Kern-Vertrag** `ITenantSettingRows` (Configuration): rohe Setting-Zeilen nach Mandanten-Id. Wird von
  `UseTenantSettings<TContext>` (flach und Baum) mitregistriert.
- **Abfrage-Funktionen** `ITVComponents.EFRepo.ExtensionFields.ExtensionFieldFunctions`:
  - `Text`, `Number` (decimal?), `Boolean` (bool?), `Date` (DateTime?), `HasChoice` (Mehrfachauswahl) und `ValuesText`
    (alle Werte als ein Text, für die Volltextsuche; nur PostgreSQL).
  - Übersetzt für PostgreSQL (`jsonb_extract_path_text`, `pg_input_is_valid` → **PostgreSQL ≥ 16**; Spalte `jsonb`,
    `json` oder Text) und SQL Server (`ISJSON`/`JSON_VALUE`/`TRY_CONVERT`).
  - Unpassende Werte und kaputtes JSON ergeben null bzw. false statt eines Abfragefehlers. Ohne Übersetzung (InMemory)
    laufen sie im Speicher mit denselben Antworten.
  - Ein konstanter Feldname muss gültig sein, sonst wird die Übersetzung verweigert: Er steht im JSON-Pfad.
  - Auf SQL Server vergleicht `HasChoice` nach der Sortierung der Spalte (meist ohne Gross/klein).

### 168.2 Was zu tun ist (nur wer Erweiterungsfelder nutzt)

```csharp
services.AddExtensionFields(o =>
{
    o.Entity<Customer>(c => c.CustomFields, "MyApp.CustomerFields", writePermission: "MyApp.Settings.Write");
    o.StopBelowTenant = "Operator";            // optional
});

// im DbContext
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    ...
    modelBuilder.UseExtensionFieldFunctions(this);   // ändert weder Schema noch Snapshot
}

// in Abfragen
db.Customers.Where(c => ExtensionFieldFunctions.Number(c.CustomFields, "Discount") > 5
                     && ExtensionFieldFunctions.HasChoice(c.CustomFields, "Tags", "vip"));
```

Voraussetzungen: `UseTenantSettings<TContext>` (bringt `ITenantSettingRows`) und ein `IAllTenantsReader` für den Baum
(`AddExtensionFields` registriert `AddTenantHierarchy`).

Tests: `WebCoreToolkit.Tests/ExtensionFieldsTest.cs`, `EFRepo.Test/ExtensionFieldFunctionsTest.cs` (SQL-Text für beide
Anbieter; auf SQL Server zusätzlich echte Ausführung gegen LocalDB, ohne LocalDB *inconclusive*; PostgreSQL ist nur am
SQL-Text geprüft), `AdminViews.Test/ExtensionFieldKindParityTest.cs`.
