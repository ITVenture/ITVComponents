# ISSUE: Markdown ausserhalb der Hilfe – Bild-Ablage je Feld und eine allgemeine Anzeige

**Status:** behoben (Leitfaden §142/§143, Version folgt) · **Datum:** 2026-12-08 · **Version:** 5.0.0-PRE292 ·
**Quelle:** MiniStore, Notizen an Kunde, Lieferant und Aktion, Beschreibung von Dienstleistungen für die Online-Buchung

## Worum es geht

MiniStore stellt mehrzeilige Notizen auf den `MarkdownEditor` um (`ITVComponents.WebCoreToolkit.Blazor.MudBlazor`,
`SharedComponents`). Der Editor passt gut. Zwei Dinge fehlen aber, sobald Markdown ausserhalb des Hilfesystems
benutzt wird.

## Befund 1: Die Bild-Ablage ist eine für die ganze Anwendung

`MarkdownEditor` holt seinen `IMarkdownResourcePicker` aus der DI (`Services.GetService<IMarkdownResourcePicker>()`).
Es gibt genau einen, und mit den HelpViews ist das die Ressourcen-Bibliothek der Hilfe. Man kann ihn nur abschalten
(`AllowResourcePicker = false`), aber nicht je Feld einen anderen mitgeben.

**Was wir brauchen:** Bilder, die an einem Datensatz hängen. Ein Ladeinhaber soll an einem Kunden ein Foto anheften
können (Haarfarbe, Brillengestell, Skizze). Diese Bilder gehören dem Kunden und dem Mandanten, nicht der
Hilfe-Bibliothek. Sie dürfen nur sehen, wer den Kunden sieht, und gehen mit ihm weg, wenn er gelöscht wird.

**Vorschlag:**

1. Parameter `[Parameter] public IMarkdownResourcePicker? ResourcePicker { get; set; }` am `MarkdownEditor`. Gesetzt
   hat er Vorrang vor der DI, ungesetzt bleibt alles wie heute.
2. Optional: Eine schlüsselbasierte Auswahl wie bei den Plugins wäre genauso gut, etwa ein Parameter
   `ResourcePickerKey`, aufgelöst über `IServiceProvider.GetKeyedService<IMarkdownResourcePicker>(key)`. Damit könnte
   die Anwendung mehrere Ablagen registrieren (`"customer"`, `"offering"`).
3. Der Picker braucht dann seinen **Bezug**, etwa „Kunde 42“. Mit Variante 1 trägt ihn die Instanz, die der Host
   baut. Mit Variante 2 bräuchte der Editor einen weiteren Parameter (`ResourceContext`, ein `string`), den er bei
   `PickAsync`/`UploadAsync`/`CanPickAsync` mitgibt.

Die Ablage selbst bauen wir in MiniStore. Gebraucht wird vom Toolkit nur die Möglichkeit, sie je Feld anzugeben.
Hilfreich wäre ein Beispiel bzw. eine kleine Basisklasse für eine datensatzgebundene Ablage (Hochladen in eine
Tabelle, anonymer bzw. berechtigter Abruf über eine Route, `UrlPrefixes` für die Anzeige).

## Befund 2: Es gibt keine allgemeine Anzeige für Markdown

Gerendert wird Markdown heute nur im Hilfesystem: `HelpContentRenderer` in den AdminViews (Markdig mit
`UseAdvancedExtensions().DisableHtml()`, dazu `resource:`- und `module:`-Verweise der Hilfe). Wer Markdown anderswo
anzeigen will, braucht eine eigene Kopie samt Markdig-Verweis und muss die Sicherheitsfrage (kein rohes HTML über
`MarkupString`) selbst richtig beantworten.

**Wo wir es brauchen:**

- die Beschreibung einer Dienstleistung, angezeigt dem **anonymen** Kunden in der Online-Buchung;
- später die Kundennotiz an der Kasse, schreibgeschützt;
- Bilder aus der Ablage von Befund 1 müssen dabei über dieselben Schema-Präfixe aufgelöst werden wie im Editor.

**Vorschlag:** Eine Komponente in der Basis, z.B. `MarkdownView`, und ein Dienst darunter:

| Parameter | Bedeutung |
|---|---|
| `Value` | das Markdown |
| `ResourcePicker` bzw. `ResourcePickerKey` | wie in Befund 1; für die `UrlPrefixes` der Bilder |
| `AllowImages` | Bilder einbetten oder nur als Verweis zeigen (in der Online-Buchung vielleicht nur Bilder der Ablage, keine fremden Adressen) |
| `AllowLinks` / `ExternalLinksTarget` | Verweise anklickbar, externe mit `rel="noopener noreferrer"` und `target="_blank"` |
| `Extensions` | Auswahl der Markdig-Erweiterungen (Tabellen, Aufgabenlisten …) |
| `Class` / `Typo` | Einbettung ins Layout, ohne eigene CSS-Kopie je Anwendung |

Rohes HTML bleibt **immer** abgeschaltet. Das ist der eigentliche Grund für eine gemeinsame Komponente. Der
`HelpContentRenderer` könnte darauf aufsetzen und nur die hilfe-eigenen Verweise (`module:`) ergänzen.

## Umgehung in MiniStore

Bis dahin:

- Der Editor läuft mit `AllowResourcePicker = false`. Bilder gibt es an Kunden noch nicht.
- Eine Anzeige brauchen wir erst mit der Online-Buchung. Bis dahin sind die Notizen nur im eigenen Dialog sichtbar,
  also im Editor.

## Auflösung

- **Befund 1:** `MarkdownEditor.ResourcePicker` (Vorrang vor der DI). Für Bilder am Datensatz gibt es statt einer
  eigenen Basisklasse `FileHandlerMarkdownResourcePicker`: Die Ablage ist ein FileHandler der Datei-Schnittstelle
  (Modul, Zweck, Bezug als Upload-Hint je Feld). Rechte je Zweck, Freigaben über den `AssetKey`, `UploadOptions` und
  das Aufräumen liegen damit im Handler, den MiniStore baut. Im Text steht `file:{Modul}/{Zweck}/{Identifier}`, das
  Token entsteht erst beim Anzeigen. Der Handler meldet den Identifier mit `FileOperationResult.Stored(id)`
  (Leitfaden §143).
- **Befund 2:** `MarkdownView` mit `IMarkdownRenderer` in der Basis. Rohes HTML ist aus, Adressen laufen über eine
  Liste erlaubter Schemata (auch `javascript:` in Autolinks), es gibt keine `{…}`-Attribute, Einbettungen nur auf
  Wunsch. Die Hilfe baut darauf auf (§143).
- **Nebenbefund Datei-Schnittstelle (§142):** Für anonyme Zugriffe gibt es nur noch `/AnonymousFile/`, mit
  `[AllowAnonymous]` und `LegalAnonymousReasons`. Der Handler bekommt den Zweck (`FileAccessContext`), und `/File/`
  nimmt nur noch verschlüsselte Tokens. Für die Online-Buchung heißt das: Bilder der Dienstleistung über eine
  Freigabe, die nur den Bild-Zweck gewährt. Die Seite läuft unter dem Asset-Segment, die Bilder kommen über `/File/`.
- **Umgehung entfernen:** `AllowResourcePicker = false` an den Notizfeldern durch einen
  `FileHandlerMarkdownResourcePicker` ersetzen, sobald der Kunden-Bild-Handler steht.
