# ISSUE: `/TenantSettings` – Reiterleiste linksbündig, Inhalt getrennt scrollbar, mehr Abstand

**Status:** umgesetzt (Leitfaden §134; seit §137 Weg 2b: Seite füllt das Fenster, Leiste und Inhalt scrollen getrennt) · **Datum:** 2026-12-04 · **Version:** 5.0.0-PRE289 ·
**Quelle:** MiniStore, Ladeneinstellungen unter `/TenantSettings` (14 sichtbare Reiter, Toolkit und Anwendung gemischt)

## Worum es geht

Die Seite der Mandanten-Einstellungen (Leitfaden §130–§133) funktioniert. Auf dem Desktop (ab `md`, Reiter
links) wirkt sie aber unruhig. Es geht um drei Dinge. Alle liegen in `TenantSettingsView.razor`
(`ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews/TenantSettingsViews/Components`, `MudTabs` ab Zeile 39).
Die Anwendung kann sie nicht beheben, weil sie nur den Inhalt der Reiter liefert.

Dazu kommt ein vierter Punkt (Nr. 4). Er hat MiniStore einen Fehler eingebracht, den wir auf unserer Seite
bereits umgangen haben.

## Was auffällt

| # | Beobachtung | Ursache |
|---|---|---|
| 1 | **Die Reiterbeschriftungen stehen zentriert.** Das Icon klebt an der Beschriftung und wandert mit. Bei unterschiedlich langen Titeln („Bon“ neben „Benutzer & Einladungen“) springt deshalb jede Zeile an einen anderen Ort, und die Leiste wirkt zerrissen. | MudBlazor zentriert `.mud-tab` auch in der senkrechten Ausrichtung (`justify-content: center`). |
| 2 | **Leiste und Inhalt scrollen gemeinsam.** Bei einem langen Reiter (Rechnungsprofil, Steuern mit zwei Tabellen) wandert die Reiterleiste aus dem Bild. Um den Reiter zu wechseln, muss man zuerst wieder nach oben scrollen. | Die ganze Seite scrollt als Einheit. Die Leiste hat weder `sticky` noch eine eigene Höhe. |
| 3 | **Der Inhalt beginnt fast direkt an der Leiste.** `PanelClass="pa-4"` ergibt rund 16 px neben der Trennlinie der Reiter. Bei Formularen mit Rahmen (`Variant.Outlined`) wirkt das gedrängt. | `PanelClass="pa-4"` |
| 4 | **Ein Reiter mit mehreren Wurzelelementen wird nebeneinander gezeichnet.** Bei Reitern links liegt der Inhalt in einem Flex-Container (Zeilenrichtung). Eine Reiter-Komponente, die z. B. `<MudText>`, `<MudGrid>` und `<MudButton>` direkt nebeneinander rendert, erscheint als eine Zeile mit Spalten. Bei Reitern oben (`compact`) und in der alten Hülle tritt das nicht auf. Es fällt also erst unter `/TenantSettings` auf dem Desktop auf. | `<DynamicComponent>` (Zeile 50) wird ohne umschliessendes Element in das Panel gesetzt. |

Zu Nr. 4: Die Reiter des Toolkits haben alle ein einziges Wurzelelement und sind deshalb nicht betroffen.
MiniStore hat seine drei Reiter inzwischen selbst in ein `<div class="flex-grow-1">` gepackt. Jede weitere
Anwendung tappt aber in dieselbe Falle, und die Anleitung (`ISSUE-TenantSettings-Module.md`, „Einbau in einer
Anwendung“) erwähnt es nicht.

## Vorschlag

Alles nur für die senkrechte Ausrichtung (ab `md`). Die Darstellung mit Reitern oben (`compact`) und die
Icon-Leiste auf `xs` bleiben unverändert.

1. **Linksbündig:** Die Reiterbeschriftung linksbündig setzen, mit Icon in einer festen Spalte vorne. Das geht
   z. B. über `TabHeaderClass` oder eine eigene Klasse am `MudTabs` mit isoliertem CSS
   (`TenantSettingsView.razor.css`, `::deep .mud-tab { justify-content: flex-start; text-align: start; }`).
   Lange Titel dürfen umbrechen, statt die Leiste zu verbreitern.
2. **Getrennt scrollen:** Die Leiste bleibt stehen, nur der Inhalt rechts scrollt. Zwei Wege, der erste ist
   unser Favorit:
   - **a) Leiste `position: sticky`** (oben ausgerichtet, `align-self: flex-start`, `top` = Höhe der App-Leiste,
     `max-height: calc(100vh - …)` mit eigenem `overflow-y: auto`, falls es mehr Reiter gibt, als in die Höhe
     passen). Die Seite scrollt weiter normal, die Leiste wandert aber nicht mehr weg. Keine verschachtelte
     Scrollfläche im Inhalt. Das ist angenehmer für Formulare mit Auswahllisten (Popover) und für Tabellen mit
     eigener Scrollleiste.
   - **b) Feste Höhe** für den ganzen `MudTabs` (`height: calc(100vh - …)`) mit `overflow-y: auto` auf dem
     Panel-Bereich und, falls nötig, auch auf der Leiste. Das ist echtes getrenntes Scrollen, braucht aber eine
     Annahme über die Höhe von Kopf und Titel der Host-Seite.

   Wird eine Höhe angenommen, sollte der Host sie überschreiben können (CSS-Variable, z. B.
   `--itv-tenant-settings-offset`, oder ein Parameter an `TenantSettingsView`).
3. **Abstand:** Mehr Luft zwischen Leiste und Inhalt, z. B. `PanelClass="px-6 py-4"` oder `pa-6`, eventuell
   dazu eine feine Trennlinie an der Leiste. Wünschenswert ist auch ein etwas grösserer Zeilenabstand zwischen
   den Reitern selbst.
4. **Ein Wurzelelement erzwingen:** `<DynamicComponent>` in ein `<div class="flex-grow-1" style="min-width: 0">`
   setzen (bzw. eine eigene Klasse). Dann ist es egal, wie viele Wurzelelemente die Komponente einer Anwendung
   hat. `min-width: 0`, damit breite Tabellen im Reiter scrollen und nicht die Seite sprengen. In der Anleitung
   einen Satz dazu, dass der Inhalt die volle Breite bekommt.

## Prüfen

- Desktop (ab `md`): Reiter mit Titeln unterschiedlicher Länge stehen linksbündig untereinander, die Icons in
  einer Spalte.
- Langer Reiter (z. B. Rechnungsprofil): Beim Scrollen bleibt die Leiste sichtbar.
- Ein Reiter, dessen Komponente mehrere Wurzelelemente hat, steht untereinander und in voller Breite.
- `sm` (Reiter oben) und `xs` (nur Icons) sehen aus wie bisher.
