using System.Collections.Concurrent;
using BilingualItems.Core.Sources;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Loads XNB and BMFont assets declared by the selected language source
/// behind <see cref="IBilingualFontHandle"/>, with automatic cleanup on invalidation or disposal.
/// </summary>
public sealed class BilingualFontManager : IDisposable
{
    public static BilingualFontManager? Instance { get; set; }

    private readonly ISourceCatalog _catalog;
    private readonly Func<IServiceProvider?> _getServices;
    private readonly Action<string>? _onWarn;
    private readonly ConcurrentDictionary<(string Root, string Asset, int LineSpacingOverride), SpriteFont> _xnbFontCache = new();
    private readonly ConcurrentDictionary<string, ContentManager> _contentManagers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<SpriteFont, IBilingualFontHandle> _primaryWrapCache = new();
    private readonly ConcurrentDictionary<string, byte> _warned = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(SpriteFont Primary, bool IsDialogue), IBilingualFontHandle> _testOverrides = new();

    private SourceId _secondarySourceId;
    private SecondaryFontSizeMode _fontSizeMode;

    private readonly object _syncLock = new();
    private readonly int _gameThreadId = Environment.CurrentManagedThreadId;
    private volatile IBilingualFontHandle? _secondarySmallHandle;
    private volatile IBilingualFontHandle? _secondaryDialogueHandle;
    private volatile bool _attemptedSmall;
    private volatile bool _attemptedDialogue;
    private volatile int _generation;
    private volatile bool _pendingInvalidation;
    private volatile bool _disposed;

    public SecondaryFontSizeMode SecondaryFontSize => _fontSizeMode;
    public int Generation => _generation;
    public int FlushAndGetGeneration()
    {
        FlushPendingInvalidationIfSafe();
        return _generation;
    }

    public BilingualFontManager(
        ISourceCatalog catalog,
        Func<IServiceProvider?> getServices,
        SourceId secondarySourceId,
        SecondaryFontSizeMode fontSizeMode = SecondaryFontSizeMode.MatchPrimary,
        Action<string>? onWarn = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _getServices = getServices ?? (() => null);
        _secondarySourceId = secondarySourceId;
        _fontSizeMode = fontSizeMode;
        _onWarn = onWarn;
        _catalog.OnChanged += Invalidate;
        Instance = this;
    }

    public void Reconfigure(SourceId secondarySourceId, SecondaryFontSizeMode fontSizeMode)
    {
        _secondarySourceId = secondarySourceId;
        _fontSizeMode = fontSizeMode;
        Invalidate();
    }

    public void SetTestSecondaryHandle(SpriteFont primaryFont, IBilingualFontHandle handle)
    {
        bool isDialogue = IsDialogueFont(primaryFont);
        _testOverrides[(primaryFont, isDialogue)] = handle;
    }

    public IBilingualFontHandle GetPrimaryHandle(SpriteFont primaryFont) =>
        _primaryWrapCache.GetOrAdd(primaryFont, f => new XnbSpriteFontHandle(f));

    public IBilingualFontHandle? GetPrimarySmallHandle() =>
        Game1.smallFont != null ? GetPrimaryHandle(Game1.smallFont) : null;

    public IBilingualFontHandle? GetPrimaryDialogueHandle() =>
        Game1.dialogueFont != null ? GetPrimaryHandle(Game1.dialogueFont) : null;

    public IBilingualFontHandle? GetSecondarySmallHandle(SpriteFont? fallbackRef = null) =>
        GetSecondaryHandleForRole(FontRoleKind.SmallFont, fallbackRef ?? Game1.smallFont);

    public IBilingualFontHandle? GetSecondaryHandle(SpriteFont primaryFont)
    {
        if (_disposed || primaryFont == null)
            return null;

        FlushPendingInvalidationIfSafe();

        bool isDialogue = IsDialogueFont(primaryFont);
        if (_testOverrides.TryGetValue((primaryFont, isDialogue), out var testHandle))
            return testHandle;

        // For tooltip bold titles (isDialogue == true), honor SecondaryFontSizeMode so Small uses SmallFont
        // and MatchPrimary/Large use DialogueFont. For small-font surfaces, keep SmallFont so narrow slots don't blow up.
        FontRoleKind targetRole = (isDialogue && _fontSizeMode != SecondaryFontSizeMode.Small)
            ? FontRoleKind.DialogueFont
            : FontRoleKind.SmallFont;

        return GetSecondaryHandleForRole(targetRole, primaryFont);
    }

    public IBilingualFontHandle? GetSecondaryHandleForRole(FontRoleKind targetRole, SpriteFont? referencePrimary)
    {
        if (_disposed)
            return null;

        FlushPendingInvalidationIfSafe();

        bool isDialogue = targetRole == FontRoleKind.DialogueFont;
        if (referencePrimary != null && _testOverrides.TryGetValue((referencePrimary, isDialogue), out var testHandle))
            return testHandle;

        if (targetRole == FontRoleKind.DialogueFont)
        {
            if (_attemptedDialogue)
                return _secondaryDialogueHandle;
        }
        else
        {
            if (_attemptedSmall)
                return _secondarySmallHandle;
        }

        lock (_syncLock)
        {
            // Don't cache a failed first load before the game has initialized its fonts.
            if (referencePrimary == null && (isDialogue ? Game1.dialogueFont : Game1.smallFont) == null)
                return null;

            if (isDialogue)
            {
                if (_attemptedDialogue) return _secondaryDialogueHandle;
                _secondaryDialogueHandle = LoadSecondaryFont(FontRoleKind.DialogueFont);
                _attemptedDialogue = true;
                return _secondaryDialogueHandle;
            }

            if (_attemptedSmall) return _secondarySmallHandle;
            _secondarySmallHandle = LoadSecondaryFont(FontRoleKind.SmallFont);
            _attemptedSmall = true;
            return _secondarySmallHandle;
        }
    }

    public static bool IsDialogueFont(SpriteFont font)
    {
        if (Game1.dialogueFont != null && ReferenceEquals(font, Game1.dialogueFont))
            return true;
        if (Game1.smallFont != null && ReferenceEquals(font, Game1.smallFont))
            return false;
        return font.LineSpacing >= 36;
    }

    public void FlushPendingInvalidationIfSafe()
    {
        if (_pendingInvalidation &&
            !BilingualFontRenderer.IsRenderingActive &&
            !BilingualFontRenderer.IsMeasuringActive &&
            Environment.CurrentManagedThreadId == _gameThreadId)
        {
            Invalidate();
        }
    }

    public void Invalidate()
    {
        if (BilingualFontRenderer.IsRenderingActive ||
            BilingualFontRenderer.IsMeasuringActive ||
            Environment.CurrentManagedThreadId != _gameThreadId)
        {
            _pendingInvalidation = true;
            return;
        }

        lock (_syncLock)
        {
            _pendingInvalidation = false;
            _secondarySmallHandle?.Dispose();
            _secondaryDialogueHandle?.Dispose();
            _secondarySmallHandle = null;
            _secondaryDialogueHandle = null;
            _attemptedSmall = false;
            _attemptedDialogue = false;
            _xnbFontCache.Clear();
            _primaryWrapCache.Clear();
            _warned.Clear();
            foreach (ContentManager cm in _contentManagers.Values)
                cm.Unload();
            BilingualRunPlanner.ClearCache();
            BilingualStringTracker.Clear();
            Interlocked.Increment(ref _generation);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _catalog.OnChanged -= Invalidate;
        Invalidate();
        foreach (ContentManager cm in _contentManagers.Values)
            cm.Dispose();
        _contentManagers.Clear();
        if (ReferenceEquals(Instance, this))
            Instance = null;
    }

    private IBilingualFontHandle? LoadSecondaryFont(FontRoleKind role)
    {
        if (!_catalog.TryResolveFont(_secondarySourceId, role, out FontDescriptor? desc) || desc == null)
        {
            WarnOnce($"missing:{_secondarySourceId}:{role}", $"Secondary font descriptor missing for {_secondarySourceId} ({role}); falling back to primary font.");
            return null;
        }

        try
        {
            switch (desc.Backend)
            {
                case FontBackendKind.BmFont:
                    return BmFontDiskHandle.LoadFromFile(desc.AssetOrFilePath, desc.ContentRoot, desc.Scale, desc.LineSpacingOverride);

                case FontBackendKind.Xnb:
                    IServiceProvider? sp = _getServices();
                    if (sp == null)
                        return null;
                    SpriteFont xnb = _xnbFontCache.GetOrAdd((desc.ContentRoot, desc.AssetOrFilePath, desc.LineSpacingOverride), key =>
                    {
                        ContentManager cm = _contentManagers.GetOrAdd(key.Root, root => new ContentManager(sp, root));
                        SpriteFont loaded = cm.Load<SpriteFont>(key.Asset);
                        if (key.LineSpacingOverride > 0)
                            loaded.LineSpacing = key.LineSpacingOverride;
                        return loaded;
                    });
                    return new XnbSpriteFontHandle(xnb);
            }
        }
        catch (Exception ex)
        {
            WarnOnce($"loaderr:{_secondarySourceId}:{role}", $"Failed loading secondary font '{desc.AssetOrFilePath}': {ex.Message}");
        }

        return null;
    }

    private void WarnOnce(string key, string message)
    {
        if (_warned.TryAdd(key, 1))
            _onWarn?.Invoke(message);
    }
}
