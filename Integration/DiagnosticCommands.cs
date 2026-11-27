using System.Text;
using BilingualItems.Core.Sources;
using BilingualItems.Patches;

namespace BilingualItems.Integration;

/// <summary>
/// Implements the <c>bilingual_audit</c> SMAPI console command reporting active sources,
/// resolved font descriptors, and Harmony patch validation status cleanly without leaking secrets (LOCK-07).
/// </summary>
public sealed class DiagnosticCommands
{
    private readonly ISourceCatalog _catalog;
    private readonly Func<ModConfig> _getConfig;
    private readonly Func<string> _getLiveLocale;
    private readonly Func<PatchValidationReport?> _getPatchReport;

    public DiagnosticCommands(
        ISourceCatalog catalog,
        Func<ModConfig> getConfig,
        Func<string> getLiveLocale,
        Func<PatchValidationReport?> getPatchReport)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _getConfig = getConfig ?? throw new ArgumentNullException(nameof(getConfig));
        _getLiveLocale = getLiveLocale ?? (() => "unknown");
        _getPatchReport = getPatchReport ?? (() => null);
    }

    public string BuildAuditReport()
    {
        ModConfig cfg = _getConfig();
        string liveLocale = _getLiveLocale();
        SourceId primary = _catalog.ResolvePrimarySource(cfg.PrimarySourceId, liveLocale);
        SourceId secondary = SourceId.Parse(cfg.SecondarySourceId);
        IReadOnlyList<SourceDescriptor> sources = _catalog.GetAvailableSources();
        PatchValidationReport? patchReport = _getPatchReport();

        var sb = new StringBuilder();
        sb.AppendLine("=== Bilingual Items Audit (Phase 1) ===");
        sb.AppendLine($"Live Locale: {liveLocale}");
        sb.AppendLine($"Primary Source: {primary} (config='{cfg.PrimarySourceId}')");
        sb.AppendLine($"Secondary Source: {secondary} (fallbackToEn={cfg.FallbackToVanillaEnglish})");
        sb.AppendLine($"Font Size Mode: {cfg.SecondaryFontSize}, CustomFont: '{cfg.CustomSecondaryFontPath}'");

        if (_catalog.TryResolveFont(secondary, FontRoleKind.SmallFont, out FontDescriptor? smallDesc) && smallDesc != null)
            sb.AppendLine($"Resolved Small Font: [{smallDesc.Backend}] {smallDesc.AssetOrFilePath}");
        else
            sb.AppendLine("Resolved Small Font: <none -> primary fallback>");

        if (_catalog.TryResolveFont(secondary, FontRoleKind.DialogueFont, out FontDescriptor? dlgDesc) && dlgDesc != null)
            sb.AppendLine($"Resolved Dialogue Font: [{dlgDesc.Backend}] {dlgDesc.AssetOrFilePath}");
        else
            sb.AppendLine("Resolved Dialogue Font: <none -> primary fallback>");

        sb.AppendLine($"Available Sources ({sources.Count}):");
        foreach (SourceDescriptor s in sources)
            sb.AppendLine($"  - {s.Id} : {s.DisplayName}");

        if (patchReport != null)
        {
            sb.AppendLine($"Patches Applied ({patchReport.AppliedPatches.Count}), Disabled ({patchReport.DisabledPatches.Count}):");
            foreach (string disabled in patchReport.DisabledPatches)
            {
                string reason = patchReport.FailureReasons.TryGetValue(disabled, out string? r) ? r : "unknown";
                sb.AppendLine($"  ! Disabled: {disabled} ({reason})");
            }
        }

        return sb.ToString();
    }
}
