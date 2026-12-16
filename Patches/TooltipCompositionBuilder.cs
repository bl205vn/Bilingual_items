using System.Text.RegularExpressions;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using Microsoft.Xna.Framework;
using StardewValley;

namespace BilingualItems.Patches;

/// <summary>
/// Pure tooltip title sizing, suffix splitting, and bilingual composition builder shared across
/// <see cref="TooltipPatch"/>, <see cref="MuseumGeodeStoragePatch"/>, <see cref="ShopMenuPatch"/>,
/// and <see cref="BetterCraftingPatch"/> without creating cross-patch cycles.
/// </summary>
public static class TooltipCompositionBuilder
{
    private static readonly Regex CountSuffixRegex = new(@"(\s+x\d+)$", RegexOptions.Compiled);
    public const float SoftTooltipOuterTargetWidth = 480f;

    public static float ComputeMaxTooltipTitleWidth(
        CraftingRecipe? craftingIngredients = null,
        IList<Item>? additionalCraftMaterials = null)
    {
        float safeWidth = 1280f;
        try
        {
            int w = Utility.getSafeArea().Width;
            if (w > 0)
                safeWidth = w;
        }
        catch
        {
            // Headless unit test fallback
        }

        float craftSubWidth = 0f;
        try
        {
            if (craftingIngredients != null && Game1.options?.showAdvancedCraftingInformation == true && Game1.smallFont != null)
            {
                int craftableCount = craftingIngredients.getCraftableCount(additionalCraftMaterials);
                if (craftableCount > 1)
                    craftSubWidth = Game1.smallFont.MeasureString(" (" + craftableCount + ")").X + 12f;
            }
        }
        catch
        {
            // Ignore in headless tests
        }

        float targetOuter = Math.Clamp(SoftTooltipOuterTargetWidth, 320f, Math.Max(320f, safeWidth - 32f));
        return Math.Clamp(targetOuter - 32f - craftSubWidth, 200f, Math.Max(200f, safeWidth - 68f - craftSubWidth));
    }

    public static StructuredTextComposition? BuildTooltipComposition(
        string hoverTitle,
        string? secondaryName,
        bool secondaryFirst,
        bool hideDuplicates,
        string? overridePrimaryName = null,
        string? localizedRecipeSuffix = null,
        float maxTitleWidth = 0f,
        Func<StructuredTextComposition, Vector2>? measureTitle = null)
    {
        if (string.IsNullOrEmpty(hoverTitle) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        SplitTooltipSuffix(hoverTitle, out string liveBase, out string countSuffix, out string recipeSuffix, localizedRecipeSuffix);
        string suffix = countSuffix + recipeSuffix;
        string renderedBase = !string.IsNullOrWhiteSpace(overridePrimaryName) ? overridePrimaryName.Trim() : liveBase;

        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(renderedBase, secondaryName))
            return null;

        string secondaryLine = secondaryName.Trim();
        StructuredTextComposition comp;
        if (!secondaryFirst)
        {
            string renderedPrimaryLine = string.IsNullOrEmpty(suffix) ? renderedBase : renderedBase + suffix;
            StructuredTextComposition baseTwoLine = StructuredTextComposition.CreateTwoLine(renderedPrimaryLine, FontRole.Primary, secondaryLine, FontRole.Secondary);
            comp = new StructuredTextComposition(baseTwoLine.FullText, baseTwoLine.Spans)
            {
                ExtraBottomPadding = 4f
            };
        }
        else
        {
            string secNorm = PatchHelpers.NormalizeNfc(secondaryLine);
            string baseNorm = PatchHelpers.NormalizeNfc(renderedBase);
            string line1Prefix = string.IsNullOrEmpty(countSuffix) ? secNorm : secNorm + countSuffix;
            string fullText = string.Concat(line1Prefix, recipeSuffix, "\n", baseNorm);

            var spans = new List<RoleSpan>(3)
            {
                new(0, line1Prefix.Length, FontRole.Secondary, IsSubordinate: false)
            };
            if (!string.IsNullOrEmpty(recipeSuffix))
                spans.Add(new(line1Prefix.Length, recipeSuffix.Length, FontRole.Primary, IsSubordinate: false));
            spans.Add(new(line1Prefix.Length + recipeSuffix.Length + 1, baseNorm.Length, FontRole.Primary, IsSubordinate: true));

            comp = new StructuredTextComposition(fullText, spans)
            {
                SwapRoleProminence = true,
                ExtraBottomPadding = 4f
            };
        }

        if (maxTitleWidth > 0f)
        {
            Func<StructuredTextComposition, Vector2> measureFn =
                measureTitle ?? PatchHelpers.MeasureDialogueFontOrEstimate;
            if (measureFn(comp).X > maxTitleWidth)
                comp = CompositionLayout.WrapTwoRoleCompositionToWidth(comp, maxTitleWidth, measureFn);
        }

        return comp;
    }

    public static void SplitTooltipSuffix(
        string hoverTitle,
        out string baseTitle,
        out string suffix,
        string? localizedRecipeSuffix = null)
    {
        SplitTooltipSuffix(hoverTitle, out baseTitle, out string countSuffix, out string recipeSuffix, localizedRecipeSuffix);
        suffix = countSuffix + recipeSuffix;
    }

    private static void SplitTooltipSuffix(
        string hoverTitle,
        out string baseTitle,
        out string countSuffix,
        out string recipeSuffix,
        string? localizedRecipeSuffix)
    {
        baseTitle = hoverTitle;
        countSuffix = string.Empty;
        recipeSuffix = string.Empty;
        if (string.IsNullOrEmpty(hoverTitle))
            return;

        string[] recipeCandidates = !string.IsNullOrWhiteSpace(localizedRecipeSuffix) && localizedRecipeSuffix != " (Recipe)"
            ? new[] { localizedRecipeSuffix, " (Recipe)" }
            : new[] { " (Recipe)" };

        foreach (string candidate in recipeCandidates)
        {
            if (baseTitle.EndsWith(candidate, StringComparison.Ordinal))
            {
                recipeSuffix = candidate;
                baseTitle = baseTitle[..^candidate.Length];
                break;
            }
        }

        Match countMatch = CountSuffixRegex.Match(baseTitle);
        if (countMatch.Success)
        {
            countSuffix = countMatch.Groups[1].Value;
            baseTitle = baseTitle[..^countSuffix.Length];
        }
    }
}
