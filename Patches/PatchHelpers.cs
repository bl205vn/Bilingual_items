using System.Text;
using BilingualItems.Core.Fonts;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewValley;

namespace BilingualItems.Patches;

/// <summary>
/// Flat shared utility methods used across Harmony patch classes to avoid duplicated boilerplate.
/// </summary>
internal static class PatchHelpers
{
    public static AccessTools.FieldRef<TOwner, TField>? TryCreateFieldRef<TOwner, TField>(string fieldName)
    {
        try
        {
            return AccessTools.FieldRefAccess<TOwner, TField>(fieldName);
        }
        catch
        {
            return null;
        }
    }

    public static string NormalizeNfc(string value) =>
        value.IsNormalized(NormalizationForm.FormC) ? value : value.Normalize(NormalizationForm.FormC);

    public static Vector2 MeasureDialogueFontOrEstimate(StructuredTextComposition comp)
    {
        try
        {
            if (Game1.dialogueFont != null)
                return CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, comp, 12f);
        }
        catch
        {
            // Headless unit test fallback when Game1 static initializer is unavailable.
        }
        return new Vector2(comp.FullText.Length * 12f, 32f);
    }

    public static Vector2 MeasureSmallFontOrEstimate(StructuredTextComposition comp)
    {
        try
        {
            if (Game1.smallFont != null)
                return CompositionLayout.MeasureCompositionSize(Game1.smallFont, comp, 10f);
        }
        catch
        {
            // Headless unit test fallback when Game1 static initializer is unavailable.
        }
        return new Vector2(comp.FullText.Length * 9f, 24f);
    }
}
