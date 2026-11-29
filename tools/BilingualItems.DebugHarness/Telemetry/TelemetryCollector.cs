using StardewValley;

namespace BilingualItems.DebugHarness.Telemetry;

public sealed class TelemetryCollector : IDisposable
{
    private const int MaxSamples = 48;
    private readonly IDisposable? _subscription;
    private readonly object _lock = new();
    private readonly HashSet<string> _seenKeys = new(StringComparer.Ordinal);
    private readonly ScenarioTelemetrySummary _summary = new();

    public TelemetryCollector(IBilingualDiagnosticsApi? api)
    {
        if (api != null)
            _subscription = api.SubscribeRenderTelemetry(OnTelemetry);
    }

    private void OnTelemetry(
        string phase,
        string text,
        string backend,
        float width,
        float height,
        float posX,
        float posY,
        int lineCount,
        bool usedSecondaryFont)
    {
        bool isDraw = string.Equals(phase, "draw", StringComparison.OrdinalIgnoreCase);
        int vw = Game1.uiViewport.Width > 0 ? Game1.uiViewport.Width : 1280;
        int vh = Game1.uiViewport.Height > 0 ? Game1.uiViewport.Height : 720;
        bool overflow = isDraw && (posX < -4f || posY < -4f || posX + width > vw + 4f || posY + height > vh + 4f);

        lock (_lock)
        {
            if (isDraw)
            {
                _summary.DrawCount++;
                if (usedSecondaryFont)
                    _summary.SecondaryFontDrawCount++;
                if (overflow)
                    _summary.ViewportOverflowCount++;
                _summary.BackendCounts[backend] = _summary.BackendCounts.GetValueOrDefault(backend) + 1;
            }
            else
            {
                _summary.MeasureCount++;
            }

            if (_summary.Samples.Count < MaxSamples)
            {
                string clean = text.Replace("\r", "").Replace("\n", " | ");
                if (clean.Length > 140)
                    clean = clean[..140] + "...";
                string key = $"{phase}|{backend}|{clean}";
                if (_seenKeys.Add(key))
                {
                    _summary.Samples.Add(new RenderTelemetrySample
                    {
                        Phase = phase,
                        Text = clean,
                        Backend = backend,
                        Width = MathF.Round(width, 1),
                        Height = MathF.Round(height, 1),
                        PosX = MathF.Round(posX, 1),
                        PosY = MathF.Round(posY, 1),
                        LineCount = lineCount,
                        UsedSecondaryFont = usedSecondaryFont,
                        ViewportOverflow = overflow
                    });
                }
            }
        }
    }

    public ScenarioTelemetrySummary BuildSummary()
    {
        lock (_lock)
            return _summary;
    }

    public void Dispose()
    {
        _subscription?.Dispose();
    }
}
