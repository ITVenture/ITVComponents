# BUG PRE304: PdfSharp – das Wasserzeichen-Overlay überdeckt den Seiteninhalt

**Status:** behoben (2026-12-15) · **Datum:** 2026-12-15 · **Betrifft:** nur `ITVComponents.SimpleReporting.PdfSharp` (nicht das iTextSharp-Original) ·
**Quelle:** Testprogramm `cpsscripts\PdfSharpTest`, Fall `APS1_Stamp_on_RS1` (AutoPrepScript1 auf einem CofC aus RenderScript1) ·
**Gleicher Fehler in Legacy4.x:** `C:\dv\ITVComponents\docs\BUG-1.3.73-PdfSharp-Watermark-Overlay-Covers-Content.md`

## Symptom

AutoPrepScript stempelt mit dem `PdfDocumentStamper` ein Wasserzeichen über die Seite:

```javascript
watermark = new Layer("Watermark");
watermark.Print = true;
watermark.Show = true;
watermark.Location = LayerLocation.Front;
stamper.AddLayer(watermark);
stamper.MoveToPage(signaturePage);
stamper.WriteText(@"PRINTED FROM ELECTRONIC FILE", "Arial", 55F, FontStyle.Bold, stamper.PageRectangle,
    StringAlignment.Center, StringAlignment.Center, 0F, 33F, Color.FromArgb(99,180,180,180), false, "Watermark");
```

- **iTextSharp-Original** (`ITVComponents.SimpleReporting.Pdf`): Das Wasserzeichen ist durchscheinend, und das Dokument darunter bleibt lesbar.
- **PdfSharp:** Der Text ist deckend hellgrau und liegt **über** dem Inhalt. Wo die 55-pt-Buchstaben verlaufen, verdecken sie
  Tabelleninhalt, Texte und Linien.

Anforderung: Das Overlay darf das Dokument nicht überdecken. Entweder ist es transparent, oder der Text liegt im Hintergrund.

## Ursache

`ITVComponents.SimpleReporting.PdfSharp/PdfDocumentGenerator.cs`:

| Stelle | Was passiert |
|---|---|
| `PdfAddText`, Z. 375 | `new XSolidBrush(ToOpaqueColor(text.TextColor))` |
| `ToOpaqueColor` / `RemoveAlphaComponent`, Z. 662 ff. | verrechnet Alpha mit Weiss: `ARGB(99,180,180,180)` wird zu einem **deckenden** Grau (ca. `RGB(222,222,222)`) |
| `IsForeground`, Z. 652 ff. | Ein Layer mit `LayerLocation.Front` kommt in den Vordergrund … |
| `DrawObjects(target, over, XGraphicsPdfPageOptions.Append)`, Z. 173 | … und wird **nach** dem bestehenden Seiteninhalt gezeichnet |

Deckende Farbe im Vordergrund ergibt das Überdecken. Das Original gibt die Textfarbe dagegen samt Alpha an iText weiter
(`new BaseColor(text.TextColor.ToArgb())`, `ITVComponents.SimpleReporting.Pdf/PdfDocumentGenerator.cs`, Z. 314). Nur
Rahmen und Linien rechnet das Original mit `RemoveAlphaComponent` deckend um. Für Text hat PdfSharp diese Umrechnung neu
eingeführt.

## Vorschlag

Abhängig von `UsePdfA`, denn PDF/A-1 verbietet Transparenz (`/ca` < 1 im ExtGState):

1. **`UsePdfA == false` (Standard, so läuft AutoPrepScript heute):** Alpha für Text behalten, also
   `XColor.FromArgb(color.A, color.R, color.G, color.B)`. PdfSharp schreibt dafür selbst einen ExtGState mit
   Fill-Opacity. Damit entspricht das Ergebnis dem Original. Rahmen und Linien können wie bisher deckend bleiben, das
   entspricht ebenfalls dem Original.
2. **`UsePdfA == true`:** Transparenz ist nicht erlaubt. Ein Text mit Alpha < 255 wird deshalb mit der deckend umgerechneten
   Farbe **in den Hintergrund** gezeichnet (`XGraphicsPdfPageOptions.Prepend`), auch wenn sein Layer `Front` ist. Das
   aufgehellte Grau liegt dann unter dem Inhalt und überdeckt nichts. Diese Abweichung sollte geloggt werden
   (`LogSeverity.Warning`, einmal pro Dokument), damit sie nachvollziehbar ist.

Offene Punkte:
- Variante 2 hilft nur, wenn die Quellseite keinen deckenden Hintergrund hat, also keine weiss gefüllten Flächen oder
  gescannte Bilder. Bei CPS-generierten Dokumenten ist das nicht der Fall, bei hochgeladenen Fremd-PDFs möglicherweise schon.
- Der OCG-Layer „Watermark" ist mit PDF/A-1 ebenfalls nicht vereinbar (optional content). Laut Entscheid vom 2026-12-14
  soll das Wasserzeichen ohne Layer getestet werden, die Freigabe gibt der Kunde. Das ist unabhängig von diesem Bug,
  sollte aber zusammen betrachtet werden.

## Test

- `ITVComponents.SimpleReporting.PdfSharp.Test`: Stamper mit einem `Front`-Layer-Text in `Color.FromArgb(99,180,180,180)` auf
  einer Seite mit schwarzem Text darunter.
  - Ohne PDF/A: Der Content-Stream enthält einen ExtGState mit `/ca` ≈ 0.39, und der Text steht im angehängten (Append-)Stream.
  - Mit PDF/A: kein `/ca`, der Text steht im vorangestellten (Prepend-)Stream, und eine Warnung wird geloggt.
- Gegenprobe: `cpsscripts\PdfSharpTest` mit `--engine both` (net48) laufen lassen und
  `output\net48-pdfsharp\APS1_Stamp_on_RS1.pdf` mit `output\net48-itext\APS1_Stamp_on_RS1.pdf` vergleichen. Unter net10
  ist der Fall erst prüfbar, wenn `BUG-PRE304-CScript-InterpretedFunction-Delegate-Parameter` behoben ist.
