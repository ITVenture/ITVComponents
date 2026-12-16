using System;
using System.Text.Json;
using ITVComponents.Reporting.Model;

namespace ITVComponents.Reporting.Serialization
{
    /// <summary>
    /// Reads and writes the markup (JSON) of a report
    /// </summary>
    public static class ReportMarkup
    {
        /// <summary>
        /// Writes a report as markup
        /// </summary>
        /// <param name="report">the report</param>
        /// <param name="registry">the registry knowing the element kinds the report uses</param>
        /// <returns>the markup</returns>
        public static string Write(ReportDefinition report, ReportElementRegistry registry)
        {
            if (report == null)
            {
                throw new ArgumentNullException(nameof(report));
            }

            try
            {
                return JsonSerializer.Serialize(report, registry.Options);
            }
            catch (NotSupportedException ex)
            {
                throw new ReportMarkupException($"The report contains an element whose kind is not registered: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Reads a report from markup
        /// </summary>
        /// <param name="markup">the markup</param>
        /// <param name="registry">the registry with the element kinds that may be used</param>
        /// <returns>the report</returns>
        /// <exception cref="ReportMarkupException">the markup is invalid, uses an unknown kind or a newer format</exception>
        public static ReportDefinition Read(string markup, ReportElementRegistry registry)
        {
            if (string.IsNullOrWhiteSpace(markup))
            {
                throw new ReportMarkupException("The markup is empty.");
            }

            ReportDefinition retVal;
            try
            {
                retVal = JsonSerializer.Deserialize<ReportDefinition>(markup, registry.Options);
            }
            catch (JsonException ex)
            {
                throw new ReportMarkupException($"The markup could not be read: {ex.Message}", ex);
            }
            catch (NotSupportedException ex)
            {
                throw new ReportMarkupException($"The markup could not be read: {ex.Message}", ex);
            }

            if (retVal == null)
            {
                throw new ReportMarkupException("The markup contains no report.");
            }

            if (retVal.FormatVersion > ReportDefinition.CurrentFormatVersion)
            {
                throw new ReportMarkupException($"The markup has format version {retVal.FormatVersion}; this version reads up to {ReportDefinition.CurrentFormatVersion}.");
            }

            return retVal;
        }
    }

    /// <summary>
    /// A markup could not be read or written
    /// </summary>
    public class ReportMarkupException : Exception
    {
        /// <summary>
        /// Initializes a new instance
        /// </summary>
        public ReportMarkupException(string message) : base(message)
        {
        }

        /// <summary>
        /// Initializes a new instance
        /// </summary>
        public ReportMarkupException(string message, Exception inner) : base(message, inner)
        {
        }
    }
}
