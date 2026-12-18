using System.Diagnostics;
using System.Text.Json;
using ITVComponents.Reporting.Design;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Abstractions;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Options;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Administration
{
    /// <summary>
    /// The administration over <see cref="ReportQueryContext"/> and <see cref="ReportQueryRunner"/>
    /// </summary>
    internal sealed class ReportQueryAdministration : IReportQueryAdministration
    {
        /// <summary>The label of the script buffer entries of ad hoc queries</summary>
        internal const string AdHocLabel = "AdHoc";

        /// <summary>How many rows of an ad hoc result become its sample</summary>
        private const int SampleRows = 20;

        private readonly IDbContextFactory<ReportQueryContext> contextFactory;
        private readonly IReportQueryAccess access;
        private readonly ReportQueryRunner runner;
        private readonly IServiceProvider services;
        private readonly IOptions<ReportQuerySourceOptions> options;
        private readonly ILogger<ReportQueryAdministration> logger;

        public ReportQueryAdministration(IDbContextFactory<ReportQueryContext> contextFactory, IReportQueryAccess access, ReportQueryRunner runner,
            IServiceProvider services, IOptions<ReportQuerySourceOptions> options, ILogger<ReportQueryAdministration> logger)
        {
            this.contextFactory = contextFactory;
            this.access = access;
            this.runner = runner;
            this.services = services;
            this.options = options;
            this.logger = logger;
        }

        /// <inheritdoc />
        public bool CanView => access.HasPermission(ReportQueryPermissions.View) || CanWrite;

        /// <inheritdoc />
        public bool CanWrite => access.HasPermission(ReportQueryPermissions.Write);

        /// <inheritdoc />
        public bool CanRunAdHoc => access.HasPermission(ReportQueryPermissions.AdHoc);

        /// <inheritdoc />
        public bool AcceptsAnyDataSource => runner.AcceptsAnyDataSource();

        /// <inheritdoc />
        public async Task<ReportQueryListPage> ListAsync(string? search, int skip, int take, CancellationToken cancellationToken = default)
        {
            Demand(CanView, "list the report queries");
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var query = db.ReportQueries.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(search))
            {
                var text = search.Trim();
                query = query.Where(n => n.Name.Contains(text) || (n.Description != null && n.Description.Contains(text)) || n.DataSource.Contains(text));
            }

            var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
            var items = await query.OrderBy(n => n.Name).Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, 500))
                .Select(n => new ReportQueryListItem(n.ReportQueryId, n.Name, n.Description, n.DataSource, n.Parameters.Count, n.Assignments.Count,
                    n.RequiredPermission, n.RequiredFeature))
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return new ReportQueryListPage(items, total);
        }

        /// <inheritdoc />
        public async Task<ReportQueryEdit?> GetAsync(int reportQueryId, CancellationToken cancellationToken = default)
        {
            Demand(CanView, "read a report query");
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var query = await db.ReportQueries.AsNoTracking().Include(n => n.Parameters).Include(n => n.Assignments)
                .FirstOrDefaultAsync(n => n.ReportQueryId == reportQueryId, cancellationToken).ConfigureAwait(false);
            return query == null ? null : ToEdit(query);
        }

        /// <inheritdoc />
        public async Task<ReportQueryEdit?> GetByNameAsync(string name, CancellationToken cancellationToken = default)
        {
            Demand(CanView, "read a report query");
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var query = await db.ReportQueries.AsNoTracking().Include(n => n.Parameters).Include(n => n.Assignments)
                .FirstOrDefaultAsync(n => n.Name == name, cancellationToken).ConfigureAwait(false);
            return query == null ? null : ToEdit(query);
        }

        /// <inheritdoc />
        public async Task<int> SaveAsync(ReportQueryEdit query, CancellationToken cancellationToken = default)
        {
            Demand(CanWrite, "save a report query");
            ArgumentNullException.ThrowIfNull(query);
            Validate(query);
            var name = query.Name.Trim();
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            if (await db.ReportQueries.AnyAsync(n => n.Name == name && n.ReportQueryId != query.ReportQueryId, cancellationToken).ConfigureAwait(false))
            {
                throw new ReportQueryException($"There is already a report query named '{name}'.");
            }

            ReportQuery entity;
            if (query.ReportQueryId == 0)
            {
                entity = new ReportQuery();
                db.ReportQueries.Add(entity);
            }
            else
            {
                entity = await db.ReportQueries.Include(n => n.Parameters).Include(n => n.Assignments)
                             .FirstOrDefaultAsync(n => n.ReportQueryId == query.ReportQueryId, cancellationToken).ConfigureAwait(false)
                         ?? throw new ReportQueryException($"The report query {query.ReportQueryId} does not exist (any more).");
                db.ReportQueryParameters.RemoveRange(entity.Parameters);
                db.ReportQueryAssignments.RemoveRange(entity.Assignments);
                entity.Parameters.Clear();
                entity.Assignments.Clear();
            }

            entity.Name = name;
            entity.Description = Empty(query.Description);
            entity.DataSource = query.DataSource.Trim();
            entity.QueryText = query.QueryText;
            entity.AutoReturn = query.AutoReturn;
            entity.RequiredPermission = Empty(query.RequiredPermission);
            entity.RequiredFeature = Empty(query.RequiredFeature);
            entity.SampleResult = Empty(query.SampleResult);
            entity.Parameters.AddRange(query.Parameters.Select((n, i) => new ReportQueryParameter
            {
                ParameterName = n.Name.Trim(), ParameterType = n.Type, Format = Empty(n.Format), Optional = n.Optional, DefaultValue = Empty(n.DefaultValue),
                SortOrder = i + 1
            }));
            entity.Assignments.AddRange(query.Assignments.Select(n => new ReportQueryAssignment { TenantId = n.TenantId, Inheritable = n.Inheritable }));
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Report query {Query} ({Id}) saved by {User}.", entity.Name, entity.ReportQueryId, UserName());
            return entity.ReportQueryId;
        }

        /// <inheritdoc />
        public async Task<bool> DeleteAsync(int reportQueryId, CancellationToken cancellationToken = default)
        {
            Demand(CanWrite, "delete a report query");
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var entity = await db.ReportQueries.FirstOrDefaultAsync(n => n.ReportQueryId == reportQueryId, cancellationToken).ConfigureAwait(false);
            if (entity == null)
            {
                logger.LogDebug("Report query {Id} was not deleted: it does not exist.", reportQueryId);
                return false;
            }

            db.ReportQueries.Remove(entity);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Report query {Query} ({Id}) deleted by {User}.", entity.Name, reportQueryId, UserName());
            return true;
        }

        /// <inheritdoc />
        public IReadOnlyList<string> GetDataSources()
        {
            Demand(CanView || CanRunAdHoc, "list the data sources");
            return runner.DataSourceKeys();
        }

        /// <inheritdoc />
        public IReadOnlyList<ReportQueryTenant> GetTenants()
        {
            Demand(CanView, "list the tenants");
            var reader = services.GetService<IAllTenantsReader>();
            if (reader == null)
            {
                logger.LogWarning("No IAllTenantsReader is registered; the report query administration offers no list of tenants.");
                return Array.Empty<ReportQueryTenant>();
            }

            return reader.ReadAllTenants().Select(n => new ReportQueryTenant(n.TenantId, n.TenantName))
                .OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <inheritdoc />
        public Task<AdHocQueryResult> RunAsync(AdHocQuery query, CancellationToken cancellationToken = default)
        {
            Demand(CanRunAdHoc, "run an ad hoc query");
            ArgumentNullException.ThrowIfNull(query);
            if (string.IsNullOrWhiteSpace(query.DataSource))
            {
                throw new ReportQueryException("Choose a data source.");
            }

            if (string.IsNullOrWhiteSpace(query.QueryText))
            {
                throw new ReportQueryException("The query is empty.");
            }

            ValidateParameters(query.Parameters);
            var limit = Math.Max(1, options.Value.MaxAdHocRows);
            var maxRows = Math.Clamp(query.MaxRows ?? limit, 1, limit);
            var definition = ReportQueryRunner.Definition(AdHocLabel, query.DataSource.Trim(), query.QueryText, query.AutoReturn, null,
                query.Parameters.Select(n => new ReportQueryParameter
                {
                    ParameterName = n.Name.Trim(), ParameterType = n.Type, Format = Empty(n.Format), Optional = n.Optional, DefaultValue = Empty(n.DefaultValue)
                }));
            var arguments = query.Arguments.Where(n => !string.IsNullOrEmpty(n.Value))
                .ToDictionary(n => n.Key, n => (object)n.Value!, StringComparer.Ordinal);

            var watch = Stopwatch.StartNew();
            var rows = runner.Run(definition, arguments, maxRows, out var truncated, cancellationToken);
            var (columns, table) = ResultTable.From(rows, logger);
            watch.Stop();
            logger.LogInformation("Ad hoc query on {Source} run by {User}: {Rows} rows{More} in {Elapsed} ms.", definition.DbContext, UserName(), rows.Count,
                truncated ? " (more not read)" : string.Empty, watch.ElapsedMilliseconds);
            var sample = SampleJson.From(rows.Take(SampleRows).ToList(), SampleRows).GetRawText();
            return Task.FromResult(new AdHocQueryResult(columns, table, truncated, watch.Elapsed, sample));
        }

        private void Validate(ReportQueryEdit query)
        {
            if (string.IsNullOrWhiteSpace(query.Name))
            {
                throw new ReportQueryException("The query needs a name.");
            }

            if (query.Name.Trim().Length > 128)
            {
                throw new ReportQueryException("The name is longer than 128 characters.");
            }

            if (string.IsNullOrWhiteSpace(query.DataSource))
            {
                throw new ReportQueryException("The query needs a data source.");
            }

            if (!runner.AcceptsAnyDataSource() && !runner.DataSourceKeys().Contains(query.DataSource.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                throw new ReportQueryException($"There is no data source '{query.DataSource.Trim()}'.");
            }

            if (string.IsNullOrWhiteSpace(query.QueryText))
            {
                throw new ReportQueryException("The query text is empty.");
            }

            ValidateParameters(query.Parameters);
            var twice = query.Assignments.GroupBy(n => n.TenantId).FirstOrDefault(n => n.Count() > 1);
            if (twice != null)
            {
                throw new ReportQueryException($"The tenant {twice.Key} is assigned twice.");
            }

            if (!string.IsNullOrWhiteSpace(query.SampleResult))
            {
                try
                {
                    using var document = JsonDocument.Parse(query.SampleResult, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                }
                catch (JsonException ex)
                {
                    throw new ReportQueryException($"The sample result is no valid JSON: {ex.Message}", ex);
                }
            }
        }

        private static void ValidateParameters(IEnumerable<ReportQueryEditParameter> parameters)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var parameter in parameters)
            {
                if (string.IsNullOrWhiteSpace(parameter.Name))
                {
                    throw new ReportQueryException("A parameter has no name.");
                }

                if (!names.Add(parameter.Name.Trim()))
                {
                    throw new ReportQueryException($"The parameter {parameter.Name.Trim()} is there twice.");
                }
            }
        }

        private void Demand(bool permitted, string what)
        {
            if (!permitted)
            {
                logger.LogWarning("{User} may not {What}.", UserName(), what);
                throw new UnauthorizedAccessException($"You may not {what}.");
            }
        }

        private string UserName() => services.GetService<IContextUserProvider>()?.User?.Identity?.Name ?? "(unknown user)";

        private static string? Empty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static ReportQueryEdit ToEdit(ReportQuery query)
        {
            return new ReportQueryEdit
            {
                ReportQueryId = query.ReportQueryId,
                Name = query.Name,
                Description = query.Description,
                DataSource = query.DataSource,
                QueryText = query.QueryText,
                AutoReturn = query.AutoReturn,
                RequiredPermission = query.RequiredPermission,
                RequiredFeature = query.RequiredFeature,
                SampleResult = query.SampleResult,
                Parameters = query.Parameters.OrderBy(n => n.SortOrder).ThenBy(n => n.ParameterName, StringComparer.Ordinal)
                    .Select(n => new ReportQueryEditParameter
                    {
                        Name = n.ParameterName, Type = n.ParameterType, Format = n.Format, Optional = n.Optional, DefaultValue = n.DefaultValue
                    }).ToList(),
                Assignments = query.Assignments.OrderBy(n => n.TenantId)
                    .Select(n => new ReportQueryEditAssignment { TenantId = n.TenantId, Inheritable = n.Inheritable }).ToList()
            };
        }
    }
}
