using System.Text;
using System.Text.Json;
using ITVComponents.Reporting.Design;
using Microsoft.Extensions.Logging;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Reporting
{
    /// <summary>
    /// Offers the report queries the current user may run (<see cref="IReportQueryCatalog.GetAvailableAsync"/>) for
    /// <see cref="StoredQuerySource.QueryName"/>. Choosing one fills in the arguments in the order of its parameters (values of
    /// arguments with the same name stay), names the variable after the query when it has no name yet, and puts the sample
    /// result of the query into the sample data when there is none under that name. All of it is undone as one step
    /// </summary>
    public sealed class StoredQueryChoices : ReportChoiceProvider
    {
        private readonly IReportQueryCatalog catalog;
        private readonly ILogger<StoredQueryChoices> logger;

        /// <summary>
        /// Initializes a new instance
        /// </summary>
        public StoredQueryChoices(IReportQueryCatalog catalog, ILogger<StoredQueryChoices> logger)
        {
            this.catalog = catalog;
            this.logger = logger;
        }

        /// <inheritdoc />
        public override async Task<IReadOnlyList<ReportChoice>> GetChoicesAsync(ReportChoiceContext context)
        {
            var queries = await catalog.GetAvailableAsync(context.Cancellation).ConfigureAwait(false);
            return queries.Select(n => new ReportChoice(n.Name, null, n.Description)).ToList();
        }

        /// <inheritdoc />
        public override async Task ChooseAsync(ReportChoiceContext context, string? value)
        {
            if (context.Owner is not StoredQuerySource source)
            {
                await base.ChooseAsync(context, value).ConfigureAwait(false);
                return;
            }

            ReportQueryInfo? info = null;
            if (!string.IsNullOrWhiteSpace(value))
            {
                info = await catalog.GetAsync(value, context.Cancellation).ConfigureAwait(false);
                if (info == null)
                {
                    // entered by hand, or not available to this user: only the name is set
                    logger.LogDebug("Report query {Query} is not available to the current user; only its name is set.", value);
                }
            }

            var sample = info == null ? null : ParseSample(info);
            context.Model.Batch(() =>
            {
                source.QueryName = value;
                if (info == null)
                {
                    return;
                }

                var kept = source.Arguments
                    .Where(n => !string.IsNullOrWhiteSpace(n.Name))
                    .GroupBy(n => n.Name!.Trim(), StringComparer.Ordinal)
                    .ToDictionary(n => n.Key, n => n.First().Value, StringComparer.Ordinal);
                source.Arguments = info.Parameters
                    .Select(n => new StoredQueryArgument { Name = n.Name, Value = kept.TryGetValue(n.Name, out var expression) ? expression : null })
                    .ToList();
                if (string.IsNullOrWhiteSpace(source.VariableName))
                {
                    source.VariableName = VariableNameFor(info.Name);
                }

                var report = context.Model.Report;
                if (sample != null && !ReportPreview.HasSampleValue(report.SampleData, source.VariableName))
                {
                    report.SampleData = ReportPreview.WithSampleValue(report.SampleData, source.VariableName, sample);
                }
            });
        }

        /// <summary>
        /// Makes a variable name of the name of a query: letters and digits, words joined (<c>Open invoices</c> becomes
        /// <c>OpenInvoices</c>)
        /// </summary>
        internal static string VariableNameFor(string queryName)
        {
            var retVal = new StringBuilder();
            bool upper = true;
            foreach (var c in queryName)
            {
                if (char.IsLetterOrDigit(c) || c == '_')
                {
                    if (retVal.Length == 0 && char.IsDigit(c))
                    {
                        retVal.Append('_');
                    }

                    retVal.Append(upper ? char.ToUpperInvariant(c) : c);
                    upper = false;
                }
                else
                {
                    upper = true;
                }
            }

            return retVal.Length == 0 ? "Data" : retVal.ToString();
        }

        private JsonElement? ParseSample(ReportQueryInfo info)
        {
            if (string.IsNullOrWhiteSpace(info.SampleResult))
            {
                return null;
            }

            try
            {
                using var document = JsonDocument.Parse(info.SampleResult, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                return document.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                logger.LogWarning(ex, "The sample result of report query {Query} is no valid JSON; no sample data is set.", info.Name);
                return null;
            }
        }
    }
}
