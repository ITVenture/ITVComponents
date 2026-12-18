using ITVComponents.TypeConversion;
using ITVComponents.WebCoreToolkit.EntityFramework.DataSources;
using ITVComponents.WebCoreToolkit.EntityFramework.Extensions;
using ITVComponents.WebCoreToolkit.EntityFramework.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.Options.Diagnostics;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Abstractions;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Options;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries
{
    /// <summary>
    /// The catalog over <see cref="ReportQueryContext"/>. Runs the queries through the data sources of the toolkit: Linq on a
    /// DbContext (NativeScriptHelper, like the diagnostics queries), SQL on a DynamicDataAdapter
    /// </summary>
    internal sealed class ReportQueryCatalog : IReportQueryCatalog
    {
        private readonly IDbContextFactory<ReportQueryContext> contextFactory;
        private readonly IReportQueryAccess access;
        private readonly ReportQueryRunner runner;
        private readonly ILogger<ReportQueryCatalog> logger;

        public ReportQueryCatalog(IDbContextFactory<ReportQueryContext> contextFactory, IReportQueryAccess access, ReportQueryRunner runner,
            ILogger<ReportQueryCatalog> logger)
        {
            this.contextFactory = contextFactory;
            this.access = access;
            this.runner = runner;
            this.logger = logger;
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<ReportQueryInfo>> GetAvailableAsync(CancellationToken cancellationToken = default)
        {
            var queries = await LoadAssignedAsync(null, cancellationToken).ConfigureAwait(false);
            return queries.Where(IsPermitted).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).Select(ToInfo).ToList();
        }

        /// <inheritdoc />
        public async Task<ReportQueryInfo?> GetAsync(string name, CancellationToken cancellationToken = default)
        {
            var query = await FindAvailableAsync(name, cancellationToken).ConfigureAwait(false);
            return query != null ? ToInfo(query) : null;
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<object>> ExecuteAsync(string name, IDictionary<string, object?> arguments, CancellationToken cancellationToken = default)
        {
            var query = await FindAvailableAsync(name, cancellationToken).ConfigureAwait(false)
                        ?? throw new ReportQueryException($"The report query '{name}' is not available.");
            var definition = ToDefinition(query);
            var converted = ConvertArguments(query, arguments ?? new Dictionary<string, object?>());
            try
            {
                return runner.Run(definition, converted, null, out _, cancellationToken);
            }
            catch (ReportQueryException ex)
            {
                throw new ReportQueryException($"The report query '{name}' could not be run: {ex.Message}", ex);
            }
        }

        private async Task<ReportQuery?> FindAvailableAsync(string name, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                logger.LogDebug("A report query without name was requested.");
                return null;
            }

            var candidates = await LoadAssignedAsync(name, cancellationToken).ConfigureAwait(false);
            var query = candidates.FirstOrDefault();
            if (query == null)
            {
                logger.LogDebug("The report query {Query} does not exist or is not assigned to the current tenant or its ancestors.", name);
                return null;
            }

            if (!IsPermitted(query))
            {
                return null;
            }

            return query;
        }

        private async Task<List<ReportQuery>> LoadAssignedAsync(string? name, CancellationToken cancellationToken)
        {
            var tenantId = access.CurrentTenantId;
            if (tenantId == null)
            {
                logger.LogDebug("No current tenant, no report query is available.");
                return new List<ReportQuery>();
            }

            var current = tenantId.Value;
            var ancestors = access.AncestorsOf(current).ToArray();
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var query = db.ReportQueries.AsNoTracking().Include(n => n.Parameters)
                .Where(q => q.Assignments.Any(a => a.TenantId == current || a.Inheritable && ancestors.Contains(a.TenantId)));
            if (name != null)
            {
                query = query.Where(q => q.Name == name);
            }

            return await query.ToListAsync(cancellationToken).ConfigureAwait(false);
        }

        private bool IsPermitted(ReportQuery query)
        {
            if (!string.IsNullOrWhiteSpace(query.RequiredFeature) && !access.HasFeature(query.RequiredFeature))
            {
                logger.LogDebug("The report query {Query} needs the feature {Feature}, which the current tenant does not have.", query.Name, query.RequiredFeature);
                return false;
            }

            if (!string.IsNullOrWhiteSpace(query.RequiredPermission) && !access.HasPermission(query.RequiredPermission))
            {
                logger.LogDebug("The report query {Query} needs the permission {Permission}, which the current user does not have.", query.Name, query.RequiredPermission);
                return false;
            }

            return true;
        }

        private static Dictionary<string, object> ConvertArguments(ReportQuery query, IDictionary<string, object?> arguments)
        {
            var retVal = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var parameter in query.Parameters)
            {
                if (!arguments.TryGetValue(parameter.ParameterName, out var value) || value == null || value is string { Length: 0 })
                {
                    // left out: the definition fills in the default or rejects a missing required argument
                    continue;
                }

                if (value is string)
                {
                    // texts are read with the format of the parameter by the definition
                    retVal[parameter.ParameterName] = value;
                    continue;
                }

                var target = ClrType(parameter.ParameterType);
                var converted = TypeConverter.TryConvert(value, target);
                if (converted == null || !target.IsInstanceOfType(converted))
                {
                    throw new ReportQueryException($"The argument {parameter.ParameterName} of the report query '{query.Name}' can not be converted from {value.GetType().Name} to {target.Name}.");
                }

                retVal[parameter.ParameterName] = converted;
            }

            return retVal;
        }

        private static Type ClrType(QueryParameterTypes type)
        {
            return type switch
            {
                QueryParameterTypes.Boolean => typeof(bool),
                QueryParameterTypes.DateTime => typeof(DateTime),
                QueryParameterTypes.Double => typeof(double),
                QueryParameterTypes.Int32 => typeof(int),
                QueryParameterTypes.Int64 => typeof(long),
                _ => typeof(string)
            };
        }

        private static DiagnosticsQueryDefinition ToDefinition(ReportQuery query)
        {
            return ReportQueryRunner.Definition(query.Name, query.DataSource, query.QueryText, query.AutoReturn, query.RequiredPermission,
                query.Parameters.OrderBy(n => n.SortOrder));
        }

        private static ReportQueryInfo ToInfo(ReportQuery query)
        {
            return new ReportQueryInfo(query.Name, query.Description,
                query.Parameters.OrderBy(n => n.SortOrder).ThenBy(n => n.ParameterName, StringComparer.Ordinal)
                    .Select(n => new ReportQueryParameterInfo(n.ParameterName, n.ParameterType, n.Optional, n.DefaultValue, n.Format)).ToList(),
                query.SampleResult);
        }
    }
}
