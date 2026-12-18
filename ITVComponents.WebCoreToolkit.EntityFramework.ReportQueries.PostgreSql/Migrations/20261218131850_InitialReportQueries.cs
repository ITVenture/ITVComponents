using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class InitialReportQueries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReportQueries",
                columns: table => new
                {
                    ReportQueryId = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Description = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    DataSource = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    QueryText = table.Column<string>(type: "text", nullable: false),
                    AutoReturn = table.Column<bool>(type: "boolean", nullable: false),
                    RequiredPermission = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    RequiredFeature = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    SampleResult = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReportQueries", x => x.ReportQueryId);
                });

            migrationBuilder.CreateTable(
                name: "ReportQueryAssignments",
                columns: table => new
                {
                    ReportQueryAssignmentId = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ReportQueryId = table.Column<int>(type: "integer", nullable: false),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    Inheritable = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReportQueryAssignments", x => x.ReportQueryAssignmentId);
                    table.ForeignKey(
                        name: "FK_ReportQueryAssignments_ReportQueries_ReportQueryId",
                        column: x => x.ReportQueryId,
                        principalTable: "ReportQueries",
                        principalColumn: "ReportQueryId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ReportQueryParameters",
                columns: table => new
                {
                    ReportQueryParameterId = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ReportQueryId = table.Column<int>(type: "integer", nullable: false),
                    ParameterName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ParameterType = table.Column<int>(type: "integer", nullable: false),
                    Format = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Optional = table.Column<bool>(type: "boolean", nullable: false),
                    DefaultValue = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReportQueryParameters", x => x.ReportQueryParameterId);
                    table.ForeignKey(
                        name: "FK_ReportQueryParameters_ReportQueries_ReportQueryId",
                        column: x => x.ReportQueryId,
                        principalTable: "ReportQueries",
                        principalColumn: "ReportQueryId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReportQueries_Name",
                table: "ReportQueries",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReportQueryAssignments_ReportQueryId_TenantId",
                table: "ReportQueryAssignments",
                columns: new[] { "ReportQueryId", "TenantId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReportQueryAssignments_TenantId",
                table: "ReportQueryAssignments",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ReportQueryParameters_ReportQueryId_ParameterName",
                table: "ReportQueryParameters",
                columns: new[] { "ReportQueryId", "ParameterName" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReportQueryAssignments");

            migrationBuilder.DropTable(
                name: "ReportQueryParameters");

            migrationBuilder.DropTable(
                name: "ReportQueries");
        }
    }
}
