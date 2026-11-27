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

        bool prev = IsMeasuring.Value;
        IsMeasuring.Value = true;
        try
        {
            IBilingualFontHandle primary = manager.GetPrimaryHandle(font);
            IBilingualFontHandle? secondary = manager.GetSecondaryHandle(font);
            TextRunPlan? plan = BilingualRunPlanner.Plan(text, primary, secondary, ResolveSecondaryScale(manager));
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
        if (text == null || text.Length == 0)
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

        TextRunPlan? plan;
        bool prevMeasure = IsMeasuring.Value;
        IsMeasuring.Value = true;
        try
        {
            IBilingualFontHandle primary = manager.GetPrimaryHandle(font);
            IBilingualFontHandle? secondary = manager.GetSecondaryHandle(font);
            plan = BilingualRunPlanner.Plan(text, primary, secondary, ResolveSecondaryScale(manager));
        }
        finally
        {
            IsMeasuring.Value = prevMeasure;
        }

        if (plan == null)
            return false;

        Vector2 baseScale = scale ?? Vector2.One;
        IsRendering.Value = true;
        try
        {
            foreach (FontTextRun run in plan.Runs)
            {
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
            IsRendering.Value = false;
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
        if (text == null || text.Length == 0)
            return false;
        return TryDrawString(spriteBatch, font, text.ToString(), position, color, rotation, origin, scale, effects, layerDepth);
    }

    private static float ResolveSecondaryScale(BilingualFontManager manager) =>
        manager.SecondaryFontSize == SecondaryFontSizeMode.Small ? 1f : 1f;
}
