# Json 02: Ausgabe für Fremdsysteme – Escaping von Nicht-ASCII-Zeichen und Zeilenumbruch

**Typ:** Verbesserung (Kompatibilität mit 4.x-Ausgabe)
**Status:** Umgesetzt (siehe Abschnitt „Umsetzung")

**Betrifft:**
- `ITVComponents\Json\Strategy\Impl\DefaultJsonStrategy.cs`: `BuildSerializerOptions`, `BuildEnvelopeSerializerOptions`
  (kein `Encoder` gesetzt), `WriteObject`-Überladungen
- `ITVComponents\Json\JsonHelper.cs`: `WriteObject` (keine Überladung mit `TextWriter` mehr)

**Anlass:** Port der SSV-TaskScheduler-Plugins auf 5.x (Branch `net10_dev`). Zwei Plugins schreiben mit
`JsonHelper.ToJson(…, SerializationTypingMode.StaticTyping)` Dateien, die von Fremdsystemen gelesen werden:
- `EbmDeliver` (`EbmJsonDeliverWorker`): Begleitdatei zur Beilage für das E-Banking-System. Der Writer setzt
  ausdrücklich `NewLine = "\n"` und UTF-8 ohne BOM. Unter 4.x hat Newtonsoft über `JsonHelper.WriteObject(value, TextWriter)`
  den `NewLine` des Writers übernommen.
- `FilmWorkFlow` (`PrefetchIndexDataWorker` → `FilmMatcher`): `appLoadableIndex` wird 1:1 als Indexdatei für den
  OnDemand-Loader abgelegt.

## Ist-Zustand

Die Optionen in `DefaultJsonStrategy` setzen keinen `Encoder`. System.Text.Json nimmt dann `JavaScriptEncoder.Default`:
- Alles ausserhalb von Basic Latin wird escaped: `Beilage Rückzahlung` → `"Beilage R\u00FCckzahlung"`.
- HTML-kritische Zeichen ebenfalls: `&` → `\u0026`, `<`/`>` → `\u003C`/`\u003E`, `'` → `\u0027`.

Newtonsoft hat diese Zeichen unter 4.x roh geschrieben.

Für Zeilenumbrüche nimmt `WriteIndented` immer `Environment.NewLine` (unter Windows `\r\n`). Über `JsonHelper` lässt
sich das ohne eigene `JsonSerializerOptions` nicht steuern, und eine `WriteObject`-Überladung mit `TextWriter` gibt es
nicht mehr.

## Risiko für den Betrieb

Formal ist beides gültiges JSON, ein konformer Parser liest es gleich. Riskant wird es bei Empfängern, die
- nicht vollständig JSON-konform parsen (eigene Parser, Zeilen- oder Textvergleiche, Weiterverarbeitung als Text), oder
- auf `\n` angewiesen sind. Der ausdrückliche `NewLine = "\n"` im EBM-Writer deutet darauf hin, dass das schon einmal
  ein Thema war.

Mit Testdaten fällt das kaum auf, solange keine Umlaute oder `&` vorkommen. Im Betrieb kommt beides in Titeln und
Indexwerten regelmässig vor.

## Vorschlag

1. **Encoder:** In den Standardoptionen `JavaScriptEncoder.Create(UnicodeRanges.All)` setzen. Umlaute und andere
   Nicht-ASCII-Zeichen bleiben dann roh, HTML-kritische Zeichen werden weiter escaped. Das ist sicher für JSON in HTML
   und kommt der 4.x-Ausgabe für Text nahe. `UnsafeRelaxedJsonEscaping` ist bewusst **nicht** vorgeschlagen.
2. **Zeilenumbruch:** Eine Überladung `JsonHelper.WriteObject<T>(T value, SerializationTypingMode typingMode, TextWriter writer, …)`,
   die `writer.NewLine` in `JsonSerializerOptions.NewLine` übernimmt (wie 4.x). Alternativ ein optionaler Parameter
   `newLine` an `ToJson`/`WriteObject`.

## Offene Entscheide

- Gilt der Encoder für alle Modi (auch `EnvelopePolymorphism` und IPC) oder nur für `StaticTyping`? Für IPC spielt es
  keine Rolle. Einheitlich ist einfacher.
- Reicht Punkt 1 ohne Punkt 2? Das hängt davon ab, ob das E-Banking-System `\r\n` akzeptiert. Das wird beim
  Konsumenten geklärt.

## Umsetzung

Entschieden: beide Punkte, der Encoder einheitlich für alle Modi.

1. **Encoder:** `DefaultJsonStrategy` setzt in `BuildSerializerOptions` und `BuildEnvelopeSerializerOptions`
   `Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)`. Das gilt für `StaticTyping`, `NativePolymorphism`,
   `EnvelopePolymorphism` und damit auch für IPC. Nicht-ASCII-Zeichen werden roh geschrieben, `&`, `<`, `>`, `'` und `"`
   bleiben escaped. Eigene `JsonSerializerOptions`, die der Aufrufer übergibt, sind nicht betroffen.
2. **Zeilenumbruch:** Neu gibt es `JsonHelper.WriteObject<T>(T value, SerializationTypingMode typingMode, TextWriter writer,
   bool preserveReferences = false, bool useCamelCase = false, string strategy = null)` sowie die passende Methode in
   `IJsonStrategy`.
   - `DefaultJsonStrategy` übernimmt `writer.NewLine` in `JsonSerializerOptions.NewLine`. Erlaubt sind nur `"\n"` und
     `"\r\n"`. Bei jedem anderen Wert kommt eine `NotSupportedException`, bevor etwas in den Writer geschrieben wird.
   - `NewtonsoftStrategy` serialisiert direkt in den Writer, dessen `NewLine` gilt also wie unter 4.x.
   - Der Writer wird weder geflusht noch geschlossen.

Port im EBM-Writer: `JsonHelper.WriteObject(value, SerializationTypingMode.StaticTyping, writer)` mit dem bestehenden
Writer (`NewLine = "\n"`, UTF-8 ohne BOM).

Tests: `ITVComponents.Tests/JsonOutputFormatTests.cs`.
