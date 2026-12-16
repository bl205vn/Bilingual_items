using System.Reflection;
using HarmonyLib;

namespace BilingualItems.Patches;

public sealed record PatchTargetDescriptor(
    string Name,
    Type TargetType,
    string MethodName,
    Type[] ParameterTypes,
    Type PatchContainerType,
    bool HasPrefix = true,
    bool HasPostfix = false,
    bool HasFinalizer = false);

public sealed record PatchValidationReport(
    IReadOnlyList<string> AppliedPatches,
    IReadOnlyList<string> DisabledPatches,
    IReadOnlyDictionary<string, string> FailureReasons);

/// <summary>
/// Pre-validates Stardew Valley / MonoGame method signatures via reflection before Harmony patching.
/// A broken or changed signature logs a diagnostic warning and disables only that patch without crashing.
/// </summary>
public static class PatchSignatureValidator
{
    public static IReadOnlyList<PatchTargetDescriptor> BuildFontAndTooltipDescriptors()
    {
        var list = new List<PatchTargetDescriptor>(11);
        list.AddRange(FontInterceptionPatches.BuildDescriptors());
        list.AddRange(TooltipPatch.BuildDescriptors());
        return list;
    }

    public static IReadOnlyList<PatchTargetDescriptor> BuildMenuAndHudDescriptors()
    {
        var list = new List<PatchTargetDescriptor>(16);
        list.AddRange(CollectionsPatch.BuildDescriptors());
        list.AddRange(JunimoNotePatch.BuildDescriptors());
        list.AddRange(MuseumGeodeStoragePatch.BuildDescriptors());
        list.AddRange(MuseumPlaquePatch.BuildDescriptors());
        list.AddRange(SpriteTextPatch.BuildDescriptors());
        list.AddRange(CraftingRecipePatch.BuildDescriptors());
        list.AddRange(CarpenterMenuPatch.BuildDescriptors());
        list.AddRange(HudMessagePatch.BuildDescriptors());
        list.AddRange(PowersTabPatch.BuildDescriptors());
        list.AddRange(QuestLogObjectivePatch.BuildDescriptors());
        return list;
    }

    public static IReadOnlyList<PatchTargetDescriptor> BuildAllDescriptors()
    {
        var all = new List<PatchTargetDescriptor>();
        all.AddRange(BuildFontAndTooltipDescriptors());
        all.AddRange(BuildMenuAndHudDescriptors());
        all.AddRange(ShopMenuPatch.BuildDescriptors());
        all.AddRange(FishingRodPatch.BuildDescriptors());
        all.AddRange(MasteryTrackerMenuPatch.BuildDescriptors());
        all.AddRange(PondQueryMenuPatch.BuildDescriptors());
        all.AddRange(ShippingAndItemListPatch.BuildDescriptors());
        all.AddRange(LevelUpAndLetterRecipePatch.BuildDescriptors());
        all.AddRange(SpecialOrdersBoardPatch.BuildDescriptors());
        return all;
    }

    public static bool TryValidateTarget(PatchTargetDescriptor descriptor, out MethodInfo? target, out string? error)
    {
        error = null;
        target = descriptor.TargetType.GetMethod(
            descriptor.MethodName,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly,
            binder: null,
            types: descriptor.ParameterTypes,
            modifiers: null);

        if (target == null)
        {
            error = $"Signature mismatch: {descriptor.TargetType.FullName}.{descriptor.MethodName}({string.Join(", ", descriptor.ParameterTypes.Select(t => t.Name))}) not found.";
            return false;
        }

        if (descriptor.HasPrefix && descriptor.PatchContainerType.GetMethod("Prefix", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) == null)
        {
            error = $"Missing Prefix method on {descriptor.PatchContainerType.FullName}.";
            return false;
        }
        if (descriptor.HasPostfix && descriptor.PatchContainerType.GetMethod("Postfix", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) == null)
        {
            error = $"Missing Postfix method on {descriptor.PatchContainerType.FullName}.";
            return false;
        }
        if (descriptor.HasFinalizer && descriptor.PatchContainerType.GetMethod("Finalizer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) == null)
        {
            error = $"Missing Finalizer method on {descriptor.PatchContainerType.FullName}.";
            return false;
        }

        return true;
    }

    public static PatchValidationReport ApplyValidatedPatches(
        Harmony harmony,
        IReadOnlyList<PatchTargetDescriptor> descriptors,
        Action<string>? onWarn = null)
    {
        var applied = new List<string>();
        var disabled = new List<string>();
        var reasons = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (PatchTargetDescriptor desc in descriptors)
        {
            if (!TryValidateTarget(desc, out MethodInfo? target, out string? error) || target == null)
            {
                disabled.Add(desc.Name);
                reasons[desc.Name] = error ?? "Unknown signature error";
                onWarn?.Invoke($"[PatchSignatureValidator] Disabled '{desc.Name}': {reasons[desc.Name]}");
                continue;
            }

            try
            {
                HarmonyMethod? prefix = desc.HasPrefix
                    ? new HarmonyMethod(desc.PatchContainerType.GetMethod("Prefix", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                    : null;
                HarmonyMethod? postfix = desc.HasPostfix
                    ? new HarmonyMethod(desc.PatchContainerType.GetMethod("Postfix", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                    : null;
                HarmonyMethod? finalizer = desc.HasFinalizer
                    ? new HarmonyMethod(desc.PatchContainerType.GetMethod("Finalizer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                    : null;

                harmony.Patch(target, prefix: prefix, postfix: postfix, finalizer: finalizer);
                applied.Add(desc.Name);
            }
            catch (Exception ex)
            {
                disabled.Add(desc.Name);
                reasons[desc.Name] = ex.Message;
                onWarn?.Invoke($"[PatchSignatureValidator] Harmony failed on '{desc.Name}': {ex.Message}");
            }
        }

        return new PatchValidationReport(applied, disabled, reasons);
    }
}
