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
    private static Action<string, string, string, float, float, float, float, int, bool>? _renderTelemetryObserver;

    public static IDisposable SubscribeRenderTelemetry(
        Action<string, string, string, float, float, float, float, int, bool> observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        _renderTelemetryObserver = observer;
        return new TelemetrySubscription(observer);
    }

    private sealed class TelemetrySubscription : IDisposable
    {
        private Action<string, string, string, float, float, float, float, int, bool>? _observer;

        public TelemetrySubscription(Action<string, string, string, float, float, float, float, int, bool> observer)
        {
            _observer = observer;
        }

        public void Dispose()
        {
            Action<string, string, string, float, float, float, float, int, bool>? obs = Interlocked.Exchange(ref _observer, null);
            if (obs != null)
                Interlocked.CompareExchange(ref _renderTelemetryObserver, null, obs);
        }
    }

    internal static void EmitTelemetryForTest(
        string phase,
        string text,
        TextRunPlan plan,
        IBilingualFontHandle primary,
        IBilingualFontHandle? secondary,
        IBilingualFontHandle? rubySecondary,
        Vector2 scale,
        Vector2 position) =>
        EmitTelemetry(phase, text, plan, primary, secondary, rubySecondary, scale, position);

    private static void EmitTelemetry(
        string phase,
        string text,
        TextRunPlan plan,
        IBilingualFontHandle primary,
        IBilingualFontHandle? secondary,
        IBilingualFontHandle? rubySecondary,
        Vector2 scale,
        Vector2 position)
    {
        Action<string, string, string, float, float, float, float, int, bool>? obs = Volatile.Read(ref _renderTelemetryObserver);
        if (obs == null || plan == null)
            return;

        bool usedSecondary = false;
        IBilingualFontHandle? observedHandle = primary;
        for (int i = 0; i < plan.Runs.Count; i++)
        {
            IBilingualFontHandle h = plan.Runs[i].Handle;
            if ((secondary != null && ReferenceEquals(h, secondary)) ||
                (rubySecondary != null && ReferenceEquals(h, rubySecondary)))
            {
                usedSecondary = true;
                observedHandle = h;
                break;
            }
        }

        string backend = observedHandle switch
        {
            TrueTypeFontHandle => "TrueType",
            BmFontDiskHandle => "BmFont",
            XnbSpriteFontHandle => "XNB",
            _ => observedHandle?.GetType().Name ?? "Unknown"
        };

        try
        {
            obs(
                phase,
                text,
                backend,
                plan.TotalSize.X * scale.X,
                plan.TotalSize.Y * scale.Y,
                position.X,
                position.Y,
                plan.LineCount,
                usedSecondary);
        }
        catch
        {
            // Never let a diagnostic observer interfere with rendering.
        }
    }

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
                out IBilingualFontHandle? primarySubordinate,
                out float primarySubordinateScale,
                out IBilingualFontHandle? rubyPrimary,
                out IBilingualFontHandle? rubySecondary,
                out SecondaryFontSizeMode rubySizeMode);
            TextRunPlan? plan = BilingualRunPlanner.Plan(
                text,
                primary,
                secondary,
                secondaryScale,
                rubyPrimary,
                rubySecondary,
                rubySizeMode,
                primarySubordinate,
                primarySubordinateScale);
            if (plan == null)
                return false;

            size = plan.TotalSize;
            EmitTelemetry("measure", text, plan, primary, secondary, rubySecondary, Vector2.One, Vector2.Zero);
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
        IBilingualFontHandle? primary = null;
        IBilingualFontHandle? secondary = null;
        IBilingualFontHandle? rubySecondary = null;
        bool prevMeasure = IsMeasuring.Value;
        IsMeasuring.Value = true;
        try
        {
            BilingualStringTracker.ResolveEffectiveText(text, out StructuredTextComposition? resolvedComp);
            ResolveHandlesForComposition(
                manager,
                font,
                resolvedComp,
                out primary,
                out secondary,
                out float secondaryScale,
                out IBilingualFontHandle? primarySubordinate,
                out float primarySubordinateScale,
                out IBilingualFontHandle? rubyPrimary,
                out rubySecondary,
                out SecondaryFontSizeMode rubySizeMode);
            plan = BilingualRunPlanner.Plan(
                text,
                primary,
                secondary,
                secondaryScale,
                rubyPrimary,
                rubySecondary,
                rubySizeMode,
                primarySubordinate,
                primarySubordinateScale);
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
            if (primary != null)
                EmitTelemetry("draw", text, plan, primary, secondary, rubySecondary, baseScale, position);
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
        out SecondaryFontSizeMode rubySizeMode) =>
        ResolveHandlesForComposition(
            manager,
            font,
            comp,
            out primary,
            out secondary,
            out secondaryScale,
            out _,
            out _,
            out rubyPrimary,
            out rubySecondary,
            out rubySizeMode);

    internal static void ResolveHandlesForComposition(
        BilingualFontManager manager,
        SpriteFont font,
        StructuredTextComposition? comp,
        out IBilingualFontHandle primary,
        out IBilingualFontHandle? secondary,
        out float secondaryScale,
        out IBilingualFontHandle? primarySubordinate,
        out float primarySubordinateScale,
        out IBilingualFontHandle? rubyPrimary,
        out IBilingualFontHandle? rubySecondary,
        out SecondaryFontSizeMode rubySizeMode)
    {
        primary = manager.GetPrimaryHandle(font);
        bool forceDialogue = comp?.UseExplicitDialogueSecondary == true;
        bool honorSmallSize = !forceDialogue && comp?.HonorSecondaryFontSizeOnSmallSurface == true && !BilingualFontManager.IsDialogueFont(font);
        bool isDialogue = forceDialogue || BilingualFontManager.IsDialogueFont(font);
        SecondaryFontSizeMode effectiveSecondaryMode = forceDialogue
            ? SecondaryFontSizeMode.MatchPrimary
            : manager.SecondaryFontSize;

        bool capSubordinateToMatchPrimary =
            comp?.IsInlineSubordinate == true ||
            (comp?.MaxSubordinateScaleMultiplier is > 0f and <= 1.02f);

        SecondaryFontSizeMode subordinateSizeMode =
            capSubordinateToMatchPrimary && effectiveSecondaryMode == SecondaryFontSizeMode.Large
                ? SecondaryFontSizeMode.MatchPrimary
                : effectiveSecondaryMode;

        if (comp?.SwapRoleProminence == true)
        {
            // Swapped prominence: secondary language is promoted to Main size tier,
            // while subordinate primary spans take the configured SecondaryFontSize tier (capped at MatchPrimary).
            // Font handles stay strictly anchored to their respective languages.
            Core.Sources.FontRoleKind prominentSecRole = isDialogue
                ? Core.Sources.FontRoleKind.DialogueFont
                : Core.Sources.FontRoleKind.SmallFont;
            secondary = manager.GetSecondaryHandleForRole(prominentSecRole, font)
                ?? (!isDialogue ? manager.GetSecondaryHandleForRole(Core.Sources.FontRoleKind.DialogueFont, font) : null);
            secondaryScale = isDialogue
                ? ResolveSecondaryScale(
                    SecondaryFontSizeMode.MatchPrimary,
                    primary,
                    secondary,
                    isDialogue: true,
                    allowTtfOpticalMatch: true)
                : ResolveSmallSurfaceOpticalScale(SecondaryFontSizeMode.MatchPrimary, primary, secondary, allowLarge: false);

            SecondaryFontSizeMode swappedSubMode = subordinateSizeMode == SecondaryFontSizeMode.Large
                ? SecondaryFontSizeMode.MatchPrimary
                : subordinateSizeMode;

            if (isDialogue && swappedSubMode == SecondaryFontSizeMode.Small)
                primarySubordinate = manager.GetPrimarySmallHandle() ?? primary;
            else
                primarySubordinate = primary;

            primarySubordinateScale = isDialogue
                ? ResolveSecondaryScale(
                    swappedSubMode,
                    primary,
                    primarySubordinate,
                    isDialogue: true,
                    allowTtfOpticalMatch: true)
                : ResolveSmallSurfaceOpticalScale(swappedSubMode, primary, primarySubordinate, allowLarge: false);
        }
        else
        {
            primarySubordinate = null;
            primarySubordinateScale = 1f;
            secondary = forceDialogue
                ? manager.GetSecondaryHandleForRole(Core.Sources.FontRoleKind.DialogueFont, font)
                : (isDialogue && subordinateSizeMode == SecondaryFontSizeMode.Small
                    ? manager.GetSecondarySmallHandle(font)
                    : (isDialogue
                        ? manager.GetSecondaryHandleForRole(Core.Sources.FontRoleKind.DialogueFont, font)
                        : (manager.GetSecondaryHandle(font) ?? manager.GetSecondaryHandleForRole(Core.Sources.FontRoleKind.DialogueFont, font))));

            secondaryScale = isDialogue
                ? ResolveSecondaryScale(
                    subordinateSizeMode,
                    primary,
                    secondary,
                    isDialogue: true,
                    allowTtfOpticalMatch: true)
                : ResolveSmallSurfaceOpticalScale(subordinateSizeMode, primary, secondary, allowLarge: honorSmallSize);
        }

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

    internal static float ResolveSmallSurfaceOpticalScale(
        SecondaryFontSizeMode mode,
        IBilingualFontHandle primary,
        IBilingualFontHandle? secondary,
        bool allowLarge = false)
    {
        if (secondary == null)
            return 1f;

        float pH = primary.OpticalMetrics.EffectiveBodyHeight;
        float sH = secondary.OpticalMetrics.EffectiveBodyHeight;
        if (pH <= 0.5f || sH <= 0.5f)
            return mode == SecondaryFontSizeMode.Large && allowLarge ? 1.18f : 1f;

        if (mode == SecondaryFontSizeMode.Small)
        {
            float ratio = sH / pH;
            if (ratio >= 0.78f && ratio <= 0.88f)
                return 1f;
            return Math.Clamp((pH * 0.84f) / sH, 0.45f, 1.00f);
        }

        if (mode == SecondaryFontSizeMode.Large && allowLarge)
        {
            float ratio = sH / pH;
            if (ratio >= 1.14f && ratio <= 1.24f)
                return 1f;
            return Math.Clamp((pH * 1.18f) / sH, 0.55f, 1.32f);
        }

        float raw = pH / sH;
        if (MathF.Abs(raw - 1f) <= 0.05f)
            return 1f;
        return Math.Clamp(raw, 0.45f, 1.28f);
    }

    internal static float ResolveSecondaryScale(
        SecondaryFontSizeMode mode,
        IBilingualFontHandle primary,
        IBilingualFontHandle? secondary,
        bool isDialogue,
        bool allowTtfOpticalMatch = false)
    {
        if (!isDialogue || secondary == null)
            return 1f;

        float pH = primary.OpticalMetrics.EffectiveBodyHeight;
        float sH = secondary.OpticalMetrics.EffectiveBodyHeight;
        if (pH <= 0.5f || sH <= 0.5f)
            return mode == SecondaryFontSizeMode.Large ? 1.20f : 1f;

        switch (mode)
        {
            case SecondaryFontSizeMode.Small:
            {
                float ratio = sH / pH;
                if (ratio >= 0.68f && ratio <= 0.86f)
                    return 1f;
                return Math.Clamp((pH * 0.78f) / sH, 0.50f, 1.0f);
            }
            case SecondaryFontSizeMode.MatchPrimary:
            {
                float raw = pH / sH;
                if (MathF.Abs(raw - 1f) <= 0.06f)
                    return 1f;
                return Math.Clamp(raw, 0.55f, 1.28f);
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
