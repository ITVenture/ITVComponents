using ITVComponents.WebCoreToolkit.AspExtensions.Options;
using ITVComponents.WebCoreToolkit.Blazor.Extensions;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSecurityViews.Components.ClientApps;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSecurityViews.Components.ExternalServices;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSecurityViews.Components.SharedAssets;
using ITVComponents.WebCoreToolkit.Blazor.TenantSettings;
using ITVComponents.WebCoreToolkit.Blazor.SharedComponents.Diagnostics;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Helpers.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Models.Base;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Models.FlatTenantModels;
using ITVComponents.WebCoreToolkit.Extensions;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSecurityViews.Handlers;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSecurityViews.Handlers.Impl;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSecurityViews.Extensions;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddMudBlazorTenantSecurityViews<TContext, TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission,
        TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
        TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization,
        TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
        TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
        TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
        TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
        TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
        TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>(this IServiceCollection services, AssemblyPartTypeLoadBehaviorOptions? partTypeLoadBehaviorOptions)
        where TContext : DbContext, ISecurityContext<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission,
            TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu, TTenantNavigation, TQuery,
            TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization, TUserWidget, TUserProperty,
            TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset,
            TSharedAssetUserFilter, TSharedAssetTenantFilter, TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp, TClientAppPermission, TClientAppAccess, TWebPlugin,
            TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation,
            TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>
        where TTenant : Tenant, new()
        where TUser : class
        where TRole : Role<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>, new()
        where TPermission : Permission<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>, new()
        where TUserRole : UserRole<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>, new()
        where TRolePermission : RolePermission<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>, new()
        where TTenantUser : TenantUser<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>, new()
        where TRoleRole : RoleRole<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>, new()
        where TGlobalRole : GlobalRole<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>, new()
        where TGlobalRolePermission : GlobalRolePermission<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>, new()
        where TGRoleLRole : GRoleLRole<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>, new()
        where TNavigationMenu : NavigationMenu<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu, TTenantNavigation>, new()
        where TTenantNavigation : TenantNavigationMenu<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu, TTenantNavigation>, new()
        where TQuery : DiagnosticsQuery<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TQuery, TQueryParameter, TTenantQuery>, new()
        where TQueryParameter : DiagnosticsQueryParameter<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TQuery, TQueryParameter, TTenantQuery>, new()
        where TTenantQuery : TenantDiagnosticsQuery<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TQuery, TQueryParameter, TTenantQuery>, new()
        where TWidget : DashboardWidget<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization>, new()
        where TWidgetParam : DashboardParam<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization>, new()
        where TWidgetLocalization : DashboardWidgetLocalization<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization>, new()
        where TUserWidget : UserWidget<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization>
        where TUserProperty : CustomUserProperty<TUserId, TUser>
        where TAssetTemplate : AssetTemplate<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature>, new()
        where TAssetTemplatePath : AssetTemplatePath<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature>, new()
        where TAssetTemplateGrant : AssetTemplateGrant<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature>, new()
        where TAssetTemplateFeature : AssetTemplateFeature<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature>, new()
        where TSharedAsset : SharedAsset<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter>
        where TSharedAssetUserFilter : SharedAssetUserFilter<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter>
        where TSharedAssetTenantFilter : SharedAssetTenantFilter<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter>
        where TClientAppTemplate : ClientAppTemplate<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAppPermission, TAppPermissionSet, TClientAppTemplate>, new()
        where TAppPermission : AppPermission<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAppPermission, TAppPermissionSet, TClientAppTemplate>, new()
        where TAppPermissionSet : AppPermissionSet<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAppPermission, TAppPermissionSet, TClientAppTemplate>, new()
        where TClientApp : ClientApp<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAppPermission, TAppPermissionSet, TClientAppPermission, TClientApp, TClientAppAccess, TClientAppTemplate>, new()
        where TClientAppPermission : ClientAppPermission<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAppPermission, TAppPermissionSet, TClientAppPermission, TClientApp, TClientAppAccess, TClientAppTemplate>, new()
        where TClientAppAccess : ClientAppAccess<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAppPermission, TAppPermissionSet, TClientAppPermission, TClientApp, TClientAppAccess, TClientAppTemplate>
        where TWebPlugin : WebPlugin<TTenant, TWebPlugin, TWebPluginGenericParameter>, new()
        where TWebPluginConstant : WebPluginConstant<TTenant>, new()
        where TWebPluginGenericParameter : WebPluginGenericParameter<TTenant, TWebPlugin, TWebPluginGenericParameter>, new()
        where TSequence : Sequence<TTenant>, new()
        where TTenantSetting : TenantSetting<TTenant>, new()
        where TTenantFeatureActivation : TenantFeatureActivation<TTenant>, new()
        where TExternalOAuthService : ExternalOAuthService<TTenant, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin>, new()
        where TExternalOAuthServiceState : ExternalOAuthServiceState<TTenant, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin>
        where TExternalOAuthServiceTenantLogin : ExternalOAuthServiceTenantLogin<TTenant, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin>
        where TTrustConfig : BaseTenantContextSecurityTrustConfig<TTrustConfig>, new()
    {
        partTypeLoadBehaviorOptions ??= new AssemblyPartTypeLoadBehaviorOptions
        {
            DefaultBehavior = TypeRegisterBehavior.Use
        };
        services.AddBlazorRoutingAssembly(typeof(DependencyInjectionExtensions).Assembly, partTypeLoadBehaviorOptions);
        services.AddTSVCoreServices(partTypeLoadBehaviorOptions);

        if (partTypeLoadBehaviorOptions.ShouldLoadType(
                typeof(TenantAdminHandler<,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,>)))
        {
            services
                .AddScoped<ITenantAdminHandler, TenantAdminHandler<TContext, TTenant, TUserId, TUser, TRole, TPermission
                    , TUserRole, TRolePermission,
                    TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
                    TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization
                    ,
                    TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
                    TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
                    TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
                    TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
                    TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
                    TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(
                typeof(RoleAdminHandler<,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,>)))
        {
            services
                .AddScoped<IRoleAdminHandler, RoleAdminHandler<TContext, TTenant, TUserId, TUser, TRole, TPermission,
                    TUserRole, TRolePermission,
                    TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
                    TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization
                    ,
                    TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
                    TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
                    TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
                    TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
                    TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
                    TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(
                typeof(PermissionAdminHandler<,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,>)))
        {
            services
                .AddScoped<IPermissionAdminHandler, PermissionAdminHandler<TContext, TTenant, TUserId, TUser, TRole,
                    TPermission, TUserRole, TRolePermission,
                    TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
                    TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization
                    ,
                    TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
                    TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
                    TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
                    TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
                    TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
                    TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(
                typeof(PermissionSetAdminHandler<,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,>)))
        {
            services
                .AddScoped<IPermissionSetAdminHandler, PermissionSetAdminHandler<TContext, TTenant, TUserId, TUser, TRole,
                    TPermission, TUserRole, TRolePermission,
                    TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
                    TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization
                    ,
                    TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
                    TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
                    TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
                    TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
                    TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
                    TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(
                typeof(AppTemplateAdminHandler<,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,>)))
        {
            services
                .AddScoped<IAppTemplateAdminHandler, AppTemplateAdminHandler<TContext, TTenant, TUserId, TUser, TRole,
                    TPermission, TUserRole, TRolePermission,
                    TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
                    TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization
                    ,
                    TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
                    TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
                    TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
                    TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
                    TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
                    TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(
                typeof(ClientAppAdminHandler<,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,>)))
        {
            services
                .AddScoped<IClientAppAdminHandler, ClientAppAdminHandler<TContext, TTenant, TUserId, TUser, TRole,
                    TPermission, TUserRole, TRolePermission,
                    TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
                    TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization
                    ,
                    TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
                    TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
                    TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
                    TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
                    TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
                    TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();
            RegisterClientAppSettings(services);
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(
                typeof(NavigationAdminHandler<,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,>)))
        {
            services
                .AddScoped<INavigationAdminHandler, NavigationAdminHandler<TContext, TTenant, TUserId, TUser, TRole,
                    TPermission, TUserRole, TRolePermission,
                    TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
                    TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization
                    ,
                    TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
                    TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
                    TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
                    TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
                    TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
                    TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(
                typeof(DashboardWidgetAdminHandler<,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,>)))
        {
            services
                .AddScoped<IDashboardWidgetAdminHandler, DashboardWidgetAdminHandler<TContext, TTenant, TUserId, TUser, TRole,
                    TPermission, TUserRole, TRolePermission,
                    TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
                    TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization
                    ,
                    TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
                    TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
                    TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
                    TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
                    TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
                    TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(
                typeof(AssetTemplateAdminHandler<,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,>)))
        {
            services
                .AddScoped<IAssetTemplateAdminHandler, AssetTemplateAdminHandler<TContext, TTenant, TUserId, TUser, TRole,
                    TPermission, TUserRole, TRolePermission,
                    TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
                    TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization
                    ,
                    TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
                    TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
                    TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
                    TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
                    TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
                    TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(
                typeof(DiagnosticsQueryAdminHandler<,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,>)))
        {
            services
                .AddScoped<IDiagnosticsQueryAdminHandler, DiagnosticsQueryAdminHandler<TContext, TTenant, TUserId, TUser, TRole,
                    TPermission, TUserRole, TRolePermission,
                    TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
                    TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization
                    ,
                    TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
                    TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
                    TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
                    TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
                    TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
                    TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(
                typeof(ExternalServiceAdminHandler<,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,>)))
        {
            services
                .AddScoped<IExternalServiceAdminHandler, ExternalServiceAdminHandler<TContext, TTenant, TUserId, TUser, TRole,
                    TPermission, TUserRole, TRolePermission,
                    TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
                    TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization
                    ,
                    TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
                    TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
                    TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
                    TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
                    TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
                    TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();
            RegisterExternalServiceSettings(services);
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(
                typeof(FeatureActivationAdminHandler<,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,>)))
        {
            services
                .AddScoped<IFeatureActivationAdminHandler, FeatureActivationAdminHandler<TContext, TTenant, TUserId, TUser, TRole,
                    TPermission, TUserRole, TRolePermission,
                    TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
                    TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization
                    ,
                    TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
                    TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
                    TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
                    TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
                    TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
                    TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(
                typeof(GlobalRoleAdminHandler<,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,>)))
        {
            services
                .AddScoped<IGlobalRoleAdminHandler, GlobalRoleAdminHandler<TContext, TTenant, TUserId, TUser, TRole,
                    TPermission, TUserRole, TRolePermission,
                    TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
                    TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization
                    ,
                    TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
                    TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
                    TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
                    TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
                    TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
                    TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(
                typeof(SequenceAdminHandler<,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,>)))
        {
            services
                .AddScoped<ISequenceAdminHandler, SequenceAdminHandler<TContext, TTenant, TUserId, TUser, TRole,
                    TPermission, TUserRole, TRolePermission,
                    TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
                    TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization
                    ,
                    TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
                    TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
                    TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
                    TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
                    TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
                    TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(
                typeof(PlugInAdminHandler<,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,>)))
        {
            services
                .AddScoped<IPlugInAdminHandler, PlugInAdminHandler<TContext, TTenant, TUserId, TUser, TRole,
                    TPermission, TUserRole, TRolePermission,
                    TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu,
                    TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization
                    ,
                    TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant,
                    TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter,
                    TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp,
                    TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter,
                    TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService,
                    TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();
        }

        return services;
    }

    /// <summary>
    /// Registers handlers that don't depend on the full ISecurityContext generic-arg chain
    /// (AuthenticationType, GlobalSettings) plus a DI alias from TContext to ICoreSystemContext
    /// so those handlers can take ICoreSystemContext via constructor injection.
    /// Idempotent for the alias registration.
    /// </summary>
    public static IServiceCollection AddTSVCoreServices(this IServiceCollection services, AssemblyPartTypeLoadBehaviorOptions? partTypeLoadBehaviorOptions)
    {
        if (partTypeLoadBehaviorOptions.ShouldLoadType(typeof(AuthenticationTypeAdminHandler)))
        {
            services.AddScoped<IAuthenticationTypeAdminHandler, AuthenticationTypeAdminHandler>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(typeof(GlobalSettingsAdminHandler)))
        {
            services.AddScoped<IGlobalSettingsAdminHandler, GlobalSettingsAdminHandler>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(typeof(TenantTypeAdminHandler)))
        {
            services.AddScoped<ITenantTypeAdminHandler, TenantTypeAdminHandler>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(typeof(FeatureAdminHandler)))
        {
            services.AddScoped<IFeatureAdminHandler, FeatureAdminHandler>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(typeof(AssetConsumerAdminHandler)))
        {
            services.AddScoped<IAssetConsumerAdminHandler, AssetConsumerAdminHandler>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(typeof(SharedAssetAdminHandler)))
        {
            services.AddScoped<ISharedAssetAdminHandler, SharedAssetAdminHandler>();
            RegisterShareSettings(services);
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(typeof(AssetAccessLogAdminHandler)))
        {
            services.AddScoped<IAssetAccessLogAdminHandler, AssetAccessLogAdminHandler>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(typeof(TenantTemplateAdminHandler)))
        {
            services.AddScoped<ITenantTemplateAdminHandler, TenantTemplateAdminHandler>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(typeof(TrustedComponentAdminHandler)))
        {
            services.AddScoped<ITrustedComponentAdminHandler, TrustedComponentAdminHandler>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(typeof(HealthScriptAdminHandler)))
        {
            services.AddScoped<IHealthScriptAdminHandler, HealthScriptAdminHandler>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(typeof(SystemLogAdminHandler)))
        {
            services.AddScoped<ISystemLogAdminHandler, SystemLogAdminHandler>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(typeof(DbResourceAdminHandler)))
        {
            services.AddScoped<IDbResourceAdminHandler, DbResourceAdminHandler>();
        }

        if (partTypeLoadBehaviorOptions.ShouldLoadType(typeof(ModuleVideoAdminHandler)))
        {
            services.AddScoped<IModuleVideoAdminHandler, ModuleVideoAdminHandler>();
        }

        return services;
    }

    /// <summary>
    /// Reiter "Freigaben" der Mandanten-Einstellungen (Leitfaden §133). Ohne Rechte wie die Seite: jeder sieht dort
    /// die Freigaben, die er verwalten darf.
    /// </summary>
    internal static void RegisterShareSettings(IServiceCollection services)
        => services.RegisterSettingsModule<SharedAssetsSettings>(m =>
        {
            m.Key = "sharing.shares";
            m.TitleResource = typeof(ShareMessages);
            m.TitleKey = "Shares_PageTitle";
            m.Icon = global::MudBlazor.Icons.Material.Filled.Share;
            m.Order = 600;
        });

    /// <summary>
    /// Reiter "Client-Anwendungen" und "Geraete-Kopplung" (Leitfaden §133). Rechte und Features wie die SecureView
    /// der Seiten; die Kopplung haengt an den Client-Anwendungen, darum kommen beide zusammen.
    /// </summary>
    internal static void RegisterClientAppSettings(IServiceCollection services)
    {
        services.RegisterSettingsModule<ClientAppsSettings>(m =>
        {
            m.Key = "connectivity.clientapps";
            m.TitleResource = typeof(ClientAppMessages);
            m.TitleKey = "App_Title";
            m.Icon = global::MudBlazor.Icons.Material.Filled.Apps;
            m.Order = 700;
            m.RequiredPermissions = "Apps.View,Apps.Write";
            m.RequiredFeatures = ClientAppFeatures;
        });
        services.RegisterSettingsModule<DevicePairingSettings>(m =>
        {
            m.Key = "connectivity.devicepairing";
            m.TitleResource = typeof(ClientAppMessages);
            m.TitleKey = "Pair_Title";
            m.Icon = global::MudBlazor.Icons.Material.Filled.PhonelinkSetup;
            m.Order = 710;
            m.RequiredPermissions = "Apps.Pairing.Confirm";
            m.RequiredFeatures = ClientAppFeatures;
        });
    }

    private const string ClientAppFeatures = "ITVCustomerViews,ITVAdminViews";

    /// <summary>
    /// Reiter "Externe Dienste": nur die eigenen Zugangsdaten des Mandanten (Leitfaden §133). Die Pflege der
    /// Definitionen bleibt auf <c>/Connectivity/Services</c> (Portal-Administration).
    /// </summary>
    internal static void RegisterExternalServiceSettings(IServiceCollection services)
        => services.RegisterSettingsModule<ExternalServiceCredentialsSettings>(m =>
        {
            m.Key = "connectivity.credentials";
            m.TitleResource = typeof(TenantSettingsMessages);
            m.TitleKey = "Section_ExternalServiceCredentials";
            m.Icon = global::MudBlazor.Icons.Material.Filled.VpnLock;
            m.Order = 720;
            m.RequiredPermissions = $"{ExternalServicePermissions.ManageCredentials},{ExternalServicePermissions.Write}";
            m.RequiredFeatures = ClientAppFeatures;
        });

    /// <summary>
    /// Registers the strategy-specific Blazor component that renders the "Users" tab inside the
    /// <c>TenantDetailDialog</c>. Each UserView library (flat ASP.NET Identity, tree ASP.NET Identity, or
    /// TenantSecurityContext) calls this from its own setup so the dialog can render the matching grid via
    /// <c>DynamicComponent</c>. If nothing is registered, the tab is omitted.
    /// </summary>
    /// <typeparam name="TComponent">a Blazor component that accepts an <c>int TenantId</c> parameter and
    /// renders the tenant-user list for the given strategy</typeparam>
    /// <param name="services">the service collection to register into</param>
    /// <returns>the service collection for chaining</returns>
    public static IServiceCollection AddTenantUsersGrid<TComponent>(this IServiceCollection services)
        where TComponent : IComponent
    {
        services.AddSingleton(new TenantUsersGridDescriptor(typeof(TComponent)));
        return services;
    }

    /// <summary>
    /// Registriert einen zusätzlichen Reiter in der Detailzeile der ClientApps — für Pakete, die AdminViews
    /// nicht kennt. Die Komponente bekommt <c>int ClientAppId</c> und prüft ihre Rechte selbst.
    /// </summary>
    /// <typeparam name="TComponent">die Komponente des Reiters</typeparam>
    /// <param name="services">the service collection to register into</param>
    /// <param name="title">die Beschriftung, bzw. ihr Schlüssel in <paramref name="titleResource"/></param>
    /// <param name="titleResource">die Ressource für die Beschriftung; leer = wörtlich</param>
    /// <returns>the service collection for chaining</returns>
    public static IServiceCollection AddClientAppDetailTab<TComponent>(this IServiceCollection services, string title,
        Type? titleResource = null)
        where TComponent : IComponent
    {
        services.AddSingleton(new ClientAppDetailTabDescriptor(title, typeof(TComponent), titleResource));
        return services;
    }
}
