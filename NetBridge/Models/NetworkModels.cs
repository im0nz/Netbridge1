using System.Windows.Media;

namespace NetBridge.Models;

public enum SourceKind
{
    VpnAdapter,
    LocalProxy
}

public enum ProxyProtocol
{
    None,
    Socks5,
    Http
}

public enum ShareMode
{
    Hotspot,
    LanEthernet
}

public enum HotspotBand
{
    Auto,
    FiveGhz,
    TwoPointFourGhz
}

public enum SharingState
{
    Idle,
    Starting,
    Active,
    KillSwitchTripped,
    Stopping,
    Error
}

public enum UiMode
{
    Simple,
    Advanced
}

public sealed class ThemeAccentOption
{
    public required string Id { get; init; }
    public required string NameEn { get; init; }
    public required string NameFa { get; init; }
    public required string HexColor { get; init; }
    public required string DimBackgroundHex { get; init; }
    public required byte R { get; init; }
    public required byte G { get; init; }
    public required byte B { get; init; }
}

public sealed class DetectedSource
{
    public required string Id { get; init; }
    public required string FriendlyName { get; init; }
    public required string Subtitle { get; init; }
    public required SourceKind Kind { get; init; }
    public ProxyProtocol ProxyProtocol { get; init; } = ProxyProtocol.None;
    public string? AdapterId { get; init; }
    public string? AdapterName { get; init; }
    public string? AdapterIpAddress { get; init; }
    public int? ProcessId { get; init; }
    public string? ProcessName { get; init; }
    public string? ExecutablePath { get; init; }
    public int? ProxyPort { get; init; }
    public ImageSource? AppIcon { get; set; }
    public bool IsVerified { get; set; }
    public bool IsUdpSupported { get; set; }
    public int? LatencyMs { get; set; }
    public string VerificationDetail { get; set; } = "Checking connectivity...";
    public string UdpStatusLabel { get; set; } = "";
}

public sealed class EthernetAdapterOption
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string OperationalStatusText { get; init; }
    public bool IsConnected { get; init; }
}

public sealed class SmartDnsPreset
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string PrimaryDns { get; init; }
    public required string SecondaryDns { get; init; }
    public required string Description { get; init; }
    public bool IsCustom { get; init; }
}

public sealed class ConnectedClientInfo
{
    public required string HostName { get; init; }
    public required string IpAddress { get; init; }
    public required string MacAddress { get; init; }
    public double DownloadMbps { get; init; }
    public double UploadMbps { get; init; }
}

public sealed class QuickPresetProfile
{
    public required string Id { get; init; }
    public required string ProfileName { get; init; }
    public required ShareMode Mode { get; init; }
    public HotspotBand Band { get; init; } = HotspotBand.Auto;
    public required string HotspotSsid { get; init; }
    public required string HotspotPassword { get; init; }
    public string? PreferredSourceHint { get; init; }
    public string? PreferredLanAdapterId { get; init; }
    public required string DnsPresetId { get; init; }
    public string? CustomPrimaryDns { get; init; }
    public string? CustomSecondaryDns { get; init; }
    public bool ConsoleModeEnabled { get; init; }
    public bool KillSwitchEnabled { get; init; }
    public bool Ipv6LeakGuardEnabled { get; init; } = true;
}

public sealed class ActiveCleanupState
{
    public DateTime StartedUtc { get; init; }
    public string? PublicAdapterName { get; init; }
    public string? PrivateAdapterName { get; init; }
    public string? OriginalPrivateDnsPrimary { get; init; }
    public string? OriginalPrivateDnsSecondary { get; init; }
    public bool PrivateDnsWasDhcp { get; init; }
    public string? OriginalPublicDnsPrimary { get; init; }
    public string? OriginalPublicDnsSecondary { get; init; }
    public bool PublicDnsWasDhcp { get; init; }
    public int? OriginalPrivateMtu { get; init; }
    public int? OriginalPublicMtu { get; init; }
    public bool TunBridgeWasCreated { get; init; }
    public bool KillSwitchFirewallApplied { get; init; }
    public bool Ipv6LeakGuardApplied { get; init; }
}

public sealed class GitHubReleaseInfo
{
    public required string TagName { get; init; }
    public required Version ParsedVersion { get; init; }
    public required string ReleaseNotes { get; init; }
    public required string DownloadUrl { get; init; }
    public required string HtmlUrl { get; init; }
}
