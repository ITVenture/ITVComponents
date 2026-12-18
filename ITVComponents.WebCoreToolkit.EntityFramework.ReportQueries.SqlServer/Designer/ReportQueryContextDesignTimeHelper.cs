using ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.SqlServer.Designer
{
    /// <summary>
    /// Design-Time-Factory fuer <c>dotnet ef</c> (Migrations-Generierung, SQL Server). Der
    /// <see cref="ReportQueryContext"/> hat keinen Mandantenfilter, das Modell kommt vollstaendig aus
    /// <see cref="ReportQueryModel.ConfigureReportQueries"/>. Die Verbindungszeichenfolge dient AUSSCHLIESSLICH der
    /// Migrations-Erzeugung; zur Laufzeit waehlt der Host Provider und Verbindung selbst (die Migrations-Assembly wird
    /// beim <c>UseSqlServer(..., MigrationsAssembly(...))</c> des Hosts referenziert).
    /// </summary>
    public class ReportQueryContextDesignTimeHelper : IDesignTimeDbContextFactory<ReportQueryContext>
    {
        /// <inheritdoc/>
        public ReportQueryContext CreateDbContext(string[] args)
        {
            var optionsBuilder = new DbContextOptionsBuilder<ReportQueryContext>();
            optionsBuilder.UseSqlServer(
                @"Server=(localdb)\mssqllocaldb;Database=IWCReportQueries;Trusted_Connection=True;",
                so => so.MigrationsAssembly(typeof(ReportQueryContextDesignTimeHelper).Assembly.FullName));
            return new ReportQueryContext(optionsBuilder.Options);
        }
    }
}
