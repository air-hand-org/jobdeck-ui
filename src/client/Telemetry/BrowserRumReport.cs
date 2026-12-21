using System.Text.Json.Serialization;

namespace ui.Client.Telemetry;

public sealed record BrowserRumReport
{
    public required string Page { get; init; }
    public double? TtfbMs { get; init; }
    public double? FcpMs { get; init; }
    public double? DomContentLoadedMs { get; init; }
    public double? LcpMs { get; init; }
    public double? InpMs { get; init; }
    public double? Cls { get; init; }
    public BrowserAssetTiming? Assets { get; init; }
    public WasmStartupTiming? Wasm { get; init; }
}

public sealed record BrowserAssetTiming
{
    public required double DurationMs { get; init; }
    public required ulong TransferBytes { get; init; }
    public required uint ClassifiableCount { get; init; }
    public required uint CachedCount { get; init; }
}

public sealed record WasmStartupTiming
{
    public required double DurationMs { get; init; }
    public BrowserAssetTiming? Framework { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(BrowserRumReport))]
[JsonSerializable(typeof(BrowserRumStartup.StartupSnapshot))]
public sealed partial class BrowserRumJsonContext : JsonSerializerContext
{
}
