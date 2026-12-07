using System;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace CityBlocks.CloudCode
{
    public sealed class VerifiedAppleTransaction
    {
        public string TransactionId { get; set; } = "";
        public string ProductId { get; set; } = "";
        public string AccountToken { get; set; } = "";
        public string StoreEnvironment { get; set; } = "";
    }

    public static class AppleSignedTransaction
    {
        private const string BundleId = "com.Unity-Technologies.com.unity.template.CityBlocks";
        private const string LeafOid = "1.2.840.113635.100.6.11.1";
        private const string IntermediateOid = "1.2.840.113635.100.6.2.1";

        public static VerifiedAppleTransaction Verify(string signedTransaction, string transactionId, string productId,
            string accountToken, bool development, DateTimeOffset now)
        {
            if (string.IsNullOrWhiteSpace(signedTransaction) || signedTransaction.Length > 65536 ||
                !Guid.TryParse(accountToken, out var expectedToken))
                throw new InvalidOperationException("Signed transaction/account token required.");
            string[] parts = signedTransaction.Split('.');
            if (parts.Length != 3) throw new InvalidOperationException("Invalid signed transaction format.");
            using var header = JsonDocument.Parse(Decode(parts[0]));
            using var payload = JsonDocument.Parse(Decode(parts[1]));
            var h = header.RootElement;
            var p = payload.RootElement;
            if (Text(h, "alg") != "ES256" || !h.TryGetProperty("x5c", out var certificates) ||
                certificates.ValueKind != JsonValueKind.Array || certificates.GetArrayLength() != 3)
                throw new InvalidOperationException("Unsupported Apple signature/certificate chain.");
            using var leaf = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(certificates[0].GetString() ?? ""));
            using var intermediate = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(certificates[1].GetString() ?? ""));
            using var suppliedRoot = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(certificates[2].GetString() ?? ""));
            using var rootStream = typeof(AppleSignedTransaction).Assembly.GetManifestResourceStream("CityBlocks.AppleRootCA-G3.cer")
                ?? throw new InvalidOperationException("Apple trust anchor unavailable.");
            using var buffer = new System.IO.MemoryStream();
            rootStream.CopyTo(buffer);
            byte[] rootBytes = buffer.ToArray();
            if (Convert.ToBase64String(SHA256.HashData(rootBytes)) != "YzQ6v7iaagPrtX6bP1+nvnxPXHVvMBezqMSIw2U+kXk=")
                throw new InvalidOperationException("Apple trust-anchor fingerprint mismatch.");
            using var trustedRoot = X509CertificateLoader.LoadCertificate(rootBytes);
if (!suppliedRoot.RawData.SequenceEqual(trustedRoot.RawData) ||
                !leaf.Extensions.Cast<X509Extension>().Any(e => e.Oid?.Value == LeafOid) ||
                !intermediate.Extensions.Cast<X509Extension>().Any(e => e.Oid?.Value == IntermediateOid))
                throw new InvalidOperationException("Untrusted Apple signing chain.");
            // Verify the JWS before interpreting any payload as purchase authority.
            using var key = leaf.GetECDsaPublicKey() ?? throw new InvalidOperationException("Apple EC signing key missing.");
            byte[] signature = Decode(parts[2]);
            if (key.KeySize != 256 || signature.Length != 64 || !key.VerifyData(
                Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), signature, HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                throw new InvalidOperationException("Apple transaction signature invalid.");
            if (!p.TryGetProperty("signedDate", out var signedDate) || !signedDate.TryGetInt64(out long millis))
                throw new InvalidOperationException("Apple signing date missing.");
            var signingTime = DateTimeOffset.FromUnixTimeMilliseconds(millis);
            if (signingTime > now.AddMinutes(5)) throw new InvalidOperationException("Apple signing date is in the future.");
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(trustedRoot);
            chain.ChainPolicy.ExtraStore.Add(intermediate);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.DisableCertificateDownloads = true;
            chain.ChainPolicy.VerificationTime = signingTime.UtcDateTime;
            chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;
            if (!chain.Build(leaf) || chain.ChainElements.Count != 3 ||
                !chain.ChainElements[1].Certificate.RawData.SequenceEqual(intermediate.RawData) ||
                !chain.ChainElements[2].Certificate.RawData.SequenceEqual(trustedRoot.RawData))
                throw new InvalidOperationException("Apple signing certificate validation failed.");
            string environment = Text(p, "environment");
            string type = Text(p, "type");
            if (Text(p, "bundleId") != BundleId || Text(p, "transactionId") != transactionId ||
                Text(p, "productId") != productId || !Guid.TryParse(Text(p, "appAccountToken"), out var actualToken) ||
                actualToken != expectedToken || (environment != "Production" && environment != "Sandbox") ||
                (development && environment != "Sandbox") || Text(p, "inAppOwnershipType") != "PURCHASED" ||
                !p.TryGetProperty("quantity", out var quantity) || !quantity.TryGetInt32(out int count) || count != 1 ||
                (productId == "cityblocks.noads" ? type != "Non-Consumable" : type != "Consumable") ||
                (p.TryGetProperty("revocationDate", out var revoked) && revoked.ValueKind != JsonValueKind.Null))
                throw new InvalidOperationException("Apple transaction identity/ownership/type mismatch.");
            return new VerifiedAppleTransaction { TransactionId = transactionId, ProductId = productId,
                AccountToken = actualToken.ToString(), StoreEnvironment = environment };
        }

        private static string Text(JsonElement value, string name) => value.TryGetProperty(name, out var property) &&
            property.ValueKind == JsonValueKind.String ? property.GetString() ?? "" : "";
        private static byte[] Decode(string value)
        {
            string padded = value.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(padded.PadRight((padded.Length + 3) / 4 * 4, '='));
        }
    }
}
