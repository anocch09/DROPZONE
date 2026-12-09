using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DROPZONE.Models;

namespace DROPZONE.Services;

public sealed class NetworkService : INetworkService
{
    private readonly object _certLock = new();
    private readonly string _certificateDirectory;
    private X509Certificate2? _cachedCertificate;

    public NetworkService()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DROPZONE"))
    {
    }

    public NetworkService(string certificateDirectory)
    {
        _certificateDirectory = certificateDirectory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus lpSystemPowerStatus);

    public string GetWindowsVersionLabel()
    {
        var version = Environment.OSVersion.Version;
        if (version.Major >= 10)
        {
            return version.Build >= 22000 ? "Windows 11" : "Windows 10";
        }

        return $"Windows {version.Major}.{version.Minor}";
    }

    public DeviceKind DetectLocalDeviceKind()
    {
        try
        {
            if (GetSystemPowerStatus(out var status))
            {
                // 128 = No system battery; 255 = Unknown
                if (status.BatteryFlag != 128 && status.BatteryFlag != 255)
                {
                    return DeviceKind.Laptop;
                }
            }
        }
        catch
        {
            // Fallback to Desktop if power status cannot be read.
        }

        return DeviceKind.Desktop;
    }

    public IReadOnlyList<IPAddress> GetLocalIPv4Addresses()
    {
        var addresses = new List<IPAddress>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }

            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            var props = ni.GetIPProperties();
            foreach (var unicast in props.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !IPAddress.IsLoopback(unicast.Address))
                {
                    addresses.Add(unicast.Address);
                }
            }
        }

        return addresses;
    }

    public IReadOnlyList<IPAddress> GetBroadcastAddresses()
    {
        var broadcasts = new HashSet<IPAddress>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }

            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            var props = ni.GetIPProperties();
            foreach (var unicast in props.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork ||
                    IPAddress.IsLoopback(unicast.Address))
                {
                    continue;
                }

                if (unicast.IPv4Mask is null)
                {
                    continue;
                }

                var ipBytes = unicast.Address.GetAddressBytes();
                var maskBytes = unicast.IPv4Mask.GetAddressBytes();
                var broadcastBytes = new byte[4];
                for (var i = 0; i < 4; i++)
                {
                    broadcastBytes[i] = (byte)(ipBytes[i] | ~maskBytes[i]);
                }

                broadcasts.Add(new IPAddress(broadcastBytes));
            }
        }

        broadcasts.Add(IPAddress.Broadcast);
        return broadcasts.ToList();
    }

    public IPAddress? GetPrimaryLocalIPv4()
    {
        return GetLocalIPv4Addresses().FirstOrDefault();
    }

    public X509Certificate2 GetOrCreateIdentityCertificate(string deviceId, string machineName)
    {
        lock (_certLock)
        {
            if (_cachedCertificate is not null)
            {
                return _cachedCertificate;
            }

            Directory.CreateDirectory(_certificateDirectory);
            var certPath = Path.Combine(_certificateDirectory, "identity.pfx");

            if (File.Exists(certPath))
            {
                try
                {
                    var loaded = X509CertificateLoader.LoadPkcs12FromFile(
                        certPath,
                        password: null,
                        keyStorageFlags: X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet);

                    if (loaded.NotAfter > DateTime.UtcNow.AddDays(30) && loaded.HasPrivateKey)
                    {
                        _cachedCertificate = loaded;
                        return _cachedCertificate;
                    }

                    loaded.Dispose();
                }
                catch
                {
                    // Regenerate corrupted or unreadable identity cert.
                }
            }

            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var sanBuilder = new SubjectAlternativeNameBuilder();
            sanBuilder.AddDnsName(machineName);
            sanBuilder.AddUri(new Uri($"urn:dropzone:device:{deviceId}"));

            var request = new CertificateRequest(
                $"CN={SanitizeCommonName(machineName)}, O=DROPZONE, OU={deviceId}",
                ecdsa,
                HashAlgorithmName.SHA256);

            request.CertificateExtensions.Add(
                new X509BasicConstraintsExtension(false, false, 0, false));
            request.CertificateExtensions.Add(
                new X509KeyUsageExtension(
                    X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
                    false));
            request.CertificateExtensions.Add(
                new X509EnhancedKeyUsageExtension(
                    new OidCollection
                    {
                        new Oid("1.3.6.1.5.5.7.3.1"), // Server Authentication
                        new Oid("1.3.6.1.5.5.7.3.2")  // Client Authentication
                    },
                    false));
            request.CertificateExtensions.Add(sanBuilder.Build());

            var notBefore = DateTimeOffset.UtcNow.AddMinutes(-5);
            var notAfter = DateTimeOffset.UtcNow.AddYears(5);
            using var ephemeralCert = request.CreateSelfSigned(notBefore, notAfter);

            var pfxBytes = ephemeralCert.Export(X509ContentType.Pfx);
            File.WriteAllBytes(certPath, pfxBytes);

            _cachedCertificate = X509CertificateLoader.LoadPkcs12(
                pfxBytes,
                password: null,
                keyStorageFlags: X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet);

            return _cachedCertificate;
        }
    }

    public string GetCertificateThumbprint(X509Certificate2 certificate)
    {
        return Convert.ToHexString(certificate.GetCertHash(HashAlgorithmName.SHA256));
    }

    private static string SanitizeCommonName(string name)
    {
        return new string(name.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray());
    }
}
