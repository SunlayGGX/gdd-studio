using System.Buffers.Text;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace GddStudio.Services;

/// <summary>
/// The certificate that encrypts the shared library's traffic (HTTPS). GDD Studio makes it the first time the library is
/// shared and keeps it, so its pin, which every invitation carries, stays the same: teammates' apps talk only to the
/// computer that holds the matching certificate, whatever the network in between.
/// </summary>
public static class TeamCertificate
{
    public static X509Certificate2 LoadOrCreate(string path)
    {
        if (File.Exists(path))
            try { return X509CertificateLoader.LoadPkcs12FromFile(path, null); }
            catch (CryptographicException) { } // damaged: a new one, and teammates join again with a new invitation

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN=GDD Studio team library ({Dns.GetHostName()})", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], critical: false)); // server
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, made.Export(X509ContentType.Pfx)); // in the user's own profile folder
        // Reloaded from the file: Windows TLS cannot use the in-memory key CreateSelfSigned returns.
        return X509CertificateLoader.LoadPkcs12FromFile(path, null);
    }

    /// <summary>The SHA-256 of the certificate, base64url (43 characters): what invitations carry and teammates check.</summary>
    public static string Pin(X509Certificate certificate) => Base64Url.EncodeToString(SHA256.HashData(certificate.GetRawCertData()));
}
