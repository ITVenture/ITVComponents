# ISSUE: `UseTenantPathPrefix()` leitet `/` auf den ersten berechtigten Mandanten um statt auf den Default-Mandanten

**Status:** umgesetzt (Leitfaden §128.1)
**Melder:** Archibald, Migration auf .NET 10 / ITVComponents 5.x (Plan `docs/Migration-NET10-Plan.md` §2.8)
**Abgespalten aus:** `ISSUE-Archibald-TenantPathPrefix-MvcMixedHost.md`, Punkt 3

## Befund

`TenantPathPrefixMiddleware.InvokeAsync` (`ITVComponents.WebCoreToolkit.Blazor/Security/TenantPathPrefixMiddleware.cs`,
Zeile 156-170, Stand `Future_10` / `4c0226f22`):

```csharp
var firstSegment = ExtractFirstSegment(path);
if (string.IsNullOrEmpty(firstSegment))
{
    // URL is "/" → redirect to default eligible scope … First eligible is the v1 choice; richer
    // default-selection can be layered on later (e.g. last-used-tenant from a user-property store).
    var defaultScope = eligible[0].ScopeName;
    …
    context.Response.Redirect($"{basePath}/{defaultScope}/", permanent: false);
    return;
}
```

Die Middleware nimmt den **ersten** berechtigten Mandanten aus `GetEligibleScopes`. Die konfigurierte
`ScopedPermissionScopeOptions.DefaultScopeExpression` wird nicht gefragt, obwohl die Middleware genau diese Options
schon in der Hand hat (`opts`).

Die XML-Doku von `UseTenantPathPrefix()` (`ITVComponents.WebCoreToolkit.Blazor/Extensions/DependencyExtensions.cs`)
verspricht etwas anderes: „the root ("/") redirects to the **user's default scope**“.

## Folge

Ein Host, der den Default-Mandanten bewusst bestimmt, landet beim Einstieg trotzdem auf einem anderen. Archibald
z.B. wählt ihn über den Claim `DefaultTenant`:

```csharp
options.DefaultScopeExpression = (c, eligibles) =>
    c.User.Claims.Where(n => n.Type == "DefaultTenant").OrderByDescending(n => n.Value).FirstOrDefault()?.Value
    ?? eligibles.FirstOrDefault()?.ScopeName;
```

Im Pfad-Modus steht danach immer ein Mandant in der URL. Die `DefaultScopeExpression` kommt im normalen Betrieb
also **nie** zum Zug, und die Reihenfolge von `GetEligibleScopes` (für den Benutzer nicht steuerbar) entscheidet,
wo er nach dem Login landet. Bei Benutzern mit mehreren Mandanten ist das ein sichtbarer Bruch zu heute.

## Vorschlag

Dieselbe Auswahl wie `ResolvingPermissionScope` (Zeile 255) verwenden:

```csharp
var defaultScope = ResolveDefaultScope(context, opts, eligible);

private string ResolveDefaultScope(HttpContext context, ScopedPermissionScopeOptions opts, ScopeInfo[] eligible)
{
    if (opts.DefaultScopeExpression != null)
    {
        var contextUser = context.RequestServices.GetService<IContextUserProvider>();
        if (contextUser == null)
        {
            logger.LogWarning("TenantPathPrefix: DefaultScopeExpression is configured, but no IContextUserProvider is registered; falling back to the first eligible scope.");
        }
        else
        {
            var wanted = opts.DefaultScopeExpression(contextUser, eligible);
            if (!string.IsNullOrEmpty(wanted) && eligible.Any(s => string.Equals(s.ScopeName, wanted, StringComparison.Ordinal)))
            {
                return wanted;
            }

            logger.LogWarning("TenantPathPrefix: DefaultScopeExpression returned '{Wanted}', which is not an eligible scope; falling back to the first eligible scope.", wanted);
        }
    }

    return eligible[0].ScopeName;
}
```

Punkte zur Prüfung:
- Im Middleware-Lauf gibt es keinen Circuit. `BlazorContextUserProvider.User` fällt ausserhalb des Circuits auf
  `HttpContext.User` zurück (PRE186), das sollte hier also tragen. Ein Test dazu wäre gut.
- Ein Rückgabewert, der nicht berechtigt ist, darf nie zum Redirect werden (sonst 404-Schleife). Daher der Abgleich
  mit `eligible` und der geloggte Rückfall.
- Exceptions aus der Expression: wie in `ResolvingPermissionScope` behandeln (loggen, Rückfall), nicht den Request
  scheitern lassen.

## Abnahme

- Benutzer mit Claim `DefaultTenant = B` und den Mandanten `A`, `B`: `/` → `/B/`.
- Ohne Claim bzw. Expression gibt `null` zurück: `/` → erster berechtigter Mandant, wie heute.
- Expression gibt einen nicht berechtigten Mandanten zurück: Rückfall auf den ersten berechtigten, eine Warnung
  im Log.
- Die XML-Doku von `UseTenantPathPrefix()` und das tatsächliche Verhalten stimmen überein.

## Umsetzung

Wie vorgeschlagen, mit zwei Abweichungen:
- Der Abgleich mit den berechtigten Mandanten ignoriert Gross-/Kleinschreibung (wie die Scope-Auflösung), umgeleitet
  wird auf die Schreibweise des Mandanten. Ein Claim `bkb` führt also auf `/BKB/` und nicht in einen 404.
- Die mitgelieferte Vorgabe-Expression (`ScopedPermissionScopeOptions.FirstEligibleScope`) wird erkannt und braucht
  keinen `IContextUserProvider`; sonst stünde bei jedem `/` ohne Context-User eine Warnung im Log.

Eine werfende Expression wird jetzt auch in `ResolvingPermissionScope` abgefangen (Fehler im Log, Rückfall auf den
ersten), dort scheiterte bisher die Anfrage. Doku von `UseTenantPathPrefix()` angepasst. Tests in
`TenantPathPrefixMiddlewareTests` (Claim, Schreibweise, kein Claim, nicht berechtigt, Exception, ohne Context-User,
Vorgabe-Expression).
