using ITVComponents.WebCoreToolkit.AspExtensions.Options;
using ITVComponents.WebCoreToolkit.Blazor.Extensions;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Flat;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Shared.Consent;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Shared.Extensibility;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Shared.Helpers;
using ITVComponents.WebCoreToolkit.Security;
using ITVComponents.WebCoreToolkit.EntityFramework.Onboarding.Tree;
using ITVComponents.WebCoreToolkit.Extensions;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Components.Admin;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Components.Onboarding;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Extensibility;
using ITVComponents.WebCoreToolkit.Blazor.TenantSettings;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Handlers;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Handlers.Impl;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Extensions;

/// <summary>
/// DI registrations for the OnboardingViews Blazor library. The host picks the strategy
/// at startup by calling either <see cref="AddMudBlazorOnboardingViews{TContext}"/> (flat,
/// <c>ISecurityContextWithOnboarding</c>) or <see cref="AddMudBlazorHierarchyOnboardingViews{TContext}"/>
/// (tree, <c>IHierarchySecurityContextWithOnboarding</c>). Both register the same routing
/// assembly so the <c>/Account/Onboarding/*</c> pages light up either way.
/// </summary>
public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddMudBlazorOnboardingViews<TContext>(this IServiceCollection services, AssemblyPartTypeLoadBehaviorOptions? partTypeLoadBehavior = null)
        where TContext : DbContext, ISecurityContextWithOnboarding
    {
        partTypeLoadBehavior ??= new AssemblyPartTypeLoadBehaviorOptions
        {
            DefaultBehavior = TypeRegisterBehavior.Use
        };

        services.AddBlazorRoutingAssembly(typeof(DependencyInjectionExtensions).Assembly, partTypeLoadBehavior);
        // Client helper for the register-and-wait join flow (writes the same-browser join nonce cookie).
        services.AddToolkitClientScript("_content/ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews/onboarding.js", true);
        // Zusatzangaben-Module: ohne konfigurierte Module ist das ein reiner Leerlauf - der Provider loest
        // den Plugin-Ladeweg erst auf, wenn wirklich Namen in den GlobalSettings stehen.
        services.TryAddScoped<ICustomCompanyInfoProvider, CustomCompanyInfoProvider>();
        // Zustimmungen: ebenfalls Leerlauf, solange in den GlobalSettings keine Punkte stehen. Generisch
        // ueber den Kontext, weil die Nachweise in der Security-Datenbank liegen.
        services.TryAddScoped<IConsentProvider, ConsentProvider<TContext>>();
        // Die eine Auskunft darueber, ob Selbstregistrierung offen ist - gelesen von der Anmeldeseite (zeigt
        // sie den Verweis?) UND von der Registrierungsseite (nimmt sie den Vorgang an?).
        services.TryAddScoped<ISelfRegistrationPolicy, SelfRegistrationPolicy>();

        if (partTypeLoadBehavior.ShouldLoadType(typeof(OnboardingHandler<>)))
        {
            services.AddScoped<IOnboardingHandler, OnboardingHandler<TContext>>();
            RegisterMyTenantsSettings(services);
            // Sends a user with an open direct-onboarding to "My tenants" (wirksam mit app.UsePendingSignInSteps()).
            services.TryAddEnumerable(ServiceDescriptor.Scoped<IPendingSignInStep, PendingOnboardingSignInStep>());
        }

        if (partTypeLoadBehavior.ShouldLoadType(typeof(FlatTenantInvitationHandler<>)))
        {
            // Flat variant: employee invitations only (SupportsTenantInvitations == false).
            services.AddScoped<ITenantInvitationHandler, FlatTenantInvitationHandler<TContext>>();
            services.TryAddScoped<IInvitationMailComposer, InvitationMailComposer>();
        }

        if (partTypeLoadBehavior.ShouldLoadType(typeof(FlatOnboardingAdminHandler<>)))
        {
            services.AddScoped<IOnboardingAdminHandler, FlatOnboardingAdminHandler<TContext>>();
            RegisterTenantSettingsModules(services, hierarchy: false);
        }

        return services;
    }

    public static IServiceCollection AddMudBlazorHierarchyOnboardingViews<TContext>(this IServiceCollection services, AssemblyPartTypeLoadBehaviorOptions? partTypeLoadBehavior = null)
        where TContext : DbContext, IHierarchySecurityContextWithOnboarding
    {
        partTypeLoadBehavior ??= new AssemblyPartTypeLoadBehaviorOptions
        {
            DefaultBehavior = TypeRegisterBehavior.Use
        };

        services.AddBlazorRoutingAssembly(typeof(DependencyInjectionExtensions).Assembly, partTypeLoadBehavior);
        // Client helper for the register-and-wait join flow (writes the same-browser join nonce cookie).
        services.AddToolkitClientScript("_content/ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews/onboarding.js", true);
        // Zusatzangaben-Module: ohne konfigurierte Module ist das ein reiner Leerlauf - der Provider loest
        // den Plugin-Ladeweg erst auf, wenn wirklich Namen in den GlobalSettings stehen.
        services.TryAddScoped<ICustomCompanyInfoProvider, CustomCompanyInfoProvider>();
        // Zustimmungen: ebenfalls Leerlauf, solange in den GlobalSettings keine Punkte stehen. Generisch
        // ueber den Kontext, weil die Nachweise in der Security-Datenbank liegen.
        services.TryAddScoped<IConsentProvider, ConsentProvider<TContext>>();
        // Die eine Auskunft darueber, ob Selbstregistrierung offen ist - gelesen von der Anmeldeseite (zeigt
        // sie den Verweis?) UND von der Registrierungsseite (nimmt sie den Vorgang an?).
        services.TryAddScoped<ISelfRegistrationPolicy, SelfRegistrationPolicy>();

        if (partTypeLoadBehavior.ShouldLoadType(typeof(HierarchyOnboardingHandler<>)))
        {
            services.AddScoped<IOnboardingHandler, HierarchyOnboardingHandler<TContext>>();
            RegisterMyTenantsSettings(services);
            // Sends a user with an open direct-onboarding to "My tenants" (wirksam mit app.UsePendingSignInSteps()).
            services.TryAddEnumerable(ServiceDescriptor.Scoped<IPendingSignInStep, PendingOnboardingSignInStep>());
        }

        if (partTypeLoadBehavior.ShouldLoadType(typeof(HierarchyTenantInvitationHandler<>)))
        {
            services.AddScoped<ITenantInvitationHandler, HierarchyTenantInvitationHandler<TContext>>();
            services.TryAddScoped<IInvitationMailComposer, InvitationMailComposer>();
        }

        if (partTypeLoadBehavior.ShouldLoadType(typeof(HierarchyOnboardingAdminHandler<>)))
        {
            services.AddScoped<IOnboardingAdminHandler, HierarchyOnboardingAdminHandler<TContext>>();
            RegisterTenantSettingsModules(services, hierarchy: true);
        }

        return services;
    }

    /// <summary>
    /// „Meine Mandanten" als zuschaltbarer Reiter der Mandanten-Einstellungen (Leitfaden §135): aus, solange der Host
    /// <c>account.mytenants</c> nicht in <c>TenantSettings:EnabledModules</c> nennt. Ohne Rechte: Die Liste zeigt nur
    /// die Mandanten des angemeldeten Benutzers, wie die Seite /Account/Onboarding/MyTenants.
    /// </summary>
    internal static void RegisterMyTenantsSettings(IServiceCollection services)
        => services.RegisterSettingsModule<MyTenantsSettings>(m =>
        {
            m.Key = "account.mytenants";
            m.TitleResource = typeof(OnboardingMessages);
            m.TitleKey = "Onb_MyTenants";
            m.Icon = global::MudBlazor.Icons.Material.Filled.Business;
            m.Order = 230;
            m.OptIn = true;
        });

    /// <summary>
    /// Die Reiter der Mandanten-Administration in den Mandanten-Einstellungen (Leitfaden §131). Nur zusammen mit dem
    /// Admin-Handler, den sie alle brauchen. Die Unter-Mandanten gibt es nur im Baum.
    /// </summary>
    internal static void RegisterTenantSettingsModules(IServiceCollection services, bool hierarchy)
    {
        var billingProfile = string.Join(",", OnboardingAdminPermissions.BillingProfileRead);
        services.RegisterSettingsModule<TenantAddressSettings>(m =>
        {
            m.Key = "tenant.address";
            m.TitleResource = typeof(OnboardingMessages);
            m.TitleKey = "OnbAdm_Tab_Address";
            m.Icon = global::MudBlazor.Icons.Material.Filled.ReceiptLong;
            m.Order = 100;
            m.RequiredPermissions = billingProfile;
        });
        services.RegisterSettingsModule<TenantLocaleSettings>(m =>
        {
            m.Key = "tenant.locale";
            m.TitleResource = typeof(OnboardingMessages);
            m.TitleKey = "OnbAdm_Tab_Locale";
            m.Icon = global::MudBlazor.Icons.Material.Filled.Language;
            m.Order = 110;
            m.RequiredPermissions = billingProfile;
        });
        services.RegisterSettingsModule<TenantUsersSettings>(m =>
        {
            m.Key = "tenant.users";
            m.TitleResource = typeof(OnboardingMessages);
            m.TitleKey = "OnbAdm_Tab_Users";
            m.Icon = global::MudBlazor.Icons.Material.Filled.People;
            m.Order = 200;
            m.RequiredPermissions = string.Join(",", OnboardingAdminPermissions.EmployeesRead);
        });
        services.RegisterSettingsModule<TenantRoleMappingsSettings>(m =>
        {
            m.Key = "tenant.rolemappings";
            m.TitleResource = typeof(OnboardingMessages);
            m.TitleKey = "OnbAdm_Tab_RoleMappings";
            m.Icon = global::MudBlazor.Icons.Material.Filled.AdminPanelSettings;
            m.Order = 210;
            m.RequiredPermissions = string.Join(",", OnboardingAdminPermissions.RoleMappingsRead);
        });
        if (hierarchy)
        {
            services.RegisterSettingsModule<TenantSubTenantsSettings>(m =>
            {
                m.Key = "tenant.subtenants";
                m.TitleResource = typeof(OnboardingMessages);
                m.TitleKey = "OnbAdm_Tab_SubTenants";
                m.Icon = global::MudBlazor.Icons.Material.Filled.AccountTree;
                m.Order = 220;
                m.RequiredPermissions = string.Join(",", OnboardingAdminPermissions.SubTenantsRead);
            });
        }

        services.RegisterSettingsModule<TenantConsentsSettings>(m =>
        {
            m.Key = "tenant.consents";
            m.TitleResource = typeof(OnboardingMessages);
            m.TitleKey = "OnbAdm_Tab_Consents";
            m.Icon = global::MudBlazor.Icons.Material.Filled.FactCheck;
            m.Order = 300;
            m.RequiredPermissions = OnboardingAdminPermissions.ConsentsView;
        });
    }

    /// <summary>
    /// Registriert eigene Masken fuer Zusatzangaben-Module. Ein Modul nennt in seinem <c>ViewKey</c> nur
    /// den Schluessel; welche Komponente dahinter steht, entscheidet der Host hier.
    /// </summary>
    /// <example>
    /// <code>
    /// services.ConfigureCustomCompanyInfoViews(c => c.RegisterView&lt;NetworkTypeView&gt;("mlm.networktype"));
    /// </code>
    /// Die Komponente liest ihren Zustand ueber
    /// <c>[CascadingParameter] CustomCompanyInfoViewContext</c> und erfuellt <c>ICustomCompanyInfoView</c>.
    /// </example>
    public static IServiceCollection ConfigureCustomCompanyInfoViews(this IServiceCollection services,
        Action<CustomCompanyInfoViewConfiguration> configure)
    {
        return services.Configure(configure);
    }
}
