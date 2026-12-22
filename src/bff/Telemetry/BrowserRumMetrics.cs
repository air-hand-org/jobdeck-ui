using System.Diagnostics;
using System.Diagnostics.Metrics;
using Jobdeck.Rum.V1.Models;

namespace ui.Bff.Telemetry;

public sealed class BrowserRumMetrics
{
    public const string MeterName = "Jobdeck.BrowserRum";
    private const decimal MaxDuration = 3_600_000;
    private const long MaxBytes = 256 * 1024 * 1024;
    private const int MaxResources = 512;
    private static readonly double[] TimeBuckets = [0, 50, 100, 200, 300, 500, 750, 1_000, 1_500, 2_000, 2_500, 4_000, 6_000, 10_000, 20_000, 60_000];
    private static readonly double[] ByteBuckets = [0, 1_024, 8_192, 32_768, 131_072, 524_288, 1_048_576, 2_097_152, 4_194_304, 8_388_608, 16_777_216, 33_554_432, 67_108_864, MaxBytes];
    private static readonly double[] ClsBuckets = [0, 0.025, 0.05, 0.075, 0.1, 0.15, 0.2, 0.25, 0.5, 1, 2, 5];
    private static readonly double[] RatioBuckets = [0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 0.95, 1];
    private readonly Histogram<double> ttfb;
    private readonly Histogram<double> fcp;
    private readonly Histogram<double> dom;
    private readonly Histogram<double> lcp;
    private readonly Histogram<double> inp;
    private readonly Histogram<double> cls;
    private readonly Histogram<double> assetDuration;
    private readonly Histogram<double> assetTransferSize;
    private readonly Histogram<double> startup;
    private readonly Histogram<double> frameworkDuration;
    private readonly Histogram<double> frameworkTransferSize;
    private readonly Histogram<double> frameworkCacheHitRatio;

    public BrowserRumMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        Histogram<double> histogram(string suffix, string unit, double[]? buckets = null) =>
            meter.CreateHistogram<double>($"jobdeck.browser.{suffix}", unit,
                advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = buckets ?? TimeBuckets });
        ttfb = histogram("ttfb", "ms");
        fcp = histogram("fcp", "ms");
        dom = histogram("dom_content_loaded", "ms");
        lcp = histogram("lcp", "ms");
        inp = histogram("inp", "ms");
        cls = histogram("cls", "1", ClsBuckets);
        assetDuration = histogram("assets.duration", "ms");
        assetTransferSize = histogram("assets.transfer_size", "By", ByteBuckets);
        startup = histogram("wasm.startup", "ms");
        frameworkDuration = histogram("wasm.assets.duration", "ms");
        frameworkTransferSize = histogram("wasm.assets.transfer_size", "By", ByteBuckets);
        frameworkCacheHitRatio = histogram("wasm.assets.cache_hit_ratio", "1", RatioBuckets);
    }

    public bool TryRecord(BrowserMetrics report, bool isAuthenticated)
    {
        if (report.Page is not ("home" or "login" or "jobs"))
        {
            return false;
        }

        var dimensions = new TagList
        {
            { "page", report.Page },
            { "auth", isAuthenticated ? "authenticated" : "anonymous" },
            { "cache", CacheCategory(report.Wasm?.Framework ?? report.Assets) },
        };
        var hasDocument = report.TtfbMs is not null || report.FcpMs is not null || report.DomContentLoadedMs is not null ||
            report.LcpMs is not null || report.InpMs is not null || report.Cls is not null || report.Assets is not null;
        if (report.Wasm is { } wasm)
        {
            if (hasDocument || report.Page != "jobs" ||
                !Valid(wasm.DurationMs) || wasm.DurationMs == 0 ||
                !ValidAssets(wasm.Framework) || (wasm.Framework?.DurationMs ?? 0) > wasm.DurationMs)
            {
                return false;
            }

            startup.Record((double)wasm.DurationMs, dimensions);
            if (wasm.Framework is { } framework)
            {
                frameworkDuration.Record((double)framework.DurationMs, dimensions);
                frameworkTransferSize.Record(framework.TransferBytes, dimensions);
                if (framework.ClassifiableCount > 0)
                {
                    frameworkCacheHitRatio.Record((double)framework.CachedCount / framework.ClassifiableCount, dimensions);
                }
            }
            return true;
        }

        if (!hasDocument ||
            !Valid(report.TtfbMs) || !Valid(report.FcpMs) || !Valid(report.DomContentLoadedMs) ||
            !Valid(report.LcpMs) || !Valid(report.InpMs) || !Valid(report.Cls, 100) || !ValidAssets(report.Assets) ||
            report.FcpMs < report.TtfbMs || report.DomContentLoadedMs < report.TtfbMs || report.LcpMs < report.FcpMs)
        {
            return false;
        }

        RecordIfPresent(ttfb, report.TtfbMs, dimensions);
        RecordIfPresent(fcp, report.FcpMs, dimensions);
        RecordIfPresent(dom, report.DomContentLoadedMs, dimensions);
        RecordIfPresent(lcp, report.LcpMs, dimensions);
        RecordIfPresent(inp, report.InpMs, dimensions);
        RecordIfPresent(cls, report.Cls, dimensions);
        if (report.Assets is { } assets)
        {
            assetDuration.Record((double)assets.DurationMs, dimensions);
            assetTransferSize.Record(assets.TransferBytes, dimensions);
        }
        return true;
    }

    private static bool Valid(decimal? value, decimal max = MaxDuration) => value is null || (value >= 0 && value <= max);

    private static bool ValidAssets(AssetTiming? assets) => assets is null ||
        (Valid(assets.DurationMs) && assets.TransferBytes is >= 0 and <= MaxBytes && assets.ClassifiableCount is >= 0 and <= MaxResources &&
         assets.CachedCount >= 0 && assets.CachedCount <= assets.ClassifiableCount &&
         (assets.ClassifiableCount > assets.CachedCount) == (assets.TransferBytes > 0));

    private static string CacheCategory(AssetTiming? assets) => assets switch
    {
        null or { ClassifiableCount: 0 } => "unknown",
        { CachedCount: 0 } => "cold",
        _ when assets.CachedCount == assets.ClassifiableCount => "warm",
        _ => "mixed",
    };

    private static void RecordIfPresent(Histogram<double> histogram, decimal? observation, in TagList dimensions)
    {
        if (observation is { } value)
        {
            histogram.Record((double)value, dimensions);
        }
    }
}
