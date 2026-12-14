# EntityChangeSignal: Topics greifen nicht bei Kontexten aus der Plugin-Fabrik

**Von:** MiniStore, beim Nachziehen von Leitfaden §153 (5.0.0-PRE302)
**Betrifft:** `ITVComponents.WebCoreToolkit.EntityFramework/Caching/EntityChangeSignal.cs` (`BuildMap`), damit auch
`AddNavigationCounterRefresh<TContext>` und jeder andere Verbraucher von `IEntityChangeSignal<TContext>`

## Befund

`EntityChangeSignal<TContext>.BuildMap` holt das EF-Modell so:

```csharp
using var scope = scopeFactory.CreateScope();
if (scope.ServiceProvider.GetService(typeof(TContext)) is DbContext ctx) { ... ctx.Model.GetEntityTypes() ... }
else LogEnvironment.LogEvent($"EntityChangeSignal could not resolve {typeof(TContext)} to build its table-map.", LogSeverity.Report);
```

In MiniStore kommen die Fachkontexte (`CustomersDbContext`, `CatalogDbContext`, `SalesDbContext`) **nicht aus der DI**,
sondern aus der Plugin-Fabrik (`WebPlugins`-Zeile, `IFreshInjectablePlugin<T>`). Der Schreib-Verfolger hängt trotzdem
daran (`AddEntityWriteTrackerInterceptor(services)` in `OnConfiguring`) und meldet die Tabellen samt Mandanten korrekt.
Nur die Zuordnung Tabelle → Topic bleibt **leer**, weil `GetService(typeof(TContext))` `null` liefert. Folge:

- `services.Configure<EntitySignalOptions<CustomersDbContext>>(o => o.Add("Bookings", typeof(Appointment)))` und
  `AddNavigationCounterRefresh<CustomersDbContext>("Bookings", ...)` lösen **nie** aus.
- Die einzige Spur ist eine Meldung der Stufe `Report`, die beim ersten Zugriff auf die Zuordnung entsteht. Sie liegt
  weit weg von der Stelle, an der man das Problem bemerkt (eine Zahl, die nicht nachzieht).
- `Lazy<TableTopicMap>` merkt sich die leere Zuordnung für die ganze Laufzeit des Prozesses.

MiniStore umgeht das im Moment mit einem eigenen Hosted Service, der direkt
`IEntityWriteTracker<CustomersDbContext>.PartitionedTablesWritten` abonniert und den Tabellennamen `Appointments` fest
vergleicht (`src/MiniStore.Web/Services/Calendar/BookingCounterRefresh.cs`). Das funktioniert, verliert aber die
Zuordnung über Typen und `EntitySignalOptions`.

## Vorschlag

1. **Modell von der Schreibstelle nehmen:** Der Interceptor hat den schreibenden Kontext in der Hand. Er könnte dem
   Tracker bzw. dem Signal beim ersten Schreiben das `IModel` mitgeben, oder `TableWrite` trägt die CLR-Typen der
   geschriebenen Entitäten. Das Signal ordnet dann über die Typen zu und braucht keinen Kontext aus der DI. Das wäre
   auch robuster gegenüber Kontexten, deren Konstruktion einen Benutzer oder Mandanten braucht.
2. **Alternativ eine Modellquelle als Option:** z.B. `EntitySignalOptions<TContext>.UseModel(Func<IServiceProvider, IModel>)`.
   Der Host liefert das Modell dann selbst (bei MiniStore etwa über den Entwurfszeit-Konstruktor, der keine
   Verbindung braucht).
3. **Leere Zuordnung nicht cachen:** Wenn der Kontext nicht auflösbar war, beim nächsten Schreiben erneut versuchen.
   Konfigurierte Topics ohne eine einzige gefundene Tabelle mit `Warning` statt `Report` melden, und zwar mit den
   Topic-Namen, damit man die Ursache am Log erkennt.

## Abnahme

- Ein Kontext, der nur über die Plugin-Fabrik entsteht und den Write-Tracker-Interceptor hat, löst mit
  `EntitySignalOptions<TContext>` + `AddNavigationCounterRefresh<TContext>` mandantenbezogen aus.
- Ein Test dafür, analog zu `WritePartitionTrackingTests`, mit einem Kontext, der **nicht** in der DI registriert ist.
- Leitfaden §153.3 ergänzt um die Voraussetzung bzw. den Weg für solche Kontexte.

Danach stellt MiniStore `BookingCounterRefresh` auf `AddNavigationCounterRefresh<CustomersDbContext>` um.
