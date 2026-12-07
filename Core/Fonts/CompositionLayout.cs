using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace BilingualItems.Core.Fonts;

internal static class CompositionLayout
{
    internal static StructuredTextComposition WrapTwoRoleCompositionToWidth(
        StructuredTextComposition source,
        float maxWidth,
        Func<StructuredTextComposition, Vector2> measureFn)
    {
        return TextLayoutWrapHelper.WrapTwoRoleLines(
            source,
            maxWidth,
            (slice, role, isSub) =>
            {
                var probe = new StructuredTextComposition(
                    slice,
                    new[] { new RoleSpan(0, slice.Length, role, isSub) })
                {
                    PrimaryScaleFactor = source.PrimaryScaleFactor,
                    SecondaryScaleFactor = source.SecondaryScaleFactor,
                    SwapRoleProminence = source.SwapRoleProminence,
                    UseExplicitDialogueSecondary = source.UseExplicitDialogueSecondary,
                    HonorSecondaryFontSizeOnSmallSurface = source.HonorSecondaryFontSizeOnSmallSurface,
                    IsInlineSubordinate = source.IsInlineSubordinate,
                    MaxSubordinateScaleMultiplier = source.MaxSubordinateScaleMultiplier
                };
                return measureFn(probe).X;
            });
    }

    internal static Vector2 MeasureCompositionSize(SpriteFont? font, StructuredTextComposition composition, float fallbackCharWidth) =>
        MeasureCompositionCore(font, composition, fallbackCharWidth, useVisualHeight: false);

    internal static Vector2 MeasureCompositionVisualSize(SpriteFont? font, StructuredTextComposition composition, float fallbackCharWidth) =>
        MeasureCompositionCore(font, composition, fallbackCharWidth, useVisualHeight: true);

    internal static (float Width, float VisualTop, float VisualBottom) MeasureCompositionInkBounds(
        SpriteFont? font,
        StructuredTextComposition composition,
        float fallbackCharWidth,
        SecondaryFontSizeMode? sizeOverride = null)
    {
        BilingualFontManager? manager = BilingualFontManager.Instance;
        manager?.FlushPendingInvalidationIfSafe();

        bool prevMeasure = BilingualFontRenderer.IsMeasuringActive;
        BilingualFontRenderer.IsMeasuringActive = true;
        try
        {
            if (manager != null && font != null)
            {
                var fonts = BilingualFontRenderer.SelectCompositionFonts(manager, font, composition, sizeOverride);
                TextRunPlan? plan = BilingualRunPlanner.GetOrBuildPlan(composition.FullText, composition, fonts);
                if (plan != null)
                {
                    float bottom = plan.ShiftedVisualBottom > 0f || plan.ShiftedVisualTop != 0f
                        ? plan.ShiftedVisualBottom
                        : (plan.VisualHeight > 0f ? plan.VisualHeight : plan.TotalSize.Y);
                    return (plan.TotalSize.X, plan.ShiftedVisualTop, bottom);
                }

                Vector2 fallback = fonts.Primary.MeasureString(composition.FullText);
                return (fallback.X, fonts.Primary.OpticalMetrics.CapTop, fallback.Y);
            }

            if (font != null)
            {
                Vector2 sz = font.MeasureString(composition.FullText);
                return (sz.X, 0f, sz.Y);
            }

            string[] lines = composition.FullText.Split('\n');
            float maxW = 0f;
            foreach (string l in lines)
            {
                float w = l.Length * fallbackCharWidth;
                if (w > maxW) maxW = w;
            }
            return (maxW, 0f, lines.Length * fallbackCharWidth * 2f);
        }
        finally
        {
            BilingualFontRenderer.IsMeasuringActive = prevMeasure;
        }
    }

    private static Vector2 MeasureCompositionCore(
        SpriteFont? font,
        StructuredTextComposition composition,
        float fallbackCharWidth,
        bool useVisualHeight)
    {
        BilingualFontManager? manager = BilingualFontManager.Instance;
        manager?.FlushPendingInvalidationIfSafe();

        bool prevMeasure = BilingualFontRenderer.IsMeasuringActive;
        BilingualFontRenderer.IsMeasuringActive = true;
        try
        {
            if (manager != null && font != null)
            {
                var fonts = BilingualFontRenderer.SelectCompositionFonts(manager, font, composition);
                TextRunPlan? plan = BilingualRunPlanner.GetOrBuildPlan(composition.FullText, composition, fonts);
                if (plan != null)
                {
                    float h = useVisualHeight && plan.VisualHeight > 0f ? plan.VisualHeight : plan.TotalSize.Y;
                    return new Vector2(plan.TotalSize.X, h);
                }

                return fonts.Primary.MeasureString(composition.FullText);
            }

            if (font != null)
                return font.MeasureString(composition.FullText);

            return new Vector2(composition.FullText.Length * fallbackCharWidth, fallbackCharWidth * 2f);
        }
        finally
        {
            BilingualFontRenderer.IsMeasuringActive = prevMeasure;
        }
    }
}
