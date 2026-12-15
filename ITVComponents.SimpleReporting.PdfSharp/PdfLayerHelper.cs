using PdfSharp.Pdf;

namespace ITVComponents.SimpleReporting.PdfSharp
{
    /// <summary>
    /// Associates an abstract reporting layer with its PDF optional content group (OCG)
    /// </summary>
    public class PdfLayerHelper
    {
        /// <summary>
        /// Gets or sets the abstract layer of the reporting engine
        /// </summary>
        public Layer Layer { get; set; }

        /// <summary>
        /// Gets or sets the (indirect) optional content group dictionary that represents the layer in the pdf
        /// </summary>
        public PdfDictionary OptionalContentGroup { get; set; }
    }
}
