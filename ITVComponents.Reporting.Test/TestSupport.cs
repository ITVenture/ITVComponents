using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ITVComponents.Reporting.Execution;
using ITVComponents.Reporting.Layout;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Model.Elements;

namespace ITVComponents.Reporting.Test
{
    /// <summary>
    /// Measures deterministically: every character is 0.2 mm per point wide, a line is 0.4 mm per point high,
    /// words wrap at the given width
    /// </summary>
    internal sealed class FakeTextMeasurer : ITextMeasurer
    {
        public static float CharWidth(FontSpec font) => font.Size * 0.2F;

        public static float LineHeight(FontSpec font) => font.Size * 0.4F;

        public (float Width, float Height) Measure(string text, FontSpec font, float maxWidth, float lineHeight)
        {
            float charWidth = CharWidth(font);
            float line = lineHeight > 0 ? lineHeight : LineHeight(font);
            var lines = new List<int>();
            foreach (var paragraph in text.Split('\n'))
            {
                int current = 0;
                foreach (var word in paragraph.Split(' '))
                {
                    int length = current == 0 ? word.Length : current + 1 + word.Length;
                    if (maxWidth > 0 && current != 0 && length * charWidth > maxWidth)
                    {
                        lines.Add(current);
                        current = word.Length;
                    }
                    else
                    {
                        current = length;
                    }
                }

                lines.Add(current);
            }

            return (lines.Max() * charWidth, lines.Count * line);
        }
    }

    /// <summary>
    /// A data source of an "extension": takes its data from a service of the host
    /// </summary>
    public sealed class ServiceDataSource : DataSourceElement
    {
        public string Key { get; set; }

        protected override Task<object> LoadAsync(FlowContext context)
        {
            var store = context.Execution.GetService<TestDataStore>()
                        ?? throw new InvalidOperationException("no TestDataStore");
            return Task.FromResult(store.Data[Key]);
        }
    }

    public sealed class TestDataStore
    {
        public Dictionary<string, object> Data { get; } = new();
    }

    internal sealed class SingleServiceProvider : IServiceProvider
    {
        private readonly object service;

        public SingleServiceProvider(object service) => this.service = service;

        public object GetService(Type serviceType) => serviceType.IsInstanceOfType(service) ? service : null;
    }

    public sealed class OrderLine
    {
        public string Article { get; set; }

        public decimal Amount { get; set; }
    }

    internal static class Build
    {
        public static ReportExecutionContext Context(IServiceProvider services = null)
        {
            return new ReportExecutionContext(services)
            {
                TextMeasurer = new FakeTextMeasurer(),
                Culture = System.Globalization.CultureInfo.InvariantCulture
            };
        }

        /// <summary>
        /// A page of 100 x 100 mm, margins 10 mm: 80 x 80 mm content
        /// </summary>
        public static ReportDefinition Report(params IFlowElement[] body)
        {
            return new ReportDefinition
            {
                Page = new PageSettings { Width = 100, Height = 100, Margins = new Margins { Left = 10, Top = 10, Right = 10, Bottom = 10 } },
                Body = body.ToList()
            };
        }

        public static BandElement Band(float height, params IPositionedElement[] elements)
        {
            return new BandElement { Height = height, Elements = elements.ToList() };
        }

        public static TextElement Text(string text, float x = 0, float y = 0, float width = 80, float height = 4)
        {
            return new TextElement { Text = text, X = x, Y = y, Width = width, Height = height, Font = new FontSpec { Size = 10 } };
        }

        public static IEnumerable<TextPrimitive> Texts(this LayoutPage page) => page.Primitives.OfType<TextPrimitive>();

        public static IEnumerable<OrderLine> Lines(int count)
        {
            return Enumerable.Range(1, count).Select(i => new OrderLine { Article = $"A{i}", Amount = i });
        }
    }
}
