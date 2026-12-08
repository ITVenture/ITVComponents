using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using ITVComponents.Json;
using ITVComponents.Scripting.CScript.ScriptValues;
using ITVComponents.Security;
using Microsoft.AspNetCore.WebUtilities;

namespace ITVComponents.WebCoreToolkit.Tokens
{
    public static class TokenHelper
    {
        public static string CompressToken<T>(this T token, bool forUrl = true, bool encrypt=true, string password = null, bool useHighCompression = false, bool preserveObjectReferences = false)
        {
            using var mst = new MemoryStream();
            using (var dst = new DeflateStream(mst, !useHighCompression?CompressionLevel.Optimal:CompressionLevel.SmallestSize))
            {
                JsonHelper.WriteObject(token, SerializationTypingMode.StaticTyping, dst, preserveReferences: preserveObjectReferences);
            }

            byte[] ret = mst.ToArray();
            if (encrypt)
            {
                if (!string.IsNullOrEmpty(password))
                {
                    ret = ret.Encrypt(password);
                }
                else
                {
                    ret = ret.Encrypt();
                }
            }

            if (forUrl)
            {
                return $"{(encrypt?"c.":"")}{WebEncoders.Base64UrlEncode(ret)}";
            }

            return $"{(encrypt?"c.":"")}{Convert.ToBase64String(ret)}";
        }

        /// <summary>
        /// Whether <paramref name="token"/> was written ENCRYPTED by <see cref="CompressToken{T}"/> (prefix <c>c.</c>).
        /// </summary>
        /// <remarks>
        /// <see cref="DecompressToken{T}"/> reads clear-text tokens too. Where a token carries a decision - which
        /// handler, which reason, which file - only an encrypted one comes from the server; a clear-text one anybody
        /// can write. Endpoints that act on such tokens check this first.
        /// </remarks>
        public static bool IsEncryptedToken(string token)
            => token != null && token.StartsWith("c.", StringComparison.Ordinal);

        /// <summary>
        /// Reads a token written by <see cref="CompressToken{T}"/>.
        /// </summary>
        /// <param name="compressedToken">the token</param>
        /// <param name="password">the password it was encrypted with; null for the default of <see cref="PasswordSecurity"/></param>
        /// <param name="preserveObjectReferences">whether the token was written with object references</param>
        /// <param name="allowLegacy">
        /// whether an encrypted token in the legacy AES format is still read. Off by default: tokens normally come from a
        /// request and are created on the fly, and the legacy format has no authentication (padding oracle). Turn it on
        /// only for tokens that were stored before the format change and cannot be created anew.
        /// </param>
        public static T DecompressToken<T>(this string compressedToken, string password = null, bool preserveObjectReferences = false, bool allowLegacy = false)
        {
            var encrypted = compressedToken.StartsWith("c.");
            var str = encrypted ? compressedToken.Substring(2) : compressedToken;
            byte[] rawDoc = str.IndexOfAny(new[] { '+', '/' }) == -1
                ? WebEncoders.Base64UrlDecode(str)
                : Convert.FromBase64String(str);
            if (encrypted)
            {
                if (!string.IsNullOrEmpty(password))
                {
                    rawDoc = rawDoc.Decrypt(password, allowLegacy);
                }
                else
                {
                    rawDoc = rawDoc.Decrypt(allowLegacy);
                }
            }

            using (MemoryStream mst = new MemoryStream(rawDoc))
            {
                using (DeflateStream dfs = new DeflateStream(mst, CompressionMode.Decompress))
                {
                    return JsonHelper.ReadObject<T>(dfs, SerializationTypingMode.StaticTyping, preserveObjectReferences);
                }
            }
        }
    }
}
