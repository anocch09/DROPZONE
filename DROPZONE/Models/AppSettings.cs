namespace DROPZONE.Models;

public enum OverwritePolicy
{
    AutoRename = 0,
    Prompt = 1
}

public class AppSettings
{
    public int Id { get; set; } = 1;
    public string DeviceId { get; set; } = Guid.NewGuid().ToString("N");
    public string DisplayName { get; set; } = Environment.MachineName;
    public string ReceiveDirectory { get; set; } = string.Empty;
    public int DiscoveryPort { get; set; } = 45820;
    public int TransferPort { get; set; } = 45821;
    public OverwritePolicy OverwritePolicy { get; set; } = OverwritePolicy.AutoRename;
}

public class TrustedPeer
{
    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public string CertificateThumbprint { get; set; } = string.Empty;
    public DateTime FirstTrustedUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
}
