using System.Collections.Generic;
using System.Threading.Tasks;
using ITVComponents.Reporting.Execution;
using ITVComponents.Reporting.Model;

namespace ITVComponents.Reporting.Layout
{
    /// <summary>
    /// What a flow element gets while it generates: the execution context, the scope it runs in, the width of the content
    /// area and the output it writes to
    /// </summary>
    public sealed class FlowContext
    {
        /// <summary>
        /// Initializes a new flow context
        /// </summary>
        public FlowContext(ReportExecutionContext execution, ReportScope scope, float contentWidth, FlowOutput output)
        {
            Execution = execution;
            Scope = scope;
            ContentWidth = contentWidth;
            Output = output;
        }

        /// <summary>Gets the execution context</summary>
        public ReportExecutionContext Execution { get; }

        /// <summary>Gets the scope</summary>
        public ReportScope Scope { get; }

        /// <summary>Gets the width of the content area in mm</summary>
        public float ContentWidth { get; }

        /// <summary>Gets the output</summary>
        public FlowOutput Output { get; }

        /// <summary>
        /// Gets a context for another scope, writing to the same output
        /// </summary>
        public FlowContext WithScope(ReportScope scope) => new(Execution, scope, ContentWidth, Output);

        /// <summary>
        /// Gets a context writing to another output, in the same scope
        /// </summary>
        public FlowContext WithOutput(FlowOutput output) => new(Execution, Scope, ContentWidth, output);

        /// <summary>
        /// Generates the visible elements of a flow, in order
        /// </summary>
        public async Task GenerateAsync(IEnumerable<IFlowElement> elements)
        {
            if (elements == null)
            {
                return;
            }

            foreach (var element in elements)
            {
                Execution.Cancellation.ThrowIfCancellationRequested();
                if (element != null && Execution.IsVisible(element, Scope))
                {
                    await element.GenerateAsync(this).ConfigureAwait(false);
                }
            }
        }

        /// <summary>
        /// Gets the context for the positioned elements of a band
        /// </summary>
        public ElementContext ForElements() => new(Execution, Scope);
    }

    /// <summary>
    /// What a positioned element gets while it is arranged
    /// </summary>
    public sealed class ElementContext
    {
        /// <summary>
        /// Initializes a new element context
        /// </summary>
        public ElementContext(ReportExecutionContext execution, ReportScope scope, float? availableHeight = null)
        {
            Execution = execution;
            Scope = scope;
            AvailableHeight = availableHeight;
        }

        /// <summary>
        /// Gets the height left for the element in its band (the band has a maximum height), or null for no limit. A growing
        /// element stays within it; an element that does not fit is left out
        /// </summary>
        public float? AvailableHeight { get; }

        /// <summary>
        /// Gets a context with a limit for the height
        /// </summary>
        public ElementContext WithAvailableHeight(float? availableHeight) => new(Execution, Scope, availableHeight);

        /// <summary>Gets the execution context</summary>
        public ReportExecutionContext Execution { get; }

        /// <summary>Gets the scope</summary>
        public ReportScope Scope { get; }

        /// <summary>Evaluates an expression in the scope</summary>
        public object Evaluate(string expression) => Execution.Evaluate(expression, Scope);

        /// <summary>Fills in the placeholders of a text template in the scope</summary>
        public string Format(string template) => TextTemplate.Format(template, Scope, Execution);
    }

    /// <summary>
    /// Measures text the way the output draws it. The layout breaks texts into lines itself (with
    /// <see cref="TextMeasurement.WrapLines"/>), so every output draws the same lines
    /// </summary>
    public interface ITextMeasurer
    {
        /// <summary>
        /// Measures the width a single line of text takes in its box, including what the output keeps free beside it
        /// </summary>
        /// <param name="line">the line (no line breaks)</param>
        /// <param name="font">the font</param>
        /// <returns>the width in mm</returns>
        float MeasureWidth(string line, FontSpec font);

        /// <summary>
        /// Gets the distance of two lines of a font
        /// </summary>
        /// <param name="font">the font</param>
        /// <returns>the line height in mm</returns>
        float LineHeight(FontSpec font);
    }
}
