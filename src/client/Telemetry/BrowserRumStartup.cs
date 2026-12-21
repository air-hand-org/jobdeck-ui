using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace ui.Client.Telemetry;

public sealed class BrowserRumStartup : ComponentBase
{
    public const string ClientName = "browser-rum";

    [Inject] private IServiceProvider Services { get; set; } = default!;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender || !OperatingSystem.IsBrowser())
        {
            return;
        }

        // One interop snapshot per document, including when several components render together.
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var js = Services.GetRequiredService<IJSRuntime>();
            var json = await js.InvokeAsync<string?>("jobdeckRum.captureStartup", timeout.Token);
            var snapshot = json is null ? null : JsonSerializer.Deserialize(json, BrowserRumJsonContext.Default.StartupSnapshot);
            if (snapshot is null)
            {
                return;
            }
            using var client = Services.GetRequiredService<IHttpClientFactory>().CreateClient(ClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, "/rum/v1/metrics");
            request.Headers.Add("X-CSRF-TOKEN", snapshot.Token);
            request.Content = JsonContent.Create(new BrowserRumReport
            {
                Page = snapshot.Page,
                Wasm = new WasmStartupTiming
                {
                    DurationMs = snapshot.DurationMs,
                    Framework = Summarize(snapshot.Resources),
                },
            }, BrowserRumJsonContext.Default.BrowserRumReport);
            using var response = await client.SendAsync(request, timeout.Token);
        }
        catch (Exception)
        {
            // RUM is best effort; no UI error, retry, or navigation dependency.
        }
    }

    public static BrowserAssetTiming? Summarize(ResourceTiming[]? entries)
    {
        if (entries is not { Length: > 0 and <= 512 })
        {
            return null;
        }

        ulong transferBytes = 0;
        uint classifiableCount = 0;
        uint cachedCount = 0;
        var first = double.PositiveInfinity;
        var last = 0d;
        foreach (var entry in entries)
        {
            if (!double.IsFinite(entry.StartTime) || !double.IsFinite(entry.ResponseEnd) ||
                entry.StartTime < 0 || entry.ResponseEnd < entry.StartTime ||
                ulong.MaxValue - transferBytes < entry.TransferSize)
            {
                return null;
            }
            first = Math.Min(first, entry.StartTime);
            last = Math.Max(last, entry.ResponseEnd);
            transferBytes += entry.TransferSize;
            if (entry.TransferSize != 0 || entry.DecodedBodySize != 0)
            {
                classifiableCount++;
                if (entry.TransferSize == 0)
                {
                    cachedCount++;
                }
            }
        }
        return new BrowserAssetTiming
        {
            DurationMs = last - first,
            TransferBytes = transferBytes,
            ClassifiableCount = classifiableCount,
            CachedCount = cachedCount,
        };
    }

    public sealed record StartupSnapshot(string Page, string Token, double DurationMs, ResourceTiming[]? Resources);

    public sealed record ResourceTiming(double StartTime, double ResponseEnd, ulong TransferSize, ulong DecodedBodySize);
}
