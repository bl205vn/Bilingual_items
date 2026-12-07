using System.Text;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using Microsoft.Xna.Framework;

namespace BilingualItems.Patches;

internal static class FishingCatchLayout
{
    public const float FishPopupMaxWidth = 244f;
    public const float FishPopupMaxInkHeight = 45f;
    private const float FishPopupTargetCenterY = 20f;
    private const float FishPopupSafeMinTopY = -3f;
    private const float FishPopupSafeMaxBottomY = 43f;
    private static readonly (float PromScale, float SubScale)[] FishOneLineRungs =
    {
        (1.00f, 1.00f),
        (0.94f, 0.90f),
        (0.88f, 0.84f)
    };
    private static readonly (float PromScale, float SubScale, float InterLinePad)[] FishTwoLineLadder =
    {
        (0.90f, 0.78f, 2f),
        (0.84f, 0.74f, 2f),
        (0.78f, 0.70f, 2f),
        (0.72f, 0.65f, 2f),
        (0.66f, 0.60f, 2f),
        (0.62f, 0.58f, 2f)
    };

    public static StructuredTextComposition? BuildFishPopupComposition(
        string? primaryName,
        string? secondaryName,
        bool secondaryFirst,
        bool hideDuplicates,
        float maxWidth,
        Func<StructuredTextComposition, float>? measureWidth = null)
    {
        Func<StructuredTextComposition, float> widthFn = measureWidth ?? (static c => c.FullText.Split('\n').Max(l => l.Length * 10f));
        return BuildFishPopupComposition(
            primaryName,
            secondaryName,
            secondaryFirst,
            hideDuplicates,
            maxWidth,
            c =>
            {
                float w = widthFn(c);
                string[] lines = c.FullText.Split('\n');
                float maxScale = Math.Max(c.PrimaryScaleFactor, c.SecondaryScaleFactor);
                if (lines.Length <= 1)
                    return (w, 2f, 2f + 22f * maxScale);
                float h = (22f * c.PrimaryScaleFactor) + (c.InterLinePadOverride ?? 1f) + (22f * c.SecondaryScaleFactor);
                return (w, 2f, 2f + h);
            });
    }

    public static StructuredTextComposition? BuildFishPopupComposition(
        string? primaryName,
        string? secondaryName,
        bool secondaryFirst,
        bool hideDuplicates,
        float maxWidth,
        Func<StructuredTextComposition, (float Width, float VisualTop, float VisualBottom)>? measureInkBounds)
    {
        if (string.IsNullOrWhiteSpace(primaryName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string primary = primaryName.Trim().Normalize(NormalizationForm.FormC);
        if (primary == "???")
            return null;

        string secondary = secondaryName.Trim().Normalize(NormalizationForm.FormC);
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        Func<StructuredTextComposition, (float Width, float VisualTop, float VisualBottom)> measureFn =
            measureInkBounds ?? (static c =>
            {
                string[] lines = c.FullText.Split('\n');
                float maxW = 0f;
                int offset = 0;
                for (int i = 0; i < lines.Length; i++)
                {
                    float w = 0f;
                    for (int ci = 0; ci < lines[i].Length; ci++)
                    {
                        float sc = c.GetRoleAt(offset + ci) == FontRole.Secondary ? c.SecondaryScaleFactor : c.PrimaryScaleFactor;
                        w += 10f * sc;
                    }
                    if (w > maxW) maxW = w;
                    offset += lines[i].Length + 1;
                }
                float h = lines.Length > 1
                    ? (22f * c.PrimaryScaleFactor) + (c.InterLinePadOverride ?? 1f) + (22f * c.SecondaryScaleFactor)
                    : 22f * Math.Max(c.PrimaryScaleFactor, c.SecondaryScaleFactor);
                return (maxW, 2f, 2f + h);
            });

        // Stage 1: Prefer clean 1-line "Main (Sub)" for short names.
        StructuredTextComposition compactBase = StructuredTextComposition.CreateCompact(string.Empty, primary, secondary, secondaryFirst);
        for (int i = 0; i < FishOneLineRungs.Length; i++)
        {
            (float promScale, float subScale) = FishOneLineRungs[i];
            float pScale = secondaryFirst ? subScale : promScale;
            float sScale = secondaryFirst ? promScale : subScale;
            var candidate = new StructuredTextComposition(compactBase.FullText, compactBase.Spans)
            {
                PrimaryScaleFactor = pScale,
                SecondaryScaleFactor = sScale,
                IsInlineSubordinate = true,
                HonorSecondaryFontSizeOnSmallSurface = true,
                MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier,
                SwapRoleProminence = secondaryFirst
            };
            (float w, float vTop, float vBot) = measureFn(candidate);
            float inkH = MathF.Max(0f, vBot - vTop);
            if (w <= maxWidth && inkH <= FishPopupMaxInkHeight)
            {
                float centeredOffsetY = Math.Clamp(MathF.Round(FishPopupTargetCenterY - ((vTop + vBot) * 0.5f)), -6f, 6f);
                return new StructuredTextComposition(compactBase.FullText, compactBase.Spans)
                {
                    PrimaryScaleFactor = pScale,
                    SecondaryScaleFactor = sScale,
                    DrawOffsetY = centeredOffsetY,
                    SwapRoleProminence = secondaryFirst,
                    IsInlineSubordinate = true,
                    HonorSecondaryFontSizeOnSmallSurface = true,
                    MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier
                };
            }
        }

        // Stage 2: Hybrid 2-line scale-down ladder inside 268 x 46px box without "..." truncation.
        for (int i = 0; i < FishTwoLineLadder.Length; i++)
        {
            (float promScale, float subScale, float pad) = FishTwoLineLadder[i];
            StructuredTextComposition twoLine = CreateFishTwoLine(primary, secondary, secondaryFirst, promScale, subScale, 0f, pad);
            (float w, float vTop, float vBot) = measureFn(twoLine);
            float inkH = MathF.Max(0f, vBot - vTop);
            if (w <= maxWidth && inkH <= FishPopupMaxInkHeight)
            {
                float centeredOffsetY = ClampPopupOffsetY(vTop, vBot, -14f, 3f);
                return CreateFishTwoLine(primary, secondary, secondaryFirst, promScale, subScale, MathF.Round(centeredOffsetY), pad);
            }
        }

        // Stage 3: Anti-ellipsis UAX #14/#29 line wrapping when even the lowest scale rung overflows width.
        var floorRung = FishTwoLineLadder[^1];
        StructuredTextComposition floorBase = CreateFishTwoLine(
            primary, secondary, secondaryFirst, floorRung.PromScale, floorRung.SubScale, 0f, floorRung.InterLinePad);
        StructuredTextComposition wrapped = CompositionLayout.WrapTwoRoleCompositionToWidth(
            floorBase,
            maxWidth,
            c => new Vector2(measureFn(c).Width, 24f));
        (float wrapWidth, float wrapTop, float wrapBot) = measureFn(wrapped);
        if (wrapWidth > maxWidth || wrapBot - wrapTop > FishPopupMaxInkHeight)
            return null;
        float wrapOffsetY = ClampPopupOffsetY(wrapTop, wrapBot, -16f, 2f, -24f);
        return new StructuredTextComposition(wrapped.FullText, wrapped.Spans)
        {
            DrawOffsetY = wrapOffsetY,
            InterLinePadOverride = floorRung.InterLinePad,
            PrimaryScaleFactor = floorBase.PrimaryScaleFactor,
            SecondaryScaleFactor = floorBase.SecondaryScaleFactor,
            UseTightOpticalStack = true,
            CenterLinesHorizontally = true,
            SwapRoleProminence = secondaryFirst,
            HonorSecondaryFontSizeOnSmallSurface = true,
            MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier
        };
    }

    private static StructuredTextComposition CreateFishTwoLine(
        string primary,
        string secondary,
        bool secondaryFirst,
        float prominentScale,
        float subordinateScale,
        float drawOffsetY,
        float interLinePad)
    {
        StructuredTextComposition baseComp = StructuredTextComposition.CreateTwoLine(primary, secondary, secondaryFirst);

        return new StructuredTextComposition(baseComp.FullText, baseComp.Spans)
        {
            DrawOffsetY = drawOffsetY,
            InterLinePadOverride = interLinePad,
            PrimaryScaleFactor = secondaryFirst ? subordinateScale : prominentScale,
            SecondaryScaleFactor = secondaryFirst ? prominentScale : subordinateScale,
            UseTightOpticalStack = true,
            CenterLinesHorizontally = true,
            SwapRoleProminence = secondaryFirst,
            HonorSecondaryFontSizeOnSmallSurface = true,
            MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier
        };
    }

    private static float ClampPopupOffsetY(float vTop, float vBot, float minClamp, float maxClamp, float minBottomFloor = float.NegativeInfinity)
    {
        float offsetY = Math.Clamp(MathF.Round(FishPopupTargetCenterY - ((vTop + vBot) * 0.5f)), minClamp, maxClamp);
        if (vBot + offsetY > FishPopupSafeMaxBottomY)
            offsetY = MathF.Max(minBottomFloor, offsetY - ((vBot + offsetY) - FishPopupSafeMaxBottomY));
        if (vTop + offsetY < FishPopupSafeMinTopY)
            offsetY += FishPopupSafeMinTopY - (vTop + offsetY);
        return offsetY;
    }
}
