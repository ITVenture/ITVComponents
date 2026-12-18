namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Administration
{
    /// <summary>
    /// Maintains the stored report queries and runs queries ad hoc. Every member checks its permission
    /// (<see cref="ReportQueryPermissions"/>) and throws <see cref="UnauthorizedAccessException"/> without it
    /// </summary>
    public interface IReportQueryAdministration
    {
        /// <summary>Gets whether the current user may see the stored queries</summary>
        bool CanView { get; }

        /// <summary>Gets whether the current user may change the stored queries</summary>
        bool CanWrite { get; }

        /// <summary>Gets whether the current user may run queries ad hoc</summary>
        bool CanRunAdHoc { get; }

        /// <summary>
        /// Lists the stored queries
        /// </summary>
        /// <param name="search">a text in name, description or data source; null for all</param>
        /// <param name="skip">rows to skip</param>
        /// <param name="take">rows to return</param>
        /// <param name="cancellationToken">cancels the operation</param>
        Task<ReportQueryListPage> ListAsync(string? search, int skip, int take, CancellationToken cancellationToken = default);

        /// <summary>
        /// Gets a stored query with parameters and assignments; null when there is none with the id
        /// </summary>
        Task<ReportQueryEdit?> GetAsync(int reportQueryId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Gets a stored query by its name; null when there is none
        /// </summary>
        Task<ReportQueryEdit?> GetByNameAsync(string name, CancellationToken cancellationToken = default);

        /// <summary>
        /// Creates (id 0) or updates a stored query, its parameters and assignments
        /// </summary>
        /// <returns>the id</returns>
        /// <exception cref="ReportQueryException">the query is invalid (name taken, unknown data source, invalid sample, ...)</exception>
        Task<int> SaveAsync(ReportQueryEdit query, CancellationToken cancellationToken = default);

        /// <summary>
        /// Deletes a stored query
        /// </summary>
        /// <returns>false when there was none with the id</returns>
        Task<bool> DeleteAsync(int reportQueryId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Gets the keys of the configured data sources
        /// </summary>
        IReadOnlyList<string> GetDataSources();

        /// <summary>
        /// Gets whether a data source key that is not listed is accepted too (a wildcard source is configured)
        /// </summary>
        bool AcceptsAnyDataSource { get; }

        /// <summary>
        /// Gets the tenants queries can be assigned to; empty when the host offers no list of tenants
        /// </summary>
        IReadOnlyList<ReportQueryTenant> GetTenants();

        /// <summary>
        /// Runs a query ad hoc
        /// </summary>
        /// <exception cref="ReportQueryException">no data source for the key, or the query failed</exception>
        Task<AdHocQueryResult> RunAsync(AdHocQuery query, CancellationToken cancellationToken = default);
    }
}
