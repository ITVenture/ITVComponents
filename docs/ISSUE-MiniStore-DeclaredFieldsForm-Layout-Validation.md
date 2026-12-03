# ISSUE: `DeclaredFieldsForm` um Breite, Prüfregeln, Feldarten und Mehrfachauswahl erweitern

**Status:** umgesetzt (Leitfaden §129) · **Datum:** 2026-12-02 · **Version:** 5.0.0-PRE287 ·
**Quelle:** MiniStore, benutzerdefinierte Felder im Kundenstamm (`docs/Plan-Kunden-und-Kalender.md` dort, §3)

## Worum es geht

MiniStore bekommt einen Kundenstamm, bei dem der Ladeninhaber eigene Felder in Reitern und Gruppen
anlegt. Die Werte liegen als JSON am Kunden. Gezeichnet werden sollen die Felder mit `DeclaredFieldsForm`
(`ITVComponents.WebCoreToolkit.Blazor.MudBlazor/SharedComponents`). Der Baustein passt im Kern genau: Er
liefert invariante Werte (`TryGetInvariantResult`), übersetzt Kultur-JSON und prüft Pflichtfelder.
Dieselbe Komponente benutzen schon die Zusatzangaben (`CustomCompanyInfoTabs`), die Workflow-Aufgaben
(`UserTaskFieldsForm`) und die Geräte-Einstellungen des Agenten (`SettingFieldProjection`).

Reiter, Gruppen und den Editor für die Definitionen baut MiniStore selbst. Das ist eine dünne Hülle um
mehrere `DeclaredFieldsForm`. Was sich **nicht** von aussen ergänzen lässt, weil es im Zeichnen der
Komponente liegt, sind die folgenden vier Punkte.

## Was fehlt

| # | Lücke | Stelle |
|---|---|---|
| 1 | **Breite je Feld.** Jedes Feld steht fest in `MudItem xs="12" sm="6"`, nur Mehrzeilig und Datum+Zeit in `12`. Ein Feld „PLZ“ neben „Ort“ oder ein schmales Zahlenfeld lässt sich nicht ausdrücken. | `DeclaredFieldsForm.razor:16–21` |
| 2 | **Prüfregeln über „Pflicht“ hinaus.** Es gibt nur `Required` (`:284`). Es fehlen Maximallänge (Text), Min/Max (Zahl, Datum) und ein Muster (Regex) mit eigener Meldung. Ohne Maximallänge landet beliebig langer Text im JSON. | `DeclaredField.cs`, Prüfung `DeclaredFieldsForm.razor:273–295` |
| 3 | **Feldarten E-Mail, Telefon, URL.** Heute ist das ein Text ohne Prüfung und ohne passende Tastatur am Telefon (`InputType`). | `DeclaredFieldKind` |
| 4 | **Mehrfachauswahl.** `Choice` ist ein einzelnes `MudSelect T="string"`. | `DeclaredFieldsForm.razor:79–88` |

## Vorschlag

Alles **optional mit Vorgabe = heutiges Verhalten**, damit die drei bestehenden Nutzer unverändert laufen.

```csharp
public class DeclaredField
{
    // bestehend …
    public int? ColumnSpan { get; set; }          // 1–12 ab sm; null = heutige Regel
    public int? MaxLength { get; set; }           // Text, Mehrzeilig, E-Mail, Telefon, URL
    public decimal? Min { get; set; }             // Zahl
    public decimal? Max { get; set; }
    public DateTime? MinDate { get; set; }        // Datum, Datum+Zeit
    public DateTime? MaxDate { get; set; }
    public string? Pattern { get; set; }          // Regex, gegen den invarianten Wert
    public string? PatternMessage { get; set; }   // Klartext oder Kultur-JSON
}

public enum DeclaredFieldKind
{
    Text, MultilineText, Number, Boolean, Date, Choice, DateTime,
    Email, Phone, Url, MultiChoice      // NEU, nur hinten anhängen
}
```

- **Neue Feldarten nur hinten anhängen.** `SettingDescriptor` (`ITVComponents.AgentServices.Abstractions`,
  Zeile 7) hält ausdrücklich dieselbe Reihenfolge, und der Agent schickt die Art als Zahl. Ob der Agent die
  neuen Arten überhaupt anbieten soll, ist eine eigene Frage. Er muss sie aber zumindest nicht falsch
  deuten.
- **`MultiChoice` invariant:** Vorschlag ist eine JSON-Liste als Text (`["a","b"]`), denn
  `TryGetInvariantResult` liefert `string?`. Ein Trennzeichen geht nicht, weil es in einem Wert vorkommen
  kann. In `TryGetResult` als `IReadOnlyList<string>`.
- **Meldungen:** Die Prüfung sammelt wie heute alle Fehler. Längen- und Bereichsfehler bekommen eigene
  Textparameter (wie `RequiredFieldMessage`) oder Kultur-JSON am Feld. Am Feld selbst zeigt MudBlazor die
  Meldung über `Error`/`ErrorText`.
- **`Pattern` prüft den invarianten Wert**, nicht den angezeigten. Sonst passt ein Muster für `1.5` in de-CH
  und nicht in de-DE.
- Die Übersetzung von `CustomInfoField`/`UserTaskField` in `DeclaredField` darf die neuen Eigenschaften
  vorerst leer lassen. Ob sie dort durchgereicht werden, entscheidet das Toolkit.

## Umgehung bis dahin

MiniStore kann Länge, Bereich und Muster nach `TryGetInvariantResult` selbst prüfen und eine Meldung über
dem Formular zeigen. Was fehlt, ist die Markierung am Feld. Breite, Feldarten und Mehrfachauswahl gehen
ohne die Erweiterung gar nicht. Etappe „eigene Felder“ startet deshalb mit den heutigen Arten.

## Nicht Teil dieses Issues

- Reiter und Gruppen. Das baut MiniStore als Hülle. Bewährt sie sich, folgt vielleicht ein Vorschlag
  `DeclaredFieldsTabs`.
- Ein Editor für Felddefinitionen. Er ist ebenfalls erst bei MiniStore. Die Workflow-Aufgaben könnten ihn
  später brauchen.

## Umsetzung

Umgesetzt wie vorgeschlagen, mit diesen Abweichungen und Ergänzungen (Einzelheiten in
`docs/Migration-Future_10-MLM.md` §129):

- **Muster in zwei Schreibweisen.** Regex ist für Ladeninhaber kaum zu schreiben. Neu `PatternSyntax` mit Vorgabe
  `Wildcard`: `*` beliebig viele Zeichen, `?` genau eines, `#` Ziffer, `@` Buchstabe (auch Umlaute) oder Ziffer,
  `\` macht das nächste Zeichen wörtlich. Eine Verdopplung als Escape wurde verworfen, weil dann `####` (vier Ziffern)
  nicht ausdrückbar wäre. `Regex` bleibt für Fortgeschrittene. Beide passen auf den ganzen Wert.
- **Ungültiges Regex:** Das Feld wird als fehlerhaft markiert (`InvalidRuleMessage`) und einmal als Fehler
  protokolliert. Ein Zeitlimit (250 ms) schützt den Server vor katastrophalem Backtracking. Für den Editor prüft
  `DeclaredFieldPattern.TryCreate` ein Muster schon beim Erfassen.
- **Min/Max** gehen nicht an den Regler, weil er Werte ausserhalb still auf den Rand setzen würde. Die Prüfung meldet sie.
- **Meldungen** als Textparameter an der Maske (`InvalidFieldMessage`, `TooLongMessage`, `BelowMinimumMessage`,
  `AboveMaximumMessage`, `InvalidFormatMessage`, `InvalidRuleMessage`). Der Grund steht am Feld (`Error`/`ErrorText`).
- **`MultiChoice`** invariant als JSON-Liste mit rohen Umlauten. Eine frühere Einfachauswahl wird als Liste mit einem
  Wert gelesen.
- **`SettingKind`** des Agenten bleibt unverändert. Er kennt die neuen Arten nicht und deutet keine falsch.
