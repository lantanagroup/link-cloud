using System.Formats.Asn1;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using Microsoft.IdentityModel.Tokens;

namespace LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Authentication;

/// <summary>
/// How the BFF validates the JWT the NHSN gateway signs for each request.
/// </summary>
/// <remarks>
/// Only the gateway's public key matters. <c>NhsnJwt:PublicKeyPem</c> holds it as a PEM
/// <c>PUBLIC KEY</c> (SubjectPublicKeyInfo) block. Until every environment has moved to that key, the
/// deprecated <c>NhsnJwt:PublicCertificatePem</c> is still read when <c>PublicKeyPem</c> is blank, and it
/// may hold a certificate or a public key. A certificate there was only ever a container for the key:
/// nothing checks its expiry, chain, revocation or subject.
/// <para>
/// The key decides the one algorithm a token may use: an RSA key (2048 bits or more) accepts only RS256,
/// and a P-256 ECDSA key only ES256. The NHSN gateway signs RS256; the NHSN App UI's test harness signs
/// ES256, so lower environments that use it configure an EC key. Never both at once, so a token cannot
/// pick the algorithm it is checked with.
/// </para>
/// </remarks>
internal static class NhsnJwtValidation
{
    public const string PublicKeyPemSetting = "NhsnJwt:PublicKeyPem";
    public const string PublicCertificatePemSetting = "NhsnJwt:PublicCertificatePem";

    /// <summary>The smallest RSA key accepted, in bits.</summary>
    public const int MinimumRsaKeySize = 2048;

    private const string PublicKeyLabel = "PUBLIC KEY";

    // Any PEM header naming a private key: PRIVATE KEY, RSA/EC PRIVATE KEY, ENCRYPTED PRIVATE KEY. Matched
    // on the raw text, because PemEncoding.TryFind skips blocks it cannot parse, such as an OpenSSL
    // traditional encrypted key with Proc-Type headers.
    private static readonly Regex PrivateKeyHeader = new(@"-----BEGIN [^-\r\n]*PRIVATE[^-\r\n]*-----", RegexOptions.CultureInvariant);
    private const string CertificateLabel = "CERTIFICATE";

    private const string SupportedKeys =
        "NHSN App JWTs are validated as RS256, which needs an RSA public key of at least 2048 bits, or as ES256, which needs a P-256 ECDSA public key.";

    // SubjectPublicKeyInfo algorithm identifiers.
    private const string EcPublicKeyOid = "1.2.840.10045.2.1";
    private const string RsaEncryptionOid = "1.2.840.113549.1.1.1";
    private const string Ed25519Oid = "1.3.101.112";
    private const string Ed448Oid = "1.3.101.113";

    /// <summary>
    /// The parameters every NHSN App JWT is validated against. Throws at startup when the signing key
    /// or issuer is missing or unusable, rather than failing every request later.
    /// </summary>
    public static TokenValidationParameters CreateValidationParameters(NhsnJwtSettings settings)
    {
        var issuerSigningKey = CreateSigningKey(settings);

        if (string.IsNullOrWhiteSpace(settings.Issuer))
        {
            throw new InvalidOperationException("NhsnJwt:Issuer must be configured.");
        }

        return new TokenValidationParameters
        {
            // The key is not matched by kid: a token's kid, if it has one, need not equal the KeyId below.
            TryAllIssuerSigningKeys = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = issuerSigningKey,
            ValidAlgorithms = [SigningAlgorithm(issuerSigningKey)],
            ValidateIssuer = true,
            ValidIssuer = settings.Issuer,
            ValidateAudience = !string.IsNullOrWhiteSpace(settings.Audience),
            ValidAudience = string.IsNullOrWhiteSpace(settings.Audience) ? null : settings.Audience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(2),
            NameClaimType = settings.NameClaimType,
            RoleClaimType = ClaimTypes.Role
        };
    }

    /// <summary>The only algorithm a token checked with this key may use: RS256 for RSA, ES256 for P-256.</summary>
    public static string SigningAlgorithm(SecurityKey key) => key switch
    {
        RsaSecurityKey => SecurityAlgorithms.RsaSha256,
        ECDsaSecurityKey => SecurityAlgorithms.EcdsaSha256,
        _ => throw new ArgumentException($"Unsupported signing key type {key.GetType().Name}.", nameof(key))
    };

    /// <summary>
    /// The key signatures are checked with, from <c>NhsnJwt:PublicKeyPem</c>, or from the deprecated
    /// <c>NhsnJwt:PublicCertificatePem</c> when that is blank: an <see cref="RsaSecurityKey"/> or an
    /// <see cref="ECDsaSecurityKey"/>. Its <c>KeyId</c> is the RFC 7638 JWK thumbprint, which the BFF logs
    /// as <c>SigningKeyId</c>.
    /// </summary>
    public static AsymmetricSecurityKey CreateSigningKey(NhsnJwtSettings settings)
    {
        AsymmetricSecurityKey key;
        if (!string.IsNullOrWhiteSpace(settings.PublicKeyPem))
        {
            key = ReadPublicKey(settings.PublicKeyPem, PublicKeyPemSetting, allowCertificate: false);
        }
        else if (!string.IsNullOrWhiteSpace(settings.PublicCertificatePem))
        {
            key = ReadPublicKey(settings.PublicCertificatePem, PublicCertificatePemSetting, allowCertificate: true);
        }
        else
        {
            throw new InvalidOperationException($"{PublicKeyPemSetting} must be configured.");
        }

        var jwk = key is RsaSecurityKey rsa
            ? JsonWebKeyConverter.ConvertFromRSASecurityKey(rsa)
            : JsonWebKeyConverter.ConvertFromECDsaSecurityKey((ECDsaSecurityKey)key);
        key.KeyId = Base64UrlEncoder.Encode(jwk.ComputeJwkThumbprint());
        return key;
    }

    /// <summary>
    /// Whether the key comes from the deprecated <c>NhsnJwt:PublicCertificatePem</c>, so startup can warn.
    /// </summary>
    public static bool UsesDeprecatedSetting(NhsnJwtSettings settings) =>
        string.IsNullOrWhiteSpace(settings.PublicKeyPem) && !string.IsNullOrWhiteSpace(settings.PublicCertificatePem);

    private static AsymmetricSecurityKey ReadPublicKey(string pem, string setting, bool allowCertificate)
    {
        // Checked across the whole value, before anything is imported: TryFind reads only the first block,
        // so a certificate or public key bundled with its private key would otherwise get through, and
        // ImportFromPem would take a private key block on its own without a word.
        if (PrivateKeyHeader.Match(pem) is { Success: true } privateKey)
        {
            throw new InvalidOperationException(
                $"{setting} contains a private key ('{privateKey.Value.Trim('-')}'). Configure only the gateway's public key, and never put the private signing key in configuration.");
        }

        if (!PemEncoding.TryFind(pem, out var fields))
        {
            throw new InvalidOperationException($"{setting} is not PEM-encoded. Expected a '-----BEGIN {PublicKeyLabel}-----' block.");
        }

        var label = pem[fields.Label];
        var subjectPublicKeyInfo = label switch
        {
            PublicKeyLabel => DecodeBase64(pem[fields.Base64Data], setting),
            CertificateLabel when allowCertificate => SubjectPublicKeyInfoFromCertificate(pem, setting),
            _ => throw new InvalidOperationException($"{setting} must be a PEM '{PublicKeyLabel}' block, not '{label}'.")
        };

        return ImportSubjectPublicKeyInfo(subjectPublicKeyInfo, setting);
    }

    private static byte[] DecodeBase64(string base64, string setting)
    {
        try
        {
            return Convert.FromBase64String(base64);
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException($"{setting} is not valid PEM: the text between its BEGIN and END lines is not base64.", ex);
        }
    }

    private static byte[] SubjectPublicKeyInfoFromCertificate(string pem, string setting)
    {
        try
        {
            using var certificate = X509Certificate2.CreateFromPem(pem);
            return certificate.PublicKey.ExportSubjectPublicKeyInfo();
        }
        catch (CryptographicException ex)
        {
            throw new InvalidOperationException($"{setting} holds a certificate that could not be read.", ex);
        }
    }

    /// <summary>
    /// Imports the key by the algorithm its SubjectPublicKeyInfo names. Reading that first also gives an
    /// unusable key a precise message: the platform's own ("Key is not a valid public or private key") is
    /// the same for an RSA key given to ECDsa, an EdDSA key and a compressed EC point.
    /// </summary>
    private static AsymmetricSecurityKey ImportSubjectPublicKeyInfo(byte[] der, string setting)
    {
        string algorithmOid;
        ReadOnlyMemory<byte> publicKeyBits;
        try
        {
            var subjectPublicKeyInfo = new AsnReader(der, AsnEncodingRules.DER).ReadSequence();
            algorithmOid = subjectPublicKeyInfo.ReadSequence().ReadObjectIdentifier();
            publicKeyBits = subjectPublicKeyInfo.ReadBitString(out _);
        }
        catch (AsnContentException ex)
        {
            throw new InvalidOperationException($"{setting} is not a valid SubjectPublicKeyInfo public key. {SupportedKeys}", ex);
        }

        return algorithmOid switch
        {
            RsaEncryptionOid => ImportRsa(der, setting),
            EcPublicKeyOid when publicKeyBits.Length > 0 && (publicKeyBits.Span[0] == 0x02 || publicKeyBits.Span[0] == 0x03) =>
                throw new InvalidOperationException(
                    $"{setting} holds an EC public key with a compressed point, which .NET cannot import. Re-export it uncompressed with: openssl ec -pubin -in key.pem -pubout -conv_form uncompressed"),
            EcPublicKeyOid => ImportP256(der, setting),
            Ed25519Oid or Ed448Oid => throw new InvalidOperationException($"{setting} holds an EdDSA public key. {SupportedKeys}"),
            _ => throw new InvalidOperationException($"{setting} holds a public key of an unsupported type (algorithm {algorithmOid}). {SupportedKeys}")
        };
    }

    private static RsaSecurityKey ImportRsa(byte[] der, string setting)
    {
        var rsa = RSA.Create();
        try
        {
            ImportExactly(rsa, der);
        }
        catch (CryptographicException ex)
        {
            rsa.Dispose();
            throw new InvalidOperationException($"{setting} holds an RSA public key that could not be read.", ex);
        }

        if (rsa.KeySize < MinimumRsaKeySize)
        {
            var keySize = rsa.KeySize;
            rsa.Dispose();
            throw new InvalidOperationException($"{setting} holds a {keySize}-bit RSA key. RS256 needs at least {MinimumRsaKeySize} bits.");
        }

        return new RsaSecurityKey(rsa);
    }

    private static ECDsaSecurityKey ImportP256(byte[] der, string setting)
    {
        var ecdsa = ECDsa.Create();
        try
        {
            ImportExactly(ecdsa, der);
        }
        // Windows reports a point that is not on the curve as PlatformNotSupportedException.
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
        {
            ecdsa.Dispose();
            throw new InvalidOperationException($"{setting} holds an EC public key that is not a valid point on a supported curve. {SupportedKeys}", ex);
        }

        // A key written with explicit curve parameters has no curve OID at all.
        var curve = ecdsa.ExportParameters(includePrivateParameters: false).Curve;
        if (curve.IsExplicit || curve.Oid?.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
        {
            ecdsa.Dispose();
            var found = curve.IsExplicit
                ? "uses explicit curve parameters instead of a named curve. Re-export it with: openssl ec -pubin -in key.pem -pubout -param_enc named_curve"
                : $"is on curve {curve.Oid?.FriendlyName ?? curve.Oid?.Value ?? "<unknown>"}.";
            throw new InvalidOperationException($"{setting} {found} {SupportedKeys}");
        }

        return new ECDsaSecurityKey(ecdsa);
    }

    private static void ImportExactly(AsymmetricAlgorithm algorithm, byte[] der)
    {
        algorithm.ImportSubjectPublicKeyInfo(der, out var bytesRead);
        if (bytesRead != der.Length)
        {
            throw new CryptographicException("Unexpected data after the public key.");
        }
    }
}
