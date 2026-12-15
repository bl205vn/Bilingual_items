using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley.BellsAndWhistles;

namespace BilingualItems.Patches;

/// <summary>
/// Global dispatcher hook on <see cref="SpriteText.drawString"/> routing registered
/// menu row/header/letter interceptions via <see cref="Core.Fonts.SpriteTextInterceptContext"/>
/// and museum plaque headers via <see cref="MuseumPlaquePatch"/>.
/// </summary>
/// <remarks>
/// Scope bridge consumer: dispatches thread-local entries registered by a menu patch <c>Prefix</c>
/// (<see cref="Core.Fonts.SpriteTextInterceptContext"/> or <see cref="MuseumPlaquePatch.ActivePlaque"/>)
/// and returns <c>false</c> to skip vanilla <see cref="SpriteText.drawString"/> only when a bilingual replacement is drawn.
/// </remarks>
public static class SpriteTextPatch
{
    public static IReadOnlyList<PatchTargetDescriptor> BuildDescriptors() => new PatchTargetDescriptor[]
    {
        new("SpriteText.drawString", typeof(SpriteText), nameof(SpriteText.drawString),
            new[]
            {
                typeof(SpriteBatch), typeof(string), typeof(int), typeof(int), typeof(int),
                typeof(int), typeof(int), typeof(float), typeof(float), typeof(bool),
                typeof(int), typeof(string), typeof(Color?), typeof(SpriteText.ScrollTextAlignment)
            },
            typeof(SpriteTextDrawStringPatch), HasPrefix: true, HasPostfix: false, HasFinalizer: false)
    };

    public static class SpriteTextDrawStringPatch
    {
        public static bool Prefix(
            SpriteBatch b,
            string s,
            int x,
            int y,
            int characterPosition,
            int width,
            int height,
            float alpha,
            float layerDepth,
            bool junimoText,
            int drawBGScroll,
            string placeHolderScrollWidthText,
            Color? color,
            SpriteText.ScrollTextAlignment scroll_text_alignment)
        {
            if (Core.Fonts.SpriteTextInterceptContext.TryIntercept(b, s, x, y, alpha, layerDepth, color))
                return false;

            if (MuseumPlaquePatch.TryDrawActivePlaque(
                    b,
                    s,
                    x,
                    y,
                    characterPosition,
                    width,
                    height,
                    alpha,
                    layerDepth,
                    junimoText,
                    drawBGScroll,
                    placeHolderScrollWidthText,
                    color,
                    scroll_text_alignment))
            {
                return false;
            }

            return true;
        }
    }
}
