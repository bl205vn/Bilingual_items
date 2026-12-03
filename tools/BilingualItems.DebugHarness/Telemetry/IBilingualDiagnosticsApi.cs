namespace BilingualItems.DebugHarness.Telemetry;

/// <summary>
/// Pintail-compatible mirror of <c>BilingualItems.PublicApi.IBilingualDiagnosticsApi</c>.
/// </summary>
public interface IBilingualDiagnosticsApi
{
    string GetAuditReport();

    IDisposable SubscribeRenderTelemetry(
        Action<string, string, string, float, float, float, float, int, bool> observer);

    IDisposable PushDiagnosticConfigOverride(bool secondaryFirst);

    IDisposable PushDiagnosticConfigOverrideEx(bool? secondaryFirst, string? secondaryFontSize, string? secondaryLanguage);
}
