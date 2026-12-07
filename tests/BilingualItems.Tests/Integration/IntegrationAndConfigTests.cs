using System.Text.Json;
using System.Text.Json.Serialization;
using BilingualItems.Core.Sources;
using BilingualItems.Integration;
using BilingualItems.Patches;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using Xunit;

namespace BilingualItems.Tests.Integration;

public sealed class IntegrationAndConfigTests
{
    private sealed class FakeManifest : IManifest
    {
        public string Name => "Bilingual Items";
        public string Description => "Test";
        public string Author => "Blaze";
        public ISemanticVersion Version => new SemanticVersion(2, 0, 0);
        public ISemanticVersion MinimumApiVersion => new SemanticVersion(4, 0, 0);
        public ISemanticVersion? MinimumGameVersion => null;
        public string UniqueID => "Blaze.BilingualItems";
        public string EntryDll => "Bilingual_items.dll";
        public IManifestContentPackFor? ContentPackFor => null;
        public IManifestDependency[] Dependencies => Array.Empty<IManifestDependency>();
        public string[] UpdateKeys => Array.Empty<string>();
        public IDictionary<string, object> ExtraFields { get; } = new Dictionary<string, object>();
    }

    private sealed class FakeGmcmApi : IGenericModConfigMenuApi
    {
        public List<string> RegisteredFields { get; } = new();
        public Dictionary<string, string[]?> TextAllowedValues { get; } = new();
        public Action? ResetCallback { get; private set; }
        public Action? SaveCallback { get; private set; }

        public void Register(IManifest mod, Action reset, Action save, bool titleScreenOnly = false)
        {
            ResetCallback = reset;
            SaveCallback = save;
        }

        public void AddSectionTitle(IManifest mod, Func<string> text, Func<string>? tooltip = null) => RegisteredFields.Add("section:" + text());
        public void AddParagraph(IManifest mod, Func<string> text) { }
        public void AddBoolOption(IManifest mod, Func<bool> getValue, Action<bool> setValue, Func<string> name, Func<string>? tooltip = null, string? fieldId = null) => RegisteredFields.Add("bool:" + name());
        public void AddTextOption(IManifest mod, Func<string> getValue, Action<string> setValue, Func<string> name, Func<string>? tooltip = null, string[]? allowedValues = null, Func<string, string>? formatAllowedValue = null, string? fieldId = null)
        {
            string key = name();
            RegisteredFields.Add("text:" + key);
            TextAllowedValues[key] = allowedValues;
        }
        public void AddNumberOption(IManifest mod, Func<int> getValue, Action<int> setValue, Func<string> name, Func<string>? tooltip = null, int? min = null, int? max = null, int? interval = null, Func<int, string>? formatValue = null, string? fieldId = null) { }
        public void AddKeybind(IManifest mod, Func<SButton> getValue, Action<SButton> setValue, Func<string> name, Func<string>? tooltip = null, string? fieldId = null) { }
        public void OnFieldChanged(IManifest mod, Action<string, object> onChange) { }
        public void Unregister(IManifest mod) { }
    }

    [Fact]
    public void GmcmRegistrar_RegistersAllOptionsAndAppliesResetAndSaveLive()
    {
        using var catalog = new SourceCatalog(null, string.Empty);
        var config = new ModConfig { SecondaryFirst = true, HideDuplicateNames = false, SecondaryLanguage = "vanilla:th" };
        int saveCount = 0;

        var registrar = new GmcmRegistrar(
            new FakeManifest(),
            catalog,
            () => config,
            replacement => config = replacement,
            () => saveCount++);

        var fakeGmcm = new FakeGmcmApi();
        registrar.Register(fakeGmcm);

        Assert.Contains("text:gmcm.secondary-language.name", fakeGmcm.RegisteredFields);
        Assert.DoesNotContain("text:gmcm.primary-source.name", fakeGmcm.RegisteredFields);
        Assert.Contains("bool:gmcm.secondary-first.name", fakeGmcm.RegisteredFields);
        Assert.Contains("text:gmcm.secondary-size.name", fakeGmcm.RegisteredFields);
        Assert.Contains("bool:gmcm.diacritic-search.name", fakeGmcm.RegisteredFields);
        Assert.Equal(2, fakeGmcm.TextAllowedValues.Count);
        Assert.DoesNotContain("section:gmcm.section.advanced", fakeGmcm.RegisteredFields);

        Assert.DoesNotContain("vanilla:th", fakeGmcm.TextAllowedValues["gmcm.secondary-language.name"]!, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(
            new[] { "Small", "MatchPrimary", "Large" },
            fakeGmcm.TextAllowedValues["gmcm.secondary-size.name"]);

        fakeGmcm.ResetCallback?.Invoke();
        Assert.False(config.SecondaryFirst);
        Assert.Equal("default", config.SecondaryLanguage);
        Assert.Equal(SecondaryFontSizeMode.MatchPrimary, config.SecondaryFontSize);
        Assert.Equal(1, saveCount);
    }

    [Fact]
    public void LegacyConfig_IgnoresCustomFontPathAndPreservesLanguageAndSizeOnSave()
    {
        const string legacy = @"{
            ""SecondaryLanguage"": ""pack:Kou.ViethoaSV"",
            ""SecondaryFontSize"": ""Large"",
            ""CustomSecondaryFontPath"": ""missing/legacy.ttf"",
            ""SecondaryFirst"": true
        }";
        string json = ModConfig.MigrateLegacyConfigJson(legacy, out _);
        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var config = JsonSerializer.Deserialize<ModConfig>(json, options);

        Assert.NotNull(config);
        Assert.Equal("pack:Kou.ViethoaSV", config.SecondaryLanguage);
        Assert.Equal(SecondaryFontSizeMode.Large, config.SecondaryFontSize);
        Assert.True(config.SecondaryFirst);
        Assert.DoesNotContain("CustomSecondaryFontPath", JsonSerializer.Serialize(config, options));
    }

    [Fact]
    public void ModConfig_MigrateLegacyConfigJson_UpgradesDialogueAndUnsupportedThaiSafely()
    {
        string legacyJson = "{\"SecondaryFontSize\":\"Dialogue\",\"SecondaryLanguage\":\"vanilla:th\"}";
        string migrated = ModConfig.MigrateLegacyConfigJson(legacyJson, out bool changed);

        Assert.True(changed);
        Assert.Contains("\"Large\"", migrated);
        Assert.Contains("\"default\"", migrated);
        Assert.DoesNotContain("\"Dialogue\"", migrated, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"vanilla:th\"", migrated, StringComparison.OrdinalIgnoreCase);

        string currentJson = "{\"SecondaryFontSize\":\"MatchPrimary\",\"SecondaryLanguage\":\"vanilla:ja\"}";
        string unchanged = ModConfig.MigrateLegacyConfigJson(currentJson, out bool changedSecond);
        Assert.False(changedSecond);
        Assert.Equal(currentJson, unchanged);
    }

    [Fact]
    public void DiagnosticCommands_BuildAuditReport_IncludesSourcesAndPatches()
    {
        using var catalog = new SourceCatalog(null, string.Empty);
        var cfg = new ModConfig { SecondaryLanguage = "vanilla:en" };
        var report = new PatchValidationReport(
            new[] { "IClickableMenu.drawToolTip" },
            Array.Empty<string>(),
            new Dictionary<string, string>());

        var cmd = new DiagnosticCommands(catalog, () => cfg, () => "vi", () => report);
        string text = cmd.BuildAuditReport();

        Assert.Contains("Bilingual Items Audit", text);
        Assert.Contains("Live Locale: vi", text);
        Assert.Contains("Secondary Language: vanilla:en", text);
        Assert.Contains("Patches Applied (1), Disabled (0)", text);
    }
}
