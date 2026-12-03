using System.Collections.Generic;

namespace ITVComponents.WebCoreToolkit.Blazor.SharedComponents
{
    /// <summary>
    /// Die Art eines deklarierten Feldes - sie bestimmt, welches Eingabe-Element
    /// <c>DeclaredFieldsForm</c> rendert.
    /// </summary>
    public enum DeclaredFieldKind
    {
        /// <summary>Einzeiliger Text (Vorgabe).</summary>
        Text,

        /// <summary>Mehrzeiliger Text - nimmt die volle Breite ein.</summary>
        MultilineText,

        /// <summary>Zahl.</summary>
        Number,

        /// <summary>Ja/Nein-Schalter.</summary>
        Boolean,

        /// <summary>Datum.</summary>
        Date,

        /// <summary>Auswahl aus <see cref="DeclaredField.Choices"/>.</summary>
        Choice,

        /// <summary>
        /// Datum und Uhrzeit. Gezeichnet als zwei Waehler nebeneinander - MudBlazor hat keinen
        /// kombinierten, und zwei getrennte sind auf dem Telefon ohnehin die bessere Bedienung.
        /// </summary>
        /// <remarks>
        /// Angehaengt und nicht neben <see cref="Date"/> eingereiht: die Aufzaehlungen der Konsumenten
        /// werden numerisch gespeichert, und deren Reihenfolge folgt dieser hier.
        /// </remarks>
        DateTime,

        /// <summary>
        /// E-Mail-Adresse: Text mit passender Tastatur am Telefon, geprueft auf eine einzelne Adresse.
        /// </summary>
        /// <remarks>
        /// Ab hier kennt <c>SettingKind</c> (AgentServices) die Arten nicht mehr. Deren Werte bleiben ein
        /// Anfangsstueck dieser Aufzaehlung, die Umwandlung als Zahl bleibt deshalb richtig. Neue Arten
        /// gehoeren weiterhin ans Ende.
        /// </remarks>
        Email,

        /// <summary>Telefonnummer: Ziffern, Leerzeichen und <c>+ ( ) - / .</c>, mindestens drei Ziffern.</summary>
        Phone,

        /// <summary>Webadresse: absolute Adresse mit <c>http</c> oder <c>https</c>.</summary>
        Url,

        /// <summary>
        /// Mehrfachauswahl aus <see cref="DeclaredField.Choices"/>. <c>TryGetResult</c> liefert eine
        /// <c>IReadOnlyList&lt;string&gt;</c>, <c>TryGetInvariantResult</c> eine JSON-Liste als Text
        /// (<c>["a","b"]</c>) - ein Trennzeichen ginge nicht, weil es in einem Wert vorkommen kann.
        /// </summary>
        MultiChoice
    }

    /// <summary>
    /// Wie <see cref="DeclaredField.Pattern"/> zu lesen ist.
    /// </summary>
    public enum DeclaredFieldPatternSyntax
    {
        /// <summary>
        /// Platzhalter fuer Endbenutzer: <c>*</c> beliebig viele beliebige Zeichen, <c>?</c> genau ein
        /// beliebiges Zeichen, <c>#</c> eine Ziffer 0-9, <c>@</c> ein Buchstabe (auch Umlaute) oder eine
        /// Ziffer. <c>\</c> macht das naechste Zeichen woertlich (<c>\#</c>, <c>\\</c>). Gross-/Kleinschreibung
        /// zaehlt nicht. Beispiel: <c>CH-####</c>.
        /// </summary>
        Wildcard,

        /// <summary>Regulaerer Ausdruck (.NET). Er muss wie das Platzhalter-Muster auf den GANZEN Wert passen.</summary>
        Regex
    }

    /// <summary>
    /// Ein deklariertes Eingabefeld - die neutrale Beschreibung, gegen die <c>DeclaredFieldsForm</c>
    /// rendert.
    /// </summary>
    /// <remarks>
    /// Bewusst ein eigenes Modell und kein Interface, das die aufrufenden Modelle implementieren: die
    /// Feld-Deklarationen der Konsumenten liegen in Paketen, die dieses hier NICHT kennen duerfen
    /// (<c>UserTaskField</c> etwa in der Workflow-Engine, die weder das WebCoreToolkit noch Blazor
    /// referenziert). Ein gemeinsames Interface haette die Abhaengigkeit in die falsche Richtung gezogen.
    /// Stattdessen bildet jeder Konsument sein Modell an seiner eigenen Kante auf dieses hier ab - eine
    /// Projektion von rund zwanzig Zeilen dort, wo die Abhaengigkeit ohnehin schon besteht.
    /// </remarks>
    public class DeclaredField
    {
        /// <summary>
        /// Der Name des Feldes. Er ist der Schluessel im Ergebnis der Maske.
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Die Beschriftung. Uebersetzt wird sie nicht hier, sondern ueber
        /// <c>DeclaredFieldsForm.TranslateText</c> - leer heisst: <see cref="Name"/> wird angezeigt.
        /// </summary>
        public string? Label { get; set; }

        /// <summary>Die Art des Feldes (Vorgabe: einzeiliger Text).</summary>
        public DeclaredFieldKind Kind { get; set; } = DeclaredFieldKind.Text;

        /// <summary>Muss das Feld ausgefuellt sein, damit die Maske ein Ergebnis liefert?</summary>
        public bool Required { get; set; }

        /// <summary>
        /// Nur anzeigen, nicht erfassen: das Feld zeigt den Wert aus der Vorbelegung und geht nicht ins
        /// Ergebnis ein.
        /// </summary>
        public bool ReadOnly { get; set; }

        /// <summary>Optionaler Hinweistext unter dem Feld.</summary>
        public string? HelpText { get; set; }

        /// <summary>
        /// Optionaler Name in der Vorbelegung, aus dem das Feld gefuellt wird. Leer = <see cref="Name"/>.
        /// </summary>
        public string? PrefillName { get; set; }

        /// <summary>
        /// Die Auswahlmoeglichkeiten - nur bei <see cref="DeclaredFieldKind.Choice"/> und
        /// <see cref="DeclaredFieldKind.MultiChoice"/>.
        /// </summary>
        public IReadOnlyList<DeclaredChoice>? Choices { get; set; }

        /// <summary>
        /// Die Breite ab der Bildschirmgroesse <c>sm</c>, in Spalten von 12 (Werte ausserhalb 1-12 werden
        /// auf den Rand gesetzt). Leer = die bisherige Regel: halbe Breite, Mehrzeilig und Datum+Uhrzeit
        /// ganze. Auf dem Telefon nimmt jedes Feld die ganze Breite ein.
        /// </summary>
        public int? ColumnSpan { get; set; }

        /// <summary>
        /// Hoechstzahl Zeichen - fuer Text, Mehrzeilig, E-Mail, Telefon und URL. Die Eingabe laesst nicht
        /// mehr zu, die Pruefung faengt zusaetzlich zu lange Vorbelegungen.
        /// </summary>
        public int? MaxLength { get; set; }

        /// <summary>Kleinster zulaessiger Wert eines <see cref="DeclaredFieldKind.Number"/>-Feldes.</summary>
        public decimal? Min { get; set; }

        /// <summary>Groesster zulaessiger Wert eines <see cref="DeclaredFieldKind.Number"/>-Feldes.</summary>
        public decimal? Max { get; set; }

        /// <summary>
        /// Fruehestes Datum (Datum, Datum+Uhrzeit). Bei Datum zaehlt nur der Tag, bei Datum+Uhrzeit auch
        /// die Uhrzeit.
        /// </summary>
        public DateTime? MinDate { get; set; }

        /// <summary>Spaetestes Datum, sinngemaess wie <see cref="MinDate"/>.</summary>
        public DateTime? MaxDate { get; set; }

        /// <summary>
        /// Ein Muster, auf das der GANZE Wert passen muss, gelesen nach <see cref="PatternSyntax"/>. Geprueft
        /// wird der invariante Wert (wie ihn <c>TryGetInvariantResult</c> liefert), damit ein Muster fuer
        /// <c>1.5</c> in jeder Kultur gleich wirkt. Gilt nicht fuer Ja/Nein und Mehrfachauswahl. Ein
        /// ungueltiges Muster markiert das Feld als fehlerhaft und wird protokolliert.
        /// </summary>
        public string? Pattern { get; set; }

        /// <summary>Wie <see cref="Pattern"/> zu lesen ist (Vorgabe: Platzhalter).</summary>
        public DeclaredFieldPatternSyntax PatternSyntax { get; set; } = DeclaredFieldPatternSyntax.Wildcard;

        /// <summary>
        /// Die Meldung, wenn der Wert nicht auf <see cref="Pattern"/> passt - Klartext oder Kultur-JSON,
        /// uebersetzt ueber <c>DeclaredFieldsForm.TranslateText</c>. Leer = die allgemeine Formatmeldung.
        /// </summary>
        public string? PatternMessage { get; set; }
    }

    /// <summary>Eine Auswahlmoeglichkeit eines <see cref="DeclaredFieldKind.Choice"/>-Feldes.</summary>
    public class DeclaredChoice
    {
        /// <summary>Der Wert, der ins Ergebnis geht.</summary>
        public string Value { get; set; } = string.Empty;

        /// <summary>Die Beschriftung; leer = <see cref="Value"/>.</summary>
        public string? Label { get; set; }
    }
}
