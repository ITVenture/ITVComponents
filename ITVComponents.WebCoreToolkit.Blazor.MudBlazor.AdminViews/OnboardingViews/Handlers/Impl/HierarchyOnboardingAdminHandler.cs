using System.Security.Claims;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Tree;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Tree.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Shared.Models;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.ViewModels;
using ITVComponents.WebCoreToolkit.Extensions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Handlers.Impl;

/// <summary>
/// Hierarchy-strategy implementation of <see cref="IOnboardingAdminHandler"/> over
/// <c>IHierarchySecurityContextWithOnboarding</c>. Behaves exactly like the flat variant (current-tenant
/// scope, per-area <c>Onboarding.Admin.*</c> + membership gate, filter-bypassing tenant-explicit queries)
/// but binds to the hierarchy onboarding entities.
/// </summary>
public class HierarchyOnboardingAdminHandler<TContext> : IOnboardingAdminHandler
    where TContext : DbContext, IHierarchySecurityContextWithOnboarding
{
    private readonly IDbContextFactory<TContext> dbFactory;
    private readonly UserManager<User> userManager;
    private readonly IServiceProvider services;
    private readonly ILogger logger;

    public HierarchyOnboardingAdminHandler(IDbContextFactory<TContext> dbFactory, UserManager<User> userManager, IServiceProvider services,
        ILogger<HierarchyOnboardingAdminHandler<TContext>> logger)
    {
        this.dbFactory = dbFactory;
        this.userManager = userManager;
        this.services = services;
        this.logger = logger;
    }

    public bool HasPermission(params string[] permissions) => services.VerifyUserPermissions(permissions);

    public bool CanManage(ClaimsPrincipal user) => services.VerifyUserPermissions(OnboardingAdminPermissions.AnyAccess);

    public bool CanManageAllFeatures(ClaimsPrincipal user) => services.VerifyUserPermissions(OnboardingAdminPermissions.AllFeatures);

    public bool ForceDedicatedRoleForMappings => OnboardingAdminHelper.ForceDedicatedRoleForMappings(services);

    public async Task<TenantPickerItem?> GetCurrentTenantAsync(ClaimsPrincipal admin, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db,OnboardingAdminPermissions.AnyAccess);
        if (!ok)
        {
            return null;
        }

        return await db.Tenants.AsNoTracking()
            .Where(t => t.TenantId == current)
            .Select(t => new TenantPickerItem(t.TenantId, t.DisplayName ?? t.TenantName))
            .FirstOrDefaultAsync(ct);
    }

    public async Task<ConsentRecordViewModel[]> ListConsentsAsync(ClaimsPrincipal admin, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db, OnboardingAdminPermissions.ConsentsView);
        if (!ok)
        {
            return Array.Empty<ConsentRecordViewModel>();
        }

        // Die Mitglieder des Mandanten - nur deren persoenliche Nachweise gehen ihn etwas an. Bewusst NUR
        // dieser Mandant und nicht sein Unterbau: ein uebergeordneter Verantwortlicher soll nicht
        // beilaeufig die persoenlichen Erklaerungen aller nachgeordneten Personen einsehen.
        var members = await db.TenantUsers.IgnoreQueryFilters().AsNoTracking()
            .Where(tu => tu.TenantId == current)
            .Select(tu => tu.UserId)
            .ToListAsync(ct);

        return await OnboardingAdminHelper.ListConsentsAsync(db, current, members, ct);
    }

    public async Task<BillingProfileAdminViewModel[]> ListBillingProfilesAsync(ClaimsPrincipal admin, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db,OnboardingAdminPermissions.BillingProfileRead);
        if (!ok)
        {
            return Array.Empty<BillingProfileAdminViewModel>();
        }

        return await db.BillingProfiles.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.TenantId == current)
            .OrderBy(p => p.CompanyName).ThenBy(p => p.LastName)
            .Select(p => new BillingProfileAdminViewModel
            {
                BillingProfileId = p.BillingProfileId,
                TenantId = p.TenantId,
                TenantName = p.Tenant.DisplayName ?? p.Tenant.TenantName,
                ProfileType = p.ProfileType,
                FirstName = p.FirstName,
                LastName = p.LastName,
                CompanyName = p.CompanyName,
                VatNumber = p.VatNumber,
                Email = p.Email,
                PhoneNumber = p.PhoneNumber,
                UseInvoiceAddr = p.UseInvoiceAddr,
                EmployeeCount = p.Employees.Count
            })
            .ToArrayAsync(ct);
    }

    public async Task<BillingProfileAdminViewModel?> GetBillingProfileAsync(ClaimsPrincipal admin, int billingProfileId, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db,OnboardingAdminPermissions.BillingProfileRead);
        if (!ok)
        {
            return null;
        }

        var p = await db.BillingProfiles.IgnoreQueryFilters().AsNoTracking()
            .Include(x => x.DefaultAddress)
            .Include(x => x.InvoiceAddress)
            .FirstOrDefaultAsync(x => x.BillingProfileId == billingProfileId && x.TenantId == current, ct);
        if (p == null)
        {
            return null;
        }

        var model = new BillingProfileAdminViewModel
        {
            BillingProfileId = p.BillingProfileId,
            TenantId = p.TenantId,
            ProfileType = p.ProfileType,
            FirstName = p.FirstName,
            LastName = p.LastName,
            CompanyName = p.CompanyName,
            VatNumber = p.VatNumber,
            Email = p.Email,
            PhoneNumber = p.PhoneNumber,
            UseInvoiceAddr = p.UseInvoiceAddr,
            DefaultAddress = OnboardingAdminHelper.ToInput(p.DefaultAddress),
            InvoiceAddress = OnboardingAdminHelper.ToInput(p.InvoiceAddress)
        };

        return model;
    }

    public async Task<BillingProfileAdminViewModel?> NewBillingProfileAsync(ClaimsPrincipal admin, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db, OnboardingAdminPermissions.BillingProfileRead);
        if (!ok)
        {
            return null;
        }

        var model = new BillingProfileAdminViewModel { TenantId = current };
        return model;
    }

    /// <summary>
    /// Sprache und Zeitzone stehen am Mandanten, nicht am Profil - so, wie sie gespeichert sind (leer = geerbt),
    /// nicht der aufgeloeste Wert.
    /// </summary>
    public async Task<TenantLocaleViewModel?> GetTenantLocaleAsync(ClaimsPrincipal admin, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db, OnboardingAdminPermissions.BillingProfileRead);
        if (!ok)
        {
            return null;
        }

        var locale = await db.Tenants.AsNoTracking()
            .Where(t => t.TenantId == current)
            .Select(t => new TenantLocaleViewModel { Culture = t.Culture, TimeZone = t.TimeZone })
            .FirstOrDefaultAsync(ct);
        if (locale == null)
        {
            logger.LogWarning("Tenant locale: tenant {TenantId} was not found; language and time zone cannot be shown.", current);
        }

        return locale;
    }

    public async Task<bool> SaveTenantLocaleAsync(ClaimsPrincipal admin, TenantLocaleViewModel model, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db, OnboardingAdminPermissions.BillingProfileWrite);
        if (!ok)
        {
            return false;
        }

        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.TenantId == current, ct);
        if (tenant == null)
        {
            logger.LogError("Tenant locale: tenant {TenantId} was not found; its language and time zone were not saved.", current);
            return false;
        }

        tenant.Culture = TenantLocaleInput.Culture(model.Culture, logger);
        tenant.TimeZone = TenantLocaleInput.TimeZone(model.TimeZone, logger);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<int?> SaveBillingProfileAsync(ClaimsPrincipal admin, BillingProfileAdminViewModel model, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db,OnboardingAdminPermissions.BillingProfileWrite);
        if (!ok)
        {
            return null;
        }

        HierarchyBillingProfile profile;
        if (model.BillingProfileId != 0)
        {
            profile = await db.BillingProfiles.IgnoreQueryFilters()
                .Include(x => x.DefaultAddress)
                .Include(x => x.InvoiceAddress)
                .FirstOrDefaultAsync(x => x.BillingProfileId == model.BillingProfileId && x.TenantId == current, ct);
            if (profile == null)
            {
                return null;
            }
        }
        else
        {
            var owner = await userManager.GetUserAsync(admin);
            profile = new HierarchyBillingProfile { TenantId = current, OwnerUserId = owner?.Id };
            db.BillingProfiles.Add(profile);
        }

        profile.ProfileType = model.ProfileType;
        profile.FirstName = model.FirstName;
        profile.LastName = model.LastName;
        profile.CompanyName = model.CompanyName;
        profile.VatNumber = model.VatNumber;
        profile.Email = model.Email;
        profile.PhoneNumber = model.PhoneNumber;
        profile.UseInvoiceAddr = model.UseInvoiceAddr;

        var fallback = model.DisplayName;
        profile.DefaultAddress = Apply(profile.DefaultAddress, model.DefaultAddress, fallback);
        profile.InvoiceAddress = model.UseInvoiceAddr ? Apply(profile.InvoiceAddress, model.InvoiceAddress, fallback) : null;


        await db.SaveChangesAsync(ct);
        return profile.BillingProfileId;
    }

    public async Task<EmployeeViewModel[]> ListEmployeesAsync(ClaimsPrincipal admin, int billingProfileId, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db,OnboardingAdminPermissions.EmployeesRead);
        if (!ok || !await ProfileInScopeAsync(db, billingProfileId, current, ct))
        {
            return Array.Empty<EmployeeViewModel>();
        }

        return await db.Employees.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.BillingProfileId == billingProfileId && e.TenantId == current)
            .OrderBy(e => e.EMail)
            .Select(e => new EmployeeViewModel
            {
                EmployeeId = e.EmployeeId,
                BillingProfileId = e.BillingProfileId,
                TenantId = e.TenantId,
                FirstName = e.FirstName,
                LastName = e.LastName,
                EMail = e.EMail,
                InvitationStatus = e.InvitationStatus
            })
            .ToArrayAsync(ct);
    }

    public async Task<int?> SaveEmployeeAsync(ClaimsPrincipal admin, EmployeeViewModel model, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db,OnboardingAdminPermissions.EmployeesWrite);
        if (!ok || !await ProfileInScopeAsync(db, model.BillingProfileId, current, ct))
        {
            return null;
        }

        HierarchyEmployee employee;
        if (model.EmployeeId != 0)
        {
            employee = await db.Employees.IgnoreQueryFilters()
                .FirstOrDefaultAsync(e => e.EmployeeId == model.EmployeeId && e.TenantId == current, ct);
            if (employee == null)
            {
                return null;
            }
        }
        else
        {
            employee = new HierarchyEmployee { BillingProfileId = model.BillingProfileId, TenantId = current };
            db.Employees.Add(employee);
        }

        employee.FirstName = model.FirstName ?? "";
        employee.LastName = model.LastName ?? "";
        employee.EMail = model.EMail;
        employee.InvitationStatus = model.InvitationStatus;

        await db.SaveChangesAsync(ct);
        return employee.EmployeeId;
    }

    public async Task<bool> DeleteEmployeeAsync(ClaimsPrincipal admin, int employeeId, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db,OnboardingAdminPermissions.EmployeesWrite);
        if (!ok)
        {
            return false;
        }

        var employee = await db.Employees.IgnoreQueryFilters()
            .FirstOrDefaultAsync(e => e.EmployeeId == employeeId && e.TenantId == current, ct);
        if (employee == null)
        {
            return false;
        }

        var roles = await db.EmployeeRoles.IgnoreQueryFilters()
            .Where(er => er.EmployeeId == employeeId).ToListAsync(ct);
        db.EmployeeRoles.RemoveRange(roles);
        db.Employees.Remove(employee);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<EmployeeRoleAssignmentViewModel[]> ListEmployeeRolesAsync(ClaimsPrincipal admin, int employeeId, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db,OnboardingAdminPermissions.EmployeesRead);
        if (!ok || !await EmployeeInScopeAsync(db, employeeId, current, ct))
        {
            return Array.Empty<EmployeeRoleAssignmentViewModel>();
        }

        var assigned = await db.EmployeeRoles.IgnoreQueryFilters().AsNoTracking()
            .Where(er => er.EmployeeId == employeeId)
            .Select(er => er.EmployeeRoleMappingId)
            .ToListAsync(ct);

        // Only DirectRole mappings are assignable to employees; PermissionSet mappings are composition blocks.
        var query = db.EmployeeRoleMappings.IgnoreQueryFilters().AsNoTracking()
            .Where(m => m.TenantId == current && m.Kind == EmployeeRoleMappingKind.DirectRole);
        query = ApplyFeatureGate(query);

        return await query
            .OrderBy(m => m.Role.RoleName)
            .Select(m => new EmployeeRoleAssignmentViewModel
            {
                RoleId = m.EmployeeRoleMappingId,
                RoleName = m.Role.RoleName,
                DisplayNameJson = m.DisplayNameJson,
                Assigned = assigned.Contains(m.EmployeeRoleMappingId)
            })
            .ToArrayAsync(ct);
    }

    public async Task<bool> SetEmployeeRoleAsync(ClaimsPrincipal admin, int employeeId, int employeeRoleMappingId, bool assigned, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db,OnboardingAdminPermissions.EmployeesWrite);
        if (!ok || !await EmployeeInScopeAsync(db, employeeId, current, ct))
        {
            return false;
        }

        var mappingInScope = await db.EmployeeRoleMappings.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(m => m.EmployeeRoleMappingId == employeeRoleMappingId && m.TenantId == current
                           && m.Kind == EmployeeRoleMappingKind.DirectRole, ct);
        if (!mappingInScope)
        {
            return false;
        }

        var existing = await db.EmployeeRoles.IgnoreQueryFilters()
            .FirstOrDefaultAsync(er => er.EmployeeId == employeeId && er.EmployeeRoleMappingId == employeeRoleMappingId, ct);

        if (assigned && existing == null)
        {
            db.EmployeeRoles.Add(new HierarchyEmployeeRole { EmployeeId = employeeId, EmployeeRoleMappingId = employeeRoleMappingId });
            await db.SaveChangesAsync(ct);
        }
        else if (!assigned && existing != null)
        {
            db.EmployeeRoles.Remove(existing);
            await db.SaveChangesAsync(ct);
        }

        return true;
    }

    public async Task<EmployeeRoleMappingViewModel[]> ListRoleMappingsAsync(ClaimsPrincipal admin, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db,OnboardingAdminPermissions.RoleMappingsRead);
        if (!ok)
        {
            return Array.Empty<EmployeeRoleMappingViewModel>();
        }

        // Only surface rows the caller may act on: DirectRole rows need DirectRole|Write, PermissionSet rows need
        // PermissionSet|Write, Delegation rows need either the Delegation full-edit or the weaker delegate-assign
        // tier. A user holding none of a kind's permissions sees that kind filtered out. The kind-specific write
        // buttons in the UI are gated the same way.
        var canDirect = services.VerifyUserPermissions(OnboardingAdminPermissions.DirectRoleWrite);
        var canPermSet = services.VerifyUserPermissions(OnboardingAdminPermissions.PermissionSetWrite);
        var canDelegation = services.VerifyUserPermissions(OnboardingAdminPermissions.DelegationAssign);

        var query = db.EmployeeRoleMappings.IgnoreQueryFilters().AsNoTracking()
            .Where(m => m.TenantId == current)
            .Where(m => (m.Kind == EmployeeRoleMappingKind.DirectRole && canDirect)
                     || (m.Kind == EmployeeRoleMappingKind.PermissionSet && canPermSet)
                     || (m.Kind == EmployeeRoleMappingKind.Delegation && canDelegation));
        query = ApplyFeatureGate(query);

        return await query
            .OrderBy(m => m.Kind).ThenBy(m => m.Role.RoleName)
            .Select(m => new EmployeeRoleMappingViewModel
            {
                EmployeeRoleMappingId = m.EmployeeRoleMappingId,
                Kind = m.Kind,
                RoleId = m.RoleId,
                RoleName = m.Role.RoleName,
                DisplayNameJson = m.DisplayNameJson,
                VisibilityFeature = m.VisibilityFeature
            })
            .ToArrayAsync(ct);
    }

    public async Task<TenantRoleOption[]> ListTenantRolesAsync(ClaimsPrincipal admin, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db,OnboardingAdminPermissions.RoleMappingsRead);
        if (!ok)
        {
            return Array.Empty<TenantRoleOption>();
        }

        return await db.SecurityRoles.AsNoTracking()
            .Where(r => r.TenantId == current)
            .OrderBy(r => r.RoleName)
            .Select(r => new TenantRoleOption { RoleId = r.RoleId, RoleName = r.RoleName })
            .ToArrayAsync(ct);
    }

    public async Task<FeatureOption[]> ListFeaturesAsync(ClaimsPrincipal admin, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, _) = Authorize(db, OnboardingAdminPermissions.RoleMappingsRead);
        // Only the feature-gate override may assign a gate, so only it gets the catalog; hide it from everyone else.
        if (!ok || !services.VerifyUserPermissions(OnboardingAdminPermissions.AllFeatures))
        {
            return Array.Empty<FeatureOption>();
        }

        return await OnboardingAdminHelper.ListFeaturesAsync(db, ct);
    }

    public async Task<int?> SaveRoleMappingAsync(ClaimsPrincipal admin, EmployeeRoleMappingViewModel model, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db, OnboardingAdminHelper.RequiredWritePermission(model.Kind));
        if (!ok)
        {
            return null;
        }

        HierarchyEmployeeRoleMapping mapping;
        if (model.EmployeeRoleMappingId != 0)
        {
            mapping = await db.EmployeeRoleMappings.IgnoreQueryFilters()
                .FirstOrDefaultAsync(m => m.EmployeeRoleMappingId == model.EmployeeRoleMappingId && m.TenantId == current, ct);
            if (mapping == null)
            {
                return null;
            }
        }
        else
        {
            var roleId = model.RoleId;
            var forceNew = ForceDedicatedRoleForMappings;
            // Production guard: when dedicated roles are forced, linking a pre-existing role is rejected — a mapping
            // must always own a freshly created role (the UI hides the picker; this enforces it authoritatively).
            if (roleId != 0 && forceNew)
            {
                return null;
            }

            if (roleId == 0)
            {
                if (string.IsNullOrWhiteSpace(model.NewRoleName))
                {
                    return null;
                }

                var baseName = model.NewRoleName.Trim();
                if (forceNew)
                {
                    // Always a fresh dedicated role: never reuse an existing one. On a name collision, auto-suffix
                    // (Name_1, Name_2, …); give up (fail the save) once the base and five suffixes are all taken.
                    var freeName = await OnboardingAdminHelper.FindFreeRoleNameAsync(baseName,
                        candidate => db.SecurityRoles.IgnoreQueryFilters().AsNoTracking()
                            .AnyAsync(r => r.TenantId == current && r.RoleName == candidate, ct));
                    if (freeName == null)
                    {
                        return null;
                    }

                    var role = new Role { TenantId = current, RoleName = freeName, IsSystemRole = false };
                    db.SecurityRoles.Add(role);
                    await db.SaveChangesAsync(ct);
                    roleId = role.RoleId;
                }
                else
                {
                    // Convenience path: reuse an existing same-named role, otherwise create it.
                    var existingRole = await db.SecurityRoles.IgnoreQueryFilters()
                        .FirstOrDefaultAsync(r => r.TenantId == current && r.RoleName == baseName, ct);
                    if (existingRole != null)
                    {
                        roleId = existingRole.RoleId;
                    }
                    else
                    {
                        var role = new Role { TenantId = current, RoleName = baseName, IsSystemRole = false };
                        db.SecurityRoles.Add(role);
                        await db.SaveChangesAsync(ct);
                        roleId = role.RoleId;
                    }
                }
            }
            else if (!await db.SecurityRoles.AsNoTracking().AnyAsync(r => r.RoleId == roleId && r.TenantId == current, ct))
            {
                return null;
            }

            mapping = new HierarchyEmployeeRoleMapping { TenantId = current, RoleId = roleId };
            db.EmployeeRoleMappings.Add(mapping);
        }

        // Note: on edit only Kind + DisplayNameJson change. The underlying SecurityRole keeps the name it was
        // created with (stable template key), so renaming the mapping never renames its role.
        mapping.Kind = model.Kind;
        mapping.DisplayNameJson = model.DisplayNameJson;

        // The visibility feature-gate is a privileged setting: only the AllFeatures override may set/change it.
        // Everyone else creates strictly neutral mappings and cannot alter an existing gate (which stays intact).
        if (services.VerifyUserPermissions(OnboardingAdminPermissions.AllFeatures))
        {
            mapping.VisibilityFeature = string.IsNullOrWhiteSpace(model.VisibilityFeature) ? null : model.VisibilityFeature.Trim();
        }
        else if (model.EmployeeRoleMappingId == 0)
        {
            mapping.VisibilityFeature = null;
        }

        await db.SaveChangesAsync(ct);
        return mapping.EmployeeRoleMappingId;
    }

    public async Task<bool> DeleteRoleMappingAsync(ClaimsPrincipal admin, int employeeRoleMappingId, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db,OnboardingAdminPermissions.RoleMappingsAnyWrite);
        if (!ok)
        {
            return false;
        }

        var mapping = await db.EmployeeRoleMappings.IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.EmployeeRoleMappingId == employeeRoleMappingId && m.TenantId == current, ct);
        if (mapping == null)
        {
            return false;
        }

        // Enforce the kind-specific write authority for the row being deleted (Delegation delete needs full edit).
        if (!services.VerifyUserPermissions(OnboardingAdminHelper.RequiredWritePermission(mapping.Kind)))
        {
            return false;
        }

        // The EmployeeRole→mapping FK is non-cascading, so remove the assignments first (this also lets the
        // materialization interceptor drop the derived UserRoles). The underlying role is left in place.
        var assignments = await db.EmployeeRoles.IgnoreQueryFilters()
            .Where(er => er.EmployeeRoleMappingId == employeeRoleMappingId).ToListAsync(ct);
        db.EmployeeRoles.RemoveRange(assignments);
        db.EmployeeRoleMappings.Remove(mapping);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<PermissionSetActivationViewModel[]> ListActivatablePermissionSetsAsync(ClaimsPrincipal admin, int directMappingId, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        var (ok, current) = Authorize(db,OnboardingAdminPermissions.RoleMappingsRead);
        if (!ok)
        {
            return Array.Empty<PermissionSetActivationViewModel>();
        }

        var direct = await db.EmployeeRoleMappings.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(m => m.EmployeeRoleMappingId == directMappingId && m.TenantId == current, ct);
        if (direct == null)
        {
            return Array.Empty<PermissionSetActivationViewModel>();
        }

        // Inheritance direction: the PermissionSet's role is the PermissiveRole (it GRANTS its permissions), the
        // DirectRole/Delegation role is the PermittedRole (it RECEIVES them) — that is how the modification
        // interceptor materializes RolePermissions onto the permitted role. So a set is active on this parent when
        // a RoleRole exists with PermittedRoleId == parent role and PermissiveRoleId == the set's role.
        var activeRoleIds = await db.RoleRoles.AsNoTracking()
            .Where(rr => rr.PermittedRoleId == direct.RoleId)
            .Select(rr => rr.PermissiveRoleId)
            .ToListAsync(ct);

        var query = db.EmployeeRoleMappings.IgnoreQueryFilters().AsNoTracking()
            .Where(m => m.TenantId == current && m.Kind == EmployeeRoleMappingKind.PermissionSet);
        query = ApplyFeatureGate(query);

        return await query
            .OrderBy(m => m.Role.RoleName)
            .Select(m => new PermissionSetActivationViewModel
            {
                PermissionSetMappingId = m.EmployeeRoleMappingId,
                RoleName = m.Role.RoleName,
                DisplayNameJson = m.DisplayNameJson,
                Active = activeRoleIds.Contains(m.RoleId)
            })
            .ToArrayAsync(ct);
    }

    public async Task<bool> SetPermissionSetActivationAsync(ClaimsPrincipal admin, int directMappingId, int permissionSetMappingId, bool active, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        // Read-authorize first (we need the parent's kind to pick the right assign authority), then enforce it.
        var (ok, current) = Authorize(db,OnboardingAdminPermissions.RoleMappingsRead);
        if (!ok)
        {
            return false;
        }

        // The parent may be a DirectRole or a Delegation role; both compose PermissionSets via role inheritance.
        var direct = await db.EmployeeRoleMappings.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(m => m.EmployeeRoleMappingId == directMappingId && m.TenantId == current
                                      && (m.Kind == EmployeeRoleMappingKind.DirectRole || m.Kind == EmployeeRoleMappingKind.Delegation), ct);
        var set = await db.EmployeeRoleMappings.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(m => m.EmployeeRoleMappingId == permissionSetMappingId && m.TenantId == current
                                      && m.Kind == EmployeeRoleMappingKind.PermissionSet, ct);
        if (direct == null || set == null)
        {
            return false;
        }

        // Assigning sets to a DirectRole is a DirectRole write; on a Delegation role the weaker delegate-assign tier
        // is enough (that is the whole point of the Delegation kind).
        if (!services.VerifyUserPermissions(OnboardingAdminHelper.RequiredAssignPermission(direct.Kind)))
        {
            return false;
        }

        // The PermissionSet's role is the PermissiveRole (grants permissions), the DirectRole/Delegation role is the
        // PermittedRole (receives them) — so the interceptor copies the set's permissions onto the parent role.
        var existing = await db.RoleRoles
            .FirstOrDefaultAsync(rr => rr.PermissiveRoleId == set.RoleId && rr.PermittedRoleId == direct.RoleId, ct);

        if (active && existing == null)
        {
            db.RoleRoles.Add(new RoleRole { PermissiveRoleId = set.RoleId, PermittedRoleId = direct.RoleId });
            await db.SaveChangesAsync(ct);
        }
        else if (!active && existing != null)
        {
            db.RoleRoles.Remove(existing);
            await db.SaveChangesAsync(ct);
        }

        return true;
    }

    /// <summary>
    /// Der Mandant des aktuellen Bereichs plus Admin-Riegel - die Regel steht in
    /// <see cref="OnboardingAdminHelper.Authorize"/>, weil sie fuer beide Strategien dieselbe ist. Bleibt
    /// als Wrapper stehen, damit die rund zwanzig Aufrufstellen unveraendert lesbar bleiben.
    /// </summary>
    private (bool ok, int tenantId) Authorize(TContext db, params string[] requiredAnyOf)
        => OnboardingAdminHelper.Authorize(db, services, requiredAnyOf);

    /// <summary>
    /// Restricts a role-mapping query to the ones visible in the current tenant: unless the caller holds the
    /// <see cref="OnboardingAdminPermissions.RoleMappingsAllFeatures"/> override, only neutral (no gate) mappings
    /// and mappings whose <c>VisibilityFeature</c> is currently activated in the tenant survive.
    /// </summary>
    private IQueryable<HierarchyEmployeeRoleMapping> ApplyFeatureGate(IQueryable<HierarchyEmployeeRoleMapping> query)
    {
        if (OnboardingAdminHelper.MayIgnoreFeatureGate(services))
        {
            return query;
        }

        var active = OnboardingAdminHelper.ActiveFeatureNames(services);
        return query.Where(m => m.VisibilityFeature == null || m.VisibilityFeature == "" || active.Contains(m.VisibilityFeature));
    }

    private Task<bool> ProfileInScopeAsync(TContext db, int billingProfileId, int current, CancellationToken ct)
        => db.BillingProfiles.IgnoreQueryFilters().AnyAsync(p => p.BillingProfileId == billingProfileId && p.TenantId == current, ct);

    private Task<bool> EmployeeInScopeAsync(TContext db, int employeeId, int current, CancellationToken ct)
        => db.Employees.IgnoreQueryFilters().AnyAsync(e => e.EmployeeId == employeeId && e.TenantId == current, ct);

    private static TAddress Apply<TAddress>(TAddress? existing, AddressInput input, string fallbackName)
        where TAddress : HierarchyAddress, new()
    {
        var target = existing ?? new TAddress();
        OnboardingAdminHelper.Fill(target, input, fallbackName);
        return target;
    }
}
