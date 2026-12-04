using System.Text.Json;
using System.Text.Json.Nodes;

namespace BilingualItems;

/// <summary>
/// Font size role used when rendering secondary bilingual lines.
/// </summary>
public enum SecondaryFontSizeMode
{
    Small = 0,
    MatchPrimary = 1,
    Large = 2
}

/// <summary>
/// User configuration settings for Bilingual Items.
/// Primary language always follows the active Stardew Valley language automatically;
/// only the secondary language needs to be chosen.
/// </summary>
public sealed class ModConfig
{
    /// <summary>
    /// Secondary item-name language/source ("default", "vanilla:en", "vanilla:ja", "pack:Kou.ViethoaSV", etc.).
    /// </summary>
    public string SecondaryLanguage { get; set; } = "default";

    /// <summary>
    /// Show secondary names in item hover tooltips and Phase 2 item HUDs.
    /// </summary>
    public bool ShowSecondaryInTooltip { get; set; } = true;

    /// <summary>
    /// Display the secondary language first, using the prominent font size.
    /// </summary>
    public bool SecondaryFirst { get; set; } = false;

    /// <summary>
    /// Size of the second name in display order, subject to the available space.
    /// </summary>
    public SecondaryFontSizeMode SecondaryFontSize { get; set; } = SecondaryFontSizeMode.MatchPrimary;

    /// <summary>
    /// Ignore diacritics and normalize Vietnamese 'đ'/'Đ' to 'd'/'D' in search matching.
    /// </summary>
    public bool DiacriticInsensitiveSearch { get; set; } = true;

    /// <summary>
    /// Optional disk path (absolute or relative to the mod folder) to a custom .ttf, .otf, or .fnt secondary font.
    /// </summary>
    public string CustomSecondaryFontPath { get; set; } = string.Empty;

    /// <summary>
    /// Fallback to vanilla English ("vanilla:en") if the selected secondary source lacks an item translation.
    /// </summary>
    public bool FallbackToVanillaEnglish { get; set; } = true;

    /// <summary>
    /// Show secondary names in shop barter requirement blocks (extraItemToShowIndex).
    /// </summary>
    public bool ShowBarterRequirementSecondary { get; set; } = true;

    /// <summary>
    /// Hide the secondary line when normalized primary and secondary names match identically.
    /// </summary>
    public bool HideDuplicateNames { get; set; } = true;

    /// <summary>
    /// Show secondary names in Collections Tabs 0-3 and Junimo bundle ingredient hover boxes.
    /// </summary>
    public bool ShowCollectionsAndBundles { get; set; } = true;

    /// <summary>
    /// Show secondary names in MuseumMenu, StorageContainer, QuestContainerMenu, and GeodeMenu.
    /// </summary>
    public bool ShowMuseumAndContainers { get; set; } = true;

    /// <summary>
    /// Show bilingual museum shelf inspection plaque titles as "- Primary - Secondary -".
    /// </summary>
    public bool ShowMuseumPlaque { get; set; } = true;

    /// <summary>
    /// Show compact bilingual names on CraftingRecipe ingredient lines.
    /// </summary>
    public bool ShowCraftingIngredients { get; set; } = true;

    /// <summary>
    /// Show bilingual names on CarpenterMenu building ingredient rows (bounded within 68px row height).
    /// </summary>
    public bool ShowCarpenterIngredients { get; set; } = true;

    /// <summary>
    /// Show compact bilingual names on item-gained HUD toast notifications.
    /// </summary>
    public bool ShowHudMessage { get; set; } = true;

    /// <summary>
    /// Show bilingual titles in PowersTab hover tooltips (while preserving "???" spoilers).
    /// </summary>
    public bool ShowPowersTab { get; set; } = true;

    /// <summary>
    /// Show compact bilingual item suffixes strictly on QuestLog objective progress lines.
    /// </summary>
    public bool ShowQuestObjective { get; set; } = true;

    /// <summary>
    /// Show bilingual names on extra Phase 3 item surfaces (Shop sell/concession hover, fish popup, Mastery Cave, Fish Pond).
    /// </summary>
    public bool ShowExtraItemSurfaces { get; set; } = true;

    /// <summary>
    /// Migrates legacy config values ("Dialogue" -> "Large", "vanilla:th"/"th" -> "default") before SMAPI reads config.json.
    /// </summary>
    internal static string MigrateLegacyConfigJson(string rawJson, out bool changed)
    {
        changed = false;
        if (string.IsNullOrWhiteSpace(rawJson))
            return rawJson;

        try
        {
            JsonNode? root = JsonNode.Parse(
                rawJson,
                documentOptions: new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });

            if (root is not JsonObject obj)
                return rawJson;

            if (obj["SecondaryFontSize"] is JsonValue sizeVal
                && sizeVal.TryGetValue<string>(out string? sizeStr)
                && sizeStr.Trim().Equals("Dialogue", StringComparison.OrdinalIgnoreCase))
            {
                obj["SecondaryFontSize"] = nameof(SecondaryFontSizeMode.Large);
                changed = true;
            }

            if (obj["SecondaryLanguage"] is JsonValue langVal
                && langVal.TryGetValue<string>(out string? langStr))
            {
                string trimmed = langStr.Trim();
                if (trimmed.Equals("vanilla:th", StringComparison.OrdinalIgnoreCase)
                    || trimmed.Equals("th", StringComparison.OrdinalIgnoreCase))
                {
                    obj["SecondaryLanguage"] = "default";
                    changed = true;
                }
            }

            return changed
                ? obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true })
                : rawJson;
        }
        catch (JsonException)
        {
            changed = false;
            return rawJson;
        }
    }
}
