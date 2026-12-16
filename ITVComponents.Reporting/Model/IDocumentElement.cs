using System.Threading.Tasks;
using ITVComponents.Reporting.Execution;
using ITVComponents.Reporting.Layout;

namespace ITVComponents.Reporting.Model
{
    /// <summary>
    /// The root of every element of a report
    /// </summary>
    /// <remarks>
    /// In the markup an element is written with the property <c>"kind"</c>, whose value is the name it was registered with
    /// (<see cref="Serialization.ReportElementRegistry"/>). Elements of extensions register themselves under their own kinds;
    /// a markup that uses a kind nobody registered cannot be read.
    /// </remarks>
    public interface IDocumentElement
    {
        /// <summary>
        /// Gets or sets the name of the element, as the designer shows it. Optional
        /// </summary>
        string Name { get; set; }

        /// <summary>
        /// Gets or sets a condition: the element is left out when it is false. Null or empty means always
        /// </summary>
        string VisibleWhen { get; set; }
    }

    /// <summary>
    /// An element of the vertical flow of a report: a band, a loop, a section, a page break, a data source
    /// </summary>
    public interface IFlowElement : IDocumentElement
    {
        /// <summary>
        /// Produces the blocks of this element in the flow. Visibility is checked by the caller
        /// </summary>
        /// <param name="context">the flow context: execution context, current scope and the output</param>
        Task GenerateAsync(FlowContext context);
    }

    /// <summary>
    /// An element placed inside a band, at a position relative to the top-left corner of the band (in mm)
    /// </summary>
    public interface IPositionedElement : IDocumentElement
    {
        /// <summary>Gets or sets the distance from the left edge of the band</summary>
        float X { get; set; }

        /// <summary>Gets or sets the distance from the top edge of the band</summary>
        float Y { get; set; }

        /// <summary>Gets or sets the width</summary>
        float Width { get; set; }

        /// <summary>Gets or sets the designed height. A growing element may take more</summary>
        float Height { get; set; }

        /// <summary>Gets or sets the layer the element is drawn on, or null for the page itself</summary>
        string Layer { get; set; }

        /// <summary>
        /// Evaluates and measures the element for the current scope
        /// </summary>
        /// <param name="context">the execution context with the current scope</param>
        /// <returns>the height the element takes and what it draws, relative to its own top-left corner</returns>
        ArrangedElement Arrange(ElementContext context);
    }
}
