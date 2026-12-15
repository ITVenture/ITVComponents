using System;
using System.Collections.Generic;
using System.Linq;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;

namespace ITVComponents.SimpleReporting.PdfSharp.Internal
{
    /// <summary>
    /// Manages the optional content groups (pdf layers) of a document. PDFsharp has no high-level api for layers,
    /// therefore the catalog's /OCProperties dictionary is maintained here directly.
    /// </summary>
    internal class OptionalContentRegistry
    {
        private readonly PdfDocument document;

        private PdfDictionary ocProperties;

        private PdfArray ocgs;

        private PdfDictionary defaultConfig;

        /// <summary>
        /// Initializes a new instance of the OptionalContentRegistry class
        /// </summary>
        /// <param name="document">the document whose layers are managed</param>
        public OptionalContentRegistry(PdfDocument document)
        {
            this.document = document;
            var catalog = document.Internals.Catalog;
            ocProperties = catalog.Elements.GetDictionary("/OCProperties");
            if (ocProperties != null)
            {
                ocgs = ocProperties.Elements.GetArray("/OCGs");
                defaultConfig = ocProperties.Elements.GetDictionary("/D");
            }
        }

        /// <summary>
        /// Gets all optional content groups that already exist in the document, keyed by their name
        /// </summary>
        /// <returns>a list of name/ocg pairs. Names are not guaranteed to be unique</returns>
        public IEnumerable<KeyValuePair<string, PdfDictionary>> GetExistingGroups()
        {
            if (ocgs == null)
            {
                yield break;
            }

            for (int i = 0; i < ocgs.Elements.Count; i++)
            {
                var ocg = ocgs.Elements.GetDictionary(i);
                if (ocg != null)
                {
                    yield return new KeyValuePair<string, PdfDictionary>(ocg.Elements.GetString("/Name"), ocg);
                }
            }
        }

        /// <summary>
        /// Creates a new optional content group and registers it in the document catalog
        /// </summary>
        /// <param name="name">the name of the layer as shown in the viewer</param>
        /// <param name="view">indicates whether the layer is initially visible</param>
        /// <param name="print">indicates whether the layer is printed</param>
        /// <returns>the indirect ocg dictionary</returns>
        public PdfDictionary CreateGroup(string name, bool view, bool print)
        {
            EnsureStructure();
            var ocg = new PdfDictionary(document);
            ocg.Elements.SetName("/Type", "/OCG");
            ocg.Elements.SetString("/Name", name);
            var printUsage = new PdfDictionary(document);
            printUsage.Elements.SetName("/Subtype", "/Print");
            printUsage.Elements.SetName("/PrintState", print ? "/ON" : "/OFF");
            var usage = new PdfDictionary(document);
            usage.Elements["/Print"] = printUsage;
            ocg.Elements["/Usage"] = usage;
            document.Internals.AddObject(ocg);

            ocgs.Elements.Add(ocg.Reference);
            GetOrCreateArray(defaultConfig, "/Order").Elements.Add(ocg.Reference);
            GetOrCreateArray(defaultConfig, view ? "/ON" : "/OFF").Elements.Add(ocg.Reference);
            GetOrCreatePrintAutoState().Elements.Add(ocg.Reference);
            return ocg;
        }

        /// <summary>
        /// Gets the resource name under which the given ocg is registered in the /Properties resources of a page. Registers it if required
        /// </summary>
        /// <param name="page">the page on which the ocg is used</param>
        /// <param name="ocg">the optional content group</param>
        /// <returns>the resource name including the leading slash</returns>
        public static string GetPropertyName(PdfPage page, PdfDictionary ocg)
        {
            var resources = page.Resources;
            var properties = resources.Elements.GetDictionary("/Properties");
            if (properties == null)
            {
                properties = new PdfDictionary(page.Owner);
                resources.Elements["/Properties"] = properties;
            }

            foreach (var key in properties.Elements.Keys)
            {
                var reference = properties.Elements[key] as PdfReference;
                if (reference != null && ReferenceEquals(reference.Value, ocg))
                {
                    return key;
                }
            }

            int id = 1;
            string name;
            do
            {
                name = $"/ITVOC{id++}";
            } while (properties.Elements.ContainsKey(name));

            properties.Elements.SetReference(name, ocg);
            return name;
        }

        private void EnsureStructure()
        {
            if (ocProperties == null)
            {
                ocProperties = new PdfDictionary(document);
                document.Internals.Catalog.Elements["/OCProperties"] = ocProperties;
            }

            if (ocgs == null)
            {
                ocgs = new PdfArray(document);
                ocProperties.Elements["/OCGs"] = ocgs;
            }

            if (defaultConfig == null)
            {
                defaultConfig = new PdfDictionary(document);
                ocProperties.Elements["/D"] = defaultConfig;
            }
        }

        private PdfArray GetOrCreatePrintAutoState()
        {
            var autoStates = GetOrCreateArray(defaultConfig, "/AS");
            for (int i = 0; i < autoStates.Elements.Count; i++)
            {
                var entry = autoStates.Elements.GetDictionary(i);
                if (entry != null && entry.Elements.GetName("/Event") == "/Print")
                {
                    return GetOrCreateArray(entry, "/OCGs");
                }
            }

            var printEntry = new PdfDictionary(document);
            printEntry.Elements.SetName("/Event", "/Print");
            var categories = new PdfArray(document);
            categories.Elements.Add(new PdfName("/Print"));
            printEntry.Elements["/Category"] = categories;
            var retVal = new PdfArray(document);
            printEntry.Elements["/OCGs"] = retVal;
            autoStates.Elements.Add(printEntry);
            return retVal;
        }

        private PdfArray GetOrCreateArray(PdfDictionary owner, string key)
        {
            var retVal = owner.Elements.GetArray(key);
            if (retVal == null)
            {
                retVal = new PdfArray(document);
                owner.Elements[key] = retVal;
            }

            return retVal;
        }
    }
}
