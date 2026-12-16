using ITVComponents.EFRepo.Extensions;
using ITVComponents.EFRepo.Helpers;
using ITVComponents.EFRepo.Options;
using ITVComponents.Json;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model;
using ITVComponents.WebCoreToolkit.EntityFramework.Helpers.Model;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Models.FlatTenantModels;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Helpers;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Helpers.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.TreeModels;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.VirtualModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.ComponentModel.Design;
using Microsoft.Data.SqlClient;
using System.Linq;
using TargetInterface = ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.IHierarchySecurityContext<ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.HierarchyTenant, string, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.User, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.Role, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.Permission, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.UserRole, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.RolePermission,
    ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.HierarchyTenantUser, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.RoleRole, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.GlobalRole, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.GlobalRolePermission, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.GRoleLRole, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.NavigationMenu, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.TenantNavigationMenu, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.DiagnosticsQuery,
    ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.DiagnosticsQueryParameter, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.TenantDiagnosticsQuery, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.DashboardWidget, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.DashboardParam,
    ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.DashboardWidgetLocalization, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.UserWidget
    , ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.CustomUserProperty, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.AssetTemplate, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.AssetTemplatePath, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.AssetTemplateGrant, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.AssetTemplateFeature,
    ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.SharedAsset, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.SharedAssetUserFilter, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.SharedAssetTenantFilter, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.ClientAppTemplate, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.AppPermission,
    ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.AppPermissionSet, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.ClientApp, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.ClientAppPermission, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model.ClientAppAccess,
    ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.TreeModels.HierarchyWebPlugin, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.TreeModels.HierarchyWebPluginConstant, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.TreeModels.HierarchyWebPluginGenericParameter,
    ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.TreeModels.HierarchySequence, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.TreeModels.HierarchyTenantSetting, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.TreeModels.HierarchyTenantFeatureActivation,
    ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.TreeModels.HierarchyExternalOAuthService, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.TreeModels.HierarchyExternalOAuthServiceState, ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.TreeModels.HierarchyExternalOAuthServiceTenantLogin,
    ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Helpers.Models.HierarchyTenantContextSecurityTrustConfig>;
namespace ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.SqlServer.SyntaxHelper
{
    public static class SqlColumnsSyntaxHelper
    {
        public static void ConfigureComputedColumns<TContext>(DbContextModelBuilderOptions<TContext> builderOptions)
        {
            // Kleingeschriebener Mandantenname als GESPEICHERTE Spalte, damit der eindeutige Schluessel
            // darauf liegen kann: PostgreSQL vergleicht sonst gross/klein unterschiedlich und liesse
            // 'Laden1' neben 'laden1' zu, waehrend der Code beide als denselben Mandanten liest.
            builderOptions.ConfigureComputedColumn<HierarchyTenant, string>(t => t.TenantNameLower,
                "lower(TenantName) persisted");
            builderOptions.ConfigureComputedColumn<NavigationMenu, string>(n => n.UrlUniqueness,
                "case when isnull(Url,'')='' and isnull(RefTag,'')='' then 'MENU__'+convert(varchar(10),NavigationMenuId) when isnull(Url,'')='' then RefTag else Url end persisted");
            builderOptions.ConfigureComputedColumn<Role, string>(r => r.RoleNameUniqueness,
                "'__T'+convert(varchar(10),TenantId)+'##'+RoleName persisted");
            builderOptions.ConfigureComputedColumn<Permission, string>(p => p.PermissionNameUniqueness,
                "case when TenantId is null then PermissionName else '__T'+convert(varchar(10),TenantId)+'##'+PermissionName end persisted");
            builderOptions.ConfigureComputedColumn<HierarchyWebPlugin, string>(w => w.PluginNameUniqueness,
                "case when TenantId is null then UniqueName else '__T'+convert(varchar(10),TenantId)+'##'+UniqueName end persisted");
            builderOptions.ConfigureComputedColumn<HierarchyWebPluginConstant, string>(c => c.NameUniqueness,
                "case when TenantId is null then Name else '__T'+convert(varchar(10),TenantId)+'##'+Name end persisted");
            builderOptions.ConfigureComputedColumn<HierarchyExternalOAuthService, string>(s => s.CalculatedUniqueServiceName, "case when TenantId is null then 'GLOBAL'+UniqueConnectionName else 'T'+convert(varchar(10),TenantId)+'-'+UniqueConnectionName end persisted");
            // Hoechstens EINE Plattform-Zeile (TenantId null) je Dienst. Der eindeutige Index ueber (OAuthServiceId,
            // TenantId) deckt das nicht ab: NULL gilt dort als verschieden (SQL Server filtert ihn sogar selbst auf
            // "TenantId IS NOT NULL"). Gefiltert und darum providerabhaengig - hier und nicht als Attribut.
            builderOptions.ConfigureEntity<HierarchyExternalOAuthServiceTenantLogin>(l => l.HasIndex(n => n.OAuthServiceId, "UQ_ExternalOAuthServicePlatformLogin")
                .IsUnique().HasFilter("[TenantId] IS NULL"));
            ConfigureVirtualTables(builderOptions);
        }

        public static void ConfigureVirtualTables(IContextModelBuilderOptions builderOptions)
        {
            ConfigureUpwardsTree(builderOptions);
            ConfigureDownwardsTree(builderOptions);
            ConfigureAccessTree(builderOptions);
            ConfigureUpwardsRoleTree(builderOptions);
            ConfigureDownwardsRoleTree(builderOptions);
        }

        public static void ConfigureUpwardsTree(IContextModelBuilderOptions builderOptions)
        {
            builderOptions.ConfigureEntity<UpwardsTenantView>(uu =>
                uu.ToView(GlobalDbObjectNaming.UpwardsTenantTreeView).HasNoKey());
        }

        public static void ConfigureAccessTree(IContextModelBuilderOptions builderOptions)
        {
            builderOptions.ConfigureEntity<UserAccessTree<string>>(uat => uat.ToView(GlobalDbObjectNaming.UserAccessTree).HasNoKey());
        }

        public static void ConfigureUpwardsRoleTree(
            IContextModelBuilderOptions builderOptions)
        {
            builderOptions.ConfigureDbFunction("GetUpwardsRoleTreeForId",
                m => m.HasName("GetUpwardsRoleTreeForId"));
            builderOptions.ConfigureDbFunction("GetUpwardsRoleTreeForLabels",
                m => m.HasName("GetUpwardsRoleTreeForLabels"));
            builderOptions.ConfigureDbFunction("GetUpwardsRoleTreeForIdByLeafId",
                m => m.HasName("GetUpwardsRoleTreeForIdByLeafId"));
            builderOptions.ConfigureDbFunction("GetUpwardsRoleTreeForLabelsByLeafId",
                m => m.HasName("GetUpwardsRoleTreeForLabelsByLeafId"));

            builderOptions.ConfigureEntity<UpwardsRoleUserView<string>>(b => b.HasNoKey().ToView(null));
            /*builderOptions.ConfigureEntity<UpwardsRoleUserView<string>>(pp =>
                pp.ToTable(GlobalDbObjectNaming.UpwardsRoleTreeView, b => b.ExcludeFromMigrations()).HasNoKey());*/
        }

        public static void ConfigureDownwardsTree(
            IContextModelBuilderOptions builderOptions)
        {
            builderOptions.ConfigureEntity<DownwardsTenantView>(dd =>
                dd.ToView(GlobalDbObjectNaming.DownwardsTenantTreeView).HasNoKey());
        }

        public static void ConfigureDownwardsRoleTree(
            IContextModelBuilderOptions builderOptions)
        {
            /*builderOptions.ConfigureDbFunction("GetDownwardsRoleTree",
                m => m.HasName("GetDownwardsRoleTree"));*/
            builderOptions.ConfigureEntity<DownwardsUserRoleView<string>>(b => b.HasNoKey().ToView(null));
            /*builderOptions.ConfigureEntity<DownwardsUserRoleView<string>>(puv =>
                puv.ToTable(GlobalDbObjectNaming.DownwardsRoleTreeView, b => b.ExcludeFromMigrations())
                    .HasNoKey());*/
        }

        public static void ConfigureMethods(IContextModelBuilderOptions bld)
        {
            bld.ConfigureMethod("SequenceNextVal", (DbContext c, string name, int tenantId) =>
            {
                var tmp = c.Database.SqlQuery<ValueTableModel<int>>($@"declare @vld table (Value int)
update {c.QualifiedObjectName("Sequences")} set CurrentValue = case when CurrentValue+StepSize<=MaxValue then CurrentValue+StepSize when CurrentValue+StepSize > MaxValue and Cycle=1 then MinValue else -1 end 
output inserted.CurrentValue Value
into @vld
where SequenceName = @name and TenantId = @tenantId
select * from @vld", new SqlParameter("@name", name),
                    new Microsoft.Data.SqlClient.SqlParameter("@tenantId", tenantId));
                return tmp.First().Value;
            });

            ConfigureChildTenantPermissionMethod(bld);
            ConfigureRoleTreeMethods(bld);
        }

        /// <summary>
        /// Die Zugriffe auf den Rollen-Baum, die sich nicht ueber einen blossen Objekt-Namen ausdruecken
        /// lassen und deshalb je Datenbank eine eigene Fassung brauchen.
        /// </summary>
        public static void ConfigureRoleTreeMethods(IContextModelBuilderOptions bld)
        {
            // Der Baum nach UNTEN. T-SQL ruft die Prozedur; eine Datenbank ohne
            // ergebnisliefernde Prozeduren setzt hier eine Funktion ein.
            bld.ConfigureMethod<Func<DbContext, string, bool, string, IEnumerable<DownwardsUserRoleView<string>>>>(
                GlobalDbObjectNaming.DownwardsTenantUserRolesMethod,
                (c, userId, userIdIsLabels, viewpointTenant) =>
                {
                    var sql = $"EXEC {c.QualifiedObjectName(GlobalDbObjectNaming.DownwardsRoleTreeProcName)} {{0}}, {{1}}, {{2}}";
                    return c.Set<DownwardsUserRoleView<string>>()
                        .FromSqlRaw(sql, userId, userIdIsLabels, viewpointTenant)
                        .ToList();
                });

            // Je Benutzer die naechstgelegenen Zeilen des Baums nach oben, gesucht ueber Kennzeichen.
            //
            // Ein Durchlauf statt zweier: die fruehere Form (Mindest-Level ermitteln, dann erneut
            // verknuepfen) rief die Baum-Funktion ZWEIMAL auf. RANK() OVER (PARTITION BY UserId ORDER BY
            // ParentLevel) waehlt die naechstgelegenen Zeilen je Benutzer in einem Durchgang - RANK und
            // nicht ROW_NUMBER, damit alle Gleichstaende auf der kleinsten Ebene erhalten bleiben, genau
            // wie beim frueheren MIN(ParentLevel) samt Gleichheits-Verknuepfung. Halbiert die Arbeit der
            // Funktion und den Speicherbedarf der Abfrage.
            //
            // Liefert bewusst IQueryable und materialisiert NICHT: der Aufrufer haengt einen Join an, und
            // der gehoert in dieselbe Abfrage. Ein Array hier wuerde den Zugriff wieder in zwei
            // Datenbankrunden zerlegen.
            bld.ConfigureMethod<Func<DbContext, string, string, int, IQueryable<UpwardsRoleUserView<string>>>>(
                GlobalDbObjectNaming.ClosestUpwardsRoleTreeByLabelsMethod,
                (c, labelsJson, forTenant, currentTenant) =>
                {
                    // The function lives in the schema of the context - identifiers can not be parameterized, so the qualified
                    // name goes into the statement as literal while the values stay parameters.
                    var treeFunction = c.QualifiedObjectName(GlobalDbObjectNaming.UpwardsRoleTreeForLabelsFunction);
                    var sql = $@"SELECT [UserId],[ParentTenantId],[ParentTenantName],[TenantUserId],[OutermostLeafTenantId],[OutermostLeafTenantName],[ParentLevel],[OutermostRoleId]
FROM (
    SELECT [UserId],[ParentTenantId],[ParentTenantName],[TenantUserId],[OutermostLeafTenantId],[OutermostLeafTenantName],[ParentLevel],[OutermostRoleId],
           RANK() OVER (PARTITION BY [UserId] ORDER BY [ParentLevel]) AS [__rnk]
    FROM {treeFunction}({{0}}, {{1}})
    WHERE [OutermostLeafTenantId] = {{2}}
) AS [x]
WHERE [x].[__rnk] = 1";
                    return c.Set<UpwardsRoleUserView<string>>().FromSqlRaw(sql, labelsJson, forTenant, currentTenant);
                });

            // The eligible tenants of a set of memberships, once per tenant. A tenant counts as direct when one of
            // the memberships sits on it; the ORDER BY stays in the statement so the collation decides, as before.
            bld.ConfigureMethod<Func<DbContext, string, IReadOnlyList<EligibleTenant>>>(
                GlobalDbObjectNaming.EligibleTenantsMethod,
                (c, tenantUserIdsJson) =>
                {
                    var sql = $@"SELECT t.[TenantId], t.[TenantName], t.[DisplayName],
       CAST(MAX(CASE WHEN e.[MemberTenantId] = e.[LeafTenantId] THEN 1 ELSE 0 END) AS bit) AS [DirectlyAssigned]
FROM {c.QualifiedObjectName(GlobalDbObjectNaming.EligibleTenantsFunction)}({{0}}) AS e
INNER JOIN {c.QualifiedObjectName("Tenants")} AS t ON t.[TenantId] = e.[LeafTenantId]
GROUP BY t.[TenantId], t.[TenantName], t.[DisplayName]
ORDER BY t.[DisplayName]";
                    return c.Database.SqlQueryRaw<EligibleTenant>(sql, tenantUserIdsJson).ToList();
                });
        }

        public static void ConfigureChildTenantPermissionMethod(IContextModelBuilderOptions bld)
        {
            /*oldStratStart*/
            /*var ctx = (TargetInterface)c;
                    var tmpUserQuery = GetRawUserQuery(ctx, userId, currentTenant, out var fullUserList);
                    var clr = fullUserList.Select(n => n.ResultingChildRoleId).ToArray();
                    var tmpRolePermissions = (from r in ctx.SecurityRoles.Where(n => clr.Contains(n.RoleId))
                        join rp in ctx.RolePermissions on new { r.TenantId, r.RoleId } equals new
                            { rp.TenantId, rp.RoleId }
                        join p in ctx.Permissions on rp.PermissionId equals p.PermissionId
                        where requiredPermissions.Contains(p.PermissionName)
                        select new { r.Tenant, r.RoleId }).ToList();

                    var rv = (from t in fullUserList
                        join urq in tmpUserQuery on t.TenantUserId equals urq.TenantUserId
                        join r in tmpRolePermissions on new { TenantId = t.ChildTenantId, RoleId = t.ResultingChildRoleId } equals new
                            { r.Tenant.TenantId, r.RoleId } select r.Tenant
                        ).Distinct().ToArray();

                    return rv;*/
            /*oldStratEnd -- copy into body */
            bld.ConfigureMethod<Func<DbContext, string, string, string[], HierarchyTenant[]>>(GlobalDbObjectNaming.ChildTenantsWithProc,
                (c, userId, currentTenant, requiredPermissions) =>
                {
                    var ctx = (TargetInterface)c;
                    var sql = $"exec {c.QualifiedObjectName(GlobalDbObjectNaming.ChildTenantsWithPermsProcName)} @UserId={{0}},@UserIsLabels=0,@ViewPointTenantName={{1}},@RequiredPermissionArray={{2}}";
                    return ChildTenantProcedureReader.ReadTenants(c, ctx.Tenants, sql,
                        userId, currentTenant, JsonHelper.ToJson(requiredPermissions, SerializationTypingMode.StaticTyping));
                });

            bld.ConfigureMethod<Func<DbContext, string[], string, string[], HierarchyTenant[]>>(GlobalDbObjectNaming.ChildTenantsWithProc,
                (c, userLabels, currentTenant, requiredPermissions) =>
                {
                    var ctx = (TargetInterface)c;
                    var sql = $"exec {c.QualifiedObjectName(GlobalDbObjectNaming.ChildTenantsWithPermsProcName)} @UserId={{0}},@UserIsLabels=1,@ViewPointTenantName={{1}},@RequiredPermissionArray={{2}}";
                    return ChildTenantProcedureReader.ReadTenants(c, ctx.Tenants, sql,
                        JsonHelper.ToJson(userLabels, SerializationTypingMode.StaticTyping), currentTenant, JsonHelper.ToJson(requiredPermissions, SerializationTypingMode.StaticTyping));
                });

            //--

            bld.ConfigureMethod<Func<DbContext, string, int?, string[], HierarchyTenant[]>>(GlobalDbObjectNaming.ChildTenantsWithProc,
                (c, userId, currentTenant, requiredPermissions) =>
                {
                    var ctx = (TargetInterface)c;
                    var sql = $"exec {c.QualifiedObjectName(GlobalDbObjectNaming.ChildTenantsWithPermsByVpIdProcName)} @UserId={{0}},@UserIsLabels=0,@ViewPointTenantId={{1}},@RequiredPermissionArray={{2}}";
                    return ChildTenantProcedureReader.ReadTenants(c, ctx.Tenants, sql,
                        userId, currentTenant, JsonHelper.ToJson(requiredPermissions, SerializationTypingMode.StaticTyping));
                });

            bld.ConfigureMethod<Func<DbContext, string[], int?, string[], HierarchyTenant[]>>(GlobalDbObjectNaming.ChildTenantsWithProc,
                (c, userLabels, currentTenant, requiredPermissions) =>
                {
                    var ctx = (TargetInterface)c;
                    var sql = $"exec {c.QualifiedObjectName(GlobalDbObjectNaming.ChildTenantsWithPermsByVpIdProcName)} @UserId={{0}},@UserIsLabels=1,@ViewPointTenantId={{1}},@RequiredPermissionArray={{2}}";
                    return ChildTenantProcedureReader.ReadTenants(c, ctx.Tenants, sql,
                        JsonHelper.ToJson(userLabels, SerializationTypingMode.StaticTyping), currentTenant, JsonHelper.ToJson(requiredPermissions, SerializationTypingMode.StaticTyping));
                });
        }

        /// <summary>
        /// Creates the views, functions and procedures of the tree-security model in the schema that the migration is applied to.
        /// The objects reference the schema-placeholder (<see cref="MigrationSchema.Placeholder"/>), that the schema-aware
        /// migrations sql-generator replaces with the configured schema (or dbo), when the migration is applied.
        /// </summary>
        /// <param name="migrationBuilder">the migration-builder of the current migration</param>
        public static void ConfigureViews(MigrationBuilder migrationBuilder)
        {
            ConfigureViews(migrationBuilder, MigrationSchema.Placeholder);
        }

        /// <summary>
        /// Creates the views, functions and procedures of the tree-security model in an explicit schema. Every object that is
        /// referenced inside the module bodies is qualified with this schema, so nothing binds to a same-named object in dbo.
        /// </summary>
        /// <param name="migrationBuilder">the migration-builder of the current migration</param>
        /// <param name="schema">the target schema</param>
        public static void ConfigureViews(MigrationBuilder migrationBuilder, string schema)
        {
            // TenantAccessTree depends on …Up/…Down/UpwardsTenantTree, so drop it first. It is (re)created further
            // below but was previously never dropped -> re-running ConfigureViews on an existing DB failed with
            // SQL 2714 (object already exists). Drop-if-exists makes the redeploy idempotent.
            migrationBuilder.Sql($"Drop View if exists [{schema}].[TenantAccessTree]");
            migrationBuilder.Sql($"Drop View if exists [{schema}].[TenantAccessTreeUp]");
            migrationBuilder.Sql($"Drop View if exists [{schema}].[TenantAccessTreeDown]");
            migrationBuilder.Sql($@"DROP VIEW if exists [{schema}].[UpwardsTenantTree]");
                migrationBuilder.Sql($@"DROP VIEW if exists [{schema}].[DownwardsTenantTree]");
                //migrationBuilder.Sql($@"DROP FUNCTION [{schema}].[GetUpwardsRoleTree]");
                migrationBuilder.Sql($@"DROP FUNCTION if exists [{schema}].[GetUpwardsRoleTreeForLabels]");
                migrationBuilder.Sql($@"DROP FUNCTION if exists [{schema}].[{GlobalDbObjectNaming.EligibleTenantsFunction}]");
                migrationBuilder.Sql($@"DROP FUNCTION if exists [{schema}].[GetUpwardsRoleTreeForId]");
                migrationBuilder.Sql($@"DROP PROCEDURE if exists [{schema}].[GetDownwardsRoleTreeProc]");
                migrationBuilder.Sql($@"DROP PROCEDURE if exists [{schema}].[GetChildTenantsWithPermsProc]");
                //--
                migrationBuilder.Sql($@"DROP FUNCTION if exists [{schema}].[GetUpwardsRoleTreeForLabelsByLeafId]");
                migrationBuilder.Sql($@"DROP FUNCTION if exists [{schema}].[GetUpwardsRoleTreeForIdByLeafId]");
                migrationBuilder.Sql($@"DROP PROCEDURE if exists [{schema}].[GetDownwardsRoleTreeByVpIdProc]");
                migrationBuilder.Sql($@"DROP PROCEDURE if exists [{schema}].[GetChildTenantsWithPermsByVpIdProc]");
                // Effective-role closure TVF is referenced by the role-tree functions/procs above -> drop it after them.
                migrationBuilder.Sql($@"DROP FUNCTION if exists [{schema}].[GetEffectiveTenantUserRoles]");
                // Anchored downwards tree: used by the two role-tree procedures above -> drop it after them, too.
                migrationBuilder.Sql($@"DROP FUNCTION if exists [{schema}].[GetDownwardsTenantTreeByTopmostId]");

            migrationBuilder.Sql($@"CREATE VIEW [{schema}].[UpwardsTenantTree]
AS
WITH r AS (SELECT   TenantId AS OutermostLeafTenantId, TenantName AS OutermostLeafTenantName, TenantId AS ParentTenantId, TenantName AS ParentTenantName, 1 AS ParentLevel, 
                           ParentTenantId AS NextParent
 FROM         [{schema}].[Tenants]
 UNION ALL
 SELECT   r_2.OutermostLeafTenantId, r_2.OutermostLeafTenantName, u.TenantId AS ParentTenantId, u.TenantName AS ParentTenantName, r_2.ParentLevel + 1 AS ParentLevel, 
                          u.ParentTenantId AS NextParent
 FROM         [{schema}].[Tenants] AS u INNER JOIN
                          r AS r_2 ON u.TenantId = r_2.NextParent)
SELECT   OutermostLeafTenantId, OutermostLeafTenantName, ParentTenantId, ParentTenantName, ParentLevel
FROM         r AS r_1");

            migrationBuilder.Sql($@"CREATE VIEW [{schema}].[DownwardsTenantTree]
AS
WITH r AS (SELECT   TenantId AS TopmostTenantId, TenantName AS TopmostTenantName, TenantId AS ChildTenantId, TenantName AS ChildTenantName, 1 AS ChildLevel
                             FROM         [{schema}].[Tenants]
                             UNION ALL
                             SELECT   r.TopmostTenantId, r.TopmostTenantName, u.TenantId AS ChildTenantId, u.TenantName AS ChildTenantName, r.ChildLevel + 1 AS ChildLevel
                             FROM         [{schema}].[Tenants] AS u INNER JOIN
                                                      r  ON r.ChildTenantId = u.ParentTenantId)
    SELECT   TopmostTenantId,TopmostTenantName, ChildTenantId, ChildTenantName, ChildLevel
     FROM         r");

            // Derselbe Baum nach unten, aber mit dem obersten Mandanten als PARAMETER - also mit der
            // Bedingung im ANKER statt hinterher.
            //
            // Die Sicht daneben bleibt, wie sie ist: kommt der Filter als Konstante, zieht der Planer
            // ihn von sich aus in den Anker. Kommt er aus einem JOIN - so in den beiden
            // Rollenbaum-Prozeduren, wo der Blickpunkt aus einer Tabellenvariablen stammt -, gelingt
            // ihm das nicht, und er baut den ganzen Baum. Gemessen an 10 000 Mandanten: der Schritt,
            // der die Kind-Mandanten des Blickpunkts einsammelt, kostete so 2,5 s statt 75 ms.
            //
            // Inline-TVF und nicht multi-statement: nur so wird sie in die aufrufende Abfrage
            // hineingezogen und der Parameter wirkt bis in den Anker.
            migrationBuilder.Sql($$"""
                                   CREATE FUNCTION [{{schema}}].[GetDownwardsTenantTreeByTopmostId] (@topmostTenantId int)
                                   RETURNS TABLE
                                   AS RETURN (
                                       WITH r AS (SELECT   TenantId AS TopmostTenantId, TenantName AS TopmostTenantName, TenantId AS ChildTenantId, TenantName AS ChildTenantName, 1 AS ChildLevel
                                                  FROM         [{{schema}}].[Tenants]
                                                  WHERE        TenantId = @topmostTenantId
                                                  UNION ALL
                                                  SELECT   r_2.TopmostTenantId, r_2.TopmostTenantName, u.TenantId AS ChildTenantId, u.TenantName AS ChildTenantName, r_2.ChildLevel + 1 AS ChildLevel
                                                  FROM         [{{schema}}].[Tenants] AS u INNER JOIN
                                                               r AS r_2 ON r_2.ChildTenantId = u.ParentTenantId)
                                       SELECT   TopmostTenantId, TopmostTenantName, ChildTenantId, ChildTenantName, ChildLevel
                                       FROM         r)
                                   """);

            migrationBuilder.Sql($$"""
                                   create view [{{schema}}].[TenantAccessTreeDown] as 
                                   with rDown as (select t.TenantId as TopmostTenantId, t.TenantName as TopmostTenantName, s.RoleId TopmostSecurityRole, tu.TenantUserId, tu.UserId,
                                   t.TenantId as ChildTenantId, t.TenantName as ChildTenantName, s.RoleId ChildTenantRole, s.RoleId NextParentRoleId, level = 1 from [{{schema}}].[Tenants] t
                                   inner join [{{schema}}].[TenantUsers] tu on tu.TenantId = t.TenantId
                                   inner join [{{schema}}].[SecurityRoles] s on s.TenantId = t.TenantId
                                   inner join [{{schema}}].[TenantUserRoles] tur on tur.TenantUserId = tu.TenantUserId and tur.RoleId = s.RoleId
                                   union all
                                   select r_2.TopmostTenantId, r_2.TopmostTenantName, r_2.TopmostSecurityRole, r_2.TenantUserId, r_2.UserId, 
                                   tc.TenantId as ChildTenantId, tc.TenantName as ChildTenantName, ts.RoleId ChildTenantRoleId, ts.RoleId NextParentRoleId, level+1 level
                                   from
                                   rDown r_2
                                   inner join [{{schema}}].[Tenants] tc on tc.ParentTenantId = r_2.ChildTenantId
                                   inner join [{{schema}}].[SecurityRoles] ts on ts.TenantId = tc.TenantId
                                   inner join [{{schema}}].[RoleRoles] tcr on tcr.PermittedRoleId = r_2.NextParentRoleId and tcr.PermissiveRoleId = ts.RoleId
                                   )
                                   
                                   select * from rDown
                                   """);

            migrationBuilder.Sql($$"""
                                   create view [{{schema}}].[TenantAccessTreeUp] as 
                                   with rUp as (select s.RoleId, s.RoleId ParentRoleId, s.TenantId, s.TenantId ParentTenantId, st.ParentTenantId as nextparent, s.RoleId as nextChildRole, level = 1 
                                   	   from 
                                   	   [{{schema}}].[SecurityRoles] s inner join [{{schema}}].[Tenants] st on st.TenantId = s.TenantId
                                   union all
                                   select r_2.RoleId, pr.RoleId ParentRoleId, r_2.TenantId, pr.TenantId ParentTenantId, pt.ParentTenantId as nextparent, pr.RoleId as nextChildRole, r_2.level+1 level 
                                   from rUp as r_2
                                   inner join [{{schema}}].[RoleRoles] roro on r_2.nextChildRole = roro.PermissiveRoleId
                                   inner join [{{schema}}].[SecurityRoles] pr on pr.RoleId = roro.PermittedRoleId and pr.TenantId =r_2.nextparent
                                   inner join [{{schema}}].[Tenants] ct on ct.TenantId = r_2.TenantId
                                   inner join [{{schema}}].[Tenants] pt on pt.TenantId = pr.TenantId and pr.TenantId = r_2.nextparent
                                   )
                                   select * from rUp
                                   """);

            migrationBuilder.Sql($$"""
                                   create view [{{schema}}].[TenantAccessTree] as 
                                   with ranked as (select t.OutermostLeafTenantId, OutermostLeafTenantName, t.ParentTenantId, t.ParentTenantName, t.ParentLevel, 
                                   					d.topmosttenantid, d.topmosttenantname, d.tenantuserid, d.userid, d.childtenantid, d.childtenantname, d.level, ROW_NUMBER() OVER (
                                               PARTITION BY d.userid, outermostleaftenantid, d.childtenantid
                                               ORDER BY t.parentlevel DESC  -- lokal gewinnt
                                           ) AS rn from [{{schema}}].[UpwardsTenantTree] t
                                   inner join [{{schema}}].[TenantAccessTreeDown] d on d.ChildTenantId = t.ParentTenantId 
                                   left outer join ([{{schema}}].[TenantAccessTreeUp] u  inner join [{{schema}}].[TenantUsers] tut on tut.tenantid = u.parenttenantid) on d.childtenantid = u.parenttenantid 
                                   and d.childtenantrole = u.parentRoleId and tut.UserId = d.userid and d.childtenantid = t.OutermostLeafTenantId
                                   )
                                   select OutermostLeafTenantId, OutermostLeafTenantName, ParentTenantId, ParentTenantName, ParentLevel, topmosttenantid, TopmostTenantName, tenantuserid, userid, childtenantid, childtenantname, case when [level] = 1 then CAST(1 as bit) else cast(0 as bit) end directAssign from ranked 
                                   where rn = 1
                                   """);

            if (false)
            {
                migrationBuilder.Sql($@"CREATE VIEW [{schema}].[UpwardsRoleTree]
AS
WITH r AS (SELECT   t.TenantId AS OutermostLeafTenantId, TenantName AS OutermostLeafTenantName, t.TenantId AS ParentTenantId, TenantName AS ParentTenantName, 1 AS ParentLevel, 
                           ParentTenantId AS NextParent, t.TenantId as CurParent, null as prevParent, sr.roleid as outermostrole, sr.roleid as currentrole
 FROM         [{schema}].[Tenants] t inner join [{schema}].[SecurityRoles] sr on sr.tenantid = t.TenantId
 UNION ALL
 SELECT   r_2.OutermostLeafTenantId, r_2.OutermostLeafTenantName, u.TenantId AS ParentTenantId, u.TenantName AS ParentTenantName, r_2.ParentLevel + 1 AS ParentLevel, 
                          u.ParentTenantId AS NextParent, u.tenantid as CurParent, r_2.curparent as prevParent, r_2.outermostrole, pr.roleid as currentrole
 FROM        [{schema}].[Tenants] AS u INNER JOIN
                          r AS r_2 ON u.TenantId = r_2.NextParent
						  inner join [{schema}].[SecurityRoles] pr on pr.tenantid = u.TenantId
						  inner join [{schema}].[SecurityRoles] cr on (cr.tenantid = r_2.CurParent and cr.roleid = r_2.currentrole) or cr.roleid = pr.RoleId
						  inner join [{schema}].[RoleRoles] roro on roro.PermissiveRoleId = cr.roleid and roro.PermittedRoleId = pr.RoleId)
SELECT   OutermostLeafTenantId, OutermostLeafTenantName, ParentTenantId, parenttenantname, parentlevel, tu.TenantUserId, u.id as UserId, OutermostRole OutermostRoleId
FROM         r AS r_1
inner join [{schema}].[SecurityRoles] pr on pr.roleid = r_1.currentrole
inner join [{schema}].[SecurityRoles] cr on cr.roleid = r_1.outermostrole
inner join [{schema}].[TenantUserRoles] tur on tur.roleid in (pr.roleid, cr.RoleId)
inner join [{schema}].[TenantUsers] tu on tu.tenantuserid = tur.TenantUserId
inner join [{schema}].[Users] u on u.id = tu.UserId");

                migrationBuilder.Sql($@"CREATE VIEW [{schema}].[DownwardsRoleTree]
as
WITH z AS (SELECT   t.TenantId AS TopmostTenantId, TenantName AS TopmostTenantName, t.TenantId AS ChildTenantId, TenantName AS ChildTenantName, 1 AS ChildLevel, 
                           sr.roleid as topmostRoleId, sr.roleid as currentrole, t.TenantId as currentTenant
 FROM         [{schema}].[Tenants] t inner join [{schema}].[SecurityRoles] sr on sr.tenantid = t.TenantId
 UNION ALL
 SELECT   z_2.TopmostTenantId, z_2.TopmostTenantName, u.TenantId AS ChildTenantId, u.TenantName AS ChildTenantName, z_2.ChildLevel + 1 AS ChildLevel, 
                          z_2.topmostRoleId, pr.roleid as currentrole, u.TenantId as currentTenant
 FROM        [{schema}].[Tenants] AS u INNER JOIN
                          z AS z_2 ON u.ParentTenantId= z_2.currentTenant
						  inner join [{schema}].[SecurityRoles] pr on pr.tenantid = u.TenantId
						  inner join [{schema}].[SecurityRoles] cr on (cr.tenantid = z_2.currentTenant and cr.roleid = z_2.currentrole) or cr.roleid = pr.RoleId
						  inner join [{schema}].[RoleRoles] roro on roro.PermissiveRoleId = pr.roleid and roro.PermittedRoleId = cr.RoleId)

SELECT   TopmostTenantId ViewPointTenantId, TopmostTenantName ViewPointTenantName, ChildTenantId, ChildTenantName, ChildLevel, r.TenantUserId, u.id as UserId,
cr.roleid ResultingChildRoleId, r.ParentTenantId TopmostTenantId, r.parentTenantName TopmostTenantName, r.ParentLevel as TopmostParentLevel
FROM         z AS z_1  
inner join [{schema}].[UpwardsRoleTree] r
on z_1.TopmostTenantId = r.OutermostLeafTenantId and z_1.topmostRoleId = r.OutermostRoleId
inner join [{schema}].[SecurityRoles] pr on pr.roleid = r.OutermostRoleId
inner join [{schema}].[SecurityRoles] cr on cr.roleid = z_1.currentrole
inner join [{schema}].[TenantUserRoles] tur on tur.roleid in (pr.roleid, cr.RoleId)
inner join [{schema}].[TenantUsers] tu on tu.tenantuserid = tur.TenantUserId and tu.tenantuserid = r.tenantuserid
inner join [{schema}].[Users] u on u.id = tu.UserId");
            }
            else
            {
                var drt = $$"""
                             Create Procedure [{{schema}}].[GetDownwardsRoleTreeProc] 
                             (	
                             	@pUserId NVARCHAR(256),
                             	@puserIsLabels bit,
                             	@pViewPoint nvarchar(256)
                             )
                             AS
                             begin
                             	declare @UserId nvarchar(256) = @pUserId
                             	declare @userIsLabels bit = @puserIsLabels
                             	declare @viewPoint nvarchar(256) = @pViewPoint
                             	declare @completeUpTree table(OutermostLeafTenantId int, OutermostLeafTenantName nvarchar(100), ParentTenantId int, ParentTenantName nvarchar(100), ParentRoleId int, ParentLevel int , TenantUserId int, UserId nvarchar(100), OutermostRoleId int)
                             	declare @completeUpTreeShrinker table(OutermostLeafTenantId int, OutermostLeafTenantName nvarchar(100), ParentLevel int, UserId nvarchar(100))
                             	declare @resultingUpTree table(OutermostLeafTenantId int, OutermostLeafTenantName nvarchar(100), ParentTenantId int, ParentTenantName nvarchar(100), ParentRoleId int, ParentLevel int , TenantUserId int, UserId nvarchar(100), OutermostRoleId int)
                             	if (@userIsLabels=1) begin
                             		insert into @completeUpTree select * from [{{schema}}].[GetUpwardsRoleTreeForLabels](@userid, @viewPoint) --group by OutermostLeafTenantId, OutermostLeafTenantName, UserId
                             	end else begin
                             		insert into @completeUpTree select * from [{{schema}}].[GetUpwardsRoleTreeForId](@userid, @viewPoint) --group by OutermostLeafTenantId, OutermostLeafTenantName, UserId
                             	end
                             	insert into @completeUpTreeShrinker (OutermostLeafTenantId, OutermostLeafTenantName, UserId, ParentLevel) select OutermostLeafTenantId, OutermostLeafTenantName, UserId, min(parentlevel) as parentLevel from @completeUpTree group by OutermostLeafTenantId, OutermostLeafTenantName, UserId
                             	insert into @resultingUpTree select b.* from @completeUpTreeShrinker a inner join @completeUpTree b on a.OutermostLeafTenantId = b.OutermostLeafTenantId and a.OutermostLeafTenantName = b.OutermostLeafTenantName and a.ParentLevel = b.ParentLevel and a.UserId = b.UserId
                             	declare @rawtree table (
                             		TopmostTenantId int, 
                             		TopmostTenantName nvarchar(100), 
                             		TopmostRoleId int,
                             		ViewpointTenantId int, 
                             		ViewpointTenantName nvarchar(100), 
                             		ChildTenantId int, 
                             		ChildTenantName nvarchar(100), 
                             		ChildLevel int, 
                             		UserId nvarchar(100), 
                             		OutermostRoleId int
                             	)
                             
                             	insert into @rawTree
                             	SELECT   ParentTenantId TopmostTenantId, ParentTenantName TopmostTenantName, ParentRoleId TopMostRoleId, a.OutermostLeafTenantId ViewpointTenantId, a.OutermostLeafTenantName ViewpointTenantName, d.childtenantid, d.ChildTenantName, d.ChildLevel, UserId, OutermostRoleId--OutermostLeafTenantId, OutermostLeafTenantName, ParentTenantId, parenttenantname, parentlevel, tu.TenantUserId, u.id as UserId, OutermostRole OutermostRoleId
                             	from @resultingUpTree a
                             	-- Anker-Fix: cross apply statt join auf die Sicht. Der Blickpunkt steht in einer
                             	-- Tabellenvariablen, und aus einem Join heraus zieht der Planer die Bedingung nicht in
                             	-- den Anker - er baute den ganzen Abwaertsbaum (2,5 s statt 75 ms bei 10 000 Mandanten).
                             	cross apply [{{schema}}].[GetDownwardsTenantTreeByTopmostId](a.OutermostLeafTenantId) d
                             	;
                             
                             	with r as (select s.RoleId, s.RoleId ParentRoleId, s.TenantId, s.TenantId ParentTenantId, st.ParentTenantId as nextparent, s.RoleId as nextChildRole, level = 1 from [{{schema}}].[SecurityRoles] s inner join [{{schema}}].[Tenants] st on st.TenantId = s.TenantId where s.TenantId in (select ChildTenantId from @rawtree)
                             union all
                             select r_2.RoleId, pr.RoleId ParentRoleId, r_2.TenantId, pr.TenantId ParentTenantId, pt.ParentTenantId as nextparent, pr.RoleId as nextChildRole, r_2.level+1 level from r as r_2
                             inner join [{{schema}}].[RoleRoles] roro on r_2.nextChildRole = roro.PermissiveRoleId
                             inner join [{{schema}}].[SecurityRoles] pr on pr.RoleId = roro.PermittedRoleId and pr.TenantId =r_2.nextparent
                             inner join [{{schema}}].[Tenants] ct on ct.TenantId = r_2.TenantId
                             inner join [{{schema}}].[Tenants] pt on pt.TenantId = pr.TenantId and pr.TenantId = r_2.nextparent)
                             
                             
                             -- Ohne Join auf den Aufwaertsbaum: r geht je Rekursionsschritt genau eine
                             -- Mandanten-Ebene hoch (pr.TenantId = r_2.nextparent), also IST r.level der
                             -- ParentLevel des Paares (r.TenantId, r.ParentTenantId), und die beiden Namen stehen
                             -- in Tenants. Der Join holte nur diese drei Werte - und kostete dafuer den ganzen
                             -- Baum: 2,0 s statt 105 ms bei 10 000 Mandanten, bei zeilengleichem Ergebnis.
                             SELECT   d.ViewpointTenantId, d.ViewpointTenantName, r.ParentTenantId TopmostTenantId, ptn.TenantName TopmostTenantName, r.TenantId ChildTenantId, ctn.TenantName ChildTenantName, tu.TenantUserId, u.id as UserId, r.RoleId ResultingChildRoleId, d.ChildLevel, r.level TopmostParentLevel from r
                             inner join [{{schema}}].[Tenants] ctn on ctn.TenantId = r.TenantId
                             inner join [{{schema}}].[Tenants] ptn on ptn.TenantId = r.ParentTenantId
                             inner join [{{schema}}].[TenantUsers] tu on tu.TenantId = r.ParentTenantId
                             inner join [{{schema}}].[Users] u on u.id = tu.UserId
                             inner join [{{schema}}].[SecurityRoles] cr on cr.TenantId = r.TenantId and cr.RoleId = r.RoleId
                             inner join [{{schema}}].[SecurityRoles] pr on pr.TenantId = r.ParentTenantId and pr.RoleId = r.ParentRoleId
                             cross apply (select top 1 1 as m from [{{schema}}].[GetEffectiveTenantUserRoles](tu.TenantUserId) er where er.RoleId = pr.RoleId) tur
                             inner join @rawtree d on d.TopmostTenantId = r.ParentTenantId and d.ChildTenantId = r.TenantId and d.UserId = u.Id and d.TopmostRoleId = pr.RoleId

                             end
                             """;
                var ctwp = $$"""
                           CREATE procedure [{{schema}}].[GetChildTenantsWithPermsProc]
                           (
                               @UserId nvarchar(100),
                           	@UserIsLabels bit,
                           	@ViewPointTenantName nvarchar(100),
                           	@RequiredPermissionArray nvarchar(max)
                           )
                           AS
                           BEGIN
                               declare @rtQuery table (ViewpointTenantId int, ViewpointTenantName nvarchar(100), TopmostTenantId int, TopmostTenantName nvarchar(100), ChildTenantId int, ChildTenantName nvarchar(100), TenantUserId int, UserId nvarchar(100), ResultingChildRoleId int, ChildLevel int, TopmostParentLevel int)
                           insert into @rtQuery
                           exec [{{schema}}].[GetDownwardsRoleTreeProc] @pUserId=@userId, @pUserIsLabels=@UserIsLabels, @pViewPoint = @ViewpointTenantName
                           declare @permRaw table([value] nvarchar(150))
                           insert into @permRaw ([value]) select value from openjson(@RequiredPermissionArray) with ([value] nvarchar(150) '$')
                           
                           declare @perm2T table(permissionId int, tenantId int)
                           insert into @perm2T select p.PermissionId, r.ChildTenantId TenantId from
                           @rtQuery r
                           inner join [{{schema}}].[RolePermissions] rp on rp.RoleId = r.ResultingChildRoleId
                           inner join [{{schema}}].[Permissions] p on p.PermissionId = rp.PermissionId
                           inner join @permRaw rqr on p.PermissionName = rqr.value
                           union 
                           select p.PermissionId, r.ChildTenantId TenantId from
                           @rtQuery r
                           inner join [{{schema}}].[GlobalToLocalRoles] rp on rp.LocalRoleId = r.ResultingChildRoleId
                           inner join [{{schema}}].[GlobalRolePermissions] grp on grp.GlobalRoleId = rp.GlobalRoleId
                           inner join [{{schema}}].[Permissions] p on p.PermissionId = grp.PermissionId
                           inner join @permRaw rqr on p.PermissionName = rqr.value
                           
                           select t.TenantId, t.ParentTenantId, t.TenantName, t.DisplayName, null TenantPassword, t.TimeZone, t.Culture, t.TenantTypeId, t.TenantDirty 
                           from @perm2T r
                           inner join [{{schema}}].[Tenants] t on t.TenantId = r.tenantId
                           group by t.TenantId, t.ParentTenantId, t.TenantName, t.DisplayName, t.TimeZone, t.Culture, t.TenantTypeId, t.TenantDirty
                           END
                           """;
                var urtIdFunc = $$"""
                                  CREATE FUNCTION [{{schema}}].[GetUpwardsRoleTreeForId] 
                                  (
                                  	@UserId NVARCHAR(256),
                                  	@FromLeaf nvarchar(256)
                                  )
                                  RETURNS TABLE --(OutermostLeafTenantId int, OutermostLeafTenantName nvarchar(150), ParentTenantId int, ParentTenantName nvarchar(150), ParentRoleId int, ParentLevel int , TenantUserId int, UserId nvarchar(400), OutermostRoleId int)
                                  AS 
                                  return (
                                         with r as (select s.RoleId, s.RoleId ParentRoleId, s.TenantId, s.TenantId ParentTenantId, st.ParentTenantId as nextparent, s.RoleId as nextChildRole, level = 1 from [{{schema}}].[SecurityRoles] s inner join [{{schema}}].[Tenants] st on st.TenantId = s.TenantId where (@FromLeaf is null or st.TenantName = @FromLeaf)
                                  union all
                                  select r_2.RoleId, pr.RoleId ParentRoleId, r_2.TenantId, pr.TenantId ParentTenantId, pt.ParentTenantId as nextparent, pr.RoleId as nextChildRole, r_2.level+1 level from r as r_2
                                  inner join [{{schema}}].[RoleRoles] roro on r_2.nextChildRole = roro.PermissiveRoleId
                                  inner join [{{schema}}].[SecurityRoles] pr on pr.RoleId = roro.PermittedRoleId and pr.TenantId =r_2.nextparent
                                  inner join [{{schema}}].[Tenants] ct on ct.TenantId = r_2.TenantId
                                  inner join [{{schema}}].[Tenants] pt on pt.TenantId = pr.TenantId and pr.TenantId = r_2.nextparent)
                                  
                                  
                                  select t.OutermostLeafTenantId, t.OutermostLeafTenantName, t.ParentTenantId, t.ParentTenantName, pr.RoleId ParentRoleId, t.ParentLevel, tu.TenantUserId, u.Id as UserId, cr.RoleId as OutermostRoleId from [{{schema}}].[UpwardsTenantTree] t
                                  inner join r on r.TenantId = t.OutermostLeafTenantId and r.ParentTenantId = t.ParentTenantId
                                  inner join [{{schema}}].[TenantUsers] tu on tu.TenantId = t.ParentTenantId
                                  inner join [{{schema}}].[Users] u on u.id = tu.UserId
                                  inner join [{{schema}}].[SecurityRoles] cr on cr.TenantId = r.TenantId and cr.RoleId = r.RoleId
                                  inner join [{{schema}}].[SecurityRoles] pr on pr.TenantId = r.ParentTenantId and pr.RoleId = r.ParentRoleId
                                  cross apply (select top 1 1 as m from [{{schema}}].[GetEffectiveTenantUserRoles](tu.TenantUserId) er where er.RoleId = pr.RoleId) tur
                                  where u.id = @userId  and (outermostleaftenantname = @FromLeaf or @FromLeaf is null)
                                  )
                                  """;
                var urtLblFunc = $$"""
                                   CREATE FUNCTION [{{schema}}].[GetUpwardsRoleTreeForLabels] 
                                   (
                                   	@UserId NVARCHAR(256),
                                   	@FromLeaf nvarchar(256)
                                   )
                                   RETURNS TABLE --(OutermostLeafTenantId int, OutermostLeafTenantName nvarchar(150), ParentTenantId int, ParentTenantName nvarchar(150), ParentRoleId int, ParentLevel int , TenantUserId int, UserId nvarchar(400), OutermostRoleId int)
                                   AS 
                                   return (
                                          with r as (select s.RoleId, s.RoleId ParentRoleId, s.TenantId, s.TenantId ParentTenantId, st.ParentTenantId as nextparent, s.RoleId as nextChildRole, level = 1 from [{{schema}}].[SecurityRoles] s inner join [{{schema}}].[Tenants] st on st.TenantId = s.TenantId where (@FromLeaf is null or st.TenantName = @FromLeaf)
                                   union all
                                   select r_2.RoleId, pr.RoleId ParentRoleId, r_2.TenantId, pr.TenantId ParentTenantId, pt.ParentTenantId as nextparent, pr.RoleId as nextChildRole, r_2.level+1 level from r as r_2
                                   inner join [{{schema}}].[RoleRoles] roro on r_2.nextChildRole = roro.PermissiveRoleId
                                   inner join [{{schema}}].[SecurityRoles] pr on pr.RoleId = roro.PermittedRoleId and pr.TenantId =r_2.nextparent
                                   inner join [{{schema}}].[Tenants] ct on ct.TenantId = r_2.TenantId
                                   inner join [{{schema}}].[Tenants] pt on pt.TenantId = pr.TenantId and pr.TenantId = r_2.nextparent)
                                   
                                   
                                   select t.OutermostLeafTenantId, t.OutermostLeafTenantName, t.ParentTenantId, t.ParentTenantName, pr.RoleId ParentRoleId, t.ParentLevel, tu.TenantUserId, u.Id as UserId, cr.RoleId as OutermostRoleId from [{{schema}}].[UpwardsTenantTree] t
                                   inner join r on r.TenantId = t.OutermostLeafTenantId and r.ParentTenantId = t.ParentTenantId
                                   inner join [{{schema}}].[TenantUsers] tu on tu.TenantId = t.ParentTenantId
                                   inner join [{{schema}}].[Users] u on u.id = tu.UserId
                                   inner join openjson(@UserId) with ([value] nvarchar(150) '$') uta on u.NormalizedUserName = uta.value
                                   inner join [{{schema}}].[SecurityRoles] cr on cr.TenantId = r.TenantId and cr.RoleId = r.RoleId
                                   inner join [{{schema}}].[SecurityRoles] pr on pr.TenantId = r.ParentTenantId and pr.RoleId = r.ParentRoleId
                                   cross apply (select top 1 1 as m from [{{schema}}].[GetEffectiveTenantUserRoles](tu.TenantUserId) er where er.RoleId = pr.RoleId) tur
                                   where @FromLeaf is null or @FromLeaf = OutermostLeafTenantName
                                   )
                                   """;
                var drtTi = $$"""
             Create Procedure [{{schema}}].[GetDownwardsRoleTreeByVpIdProc] 
             (	
                	@pUserId NVARCHAR(256),
                	@puserIsLabels bit,
                	@pViewPointTenantId int
             )
             AS
             begin
                	declare @UserId nvarchar(256) = @pUserId
                	declare @userIsLabels bit = @puserIsLabels
                	declare @viewPointId int = @pViewPointTenantId
                	declare @completeUpTree table(OutermostLeafTenantId int, OutermostLeafTenantName nvarchar(100), ParentTenantId int, ParentTenantName nvarchar(100), ParentRoleId int, ParentLevel int , TenantUserId int, UserId nvarchar(100), OutermostRoleId int)
                	declare @completeUpTreeShrinker table(OutermostLeafTenantId int, OutermostLeafTenantName nvarchar(100), ParentLevel int, UserId nvarchar(100))
                	declare @resultingUpTree table(OutermostLeafTenantId int, OutermostLeafTenantName nvarchar(100), ParentTenantId int, ParentTenantName nvarchar(100), ParentRoleId int, ParentLevel int , TenantUserId int, UserId nvarchar(100), OutermostRoleId int)
                	if (@userIsLabels=1) begin
                   		insert into @completeUpTree select * from [{{schema}}].[GetUpwardsRoleTreeForLabelsByLeafId](@userid, @viewPointId) --group by OutermostLeafTenantId, OutermostLeafTenantName, UserId
                	end else begin
                   		insert into @completeUpTree select * from [{{schema}}].[GetUpwardsRoleTreeForIdByLeafId](@userid, @viewPointId) --group by OutermostLeafTenantId, OutermostLeafTenantName, UserId
                	end
                	insert into @completeUpTreeShrinker (OutermostLeafTenantId, OutermostLeafTenantName, UserId, ParentLevel) select OutermostLeafTenantId, OutermostLeafTenantName, UserId, min(parentlevel) as parentLevel from @completeUpTree group by OutermostLeafTenantId, OutermostLeafTenantName, UserId
                	insert into @resultingUpTree select b.* from @completeUpTreeShrinker a inner join @completeUpTree b on a.OutermostLeafTenantId = b.OutermostLeafTenantId and a.OutermostLeafTenantName = b.OutermostLeafTenantName and a.ParentLevel = b.ParentLevel and a.UserId = b.UserId
                	declare @rawtree table (
                   		TopmostTenantId int, 
                   		TopmostTenantName nvarchar(100), 
                   		TopmostRoleId int,
                   		ViewpointTenantId int, 
                   		ViewpointTenantName nvarchar(100), 
                   		ChildTenantId int, 
                   		ChildTenantName nvarchar(100), 
                   		ChildLevel int, 
                   		UserId nvarchar(100), 
                   		OutermostRoleId int
                	)
             
                	insert into @rawTree
                	SELECT   ParentTenantId TopmostTenantId, ParentTenantName TopmostTenantName, ParentRoleId TopMostRoleId, a.OutermostLeafTenantId ViewpointTenantId, a.OutermostLeafTenantName ViewpointTenantName, d.childtenantid, d.ChildTenantName, d.ChildLevel, UserId, OutermostRoleId--OutermostLeafTenantId, OutermostLeafTenantName, ParentTenantId, parenttenantname, parentlevel, tu.TenantUserId, u.id as UserId, OutermostRole OutermostRoleId
                	from @resultingUpTree a
                	-- Anker-Fix, siehe GetDownwardsRoleTreeProc.
                	cross apply [{{schema}}].[GetDownwardsTenantTreeByTopmostId](a.OutermostLeafTenantId) d
                	;
             
                	with r as (select s.RoleId, s.RoleId ParentRoleId, s.TenantId, s.TenantId ParentTenantId, st.ParentTenantId as nextparent, s.RoleId as nextChildRole, level = 1 from [{{schema}}].[SecurityRoles] s inner join [{{schema}}].[Tenants] st on st.TenantId = s.TenantId where s.TenantId in (select ChildTenantId from @rawtree)
             union all
             select r_2.RoleId, pr.RoleId ParentRoleId, r_2.TenantId, pr.TenantId ParentTenantId, pt.ParentTenantId as nextparent, pr.RoleId as nextChildRole, r_2.level+1 level from r as r_2
             inner join [{{schema}}].[RoleRoles] roro on r_2.nextChildRole = roro.PermissiveRoleId
             inner join [{{schema}}].[SecurityRoles] pr on pr.RoleId = roro.PermittedRoleId and pr.TenantId =r_2.nextparent
             inner join [{{schema}}].[Tenants] ct on ct.TenantId = r_2.TenantId
             inner join [{{schema}}].[Tenants] pt on pt.TenantId = pr.TenantId and pr.TenantId = r_2.nextparent)
             
             
             -- Ohne Join auf den Aufwaertsbaum, siehe GetDownwardsRoleTreeProc.
             SELECT   d.ViewpointTenantId, d.ViewpointTenantName, r.ParentTenantId TopmostTenantId, ptn.TenantName TopmostTenantName, r.TenantId ChildTenantId, ctn.TenantName ChildTenantName, tu.TenantUserId, u.id as UserId, r.RoleId ResultingChildRoleId, d.ChildLevel, r.level TopmostParentLevel from r
             inner join [{{schema}}].[Tenants] ctn on ctn.TenantId = r.TenantId
             inner join [{{schema}}].[Tenants] ptn on ptn.TenantId = r.ParentTenantId
             inner join [{{schema}}].[TenantUsers] tu on tu.TenantId = r.ParentTenantId
             inner join [{{schema}}].[Users] u on u.id = tu.UserId
             inner join [{{schema}}].[SecurityRoles] cr on cr.TenantId = r.TenantId and cr.RoleId = r.RoleId
             inner join [{{schema}}].[SecurityRoles] pr on pr.TenantId = r.ParentTenantId and pr.RoleId = r.ParentRoleId
             cross apply (select top 1 1 as m from [{{schema}}].[GetEffectiveTenantUserRoles](tu.TenantUserId) er where er.RoleId = pr.RoleId) tur
             inner join @rawtree d on d.TopmostTenantId = r.ParentTenantId and d.ChildTenantId = r.TenantId and d.UserId = u.Id and d.TopmostRoleId = pr.RoleId

             end
             """;
                var ctwpTi = $$"""
           CREATE procedure [{{schema}}].[GetChildTenantsWithPermsByVpIdProc]
           (
               @UserId nvarchar(100),
              	@UserIsLabels bit,
              	@ViewPointTenantId int,
              	@RequiredPermissionArray nvarchar(max)
           )
           AS
           BEGIN
               declare @rtQuery table (ViewpointTenantId int, ViewpointTenantName nvarchar(100), TopmostTenantId int, TopmostTenantName nvarchar(100), ChildTenantId int, ChildTenantName nvarchar(100), TenantUserId int, UserId nvarchar(100), ResultingChildRoleId int, ChildLevel int, TopmostParentLevel int)
           insert into @rtQuery
           exec [{{schema}}].[GetDownwardsRoleTreeByVpIdProc] @pUserId=@userId, @pUserIsLabels=@UserIsLabels, @pViewPointTenantId = @ViewpointTenantId
           declare @permRaw table([value] nvarchar(150))
           insert into @permRaw ([value]) select value from openjson(@RequiredPermissionArray) with ([value] nvarchar(150) '$')
           
           declare @perm2T table(permissionId int, tenantId int)
           insert into @perm2T select p.PermissionId, r.ChildTenantId TenantId from
           @rtQuery r
           inner join [{{schema}}].[RolePermissions] rp on rp.RoleId = r.ResultingChildRoleId
           inner join [{{schema}}].[Permissions] p on p.PermissionId = rp.PermissionId
           inner join @permRaw rqr on p.PermissionName = rqr.value
           union 
           select p.PermissionId, r.ChildTenantId TenantId from
           @rtQuery r
           inner join [{{schema}}].[GlobalToLocalRoles] rp on rp.LocalRoleId = r.ResultingChildRoleId
           inner join [{{schema}}].[GlobalRolePermissions] grp on grp.GlobalRoleId = rp.GlobalRoleId
           inner join [{{schema}}].[Permissions] p on p.PermissionId = grp.PermissionId
           inner join @permRaw rqr on p.PermissionName = rqr.value
           
           select t.TenantId, t.ParentTenantId, t.TenantName, t.DisplayName, null TenantPassword, t.TimeZone, t.Culture, t.TenantTypeId, t.TenantDirty 
           from @perm2T r
           inner join [{{schema}}].[Tenants] t on t.TenantId = r.tenantId
           group by t.TenantId, t.ParentTenantId, t.TenantName, t.DisplayName, t.TimeZone, t.Culture, t.TenantTypeId, t.TenantDirty
           END
           """;

                var urtIdFuncTi = $$"""
                  CREATE FUNCTION [{{schema}}].[GetUpwardsRoleTreeForIdByLeafId] 
                  (
                     	@UserId NVARCHAR(256),
                     	@FromLeafTenantId int
                  )
                  RETURNS TABLE --(OutermostLeafTenantId int, OutermostLeafTenantName nvarchar(150), ParentTenantId int, ParentTenantName nvarchar(150), ParentRoleId int, ParentLevel int , TenantUserId int, UserId nvarchar(400), OutermostRoleId int)
                  AS 
                  return (
                         with r as (select s.RoleId, s.RoleId ParentRoleId, s.TenantId, s.TenantId ParentTenantId, st.ParentTenantId as nextparent, s.RoleId as nextChildRole, level = 1 from [{{schema}}].[SecurityRoles] s inner join [{{schema}}].[Tenants] st on st.TenantId = s.TenantId where (@FromLeafTenantId is null or s.TenantId = @FromLeafTenantId)
                  union all
                  select r_2.RoleId, pr.RoleId ParentRoleId, r_2.TenantId, pr.TenantId ParentTenantId, pt.ParentTenantId as nextparent, pr.RoleId as nextChildRole, r_2.level+1 level from r as r_2
                  inner join [{{schema}}].[RoleRoles] roro on r_2.nextChildRole = roro.PermissiveRoleId
                  inner join [{{schema}}].[SecurityRoles] pr on pr.RoleId = roro.PermittedRoleId and pr.TenantId =r_2.nextparent
                  inner join [{{schema}}].[Tenants] ct on ct.TenantId = r_2.TenantId
                  inner join [{{schema}}].[Tenants] pt on pt.TenantId = pr.TenantId and pr.TenantId = r_2.nextparent)
                  
                  
                  select t.OutermostLeafTenantId, t.OutermostLeafTenantName, t.ParentTenantId, t.ParentTenantName, pr.RoleId ParentRoleId, t.ParentLevel, tu.TenantUserId, u.Id as UserId, cr.RoleId as OutermostRoleId from [{{schema}}].[UpwardsTenantTree] t
                  inner join r on r.TenantId = t.OutermostLeafTenantId and r.ParentTenantId = t.ParentTenantId
                  inner join [{{schema}}].[TenantUsers] tu on tu.TenantId = t.ParentTenantId
                  inner join [{{schema}}].[Users] u on u.id = tu.UserId
                  inner join [{{schema}}].[SecurityRoles] cr on cr.TenantId = r.TenantId and cr.RoleId = r.RoleId
                  inner join [{{schema}}].[SecurityRoles] pr on pr.TenantId = r.ParentTenantId and pr.RoleId = r.ParentRoleId
                  cross apply (select top 1 1 as m from [{{schema}}].[GetEffectiveTenantUserRoles](tu.TenantUserId) er where er.RoleId = pr.RoleId) tur
                  where u.id = @userId  and (OutermostLeafTenantId = @FromLeafTenantId or @FromLeafTenantId is null)
                  )
                  """;

                var urtLblFuncTi = $$"""
                   CREATE FUNCTION [{{schema}}].[GetUpwardsRoleTreeForLabelsByLeafId] 
                   (
                      	@UserId NVARCHAR(256),
                      	@FromLeafTenantId int
                   )
                   RETURNS TABLE --(OutermostLeafTenantId int, OutermostLeafTenantName nvarchar(150), ParentTenantId int, ParentTenantName nvarchar(150), ParentRoleId int, ParentLevel int , TenantUserId int, UserId nvarchar(400), OutermostRoleId int)
                   AS 
                   return (
                          with r as (select s.RoleId, s.RoleId ParentRoleId, s.TenantId, s.TenantId ParentTenantId, st.ParentTenantId as nextparent, s.RoleId as nextChildRole, level = 1 from [{{schema}}].[SecurityRoles] s inner join [{{schema}}].[Tenants] st on st.TenantId = s.TenantId where (@FromLeafTenantId is null or s.TenantId = @FromLeafTenantId)
                   union all
                   select r_2.RoleId, pr.RoleId ParentRoleId, r_2.TenantId, pr.TenantId ParentTenantId, pt.ParentTenantId as nextparent, pr.RoleId as nextChildRole, r_2.level+1 level from r as r_2
                   inner join [{{schema}}].[RoleRoles] roro on r_2.nextChildRole = roro.PermissiveRoleId
                   inner join [{{schema}}].[SecurityRoles] pr on pr.RoleId = roro.PermittedRoleId and pr.TenantId =r_2.nextparent
                   inner join [{{schema}}].[Tenants] ct on ct.TenantId = r_2.TenantId
                   inner join [{{schema}}].[Tenants] pt on pt.TenantId = pr.TenantId and pr.TenantId = r_2.nextparent)
                   
                   
                   select t.OutermostLeafTenantId, t.OutermostLeafTenantName, t.ParentTenantId, t.ParentTenantName, pr.RoleId ParentRoleId, t.ParentLevel, tu.TenantUserId, u.Id as UserId, cr.RoleId as OutermostRoleId from [{{schema}}].[UpwardsTenantTree] t
                   inner join r on r.TenantId = t.OutermostLeafTenantId and r.ParentTenantId = t.ParentTenantId
                   inner join [{{schema}}].[TenantUsers] tu on tu.TenantId = t.ParentTenantId
                   inner join [{{schema}}].[Users] u on u.id = tu.UserId
                   inner join openjson(@UserId) with ([value] nvarchar(150) '$') uta on u.NormalizedUserName = uta.value
                   inner join [{{schema}}].[SecurityRoles] cr on cr.TenantId = r.TenantId and cr.RoleId = r.RoleId
                   inner join [{{schema}}].[SecurityRoles] pr on pr.TenantId = r.ParentTenantId and pr.RoleId = r.ParentRoleId
                   cross apply (select top 1 1 as m from [{{schema}}].[GetEffectiveTenantUserRoles](tu.TenantUserId) er where er.RoleId = pr.RoleId) tur
                   where @FromLeafTenantId is null or @FromLeafTenantId = OutermostLeafTenantId
                   )
                   """;
                /*var urt = $$"""
                             CREATE FUNCTION [{{schema}}].[GetUpwardsRoleTree] 
                             (
                             	@UserId NVARCHAR(256),
                             	@userIsLabels bit,
                             	@FromLeaf nvarchar(256)
                             )
                             RETURNS @return TABLE (OutermostLeafTenantId int, OutermostLeafTenantName nvarchar(150), ParentTenantId int, ParentTenantName nvarchar(150), ParentRoleId int, ParentLevel int , TenantUserId int, UserId nvarchar(400), OutermostRoleId int)
                             AS begin
                             	if (@userIsLabels = 0) begin
                             insert into @return 
                             select * from [{{schema}}].[GetUpwardsRoleTreeForId](@UserId, @FromLeaf)
                                end else begin
                             insert into @return 
                             select * from [{{schema}}].[GetUpwardsRoleTreeForLabels](@UserId, @FromLeaf)
                                end
                                return
                             end
                             """;*/
                // "Diskrete Weitergabe": effective roles of ONE tenant-user = its direct TenantUserRoles expanded by the
                // INTRA-tenant RoleRoles closure ("Permissive reached when Permitted held", same tenant only). The
                // role-tree functions/procs anchor on this set instead of the raw direct roles, so a role the user only
                // holds through an in-tenant inheritance edge (e.g. a PermissionSet activation: DirectRole -> Set-Role)
                // also carries the Set-Role's cross-tenant (downline) reach. Cross-tenant climbing stays the recursive
                // tree's job. Parameterized by @tenantUserId (and applied via CROSS APPLY on the tenant-user already in
                // scope) so the recursion only ever touches the current user's rows - the cost stays independent of the
                // total TenantUserRoles size. See docs/ISSUE-MLM-PermissionSet-CrossTenant-Propagation.md.
                var effFn = $$"""
                             CREATE FUNCTION [{{schema}}].[GetEffectiveTenantUserRoles](@tenantUserId int)
                             RETURNS TABLE
                             AS
                             RETURN
                             (
                                 with effroles as (
                                     select tur.RoleId from [{{schema}}].[TenantUserRoles] tur where tur.TenantUserId = @tenantUserId and tur.RoleId is not null
                                     union all
                                     select cc.RoleId from effroles e
                                     inner join [{{schema}}].[RoleRoles] roro on roro.PermittedRoleId = e.RoleId
                                     inner join [{{schema}}].[SecurityRoles] pp on pp.RoleId = e.RoleId
                                     inner join [{{schema}}].[SecurityRoles] cc on cc.RoleId = roro.PermissiveRoleId and cc.TenantId = pp.TenantId
                                 )
                                 select distinct RoleId from effroles
                             )
                             """;
                migrationBuilder.Sql(effFn);
                migrationBuilder.Sql(EligibleTenantsFunction(schema));
                migrationBuilder.Sql(urtIdFunc);
                migrationBuilder.Sql(urtLblFunc);
                //migrationBuilder.Sql(urt);
                migrationBuilder.Sql(drt);
                migrationBuilder.Sql(ctwp);
                migrationBuilder.Sql(urtIdFuncTi);
                migrationBuilder.Sql(urtLblFuncTi);
                //migrationBuilder.Sql(urt);
                migrationBuilder.Sql(drtTi);
                migrationBuilder.Sql(ctwpTi);
            }
        }

        /// <summary>
        /// The tenants a set of memberships reaches, walked DOWNWARDS from the memberships: a role P held (effectively)
        /// at tenant T grants every role C at a DIRECT child of T for which RoleRoles(PermittedRoleId = P,
        /// PermissiveRoleId = C) exists - the very edge GetUpwardsRoleTreeFor* climbs in the other direction.
        /// </summary>
        /// <remarks>
        /// The upward functions without a leaf start at every role of the database and only filter on the user at the
        /// end; here the anchor is the user's memberships, so the work follows what the user reaches. The tenant depth
        /// is bounded by SQL Server's default MAXRECURSION (100), like everywhere else in the tree.
        /// </remarks>
        /// <param name="schema">the target schema</param>
        /// <returns>the CREATE FUNCTION statement</returns>
        private static string EligibleTenantsFunction(string schema)
            => $$"""
                 CREATE FUNCTION [{{schema}}].[{{GlobalDbObjectNaming.EligibleTenantsFunction}}](@TenantUserIds nvarchar(max))
                 RETURNS TABLE
                 AS
                 RETURN
                 (
                     with down as (
                         select tu.TenantId as MemberTenantId, sr.TenantId, sr.RoleId
                         from openjson(@TenantUserIds) with ([value] int '$') ids
                         inner join [{{schema}}].[TenantUsers] tu on tu.TenantUserId = ids.[value]
                         cross apply [{{schema}}].[GetEffectiveTenantUserRoles](tu.TenantUserId) er
                         inner join [{{schema}}].[SecurityRoles] sr on sr.RoleId = er.RoleId and sr.TenantId = tu.TenantId
                         union all
                         select d.MemberTenantId, c.TenantId, c.RoleId
                         from down d
                         inner join [{{schema}}].[RoleRoles] roro on roro.PermittedRoleId = d.RoleId
                         inner join [{{schema}}].[SecurityRoles] c on c.RoleId = roro.PermissiveRoleId
                         inner join [{{schema}}].[Tenants] ct on ct.TenantId = c.TenantId and ct.ParentTenantId = d.TenantId
                     )
                     select distinct MemberTenantId, TenantId as LeafTenantId from down
                 )
                 """;

        private static IQueryable<HierarchyTenantUser> GetRawUserQuery(TargetInterface c, string userId, string currentTenant, out IList<DownwardsUserRoleView<string>> fullUserList)
        {
            fullUserList = c.GetDownwardsTenantUserRoles(userId, false, currentTenant).ToList();
            var phase1 = (from t in c.TenantUsers
                join j in fullUserList.Select(n => n.TenantUserId).AsQueryable() on t.TenantUserId equals j
                select t);
            return phase1;
        }
    }
}
