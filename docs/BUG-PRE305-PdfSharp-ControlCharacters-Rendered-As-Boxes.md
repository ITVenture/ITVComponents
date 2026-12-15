# BUG PRE305: PdfSharp – Tabulatoren und andere Steuerzeichen erscheinen als Kästchen

**Status:** behoben (2026-12-15) · **Datum:** 2026-12-15 · **Betrifft:** nur `ITVComponents.SimpleReporting.PdfSharp` (nicht das iTextSharp-Original) ·
**Quelle:** Testprogramm `cpsscripts\PdfSharpTest`, Fall `RRS1_CapabilityList` (ReportRenderScript1, Deckblatt) ·
**Gleicher Fehler in Legacy4.x:** `C:\dv\ITVComponents\docs\BUG-1.3.73-PdfSharp-ControlCharacters-Rendered-As-Boxes.md`

## Symptom

ReportRenderScript1 schreibt das Deckblatt mit einem mehrzeiligen Verbatim-String. Dessen Leerzeilen sind im Script
eingerückt und enthalten deshalb je zwei Tabulatoren:

```javascript
tmpRect = Pdf.WriteText(String.Format(@"POA: CH.21G.0012
→→
→→
→→
Date of Last Modification: {0:dd MMM yyyy HH:mm:ss}
...", DateTime.Now), "Arial", 14F, FontStyle.Regular, rect, StringAlignment.Center, StringAlignment.Near);
```

(`→` = `\t`)

PdfSharp-Ausgabe:

```
POA: CH.21G.0012
□□
□□
□□
Date of Last Modification: 15 Dez. 2026 15:47:57
```

Das iTextSharp-Original zeigt an diesen Stellen nur Leerzeilen. Solche Strings sind in den CPS-Scripts häufig, weil
mehrzeilige Texte mit der Script-Einrückung im Quelltext stehen. Auch Daten aus ERP- oder DB-Feldern können Tabs
enthalten.

## Ursache

Die Textausgabe zerlegt den Text nur an Zeilenumbrüchen und Leerzeichen. Alle anderen Steuerzeichen gehen unverändert
an `XGraphics.DrawString`. Der Font hat dafür kein Glyph, deshalb wird `.notdef` gezeichnet, also ein Kästchen.

| Stelle | Was passiert |
|---|---|
| `ITVComponents.SimpleReporting/Helpers/TextLayout.cs`, Z. 27 (`WrapLines`) | ersetzt nur `"\r\n"` → `"\n"`, trennt an `'\n'` und `' '`. `\t`, ein einzelnes `\r`, `\f`, `\v` usw. bleiben im Text |
| `ITVComponents.SimpleReporting.PdfSharp/PdfDocumentGenerator.cs`, Z. 401–403 | zeichnet die Zeilen aus `WrapLines` mit `gfx.DrawString` |
| ebenda, Z. 415 (rotierter Text) | zeichnet `text.TextValue` **ganz ohne** Aufbereitung, also auch mit Zeilenumbrüchen und Tabs |

Auch die Messung (`MeasureText` bzw. die Breitenberechnung in `WrapLines`) misst die Steuerzeichen mit der Breite des
`.notdef`-Glyphs. Der Umbruch kann deshalb leicht anders ausfallen als im Original.

## Vorschlag

Den Text **an einer Stelle** normalisieren, bevor gemessen und gezeichnet wird, also am Anfang von `TextLayout.WrapLines`.
Der rotierte Pfad und die Messung sollten dieselbe Funktion verwenden:

- `"\r\n"` und ein einzelnes `"\r"` → `"\n"`
- `'\t'` **entfernen**, wie im Original (siehe unten). Nicht durch ein Leerzeichen ersetzen, sonst ändern sich Breite und Umbruch.
- übrige Zeichen `< 0x20` (ausser `\n`) und `0x7F` entfernen
- Zeilen, die danach nur aus Leerzeichen bestehen, bleiben als Leerzeile erhalten

Befund iText (aus dem Content-Stream von `RRS1_CapabilityList.pdf`, Seite 1): Tabs werden **ersatzlos entfernt**. Im
Stream steht kein `0x09`, die Tab-Zeilen sind leere Ausgaben (`()Tj`, zentriert). Leerzeichen bleiben erhalten, auch
doppelte (`Date of Revision:  15 Dez …`).

## Test

- `ITVComponents.SimpleReporting.PdfSharp.Test`: `WriteText` mit `"A\n\t\t\nB\tC\rD"`.
  - Im Content-Stream kommt kein `.notdef`-Glyph bzw. kein Zeichen `0x09` vor.
  - Es entstehen 4 Zeilen (`A`, leer, `BC`, `D`).
  - Dasselbe mit Rotation ≠ 0.
- `TextLayout.WrapLines` direkt: Tabs und `\r` werden normalisiert, die Breitenmessung erhält keine Steuerzeichen.
- Gegenprobe: `cpsscripts\PdfSharpTest` laufen lassen und die erste Seite von `output\net10\RRS1_CapabilityList.pdf`
  ansehen.
