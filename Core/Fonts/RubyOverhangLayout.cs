using Microsoft.Xna.Framework;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// 1D horizontal True Ruby Overhang placement, optical scale resolution, box-edge clamping,
/// and local cluster collision resolution for annotated base lines.
/// </summary>
internal static class RubyOverhangLayout
{
    internal sealed class PlacedRubyItem
    {
        public float BaseInkLeftX { get; }
        public float BaseInkRightX { get; }
        public List<FontTextRun> Runs { get; }
        public float Width { get; private set; }
        public float RubyInkLeft { get; private set; }
        public float RubyInkRight { get; private set; }

        public PlacedRubyItem(
            float baseInkLeftX,
            float baseInkRightX,
            List<FontTextRun> runs,
            float width,
            float rubyInkLeft,
            float rubyInkRight)
        {
            BaseInkLeftX = baseInkLeftX;
            BaseInkRightX = baseInkRightX;
            Runs = runs;
            Width = width;
            RubyInkLeft = rubyInkLeft;
            RubyInkRight = rubyInkRight;
        }

        public float BaseCenterX => (BaseInkLeftX + BaseInkRightX) * 0.5f;

        public float RubyInkCenterOffset => (RubyInkLeft + RubyInkRight) * 0.5f;

        public void ScaleInPlace(float factor)
        {
            if (factor >= 0.999f || factor <= 0f)
                return;

            for (int i = 0; i < Runs.Count; i++)
            {
                FontTextRun r = Runs[i];
                Runs[i] = r with
                {
                    Offset = new Vector2(r.Offset.X * factor, r.Offset.Y * factor),
                    Size = r.Size * factor,
                    ScaleMultiplier = r.ScaleMultiplier * factor
                };
            }

            Width *= factor;
            RubyInkLeft *= factor;
            RubyInkRight *= factor;
        }
    }

    internal static float ResolveRubyScale(
        SecondaryFontSizeMode rubySizeMode,
        IBilingualFontHandle baseRefHandle,
        float baseRefScale,
        IBilingualFontHandle rubyHandle,
        float fitScale)
    {
        float baseVisualH = baseRefHandle.OpticalMetrics.EffectiveBodyHeight * baseRefScale;
        float rubyVisualH = rubyHandle.OpticalMetrics.EffectiveBodyHeight;
        float baseScale = 1f;

        if (baseVisualH > 0.5f && rubyVisualH > 0.5f)
        {
            switch (rubySizeMode)
            {
                case SecondaryFontSizeMode.Small:
                {
                    float ratio = rubyVisualH / baseVisualH;
                    baseScale = (ratio >= 0.55f && ratio <= 0.78f)
                        ? 1f
                        : Math.Clamp((baseVisualH * 0.72f) / rubyVisualH, 0.48f, 1.0f);
                    break;
                }
                case SecondaryFontSizeMode.Large:
                {
                    float ratio = rubyVisualH / baseVisualH;
                    baseScale = (ratio >= 1.15f && ratio <= 1.24f)
                        ? 1f
                        : Math.Clamp((baseVisualH * 1.18f) / rubyVisualH, 0.65f, 1.38f);
                    break;
                }
                default:
                {
                    float raw = baseVisualH / rubyVisualH;
                    baseScale = MathF.Abs(raw - 1f) <= 0.06f
                        ? 1f
                        : Math.Clamp(raw, 0.55f, 1.28f);
                    break;
                }
            }
        }
        else if (rubySizeMode == SecondaryFontSizeMode.Large)
        {
            baseScale = 1.18f;
        }

        return Math.Clamp(baseScale * fitScale, 0.35f, 1.38f);
    }

    internal static (float InkLeft, float InkRight) MeasureRunsHorizontalInkBounds(List<FontTextRun> runs, float totalWidth)
    {
        if (runs.Count == 0 || totalWidth <= 0f)
            return (0f, totalWidth);

        float minInk = float.MaxValue;
        float maxInk = float.MinValue;
        for (int i = 0; i < runs.Count; i++)
        {
            FontTextRun r = runs[i];
            (float relL, float relR) = r.Handle.MeasureHorizontalInkBounds(r.Text);
            if (relR > relL)
            {
                float absL = r.Offset.X + (relL * r.ScaleMultiplier);
                float absR = r.Offset.X + (relR * r.ScaleMultiplier);
                if (absL < minInk) minInk = absL;
                if (absR > maxInk) maxInk = absR;
            }
        }

        return minInk < maxInk ? (minInk, maxInk) : (0f, totalWidth);
    }

    internal static float[] PlaceAndResolveRubyLineCollisions(
        List<PlacedRubyItem> rubyItems,
        float maxRight,
        float minRubyGap)
    {
        int count = rubyItems.Count;
        if (count == 0)
            return Array.Empty<float>();

        bool hasBoxBound = !float.IsPositiveInfinity(maxRight) && maxRight > 0f;
        bool hasMultiWordRuby = false;
        if (hasBoxBound && count >= 2)
        {
            for (int i = 0; i < count; i++)
            {
                for (int r = 0; r < rubyItems[i].Runs.Count; r++)
                {
                    if (rubyItems[i].Runs[r].Text.IndexOf(' ') >= 0)
                    {
                        hasMultiWordRuby = true;
                        break;
                    }
                }
                if (hasMultiWordRuby)
                    break;
            }
        }
        if (hasMultiWordRuby)
            minRubyGap = MathF.Max(minRubyGap, 18f);

        // 1. Clamp any single oversized ruby that exceeds the entire box width by locally scaling only that ruby.
        if (hasBoxBound)
        {
            for (int i = 0; i < count; i++)
            {
                if (rubyItems[i].Width > maxRight)
                    rubyItems[i].ScaleInPlace(Math.Clamp(maxRight / rubyItems[i].Width, 0.35f, 1f));
            }
        }

        // 2. If multiple rubies' combined width + gaps exceed the whole box width, scale them down proportionally first.
        if (hasBoxBound && count >= 2)
        {
            float sumW = 0f;
            for (int i = 0; i < count; i++)
                sumW += rubyItems[i].Width;
            float totalGap = (count - 1) * minRubyGap;
            if (sumW + totalGap > maxRight)
            {
                float avail = MathF.Max(16f, maxRight - totalGap);
                float lineFactor = Math.Clamp(avail / sumW, 0.35f, 1f);
                for (int i = 0; i < count; i++)
                    rubyItems[i].ScaleInPlace(lineFactor);
            }
        }

        var starts = new float[count];
        ComputeCenteredClampedStarts(rubyItems, starts, maxRight);
        if (count < 2)
            return starts;

        NudgeRubyStartsWithinEnvelope(rubyItems, starts, maxRight, minRubyGap, limitDriftToBase: hasBoxBound);

        // 3. Local collision fallback: if any contiguous cluster still overlaps (because shifting further would
        //    push rubies off their base words or out of [0, maxRight]), downscale only the colliding cluster.
        for (int pass = 0; pass < 3; pass++)
        {
            int cStart = -1;
            int cEnd = -1;
            for (int i = 1; i < count; i++)
            {
                if (starts[i] < starts[i - 1] + rubyItems[i - 1].Width + minRubyGap - 0.1f)
                {
                    if (cStart < 0) cStart = i - 1;
                    cEnd = i;
                }
                else if (cStart >= 0)
                {
                    break;
                }
            }

            if (cStart < 0)
                break;

            float leftLimit = cStart > 0
                ? starts[cStart - 1] + rubyItems[cStart - 1].Width + minRubyGap
                : (hasBoxBound ? GetMinAnchoredStart(rubyItems[cStart], maxRight) : 0f);
            float rightLimit = cEnd + 1 < count
                ? starts[cEnd + 1] - minRubyGap
                : (hasBoxBound ? GetMaxAnchoredEnd(rubyItems[cEnd], maxRight) : maxRight);

            if (!float.IsFinite(rightLimit) || rightLimit <= leftLimit)
                rightLimit = hasBoxBound ? maxRight : leftLimit + 200f;

            float clusterGaps = (cEnd - cStart) * minRubyGap;
            float availClusterWidth = MathF.Max(16f, rightLimit - leftLimit - clusterGaps);
            float clusterSumW = 0f;
            for (int k = cStart; k <= cEnd; k++)
                clusterSumW += rubyItems[k].Width;

            float clusterScale = clusterSumW > availClusterWidth
                ? Math.Clamp(availClusterWidth / clusterSumW, 0.38f, 0.94f)
                : 0.90f;

            for (int k = cStart; k <= cEnd; k++)
                rubyItems[k].ScaleInPlace(clusterScale);

            ComputeCenteredClampedStarts(rubyItems, starts, maxRight);
            NudgeRubyStartsWithinEnvelope(rubyItems, starts, maxRight, minRubyGap, limitDriftToBase: false);
        }

        return starts;
    }

    private static void ComputeCenteredClampedStarts(List<PlacedRubyItem> rubyItems, float[] starts, float maxRight)
    {
        bool hasBoxBound = !float.IsPositiveInfinity(maxRight);
        for (int i = 0; i < rubyItems.Count; i++)
        {
            PlacedRubyItem item = rubyItems[i];
            float startX = MathF.Round(item.BaseCenterX - item.RubyInkCenterOffset);
            if (startX < 0f)
                startX = 0f;
            if (hasBoxBound && startX + item.Width > maxRight)
                startX = MathF.Max(0f, maxRight - item.Width);
            starts[i] = startX;
        }
    }

    private static float GetMinAnchoredStart(PlacedRubyItem item, float maxRight)
    {
        float maxDrift = MathF.Max(40f, item.Width * 0.65f);
        float minByAnchor = item.BaseCenterX - item.Width + 4f - (maxDrift * 0.25f);
        return Math.Clamp(MathF.Min(item.BaseInkLeftX - maxDrift, minByAnchor), 0f, MathF.Max(0f, maxRight - item.Width));
    }

    private static float GetMaxAnchoredEnd(PlacedRubyItem item, float maxRight)
    {
        float maxDrift = MathF.Max(40f, item.Width * 0.65f);
        float maxByAnchor = item.BaseCenterX + item.Width - 4f + (maxDrift * 0.25f);
        return Math.Clamp(MathF.Max(item.BaseInkRightX + maxDrift, maxByAnchor), item.Width, maxRight);
    }

    private static void NudgeRubyStartsWithinEnvelope(
        List<PlacedRubyItem> rubyItems,
        float[] starts,
        float maxRight,
        float minRubyGap,
        bool limitDriftToBase)
    {
        int rubyCount = rubyItems.Count;
        bool hasBoxBound = !float.IsPositiveInfinity(maxRight);
        var minStart = new float[rubyCount];
        minStart[0] = limitDriftToBase && hasBoxBound ? GetMinAnchoredStart(rubyItems[0], maxRight) : 0f;
        for (int i = 1; i < rubyCount; i++)
        {
            float floor = minStart[i - 1] + rubyItems[i - 1].Width + minRubyGap;
            float anchorFloor = limitDriftToBase && hasBoxBound ? GetMinAnchoredStart(rubyItems[i], maxRight) : 0f;
            minStart[i] = MathF.Max(floor, anchorFloor);
        }

        for (int i = 1; i < rubyCount; i++)
        {
            float prevEnd = starts[i - 1] + rubyItems[i - 1].Width + minRubyGap;
            if (starts[i] < prevEnd)
            {
                float overlap = prevEnd - starts[i];
                float prevFloor = i >= 2
                    ? MathF.Max(minStart[i - 1], starts[i - 2] + rubyItems[i - 2].Width + minRubyGap)
                    : minStart[0];
                float leftSlack = MathF.Max(0f, starts[i - 1] - prevFloor);
                float shiftLeft = MathF.Min(leftSlack, MathF.Ceiling(overlap * 0.5f));
                starts[i - 1] -= shiftLeft;
                starts[i] += overlap - shiftLeft;

                if (limitDriftToBase && hasBoxBound)
                {
                    float maxAnchoredStart = MathF.Max(0f, GetMaxAnchoredEnd(rubyItems[i], maxRight) - rubyItems[i].Width);
                    if (starts[i] > maxAnchoredStart)
                        starts[i] = maxAnchoredStart;
                }
            }
        }

        if (hasBoxBound && starts[rubyCount - 1] + rubyItems[rubyCount - 1].Width > maxRight)
        {
            float limitRight = maxRight;
            for (int i = rubyCount - 1; i >= 0; i--)
            {
                if (starts[i] + rubyItems[i].Width > limitRight)
                    starts[i] = MathF.Max(minStart[i], limitRight - rubyItems[i].Width);
                limitRight = starts[i] - minRubyGap;
            }
        }
    }
}
