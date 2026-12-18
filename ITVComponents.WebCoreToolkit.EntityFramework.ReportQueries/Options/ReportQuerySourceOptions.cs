using ITVComponents.WebCoreToolkit.EntityFramework.Options;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Options
{
    /// <summary>
    /// The data sources report queries run against: factories by source key (<see cref="Models.ReportQuery.DataSource"/>),
    /// "*" for any key
    /// </summary>
    public class ReportQuerySourceOptions : ContextResolveOptions
    {
        /// <summary>
        /// Gets or sets whether a key without a factory of its own is looked up in the data sources of the diagnostics queries
        /// (the host registers its contexts there anyway). Default true
        /// </summary>
        public bool FallbackToDiagnosticsSources { get; set; } = true;

        /// <summary>Gets or sets the area passed to the factories</summary>
        public string? Area { get; set; }

        /// <summary>
        /// Gets or sets the most rows an ad hoc query of the administration reads (default 10000); the result says when there
        /// were more
        /// </summary>
        public int MaxAdHocRows { get; set; } = 10000;
    }
}
