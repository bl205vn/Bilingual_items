namespace BilingualItems.PublicApi;

/// <summary>
/// Optional read-only diagnostics and render telemetry API for dev/test harness mods.
/// Uses only BCL types so SMAPI Pintail proxies it cleanly across assemblies.
/// </summary>
public interface IBilingualDiagnosticsApi
{
    string GetAuditReport();

    /// <summary>
    /// Subscribes a read-only observer invoked when <c>BilingualFontRenderer</c> measures or draws scoped text.
    /// Arguments: (phase ["measure"|"draw"], text, backend, width, height, posX, posY, lineCount, usedSecondaryFont).
    /// Dispose the returned handle to unsubscribe.
    /// </summary>
    IDisposable SubscribeRenderTelemetry(
        Action<string, string, string, float, float, float, float, int, bool> observer);

    /// <summary>
    /// Temporarily overrides <c>ModConfig.SecondaryFirst</c> in memory (without persisting to <c>config.json</c>)
    /// and clears active caches. Dispose the returned handle to restore the previous setting.
    /// </summary>
    IDisposable PushDiagnosticConfigOverride(bool secondaryFirst);

    /// <summary>
    /// Temporarily overrides <c>SecondaryFirst</c>, <c>SecondaryFontSize</c>, and/or <c>SecondaryLanguage</c> in memory
    /// (without persisting to <c>config.json</c>) and reconfigures fonts + caches. Dispose to restore.
    /// </summary>
    IDisposable PushDiagnosticConfigOverrideEx(bool? secondaryFirst, string? secondaryFontSize, string? secondaryLanguage);
}
