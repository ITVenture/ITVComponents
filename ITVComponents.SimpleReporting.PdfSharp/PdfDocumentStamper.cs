using System;
using System.IO;
using System.Linq;
using ITVComponents.SimpleReporting.Config;
using ITVComponents.SimpleReporting.Objects;
using ITVComponents.SimpleReporting.PdfSharp.Internal;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace ITVComponents.SimpleReporting.PdfSharp
{
    /// <summary>
    /// Adds content to the pages of an existing pdf document using PDFsharp
    /// </summary>
    public class PdfDocumentStamper : PdfDocumentGenerator
    {
        private PdfDocument source;

        /// <summary>
        /// Gets a value indicating whether adding pages is supported by this Printer
        /// </summary>
        protected override bool AllowAddingPages => false;

        /// <summary>
        /// Gets a value indicating whether Block-Move operations are supported by this Printer
        /// </summary>
        protected override bool AllowBlockMoveOperations => false;

        /// <summary>
        /// Prepares the stamped file before it is edited
        /// </summary>
        /// <param name="fileName">the file to stamp</param>
        public void ReadDocument(string fileName)
        {
            using (var stream = File.Open(fileName, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                ReadDocument(stream);
            }
        }

        /// <summary>
        /// Prepares the stamped file before it is edited
        /// </summary>
        /// <param name="inputStream">the input stream of the stamped file</param>
        public void ReadDocument(Stream inputStream)
        {
            source?.Dispose();
            EnsureLicense();
            source = PdfReader.Open(inputStream, PdfDocumentOpenMode.Modify);
            for (int i = 0; i < source.PageCount; i++)
            {
                var page = source.Pages[i];
                var pg = new DocumentConfiguration($"Page{i + 1}", MinimumConfigurationRequirements, Configuration, new string[] { }, new Type[] { });
                var pr = TranslateToDrawing(new XRect(0, 0, page.Width.Point, page.Height.Point));
                pg.SetValue("PageRectangle", pr);
                pg.SetValue("Landscape", pr.Width > pr.Height);
                pg.SetValue("ContentArea", GetInnerFittingRect(pr, 60));
                Page p = GetPage();
                p.Config = pg;
                RegisterExistingPage(p);
            }
        }

        /// <summary>
        /// Returns the document that was read with ReadDocument
        /// </summary>
        protected override PdfDocument CreateDocument()
        {
            if (source == null)
            {
                throw new InvalidOperationException("ReadDocument must be called before the document can be stamped.");
            }

            var retVal = source;
            source = null;
            return retVal;
        }

        /// <summary>
        /// Gets the existing page with the given index
        /// </summary>
        protected override PdfPage GetTargetPage(int index, Page page)
        {
            return Document.Pages[index];
        }

        /// <summary>
        /// Re-uses layers of the existing document that have the same name and creates the missing ones
        /// </summary>
        internal override void InitializeLayers(OptionalContentRegistry registry)
        {
            var existing = registry.GetExistingGroups().ToArray();
            foreach (Layer layer in Layers)
            {
                var match = existing.FirstOrDefault(n => n.Key == layer.LayerName);
                PdfLayers.Add(new PdfLayerHelper
                {
                    Layer = layer,
                    OptionalContentGroup = match.Value ?? registry.CreateGroup(layer.LayerName, layer.Show, layer.Print)
                });
            }
        }
    }
}
