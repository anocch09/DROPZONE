using System.Net;
using System.Security.Cryptography.X509Certificates;
using DROPZONE.Models;

namespace DROPZONE.Services;

public interface INetworkService
{
    string GetWindowsVersionLabel();
    DeviceKind DetectLocalDeviceKind();
    IReadOnlyList<IPAddress> GetLocalIPv4Addresses();
    IReadOnlyList<IPAddress> GetBroadcastAddresses();
    IPAddress? GetPrimaryLocalIPv4();
    X509Certificate2 GetOrCreateIdentityCertificate(string deviceId, string machineName);
    string GetCertificateThumbprint(X509Certificate2 certificate);
}
