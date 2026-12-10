using System.Collections.Generic;
using ITVComponents.WebCoreToolkit.Authentication.OpenId.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Tests
{
    /// <summary>
    /// The options of the authentication WebPart understand settings references (<c>:--&gt;</c>), including the nested
    /// parts of the bearer options. Without that, a referenced signing key would be used literally as the key.
    /// </summary>
    [TestClass]
    public class AuthenticationWebPartRefResolveTests
    {
        [TestMethod]
        public void Bearer_Resolves_Its_Own_And_Its_Nested_Values()
        {
            var options = (BearerConnectOptions)Load("Bearer", new Dictionary<string, string>
            {
                ["Secrets:Authority"] = "https://login.example.org",
                ["Secrets:SigningKey"] = "the-real-key",
                ["Secrets:ClaimValue"] = "the-real-value",
                ["Auth:Authority"] = ":-->Secrets:Authority",
                ["Auth:TokenValidationParameters:IssuerSigningKey"] = ":-->Secrets:SigningKey",
                ["Auth:TokenValidationParameters:ValidIssuer"] = "plain-issuer",
                ["Auth:Claims:0:Type"] = "plain-type",
                ["Auth:Claims:0:Value"] = ":-->Secrets:ClaimValue"
            });

            Assert.AreEqual("https://login.example.org", options.Authority);
            Assert.AreEqual("the-real-key", options.TokenValidationParameters.IssuerSigningKey);
            Assert.AreEqual("plain-issuer", options.TokenValidationParameters.ValidIssuer);
            Assert.AreEqual("plain-type", options.Claims[0].Type);
            Assert.AreEqual("the-real-value", options.Claims[0].Value);
        }

        [TestMethod]
        public void OpenId_Resolves_The_Inherited_Client_Secret()
        {
            var options = (OpenIdConnectOptions)Load("OpenId", new Dictionary<string, string>
            {
                ["Secrets:Client"] = "the-real-secret",
                ["Auth:ClientSecret"] = ":-->Secrets:Client"
            });

            Assert.AreEqual("the-real-secret", options.ClientSecret);
        }

        [TestMethod]
        [DataRow("OpenId")]
        [DataRow("Microsoft")]
        [DataRow("Google")]
        [DataRow("Facebook")]
        [DataRow("Bearer")]
        [DataRow("LogoConfig")]
        [DataRow("ApiKey")]
        public void A_Missing_Section_Still_Yields_Empty_Options(string optionType)
        {
            Assert.IsNotNull(Load(optionType, new Dictionary<string, string>()));
        }

        private static object Load(string optionType, Dictionary<string, string> settings)
            => global::ITVComponents.WebCoreToolkit.Authentication.WebPartInit.LoadOptions(
                new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), optionType, "Auth");
    }
}
