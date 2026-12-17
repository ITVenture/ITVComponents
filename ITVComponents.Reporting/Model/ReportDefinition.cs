using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json;

namespace ITVComponents.Reporting.Model
{
    /// <summary>
    /// A report: page settings, the bands repeated on every page and the flow of the body. All measures are in mm
    /// </summary>
    public sealed class ReportDefinition
    {
        /// <summary>
        /// The version of the markup format this code writes
        /// </summary>
        public const int CurrentFormatVersion = 1;

        /// <summary>
        /// Gets or sets the version of the markup format. Written with every markup, so a later format can still read older reports
        /// </summary>
        [Browsable(false)]
        public int FormatVersion { get; set; } = CurrentFormatVersion;

        /// <summary>
        /// Gets or sets the name of the report
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the page settings
        /// </summary>
        public PageSettings Page { get; set; } = new();

        /// <summary>
        /// Gets or sets the layers the elements may be drawn on
        /// </summary>
        public List<LayerDefinition> Layers { get; set; } = new();

        /// <summary>
        /// Gets or sets the flow on top of every page. In continuous mode it is drawn once, at the top
        /// </summary>
        public List<IFlowElement> PageHeader { get; set; } = new();

        /// <summary>
        /// Gets or sets the flow at the bottom of every page. In continuous mode it is drawn once, after the body
        /// </summary>
        public List<IFlowElement> PageFooter { get; set; } = new();

        /// <summary>
        /// Gets or sets the flow of the report body
        /// </summary>
        public List<IFlowElement> Body { get; set; } = new();

        /// <summary>
        /// Gets or sets data for the preview in the designer: a JSON object whose properties become report parameters.
        /// Ignored when the report is executed for real
        /// </summary>
        [Browsable(false)]
        public JsonElement? SampleData { get; set; }
    }

    /// <summary>
    /// How the body is placed on pages
    /// </summary>
    public enum PageMode
    {
        /// <summary>Fixed page size; the body breaks onto as many pages as it needs</summary>
        Paged,

        /// <summary>
        /// One page as long as the content (continuous paper, receipt printers): the height of the page follows the content,
        /// nothing breaks. <see cref="PageSettings.Height"/> is the minimum height
        /// </summary>
        Continuous
    }

    /// <summary>
    /// The size and margins of the pages
    /// </summary>
    public sealed class PageSettings
    {
        /// <summary>Gets or sets how the body is placed on pages</summary>
        public PageMode Mode { get; set; } = PageMode.Paged;

        /// <summary>Gets or sets the page width (default A4)</summary>
        public float Width { get; set; } = 210;

        /// <summary>Gets or sets the page height (default A4). In continuous mode: the minimum height</summary>
        public float Height { get; set; } = 297;

        /// <summary>Gets or sets the margins</summary>
        public Margins Margins { get; set; } = new();
    }

    /// <summary>
    /// Page margins in mm
    /// </summary>
    public sealed class Margins
    {
        /// <summary>Gets or sets the left margin</summary>
        public float Left { get; set; } = 15;

        /// <summary>Gets or sets the top margin</summary>
        public float Top { get; set; } = 15;

        /// <summary>Gets or sets the right margin</summary>
        public float Right { get; set; } = 15;

        /// <summary>Gets or sets the bottom margin</summary>
        public float Bottom { get; set; } = 15;
    }

    /// <summary>
    /// A layer elements can be drawn on (in PDF: optional content)
    /// </summary>
    public sealed class LayerDefinition
    {
        /// <summary>Gets or sets the unique name of the layer</summary>
        public string Name { get; set; }

        /// <summary>Gets or sets whether the layer is drawn in front of the page content (otherwise behind it)</summary>
        public bool InFront { get; set; }

        /// <summary>Gets or sets whether the layer is shown on screen</summary>
        public bool Show { get; set; } = true;

        /// <summary>Gets or sets whether the layer is printed</summary>
        public bool Print { get; set; } = true;
    }
}
