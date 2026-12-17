using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ITVComponents.Logging;
using ITVComponents.Reporting.Execution;
using ITVComponents.Reporting.Model;

namespace ITVComponents.Reporting.Layout
{
    /// <summary>
    /// Lays out a report: executes its elements and places the resulting blocks on pages
    /// </summary>
    /// <remarks>
    /// <para>Two steps: the elements produce the flow (blocks of fixed height, page breaks, headers to repeat), then the flow is
    /// placed on pages. Page numbers are filled in at the end, when the number of pages is known.</para>
    /// <para>The body is executed first, then page header and footer in the same root scope: header and footer see the data
    /// sources of the body (e.g. the customer of an invoice). They are executed once and drawn on every page; what changes from
    /// page to page is the page number.</para>
    /// <para>In <see cref="PageMode.Continuous"/> there is one page as long as the content, nothing breaks, the footer follows the
    /// body.</para>
    /// <para>A block taller than a page is not split: it is placed on a page of its own and cut off at the page bottom (reported in
    /// <see cref="LayoutDocument.Warnings"/>).</para>
    /// </remarks>
    public sealed class ReportLayoutEngine
    {
        private const float Tolerance = 0.01F;

        /// <summary>
        /// Lays out a report
        /// </summary>
        /// <param name="report">the report</param>
        /// <param name="context">the execution context; it needs a <see cref="ReportExecutionContext.TextMeasurer"/></param>
        /// <returns>the laid out document</returns>
        public async Task<LayoutDocument> LayoutAsync(ReportDefinition report, ReportExecutionContext context)
        {
            if (report == null)
            {
                throw new ArgumentNullException(nameof(report));
            }

            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            var page = report.Page ?? new PageSettings();
            var margins = page.Margins ?? new Margins();
            float contentWidth = page.Width - margins.Left - margins.Right;
            if (contentWidth <= 0 || page.Height <= 0)
            {
                throw new ReportExecutionException($"The page ({page.Width} x {page.Height} mm) leaves no room inside its margins.");
            }

            var scope = new ReportScope(context.Parameters);
            var body = new FlowOutput();
            await new FlowContext(context, scope, contentWidth, body).GenerateAsync(report.Body).ConfigureAwait(false);
            var header = new FlowOutput();
            await new FlowContext(context, scope, contentWidth, header).GenerateAsync(report.PageHeader).ConfigureAwait(false);
            var footer = new FlowOutput();
            await new FlowContext(context, scope, contentWidth, footer).GenerateAsync(report.PageFooter).ConfigureAwait(false);

            var retVal = new LayoutDocument();
            retVal.Layers.AddRange(report.Layers ?? Enumerable.Empty<LayerDefinition>());
            if (page.Mode == PageMode.Continuous)
            {
                PlaceContinuous(retVal, page, margins, header, body, footer);
            }
            else
            {
                new Paginator(retVal, page, margins, header.Blocks.ToList(), footer.Blocks.ToList()).Place(body);
            }

            FillPageNumbers(retVal);
            CollectAreas(retVal);
            return retVal;
        }

        /// <summary>
        /// Takes the areas off the pages (they are not drawn) into <see cref="LayoutDocument.Areas"/>. An area below the
        /// bottom of its page (in a block that was cut off) is cut off as well, or left out with a warning
        /// </summary>
        private static void CollectAreas(LayoutDocument document)
        {
            foreach (var page in document.Pages)
            {
                var areas = page.Primitives.OfType<AreaPrimitive>().ToList();
                if (areas.Count == 0)
                {
                    continue;
                }

                page.Primitives.RemoveAll(n => n is AreaPrimitive);
                foreach (var area in areas)
                {
                    float height = Math.Min(area.Height, page.Height - area.Y);
                    if (height <= Tolerance)
                    {
                        document.Warnings.Add($"Page {page.Number}: the area '{area.Name}' lies below the page and is left out.");
                        LogEnvironment.LogDebugEvent($"Report layout: the area '{area.Name}' lies below page {page.Number} and is left out.", LogSeverity.Warning);
                        continue;
                    }

                    if (height < area.Height - Tolerance)
                    {
                        document.Warnings.Add($"Page {page.Number}: the area '{area.Name}' is cut off at the page bottom ({height:0.#} of {area.Height:0.#} mm).");
                        LogEnvironment.LogDebugEvent($"Report layout: the area '{area.Name}' is cut off at the bottom of page {page.Number}.", LogSeverity.Warning);
                    }

                    document.Areas.Add(new LayoutArea
                    {
                        Name = area.Name,
                        Page = page.Number,
                        X = area.X,
                        Y = area.Y,
                        Width = area.Width,
                        Height = height,
                        Layer = area.Layer
                    });
                }
            }
        }

        private static void PlaceContinuous(LayoutDocument document, PageSettings page, Margins margins, FlowOutput header, FlowOutput body, FlowOutput footer)
        {
            var target = new LayoutPage { Number = 1, Width = page.Width };
            float y = margins.Top;
            foreach (var block in header.Blocks.Concat(body.Blocks).Concat(footer.Blocks))
            {
                PlaceOn(target, block, margins.Left, y);
                y += block.Height;
            }

            target.Height = Math.Max(page.Height, y + margins.Bottom);
            document.Pages.Add(target);
        }

        private static void PlaceOn(LayoutPage page, LayoutBlock block, float x, float y)
        {
            foreach (var primitive in block.Primitives)
            {
                page.Primitives.Add(primitive.Offset(x, y));
            }
        }

        private static void FillPageNumbers(LayoutDocument document)
        {
            int count = document.Pages.Count;
            foreach (var page in document.Pages)
            {
                // every placed primitive is a copy of its own (Offset), so it can be changed
                foreach (var text in page.Primitives.OfType<TextPrimitive>())
                {
                    if (TextTemplate.HasPageMarks(text.Text))
                    {
                        text.Text = TextTemplate.FillPageNumbers(text.Text, page.Number, count);
                        // the list is shared by the copies on other pages: replaced, not changed
                        text.Lines = text.Lines?.Select(n => n with { Text = TextTemplate.FillPageNumbers(n.Text, page.Number, count) }).ToList();
                    }
                }
            }
        }

        /// <summary>
        /// Places the flow of the body on pages of fixed size
        /// </summary>
        private sealed class Paginator
        {
            private readonly LayoutDocument document;
            private readonly PageSettings settings;
            private readonly Margins margins;
            private readonly List<LayoutBlock> header;
            private readonly List<LayoutBlock> footer;
            private readonly List<IReadOnlyList<LayoutBlock>> repeats = new();
            private readonly float top;
            private readonly float bottom;
            private LayoutPage current;
            private float y;
            private bool hasContent;

            public Paginator(LayoutDocument document, PageSettings settings, Margins margins, List<LayoutBlock> header, List<LayoutBlock> footer)
            {
                this.document = document;
                this.settings = settings;
                this.margins = margins;
                this.header = header;
                this.footer = footer;
                top = margins.Top + header.Sum(n => n.Height);
                bottom = settings.Height - margins.Bottom - footer.Sum(n => n.Height);
                if (bottom - top <= Tolerance)
                {
                    throw new ReportExecutionException($"Page header and footer ({header.Sum(n => n.Height):0.#} mm and {footer.Sum(n => n.Height):0.#} mm) leave no room for the body on a page of {settings.Height} mm.");
                }
            }

            public void Place(FlowOutput body)
            {
                NewPage();
                var items = body.Items;
                for (int i = 0; i < items.Count; i++)
                {
                    switch (items[i])
                    {
                        case PageBreakItem:
                            if (hasContent)
                            {
                                NewPage();
                            }

                            break;
                        case BeginRepeatItem begin:
                            repeats.Add(begin.Blocks);
                            break;
                        case EndRepeatItem:
                            if (repeats.Count != 0)
                            {
                                repeats.RemoveAt(repeats.Count - 1);
                            }

                            break;
                        case BlockItem blockItem:
                            PlaceBlock(blockItem.Block, items, i);
                            break;
                    }
                }

                DrawPageBands();
            }

            private void PlaceBlock(LayoutBlock block, IReadOnlyList<FlowItem> items, int index)
            {
                if (block.BreakBefore && hasContent)
                {
                    NewPage();
                }

                // a block that must stay with the following one moves to the next page together with it,
                // unless the group would not fit on an empty page either
                float freshCapacity = bottom - top - repeats.Sum(n => n.Sum(b => b.Height));
                float needed = KeepGroupHeight(items, index);
                if (needed > freshCapacity + Tolerance)
                {
                    needed = block.Height;
                }

                if (y + needed > bottom + Tolerance && hasContent)
                {
                    NewPage();
                }

                if (y + block.Height > bottom + Tolerance)
                {
                    document.Warnings.Add($"Page {current.Number}: {block.Source ?? "a block"} ({block.Height:0.#} mm) does not fit on the page and is cut off.");
                    LogEnvironment.LogDebugEvent($"Report layout: {block.Source ?? "a block"} of {block.Height:0.#} mm does not fit on page {current.Number} and is cut off.", LogSeverity.Warning);
                }

                PlaceAt(block);
                hasContent = true;
            }

            private static float KeepGroupHeight(IReadOnlyList<FlowItem> items, int index)
            {
                var block = ((BlockItem)items[index]).Block;
                float retVal = block.Height;
                for (int i = index + 1; block.KeepWithNext && i < items.Count; i++)
                {
                    if (items[i] is PageBreakItem)
                    {
                        break;
                    }

                    if (items[i] is BlockItem next)
                    {
                        if (next.Block.BreakBefore)
                        {
                            break;
                        }

                        retVal += next.Block.Height;
                        block = next.Block;
                    }
                }

                return retVal;
            }

            private void NewPage()
            {
                current = new LayoutPage { Number = document.Pages.Count + 1, Width = settings.Width, Height = settings.Height };
                document.Pages.Add(current);
                y = top;
                hasContent = false;
                foreach (var repeated in repeats.SelectMany(n => n))
                {
                    PlaceAt(repeated);
                }
            }

            private void PlaceAt(LayoutBlock block)
            {
                PlaceOn(current, block, margins.Left, y);
                y += block.Height;
            }

            private void DrawPageBands()
            {
                foreach (var page in document.Pages)
                {
                    float headerY = margins.Top;
                    foreach (var block in header)
                    {
                        PlaceOn(page, block, margins.Left, headerY);
                        headerY += block.Height;
                    }

                    float footerY = bottom;
                    foreach (var block in footer)
                    {
                        PlaceOn(page, block, margins.Left, footerY);
                        footerY += block.Height;
                    }
                }
            }
        }
    }
}
