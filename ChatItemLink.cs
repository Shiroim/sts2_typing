using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;

namespace Typing;

public enum ItemLinkType
{
    Card,
    Potion,
    Relic,
    Power,
    Target
}

public readonly record struct ItemLinkData(ItemLinkType Type, string ModelIdStr, int UpgradeLevel = 0)
{
    public string Encode()
    {
        return Type == ItemLinkType.Card
            ? FormattableString.Invariant($"{{{{{Type.ToString().ToLowerInvariant()}:{ModelIdStr}:{UpgradeLevel}}}}}")
            : $"{{{{{Type.ToString().ToLowerInvariant()}:{ModelIdStr}}}}}";
    }

    public string MetaTag => Type == ItemLinkType.Card
        ? FormattableString.Invariant($"{Type.ToString().ToLowerInvariant()}:{ModelIdStr}:{UpgradeLevel}")
        : $"{Type.ToString().ToLowerInvariant()}:{ModelIdStr}";
}

public readonly record struct PowerLinkData(
    string PowerIdStr, int Amount, string CreatureName, string CreatureColorHex,
    string ApplierName = "");

public readonly record struct TargetData(
    string CreatureName, string CreatureColorHex);

public abstract record MessageSegment;
public sealed record TextSegment(string Text) : MessageSegment;
public sealed record LinkSegment(ItemLinkData Link, string DisplayName) : MessageSegment;
public sealed record PowerSegment(PowerLinkData Power, string DisplayName) : MessageSegment;
public sealed record TargetSegment(TargetData Target) : MessageSegment;
public readonly record struct ItemAutocompleteEntry(string DisplayName, ItemLinkData Link);

public static class ChatItemLink
{
    static readonly StringComparer ItemNameComparer = StringComparer.CurrentCultureIgnoreCase;
    const string ModelIdPattern = @"[^.\s{}:|]+\.[^.\s{}:|]+";
    const string ColorPattern = "(?:[0-9a-f]{6}|[0-9a-f]{8})";
    static readonly Regex ModelIdExpression = new(@"\A" + ModelIdPattern + @"\z", RegexOptions.NonBacktracking);
    static readonly Regex LinkPattern = new(
        @"\{\{(?:(?<type>card|potion|relic|power):(?<id>" + ModelIdPattern + @")(?::(?<upgrade>[0-9]+))?"
        + @"|power:(?<id>" + ModelIdPattern + @"):(?<amount>-?[0-9]+)\|(?<creature>[^{}\r\n]*?)\|(?<color>" + ColorPattern + @")(?:\|(?<applier>[^{}\r\n]*))?"
        + @"|target\|(?<creature>[^{}\r\n]*?)\|(?<color>" + ColorPattern + @"))\}\}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    static readonly Regex ItemShortcutPattern = new(@"\[((?:\\[\[\]\\]|[^\[\]\r\n])+)\]", RegexOptions.NonBacktracking);
    static readonly Regex ShortcutEscapePattern = new(@"\\([\[\]\\])");
    static readonly Action<CardModel>? ApplyCardUpgrade = BindCardUpgrade();

    static string? _itemAutocompleteLocale;
    static int _itemAutocompleteModelCount;
    static IReadOnlyList<ItemAutocompleteEntry>? _itemAutocompleteEntries;
    static Dictionary<string, ItemLinkData[]>? _itemLinksByLocalizedTitle;

    public static string EncodeCard(CardModel card)
    {
        var data = new ItemLinkData(ItemLinkType.Card, card.Id.ToString(), card.CurrentUpgradeLevel);
        return data.Encode();
    }

    public static string EncodePotion(PotionModel potion)
    {
        var data = new ItemLinkData(ItemLinkType.Potion, potion.Id.ToString());
        return data.Encode();
    }

    public static string EncodeRelic(RelicModel relic)
    {
        var data = new ItemLinkData(ItemLinkType.Relic, relic.Id.ToString());
        return data.Encode();
    }

    public static string EncodePower(PowerModel power, Creature owner)
    {
        string colorHex = GetCreatureColorHex(owner);
        string applierName = EncodeCreatureName(power.Applier?.Name ?? "");
        return FormattableString.Invariant($"{{{{power:{power.Id}:{power.Amount}|{EncodeCreatureName(owner.Name)}|{colorHex}|{applierName}}}}}");
    }

    public static string EncodeTarget(Creature creature)
    {
        string colorHex = GetCreatureColorHex(creature);
        return $"{{{{target|{EncodeCreatureName(creature.Name)}|{colorHex}}}}}";
    }

    // Names are display text in the existing delimited format, with no escape marker.
    static string EncodeCreatureName(string name) =>
        name.Replace('{', '｛').Replace('}', '｝').Replace('|', '｜').Replace('\r', ' ').Replace('\n', ' ');

    public static IReadOnlyList<ItemAutocompleteEntry> FindAutocompleteEntries(string prefix)
    {
        EnsureItemAutocompleteCache();

        prefix = prefix.Trim();
        if (_itemAutocompleteEntries is null)
            return Array.Empty<ItemAutocompleteEntry>();
        if (prefix.Length == 0)
            return _itemAutocompleteEntries;

        return _itemAutocompleteEntries
            .Where(entry => entry.DisplayName.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase))
            .ToArray();
    }

    public static string ReplaceLocalizedItemShortcuts(string text)
    {
        if (!text.Contains('['))
            return text;

        EnsureItemAutocompleteCache();
        if (_itemLinksByLocalizedTitle is null || _itemLinksByLocalizedTitle.Count == 0)
            return text;

        return ItemShortcutPattern.Replace(text, match =>
        {
            string localizedName = ShortcutEscapePattern.Replace(match.Groups[1].Value, "$1").Trim();
            if (TryGetShortcutLink(localizedName, out var exactLink))
                return exactLink.Encode();

            int upgradeLevel = 0;

            while (localizedName.EndsWith('+'))
            {
                upgradeLevel++;
                localizedName = localizedName[..^1].TrimEnd();
                if (TryGetShortcutLink(localizedName, out var upgraded) && upgraded.Type == ItemLinkType.Card)
                    return (upgraded with { UpgradeLevel = upgradeLevel }).Encode();
            }

            int suffix = localizedName.LastIndexOf('+');
            if (upgradeLevel > 0 || suffix < 0
                || !int.TryParse(localizedName.AsSpan(suffix + 1), NumberStyles.None, CultureInfo.InvariantCulture, out upgradeLevel)
                || !TryGetShortcutLink(localizedName[..suffix].TrimEnd(), out var link) || link.Type != ItemLinkType.Card)
                return match.Value;

            return (link with { UpgradeLevel = upgradeLevel }).Encode();
        });
    }

    static bool TryGetShortcutLink(string title, out ItemLinkData link)
    {
        link = default;
        if (_itemLinksByLocalizedTitle!.TryGetValue(title, out var matches))
        {
            link = matches[0];
            return true;
        }

        int separator = title.LastIndexOf('|');
        if (separator < 0 || !_itemLinksByLocalizedTitle.TryGetValue(title[..separator].TrimEnd(), out matches))
            return false;

        var id = title.AsSpan(separator + 1).Trim();
        foreach (var match in matches)
        {
            if (!id.SequenceEqual(match.ModelIdStr)) continue;
            link = match;
            return true;
        }
        return false;
    }

    public static bool IsAutocompleteTitleAmbiguous(string title) =>
        _itemLinksByLocalizedTitle?.TryGetValue(title, out var matches) == true && matches.Length > 1;

    public static string FormatLocalizedShortcut(ItemAutocompleteEntry entry) =>
        FormatLocalizedShortcut(IsAutocompleteTitleAmbiguous(entry.DisplayName)
            ? $"{entry.DisplayName} | {entry.Link.ModelIdStr}"
            : entry.DisplayName);

    public static string FormatLocalizedShortcut(string title) =>
        $"[{title.Replace("\\", "\\\\").Replace("[", "\\[").Replace("]", "\\]")}]";

    public static string GetCreatureColorHex(Creature creature)
    {
        if (creature.IsPlayer)
            return creature.Player!.Character.NameColor.ToHtml(false);
        if (creature.IsPet)
            return creature.PetOwner!.Character.NameColor.ToHtml(false);
        return "FF5555";
    }

    public static List<MessageSegment> Parse(string text)
    {
        var segments = new List<MessageSegment>();
        int lastIndex = 0;
        foreach (Match match in LinkPattern.Matches(text))
        {
            if (match.Index > lastIndex)
                segments.Add(new TextSegment(text[lastIndex..match.Index]));

            segments.Add(ParseLink(match) ?? new TextSegment(match.Value));
            lastIndex = match.Index + match.Length;
        }

        if (lastIndex < text.Length)
            segments.Add(new TextSegment(text[lastIndex..]));

        return segments;
    }

    static MessageSegment? ParseLink(Match match)
    {
        string modelId = match.Groups["id"].Value;
        if (match.Groups["type"].Success)
        {
            int upgrade = 0;
            var upgradeText = match.Groups["upgrade"];
            if (!TryParseType(match.Groups["type"].Value.ToLowerInvariant(), out var type)
                || (upgradeText.Success && !int.TryParse(upgradeText.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out upgrade)))
                return null;

            var link = new ItemLinkData(type, modelId, upgrade);
            return ResolveDisplayName(link) is { } title ? new LinkSegment(link, title) : null;
        }

        string creatureName = match.Groups["creature"].Value;
        string color = match.Groups["color"].Value;
        var amountText = match.Groups["amount"];
        if (!amountText.Success)
            return new TargetSegment(new TargetData(creatureName, color));

        if (!int.TryParse(amountText.ValueSpan, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int amount))
            return null;

        var power = new PowerLinkData(modelId, amount, creatureName, color, match.Groups["applier"].Value);
        return ResolveDisplayName(new ItemLinkData(ItemLinkType.Power, modelId)) is { } powerTitle
            ? new PowerSegment(power, powerTitle) : null;
    }

    public static bool ContainsLink(string text) => LinkPattern.IsMatch(text);

    public static bool TryParseMeta(string meta, out ItemLinkData link)
    {
        link = default;
        string[] parts = meta.Split(':', 4);
        if (parts.Length < 2 || !TryParseType(parts[0], out var linkType) || !ModelIdExpression.IsMatch(parts[1]))
            return false;

        int upgrade = 0;
        if (parts.Length > 2 && (parts.Length != 3 || linkType != ItemLinkType.Card
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out upgrade)))
            return false;

        link = new ItemLinkData(linkType, parts[1], upgrade);
        return true;
    }

    public static CardModel? ResolveCard(ItemLinkData link)
    {
        try
        {
            return CreateCardCopy(GetCanonicalCard(link), link.UpgradeLevel);
        }
        catch { return null; }
    }

    static CardModel GetCanonicalCard(ItemLinkData link) =>
        ModelDb.GetById<CardModel>(ModelId.Deserialize(link.ModelIdStr));

    static CardModel? CreateCardCopy(CardModel canonical, int upgradeLevel)
    {
        if (upgradeLevel > canonical.MaxUpgradeLevel || (upgradeLevel > 0 && ApplyCardUpgrade is null))
            return null;

        var mutable = canonical.ToMutable();
        for (int i = 0; i < upgradeLevel; i++)
        {
            ApplyCardUpgrade!(mutable);
            mutable.FinalizeUpgradeInternal();
        }
        return mutable;
    }

    static Action<CardModel>? BindCardUpgrade()
    {
        // v0.114.0 replaced the parameterless method with an optional silent argument.
        var cardType = typeof(CardModel);
        if (cardType.GetMethod("UpgradeInternal", [typeof(bool)]) is { } method)
        {
            var upgrade = method.CreateDelegate<Action<CardModel, bool>>();
            return card => upgrade(card, true);
        }

        return cardType.GetMethod("UpgradeInternal", Type.EmptyTypes)?.CreateDelegate<Action<CardModel>>();
    }

    static string ResolveCardTitle(ItemLinkData link)
    {
        var canonical = GetCanonicalCard(link);
        if (link.UpgradeLevel > 0)
        {
            try
            {
                if (CreateCardCopy(canonical, link.UpgradeLevel) is { } upgraded)
                    return upgraded.Title;
            }
            catch
            {
                // Keep the localized base title if a card cannot be upgraded for display.
            }
        }

        return canonical.Title;
    }

    public static PotionModel? ResolvePotion(ItemLinkData link)
    {
        try
        {
            var modelId = ModelId.Deserialize(link.ModelIdStr);
            return ModelDb.GetById<PotionModel>(modelId);
        }
        catch { return null; }
    }

    public static RelicModel? ResolveRelic(ItemLinkData link)
    {
        try
        {
            var modelId = ModelId.Deserialize(link.ModelIdStr);
            return ModelDb.GetById<RelicModel>(modelId);
        }
        catch { return null; }
    }

    public static PowerModel? ResolvePower(ItemLinkData link)
    {
        try
        {
            var modelId = ModelId.Deserialize(link.ModelIdStr);
            return ModelDb.GetById<PowerModel>(modelId);
        }
        catch { return null; }
    }

    public static PowerModel? ResolvePower(PowerLinkData data)
    {
        try
        {
            var modelId = ModelId.Deserialize(data.PowerIdStr);
            return ModelDb.GetById<PowerModel>(modelId);
        }
        catch { return null; }
    }

    public static HoverTip? ResolvePowerHoverTip(ItemLinkData link) =>
        ResolvePowerHoverTip(new PowerLinkData(link.ModelIdStr, 1, "", ""), isPlayer: true);

    public static HoverTip? ResolvePowerHoverTip(PowerLinkData data, bool isPlayer)
    {
        try
        {
            var power = ResolvePower(data);
            if (power is null)
                return null;

            if (!power.HasSmartDescription)
                return ResolveDumbPowerHoverTip(power, data.Amount);

            var desc = power.SmartDescription;
            desc.Add("OnPlayer", isPlayer);
            desc.Add("IsMultiplayer", true);
            desc.Add("PlayerCount", 2m);
            desc.Add("TargetName", "");
            desc.Add("singleStarIcon", "[img]res://images/packed/sprite_fonts/star_icon.png[/img]");
            desc.Add("energyPrefix", EnergyIconHelper.GetPrefix(power));

            try { power.DynamicVars.AddTo(desc); } catch { }

            string applier = EscapeRichText(data.ApplierName);
            desc.Add("Amount", (decimal)data.Amount);
            desc.Add("OwnerName", EscapeRichText(data.CreatureName));
            desc.Add("ApplierName", applier);
            desc.AddObj("Applier", new StringVar("Applier", applier));
            return new HoverTip(power, desc.GetFormattedText(), true);
        }
        catch { return null; }
    }

    static HoverTip ResolveDumbPowerHoverTip(PowerModel power, int amount)
    {
        try { return FormatDumbPowerHoverTip(power, amount); }
        catch (MissingMethodException) { return power.DumbHoverTip; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static HoverTip FormatDumbPowerHoverTip(PowerModel power, int amount) => power.GetDumbHoverTip(amount);

    static string EscapeRichText(string text) => text.Replace("[", "[lb]");

    public static Color GetPowerColor(PowerLinkData data)
    {
        try { return GetPowerTypeColor(ResolvePower(data)?.GetTypeForAmount(data.Amount) ?? PowerType.None); }
        catch { return GetPowerTypeColor(PowerType.None); }
    }

    static string? ResolveDisplayName(ItemLinkData link)
    {
        try
        {
            return link.Type switch
            {
                ItemLinkType.Card => ResolveCardTitle(link),
                ItemLinkType.Potion => ResolvePotion(link)?.Title.GetFormattedText(),
                ItemLinkType.Relic => ResolveRelic(link)?.Title.GetFormattedText(),
                ItemLinkType.Power => ResolvePower(link)?.Title.GetFormattedText(),
                _ => null
            };
        }
        catch { return null; }
    }

    public static string GetItemTypeLabel(ItemLinkType type) => type switch
    {
        ItemLinkType.Card => L10n.Get("shared_card"),
        ItemLinkType.Potion => L10n.Get("shared_potion"),
        ItemLinkType.Relic => L10n.Get("shared_relic"),
        ItemLinkType.Power => L10n.Get("shared_power"),
        _ => ""
    };

    public static Color GetRarityColor(ItemLinkData link)
    {
        try
        {
            return link.Type switch
            {
                ItemLinkType.Card => GetCardRarityColor(GetCanonicalCard(link).Rarity),
                ItemLinkType.Potion => GetPotionRarityColor(ResolvePotion(link)?.Rarity ?? PotionRarity.Common),
                ItemLinkType.Relic => GetRelicRarityColor(ResolveRelic(link)?.Rarity ?? RelicRarity.Common),
                ItemLinkType.Power => GetPowerTypeColor(ResolvePower(link)?.GetTypeForAmount(1) ?? PowerType.None),
                _ => Colors.White
            };
        }
        catch { return Colors.White; }
    }

    static Color GetCardRarityColor(CardRarity rarity) => rarity switch
    {
        CardRarity.Basic or CardRarity.Common => new Color("9C9C9C"),
        CardRarity.Uncommon => new Color("64FFFF"),
        CardRarity.Rare => new Color("FFDA36"),
        CardRarity.Curse => new Color("E669FF"),
        CardRarity.Event => new Color("13BE1A"),
        CardRarity.Quest => new Color("F46836"),
        _ => new Color("9C9C9C")
    };

    static Color GetRelicRarityColor(RelicRarity rarity) => rarity switch
    {
        RelicRarity.Uncommon or RelicRarity.Shop => new Color("87CEEB"),
        RelicRarity.Rare => new Color("EFC851"),
        RelicRarity.Event => new Color("7FFF00"),
        RelicRarity.Ancient => new Color("FF5555"),
        _ => new Color("FFF6E2")
    };

    static Color GetPotionRarityColor(PotionRarity rarity) => rarity switch
    {
        PotionRarity.Uncommon => new Color("87CEEB"),
        PotionRarity.Rare => new Color("EFC851"),
        PotionRarity.Event => new Color("7FFF00"),
        _ => new Color("FFF6E2")
    };

    static Color GetPowerTypeColor(PowerType type) => type switch
    {
        PowerType.Buff => new Color("77ff67"),
        PowerType.Debuff => new Color("ff6563"),
        _ => new Color("FFF6E2")
    };

    static bool TryParseType(string typeStr, out ItemLinkType type)
    {
        type = default;
        switch (typeStr)
        {
            case "card": type = ItemLinkType.Card; return true;
            case "potion": type = ItemLinkType.Potion; return true;
            case "relic": type = ItemLinkType.Relic; return true;
            case "power": type = ItemLinkType.Power; return true;
            default: return false;
        }
    }

    public static string GetAutocompleteTypeLabel(ItemLinkType type) => type switch
    {
        ItemLinkType.Card => "C",
        ItemLinkType.Relic => "R",
        ItemLinkType.Power => "P",
        _ => type.ToString()
    };

    static void EnsureItemAutocompleteCache()
    {
        string locale = TranslationServer.GetLocale();
        // Rebuild when the model registry grows/shrinks too, so items injected by
        // other mods after the first build (lazy-loading mods) still show up.
        int modelCount = 0;
        try { modelCount = GetRegisteredModelsDirect().Count(); }
        catch { }

        if (_itemAutocompleteEntries is not null
            && _itemLinksByLocalizedTitle is not null
            && _itemAutocompleteLocale == locale
            && _itemAutocompleteModelCount == modelCount)
            return;

        _itemAutocompleteLocale = locale;
        _itemAutocompleteModelCount = modelCount;
        var entries = new List<ItemAutocompleteEntry>();
        try
        {
            CollectItemAutocompleteEntries(entries);
        }
        catch
        {
            // Keep whatever was collected before the failure. The cache fields below are
            // always assigned so a bad game model can't force a full rescan on every send.
        }

        var sorted = entries
            .OrderBy(entry => GetAutocompleteSortOrder(entry.Link.Type))
            .ThenBy(entry => entry.DisplayName, ItemNameComparer)
            .ThenBy(entry => entry.Link.ModelIdStr, StringComparer.Ordinal)
            .ToArray();

        _itemAutocompleteEntries = sorted;
        _itemLinksByLocalizedTitle = sorted.GroupBy(entry => entry.DisplayName, ItemNameComparer)
            .ToDictionary(group => group.Key, group => group.Select(entry => entry.Link).ToArray(), ItemNameComparer);
    }

    static void CollectItemAutocompleteEntries(List<ItemAutocompleteEntry> entries)
    {
        var registered = GetRegisteredModelsSafe();
        CollectCategory(entries, registered, ItemLinkType.Card, "AllCards", "AllCardIds",
            static (CardModel card) => card.Title?.Trim() ?? string.Empty);
        CollectCategory(entries, registered, ItemLinkType.Relic, "AllRelics", "AllRelicIds",
            static (RelicModel relic) => relic.Title.GetFormattedText().Trim());
        CollectCategory(entries, registered, ItemLinkType.Power, "AllPowers", "AllPowerIds",
            static (PowerModel power) => power.Title.GetFormattedText().Trim());
        CollectCategory(entries, registered, ItemLinkType.Potion, "AllPotions", "AllPotionIds",
            static (PotionModel potion) => potion.Title.GetFormattedText().Trim());
    }

    static void CollectCategory<T>(
        List<ItemAutocompleteEntry> entries,
        List<AbstractModel> registeredModels,
        ItemLinkType linkType,
        string allPropertyName,
        string idsPropertyName,
        Func<T, string> getTitle)
        where T : AbstractModel
    {
        var modelsById = new Dictionary<string, T>(StringComparer.Ordinal);

        // Primary source: the model registry snapshot. Unlike the pool-based lazy
        // queries (ModelDb.AllCards/AllPowers/...), it also contains models injected
        // by other mods and can't abort mid-enumeration on a single bad model.
        foreach (var model in registeredModels)
        {
            if (model is not T typed)
                continue;
            try { modelsById.TryAdd(typed.Id.ToString(), typed); }
            catch { }
        }

        // Fallbacks for game versions where the registry isn't reachable: the
        // reflection scan over static "AllX" properties, then "AllXIds" + GetById.
        if (modelsById.Count == 0)
        {
            foreach (var model in EnumerateStaticPropertyValues<T>(allPropertyName))
            {
                try { modelsById.TryAdd(model.Id.ToString(), model); }
                catch { }
            }
        }
        if (modelsById.Count == 0)
        {
            foreach (var modelId in EnumerateStaticPropertyValues<ModelId>(idsPropertyName))
            {
                try
                {
                    var model = ModelDb.GetById<T>(modelId);
                    modelsById.TryAdd(model.Id.ToString(), model);
                }
                catch { }
            }
        }

        foreach (var model in modelsById.Values)
        {
            // Skip test-only mock models (game's or other mods'). A throwing IsMock
            // getter from a badly behaved mod is treated as "not a mock".
            bool isMock = false;
            try { isMock = model.IsMock; }
            catch { }
            if (isMock)
                continue;

            // Title resolution can throw for models without localization entries
            // (e.g. the test-only MockRecordCardChangedPilesPower added in game v0.110
            // has no ".title" loc key, and LocTable.GetRawText throws on missing keys;
            // mod-added models frequently miss loc entries too). Skip such entries
            // instead of failing the whole cache build.
            string displayName;
            try { displayName = getTitle(model); }
            catch { continue; }
            if (string.IsNullOrEmpty(displayName) || displayName.Contains('\r') || displayName.Contains('\n'))
                continue;

            entries.Add(new ItemAutocompleteEntry(
                displayName,
                new ItemLinkData(linkType, model.Id.ToString(), 0)));
        }
    }

    // Isolated in a non-inlined helper: if a future game version removes ModelDb.All,
    // the MissingMethodException surfaces when this method is invoked and is caught by
    // the caller, instead of failing the caller's own JIT compilation.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static IEnumerable<AbstractModel> GetRegisteredModelsDirect() => ModelDb.All;

    static List<AbstractModel> GetRegisteredModelsSafe()
    {
        var models = new List<AbstractModel>();
        try
        {
            foreach (var model in GetRegisteredModelsDirect())
            {
                if (model is not null)
                    models.Add(model);
            }
        }
        catch
        {
            // Keep whatever was snapshotted before the failure; the reflection
            // fallbacks kick in when this comes back empty.
        }
        return models;
    }

    static int GetAutocompleteSortOrder(ItemLinkType type) => type switch
    {
        ItemLinkType.Card => 0,
        ItemLinkType.Power => 1,
        ItemLinkType.Relic => 2,
        ItemLinkType.Potion => 3,
        _ => 4
    };

    static IEnumerable<T> EnumerateStaticPropertyValues<T>(string propertyName)
    {
        foreach (var type in GetAssemblyTypesSafe(typeof(CardModel).Assembly))
        {
            PropertyInfo? property = null;
            try
            {
                property = type.GetProperty(
                    propertyName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            }
            catch { }

            if (property is null || property.GetIndexParameters().Length != 0)
                continue;

            object? value;
            try
            {
                value = property.GetValue(null);
            }
            catch
            {
                continue;
            }

            if (value is not IEnumerable enumerable)
                continue;

            // Game properties like ModelDb.AllPowers are lazy LINQ queries; enumerating
            // them can throw mid-iteration, so buffer inside a try/catch and keep the
            // items that were produced before any failure.
            var buffered = new List<T>();
            try
            {
                foreach (var item in enumerable)
                {
                    if (item is T typed)
                        buffered.Add(typed);
                }
            }
            catch { }

            foreach (var typed in buffered)
                yield return typed;
        }
    }

    static IEnumerable<Type> GetAssemblyTypesSafe(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }
}
