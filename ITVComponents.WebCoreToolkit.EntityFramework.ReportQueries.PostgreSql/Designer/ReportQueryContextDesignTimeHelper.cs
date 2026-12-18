using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.PostgreSql.Designer
{
    /// <summary>
    /// Design-Time-Factory fuer <c>dotnet ef</c> (Migrations-Generierung, PostgreSQL). Der
    /// <see cref="ReportQueryContext"/> hat keinen Mandantenfilter, das Modell kommt vollstaendig aus
    /// <see cref="ReportQueryModel.ConfigureReportQueries"/>. Die Verbindungszeichenfolge dient AUSSCHLIESSLICH der
    /// Migrations-Erzeugung; zur Laufzeit waehlt der Host Provider und Verbindung selbst (die Migrations-Assembly wird
    /// beim <c>UseNpgsql(..., MigrationsAssembly(...))</c> des Hosts referenziert).
    /// </summary>
    public class ReportQueryContextDesignTimeHelper : IDesignTimeDbContextFactory<ReportQueryContext>
    {
        /// <inheritdoc/>
        public ReportQueryContext CreateDbContext(string[] args)
        {
            var optionsBuilder = new DbContextOptionsBuilder<ReportQueryContext>();
            optionsBuilder.UseNpgsql(
                "Host=localhost;Database=iwcreportqueries;Username=postgres;Password=postgres",
                so => so.MigrationsAssembly(typeof(ReportQueryContextDesignTimeHelper).Assembly.FullName));
            return new ReportQueryContext(optionsBuilder.Options);
        }
    }
}
