using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Authentication;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Nhsn
{
    /// <summary>
    /// The key the NHSN App BFF validates gateway JWTs with: a P-256 public key from NhsnJwt:PublicKeyPem,
    /// or, while environments move over, the deprecated NhsnJwt:PublicCertificatePem.
    /// </summary>
    [Trait("Category", "UnitTests")]
    public class NhsnJwtValidationTests
    {
        private const string Issuer = "https://nhsn-gateway.example.org";

        private static NhsnJwtSettings Settings(string publicKeyPem = "", string publicCertificatePem = "") =>
            new() { Issuer = Issuer, PublicKeyPem = publicKeyPem, PublicCertificatePem = publicCertificatePem };

        private static string CertificatePem(ECDsa key)
        {
            var request = new CertificateRequest("CN=NHSN gateway test", key, HashAlgorithmName.SHA256);
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            return certificate.ExportCertificatePem();
        }

        private static string Es256Token(ECDsa signingKey, string? kid = null, string issuer = Issuer)
        {
            var credentials = new SigningCredentials(new ECDsaSecurityKey(signingKey) { KeyId = kid }, SecurityAlgorithms.EcdsaSha256);
            return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = issuer,
                Expires = DateTime.UtcNow.AddMinutes(5),
                SigningCredentials = credentials,
                Claims = new Dictionary<string, object> { ["userId"] = "user-1" }
            });
        }

        private static Task<TokenValidationResult> Validate(string token, NhsnJwtSettings settings) =>
            new JsonWebTokenHandler().ValidateTokenAsync(token, NhsnJwtValidation.CreateValidationParameters(settings));

        [Fact]
        public async Task APublicKey_ValidatesTokensSignedWithItsPrivateKey()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var result = await Validate(Es256Token(key), Settings(publicKeyPem: key.ExportSubjectPublicKeyInfoPem()));

            Assert.True(result.IsValid, result.Exception?.Message);
        }

        [Fact]
        public async Task APublicKey_RejectsTokensSignedWithAnotherKey()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var result = await Validate(Es256Token(other), Settings(publicKeyPem: key.ExportSubjectPublicKeyInfoPem()));

            Assert.False(result.IsValid);
        }

        [Theory]
        [InlineData("some-other-kid")]
        [InlineData("399E34CBAADFE1B9EBF3484198B5B451C6FD3800")]
        public async Task ATokensKid_IsNotMatchedAgainstTheKey(string kid)
        {
            //the gateway's tokens may carry a kid (a certificate thumbprint, say) that the bare key has
            //no way to reproduce. TryAllIssuerSigningKeys is what keeps that from failing validation.
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var result = await Validate(Es256Token(key, kid), Settings(publicKeyPem: key.ExportSubjectPublicKeyInfoPem()));

            Assert.True(result.IsValid, result.Exception?.Message);
        }

        [Fact]
        public void TheKeyId_IsTheJwkThumbprint()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var signingKey = NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: key.ExportSubjectPublicKeyInfoPem()));

            var expected = Base64UrlEncoder.Encode(JsonWebKeyConverter.ConvertFromECDsaSecurityKey(new ECDsaSecurityKey(key)).ComputeJwkThumbprint());
            Assert.Equal(expected, signingKey.KeyId);
        }

        [Fact]
        public void ACertificate_InPublicKeyPem_IsRejected()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var ex = Assert.Throws<InvalidOperationException>(() =>
                NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: CertificatePem(key))));

            Assert.Contains("NhsnJwt:PublicKeyPem", ex.Message);
            Assert.Contains("'CERTIFICATE'", ex.Message);
        }

        [Fact]
        public void APkcs8PrivateKey_IsRejected_NotSilentlyAccepted()
        {
            //ECDsa.ImportFromPem would take this and validate tokens with it.
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var ex = Assert.Throws<InvalidOperationException>(() =>
                NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: key.ExportPkcs8PrivateKeyPem())));

            Assert.Contains("private key", ex.Message);
        }

        [Fact]
        public void AnEcPrivateKey_IsRejected()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var ex = Assert.Throws<InvalidOperationException>(() =>
                NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: key.ExportECPrivateKeyPem())));

            Assert.Contains("private key", ex.Message);
        }

        [Fact]
        public void AnRsaPublicKey_IsRejected()
        {
            using var rsa = RSA.Create(2048);

            var ex = Assert.Throws<InvalidOperationException>(() =>
                NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: rsa.ExportSubjectPublicKeyInfoPem())));

            Assert.Contains("P-256", ex.Message);
        }

        [Fact]
        public void AnotherCurve_IsRejected()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP384);

            var ex = Assert.Throws<InvalidOperationException>(() =>
                NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: key.ExportSubjectPublicKeyInfoPem())));

            Assert.Contains("P-256", ex.Message);
        }

        [Theory]
        [InlineData("not a pem at all")]
        [InlineData("-----BEGIN PUBLIC KEY-----\nbm90IGEga2V5\n-----END PUBLIC KEY-----")]
        public void Garbage_IsRejected(string pem)
        {
            Assert.Throws<InvalidOperationException>(() => NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: pem)));
        }

        [Fact]
        public void NeitherSetting_IsRejected_NamingTheNewOne()
        {
            var ex = Assert.Throws<InvalidOperationException>(() => NhsnJwtValidation.CreateSigningKey(Settings()));

            Assert.Contains("NhsnJwt:PublicKeyPem", ex.Message);
        }

        [Fact]
        public async Task TheDeprecatedSetting_StillTakesACertificate()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var settings = Settings(publicCertificatePem: CertificatePem(key));

            var result = await Validate(Es256Token(key), settings);

            Assert.True(result.IsValid, result.Exception?.Message);
            Assert.True(NhsnJwtValidation.UsesDeprecatedSetting(settings));
        }

        [Fact]
        public async Task TheDeprecatedSetting_AlsoTakesAPublicKey()
        {
            //so a Key Vault secret can be switched to the key before its App Configuration row is renamed.
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var result = await Validate(Es256Token(key), Settings(publicCertificatePem: key.ExportSubjectPublicKeyInfoPem()));

            Assert.True(result.IsValid, result.Exception?.Message);
        }

        [Fact]
        public void TheDeprecatedSetting_StillRejectsAPrivateKey()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var ex = Assert.Throws<InvalidOperationException>(() =>
                NhsnJwtValidation.CreateSigningKey(Settings(publicCertificatePem: key.ExportPkcs8PrivateKeyPem())));

            Assert.Contains("NhsnJwt:PublicCertificatePem", ex.Message);
        }

        [Fact]
        public async Task PublicKeyPem_WinsOverTheDeprecatedSetting()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var oldKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var settings = Settings(publicKeyPem: key.ExportSubjectPublicKeyInfoPem(), publicCertificatePem: CertificatePem(oldKey));

            Assert.True((await Validate(Es256Token(key), settings)).IsValid);
            Assert.False((await Validate(Es256Token(oldKey), settings)).IsValid);
            Assert.False(NhsnJwtValidation.UsesDeprecatedSetting(settings));
        }

        [Fact]
        public void ABlankIssuer_IsRejected()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var settings = Settings(publicKeyPem: key.ExportSubjectPublicKeyInfoPem());
            settings.Issuer = " ";

            var ex = Assert.Throws<InvalidOperationException>(() => NhsnJwtValidation.CreateValidationParameters(settings));

            Assert.Contains("NhsnJwt:Issuer", ex.Message);
        }
    }
}
