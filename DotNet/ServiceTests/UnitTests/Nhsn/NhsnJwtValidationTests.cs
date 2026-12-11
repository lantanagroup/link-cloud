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

        /// <summary>The key's SubjectPublicKeyInfo with its point in compressed form (0x02/0x03 || X).</summary>
        private static string CompressedPublicKeyPem(ECDsa key)
        {
            var q = key.ExportParameters(includePrivateParameters: false).Q;
            var compressed = new byte[33];
            compressed[0] = (byte)(0x02 | (q.Y![^1] & 1));
            q.X!.CopyTo(compressed, 1);

            var writer = new System.Formats.Asn1.AsnWriter(System.Formats.Asn1.AsnEncodingRules.DER);
            using (writer.PushSequence())
            {
                using (writer.PushSequence())
                {
                    writer.WriteObjectIdentifier("1.2.840.10045.2.1");
                    writer.WriteObjectIdentifier("1.2.840.10045.3.1.7");
                }

                writer.WriteBitString(compressed);
            }

            return PemEncoding.WriteString("PUBLIC KEY", writer.Encode());
        }

        private static string Es256Token(ECDsa signingKey, string? kid = null, string issuer = Issuer) =>
            Token(new SigningCredentials(new ECDsaSecurityKey(signingKey) { KeyId = kid }, SecurityAlgorithms.EcdsaSha256), issuer);

        private static string Rs256Token(RSA signingKey, string? kid = null) =>
            Token(new SigningCredentials(new RsaSecurityKey(signingKey) { KeyId = kid }, SecurityAlgorithms.RsaSha256));

        private static string Token(SigningCredentials credentials, string issuer = Issuer)
        {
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
        public async Task AnRsaPublicKey_ValidatesRs256Tokens()
        {
            //the NHSN gateway's key.
            using var rsa = RSA.Create(2048);

            var result = await Validate(Rs256Token(rsa), Settings(publicKeyPem: rsa.ExportSubjectPublicKeyInfoPem()));

            Assert.True(result.IsValid, result.Exception?.Message);
        }

        [Fact]
        public async Task AnRsaPublicKey_RejectsRs256TokensSignedWithAnotherKey()
        {
            using var rsa = RSA.Create(2048);
            using var other = RSA.Create(2048);

            var result = await Validate(Rs256Token(other), Settings(publicKeyPem: rsa.ExportSubjectPublicKeyInfoPem()));

            Assert.False(result.IsValid);
        }

        [Fact]
        public async Task AnRsaPublicKey_AcceptsOnlyRs256()
        {
            //the key decides the algorithm, not the token's header. PS256 verifies with the same RSA key,
            //so it is the case that would get through if the algorithm were left open.
            using var rsa = RSA.Create(2048);
            var settings = Settings(publicKeyPem: rsa.ExportSubjectPublicKeyInfoPem());

            Assert.Equal([SecurityAlgorithms.RsaSha256], NhsnJwtValidation.CreateValidationParameters(settings).ValidAlgorithms);
            var ps256 = Token(new SigningCredentials(new RsaSecurityKey(rsa), SecurityAlgorithms.RsaSsaPssSha256));
            Assert.False((await Validate(ps256, settings)).IsValid);
        }

        [Fact]
        public async Task AP256PublicKey_AcceptsOnlyEs256()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var settings = Settings(publicKeyPem: key.ExportSubjectPublicKeyInfoPem());

            Assert.Equal([SecurityAlgorithms.EcdsaSha256], NhsnJwtValidation.CreateValidationParameters(settings).ValidAlgorithms);
            using var rsa = RSA.Create(2048);
            Assert.False((await Validate(Rs256Token(rsa), settings)).IsValid);
        }

        [Fact]
        public async Task AnHs256TokenKeyedWithThePublicKey_IsRejected()
        {
            //the classic algorithm-confusion attack: an HMAC token whose secret is the public key itself.
            using var rsa = RSA.Create(2048);
            var publicKeyPem = rsa.ExportSubjectPublicKeyInfoPem();
            var hs256 = Token(new SigningCredentials(
                new SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(publicKeyPem)), SecurityAlgorithms.HmacSha256));

            Assert.False((await Validate(hs256, Settings(publicKeyPem: publicKeyPem))).IsValid);
        }

        [Fact]
        public void AnRsaKeyUnder2048Bits_IsRejected()
        {
            using var rsa = RSA.Create(1024);

            var ex = Assert.Throws<InvalidOperationException>(() =>
                NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: rsa.ExportSubjectPublicKeyInfoPem())));

            Assert.Contains("1024-bit RSA key", ex.Message);
        }

        [Fact]
        public void AnRsaPrivateKey_IsRejected()
        {
            using var rsa = RSA.Create(2048);

            var ex = Assert.Throws<InvalidOperationException>(() =>
                NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: rsa.ExportRSAPrivateKeyPem())));

            Assert.Contains("private key", ex.Message);
        }

        [Fact]
        public void AnRsaKey_GetsItsJwkThumbprintAsKeyId()
        {
            using var rsa = RSA.Create(2048);

            var signingKey = NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: rsa.ExportSubjectPublicKeyInfoPem()));

            var expected = Base64UrlEncoder.Encode(JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(rsa)).ComputeJwkThumbprint());
            Assert.Equal(expected, signingKey.KeyId);
        }

        [Fact]
        public void ASingleLinePem_IsRead()
        {
            //how a PEM tends to arrive when pasted into a Key Vault secret.
            using var rsa = RSA.Create(2048);
            var singleLine = rsa.ExportSubjectPublicKeyInfoPem().Replace("\n", "").Replace("\r", "");

            Assert.IsType<RsaSecurityKey>(NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: singleLine)));
        }

        [Fact]
        public void AnEd25519PublicKey_IsNamedAsEdDsa()
        {
            const string ed25519 = "-----BEGIN PUBLIC KEY-----\nMCowBQYDK2VwAyEAGb9ECWmEzf6FQbrBZ9w7lshQhqowtrbLDFw4rXAxZuE=\n-----END PUBLIC KEY-----";

            var ex = Assert.Throws<InvalidOperationException>(() =>
                NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: ed25519)));

            Assert.Contains("holds an EdDSA public key", ex.Message);
        }

        [Fact]
        public void ACompressedP256Point_IsNamed_WithHowToReExportIt()
        {
            //.NET cannot import a compressed point, and says only "Key is not a valid public or private key".
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var ex = Assert.Throws<InvalidOperationException>(() =>
                NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: CompressedPublicKeyPem(key))));

            Assert.Contains("compressed point", ex.Message);
            Assert.Contains("-conv_form uncompressed", ex.Message);
        }

        [Fact]
        public void AP256KeyWithExplicitCurveParameters_IsNamed_NotANullReference()
        {
            using var named = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var key = ECDsa.Create(named.ExportExplicitParameters(includePrivateParameters: false));

            var ex = Assert.Throws<InvalidOperationException>(() =>
                NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: key.ExportSubjectPublicKeyInfoPem())));

            Assert.Contains("explicit curve parameters", ex.Message);
        }

        [Fact]
        public void APointOffTheCurve_IsRejected()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var der = key.ExportSubjectPublicKeyInfo();
            der[^1] ^= 1;

            var ex = Assert.Throws<InvalidOperationException>(() =>
                NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: PemEncoding.WriteString("PUBLIC KEY", der))));

            Assert.Contains("NhsnJwt:PublicKeyPem", ex.Message);
        }

        [Fact]
        public async Task AnRsaCertificate_InTheDeprecatedSetting_ValidatesRs256Tokens()
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=NHSN gateway test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

            var result = await Validate(Rs256Token(rsa), Settings(publicCertificatePem: certificate.ExportCertificatePem()));

            Assert.True(result.IsValid, result.Exception?.Message);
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
        public void APublicKeyFollowedByItsPrivateKey_IsRejected()
        {
            //TryFind reads only the first block, so this got through when only that block was checked.
            using var rsa = RSA.Create(2048);
            var bundle = rsa.ExportSubjectPublicKeyInfoPem() + "\n" + rsa.ExportPkcs8PrivateKeyPem();

            var ex = Assert.Throws<InvalidOperationException>(() => NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: bundle)));

            Assert.Contains("contains a private key ('BEGIN PRIVATE KEY')", ex.Message);
        }

        [Fact]
        public void ACertificateFollowedByItsPrivateKey_IsRejected_InTheDeprecatedSetting()
        {
            //the usual order of a certificate-and-key bundle.
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var bundle = CertificatePem(key) + "\n" + key.ExportECPrivateKeyPem();

            var ex = Assert.Throws<InvalidOperationException>(() =>
                NhsnJwtValidation.CreateSigningKey(Settings(publicCertificatePem: bundle)));

            Assert.Contains("NhsnJwt:PublicCertificatePem contains a private key ('BEGIN EC PRIVATE KEY')", ex.Message);
        }

        [Fact]
        public void AnEncryptedPkcs8PrivateKey_IsRejected()
        {
            using var rsa = RSA.Create(2048);
            var encrypted = rsa.ExportEncryptedPkcs8PrivateKeyPem("password",
                new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 100_000));

            var ex = Assert.Throws<InvalidOperationException>(() =>
                NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: rsa.ExportSubjectPublicKeyInfoPem() + encrypted)));

            Assert.Contains("ENCRYPTED PRIVATE KEY", ex.Message);
        }

        [Fact]
        public void TheError_NeverEchoesTheKeyMaterial()
        {
            using var rsa = RSA.Create(2048);
            var privateKeyPem = rsa.ExportPkcs8PrivateKeyPem();
            var firstLineOfKey = privateKeyPem.Split('\n')[1].Trim();

            var ex = Assert.Throws<InvalidOperationException>(() =>
                NhsnJwtValidation.CreateSigningKey(Settings(publicKeyPem: rsa.ExportSubjectPublicKeyInfoPem() + "\n" + privateKeyPem)));

            Assert.DoesNotContain(firstLineOfKey, ex.Message);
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
