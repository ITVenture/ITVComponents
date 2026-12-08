using System.Security.Claims;
using ITVComponents.Json;
using ITVComponents.Security;
using ITVComponents.WebCoreToolkit.Configuration;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree.Model;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Shared.Consent;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Shared.Extensibility;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Shared.Helpers;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Shared.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Shared.Options;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Helpers;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Helpers.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Helpers.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.TreeModels;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Tree;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Tree.Models;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ITVComponents.WebCoreToolkit.Security;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Handlers.Impl;

/// <summary>
/// Hierarchy-strategy onboarding handler. Operates against
/// <c>IHierarchySecurityContextWithOnboarding</c> (i.e. <c>AspNetCoreTreeTenants</c> +
/// <c>TreeCustomerOnboarding</c>). Compared to the flat handler, the create-tenant flow
/// honours <see cref="BillingProfileViewModel.ParentTenantId"/> so a new tenant can be
/// attached as a sub-tenant of an existing one the user is already a member of.
/// </summary>
public class HierarchyOnboardingHandler<TContext> : IOnboardingHandler
    where TContext : DbContext, IHierarchySecurityContextWithOnboarding
{
    private readonly IDbContextFactory<TContext> dbFactory;
    private readonly UserManager<User> userManager;
    private readonly IGlobalSettings<TenantSetupOptions> setupOptions;
    private readonly ITenantTemplateHelper<HierarchyTenant, HierarchyWebPlugin, HierarchyWebPluginConstant,
        HierarchyWebPluginGenericParameter, HierarchySequence, HierarchyTenantSetting,
        HierarchyTenantFeatureActivation, HierarchyExternalOAuthService, HierarchyExternalOAuthServiceState,
        HierarchyExternalOAuthServiceTenantLogin, HierarchyTenantContextSecurityTrustConfig> tenantInitializer;
    private readonly ICustomCompanyInfoProvider customInfo;
    private readonly IConsentProvider consent;
    private readonly ILogger<HierarchyOnboardingHandler<TContext>> logger;
    private readonly IPermissionScope? permissionScope;

    public HierarchyOnboardingHandler(
        IDbContextFactory<TContext> dbFactory,
        UserManager<User> userManager,
        IGlobalSettings<TenantSetupOptions> setupOptions,
        ITenantTemplateHelper<HierarchyTenant, HierarchyWebPlugin, HierarchyWebPluginConstant,
            HierarchyWebPluginGenericParameter, HierarchySequence, HierarchyTenantSetting,
            HierarchyTenantFeatureActivation, HierarchyExternalOAuthService, HierarchyExternalOAuthServiceState,
            HierarchyExternalOAuthServiceTenantLogin, HierarchyTenantContextSecurityTrustConfig> tenantInitializer,
        ICustomCompanyInfoProvider customInfo,
        IConsentProvider consent,
        ILogger<HierarchyOnboardingHandler<TContext>> logger,
        IPermissionScope? permissionScope = null)
    {
        this.dbFactory = dbFactory;
        this.userManager = userManager;
        this.setupOptions = setupOptions;
        this.tenantInitializer = tenantInitializer;
        this.customInfo = customInfo;
        this.consent = consent;
        this.logger = logger;
        this.permissionScope = permissionScope;
    }

    public bool UseHierarchy => true;

    public OnboardingParentPolicy ParentPolicy
    {
        get
        {
            var cfg = setupOptions.ValueOrDefault;
            var hasDefault = !string.IsNullOrEmpty(cfg?.DefaultParentTenant);
            var allowRoot = cfg?.AllowRootTenantCreation ?? true;
            // The choice "top level" or "below one of my tenants" is always offered (§136). "Top level" still follows
            // the system settings: with a DefaultParentTenant it lands below that one. A pick is only mandatory when
            // roots are disallowed and there is no default to fall back to.
            return new OnboardingParentPolicy(ShowPicker: true, ParentRequired: !allowRoot && !hasDefault,
                TopLevelParent: hasDefault ? cfg!.DefaultParentTenant : null);
        }
    }

    public async Task<int?> CreateTenantAsync(ClaimsPrincipal user, BillingProfileViewModel input, CancellationToken ct = default)
    {
        // Die Zusatzangaben werden VOR der Anlage geprueft: entstuende der Tenant erst und wuerde dann
        // beanstandet, muesste er wieder weg - und genau das laesst sich mit den Modulen, die in fremde
        // Ablagen schreiben, nicht sauber zuruecknehmen.
        var infoCtx = CustomCompanyInfoOnboardingHelper.ContextFor(input, CustomInfoMode.Create, null, user);
        if (!await CustomCompanyInfoOnboardingHelper.AcceptsAsync(customInfo, input, infoCtx, logger, ct))
        {
            return null;
        }

        // Standalone entry point (no pending record): create the tenant atomically on its own context + transaction,
        // so tenant/admin/profile creation and the template application commit or roll back together.
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var strategy = db.Database.CreateExecutionStrategy();
        var created = await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var result = await CreateOrResumeTenantAsync(user, input, db, null, ct);
            if (result == null)
            {
                return ((int tenantId, int billingProfileId)?)null;
            }

            await tx.CommitAsync(ct);
            return result;
        });

        if (created == null)
        {
            return null;
        }

        // Erst nach dem Commit: vorher gibt es die TenantId nicht, an der die Angaben haengen.
        await CustomCompanyInfoOnboardingHelper.PersistAsync(customInfo, input, infoCtx, created.Value.tenantId, logger, ct);

        // Ebenso der Zustimmungs-Nachweis. Er haengt an der TenantId und nicht an der zurueckgelieferten
        // BillingProfileId - die beiden werden hier leicht verwechselt.
        var owner = await userManager.GetUserAsync(user);
        await ConsentOnboardingHelper.RecordAsync(consent, input, created.Value.tenantId, owner?.Id, owner?.Email, logger, ct);
        return created.Value.billingProfileId;
    }

    /// <summary>
    /// Core tenant-creation logic that runs on the SUPPLIED, caller-owned context (so it participates in the caller's
    /// transaction) and does NOT commit. When <paramref name="resumeTenantId"/> is set, a tenant was already created
    /// for this onboarding by a previous attempt — reuse it (idempotent template re-apply) instead of creating a
    /// duplicate; a stale marker falls through to fresh creation. Returns the tenant id + billing-profile id, or null
    /// on rejection/failure (the caller rolls back).
    /// </summary>
    private async Task<(int tenantId, int billingProfileId)?> CreateOrResumeTenantAsync(ClaimsPrincipal user,
        BillingProfileViewModel input, TContext db, int? resumeTenantId, CancellationToken ct)
    {
        var owner = await userManager.GetUserAsync(user);
        if (owner == null)
        {
            return null;
        }

        if (resumeTenantId is int rid)
        {
            var resumed = await TryResumeTenantAsync(db, owner, input, rid, ct);
            if (resumed != null)
            {
                return resumed;
            }
        }

        // A valid invitation token pins the parent and, optionally, the template/role to apply.
        var invitation = await ResolveInvitationAsync(db, input.InvitationToken, ct);

        // Ein gewaehlter Elternmandant muss einer sein, in dem der Benutzer TenantAdmin hat (wie ListEligibleParentsAsync):
        // die Auswahl kommt vom Client und darf keinen fremden Teilbaum oeffnen. Mit Einladung gilt deren Elternmandant.
        if (invitation?.ParentTenantId == null && input.ParentTenantId is int requestedParent
            && !AdministeredFrom(db, owner.Id, null, requestedParent).Any(t => t.TenantId == requestedParent))
        {
            logger.LogWarning("Onboarding rejected: user {User} picked tenant {ParentTenantId} as parent, but holds no {Permission} there.",
                owner.Id, requestedParent, ToolkitPermission.TenantAdmin);
            return null;
        }

        // Parent precedence: invitation wins; then explicit pick; then the configured DefaultParentTenant.
        // If still none and roots are disabled, reject onboarding so no further root tenants can be created.
        var parentId = invitation?.ParentTenantId ?? await ResolveParentTenantIdAsync(db, input.ParentTenantId, ct);
        if (parentId == null && !(setupOptions.ValueOrDefault?.AllowRootTenantCreation ?? true))
        {
            logger.LogWarning("Onboarding rejected: root-tenant creation is disabled but no parent could be resolved.");
            return null;
        }

        var displayName = input.ProfileType == ProfileType.Company
            ? input.CompanyName ?? owner.Email ?? owner.UserName ?? ""
            : $"{input.FirstName} {input.LastName}".Trim();

        var tenant = new HierarchyTenant
        {
            DisplayName = displayName,
            TenantName = Guid.NewGuid().ToString("N"),
            TenantPassword = ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Security.TenantKeys.CreateProtected(),
            ParentTenantId = parentId,
            TimeZone = TenantLocaleInput.TimeZone(input.TimeZone, logger),
            Culture = TenantLocaleInput.Culture(input.Culture, logger)
        };
        db.Tenants.Add(tenant);

        var admin = new HierarchyTenantUser { Enabled = true, Tenant = tenant, UserId = owner.Id };
        db.TenantUsers.Add(admin);

        var profile = new HierarchyBillingProfile
        {
            ProfileType = input.ProfileType,
            FirstName = input.FirstName,
            LastName = input.LastName,
            CompanyName = input.CompanyName,
            VatNumber = input.VatNumber,
            Email = input.Email,
            PhoneNumber = input.PhoneNumber,
            OwnerUserId = owner.Id,
            Tenant = tenant,
            Admin = admin,
            UseInvoiceAddr = input.UseInvoiceAddr,
            DefaultAddress = MapAddress<HierarchyDefaultAddress>(input.DefaultAddress, fallbackName: displayName),
            InvoiceAddress = input.UseInvoiceAddr ? MapAddress<HierarchyInvoiceAddress>(input.InvoiceAddress, fallbackName: displayName) : null
        };
        db.BillingProfiles.Add(profile);

        if (input.ProfileType == ProfileType.Company)
        {
            db.Employees.Add(new HierarchyEmployee
            {
                InvitationStatus = InvitationStatus.Committed,
                EMail = input.Email,
                BillingProfile = profile,
                // FK scalar, not the navigation: 'owner' is tracked by the userManager's context, not by this
                // per-operation 'db'. Assigning it as a navigation makes EF treat it as a new principal and emit
                // INSERT INTO Users → PK violation. The user already exists, so only the FK is needed.
                UserId = owner.Id,
                TenantUser = admin,
                FirstName = "Admin",
                LastName = "Admin",
                Tenant = tenant
            });
        }

        await db.SaveChangesAsync(ct);

        await ApplyTenantTemplateAsync(db, tenant, admin, invitation?.TemplateName, invitation?.RoleName, ct);

        if (invitation != null)
        {
            invitation.Status = InvitationStatus.Committed;
            invitation.ChildTenantId = tenant.TenantId;
            invitation.AcceptedByUserId = owner.Id;
            await db.SaveChangesAsync(ct);
        }

        return (tenant.TenantId, profile.BillingProfileId);
    }

    /// <summary>
    /// Resumes onboarding on an already-created tenant: re-applies the (idempotent) template and grants the admin
    /// role again. Returns null when the marker is stale (tenant/admin/profile no longer present), so the caller
    /// falls back to a fresh creation.
    /// </summary>
    private async Task<(int tenantId, int billingProfileId)?> TryResumeTenantAsync(TContext db, User owner,
        BillingProfileViewModel input, int tenantId, CancellationToken ct)
    {
        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.TenantId == tenantId, ct);
        var admin = await db.TenantUsers.FirstOrDefaultAsync(tu => tu.TenantId == tenantId && tu.UserId == owner.Id, ct);
        var profile = await db.BillingProfiles.FirstOrDefaultAsync(p => p.TenantId == tenantId && p.OwnerUserId == owner.Id, ct);
        if (tenant == null || admin == null || profile == null)
        {
            logger.LogWarning("Onboarding resume marker points at tenant {TenantId} but its tenant/admin/profile is incomplete; creating fresh.", tenantId);
            return null;
        }

        var invitation = await ResolveInvitationAsync(db, input.InvitationToken, ct);
        await ApplyTenantTemplateAsync(db, tenant, admin, invitation?.TemplateName, invitation?.RoleName, ct);
        if (invitation != null)
        {
            invitation.Status = InvitationStatus.Committed;
            invitation.ChildTenantId = tenant.TenantId;
            invitation.AcceptedByUserId = owner.Id;
            await db.SaveChangesAsync(ct);
        }

        return (tenant.TenantId, profile.BillingProfileId);
    }

    /// <summary>
    /// Loads a still-pending invitation for the given token. Returns null when the token is empty, unknown
    /// or already consumed/revoked. A past-due invitation is flipped to <see cref="InvitationStatus.Expired"/>
    /// (persisted) and treated as null.
    /// </summary>
    private async Task<TenantInvitation> ResolveInvitationAsync(TContext db, string token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        var invitation = await db.TenantInvitations
            .FirstOrDefaultAsync(i => i.Token == token && i.Status == InvitationStatus.Pending, ct);
        if (invitation == null)
        {
            return null;
        }

        if (invitation.ExpiresUtc < DateTime.UtcNow)
        {
            invitation.Status = InvitationStatus.Expired;
            await db.SaveChangesAsync(ct);
            return null;
        }

        return invitation;
    }

    public async Task<OnboardingStartResult> StartOnboardingAsync(OnboardingStartInput input, CancellationToken ct = default)
    {
        using var db = dbFactory.CreateDbContext();
        return await OnboardingPendingHelper.StartAsync(db, userManager, input, ct);
    }

    public Task<OnboardingStartResult> RegisterAccountAsync(string email, string password, CancellationToken ct = default)
        => OnboardingPendingHelper.RegisterAccountAsync(userManager, email, password);

    public async Task<bool> IsEmailConfirmedAsync(string email, CancellationToken ct = default)
    {
        // Read on a FRESH, no-tracking per-operation context. The confirmation is committed in a different scope
        // (the ConfirmEmail tab); the injected circuit-scoped userManager caches the user it loaded on the first
        // poll, and EF never refreshes a tracked entity's scalars on re-query, so FindByEmailAsync would report
        // EmailConfirmed=false forever and the waiting page would poll endlessly without ever advancing.
        var normalized = userManager.NormalizeEmail(email);
        using var db = dbFactory.CreateDbContext();
        return await db.Set<User>().AsNoTracking()
            .AnyAsync(u => u.NormalizedEmail == normalized && u.EmailConfirmed, ct);
    }

    public async Task StoreJoinNonceAsync(string email, string nonce, CancellationToken ct = default)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user != null)
        {
            await userManager.SetAuthenticationTokenAsync(user, "Onboarding", "JoinNonce", nonce);
        }
    }

    public Task<bool> HasPendingOnboardingAsync(ClaimsPrincipal user, CancellationToken ct = default)
        => OnboardingPendingHelper.HasPendingAsync(dbFactory, userManager, user, ct, logger);

    public async Task<bool> CompletePendingOnboardingAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        // One context + one transaction for the whole flow: consuming the pending record, creating the tenant and
        // applying the template all commit or roll back together (see OnboardingPendingHelper.CompleteAsync). The
        // core runs on the shared context and does not commit; CompleteAsync owns the transaction.
        PendingCompletion completion = await OnboardingPendingHelper.CompleteAsync(dbFactory, userManager, user, CreateOrResumeTenantAsync, ct, logger);
        if (!completion.Completed)
        {
            return false;
        }

        // Hier wird bewusst NICHT mehr geprueft und nichts mehr abgelehnt: der Benutzer hat gerade seine
        // Mailadresse bestaetigt und kann nichts mehr eingeben. Wuerde ein inzwischen hinzugekommenes
        // Pflicht-Modul die Fertigstellung blockieren, saesse er dauerhaft fest. Was fehlt, meldet der
        // Provider - nachtragen laesst es sich im Firmenprofil.
        await CustomCompanyInfoOnboardingHelper.PersistAsync(customInfo, completion.Profile,
            CustomCompanyInfoOnboardingHelper.ContextFor(completion.Profile, CustomInfoMode.Create, completion.TenantId, user),
            completion.TenantId, logger, ct);

        // Der Zustimmungs-Nachweis stammt aus dem geparkten Vorgang: der Benutzer hat vor der
        // Mailbestaetigung zugestimmt, und genau dieser Zeitpunkt steht in den Antworten.
        await ConsentOnboardingHelper.RecordAsync(consent, completion.Profile, completion.TenantId,
            completion.UserId, completion.Email, logger, ct);
        return true;
    }

    public async Task<ParticipatingTenantViewModel[]> ListMyTenantsAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        var owner = await userManager.GetUserAsync(user);
        if (owner == null)
        {
            return Array.Empty<ParticipatingTenantViewModel>();
        }

        using var db = dbFactory.CreateDbContext();

        var ownedPersonal = await db.BillingProfiles.AsNoTracking()
            .Where(p => p.OwnerUserId == owner.Id && p.ProfileType == ProfileType.Personal)
            .Select(p => new ParticipatingTenantViewModel
            {
                BillingProfileId = p.BillingProfileId,
                ProfileType = p.ProfileType,
                Name = (p.FirstName ?? "") + " " + (p.LastName ?? ""),
                DefaultEmail = p.Email,
                StatusText = nameof(InvitationStatus.Committed),
                Status = InvitationStatus.Committed,
                TenantCreated = p.TenantId != null
            })
            .ToListAsync(ct);

        var employeeBased = await (from p in db.BillingProfiles.AsNoTracking()
            join e in db.Employees.AsNoTracking()
                on new { p.BillingProfileId, Email = owner.Email } equals new { e.BillingProfileId, Email = e.EMail }
            select new ParticipatingTenantViewModel
            {
                BillingProfileId = p.BillingProfileId,
                ProfileType = p.ProfileType,
                Name = p.DefaultAddress != null ? p.DefaultAddress.Name : (p.CompanyName ?? ""),
                DefaultEmail = p.Email,
                StatusText = e.InvitationStatus.ToString(),
                Status = e.InvitationStatus,
                TenantCreated = p.TenantId != null
            }).ToListAsync(ct);

        return ownedPersonal.Concat(employeeBased)
            .GroupBy(v => v.BillingProfileId)
            .Select(g => g.First())
            .ToArray();
    }

    public async Task<bool> AcceptInvitationAsync(ClaimsPrincipal user, int billingProfileId, CancellationToken ct = default)
    {
        var owner = await userManager.GetUserAsync(user);
        if (owner == null)
        {
            return false;
        }

        using var db = dbFactory.CreateDbContext();

        var employee = await (from e in db.Employees
            where e.BillingProfileId == billingProfileId
                  && e.EMail == owner.Email
                  && e.InvitationStatus == InvitationStatus.Pending
            select e).FirstOrDefaultAsync(ct);
        if (employee == null)
        {
            return false;
        }

        var tenant = employee.Tenant;
        if (!await db.TenantUsers.AnyAsync(n => n.UserId == owner.Id && n.TenantId == tenant.TenantId, ct))
        {
            var tu = new HierarchyTenantUser
            {
                Enabled = true,
                Tenant = tenant,
                // FK scalar, not the navigation: 'owner' belongs to the userManager's context. Attaching it to
                // this per-operation 'db' as a navigation would make EF re-INSERT the existing user (PK violation).
                UserId = owner.Id
            };
            db.TenantUsers.Add(tu);

            var rolesForEmployee = await (from er in db.EmployeeRoles
                join m in db.EmployeeRoleMappings on er.EmployeeRoleMappingId equals m.EmployeeRoleMappingId
                join r in db.SecurityRoles on m.RoleId equals r.RoleId
                where er.EmployeeId == employee.EmployeeId && r.TenantId == tenant.TenantId
                select r).ToListAsync(ct);
            foreach (var role in rolesForEmployee)
            {
                db.TenantUserRoles.Add(new UserRole { Role = role, User = tu });
            }

            employee.UserId = owner.Id;
            employee.TenantUser = tu;
        }

        employee.InvitationStatus = InvitationStatus.Committed;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> AssignDefaultTenantAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        string? wanted = setupOptions.ValueOrDefault?.DefaultUserTenant;
        if (string.IsNullOrWhiteSpace(wanted))
        {
            return false;
        }

        var owner = await userManager.GetUserAsync(user);
        if (owner == null)
        {
            logger.LogWarning("Skipped the assignment to the default tenant: no account could be resolved for the signed-in user.");
            return false;
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);

        // Gehoert er schon irgendwo dazu, ist nichts zu tun - das ist der Normalfall bei jedem weiteren
        // Aufruf und keine Meldung wert.
        if (await db.TenantUsers.IgnoreQueryFilters().AnyAsync(n => n.UserId == owner.Id, ct))
        {
            return false;
        }

        // Eine wartende Einladung hat Vorrang: sie fuehrt ihn dorthin, wo er hingehoert.
        if (await db.Employees.IgnoreQueryFilters()
                .AnyAsync(e => e.EMail == owner.Email && e.InvitationStatus == InvitationStatus.Pending, ct))
        {
            logger.LogDebug("User {Email} is not assigned to the default tenant: an invitation is pending.", owner.Email);
            return false;
        }

        // Ohne Filter gelesen: der Benutzer hat auf diesen Mandanten noch keinen Zugriff - genau deshalb
        // ist er ja hier. Mit aktiven Mandanten-Filtern faende die Abfrage nichts.
        var tenant = await db.Tenants.IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.TenantNameLower == (wanted ?? "").ToLower() || t.DisplayName.ToLower() == (wanted ?? "").ToLower(), ct);
        if (tenant == null)
        {
            logger.LogError("The tenant '{Tenant}' configured as default does not exist; user {Email} is left without a tenant.", wanted, owner.Email);
            return false;
        }

        var tenantUser = new HierarchyTenantUser
        {
            Enabled = true,
            TenantId = tenant.TenantId,
            // FK-Skalar und nicht die Navigation: 'owner' gehoert dem Kontext des UserManagers. Als
            // Navigation angehaengt hielte EF ihn fuer einen neuen Datensatz und wuerde ihn einzufuegen
            // versuchen - PK-Verletzung auf einem Benutzer, den es laengst gibt.
            UserId = owner.Id
        };
        db.TenantUsers.Add(tenantUser);

        string? roleName = setupOptions.ValueOrDefault?.DefaultUserTenantRole;
        if (!string.IsNullOrWhiteSpace(roleName))
        {
            var role = await db.SecurityRoles.IgnoreQueryFilters()
                .FirstOrDefaultAsync(r => r.TenantId == tenant.TenantId && r.RoleName == roleName, ct);
            if (role != null)
            {
                db.TenantUserRoles.Add(new UserRole { Role = role, User = tenantUser });
            }
            else
            {
                // Der Benutzer wird trotzdem Mitglied - aber ohne Rolle sieht er nichts, und ohne diese
                // Zeile wuerde man die Ursache im Mandanten suchen statt in der Konfiguration.
                logger.LogError("The role '{Role}' configured as default does not exist in tenant '{Tenant}'; user {Email} is assigned without a role.", roleName, wanted, owner.Email);
            }
        }
        else
        {
            logger.LogWarning("No role is configured for the default tenant '{Tenant}'; user {Email} is assigned without a role and will probably see nothing.", wanted, owner.Email);
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("User {Email} was assigned to the default tenant '{Tenant}'.", owner.Email, wanted);
        return true;
    }

    public Task<TenantPickerItem[]> ListEligibleParentsAsync(ClaimsPrincipal user, CancellationToken ct = default)
        => ListEligibleParentsAsync(user, null, ct);

    public async Task<TenantPickerItem[]> ListEligibleParentsAsync(ClaimsPrincipal user, string? viewpointTenant, CancellationToken ct = default)
    {
        var owner = await userManager.GetUserAsync(user);
        if (owner == null)
        {
            return Array.Empty<TenantPickerItem>();
        }

        // Ausgangspunkt: der mitgegebene Mandant, sonst der aktuelle. Auf /Account/... ohne Mandanten-Segment ist der
        // aktuelle der erste berechtigte - darum geben die Einstellungen ihren Mandanten mit.
        var viewpoint = !string.IsNullOrEmpty(viewpointTenant) ? viewpointTenant : permissionScope?.PermissionPrefix;
        if (string.IsNullOrEmpty(viewpoint))
        {
            logger.LogDebug("No current tenant for user {User}; the parent picker offers no tenant to create below.", owner.Id);
            return Array.Empty<TenantPickerItem>();
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var administered = AdministeredFrom(db, owner.Id, viewpoint, null)
            .GroupBy(t => t.TenantId).Select(g => g.First())
            .OrderBy(t => t.DisplayName ?? t.TenantName)
            .Select(t => (t.TenantId, Name: t.DisplayName ?? t.TenantName, t.ParentTenantId))
            .ToList();
        return await ArrangeAsync(db, owner.Id, administered, ct);
    }

    /// <summary>
    /// The viewpoint tenant and the tenants below it in which the user holds <c>TenantAdmin</c>, directly or through
    /// roles inherited from parent tenants (<c>ChildTenantsWith</c>). Either <paramref name="viewpointName"/> or
    /// <paramref name="viewpointId"/>. A failure is logged and yields nothing: no tenant is offered, none accepted.
    /// </summary>
    private List<HierarchyTenant> AdministeredFrom(TContext db, string userId, string? viewpointName, int? viewpointId)
    {
        var required = new[] { ToolkitPermission.TenantAdmin };
        try
        {
            return (viewpointId != null
                    ? db.ChildTenantsWith(userId, viewpointId, required)
                    : db.ChildTenantsWith(userId, viewpointName!, required))
                .ToList();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The tenants administered by user {User} below '{Viewpoint}' could not be read; no parent tenant is offered or accepted.",
                userId, (object?)viewpointId ?? viewpointName);
            return new List<HierarchyTenant>();
        }
    }

    /// <summary>
    /// Places the picker entries in a tree: each hangs below its nearest ancestor that is itself in the list.
    /// Intermediate tenants without the permission are skipped, never shown.
    /// </summary>
    private async Task<TenantPickerItem[]> ArrangeAsync(TContext db, string userId,
        List<(int TenantId, string Name, int? ParentTenantId)> own, CancellationToken ct)
    {
        var eligible = own.Select(t => t.TenantId).ToHashSet();
        var parentOf = own.ToDictionary(t => t.TenantId, t => t.ParentTenantId);
        var open = own.Where(t => t.ParentTenantId is int p && !eligible.Contains(p))
            .Select(t => t.ParentTenantId!.Value).Distinct().ToList();
        for (var depth = 0; open.Count != 0 && depth < MaxTreeDepth; depth++)
        {
            var batch = open;
            var rows = await db.Tenants.AsNoTracking()
                .Where(t => batch.Contains(t.TenantId))
                .Select(t => new { t.TenantId, t.ParentTenantId })
                .ToListAsync(ct);
            foreach (var row in rows)
            {
                parentOf[row.TenantId] = row.ParentTenantId;
            }

            open = rows.Where(r => r.ParentTenantId is int p && !eligible.Contains(p) && !parentOf.ContainsKey(p))
                .Select(r => r.ParentTenantId!.Value).Distinct().ToList();
        }

        if (open.Count != 0)
        {
            logger.LogWarning("The tenant tree above the tenants administered by user {User} is deeper than {Depth} levels or cyclic; the parent picker shows the remaining tenants at the top.",
                userId, MaxTreeDepth);
        }

        int? NearestEligibleAncestor(int tenantId)
        {
            var seen = new HashSet<int> { tenantId };
            var current = parentOf.GetValueOrDefault(tenantId);
            while (current is int c && seen.Add(c))
            {
                if (eligible.Contains(c))
                {
                    return c;
                }

                current = parentOf.GetValueOrDefault(c);
            }

            return null;
        }

        return own.Select(t => new TenantPickerItem(t.TenantId, t.Name, NearestEligibleAncestor(t.TenantId))).ToArray();
    }

    /// <summary>Upper bound for walking up the tenant tree when building the parent picker.</summary>
    private const int MaxTreeDepth = 32;

    /// <summary>
    /// Applies a tenant template and grants the admin role. An invitation may override the configured
    /// defaults: <paramref name="templateNameOverride"/> / <paramref name="adminRoleOverride"/> take
    /// precedence over <c>TenantSetupOptions.BasicTenantTemplate</c> / <c>AdminUserRole</c> when set.
    /// </summary>
    private async Task ApplyTenantTemplateAsync(TContext db, HierarchyTenant tenant, HierarchyTenantUser admin,
        string templateNameOverride, string adminRoleOverride, CancellationToken ct)
    {
        var cfg = setupOptions.ValueOrDefault;
        var adminRole = !string.IsNullOrEmpty(adminRoleOverride) ? adminRoleOverride : cfg?.AdminUserRole;

        var resolved = await OnboardingTemplateResolver.ResolveAsync(db.TenantTypes, db.TenantTemplates, cfg,
            templateNameOverride, logger, ct);
        if (resolved == null)
        {
            return;
        }

        // Tag the tenant with the resolved TenantType (BasicTenantType path) unless it already carries one, so a later
        // re-apply can resolve "the tenant's template" from its type.
        if (resolved.TenantTypeId != null && tenant.TenantTypeId == null)
        {
            tenant.TenantTypeId = resolved.TenantTypeId;
        }

        var markup = resolved.Markup;
        // Apply on the SAME context 'db' (external-context overload) so the template writes enlist in the caller's
        // transaction instead of a separately-leased context that would commit independently.
        tenantInitializer.ApplyTemplate(db, tenant, markup, baseCtx =>
        {
            if (baseCtx is not IHierarchySecurityContextWithOnboarding ctx) return;
            if (string.IsNullOrEmpty(adminRole)) return;
            var role = ctx.SecurityRoles.FirstOrDefault(n => n.TenantId == tenant.TenantId && n.RoleName == adminRole);
            if (role == null) return;
            // FK scalar, not the navigation: 'admin' was saved above, so its PK is populated. Assigning the scalar
            // keeps this correct no matter which context tracks 'admin' — via a navigation, a context that does not
            // track it would treat it (and its Tenant) as new principals and emit INSERTs with explicit identity
            // values → "Cannot insert explicit value for identity column". 'role' is read from 'ctx', so its
            // navigation is safe.
            ctx.TenantUserRoles.Add(new UserRole { Role = role, TenantUserId = admin.TenantUserId });
            ctx.SaveChanges();
        });
    }

    /// <summary>
    /// Resolves the parent tenant for a new tenant: an explicitly requested parent wins; otherwise the
    /// DB-configured <c>DefaultParentTenant</c> (matched by TenantName, fallback DisplayName) is used.
    /// Returns null when neither applies (root tenant — caller decides whether that is permitted).
    /// </summary>
    private async Task<int?> ResolveParentTenantIdAsync(TContext db, int? requested, CancellationToken ct)
    {
        if (requested != null)
        {
            return requested;
        }

        var name = setupOptions.ValueOrDefault?.DefaultParentTenant;
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        var parentId = await db.Tenants.AsNoTracking()
            .Where(t => t.TenantNameLower == (name ?? "").ToLower() || t.DisplayName.ToLower() == (name ?? "").ToLower())
            .Select(t => (int?)t.TenantId)
            .FirstOrDefaultAsync(ct);
        if (parentId == null)
        {
            logger.LogWarning("Configured DefaultParentTenant '{Name}' was not found; new tenant gets no parent.", name);
        }
        return parentId;
    }

    private static TAddress? MapAddress<TAddress>(AddressInput input, string fallbackName)
        where TAddress : HierarchyAddress, new()
    {
        if (input == null) return null;
        return new TAddress
        {
            Name = string.IsNullOrWhiteSpace(input.Name) ? fallbackName : input.Name,
            Addition1 = input.Addition1,
            Addition2 = input.Addition2,
            Street = input.Street,
            Number = input.Number,
            Zip = input.Zip ?? string.Empty,
            City = input.City ?? string.Empty
        };
    }
}
