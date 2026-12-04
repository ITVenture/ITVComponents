using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Security.Principal;
using ITVComponents.WebCoreToolkit.Helpers;
using ITVComponents.WebCoreToolkit.Models;
using ITVComponents.WebCoreToolkit.Models.ExternalServiceConnect;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.Extensions.DependencyInjection;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test.ExternalServices
{
    // Eigene Datei, weil hier die Toolkit-Modelle (Permission, User, Role ...) gemeint sind und im Kontext daneben
    // die gleichnamigen Entitaeten des Sicherheitskontexts. Bewusst eigene Kopien: die Doubles der BillingViews-Tests
    // sind internal und gehoeren einem anderen Testprojekt.

    /// <summary>
    /// Ein Dienstanbieter mit einem angemeldeten Benutzer, der genau die angegebenen Rechte hat.
    /// </summary>
    internal static class PermissionEnvironment
    {
        public const string AuthType = "TestAuth";

        public static IServiceProvider WithPermissions(params string[] permissions)
        {
            var repository = new FakeSecurityRepository
            {
                PermissionsForLabels = permissions.Select(p => new Permission { PermissionName = p }).ToArray()
            };

            var identity = new ClaimsIdentity(new[] { new Claim(System.Security.Claims.ClaimTypes.Name, "tester") }, AuthType);
            var collection = new ServiceCollection();
            collection.AddLogging();
            collection.AddSingleton<ISecurityRepository>(repository);
            collection.AddSingleton<IUserNameMapper>(new FakeUserNameMapper());
            collection.AddSingleton<IContextUserProvider>(new FakeContextUserProvider { User = new ClaimsPrincipal(identity) });
            return collection.BuildServiceProvider();
        }
    }

    internal sealed class FakeContextUserProvider : IContextUserProvider
    {
        public ClaimsPrincipal User { get; set; } = new();
        public IServiceProvider? Services { get; set; }
        public IDictionary<string, object> RouteData { get; } = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        public string? RequestPath { get; set; }
    }

    internal sealed class FakeUserNameMapper : IUserNameMapper
    {
        public string[] GetUserLabels(IIdentity user) => new[] { "tester" };
        public string? UniqueName { get; set; }
        public void Dispose() { }

        /// <summary>Wird hier nie ausgeloest - leere Zugriffsmethoden, damit kein ungenutztes Feld entsteht.</summary>
        public event EventHandler? Disposed { add { } remove { } }
    }

    /// <summary>
    /// Beantwortet nur Anmeldung und Rechte. Alles andere wirft - der Handler darf darueber nichts anderes erfragen,
    /// und die Verschluesselung kommt in diesen Tests nicht vor (kein Geheimnis mit <c>encrypt:</c>).
    /// </summary>
    internal sealed class FakeSecurityRepository : ISecurityRepository
    {
        public Permission[]? PermissionsForLabels { get; set; }

        /// <summary>Antwort auf GetBufferedToken je Dienstname; ohne Vorgabe wirft der Aufruf wie bisher.</summary>
        public Func<string, TranslatedTokenResponse?>? BufferedTokens { get; set; }

        public bool IsAuthenticated(string[] userLabels, string userAuthenticationType) => true;

        public bool IsAuthenticated(string[] userLabels, string forScope, string userAuthenticationType) => true;

        public IEnumerable<Permission> GetPermissions(string[] userLabels, string userAuthenticationType)
            => PermissionsForLabels ?? throw new NotImplementedException();

        public IEnumerable<Permission> GetPermissions(string[] userLabels, string forScope, string userAuthenticationType)
            => PermissionsForLabels ?? throw new NotImplementedException();

        // ----- unbenutzt ------------------------------------------------------
        public string? UniqueName { get; set; }
        public void Dispose() { }

        /// <summary>Wird hier nie ausgeloest - leere Zugriffsmethoden, damit kein ungenutztes Feld entsteht.</summary>
        public event EventHandler? Disposed { add { } remove { } }
        public ICollection<User> Users => throw new NotImplementedException();
        public ICollection<Role> Roles => throw new NotImplementedException();
        public ICollection<Permission> Permissions => throw new NotImplementedException();
        public IEnumerable<ScopeInfo> GetEligibleScopes(string[] userLabels, string userAuthenticationType) => throw new NotImplementedException();
        public Permission[] GetKnownPermissions(string permissionScope) => throw new NotImplementedException();
        public IEnumerable<Feature> GetFeatures(string permissionScopeName) => throw new NotImplementedException();
        public IEnumerable<Role> GetRoles(User user) => throw new NotImplementedException();
        public IEnumerable<Role> GetRolesWithPermissions(IEnumerable<string> requiredPermissions, string permissionScope) => throw new NotImplementedException();
        public IEnumerable<CustomUserProperty> GetCustomProperties(User user, CustomUserPropertyType propertyType) => throw new NotImplementedException();
        public string GetCustomProperty(User user, string propertyName, CustomUserPropertyType propertyType) => throw new NotImplementedException();
        public T GetCustomProperty<T>(User user, string propertyName, CustomUserPropertyType propertyType) => throw new NotImplementedException();
        public bool SetCustomProperty(User user, string propertyName, CustomUserPropertyType propertyType, string value) => throw new NotImplementedException();
        public bool SetCustomProperty<T>(User user, string propertyName, CustomUserPropertyType propertyType, T value) => throw new NotImplementedException();
        public IEnumerable<CustomUserProperty> GetCustomProperties(string[] userLabels, string userAuthenticationType, CustomUserPropertyType propertyType) => throw new NotImplementedException();
        public IEnumerable<T> GetUserIds<T>(string[] userLabels, string userAuthenticationType) => throw new NotImplementedException();
        public T GetUserId<T>(string[] userLabels, string userAuthenticationType) => throw new NotImplementedException();
        public IEnumerable<ClaimData> GetCustomProperties(ClaimData[] originalClaims, string userAuthenticationType) => throw new NotImplementedException();
        public IEnumerable<Permission> GetPermissions(User user) => throw new NotImplementedException();
        public IEnumerable<Permission> GetPermissions(Role role) => throw new NotImplementedException();
        public bool PermissionScopeExists(string permissionScopeName) => throw new NotImplementedException();
        public TimeZoneHelper GetTimeZoneHelper(string permissionScopeName) => throw new NotImplementedException();
        public TenantLocale GetTenantLocale(string permissionScopeName) => throw new NotImplementedException();
        // Umkehrbar und am Mandanten erkennbar: die Tests pruefen, dass mit dem Schluessel des Dienstes verschluesselt wird.
        public string Decrypt(string encryptedValue, string permissionScopeName)
            => encryptedValue.StartsWith($"enc[{permissionScopeName}]:", StringComparison.Ordinal)
                ? encryptedValue.Substring($"enc[{permissionScopeName}]:".Length)
                : throw new InvalidOperationException($"'{encryptedValue}' was not encrypted for '{permissionScopeName}'.");
        public byte[] Decrypt(byte[] encryptedValue, string permissionScopeName) => throw new NotImplementedException();
        public byte[] Decrypt(byte[] encryptedValue, string permissionScopeName, byte[] initializationVector, byte[] salt) => throw new NotImplementedException();
        public Stream GetDecryptStream(Stream baseStream, string permissionScopeName, byte[] initializationVector, byte[] salt) => throw new NotImplementedException();
        public Stream GetDecryptStream(Stream baseStream, string permissionScopeName) => throw new NotImplementedException();
        public string Encrypt(string value, string permissionScopeName) => $"enc[{permissionScopeName}]:{value}";
        public byte[] Encrypt(byte[] value, string permissionScopeName) => throw new NotImplementedException();
        public byte[] Encrypt(byte[] value, string permissionScopeName, out byte[] initializationVector, out byte[] salt) => throw new NotImplementedException();
        public Stream GetEncryptStream(Stream baseStream, string permissionScopeName, out byte[] initializationVector, out byte[] salt) => throw new NotImplementedException();
        public Stream GetEncryptStream(Stream baseStream, string permissionScopeName) => throw new NotImplementedException();
        public string EncryptJsonObject(object value, string permissionScopeName) => throw new NotImplementedException();
        public ExternalServiceConnection GetExternalService(string name, bool decryptSecret = false) => throw new NotImplementedException();
        public void PrepareExternalServiceConnect(OAuthState oAuthState) => throw new NotImplementedException();
        public OAuthState GetOAuthRequest(string connectionName, string state) => throw new NotImplementedException();
        public void StoreExternalServiceToken(string connectionName, TranslatedTokenResponse token) => throw new NotImplementedException();
        public TranslatedTokenResponse GetBufferedToken(string connectionName, bool forRevoke, bool throwIfNull, out ExternalServiceConnection connectionInfo, out Action<TranslatedTokenResponse> updateToken)
        {
            if (BufferedTokens == null) throw new NotImplementedException();
            connectionInfo = null!;
            updateToken = _ => { };
            return BufferedTokens(connectionName)!;
        }
    }
}
