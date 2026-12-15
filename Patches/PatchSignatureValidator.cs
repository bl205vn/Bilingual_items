using System.Reflection;
using System.Text;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace BilingualItems.Patches;

public sealed record PatchTargetDescriptor(
    string Name,
    Type TargetType,
    string MethodName,
    Type[] ParameterTypes,
    Type PatchContainerType,
    bool HasPrefix = true,
    bool HasPostfix = false,
    bool HasFinalizer = false);

public sealed record PatchValidationReport(
    IReadOnlyList<string> AppliedPatches,
    IReadOnlyList<string> DisabledPatches,
    IReadOnlyDictionary<string, string> FailureReasons);

/// <summary>
/// Pre-validates Stardew Valley / MonoGame method signatures via reflection before Harmony patching.
/// A broken or changed signature logs a diagnostic warning and disables only that patch without crashing.
/// </summary>
public static class PatchSignatureValidator
{
    public static IReadOnlyList<PatchTargetDescriptor> BuildFontAndTooltipDescriptors() => new PatchTargetDescriptor[]
    {
        new("SpriteFont.MeasureString(string)", typeof(SpriteFont), nameof(SpriteFont.MeasureString),
            new[] { typeof(string) }, typeof(FontInterceptionPatches.SpriteFontMeasureStringPatch)),
        new("SpriteFont.MeasureString(StringBuilder)", typeof(SpriteFont), nameof(SpriteFont.MeasureString),
            new[] { typeof(StringBuilder) }, typeof(FontInterceptionPatches.SpriteFontMeasureStringBuilderPatch)),
        new("SpriteBatch.DrawString(string,Color)", typeof(SpriteBatch), nameof(SpriteBatch.DrawString),
            new[] { typeof(SpriteFont), typeof(string), typeof(Vector2), typeof(Color) },
            typeof(FontInterceptionPatches.SpriteBatchDrawStringColorPatch)),
        new("SpriteBatch.DrawString(string,floatScale)", typeof(SpriteBatch), nameof(SpriteBatch.DrawString),
            new[] { typeof(SpriteFont), typeof(string), typeof(Vector2), typeof(Color), typeof(float), typeof(Vector2), typeof(float), typeof(SpriteEffects), typeof(float) },
            typeof(FontInterceptionPatches.SpriteBatchDrawStringFloatScalePatch)),
        new("SpriteBatch.DrawString(string,vectorScale)", typeof(SpriteBatch), nameof(SpriteBatch.DrawString),
            new[] { typeof(SpriteFont), typeof(string), typeof(Vector2), typeof(Color), typeof(float), typeof(Vector2), typeof(Vector2), typeof(SpriteEffects), typeof(float) },
            typeof(FontInterceptionPatches.SpriteBatchDrawStringVectorScalePatch)),
        new("SpriteBatch.DrawString(StringBuilder,Color)", typeof(SpriteBatch), nameof(SpriteBatch.DrawString),
            new[] { typeof(SpriteFont), typeof(StringBuilder), typeof(Vector2), typeof(Color) },
            typeof(FontInterceptionPatches.SpriteBatchDrawStringBuilderColorPatch)),
        new("SpriteBatch.DrawString(StringBuilder,floatScale)", typeof(SpriteBatch), nameof(SpriteBatch.DrawString),
            new[] { typeof(SpriteFont), typeof(StringBuilder), typeof(Vector2), typeof(Color), typeof(float), typeof(Vector2), typeof(float), typeof(SpriteEffects), typeof(float) },
            typeof(FontInterceptionPatches.SpriteBatchDrawStringBuilderFloatScalePatch)),
        new("SpriteBatch.DrawString(StringBuilder,vectorScale)", typeof(SpriteBatch), nameof(SpriteBatch.DrawString),
            new[] { typeof(SpriteFont), typeof(StringBuilder), typeof(Vector2), typeof(Color), typeof(float), typeof(Vector2), typeof(Vector2), typeof(SpriteEffects), typeof(float) },
            typeof(FontInterceptionPatches.SpriteBatchDrawStringBuilderVectorScalePatch)),

        new("IClickableMenu.drawToolTip", typeof(IClickableMenu), nameof(IClickableMenu.drawToolTip),
            new[]
            {
                typeof(SpriteBatch), typeof(string), typeof(string), typeof(Item), typeof(bool),
                typeof(int), typeof(int), typeof(string), typeof(int), typeof(CraftingRecipe),
                typeof(int), typeof(IList<Item>)
            },
            typeof(TooltipPatch.DrawToolTipPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("IClickableMenu.drawHoverText(string)", typeof(IClickableMenu), nameof(IClickableMenu.drawHoverText),
            new[]
            {
                typeof(SpriteBatch), typeof(string), typeof(SpriteFont), typeof(int), typeof(int),
                typeof(int), typeof(string), typeof(int), typeof(string[]), typeof(Item),
                typeof(int), typeof(string), typeof(int), typeof(int), typeof(int),
                typeof(float), typeof(CraftingRecipe), typeof(IList<Item>), typeof(Texture2D), typeof(Rectangle?),
                typeof(Color?), typeof(Color?), typeof(float), typeof(int), typeof(int)
            },
            typeof(TooltipPatch.DrawHoverTextStringPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("IClickableMenu.drawHoverText(StringBuilder)", typeof(IClickableMenu), nameof(IClickableMenu.drawHoverText),
            new[]
            {
                typeof(SpriteBatch), typeof(StringBuilder), typeof(SpriteFont), typeof(int), typeof(int),
                typeof(int), typeof(string), typeof(int), typeof(string[]), typeof(Item),
                typeof(int), typeof(string), typeof(int), typeof(int), typeof(int),
                typeof(float), typeof(CraftingRecipe), typeof(IList<Item>), typeof(Texture2D), typeof(Rectangle?),
                typeof(Color?), typeof(Color?), typeof(float), typeof(int), typeof(int)
            },
            typeof(TooltipPatch.DrawHoverTextStringBuilderPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
    };

    public static IReadOnlyList<PatchTargetDescriptor> BuildMenuAndHudDescriptors()
    {
        var list = new List<PatchTargetDescriptor>
        {
            new("CollectionsPage.createDescription", typeof(CollectionsPage), nameof(CollectionsPage.createDescription),
                new[] { typeof(string) },
                typeof(CollectionsPatch.CreateDescriptionPatch), HasPrefix: false, HasPostfix: true, HasFinalizer: false),

            new("JunimoNoteMenu.performHoverAction", typeof(JunimoNoteMenu), nameof(JunimoNoteMenu.performHoverAction),
                new[] { typeof(int), typeof(int) },
                typeof(JunimoNotePatch.PerformHoverActionPatch), HasPrefix: false, HasPostfix: true, HasFinalizer: false)
        };

        list.AddRange(MuseumGeodeStoragePatch.BuildDescriptors());
        list.AddRange(MuseumPlaquePatch.BuildDescriptors());
        list.AddRange(SpriteTextPatch.BuildDescriptors());

        list.AddRange(new PatchTargetDescriptor[]
        {
            new("CraftingRecipe.drawRecipeDescription", typeof(CraftingRecipe), nameof(CraftingRecipe.drawRecipeDescription),
                new[] { typeof(SpriteBatch), typeof(Vector2), typeof(int), typeof(IList<Item>) },
                typeof(CraftingRecipePatch.DrawRecipeDescriptionPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

            new("CarpenterMenu.draw", typeof(CarpenterMenu), nameof(CarpenterMenu.draw),
                new[] { typeof(SpriteBatch) },
                typeof(CarpenterMenuPatch.CarpenterDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

            new("HUDMessage.draw", typeof(HUDMessage), nameof(HUDMessage.draw),
                new[] { typeof(SpriteBatch), typeof(int), typeof(int).MakeByRefType() },
                typeof(HudMessagePatch.HudMessageDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

            new("PowersTab.performHoverAction", typeof(PowersTab), nameof(PowersTab.performHoverAction),
                new[] { typeof(int), typeof(int) },
                typeof(PowersTabPatch.PerformHoverActionPatch), HasPrefix: false, HasPostfix: true, HasFinalizer: false),

            new("QuestLog.draw", typeof(QuestLog), nameof(QuestLog.draw),
                new[] { typeof(SpriteBatch) },
                typeof(QuestLogObjectivePatch.QuestLogDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
        });

        return list;
    }

    public static IReadOnlyList<PatchTargetDescriptor> BuildAllDescriptors()
    {
        var all = new List<PatchTargetDescriptor>();
        all.AddRange(BuildFontAndTooltipDescriptors());
        all.AddRange(BuildMenuAndHudDescriptors());
        all.AddRange(ShopMenuPatch.BuildDescriptors());
        all.AddRange(FishingRodPatch.BuildDescriptors());
        all.AddRange(MasteryTrackerMenuPatch.BuildDescriptors());
        all.AddRange(PondQueryMenuPatch.BuildDescriptors());
        all.AddRange(ShippingAndItemListPatch.BuildDescriptors());
        all.AddRange(LevelUpAndLetterRecipePatch.BuildDescriptors());
        all.AddRange(SpecialOrdersBoardPatch.BuildDescriptors());
        return all;
    }

    public static bool TryValidateTarget(PatchTargetDescriptor descriptor, out MethodInfo? target, out string? error)
    {
        error = null;
        target = descriptor.TargetType.GetMethod(
            descriptor.MethodName,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly,
            binder: null,
            types: descriptor.ParameterTypes,
            modifiers: null);

        if (target == null)
        {
            error = $"Signature mismatch: {descriptor.TargetType.FullName}.{descriptor.MethodName}({string.Join(", ", descriptor.ParameterTypes.Select(t => t.Name))}) not found.";
            return false;
        }

        if (descriptor.HasPrefix && descriptor.PatchContainerType.GetMethod("Prefix", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) == null)
        {
            error = $"Missing Prefix method on {descriptor.PatchContainerType.FullName}.";
            return false;
        }
        if (descriptor.HasPostfix && descriptor.PatchContainerType.GetMethod("Postfix", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) == null)
        {
            error = $"Missing Postfix method on {descriptor.PatchContainerType.FullName}.";
            return false;
        }
        if (descriptor.HasFinalizer && descriptor.PatchContainerType.GetMethod("Finalizer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) == null)
        {
            error = $"Missing Finalizer method on {descriptor.PatchContainerType.FullName}.";
            return false;
        }

        return true;
    }

    public static PatchValidationReport ApplyValidatedPatches(
        Harmony harmony,
        IReadOnlyList<PatchTargetDescriptor> descriptors,
        Action<string>? onWarn = null)
    {
        var applied = new List<string>();
        var disabled = new List<string>();
        var reasons = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (PatchTargetDescriptor desc in descriptors)
        {
            if (!TryValidateTarget(desc, out MethodInfo? target, out string? error) || target == null)
            {
                disabled.Add(desc.Name);
                reasons[desc.Name] = error ?? "Unknown signature error";
                onWarn?.Invoke($"[PatchSignatureValidator] Disabled '{desc.Name}': {reasons[desc.Name]}");
                continue;
            }

            try
            {
                HarmonyMethod? prefix = desc.HasPrefix
                    ? new HarmonyMethod(desc.PatchContainerType.GetMethod("Prefix", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                    : null;
                HarmonyMethod? postfix = desc.HasPostfix
                    ? new HarmonyMethod(desc.PatchContainerType.GetMethod("Postfix", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                    : null;
                HarmonyMethod? finalizer = desc.HasFinalizer
                    ? new HarmonyMethod(desc.PatchContainerType.GetMethod("Finalizer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                    : null;

                harmony.Patch(target, prefix: prefix, postfix: postfix, finalizer: finalizer);
                applied.Add(desc.Name);
            }
            catch (Exception ex)
            {
                disabled.Add(desc.Name);
                reasons[desc.Name] = ex.Message;
                onWarn?.Invoke($"[PatchSignatureValidator] Harmony failed on '{desc.Name}': {ex.Message}");
            }
        }

        return new PatchValidationReport(applied, disabled, reasons);
    }
}
