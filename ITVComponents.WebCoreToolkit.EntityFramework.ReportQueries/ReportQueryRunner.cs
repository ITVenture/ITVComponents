using System.Collections;
using ITVComponents.WebCoreToolkit.EntityFramework.DataSources;
using ITVComponents.WebCoreToolkit.EntityFramework.Extensions;
using ITVComponents.WebCoreToolkit.EntityFramework.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.Options.Diagnostics;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Options;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries
{
    /// <summary>
    /// Runs query texts on the data sources of the toolkit: Linq on a DbContext (NativeScriptHelper, like the diagnostics
    /// queries), SQL on a DynamicDataAdapter. Shared by the catalog (stored queries) and the administration (ad hoc). Checks no
    /// permission: the callers do
    /// </summary>
    internal sealed class ReportQueryRunner
    {
        /// <summary>Prefix of the script label, so a report query never shares the script buffer entry of a diagnostics query of the same name</summary>
        internal const string ScriptLabelPrefix = "ReportQuery:";

        private readonly IServiceProvider services;
        private readonly IOptions<ReportQuerySourceOptions> sourceOptions;
        private readonly ILogger<ReportQueryRunner> logger;

        public ReportQueryRunner(IServiceProvider services, IOptions<ReportQuerySourceOptions> sourceOptions, ILogger<ReportQueryRunner> logger)
        {
            this.services = services;
            this.sourceOptions = sourceOptions;
            this.logger = logger;
        }

        /// <summary>
        /// Gets the keys of the registered data sources (own ones, then those of the diagnostics queries when falling back to
        /// them), without the wildcard
        /// </summary>
        public IReadOnlyList<string> DataSourceKeys()
        {
            var own = sourceOptions.Value;
            var keys = own.Factories.Keys.ToList();
            if (own.FallbackToDiagnosticsSources && services.GetService<IOptions<DiagnosticsSourceOptions>>()?.Value is { } diagnostics)
            {
                keys.AddRange(diagnostics.Factories.Keys);
            }

            return keys.Where(n => n != "*").Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// Gets whether any data source key is accepted (a wildcard factory is registered)
        /// </summary>
        public bool AcceptsAnyDataSource()
        {
            var own = sourceOptions.Value;
            if (own.Factories.ContainsKey("*"))
            {
                return true;
            }

            return own.FallbackToDiagnosticsSources && services.GetService<IOptions<DiagnosticsSourceOptions>>()?.Value is { } diagnostics
                                                    && diagnostics.Factories.ContainsKey("*");
        }

        /// <summary>
        /// Runs a query and reads its rows
        /// </summary>
        /// <param name="definition">the query</param>
        /// <param name="arguments">the arguments (texts are read with the format of the parameter, other values must have its type)</param>
        /// <param name="maxRows">the most rows read; null for all</param>
        /// <param name="truncated">whether there were more rows than <paramref name="maxRows"/></param>
        /// <param name="cancellationToken">cancels reading the rows</param>
        /// <exception cref="ReportQueryException">no data source for the key, or the query failed</exception>
        public List<object> Run(DiagnosticsQueryDefinition definition, IDictionary<string, object> arguments, int? maxRows, out bool truncated, CancellationToken cancellationToken)
        {
            truncated = false;
            using var source = OpenSource(definition.DbContext)
                               ?? throw new ReportQueryException($"No data source is registered for the key '{definition.DbContext}'.");
            var retVal = new List<object>();
            try
            {
                var rows = source.RunDiagnosticsQuery(definition, services.GetService<IContextUserProvider>()?.User!, services, arguments);
                if (rows == null)
                {
                    return retVal;
                }

                // read before the source (and the scope that owns it) goes away
                foreach (var row in rows)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (maxRows != null && retVal.Count >= maxRows)
                    {
                        truncated = true;
                        break;
                    }

                    retVal.Add(row);
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
            {
                throw new ReportQueryException($"The query could not be run: {ex.Message}", ex);
            }

            return retVal;
        }

        /// <summary>
        /// Builds the definition the data sources run
        /// </summary>
        /// <param name="label">the label of the script buffer entry (without prefix)</param>
        /// <param name="dataSource">the data source key</param>
        /// <param name="queryText">the query</param>
        /// <param name="autoReturn">whether the Linq text is an expression whose value is returned</param>
        /// <param name="permission">the permission written into the definition (informational)</param>
        /// <param name="parameters">the parameters in their order</param>
        public static DiagnosticsQueryDefinition Definition(string label, string dataSource, string queryText, bool autoReturn, string? permission,
            IEnumerable<ReportQueryParameter> parameters)
        {
            return new DiagnosticsQueryDefinition
            {
                DiagnosticsQueryName = $"{ScriptLabelPrefix}{label}",
                DbContext = dataSource,
                AutoReturn = autoReturn,
                QueryText = queryText,
                Permission = permission,
                Parameters = parameters.Select(n => new DiagnosticsQueryParameterDefinition
                {
                    ParameterName = n.ParameterName,
                    ParameterType = n.ParameterType,
                    Format = n.Format,
                    Optional = n.Optional,
                    DefaultValue = n.DefaultValue
                }).ToList()
            };
        }

        private IWrappedDataSource? OpenSource(string sourceKey)
        {
            var own = sourceOptions.Value;
            if (own.Factories.ContainsKey(sourceKey) || own.Factories.ContainsKey("*"))
            {
                return services.WrapDataSource(own, sourceKey, own.Area);
            }

            if (own.FallbackToDiagnosticsSources && services.GetService<IOptions<DiagnosticsSourceOptions>>()?.Value is { } diagnostics
                && services.WrapDataSource(diagnostics, sourceKey, own.Area) is { } fallback)
            {
                return fallback;
            }

            logger.LogError("No data source factory is registered for the key {Source}.", sourceKey);
            return null;
        }
    }
}
