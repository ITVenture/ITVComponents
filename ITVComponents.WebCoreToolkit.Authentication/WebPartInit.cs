using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ITVComponents.Helpers;
using ITVComponents.Settings.Native;
using ITVComponents.SettingsExtensions;
using ITVComponents.WebCoreToolkit.Authentication.ApiKey.Extensions;
using ITVComponents.WebCoreToolkit.Authentication.OpenId.Extensions;
using ITVComponents.WebCoreToolkit.Authentication.OpenId.JWT;
using ITVComponents.WebCoreToolkit.Authentication.OpenId.JWT.Impl;
using ITVComponents.WebCoreToolkit.Authentication.OpenId.Options;
using ITVComponents.WebCoreToolkit.AspExtensions;
using ITVComponents.WebCoreToolkit.AspExtensions.Impl;
using ITVComponents.WebCoreToolkit.AspExtensions.SharedData;
using ITVComponents.WebCoreToolkit.Options;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Facebook;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.MicrosoftAccount;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenIdConnectOptions = ITVComponents.WebCoreToolkit.Authentication.OpenId.Options.OpenIdConnectOptions;
using ApiKeyWebPartOptions = ITVComponents.WebCoreToolkit.Authentication.ApiKey.Options.WebPartOptions;

namespace ITVComponents.WebCoreToolkit.Authentication
{
    [WebPart]
    public static class WebPartInit
    {
        [LoadWebPartConfig]
        public static object LoadOptions(IConfiguration config, string optionType, string path)
        {
            switch (optionType)
            {
                case "OpenId":
                {
                    var tmp = config.GetSection<OpenIdConnectOptions>(path);
                    config.RefResolve(tmp);
                    return tmp;
                }
                case "Microsoft":
                {
                    var tmp = config.GetSection<MicrosoftConnectOptions>(path);
                    config.RefResolve(tmp);
                    return tmp;
                }
                case "Google":
                {
                    var tmp = config.GetSection<GoogleConnectOptions>(path);
                    config.RefResolve(tmp);
                    return tmp;
                }
                case "Facebook":
                {
                    var tmp = config.GetSection<FacebookConnectOptions>(path);
                    config.RefResolve(tmp);
                    return tmp;
                }
                case "Bearer":
                {
                    var tmp = config.GetSection<BearerConnectOptions>(path);
                    config.RefResolve(tmp);
                    return tmp;
                }
                case "LogoConfig":
                {
                    var tmp = config.GetSection<OpenIdLogoConfig>(path);
                    config.RefResolve(tmp);
                    return tmp;
                }
                case "ApiKey":
                {
                    var tmp = config.GetSection<ApiKeyWebPartOptions>(path);
                    config.RefResolve(tmp);
                    return tmp;
                }
            }

            return null;
        }

        [ServiceRegistrationMethod]
        public static void RegisterServices(IServiceCollection services,
            [WebPartConfig("OpenId")] OpenIdConnectOptions openIdConfig,
            [WebPartConfig("Microsoft")] MicrosoftConnectOptions microsoftConfig,
            [WebPartConfig("Google")] GoogleConnectOptions googleConfig,
            [WebPartConfig("Facebook")] FacebookConnectOptions facebookConfig,
            [WebPartConfig("Bearer")] BearerConnectOptions bearerConfig,
            [WebPartConfig("LogoConfig")] OpenIdLogoConfig logoConfig,
            [WebPartConfig("ApiKey")] ApiKeyWebPartOptions apiKeyConfig,
            [SharedObjectHeap]ISharedObjHeap sharedObjects)
        {
            //--openid connect
            bool configureOpenId = openIdConfig != null;
            string openIdScheme = string.IsNullOrEmpty(openIdConfig?.AuthSchemeExtension)
                ? OpenIdConnectDefaults.AuthenticationScheme
                : $"{OpenIdConnectDefaults.AuthenticationScheme}.{openIdConfig.AuthSchemeExtension}";
            //--microsoft connect
            bool configureMicrosoft = microsoftConfig != null;
            string microsoftScheme = string.IsNullOrEmpty(microsoftConfig?.AuthSchemeExtension)
                ? MicrosoftAccountDefaults.AuthenticationScheme
                : $"{MicrosoftAccountDefaults.AuthenticationScheme}.{microsoftConfig.AuthSchemeExtension}";
            //--google connect
            bool configureGoogle = googleConfig!= null;
            string googleScheme = string.IsNullOrEmpty(googleConfig?.AuthSchemeExtension)
                ? GoogleDefaults.AuthenticationScheme
                : $"{GoogleDefaults.AuthenticationScheme}.{googleConfig.AuthSchemeExtension}";
            //--facebook connect
            bool configureFacebook = facebookConfig!= null;
            string facebookScheme = string.IsNullOrEmpty(facebookConfig?.AuthSchemeExtension)
                ? FacebookDefaults.AuthenticationScheme
                : $"{FacebookDefaults.AuthenticationScheme}.{facebookConfig.AuthSchemeExtension}";
            //-- bearer connect
            bool configureBearer = bearerConfig != null;
            string bearerScheme = string.IsNullOrEmpty(bearerConfig?.AuthSchemeExtension)
                ? JwtBearerDefaults.AuthenticationScheme
                : $"{JwtBearerDefaults.AuthenticationScheme}.{bearerConfig.AuthSchemeExtension}";
            if (bearerConfig is { UseTokenGenerator: true })
            {
                var l = sharedObjects.Property<List<string>>("SignInSchemes", true);
                l.Value.AddIfMissing(bearerScheme, true);
                services.Configure<JwtGeneratorOptions>(o =>
                {
                    o.Issuer = bearerConfig.TokenValidationParameters.ValidIssuer;
                    o.Audience = bearerConfig.TokenValidationParameters.ValidAudience;
                    o.IssuerKey = bearerConfig.TokenValidationParameters.IssuerSigningKey;
                    o.TokenDuration = bearerConfig.TokenDuration;
                    o.IncludedClaims.AddRange(bearerConfig.Claims);
                    o.ValidateAudience = bearerConfig.TokenValidationParameters.ValidateAudience;
                    o.ValidateIssuer = bearerConfig.TokenValidationParameters.ValidateIssuer;
                    o.ValidateIssuerSigningKey = bearerConfig.TokenValidationParameters.ValidateIssuerSigningKey;
                    o.ValidIssuer = bearerConfig.TokenValidationParameters.ValidIssuer;
                    o.ValidAudience = bearerConfig.TokenValidationParameters.ValidAudience;
                    o.ApplicationKeyClaim = bearerConfig.ApplicationIdClaim;
                });
                services.AddScoped<IJwtService, JwtTokenService>();
                services.Configure<UserMappingOptions>(o =>
                {
                    o.MapApplicationId = bearerConfig.MapApplicationId;
                });
            }

            if (configureOpenId | configureMicrosoft | configureGoogle | configureFacebook | configureBearer)
            {
                services.Configure<AuthenticationHandlerOptions>(o =>
                {
                    if (logoConfig != null && !string.IsNullOrEmpty(logoConfig.OpenIdLogoPathPattern))
                    {
                        o.LogoPattern = logoConfig.OpenIdLogoPathPattern;
                    }

                    if (configureOpenId)
                    {
                        o.AuthenticationHandlers.Add(new AuthenticationHandlerDefinition
                        {
                            AuthenticationSchemeName = openIdScheme,
                            DisplayInHandlerSelection = openIdConfig.Selectable??false,
                            DisplayName = openIdConfig.Name,
                            LogoFile = openIdConfig.LogoFile
                        });
                    }

                    if (configureMicrosoft)
                    {
                        o.AuthenticationHandlers.Add(new AuthenticationHandlerDefinition
                        {
                            AuthenticationSchemeName = microsoftScheme,
                            DisplayInHandlerSelection = microsoftConfig.Selectable ?? false,
                            DisplayName = microsoftConfig.Name,
                            LogoFile = microsoftConfig.LogoFile
                        });
                    }

                    if (configureGoogle)
                    {
                        o.AuthenticationHandlers.Add(new AuthenticationHandlerDefinition
                        {
                            AuthenticationSchemeName = googleScheme,
                            DisplayInHandlerSelection = googleConfig.Selectable ?? false,
                            DisplayName = googleConfig.Name,
                            LogoFile = googleConfig.LogoFile
                        });
                    }

                    if (configureFacebook)
                    {
                        o.AuthenticationHandlers.Add(new AuthenticationHandlerDefinition
                        {
                            AuthenticationSchemeName = facebookScheme,
                            DisplayInHandlerSelection = facebookConfig.Selectable ?? false,
                            DisplayName = facebookConfig.DisplayName,
                            LogoFile = facebookConfig.LogoFile
                        });
                    }

                    if (configureBearer)
                    {
                        o.AuthenticationHandlers.Add(new AuthenticationHandlerDefinition
                        {
                            AuthenticationSchemeName = bearerScheme,
                            DisplayInHandlerSelection = bearerConfig.Selectable ?? false,
                            DisplayName = bearerConfig.Name,
                            LogoFile = bearerConfig.LogoFile
                        });
                    }
                });
            }

            //-- api-key
            if (apiKeyConfig != null)
            {
                var l = sharedObjects.Property<List<string>>("SignInSchemes", true);
                l.Value.AddIfMissing(apiKeyConfig.AuthenticationType, true);

                // Welcher Resolver gilt, entscheidet die KONFIGURATION - nicht die Reihenfolge der
                // Registrierungen. Vorher wurde hier unbedingt der Klartext-Resolver gesetzt, und ein
                // Host, der den gehashten wollte, musste nach dieser Stelle registrieren, damit sein
                // AddTransient gewinnt. Das war eine Falle, die niemand sieht.
                if (apiKeyConfig.UseClientAppResolver)
                {
                    services.UseClientAppApiKeyResolver();
                }
                else
                {
                    services.UseDefaultApiKeyResolver();
                }
            }
        }

        [EndpointRegistrationMethod]
        public static void RegisterEndpoints(WebApplication app,
            [WebPartConfig("Bearer")] BearerConnectOptions bearerConfig)
        {
            if (bearerConfig != null && bearerConfig.ExposeTokenEndpoints)
            {
                app.UseTokenEndpoints();

            }
        }

        [AuthenticationRegistrationMethod]
        public static void RegisterAuthenticator(AuthenticationBuilder auth,
            [WebPartConfig("OpenId")] OpenIdConnectOptions openIdConfig,
            [WebPartConfig("Microsoft")] MicrosoftConnectOptions microsoftConfig,
            [WebPartConfig("Google")] GoogleConnectOptions googleConfig,
            [WebPartConfig("Facebook")] FacebookConnectOptions facebookConfig,
            [WebPartConfig("Bearer")] BearerConnectOptions bearerConfig,
            [WebPartConfig("ApiKey")] ApiKeyWebPartOptions apiKeyConfig)
        {
            if (openIdConfig != null)
            {
                auth.OpenIdQuick(openIdConfig);
            }

            if (microsoftConfig != null)
            {
                auth.MicrosoftQuick(microsoftConfig);
            }

            if (googleConfig != null)
            {
                auth.GoogleQuick(googleConfig);
            }

            if (facebookConfig != null)
            {
                auth.FacebookQuick(facebookConfig);
            }

            if (bearerConfig != null)
            {
                auth.BearerQuick(bearerConfig);
            }

            if (apiKeyConfig != null)
            {
                auth.AddApiKeySupport(o => o.AuthenticationType = apiKeyConfig.AuthenticationType);
            }
        }
    }
}
