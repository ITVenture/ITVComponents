using System;
using System.Collections.Generic;
using System.Linq;
using ITVComponents.Reporting.Execution;
using ITVComponents.Reporting.Layout;

namespace ITVComponents.Reporting.Model.Elements
{
    /// <summary>
    /// Base of the elements placed in a band
    /// </summary>
    public abstract class PositionedElement : DocumentElement, IPositionedElement
    {
        /// <inheritdoc />
        public float X { get; set; }

        /// <inheritdoc />
        public float Y { get; set; }

        /// <inheritdoc />
        public float Width { get; set; } = 40;

        /// <inheritdoc />
        public float Height { get; set; } = 5;

        /// <inheritdoc />
        public string Layer { get; set; }

        /// <inheritdoc />
        public abstract ArrangedElement Arrange(ElementContext context);

        /// <summary>
        /// Sets size and layer of a primitive at the origin of the element
        /// </summary>
        protected T Place<T>(T primitive, float height) where T : LayoutPrimitive
        {
            primitive.X = 0;
            primitive.Y = 0;
            primitive.Width = Width;
            primitive.Height = height;
            primitive.Layer = string.IsNullOrWhiteSpace(Layer) ? null : Layer;
            return primitive;
        }
    }

    /// <summary>
    /// A text with placeholders (<see cref="TextTemplate"/>). It grows downwards when the text needs more lines than fit
    /// </summary>
    public sealed class TextElement : PositionedElement
    {
        /// <summary>Gets or sets the text with placeholders</summary>
        [ReportExpression(ReportExpressionKind.Template)]
        public string Text { get; set; }

        /// <summary>Gets or sets the font</summary>
        public FontSpec Font { get; set; } = new();

        /// <summary>Gets or sets the color (#RRGGBB or a name), null for black</summary>
        public string Color { get; set; }

        /// <summary>Gets or sets the horizontal alignment</summary>
        public HorizontalTextAlignment HorizontalAlignment { get; set; }

        /// <summary>Gets or sets the vertical alignment</summary>
        public VerticalTextAlignment VerticalAlignment { get; set; }

        /// <summary>Gets or sets the distance of the lines in mm; 0 for <see cref="LineSpacing"/> or the one of the font</summary>
        public float LineHeight { get; set; }

        /// <summary>
        /// Gets or sets the distance of the lines as a multiple of the font size (1.0: as far apart as the font is large),
        /// so it follows a change of the font size; null for the line height of the font. <see cref="LineHeight"/> wins when set
        /// </summary>
        public float? LineSpacing { get; set; }

        /// <summary>Gets or sets whether the element grows when the text needs more space</summary>
        public bool CanGrow { get; set; } = true;

        /// <summary>Gets or sets whether the element shrinks when the text needs less space (an empty text takes none)</summary>
        public bool CanShrink { get; set; }

        /// <summary>Gets or sets the height the element keeps when it shrinks, or null for none</summary>
        public float? MinHeight { get; set; }

        /// <summary>
        /// Gets or sets the height the element grows to at most, or null for no limit. A text that does not fit is cut off
        /// and ends with <see cref="Ellipsis"/>
        /// </summary>
        public float? MaxHeight { get; set; }

        /// <summary>Gets or sets what ends a text that was cut off</summary>
        public string Ellipsis { get; set; } = "...";

        /// <inheritdoc />
        public override ArrangedElement Arrange(ElementContext context)
        {
            var text = context.Format(Text);
            var font = Font ?? new FontSpec();
            var measurer = context.Execution.TextMeasurer
                           ?? throw new ReportExecutionException("The execution context has no text measurement.");
            float step = measurer.LineStep(font, LineHeight, LineSpacing);
            var lines = text.Length == 0 ? new List<string>() : measurer.WrapLines(text, font, Width);
            float needed = lines.Count * step;
            float height = Height;
            if (CanGrow && needed > height)
            {
                height = needed;
            }
            else if (CanShrink && needed < height)
            {
                height = Math.Max(needed, MinHeight ?? 0);
            }

            // the own limit, and the room the band has left
            float? limit = MaxHeight;
            if (context.AvailableHeight is float available)
            {
                limit = limit.HasValue ? Math.Min(limit.Value, available) : available;
            }

            if (limit.HasValue && height > limit.Value)
            {
                height = Math.Max(limit.Value, 0);
            }

            if (needed > height + 0.01F)
            {
                text = Truncate(measurer, text, font, height, step);
                lines = text.Length == 0 ? new List<string>() : measurer.WrapLines(text, font, Width);
            }

            if (text.Length == 0)
            {
                return new ArrangedElement(height, null);
            }

            // the first base line one font size below the top of the lines (like SimpleReporting draws)
            float block = lines.Count * step;
            float top = VerticalAlignment switch
            {
                VerticalTextAlignment.Middle => (height - block) / 2,
                VerticalTextAlignment.Bottom => height - block,
                _ => 0
            };
            float ascent = font.Size * TextMeasurement.PointToMm;
            var primitive = Place(new TextPrimitive
            {
                Text = text,
                Lines = lines.Select((line, i) => new TextLine(line, top + ascent + i * step)).ToList(),
                Font = font.Clone(),
                Color = ColorText.Parse(Color),
                HorizontalAlignment = HorizontalAlignment,
                LineHeight = step
            }, height);
            return new ArrangedElement(height, new[] { primitive });
        }

        /// <summary>
        /// Cuts the text off so that it, followed by the ellipsis, fits into the height; preferably after a whole word
        /// </summary>
        private string Truncate(ITextMeasurer measurer, string text, FontSpec font, float height, float step)
        {
            var ellipsis = Ellipsis ?? string.Empty;
            bool Fits(int length) => measurer.WrapLines(text.Substring(0, length).TrimEnd() + ellipsis, font, Width).Count * step <= height + 0.01F;
            if (!Fits(0))
            {
                return string.Empty;
            }

            int low = 0, high = text.Length - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (Fits(middle))
                {
                    low = middle;
                }
                else
                {
                    high = middle - 1;
                }
            }

            int cut = low;
            bool inWord = low > 0 && low < text.Length && !char.IsWhiteSpace(text[low]) && !char.IsWhiteSpace(text[low - 1]);
            if (inWord)
            {
                // rather lose the broken word than show half of it, unless that loses more than half of the text
                int wordStart = text.LastIndexOfAny(new[] { ' ', '\t', '\n' }, low - 1);
                if (wordStart > 0 && wordStart >= low / 2)
                {
                    cut = wordStart;
                }
            }

            return text.Substring(0, cut).TrimEnd() + ellipsis;
        }
    }

    /// <summary>
    /// An image, scaled into the box keeping its proportions: embedded (<see cref="Data"/>) or from an expression
    /// (<see cref="Source"/>, giving the bytes or a base64 text)
    /// </summary>
    public sealed class ImageElement : PositionedElement
    {
        /// <summary>Gets or sets the embedded image (png, jpeg)</summary>
        public byte[] Data { get; set; }

        /// <summary>Gets or sets an expression giving the image; used when there is no embedded image</summary>
        [ReportExpression]
        public string Source { get; set; }

        /// <inheritdoc />
        public override ArrangedElement Arrange(ElementContext context)
        {
            var data = Data;
            if ((data == null || data.Length == 0) && !string.IsNullOrWhiteSpace(Source))
            {
                data = context.Evaluate(Source) switch
                {
                    byte[] bytes => bytes,
                    string base64 when base64.Length != 0 => Convert.FromBase64String(base64),
                    null => null,
                    var other => throw new ReportExecutionException($"The image source '{Source}' gave a {other.GetType().Name}, expected bytes or a base64 text.")
                };
            }

            return data == null || data.Length == 0
                ? new ArrangedElement(Height, null)
                : new ArrangedElement(Height, new[] { Place(new ImagePrimitive { Data = data }, Height) });
        }
    }

    /// <summary>
    /// A named area that draws nothing: after the layout its place is reported in <see cref="LayoutDocument.Areas"/>, so that
    /// something added later (a signature, the date of signing, a stamp) goes exactly there, wherever the layout moved it
    /// </summary>
    /// <remarks>
    /// The area keeps its designed size: it neither grows nor shrinks. Pushed out of a band with a maximum height, it is left
    /// out like any other element, and the name is missing from <see cref="LayoutDocument.Areas"/>.
    /// </remarks>
    public sealed class AreaElement : PositionedElement
    {
        /// <summary>
        /// Gets or sets the name of the area, with placeholders (<see cref="TextTemplate"/>, e.g. <c>Signature{item.Index}</c>
        /// in a loop); when empty, the name of the element
        /// </summary>
        [ReportExpression(ReportExpressionKind.Template)]
        public string AreaName { get; set; }

        /// <inheritdoc />
        public override ArrangedElement Arrange(ElementContext context)
        {
            var name = string.IsNullOrWhiteSpace(AreaName) ? Name : context.Format(AreaName);
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ReportExecutionException("An area needs a name (AreaName or Name).");
            }

            return new ArrangedElement(Height, new[] { Place(new AreaPrimitive { Name = name }, Height) });
        }
    }

    /// <summary>
    /// A line from the top-left to the bottom-right corner of its box (height 0: horizontal, width 0: vertical)
    /// </summary>
    public sealed class LineElement : PositionedElement
    {
        /// <summary>Gets or sets the color, null for black</summary>
        public string Color { get; set; }

        /// <summary>Gets or sets whether the line goes from the bottom-left to the top-right corner instead</summary>
        public bool Rising { get; set; }

        /// <inheritdoc />
        public override ArrangedElement Arrange(ElementContext context)
        {
            var line = Place(new LinePrimitive { Color = ColorText.Parse(Color) }, Height);
            if (Rising)
            {
                line.Y = Height;
                line.Height = -Height;
            }

            return new ArrangedElement(Height, new[] { line });
        }
    }

    /// <summary>
    /// A rectangle with border and/or fill
    /// </summary>
    public sealed class FrameElement : PositionedElement
    {
        /// <summary>Gets or sets the border color, null for no border</summary>
        public string LineColor { get; set; } = "#000000";

        /// <summary>Gets or sets the fill color, null for no fill</summary>
        public string FillColor { get; set; }

        /// <inheritdoc />
        public override ArrangedElement Arrange(ElementContext context)
        {
            return new ArrangedElement(Height, new[]
            {
                Place(new FramePrimitive { LineColor = ColorText.Parse(LineColor), FillColor = ColorText.Parse(FillColor) }, Height)
            });
        }
    }
}
