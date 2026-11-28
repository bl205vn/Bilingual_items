using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Thread-local recursion-guarded coordinator for scoped measurement and drawing across
/// XNB, BMFont, and TrueType secondary font backends.
/// </summary>
public static class BilingualFontRenderer
{
    private static readonly ThreadLocal<bool> IsRendering = new(() => false);
    private static readonly ThreadLocal<bool> IsMeasuring = new(() => false);

    public static bool IsRenderingActive
    {
        get => IsRendering.Value;
        set => IsRendering.Value = value;
    }

    public static bool IsMeasuringActive
    {
        get => IsMeasuring.Value;
        set => IsMeasuring.Value = value;
    }

    public static bool TryMeasureString(SpriteFont font, string? text, out Vector2 size)
    {
        size = Vector2.Zero;
        if (!BilingualRenderScope.IsActive || IsMeasuring.Value || string.IsNullOrEmpty(text) || font == null)
            return false;

        BilingualFontManager? manager = BilingualFontManager.Instance;
        if (manager == null)
            return false;

        manager.FlushPendingInvalidationIfSafe();

        bool prev = IsMeasuring.Value;
        IsMeasuring.Value = true;
        try
        {
            BilingualStringTracker.ResolveEffectiveText(text, out StructuredTextComposition? resolvedComp);
            ResolveHandlesForComposition(
                manager,
                font,
                resolvedComp,
                out IBilingualFontHandle primary,
                out IBilingualFontHandle? secondary,
                out float secondaryScale,
                out IBilingualFontHandle? rubyPrimary,
                out IBilingualFontHandle? rubySecondary,
                out SecondaryFontSizeMode rubySizeMode);
            TextRunPlan? plan = BilingualRunPlanner.Plan(text, primary, secondary, secondaryScale, rubyPrimary, rubySecondary, rubySizeMode);
            if (plan == null)
                return false;

            size = plan.TotalSize;
            return true;
        }
        finally
        {
            IsMeasuring.Value = prev;
        }
    }

    public static bool TryMeasureString(SpriteFont font, StringBuilder? text, out Vector2 size)
    {
        size = Vector2.Zero;
        if (!BilingualRenderScope.IsActive || IsMeasuring.Value || font == null || text == null || text.Length == 0)
            return false;
        return TryMeasureString(font, text.ToString(), out size);
    }

    public static bool TryDrawString(
        SpriteBatch spriteBatch,
        SpriteFont font,
        string? text,
        Vector2 position,
        Color color,
        float rotation = 0f,
        Vector2 origin = default,
        Vector2? scale = null,
        SpriteEffects effects = SpriteEffects.None,
        float layerDepth = 0f)
    {
        if (!BilingualRenderScope.IsActive || IsRendering.Value || spriteBatch == null || font == null || string.IsNullOrEmpty(text))
            return false;

        BilingualFontManager? manager = BilingualFontManager.Instance;
        if (manager == null)
            return false;

        manager.FlushPendingInvalidationIfSafe();

        TextRunPlan? plan;
        bool prevMeasure = IsMeasuring.Value;
        IsMeasuring.Value = true;
        try
        {
            BilingualStringTracker.ResolveEffectiveText(text, out StructuredTextComposition? resolvedComp);
            ResolveHandlesForComposition(
                manager,
                font,
                resolvedComp,
                out IBilingualFontHandle primary,
                out IBilingualFontHandle? secondary,
                out float secondaryScale,
                out IBilingualFontHandle? rubyPrimary,
                out IBilingualFontHandle? rubySecondary,
                out SecondaryFontSizeMode rubySizeMode);
            plan = BilingualRunPlanner.Plan(text, primary, secondary, secondaryScale, rubyPrimary, rubySecondary, rubySizeMode);
        }
        finally
        {
            IsMeasuring.Value = prevMeasure;
        }

        if (plan == null)
            return false;

        Vector2 baseScale = scale ?? Vector2.One;
        bool prevRender = IsRendering.Value;
        IsRendering.Value = true;
        try
        {
            IReadOnlyList<FontTextRun> runs = plan.Runs;
            for (int i = 0; i < runs.Count; i++)
            {
                FontTextRun run = runs[i];
                float offX = run.Offset.X;
                float offY = run.Offset.Y;
                if ((effects & SpriteEffects.FlipHorizontally) != 0)
                    offX = plan.TotalSize.X - run.Offset.X - run.Size.X;
                if ((effects & SpriteEffects.FlipVertically) != 0)
                    offY = plan.TotalSize.Y - run.Offset.Y - run.Size.Y;

                Vector2 runScale = baseScale * run.ScaleMultiplier;
                Vector2 runOrigin = (origin - new Vector2(offX, offY)) / run.ScaleMultiplier;
                run.Handle.DrawString(spriteBatch, run.Text, position, color, rotation, runOrigin, runScale, effects, layerDepth);
            }
            return true;
        }
        finally
        {
            IsRendering.Value = prevRender;
        }
    }

    public static bool TryDrawString(
        SpriteBatch spriteBatch,
        SpriteFont font,
        StringBuilder? text,
        Vector2 position,
        Color color,
        float rotation = 0f,
        Vector2 origin = default,
        Vector2? scale = null,
        SpriteEffects effects = SpriteEffects.None,
        float layerDepth = 0f)
    {
        if (!BilingualRenderScope.IsActive || IsRendering.Value || spriteBatch == null || font == null || text == null || text.Length == 0)
            return false;
        return TryDrawString(spriteBatch, font, text.ToString(), position, color, rotation, origin, scale, effects, layerDepth);
    }

    internal static void ResolveHandlesForComposition(
        BilingualFontManager manager,
        SpriteFont font,
        StructuredTextComposition? comp,
        out IBilingualFontHandle primary,
        out IBilingualFontHandle? secondary,
        out float secondaryScale,
        out IBilingualFontHandle? rubyPrimary,
        out IBilingualFontHandle? rubySecondary,
        out SecondaryFontSizeMode rubySizeMode)
    {
        primary = manager.GetPrimaryHandle(font);
        bool forceDialogue = comp?.UseExplicitDialogueSecondary == true;
        bool honorSmallSize = !forceDialogue && comp?.HonorSecondaryFontSizeOnSmallSurface == true;
        secondary = forceDialogue
            ? manager.GetSecondaryHandleForRole(Core.Sources.FontRoleKind.DialogueFont, font)
            : honorSmallSize && manager.SecondaryFontSize == SecondaryFontSizeMode.Large
                ? manager.GetSecondaryHandleForRole(Core.Sources.FontRoleKind.DialogueFont, font)
                : manager.GetSecondaryHandle(font);
        bool isDialogue = forceDialogue || honorSmallSize || BilingualFontManager.IsDialogueFont(font);
        SecondaryFontSizeMode effectiveSecondaryMode = forceDialogue
            ? SecondaryFontSizeMode.MatchPrimary
            : manager.SecondaryFontSize;
        secondaryScale = ResolveSecondaryScale(
            effectiveSecondaryMode,
            primary,
            secondary,
            isDialogue,
            allowTtfOpticalMatch: forceDialogue || honorSmallSize);

        if (comp?.RubyAnnotations is { Count: > 0 })
        {
            rubySizeMode = manager.SecondaryFontSize == SecondaryFontSizeMode.Small
                ? SecondaryFontSizeMode.Small
                : SecondaryFontSizeMode.MatchPrimary;

            if (rubySizeMode == SecondaryFontSizeMode.Small)
            {
                rubyPrimary = manager.GetPrimarySmallHandle() ?? primary;
                rubySecondary = manager.GetSecondarySmallHandle(font)
                    ?? manager.GetSecondaryHandleForRole(Core.Sources.FontRoleKind.DialogueFont, font);
            }
            else
            {
                rubyPrimary = primary;
                rubySecondary = manager.GetSecondaryHandleForRole(Core.Sources.FontRoleKind.DialogueFont, font);
            }
        }
        else
        {
            rubyPrimary = null;
            rubySecondary = null;
            rubySizeMode = SecondaryFontSizeMode.Small;
        }
    }

    internal static float ResolveSecondaryScale(
        SecondaryFontSizeMode mode,
        IBilingualFontHandle primary,
        IBilingualFontHandle? secondary,
        bool isDialogue,
        bool allowTtfOpticalMatch = false)
    {
        if (!isDialogue || secondary == null || (!allowTtfOpticalMatch && secondary is TrueTypeFontHandle))
            return 1f;

        float pH = primary.OpticalMetrics.VisualHeight;
        float sH = secondary.OpticalMetrics.VisualHeight;
        if (pH <= 0.5f || sH <= 0.5f)
            return mode == SecondaryFontSizeMode.Large ? 1.20f : 1f;

        switch (mode)
        {
            case SecondaryFontSizeMode.Small:
            {
                float ratio = sH / pH;
                if (ratio >= 0.68f && ratio <= 0.86f)
                    return 1f;
                return Math.Clamp((pH * 0.78f) / sH, 0.65f, 1.0f);
            }
            case SecondaryFontSizeMode.MatchPrimary:
            {
                float raw = pH / sH;
                if (MathF.Abs(raw - 1f) <= 0.06f)
                    return 1f;
                return Math.Clamp(raw, 0.72f, 1.28f);
            }
            case SecondaryFontSizeMode.Large:
            {
                float ratio = sH / pH;
                if (ratio >= 1.16f && ratio <= 1.28f)
                    return 1f;
                return Math.Clamp((pH * 1.22f) / sH, 0.72f, 1.35f);
            }
            default:
                return 1f;
        }
    }
}
