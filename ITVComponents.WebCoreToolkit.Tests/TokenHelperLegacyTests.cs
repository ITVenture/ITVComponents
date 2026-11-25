using System.Linq;
using System.Security.Cryptography;
using System.Text;
using ITVComponents.Security;
using ITVComponents.WebCoreToolkit.Tokens;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Tests
{
    /// <summary>
    /// Tokens come from requests and are created on the fly: an encrypted token in the legacy AES format (CBC without
    /// authentication) is rejected unless the caller explicitly allows it for tokens it stored itself.
    /// </summary>
    [TestClass]
    public class TokenHelperLegacyTests
    {
        private const string Password = "So long and thanks for all the fish";

        public class Payload
        {
            public string Name { get; set; }
        }

        [ClassInitialize]
        public static void Init(TestContext context)
        {
            // Only switches PasswordSecurity to AES (once per process); the tokens below use their own password.
            PasswordSecurity.InitializeAes(Password);
        }

        [TestMethod]
        public void A_Current_Token_Is_Read()
        {
            var token = new Payload { Name = "current" }.CompressToken(password: Password);

            Assert.AreEqual("current", token.DecompressToken<Payload>(Password).Name);
        }

        [TestMethod]
        public void A_Legacy_Token_Is_Rejected_By_Default_And_Read_On_Request()
        {
            var token = LegacyToken(new Payload { Name = "legacy" }, Password);

            Assert.ThrowsExactly<CryptographicException>(() => token.DecompressToken<Payload>(Password));
            Assert.AreEqual("legacy", token.DecompressToken<Payload>(Password, allowLegacy: true).Name);
        }

        /// <summary>A token as CompressToken wrote it before format version 2: deflated JSON, AES-CBC, PBKDF2-SHA1.</summary>
        private static string LegacyToken(Payload payload, string password)
        {
            var plain = WebEncoders.Base64UrlDecode(payload.CompressToken(encrypt: false));
            var entropy = Encoding.UTF32.GetBytes(password);
            var salt = RandomNumberGenerator.GetBytes(32);
            using var aes = Aes.Create();
            var iv = aes.IV;
            var key = Rfc2898DeriveBytes.Pbkdf2(entropy, salt, 10000, HashAlgorithmName.SHA1, 32);
            using var encryptor = aes.CreateEncryptor(key, iv);
            var cipher = encryptor.TransformFinalBlock(plain, 0, plain.Length);
            var blob = new[] { (byte)salt.Length, (byte)iv.Length }.Concat(salt).Concat(iv).Concat(cipher).ToArray();
            Assert.IsTrue(AesEncryptor.IsLegacyFormat(blob));
            return $"c.{WebEncoders.Base64UrlEncode(blob)}";
        }
    }
}
