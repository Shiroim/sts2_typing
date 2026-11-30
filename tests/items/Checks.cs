using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using SmartFormat;
using Typing;

public partial class Checks : Node
{
    const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    public override async void _Ready()
    {
        try
        {
            await Frame();
            SetUpModels();
            TestPackets();
            TestShortcuts();
            await TestChatPanel();
            GD.Print("TYPING_ITEMS_PASS");
            GetTree().Quit(0);
        }
        catch (Exception e)
        {
            GD.PrintErr(e);
            GetTree().Quit(1);
        }
    }

    static void SetUpModels()
    {
        var locale = (LocManager)RuntimeHelpers.GetUninitializedObject(typeof(LocManager));
        typeof(LocManager).GetField("_tables", PrivateInstance)!.SetValue(locale, new Dictionary<string, LocTable>
        {
            ["cards"] = new("cards", new() { ["STRIKE_IRONCLAD.title"] = "Strike", ["STRIKE_SILENT.title"] = "Strike" }),
            ["potions"] = new("potions", new() { ["FIRE_POTION.title"] = "Fire Potion" }),
            ["relics"] = new("relics", new() { ["ANCHOR.title"] = "Anchor" }),
            ["powers"] = new("powers", new() { ["STRENGTH_POWER.title"] = "Strength" })
        });
        typeof(LocManager).GetProperty("CultureInfo")!.SetValue(locale, CultureInfo.GetCultureInfo("en"));
        typeof(LocManager).GetProperty("Instance")!.SetValue(null, locale);
        typeof(LocManager).GetField("_smartFormatter", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, Smart.Default);
        TranslationServer.SetLocale("en");

        foreach (var model in new[] { typeof(StrikeIronclad), typeof(FirePotion), typeof(Anchor), typeof(StrengthPower), typeof(DexterityPower), typeof(ItemTestUnicodeCard), typeof(ItemTestBrokenUpgrade) })
            ModelDb.Inject(model);
    }

    static void TestPackets()
    {
        var original = ModelDb.Card<StrikeIronclad>();
        string strike = ChatItemLink.EncodeCard(original);
        Require(strike == "{{card:CARD.STRIKE_IRONCLAD:0}}" && LinkTitle(strike) == "Strike", "Old card packets retain their localized name");

        var upgraded = new ItemLinkData(ItemLinkType.Card, original.Id.ToString(), 1);
        var upgradedCard = ChatItemLink.ResolveCard(upgraded);
        Require(LinkTitle(upgraded.Encode()) == "Strike+" && upgradedCard?.DynamicVars.Damage.BaseValue == 9m && original.DynamicVars.Damage.BaseValue == 6m,
            "Upgrade preview uses a finalized clone and leaves the canonical card intact");
        Require(LinkTitle(new ItemLinkData(ItemLinkType.Card, ModelDb.GetId<ItemTestBrokenUpgrade>().ToString(), 1).Encode()) == "Broken Upgrade",
            "A mod card with a failing upgrade retains its base title");
        Require(LinkTitle(ChatItemLink.EncodePotion(ModelDb.Potion<FirePotion>())) == "Fire Potion", "Potion packets localize");
        Require(LinkTitle(ChatItemLink.EncodeRelic(ModelDb.Relic<Anchor>())) == "Anchor", "Relic packets localize");

        string power = "{{power:POWER.STRENGTH_POWER:-3|獣:⚡|ff5555|Лиса:🐉}}";
        var status = ChatItemLink.Parse(power).Single() as PowerSegment;
        Require(status is { DisplayName: "Strength", Power.Amount: -3, Power.CreatureName: "獣:⚡", Power.ApplierName: "Лиса:🐉" },
            "Power amount and Unicode names survive the existing packet format");
        Require(ChatItemLink.Parse("{{target|🛡️守護者|aabbccdd}}").Single() is TargetSegment { Target.CreatureName: "🛡️守護者" },
            "Unicode target names and eight-digit colors parse");

        foreach (string malformed in new[]
        {
            "{{card:CARD.STRIKE_IRONCLAD:100000000000}}",
            "{{card:CARD.STRIKE_IRONCLAD:１２}}",
            "{{card:CARD.UNKNOWN:0}}",
            "{{target|name|aabbccd}}",
            "{{power:POWER.STRENGTH_POWER:2147483648|name|ff5555}}",
            "{{power:POWER.DEXTERITY_POWER:1|name|ff5555}}"
        })
        {
            var parsed = ChatItemLink.Parse(malformed + strike);
            Require(parsed is [TextSegment prefix, LinkSegment { DisplayName: "Strike" }] && prefix.Text == malformed,
                $"Bad or unavailable token {malformed} preserves following links");
        }

        Require(ChatItemLink.TryParseMeta(upgraded.MetaTag, out var decoded) && decoded == upgraded, "Item hover metadata round-trips");
        Require(!ChatItemLink.TryParseMeta("card:CARD.STRIKE_IRONCLAD:2147483648", out _) && !ChatItemLink.TryParseMeta("card:CARD", out _),
            "Invalid hover metadata is rejected");
    }

    static void TestShortcuts()
    {
        Require(ChatItemLink.FindAutocompleteEntries("fire p").Single().Link.Type == ItemLinkType.Potion,
            "Potion lookup accepts a multiword prefix");
        Require(ChatItemLink.FindAutocompleteEntries("Éclat").Single().DisplayName == ItemTestUnicodeCard.Name,
            "Unicode mod titles remain searchable");
        string shortcut = ChatItemLink.FormatLocalizedShortcut(ItemTestUnicodeCard.Name);
        string link = ChatItemLink.ReplaceLocalizedItemShortcuts(shortcut);
        Require(LinkTitle(link) == ItemTestUnicodeCard.Name, "Brackets, backslash, Unicode and trailing plus in literal titles round-trip");
        string numbered = ChatItemLink.ReplaceLocalizedItemShortcuts(shortcut[..^1] + "+2]");
        Require(LinkTitle(numbered) == ItemTestUnicodeCard.Name + "+2", "Numbered upgrade suffix works after a literal plus");
        Require(LinkTitle(ChatItemLink.ReplaceLocalizedItemShortcuts("[Strike+]")) == "Strike+", "Legacy repeated-plus shortcut still works");
        Require(ChatItemLink.ReplaceLocalizedItemShortcuts("[not an item]") == "[not an item]", "Ordinary bracketed text survives");

        ModelDb.Inject(typeof(ItemTestLateCard));
        Require(ChatItemLink.FindAutocompleteEntries("Late registration").Count == 1, "A newly registered mod item invalidates the cache");
    }

    async Task TestChatPanel()
    {
        var chat = new ChatPanel();
        AddChild(chat);
        await Frame();
        var input = Field<LineEdit>(chat, "_chatInput");
        var popup = Field<PanelContainer>(chat, "_autocompletePopup");
        var results = Field<List<ItemAutocompleteEntry>>(chat, "_autocompleteResults");

        Press(Key.Enter);
        Press(Key.At, '@');
        await Frame();
        Require(popup.IsVisibleInTree() && results.Count > 0, "Typing @ opens the item menu");
        Press(Key.S, 's');
        Press(Key.T, 't');
        Press(Key.R, 'r');
        await Frame();
        Require(input.Text == "@str" && results.Select(entry => entry.DisplayName).SequenceEqual(["Strike", "Strength"]),
            "Typed prefix filters across card and power types");
        Press(Key.Enter);
        Require(input.Text == "[Strike] " && input.IsEditing(), "Accepting a result inserts the item and keeps editing");

        string prefix = "🧪 @Fire P";
        input.Text = prefix + " suffix";
        input.CaretColumn = prefix.EnumerateRunes().Count();
        Invoke(chat, "OnChatInputTextChanged", input.Text);
        Require(popup.IsVisibleInTree() && results.Single().DisplayName == "Fire Potion", "Multiword search follows a non-BMP character");
        Press(Key.Enter);
        Require(input.Text == "🧪 [Fire Potion] suffix" && input.CaretColumn == "🧪 [Fire Potion]".EnumerateRunes().Count(),
            "Completion preserves non-BMP text, suffix and caret");

        input.Text = "Str";
        input.CaretColumn = 3;
        Press(Key.Tab);
        Require(popup.IsVisibleInTree(), "Legacy plain-prefix Tab completion still opens");
        input.CaretColumn = 0;
        Press(Key.Enter);
        Require(input.Text == "Str", "A stale candidate does not overwrite a draft after the caret moves");

        ModelDb.Inject(typeof(StrikeSilent));
        ModelDb.Inject(typeof(ItemTestSameNamedCard));
        input.Text = "@strike";
        input.CaretColumn = 7;
        Invoke(chat, "OnChatInputTextChanged", input.Text);
        Require(results.Count == 3 && results.Select(entry => entry.Link.ModelIdStr).Distinct().Count() == 3,
            "Same-name vanilla and mod cards each get a separate result");
        var buttons = Field<List<Button>>(chat, "_autocompleteButtons");
        var selected = buttons.Single(button => button.Text.Contains("CARD.STRIKE_SILENT", StringComparison.Ordinal));
        var defaultStrike = results[0].Link;
        selected.EmitSignal(Button.SignalName.Pressed);
        Require(ChatItemLink.ReplaceLocalizedItemShortcuts(input.Text.TrimEnd()) == "{{card:CARD.STRIKE_SILENT:0}}",
            "Clicking the distinguishable same-name result selects that exact card ID");
        Require(ChatItemLink.ReplaceLocalizedItemShortcuts("[Strike]") == defaultStrike.Encode(),
            "A manually typed same-name shortcut still selects the stable default");

        Invoke(chat, "AddChatEntry", 8UL, "before {{card:CARD.STRIKE_IRONCLAD:0}} with {{target|獣|ff5555}} after {{power:POWER.STRENGTH_POWER:4|獣|ff5555}} end");
        var log = Field<VBoxContainer>(chat, "_messageList");
        var line = (RichTextLabel)log.GetChild(log.GetChildCount() - 1);
        string rendered = line.GetParsedText();
        Require(new[] { "before", "[Strike]", "with", "獣", "after", "[Strength4]", "end" }.All(rendered.Contains),
            "Mixed messages keep text, item, target and status segments");
        Invoke(chat, "OnMetaHoverStarted", "card:CARD.STRIKE_IRONCLAD:2147483648");
        Require(Field<Control?>(chat, "_activePreview") == null && GodotObject.IsInstanceValid(line), "Malformed hover metadata does not affect chat history");

        await TestScreenSharing(log);
    }

    async Task TestScreenSharing(VBoxContainer log)
    {
        var shop = new ItemTestMerchantCard { Position = new(50, 50), Size = new(100, 100) };
        // The hitbox and the drawing are siblings in the real merchant slot.
        shop.AddChild(new Control { Size = shop.Size, MouseFilter = Control.MouseFilterEnum.Ignore });
        var hitbox = new Control { Size = shop.Size, MouseFilter = Control.MouseFilterEnum.Stop };
        shop.AddChild(hitbox);
        var entry = (MerchantCardEntry)RuntimeHelpers.GetUninitializedObject(typeof(MerchantCardEntry));
        var creationResult = typeof(MerchantCardEntry).GetProperty(nameof(MerchantCardEntry.CreationResult))!;
        creationResult.SetValue(entry, new CardCreationResult(ModelDb.Card<StrikeSilent>()));
        typeof(NMerchantCard).GetField("_cardEntry", PrivateInstance)!.SetValue(shop, entry);
        AddChild(shop);

        var relic = new ItemTestRelicEntry
        {
            Position = new(200, 50), Size = new(100, 100), relic = ModelDb.Relic<Anchor>(),
            MouseFilter = Control.MouseFilterEnum.Stop, ModelVisibility = ModelVisibility.NotSeen
        };
        AddChild(relic);
        await Frame();

        int count = log.GetChildCount();
        AltClick(new Vector2(65, 65));
        Require(GetViewport().GuiGetHoveredControl() == hitbox && log.GetChildCount() == count + 1
            && ((RichTextLabel)log.GetChild(count)).GetParsedText().Contains("[Strike]"),
            "Merchant slot shares its model when the pointer hits the sibling hitbox");
        creationResult.SetValue(entry, null);
        AltClick(new Vector2(65, 65));
        Require(log.GetChildCount() == count + 1, "Sold-out merchant slot has no link");
        AltClick(new Vector2(215, 65));
        Require(log.GetChildCount() == count + 1, "An unrevealed collection relic stays hidden");
        relic.ModelVisibility = ModelVisibility.Visible;
        AltClick(new Vector2(215, 65));
        Require(log.GetChildCount() == count + 2 && ((RichTextLabel)log.GetChild(count + 1)).GetParsedText().Contains("[Anchor]"),
            "Visible collection relic shares through its public metadata");
    }

    static string? LinkTitle(string packet) => (ChatItemLink.Parse(packet).Single() as LinkSegment)?.DisplayName;

    void Press(Key key, uint unicode = 0)
    {
        GetViewport().PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = unicode, Pressed = true });
        GetViewport().PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
    }

    void AltClick(Vector2 point)
    {
        GetViewport().PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
        foreach (bool pressed in new[] { true, false })
            GetViewport().PushInput(new InputEventMouseButton
            {
                Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left, AltPressed = true, Pressed = pressed
            }, true);
    }

    async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    static T Field<T>(ChatPanel panel, string name) => (T)typeof(ChatPanel).GetField(name, PrivateInstance)!.GetValue(panel)!;

    static void Invoke(ChatPanel chat, string method, params object[] args) => typeof(ChatPanel).GetMethod(method, PrivateInstance)!.Invoke(chat, args);

    static void Require(bool passed, string title)
    {
        if (!passed) throw new InvalidOperationException(title);
        GD.Print("PASS ", title);
    }
}

public sealed class ItemTestUnicodeCard() : CardModel(0, CardType.Skill, CardRarity.Common, TargetType.Self)
{
    public const string Name = "Éclat [試験] C:\\🐉+";
    public override string Title => IsUpgraded ? $"{Name}+{CurrentUpgradeLevel}" : Name;
    public override int MaxUpgradeLevel => 3;
}

public sealed class ItemTestBrokenUpgrade() : CardModel(0, CardType.Skill, CardRarity.Common, TargetType.Self)
{
    public override string Title => "Broken Upgrade";
    protected override void OnUpgrade() => throw new InvalidOperationException("Broken upgrade fixture");
}

public sealed class ItemTestLateCard() : CardModel(0, CardType.Skill, CardRarity.Common, TargetType.Self)
{
    public override string Title => "Late registration";
}

public sealed class ItemTestSameNamedCard() : CardModel(0, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy)
{
    public override string Title => "Strike";
}
