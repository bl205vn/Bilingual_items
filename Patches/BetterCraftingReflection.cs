using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using StardewValley;
using StardewValley.ItemTypeDefinitions;

namespace BilingualItems.Patches;

/// <summary>
/// Cached reflection accessors for Better Crafting's runtime types (<c>BetterCraftingPage</c>,
/// <c>IRecipe</c>, and <c>IIngredient</c>) so reflection discovery runs once per concrete type
/// without compile-time coupling to <c>BetterCrafting.dll</c>.
/// </summary>
internal static class BetterCraftingReflection
{
    internal sealed class CachedRecipeOutput
    {
        public Item? SampleItem { get; init; }
        public string? QualifiedId { get; init; }
        public string? UnqualifiedId { get; init; }
    }

    internal sealed class RecipeTypeAccessor
    {
        public PropertyInfo? NameProp { get; init; }
        public PropertyInfo? DisplayNameProp { get; init; }
        public PropertyInfo? DescriptionProp { get; init; }
        public PropertyInfo? StackableProp { get; init; }
        public PropertyInfo? QuantityPerCraftProp { get; init; }
        public PropertyInfo? CraftingRecipeProp { get; init; }
        public PropertyInfo? IngredientsProp { get; init; }
        public MethodInfo? CreateItemMethod { get; init; }
    }

    internal sealed class IngredientTypeAccessor
    {
        public PropertyInfo? DisplayNameProp { get; init; }
        public MemberInfo? ItemIdMember { get; init; }
        public MemberInfo? DataMember { get; init; }
    }

    private static readonly ConcurrentDictionary<Type, RecipeTypeAccessor> RecipeAccessors = new();
    private static readonly ConcurrentDictionary<Type, IngredientTypeAccessor> IngredientAccessors = new();
    private static ConditionalWeakTable<object, CachedRecipeOutput> _recipeOutputs = new();

    public static void ResetCaches()
    {
        RecipeAccessors.Clear();
        IngredientAccessors.Clear();
        _recipeOutputs = new ConditionalWeakTable<object, CachedRecipeOutput>();
    }

    public static void InvalidateRecipeOutputs()
    {
        _recipeOutputs = new ConditionalWeakTable<object, CachedRecipeOutput>();
    }

    public static CachedRecipeOutput GetOrCreateRecipeOutput(object recipe, RecipeTypeAccessor acc)
    {
        return _recipeOutputs.GetValue(recipe, r =>
        {
            Item? sample = null;
            string? qualifiedId = null;
            string? unqualifiedId = null;

            try
            {
                sample = acc.CreateItemMethod?.Invoke(r, null) as Item;
                if (sample != null)
                {
                    try { qualifiedId = sample.QualifiedItemId; } catch { /* Headless FakeItem safety */ }
                    try { unqualifiedId = sample.ItemId; } catch { /* Headless FakeItem safety */ }
                }
            }
            catch
            {
                // Ignore modded CreateItem failures and fall back to CraftingRecipe metadata.
            }

            if (string.IsNullOrWhiteSpace(qualifiedId) &&
                acc.CraftingRecipeProp?.GetValue(r) is CraftingRecipe cr &&
                cr.itemToProduce is { Count: > 0 })
            {
                string raw = cr.itemToProduce[0];
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    unqualifiedId ??= raw;
                    qualifiedId = raw.StartsWith("(", StringComparison.Ordinal)
                        ? raw
                        : (cr.bigCraftable ? "(BC)" + raw : "(O)" + raw);
                }
            }

            return new CachedRecipeOutput
            {
                SampleItem = sample,
                QualifiedId = qualifiedId,
                UnqualifiedId = unqualifiedId
            };
        });
    }

    public static string? ResolveIngredientKey(
        object ingredient,
        IngredientTypeAccessor acc,
        string? displayName,
        CraftingRecipe? craftingRecipe)
    {
        if (GetMemberValue(acc.DataMember, ingredient) is ParsedItemData data &&
            !string.IsNullOrWhiteSpace(data.QualifiedItemId))
        {
            return data.QualifiedItemId;
        }

        if (GetMemberValue(acc.ItemIdMember, ingredient) is string itemId &&
            !string.IsNullOrWhiteSpace(itemId))
        {
            return itemId;
        }

        if (craftingRecipe?.recipeList != null && !string.IsNullOrWhiteSpace(displayName))
        {
            foreach (string key in craftingRecipe.recipeList.Keys)
            {
                try
                {
                    if (string.Equals(craftingRecipe.getNameFromIndex(key), displayName, StringComparison.Ordinal))
                        return key;
                }
                catch
                {
                    // Headless fallback
                }
            }
        }

        return null;
    }

    public static RecipeTypeAccessor GetRecipeAccessor(Type type) =>
        RecipeAccessors.GetOrAdd(type, static t =>
        {
            const BindingFlags f = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            return new RecipeTypeAccessor
            {
                NameProp = t.GetProperty("Name", f),
                DisplayNameProp = t.GetProperty("DisplayName", f),
                DescriptionProp = t.GetProperty("Description", f),
                StackableProp = t.GetProperty("Stackable", f),
                QuantityPerCraftProp = t.GetProperty("QuantityPerCraft", f),
                CraftingRecipeProp = t.GetProperty("CraftingRecipe", f),
                IngredientsProp = t.GetProperty("Ingredients", f),
                CreateItemMethod = t.GetMethod("CreateItem", f, null, Type.EmptyTypes, null)
            };
        });

    public static IngredientTypeAccessor GetIngredientAccessor(Type type) =>
        IngredientAccessors.GetOrAdd(type, static t =>
        {
            const BindingFlags f = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            return new IngredientTypeAccessor
            {
                DisplayNameProp = t.GetProperty("DisplayName", f),
                ItemIdMember = FindDataMember(t, "ItemId", f),
                DataMember = FindDataMember(t, "Data", f)
            };
        });

    public static MemberInfo? FindDataMember(Type type, string name, BindingFlags flags)
    {
        for (Type? cur = type; cur != null && cur != typeof(object); cur = cur.BaseType)
        {
            PropertyInfo? prop = cur.GetProperty(name, flags | BindingFlags.DeclaredOnly);
            if (prop != null)
                return prop;
            FieldInfo? field = cur.GetField(name, flags | BindingFlags.DeclaredOnly);
            if (field != null)
                return field;
        }
        return null;
    }

    public static object? GetMemberValue(MemberInfo? member, object? instance) => member switch
    {
        FieldInfo f => f.GetValue(instance),
        PropertyInfo p => p.GetValue(instance),
        _ => null
    };

    public static void SetMemberValue(MemberInfo? member, object? instance, object? value)
    {
        if (member is FieldInfo f)
            f.SetValue(instance, value);
        else if (member is PropertyInfo { CanWrite: true } p)
            p.SetValue(instance, value);
    }

    public static bool GetBoolMember(MemberInfo? member, object? instance) =>
        GetMemberValue(member, instance) is true;
}
