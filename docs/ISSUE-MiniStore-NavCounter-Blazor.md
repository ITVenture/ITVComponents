# ISSUE (MiniStore): Zähler am Menüeintrag in Blazor aktualisieren

## Ausgangslage

Die Zahl am Menüeintrag funktioniert in Blazor **einmalig**: `DbNavigationBuilder.SelectNavigation` sucht je Eintrag
die Diagnose-Abfrage `counter4{Url mit "/" → "_"}` (dem Mandanten zugeordnet, Recht des Benutzers), führt sie aus und
schreibt die erste Zeile nach `NavigationMenu.CounterVal`. MiniStore zeichnet das in seiner eigenen `NavMenuItem`
(Badge). In MiniStore verifiziert mit `counter4_Calendar_Bookings` (Liste „Neue Buchungen“, Kontext
`CustomersContext`).

**Was fehlt, ist die Aktualisierung.** In der MVC-Fassung gibt es sie:

- `GlobalNotificationHub` (`ITVComponents.WebCoreToolkit.Net.TelerikUi.AdminViews/Hubs`, gemappt auf
  `/{permissionScope}/Util/GlobalNotificationHub`), Gruppen je Mandant und je `Mandant.Rolle`.
- `services.NotifyDataChangeAsync(entryPoint, tenantName, roleName | requiredPermissions, targetGrid)`
  (`…TelerikUi.AdminViews/Extensions/ServicesExtensions.cs`) schickt Topic `ModuleData` mit der Url des Moduls.
- `Notifications.js` → `ModuleData`: ist der Benutzer **nicht** auf dem Modul, holt es
  `~/Diagnostics/counter4_<url>` und feuert `NavCounter`; ist er darauf, `ListUpdate4<listName>`.

In Blazor gibt es dafür nichts:

1. Kein Gegenstück zu `NotifyDataChangeAsync` / `ModuleData` (der Hub hängt am Telerik-WebPart).
2. `Navigator` baut den Baum je Circuit einmal und erneuert ihn nur, wenn `IEntityChangeSignal` das Topic
   `Navigation` meldet (`IsStale`). Eine Anwendung, die ihr Menü neu holt (`navigator.SiteNavigation`), bekommt den
   **gecachten** Baum mit der alten Zahl. Es gibt keinen Weg, nur die Zähler neu zu rechnen.

Folge in MiniStore: Eine Online-Buchung eines anonymen Kunden erhöht die Zahl bei niemandem, der die Seite offen hat.
Auch „Alle geprüft“ auf der Liste selbst lässt die Zahl stehen bis zum Neuladen.

## Gewünscht

### A. Zähler neu rechnen, ohne den Baum neu zu bauen

Am `INavigator` etwa `bool RefreshCounters(string moduleUrl = null)`: führt für die (oder alle) Einträge mit Zähler die
`counter4…`-Abfrage erneut aus, setzt `CounterVal` (auch auf leer, wenn keine Zeile mehr kommt), rechnet das „...“ der
Eltern neu (heute in `CleanUp`, das nur leere Werte setzt, nie zurücksetzt) und meldet, ob sich etwas geändert hat. Die
Zuordnung Eintrag → Abfrage sollte beim Bau gemerkt werden, damit beim Nachrechnen nicht wieder je Eintrag
`TenantDiagnosticsQueries` gesucht wird.

Dazu ein Ereignis am Navigator oder ein Blazor-Baustein (analog `EntityChangeRefresher`), damit die Menü-Komponente des
Hosts nur neu zeichnet.

### B. Auslöser in Blazor

Zwei Wege, gern beide:

1. **Ausdrücklich**, Gegenstück zu `NotifyDataChangeAsync`: `services.NotifyModuleDataChanged(moduleUrl, tenantName,
   requiredPermissions)` (Name frei). Ein Singleton-Broker im Prozess verteilt an die Circuits des Mandanten, die das
   Recht haben. Jeder betroffene Circuit ruft A für dieses Modul. Kein SignalR-Hub nötig, die Circuits laufen im
   selben Prozess. Grenze wie bei `IEntityChangeSignal`: nur innerhalb einer Instanz; für mehrere Instanzen wäre ein
   Backplane-Adapter die Erweiterung.
2. **Deklarativ über die bestehenden Change-Signale**: In `EntitySignalOptions<TContext>` ein Topic mit Entitäten,
   dazu eine Zuordnung Topic → Modul-Url(s) (z.B. `options.Add("Appointments", typeof(Appointment)).RefreshesCounter("/Calendar/Bookings")`).
   Ein Schreibvorgang auf `Appointments` in `CustomersDbContext` stösst dann A für `/Calendar/Bookings` an, ohne dass
   die Anwendung an jeder Schreibstelle etwas aufruft. Der anonyme Buchungsvorgang schreibt über denselben Kontext,
   würde also mitzählen.

Weg 2 löst den MiniStore-Fall ohne Code an den Schreibstellen. Weg 1 ist die Parität zu MVC (auch das
`ListUpdate4<listName>`-Gegenstück für „Liste auf der offenen Seite neu laden“ wäre dort nützlich: MiniStores Liste
„Neue Buchungen“ könnte sich dann selbst aktualisieren).

### Zu beachten

- **Mandant:** ein Signal aus Mandant A darf in Circuits von Mandant B keine Abfrage auslösen (oder nur eine billige
  Prüfung). Das `IEntityChangeSignal` ist ein Singleton über alle Circuits.
- **Last:** viele offene Circuits × eine Abfrage je Schreibvorgang. Entprellen (z.B. höchstens einmal je Sekunde und
  Circuit) wäre sinnvoll.
- **Fehler** beim Nachrechnen dürfen das Menü nicht brechen: protokollieren (`LogEnvironment`/`ILogger` mit Exception),
  alte Zahl behalten. Heute bricht eine Ausnahme in der Zählabfrage vermutlich den ganzen Menübau (kein `try` um
  `RunDiagnosticsQuery` in `DbNavigationBuilder.SelectNavigation`); bitte dort ebenfalls absichern und loggen.
- `ContextForDiagnosticsQuery` liefert `null`, wenn keine Factory passt oder das Recht fehlt; `DbNavigationBuilder`
  ruft darauf ohne Prüfung `ctx.RunDiagnosticsQuery` (`using var ctx = …`). Bitte mit Log-Eintrag abfangen.

## Leitfaden

Bitte im Leitfaden beschreiben: Namensregel `counter4{Url}`, dass die erste Zeile die Zahl ist und keine Zeile „keine
Zahl“ heisst, dass `CounterVal` nur gesetzt, nicht gezeichnet wird (die Menü-Komponente des Hosts muss es anzeigen),
und den Aktualisierungsweg aus A/B.

## MiniStore-Seite (nach Umsetzung)

`NavMenu.razor` hängt sich an das Ereignis aus A und zeichnet neu; die Entität `Appointment` kommt über Weg 2 in ein
Topic, oder `BookingReviewService`/`OnlineBookingService` rufen Weg 1 nach dem Speichern.
