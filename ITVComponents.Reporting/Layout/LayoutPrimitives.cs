using System.Collections.Generic;
using System.Drawing;
using ITVComponents.Reporting.Model;

namespace ITVComponents.Reporting.Layout
{
    /// <summary>
    /// Something drawn: the result of the layout, independent of the output. Coordinates and sizes in mm
    /// </summary>
    public abstract class LayoutPrimitive
    {
        /// <summary>Gets or sets the left edge</summary>
        public float X { get; set; }

        /// <summary>Gets or sets the top edge</summary>
        public float Y { get; set; }

        /// <summary>Gets or sets the width</summary>
        public float Width { get; set; }

        /// <summary>Gets or sets the height</summary>
        public float Height { get; set; }

        /// <summary>Gets or sets the layer, or null for the page itself</summary>
        public string Layer { get; set; }

        /// <summary>
        /// Gets a copy moved by the given distance
        /// </summary>
        public LayoutPrimitive Offset(float dx, float dy)
        {
            var retVal = (LayoutPrimitive)MemberwiseClone();
            retVal.X += dx;
            retVal.Y += dy;
            return retVal;
        }
    }

    /// <summary>
    /// A text, broken into lines by the layout: every output draws <see cref="Lines"/> as they are, so line breaks are the
    /// same everywhere. Until the page numbers are filled in, text and lines may contain the page marks of
    /// <see cref="Execution.TextTemplate"/>
    /// </summary>
    public sealed class TextPrimitive : LayoutPrimitive
    {
        /// <summary>Gets or sets the whole text (as shown, i.e. cut off where it did not fit); for search and display</summary>
        public string Text { get; set; }

        /// <summary>
        /// Gets or sets the lines to draw, with their base lines relative to the top of the box. The vertical alignment is
        /// already applied. A copy of the list is made before it is changed (primitives placed on several pages share it)
        /// </summary>
        public List<TextLine> Lines { get; set; } = new();

        /// <summary>Gets or sets the font</summary>
        public FontSpec Font { get; set; }

        /// <summary>Gets or sets the color, or null for black</summary>
        public Color? Color { get; set; }

        /// <summary>Gets or sets the horizontal alignment of every line within the width of the box</summary>
        public HorizontalTextAlignment HorizontalAlignment { get; set; }

        /// <summary>Gets or sets the distance of the lines in mm</summary>
        public float LineHeight { get; set; }
    }

    /// <summary>
    /// A line of a <see cref="TextPrimitive"/>
    /// </summary>
    /// <param name="Text">the text of the line</param>
    /// <param name="Baseline">the base line in mm below the top of the box</param>
    public sealed record TextLine(string Text, float Baseline);

    /// <summary>
    /// An image (png, jpeg), scaled into its box keeping its proportions
    /// </summary>
    public sealed class ImagePrimitive : LayoutPrimitive
    {
        /// <summary>Gets or sets the encoded image</summary>
        public byte[] Data { get; set; }
    }

    /// <summary>
    /// A line from (X, Y) to (X + Width, Y + Height); width or height may be negative
    /// </summary>
    public sealed class LinePrimitive : LayoutPrimitive
    {
        /// <summary>Gets or sets the color, or null for black</summary>
        public Color? Color { get; set; }
    }

    /// <summary>
    /// A rectangle with border and/or fill
    /// </summary>
    public sealed class FramePrimitive : LayoutPrimitive
    {
        /// <summary>Gets or sets the border color, or null for no border</summary>
        public Color? LineColor { get; set; }

        /// <summary>Gets or sets the fill color, or null for no fill</summary>
        public Color? FillColor { get; set; }
    }

    /// <summary>
    /// A named area that is not drawn: its place on the page is reported in <see cref="LayoutDocument.Areas"/>
    /// </summary>
    public sealed class AreaPrimitive : LayoutPrimitive
    {
        /// <summary>Gets or sets the name of the area</summary>
        public string Name { get; set; }
    }

    /// <summary>
    /// Where a named area ended up after the layout, e.g. the field for a signature that is added later
    /// </summary>
    public sealed class LayoutArea
    {
        /// <summary>Gets or sets the name of the area</summary>
        public string Name { get; set; }

        /// <summary>Gets or sets the 1-based number of the page</summary>
        public int Page { get; set; }

        /// <summary>Gets or sets the left edge in mm from the left edge of the page</summary>
        public float X { get; set; }

        /// <summary>Gets or sets the top edge in mm from the top edge of the page</summary>
        public float Y { get; set; }

        /// <summary>Gets or sets the width in mm</summary>
        public float Width { get; set; }

        /// <summary>Gets or sets the height in mm</summary>
        public float Height { get; set; }

        /// <summary>Gets or sets the layer of the area, or null for the page itself</summary>
        public string Layer { get; set; }
    }

    /// <summary>
    /// A positioned element after evaluation and measurement
    /// </summary>
    public sealed class ArrangedElement
    {
        /// <summary>
        /// Initializes a new instance
        /// </summary>
        /// <param name="height">the height the element takes</param>
        /// <param name="primitives">what it draws, relative to its own top-left corner</param>
        public ArrangedElement(float height, IEnumerable<LayoutPrimitive> primitives)
        {
            Height = height;
            Primitives = new List<LayoutPrimitive>(primitives ?? new LayoutPrimitive[0]);
        }

        /// <summary>Gets the height the element takes</summary>
        public float Height { get; }

        /// <summary>Gets what the element draws, relative to its own top-left corner</summary>
        public IReadOnlyList<LayoutPrimitive> Primitives { get; }
    }

    /// <summary>
    /// A laid out page
    /// </summary>
    public sealed class LayoutPage
    {
        /// <summary>Gets or sets the 1-based page number</summary>
        public int Number { get; set; }

        /// <summary>Gets or sets the page width</summary>
        public float Width { get; set; }

        /// <summary>Gets or sets the page height</summary>
        public float Height { get; set; }

        /// <summary>Gets or sets what is drawn on the page, in page coordinates</summary>
        public List<LayoutPrimitive> Primitives { get; set; } = new();
    }

    /// <summary>
    /// A laid out report: what is drawn on which page, ready for an output
    /// </summary>
    public sealed class LayoutDocument
    {
        /// <summary>
        /// The version of the format this code writes (<see cref="Serialization.LayoutMarkup"/>)
        /// </summary>
        public const int CurrentFormatVersion = 1;

        /// <summary>Gets or sets the version of the format; written with every stored document</summary>
        public int FormatVersion { get; set; } = CurrentFormatVersion;

        /// <summary>Gets or sets the pages</summary>
        public List<LayoutPage> Pages { get; set; } = new();

        /// <summary>Gets or sets the layers of the report</summary>
        public List<LayerDefinition> Layers { get; set; } = new();

        /// <summary>Gets or sets what the layout could not do as designed (e.g. a block taller than a page), for the designer to show</summary>
        public List<string> Warnings { get; set; } = new();

        /// <summary>
        /// Gets the named areas and where they ended up, in page order. A name appears once per placement: an area in a loop,
        /// a repeated header or the page header/footer appears several times
        /// </summary>
        public List<LayoutArea> Areas { get; set; } = new();

        /// <summary>
        /// Gets the placements of the areas with the given name
        /// </summary>
        public IEnumerable<LayoutArea> AreasNamed(string name)
        {
            foreach (var area in Areas)
            {
                if (string.Equals(area.Name, name, System.StringComparison.Ordinal))
                {
                    yield return area;
                }
            }
        }
    }
}
