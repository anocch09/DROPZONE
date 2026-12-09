using CommunityToolkit.Mvvm.ComponentModel;

namespace DROPZONE.Models;

public enum DeviceKind
{
    Desktop = 0,
    Laptop = 1,
    Workstation = 2,
    Office = 3,
    Studio = 4
}

public partial class Device : ObservableObject
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string OsVersion { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public int TransferPort { get; set; }
    public string CertificateThumbprint { get; set; } = string.Empty;
    public bool IsLocalDevice { get; set; }
    public DeviceKind Kind { get; set; } = DeviceKind.Desktop;
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;

    [ObservableProperty]
    private bool _isOnline = true;

    [ObservableProperty]
    private bool _isAvailable = true;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isTrusted;

    public string SubtitleText => IsLocalDevice
        ? $"This device  ·  {OsVersion}"
        : OsVersion;

    public string StatusText => !IsOnline
        ? "Offline"
        : (IsAvailable ? "Available" : "Busy");

    public string AccentPaletteKey => IsLocalDevice
        ? "Green"
        : (Math.Abs(GetStableHash(Id)) % 4) switch
        {
            0 => "Purple",
            1 => "Coral",
            2 => "Blue",
            _ => "Amber"
        };

    private static int GetStableHash(string value)
    {
        unchecked
        {
            var hash = 23;
            foreach (var c in value)
            {
                hash = (hash * 31) + c;
            }
            return hash;
        }
    }
}
