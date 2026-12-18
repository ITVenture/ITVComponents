using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ITVComponents.Logging;
using ITVComponents.Reporting.Execution;
using ITVComponents.Reporting.Layout;

namespace ITVComponents.Reporting.Model.Elements
{
    /// <summary>
    /// Base of elements: name and visibility
    /// </summary>
    public abstract class DocumentElement : IDocumentElement
    {
        /// <inheritdoc />
        public string Name { get; set; }

        /// <inheritdoc />
        [ReportExpression]
        public string VisibleWhen { get; set; }

        /// <summary>
        /// Describes the element for messages
        /// </summary>
        protected string Describe() => string.IsNullOrEmpty(Name) ? GetType().Name : $"{GetType().Name} '{Name}'";
    }

    /// <summary>
    /// A band: a strip of the page with elements at fixed positions. It grows when its elements grow
    /// </summary>
    /// <remarks>
    /// When an element grows (a longer text), every element below it that overlaps it horizontally moves down by as much,
    /// and the band grows with them. The space between the lowest element and the bottom of the band stays.
    /// </remarks>
    public sealed class BandElement : DocumentElement, IFlowElement
    {
        /// <summary>Gets or sets the designed height in mm</summary>
        public float Height { get; set; } = 10;

        /// <summary>Gets or sets whether the band may be lower than designed when its elements need less space</summary>
        public bool CanShrink { get; set; }

        /// <summary>Gets or sets the height the band keeps when it shrinks or has no visible elements, or null for none</summary>
        public float? MinHeight { get; set; }

        /// <summary>
        /// Gets or sets the height the band grows to at most, or null for no limit. Texts that would grow beyond it are cut off
        /// with an ellipsis; other elements pushed beyond it are left out
        /// </summary>
        public float? MaxHeight { get; set; }

        /// <summary>Gets or sets whether the band starts on a new page</summary>
        public bool PageBreakBefore { get; set; }

        /// <summary>Gets or sets the elements of the band</summary>
        public List<IPositionedElement> Elements { get; set; } = new();

        /// <inheritdoc />
        public Task GenerateAsync(FlowContext context)
        {
            context.Output.Add(Arrange(context));
            return Task.CompletedTask;
        }

        /// <summary>
        /// Arranges the elements of the band in the scope of the context
        /// </summary>
        public LayoutBlock Arrange(FlowContext context)
        {
            var elementContext = context.ForElements();
            // every element moves by the growth of the elements above it that it overlaps horizontally
            var ordered = (Elements ?? Enumerable.Empty<IPositionedElement>())
                .Where(n => n != null && context.Execution.IsVisible(n, context.Scope))
                .OrderBy(n => n.Y).ThenBy(n => n.X).ToList();
            var placed = new List<(IPositionedElement Element, ArrangedElement Result, float Shift)>();
            var block = new LayoutBlock { BreakBefore = PageBreakBefore, Source = Describe() };
            float designedBottom = 0;
            float actualBottom = 0;
            foreach (var element in ordered)
            {
                float shift = 0;
                foreach (var above in placed)
                {
                    if (above.Element.Y + above.Element.Height <= element.Y + 0.001F && Overlaps(above.Element, element))
                    {
                        shift = Math.Max(shift, above.Shift + (above.Result.Height - above.Element.Height));
                    }
                }

                designedBottom = Math.Max(designedBottom, element.Y + element.Height);
                float top = element.Y + shift;
                var result = element.Arrange(MaxHeight.HasValue ? elementContext.WithAvailableHeight(MaxHeight.Value - top) : elementContext);
                if (MaxHeight.HasValue && top + result.Height > MaxHeight.Value + 0.01F)
                {
                    // pushed out of the band by the growth above it: left out (a growing text cuts itself off instead)
                    LogEnvironment.LogDebugEvent($"Report layout: {element.GetType().Name} '{element.Name}' is pushed out of {Describe()} by the growth above it and left out.", LogSeverity.Warning);
                    continue;
                }

                placed.Add((element, result, shift));
                foreach (var primitive in result.Primitives)
                {
                    block.Primitives.Add(primitive.Offset(element.X, top));
                }

                actualBottom = Math.Max(actualBottom, top + result.Height);
            }

            float padding = Math.Max(0, Height - designedBottom);
            float needed = placed.Count == 0 ? 0 : actualBottom + padding;
            float height = CanShrink ? Math.Max(needed, MinHeight ?? 0) : Math.Max(needed, Math.Max(Height, MinHeight ?? 0));
            if (MaxHeight.HasValue)
            {
                height = Math.Min(height, MaxHeight.Value);
            }

            block.Height = height;
            return block;
        }

        private static bool Overlaps(IPositionedElement a, IPositionedElement b)
        {
            return a.X < b.X + b.Width && b.X < a.X + a.Width;
        }
    }

    /// <summary>
    /// A loop: header, the body once per item, footer
    /// </summary>
    /// <remarks>
    /// In the body the current item is the variable <see cref="ItemName"/>, where the loop is the variable <c>Loop</c>
    /// (<see cref="LoopInfo"/>; also as <c>&lt;ItemName&gt;Loop</c>, to reach an outer loop from an inner one). Header and
    /// footer see <c>Loop</c> too, with all items (for sums). A source that is no sequence is a loop over one item; null is
    /// an empty loop.
    /// </remarks>
    public sealed class LoopElement : DocumentElement, IFlowElement
    {
        /// <summary>Gets or sets the expression giving the items</summary>
        [ReportExpression]
        public string Source { get; set; }

        /// <summary>Gets or sets the name of the variable holding the current item</summary>
        public string ItemName { get; set; } = "Item";

        /// <summary>Gets or sets the flow before the first item</summary>
        public List<IFlowElement> Header { get; set; } = new();

        /// <summary>Gets or sets the flow for every item</summary>
        public List<IFlowElement> Body { get; set; } = new();

        /// <summary>Gets or sets the flow after the last item</summary>
        public List<IFlowElement> Footer { get; set; } = new();

        /// <summary>Gets or sets the flow shown instead of header, items and footer when there are no items</summary>
        public List<IFlowElement> Empty { get; set; } = new();

        /// <summary>Gets or sets whether the header is repeated on every page the items continue on</summary>
        public bool RepeatHeader { get; set; } = true;

        /// <summary>Gets or sets whether the header stays on the page of the first item</summary>
        public bool KeepHeaderWithFirstItem { get; set; } = true;

        /// <inheritdoc />
        public async Task GenerateAsync(FlowContext context)
        {
            var items = Materialize(context.Execution.Evaluate(Source, context.Scope));
            var itemName = string.IsNullOrWhiteSpace(ItemName) ? "Item" : ItemName.Trim();
            if (items.Count == 0)
            {
                await context.WithScope(WithLoop(context.Scope, itemName, new LoopInfo(items, -1))).GenerateAsync(Empty).ConfigureAwait(false);
                return;
            }

            var outerScope = WithLoop(context.Scope, itemName, new LoopInfo(items, -1));
            var header = new FlowOutput();
            await context.WithScope(outerScope).WithOutput(header).GenerateAsync(Header).ConfigureAwait(false);
            var headerBlocks = header.Blocks.ToList();
            if (KeepHeaderWithFirstItem && headerBlocks.Count != 0)
            {
                headerBlocks[^1].KeepWithNext = true;
            }

            context.Output.Append(header);
            bool repeat = RepeatHeader && headerBlocks.Count != 0;
            if (repeat)
            {
                context.Output.BeginRepeat(headerBlocks);
            }

            for (int i = 0; i < items.Count; i++)
            {
                var itemScope = WithLoop(context.Scope, itemName, new LoopInfo(items, i));
                itemScope.Set(itemName, items[i]);
                await context.WithScope(itemScope).GenerateAsync(Body).ConfigureAwait(false);
            }

            if (repeat)
            {
                context.Output.EndRepeat();
            }

            await context.WithScope(outerScope).GenerateAsync(Footer).ConfigureAwait(false);
        }

        private static ReportScope WithLoop(ReportScope parent, string itemName, LoopInfo info)
        {
            var retVal = parent.CreateChild();
            retVal.Set("Loop", info);
            retVal.Set($"{itemName}Loop", info);
            return retVal;
        }

        private static IReadOnlyList<object> Materialize(object source)
        {
            return source switch
            {
                null => Array.Empty<object>(),
                string => new[] { source },
                IEnumerable sequence => sequence.Cast<object>().ToList(),
                _ => new[] { source }
            };
        }
    }

    /// <summary>
    /// A branch: the flow of the first case whose condition is true, otherwise the default flow
    /// </summary>
    public sealed class SwitchElement : DocumentElement, IFlowElement
    {
        /// <summary>Gets or sets the cases, checked in order</summary>
        public List<SwitchCase> Cases { get; set; } = new();

        /// <summary>Gets or sets the flow when no case applies</summary>
        public List<IFlowElement> Default { get; set; } = new();

        /// <inheritdoc />
        public Task GenerateAsync(FlowContext context)
        {
            foreach (var switchCase in Cases ?? Enumerable.Empty<SwitchCase>())
            {
                if (ReportExecutionContext.IsTrue(context.Execution.Evaluate(switchCase.When, context.Scope)))
                {
                    return context.GenerateAsync(switchCase.Elements);
                }
            }

            return context.GenerateAsync(Default);
        }
    }

    /// <summary>
    /// A case of a <see cref="SwitchElement"/>
    /// </summary>
    public sealed class SwitchCase
    {
        /// <summary>Gets or sets the condition</summary>
        [ReportExpression]
        public string When { get; set; }

        /// <summary>Gets or sets the flow of the case</summary>
        public List<IFlowElement> Elements { get; set; } = new();
    }

    /// <summary>
    /// A group of flow elements, shown or left out together (<see cref="IDocumentElement.VisibleWhen"/>)
    /// </summary>
    public sealed class SectionElement : DocumentElement, IFlowElement
    {
        /// <summary>Gets or sets the flow of the section</summary>
        public List<IFlowElement> Elements { get; set; } = new();

        /// <inheritdoc />
        public Task GenerateAsync(FlowContext context) => context.GenerateAsync(Elements);
    }

    /// <summary>
    /// A forced page break (ignored in continuous mode)
    /// </summary>
    public sealed class PageBreakElement : DocumentElement, IFlowElement
    {
        /// <inheritdoc />
        public Task GenerateAsync(FlowContext context)
        {
            context.Output.PageBreak();
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Base of data sources: loads data and makes it available to the following elements of its flow as variable
    /// <see cref="VariableName"/>
    /// </summary>
    /// <remarks>
    /// Extensions derive from it and register their kind. They get services and plugin factory of the host through the
    /// execution context, e.g. to read a stored query and run it.
    /// </remarks>
    public abstract class DataSourceElement : DocumentElement, IFlowElement
    {
        /// <summary>Gets or sets the name of the variable that holds the data</summary>
        public string VariableName { get; set; }

        /// <inheritdoc />
        public async Task GenerateAsync(FlowContext context)
        {
            if (string.IsNullOrWhiteSpace(VariableName))
            {
                throw new ReportExecutionException($"{Describe()} has no variable name.");
            }

            object data;
            try
            {
                data = await LoadAsync(context).ConfigureAwait(false);
            }
            catch (ReportExecutionException)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new ReportExecutionException($"{Describe()} could not load its data: {ex.Message}", ex);
            }

            // the variable belongs to the scope of the flow: the following elements of the same flow see it
            context.Scope.Set(VariableName.Trim(), data);
        }

        /// <summary>
        /// Loads the data
        /// </summary>
        /// <param name="context">the flow context, with services and plugin factory in its execution context</param>
        /// <returns>the data</returns>
        protected abstract Task<object> LoadAsync(FlowContext context);

        /// <summary>
        /// Loads the data without setting the variable (sample data in the designer, <see cref="Design.ReportPreview.LoadSampleAsync"/>)
        /// </summary>
        internal Task<object> LoadForDesignAsync(FlowContext context) => LoadAsync(context);

        /// <summary>
        /// Gets the type of the data this source loads, for completion and checks in the designer; null when unknown (then
        /// the sample data of the same name is used, if there is one)
        /// </summary>
        public virtual Type GetDesignType() => null;
    }
}
