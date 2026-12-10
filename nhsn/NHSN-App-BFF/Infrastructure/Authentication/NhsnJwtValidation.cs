using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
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
/// </remarks>
internal static class NhsnJwtValidation
{
    public const string PublicKeyPemSetting = "NhsnJwt:PublicKeyPem";
    public const string PublicCertificatePemSetting = "NhsnJwt:PublicCertificatePem";

    private const string PublicKeyLabel = "PUBLIC KEY";
    private const string CertificateLabel = "CERTIFICATE";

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
            ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],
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

    /// <summary>
    /// The P-256 ECDSA key ES256 signatures are checked with, from <c>NhsnJwt:PublicKeyPem</c>, or from the
    /// deprecated <c>NhsnJwt:PublicCertificatePem</c> when that is blank. Its <c>KeyId</c> is the RFC 7638
    /// JWK thumbprint, which the BFF logs as <c>SigningKeyId</c>.
    /// </summary>
    public static ECDsaSecurityKey CreateSigningKey(NhsnJwtSettings settings)
    {
        ECDsa ecdsa;
        if (!string.IsNullOrWhiteSpace(settings.PublicKeyPem))
        {
            ecdsa = ReadPublicKey(settings.PublicKeyPem, PublicKeyPemSetting, allowCertificate: false);
        }
        else if (!string.IsNullOrWhiteSpace(settings.PublicCertificatePem))
        {
            ecdsa = ReadPublicKey(settings.PublicCertificatePem, PublicCertificatePemSetting, allowCertificate: true);
        }
        else
        {
            throw new InvalidOperationException($"{PublicKeyPemSetting} must be configured.");
        }

        var key = new ECDsaSecurityKey(ecdsa);
        key.KeyId = Base64UrlEncoder.Encode(JsonWebKeyConverter.ConvertFromECDsaSecurityKey(key).ComputeJwkThumbprint());
        return key;
    }

    /// <summary>
    /// Whether the key comes from the deprecated <c>NhsnJwt:PublicCertificatePem</c>, so startup can warn.
    /// </summary>
    public static bool UsesDeprecatedSetting(NhsnJwtSettings settings) =>
        string.IsNullOrWhiteSpace(settings.PublicKeyPem) && !string.IsNullOrWhiteSpace(settings.PublicCertificatePem);

    private static ECDsa ReadPublicKey(string pem, string setting, bool allowCertificate)
    {
        // The label is checked before anything is imported. ECDsa.ImportFromPem would also take a
        // PRIVATE KEY or EC PRIVATE KEY block, so a pasted signing key would be accepted without a word.
        if (!PemEncoding.TryFind(pem, out var fields))
        {
            throw new InvalidOperationException($"{setting} is not PEM-encoded. Expected a '-----BEGIN {PublicKeyLabel}-----' block.");
        }

        var label = pem[fields.Label];
        var ecdsa = label switch
        {
            PublicKeyLabel => ImportSubjectPublicKeyInfo(pem[fields.Base64Data], setting),
            CertificateLabel when allowCertificate => ImportFromCertificate(pem, setting),
            _ when label.Contains("PRIVATE", StringComparison.Ordinal) => throw new InvalidOperationException(
                $"{setting} holds a private key ('{label}'). Configure the gateway's public key, and never put the private signing key in configuration."),
            _ => throw new InvalidOperationException($"{setting} must be a PEM '{PublicKeyLabel}' block, not '{label}'.")
        };

        if (ecdsa.ExportParameters(includePrivateParameters: false).Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
        {
            ecdsa.Dispose();
            throw new InvalidOperationException($"{setting} must be a P-256 ECDSA public key: NHSN App JWTs are signed with ES256.");
        }

        return ecdsa;
    }

    private static ECDsa ImportSubjectPublicKeyInfo(string base64, string setting)
    {
        var ecdsa = ECDsa.Create();
        try
        {
            var der = Convert.FromBase64String(base64);
            ecdsa.ImportSubjectPublicKeyInfo(der, out var bytesRead);
            if (bytesRead != der.Length)
            {
                throw new CryptographicException("Unexpected data after the public key.");
            }

            return ecdsa;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            ecdsa.Dispose();
            throw new InvalidOperationException($"{setting} must be a P-256 ECDSA public key: NHSN App JWTs are signed with ES256.", ex);
        }
    }

    private static ECDsa ImportFromCertificate(string pem, string setting)
    {
        try
        {
            using var certificate = X509Certificate2.CreateFromPem(pem);
            return certificate.GetECDsaPublicKey()
                   ?? throw new InvalidOperationException($"{setting} must hold a P-256 ECDSA public key: NHSN App JWTs are signed with ES256.");
        }
        catch (CryptographicException ex)
        {
            throw new InvalidOperationException($"{setting} holds a certificate that could not be read.", ex);
        }
    }
}
