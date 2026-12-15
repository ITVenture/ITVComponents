using System;

namespace ITVComponents.SimpleReporting
{
    /// <summary>
    /// Style information for a text. Replaces System.Drawing.FontStyle (same names and values), so the reporting engine does not depend on System.Drawing.Common
    /// </summary>
    [Flags]
    public enum FontStyle
    {
        /// <summary>
        /// Normal text
        /// </summary>
        Regular = 0,

        /// <summary>
        /// Bold text
        /// </summary>
        Bold = 1,

        /// <summary>
        /// Italic text
        /// </summary>
        Italic = 2,

        /// <summary>
        /// Underlined text
        /// </summary>
        Underline = 4,

        /// <summary>
        /// Text with a line through the middle
        /// </summary>
        Strikeout = 8
    }

    /// <summary>
    /// Alignment of a text relative to its layout rectangle. Replaces System.Drawing.StringAlignment (same names and values)
    /// </summary>
    public enum StringAlignment
    {
        /// <summary>
        /// Left (horizontal) or top (vertical)
        /// </summary>
        Near = 0,

        /// <summary>
        /// Centered
        /// </summary>
        Center = 1,

        /// <summary>
        /// Right (horizontal) or bottom (vertical)
        /// </summary>
        Far = 2
    }

    /// <summary>
    /// Vertical metrics of a font, in document units (1/100 inch)
    /// </summary>
    public sealed class FontMetrics
    {
        /// <summary>
        /// Initializes a new instance of the FontMetrics class
        /// </summary>
        /// <param name="lineSpacing">the distance between the base lines of two consecutive lines</param>
        /// <param name="descent">the distance from the base line to the bottom of the lowest glyph</param>
        public FontMetrics(float lineSpacing, float descent)
        {
            LineSpacing = lineSpacing;
            Descent = descent;
        }

        /// <summary>
        /// Gets the distance between the base lines of two consecutive lines
        /// </summary>
        public float LineSpacing { get; }

        /// <summary>
        /// Gets the distance from the base line to the bottom of the lowest glyph
        /// </summary>
        public float Descent { get; }
    }
}
