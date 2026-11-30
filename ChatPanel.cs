using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Debug;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using Typing.Scripts;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.RelicCollection;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace Typing;

public partial class ChatPanel : CanvasLayer
{
    const int MaxMessages = 50;
    const int MaxInputLength = 200;
    const float FadeDelay = 5f;
    const float FadeDuration = 0.6f;
    const float PanelWidth = 420f;
    const float MessageAreaHeight = 250f;
    const float InputBarHeight = 36f;
    const float TopOffset = 100f;
    const float Margin = 30f;
    const int FontSize = 18;
    const int EmojiDisplaySize = 20;
    const int EmojiButtonSize = 22;
    const int EmojiColumns = 9;
    const int AutocompleteMaxResults = 8;
    const int AutocompleteFontSize = 16;
    const float AutocompleteItemHeight = 28f;
    const float NetworkCheckInterval = 1.0f;
    const float DragThreshold = 4f;

    static readonly Color BgColor = new(0.05f, 0.05f, 0.1f, 0.75f);
    static readonly Color InputBgColor = new(0.08f, 0.08f, 0.15f, 0.9f);
    static readonly Color InputBorderColor = new(0.3f, 0.35f, 0.5f, 0.6f);
    static readonly Color PlaceholderColor = new(0.55f, 0.55f, 0.65f);
    static readonly Color DefaultNameColor = new(0.85f, 0.85f, 0.85f);
    static readonly Color EmojiHoverColor = new(0.2f, 0.2f, 0.3f, 0.9f);

    Control _root = null!;
    Control _chatContainer = null!;
    PanelContainer _messagePanel = null!;
    ScrollContainer _scroll = null!;
    VBoxContainer _messageList = null!;
    PanelContainer _inputBar = null!;
    LineEdit _chatInput = null!;
    Button _emojiButton = null!;
    Control _emojiOverlay = null!;
    PanelContainer _emojiPopup = null!;
    GridContainer _emojiGrid = null!;
    PanelContainer _autocompletePopup = null!;
    VBoxContainer _autocompleteList = null!;

    bool _inputActive;
    Control? _returnFocus;
    Key? _consumedKey;
    bool _emojiOpen;
    bool _autocompleteOpen;
    bool _pendingScroll;
    INetGameService? _netService;
    MessageHandlerDelegate<ChatMessage>? _chatMessageHandler;
    long _networkGeneration;
    readonly List<RichTextLabel> _messageLabels = new();
    readonly List<ItemAutocompleteEntry> _autocompleteResults = new();
    readonly List<Button> _autocompleteButtons = new();
    int _autocompleteSelectedIndex = -1;
    int _autocompleteVisibleStart;
    int _autocompleteReplaceStart = -1;
    int _autocompleteReplaceEnd = -1;

    Tween? _fadeTween;
    float _fadeTimer;
    bool _faded;

    bool _dragging;
    bool _dragPending;
    bool _hasMoved;
    Vector2 _dragStartMouse;
    Vector2 _dragStartContainer;

    Control? _activePreview;
    string? _activePreviewMeta;

    float _networkCheckTimer;

    Font? _sharpFont;

    // Returns a high-quality version of Godot's default fallback font.
    // FontFile entries get per-font oversampling scaled to the window/viewport ratio;
    // SystemFont entries (used for CJK and other OS-provided glyphs) get MSDF enabled
    // so they render as resolution-independent vector shapes instead of upscaled bitmaps.
    // A final SystemFont+MSDF entry is appended as a safety net for any characters
    // that aren't covered by the built-in fallback chain.
    Font BuildSharpFont()
    {
        var windowSize = DisplayServer.WindowGetSize();
        float viewportWidth = (float)ProjectSettings.GetSetting("display/window/size/viewport_width");
        float oversampling = windowSize.X / viewportWidth * 2f;

        var root = WithSharpSettings(ThemeDB.Singleton.FallbackFont, oversampling);

        var fallbacks = root.Fallbacks;
        if (OS.GetName() == "Linux")
            AddLinuxFontFallbacks(fallbacks);

        using var systemFallback = new SystemFont { MultichannelSignedDistanceField = true, AllowSystemFallback = true };
        fallbacks.Add(systemFallback);
        root.Fallbacks = fallbacks;

        return root;
    }

    static void AddLinuxFontFallbacks(Godot.Collections.Array<Font> fallbacks)
    {
        var installed = OS.GetSystemFonts().ToHashSet(StringComparer.OrdinalIgnoreCase);
        int index = 0;
        foreach (string family in GetLinuxFontFamilies(TranslationServer.GetLocale()))
        {
            if (!installed.Remove(family))
                continue;

            // SystemFont chooses one name from FontNames. Separate resources form the glyph fallback chain.
            using var preferred = new SystemFont
            {
                FontNames = [family],
                MultichannelSignedDistanceField = true,
                AllowSystemFallback = false
            };
            fallbacks.Insert(index++, preferred);
        }
    }

    static string[] GetLinuxFontFamilies(string locale)
    {
        locale = locale.ToLowerInvariant().Replace('-', '_');
        (string notoRegion, string sourceHanFamily) = locale switch
        {
            _ when locale.StartsWith("ja", StringComparison.Ordinal) => ("JP", "Source Han Sans"),
            _ when locale.StartsWith("ko", StringComparison.Ordinal) => ("KR", "Source Han Sans K"),
            _ when locale.StartsWith("zh", StringComparison.Ordinal)
                && (locale.Contains("_hk") || locale.Contains("_mo")) => ("HK", "Source Han Sans HC"),
            _ when locale.StartsWith("zh", StringComparison.Ordinal)
                && (locale.Contains("hant") || locale.Contains("_tw")) => ("TC", "Source Han Sans TC"),
            _ => ("SC", "Source Han Sans SC")
        };

        return
        [
            "Noto Sans", "DejaVu Sans", "Liberation Sans",
            $"Noto Sans CJK {notoRegion}", sourceHanFamily,
            "Noto Sans CJK SC", "Noto Sans CJK TC", "Noto Sans CJK HK", "Noto Sans CJK JP", "Noto Sans CJK KR",
            "Microsoft YaHei"
        ];
    }

    // Duplicates a font and applies oversampling / MSDF to it and every entry in its
    // fallback chain so that all glyphs, regardless of which font actually provides
    // them, benefit from sharp rendering.
    static Font WithSharpSettings(Font source, float oversampling)
    {
        var dup = (Font)source.Duplicate();

        switch (dup)
        {
            case FontFile ff:
                ff.Oversampling = oversampling;
                break;
            case SystemFont sf:
                sf.MultichannelSignedDistanceField = true;
                break;
        }

        // A shallow Resource duplicate can share collection storage with the theme.
        var original = source.Fallbacks;
        var copies = new Godot.Collections.Array<Font>();
        foreach (var font in original)
        {
            using var copy = WithSharpSettings(font, oversampling);
            copies.Add(copy);
        }
        dup.Fallbacks = copies;

        return dup;
    }

    public override void _Ready()
    {
        Layer = 100;
        EmojiData.LoadAll();
        _sharpFont = BuildSharpFont();
        BuildUi();
        HideInput();
        CloseEmojiPopup();
        _chatContainer.Modulate = new Color(1, 1, 1, 0);
        _chatContainer.Hide();
        _faded = true;
        GetViewport().SizeChanged += OnChatViewportResized;
        GetWindow().FocusExited += OnWindowFocusExited;
        ChatLobbyNetwork.ServiceChanged += ManageNetworkLifecycle;
        ManageNetworkLifecycle();
    }

    public override void _ExitTree()
    {
        GetWindow().FocusExited -= OnWindowFocusExited;
        GetViewport().SizeChanged -= OnChatViewportResized;
        ChatLobbyNetwork.ServiceChanged -= ManageNetworkLifecycle;
        UseNetService(null, clearHistory: false);
        DismissPreview();
        _sharpFont?.Dispose();
        _sharpFont = null;
    }

    public override void _Process(double delta)
    {
        _networkCheckTimer -= (float)delta;
        if (_networkCheckTimer <= 0f)
        {
            _networkCheckTimer = NetworkCheckInterval;
            ManageNetworkLifecycle();
        }

        if (!_inputActive && !_dragging && !_dragPending)
        {
            _fadeTimer -= (float)delta;
            if (_fadeTimer <= 0f && !_faded)
                FadeOut();
        }

        UpdatePreviewPosition();
        if (_autocompleteOpen)
            PositionAutocompletePopup();
    }

    public override void _Input(InputEvent evt)
    {
        if (evt is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left, AltPressed: true })
        {
            if (TrySendHoveredItemLink())
                GetViewport().SetInputAsHandled();
            return;
        }

        if (HandleDragInput(evt))
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (evt is not InputEventKey key)
            return;

        // Match a consumed shortcut's release (and key repeat) to its press.
        if (_consumedKey == key.Keycode && (!key.Pressed || key.Echo))
        {
            if (!key.Pressed) _consumedKey = null;
            GetViewport().SetInputAsHandled();
            return;
        }
        if (!key.Pressed)
            return;

        if (_inputActive)
        {
            if (GameUiOwnsKeyboard())
            {
                CloseInput(interrupted: true);
                return;
            }
            RestoreChatAfterHandFocus();
            var owner = GetViewport().GuiGetFocusOwner();
            if (owner != null && !IsAncestorOf(owner))
            {
                // A dialog or another mod now owns keyboard input.
                CloseInput(interrupted: true);
                return;
            }
            if (owner == null && !_emojiOpen)
                FocusEditor();
            if (_chatInput.HasImeText())
                return;
            if (owner is BaseButton && key.Keycode is Key.Enter or Key.KpEnter)
                return;
            if (!_emojiOpen && HandleAutocompleteInput(key))
            {
                if (key.Keycode is Key.Enter or Key.KpEnter or Key.Escape)
                    _consumedKey = key.Keycode;
                GetViewport().SetInputAsHandled();
                return;
            }

            if (key.Keycode == Key.Escape)
            {
                _consumedKey = key.Keycode;
                if (_emojiOpen)
                    CloseEmojiPopup();
                else
                    CloseInput();
                GetViewport().SetInputAsHandled();
            }
            else if (key.Keycode == Key.Enter || key.Keycode == Key.KpEnter)
            {
                _consumedKey = key.Keycode;
                if (SubmitMessage())
                    CloseInput();
                GetViewport().SetInputAsHandled();
            }
            return;
        }

        if (!key.Echo && ModConfigBridge.MatchesChatShortcut(key) && !GameUiOwnsKeyboard())
        {
            var focused = GetViewport().GuiGetFocusOwner();
            if (focused is TextEdit or LineEdit)
                return;

            _consumedKey = key.Keycode;
            OpenInput();
            GetViewport().SetInputAsHandled();
        }
    }

    // Both the game and ModConfig capture new bindings in the settings screen.
    static bool GameUiOwnsKeyboard()
    {
        if (NDevConsole.IsConsoleVisible || NModalContainer.Instance?.OpenModal != null)
            return true;
        return NGame.Instance?.RootSceneContainer?.CurrentScene switch
        {
            NMainMenu menu => menu.SubmenuStack?.Peek() is NSettingsScreen,
            NRun run => run.GlobalUi?.SubmenuStack?.Stack?.Peek() is NSettingsScreen,
            _ => false
        };
    }

    void OnWindowFocusExited()
    {
        _dragging = false;
        _dragPending = false;
        _consumedKey = null;
    }

    public override void _UnhandledKeyInput(InputEvent evt)
    {
        if (_inputActive && _chatInput.HasFocus())
            GetViewport().SetInputAsHandled();
    }

    #region UI Construction

    void BuildUi()
    {
        _root = new Control
        {
            Name = "ChatRoot",
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        AddChild(_root);
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        _chatContainer = new Control
        {
            Name = "ChatContainer",
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _root.AddChild(_chatContainer);
        AnchorChatContainer();

        _messagePanel = new PanelContainer
        {
            Name = "MessagePanel",
            MouseFilter = Control.MouseFilterEnum.Pass
        };
        ApplyPanelStyle(_messagePanel, BgColor, 6);
        _messagePanel.Position = Vector2.Zero;
        _messagePanel.Size = new Vector2(PanelWidth, MessageAreaHeight);
        _chatContainer.AddChild(_messagePanel);

        _scroll = new ScrollContainer
        {
            Name = "ScrollContainer",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _messagePanel.AddChild(_scroll);

        _messageList = new VBoxContainer
        {
            Name = "MessageList",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _messageList.AddThemeConstantOverride("separation", 4);
        _scroll.AddChild(_messageList);

        _scroll.GetVScrollBar().Changed += OnScrollRangeChanged;

        _inputBar = new PanelContainer
        {
            Name = "InputBar",
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        ApplyPanelStyle(_inputBar, InputBgColor, 6);
        _inputBar.Position = new Vector2(0, MessageAreaHeight + 4);
        _inputBar.Size = new Vector2(PanelWidth, InputBarHeight);
        _chatContainer.AddChild(_inputBar);

        var hbox = new HBoxContainer
        {
            Name = "InputHBox",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        hbox.AddThemeConstantOverride("separation", 4);
        _inputBar.AddChild(hbox);

        _chatInput = new ChatLineEdit
        {
            Name = "ChatInput",
            PlaceholderText = L10n.Get("input_placeholder"),
            MaxLength = MaxInputLength,
            CaretBlink = true,
            ContextMenuEnabled = false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        ApplyInputStyle(_chatInput);
        _chatInput.TextChanged += OnChatInputTextChanged;
        _chatInput.FocusExited += () =>
        {
            if (_inputActive) Callable.From(RestoreChatAfterHandFocus).CallDeferred();
        };
        hbox.AddChild(_chatInput);

        _emojiButton = new Button
        {
            Name = "EmojiButton",
            CustomMinimumSize = new Vector2(InputBarHeight - 4, InputBarHeight - 4),
            TooltipText = "Emoji",
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        ApplyEmojiButtonStyle(_emojiButton);
        if (EmojiData.TryGetTexture("smile", out var smileTex))
        {
            var icon = new TextureRect
            {
                Texture = smileTex,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(20, 20),
                MouseFilter = Control.MouseFilterEnum.Ignore,
                LayoutMode = 1,
                AnchorsPreset = (int)Control.LayoutPreset.Center
            };
            _emojiButton.AddChild(icon);
        }
        _emojiButton.Pressed += OnEmojiButtonPressed;
        hbox.AddChild(_emojiButton);

        BuildEmojiPopup();
        BuildAutocompletePopup();
        _messagePanel.Visible = false;
    }

    void BuildEmojiPopup()
    {
        _emojiOverlay = new Control
        {
            Name = "EmojiOverlay",
            MouseFilter = Control.MouseFilterEnum.Stop,
            Visible = false
        };
        var overlayStyle = new StyleBoxEmpty();
        _emojiOverlay.AddThemeStyleboxOverride("panel", overlayStyle);
        _emojiOverlay.GuiInput += OnOverlayInput;
        _root.AddChild(_emojiOverlay);
        _emojiOverlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        _emojiPopup = new PanelContainer
        {
            Name = "EmojiPopup",
            Visible = false
        };
        ApplyPanelStyle(_emojiPopup, InputBgColor, 8);
        _root.AddChild(_emojiPopup);

        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 4);
        margin.AddThemeConstantOverride("margin_right", 4);
        margin.AddThemeConstantOverride("margin_top", 4);
        margin.AddThemeConstantOverride("margin_bottom", 4);
        _emojiPopup.AddChild(margin);

        _emojiGrid = new GridContainer
        {
            Name = "EmojiGrid",
            Columns = EmojiColumns,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _emojiGrid.AddThemeConstantOverride("h_separation", 2);
        _emojiGrid.AddThemeConstantOverride("v_separation", 2);
        margin.AddChild(_emojiGrid);

        Color tint = GetLocalPlayerColor();

        foreach (var (name, _) in EmojiData.Emojis)
        {
            if (!EmojiData.TryGetTexture(name, out var tex)) continue;

            var btn = new TextureButton
            {
                Name = $"Emoji_{name}",
                CustomMinimumSize = new Vector2(EmojiButtonSize, EmojiButtonSize),
                StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered,
                TextureNormal = tex,
                Modulate = tint,
                MouseFilter = Control.MouseFilterEnum.Stop,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            var emojiName = name;
            btn.Pressed += () => OnEmojiSelected(emojiName);
            _emojiGrid.AddChild(btn);
        }
    }

    void BuildAutocompletePopup()
    {
        _autocompletePopup = new PanelContainer
        {
            Name = "AutocompletePopup",
            Visible = false
        };
        ApplyPanelStyle(_autocompletePopup, InputBgColor, 8);
        _root.AddChild(_autocompletePopup);

        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 4);
        margin.AddThemeConstantOverride("margin_right", 4);
        margin.AddThemeConstantOverride("margin_top", 4);
        margin.AddThemeConstantOverride("margin_bottom", 4);
        _autocompletePopup.AddChild(margin);

        _autocompleteList = new VBoxContainer
        {
            Name = "AutocompleteList",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _autocompleteList.AddThemeConstantOverride("separation", 2);
        margin.AddChild(_autocompleteList);
    }

    void PositionEmojiPopup()
    {
        float popupW = PanelWidth;
        int rows = (EmojiData.Emojis.Length + EmojiColumns - 1) / EmojiColumns;
        float popupH = rows * (EmojiButtonSize + 2) + 8 + 16;

        PositionPopup(_emojiPopup, new Vector2(popupW, popupH));
    }

    void PositionAutocompletePopup()
    {
        int visibleCount = GetVisibleAutocompleteCount();
        float popupH = visibleCount * (AutocompleteItemHeight + 2f) + 18f;
        PositionPopup(_autocompletePopup, new Vector2(PanelWidth, popupH));
    }

    void PositionPopup(Control popup, Vector2 size)
    {
        popup.Size = size;
        var position = _chatContainer.Position;
        float below = position.Y + _chatContainer.Size.Y + 4;
        position.Y = below + popup.Size.Y <= GetViewport().GetVisibleRect().Size.Y
            ? below : position.Y - popup.Size.Y - 4;
        popup.Position = ClampToViewport(position, popup.Size);
    }

    Vector2 ClampToViewport(Vector2 position, Vector2 size) =>
        position.Clamp(Vector2.Zero, (GetViewport().GetVisibleRect().Size - size).Max(Vector2.Zero));

    void OnChatViewportResized()
    {
        if (_hasMoved)
            _chatContainer.Position = ClampToViewport(_chatContainer.Position, _chatContainer.Size);
        else
            AnchorChatContainer();
        if (_emojiOpen) PositionEmojiPopup();
        if (_autocompleteOpen) PositionAutocompletePopup();
    }

    void AnchorChatContainer()
    {
        float totalHeight = MessageAreaHeight + 4 + InputBarHeight;
        var viewport = GetViewport().GetVisibleRect().Size;
        _chatContainer.Size = new Vector2(PanelWidth, totalHeight);
        _chatContainer.Position = ClampToViewport(new Vector2(viewport.X - PanelWidth - Margin, TopOffset),
            _chatContainer.Size);
    }

    static void ApplyPanelStyle(PanelContainer panel, Color bgColor, int cornerRadius)
    {
        var style = new StyleBoxFlat
        {
            BgColor = bgColor,
            CornerRadiusTopLeft = cornerRadius,
            CornerRadiusTopRight = cornerRadius,
            CornerRadiusBottomLeft = cornerRadius,
            CornerRadiusBottomRight = cornerRadius,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 6,
            ContentMarginBottom = 6
        };
        panel.AddThemeStyleboxOverride("panel", style);
    }

    void ApplyInputStyle(LineEdit input)
    {
        var normal = new StyleBoxFlat
        {
            BgColor = new Color(0f, 0f, 0f, 0.3f),
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
            BorderColor = InputBorderColor,
            BorderWidthBottom = 1,
            BorderWidthTop = 1,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 4,
            ContentMarginBottom = 4
        };
        input.AddThemeStyleboxOverride("normal", normal);
        input.AddThemeStyleboxOverride("focus", normal);
        input.AddThemeColorOverride("font_color", Colors.White);
        input.AddThemeColorOverride("font_placeholder_color", PlaceholderColor);
        if (_sharpFont != null) input.AddThemeFontOverride("font", _sharpFont);
        input.AddThemeFontSizeOverride("font_size", FontSize);
    }

    static void ApplyEmojiButtonStyle(Button button)
    {
        var normal = new StyleBoxFlat
        {
            BgColor = new Color(0f, 0f, 0f, 0.2f),
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4
        };
        var hover = new StyleBoxFlat
        {
            BgColor = new Color(0.15f, 0.15f, 0.25f, 0.8f),
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4
        };
        var pressed = new StyleBoxFlat
        {
            BgColor = new Color(0.1f, 0.1f, 0.2f, 0.9f),
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4
        };
        button.AddThemeStyleboxOverride("normal", normal);
        button.AddThemeStyleboxOverride("hover", hover);
        button.AddThemeStyleboxOverride("pressed", pressed);
        button.AddThemeStyleboxOverride("focus", normal);
    }

    #endregion

    #region Input State

    void OpenInput()
    {
        _returnFocus = GetViewport().GuiGetFocusOwner();
        FadeIn();
        _inputActive = true;
        _inputBar.Visible = true;
        _inputBar.MouseFilter = Control.MouseFilterEnum.Stop;
        _chatInput.PlaceholderText = L10n.Get("input_placeholder");
        CloseAutocompletePopup();
        FocusEditor();
    }

    void FocusEditor()
    {
        _chatInput.GrabFocus();
        _chatInput.Edit();
    }

    void RestoreChatAfterHandFocus()
    {
        if (!_inputActive || !IsInsideTree())
            return;
        // At turn start the game focuses the hand even if the player is editing.
        var owner = GetViewport().GuiGetFocusOwner();
        if (owner is null or LineEdit or TextEdit || owner.GetAncestorOfType<NPlayerHand>() == null)
            return;
        _returnFocus = owner;
        FocusEditor();
    }

    void CloseInput(bool interrupted = false)
    {
        _inputActive = false;
        CloseEmojiPopup();
        _chatInput.ReleaseFocus();
        HideInput();
        ResetFadeTimer();
        if (!interrupted)
            _chatInput.Text = string.Empty;
        if (!interrupted && GetViewport().GuiGetFocusOwner() == null && GodotObject.IsInstanceValid(_returnFocus)
            && _returnFocus!.IsVisibleInTree() && !_returnFocus.IsQueuedForDeletion()
            && _returnFocus.FocusMode != Control.FocusModeEnum.None)
            _returnFocus.GrabFocus();
        _returnFocus = null;
    }

    void HideInput()
    {
        _inputBar.Visible = false;
        _inputBar.MouseFilter = Control.MouseFilterEnum.Ignore;
        CloseAutocompletePopup();
    }

    #endregion

    #region Dragging

    // Returns true when the event was used for dragging and must not reach the GUI.
    bool HandleDragInput(InputEvent evt) => evt switch
    {
        InputEventMouseButton { ButtonIndex: MouseButton.Left } btn =>
            btn.Pressed ? HandleDragPress(btn.Position) : HandleDragRelease(),
        InputEventMouseMotion motion => HandleDragMotion(motion.Position),
        _ => false
    };

    bool HandleDragPress(Vector2 mouse)
    {
        if (_faded || (_emojiOpen && !_emojiPopup.GetGlobalRect().HasPoint(mouse)))
            return false;

        var hovered = GetViewport().GuiGetHoveredControl();
        if (hovered == null || !IsAncestorOf(hovered))
            return false;

        // The message area has no clickable controls (except the scrollbar), so a
        // press there starts dragging right away and is consumed to avoid
        // click-through to the game underneath.
        if (_messagePanel.Visible
            && _messagePanel.GetGlobalRect().HasPoint(mouse)
            && !IsOnScrollBar(mouse))
        {
            BeginDrag(mouse);
            return true;
        }

        // Areas with interactive controls (emoji buttons, input bar) use a small
        // movement threshold instead, so plain clicks still reach the controls.
        if (IsInDeferredDragArea(mouse))
        {
            _dragPending = true;
            _dragStartMouse = mouse;
            _dragStartContainer = _chatContainer.Position;
        }

        return false;
    }

    bool HandleDragMotion(Vector2 mouse)
    {
        if (_dragging)
        {
            UpdateDrag(mouse);
            return true;
        }

        if (_dragPending && mouse.DistanceTo(_dragStartMouse) >= DragThreshold)
        {
            _dragging = true;
            _dragPending = false;
            UpdateDrag(mouse);
            return true;
        }

        return false;
    }

    bool HandleDragRelease()
    {
        _dragPending = false;
        if (!_dragging)
            return false;

        _dragging = false;
        ResetFadeTimer();
        // Consume the release so controls under the cursor don't fire a click.
        return true;
    }

    void BeginDrag(Vector2 mouse)
    {
        _dragging = true;
        _dragPending = false;
        _dragStartMouse = mouse;
        _dragStartContainer = _chatContainer.Position;
        ResetFadeTimer();
    }

    void UpdateDrag(Vector2 mouse)
    {
        var target = _dragStartContainer + (mouse - _dragStartMouse);
        _chatContainer.Position = ClampToViewport(target, _chatContainer.Size);
        _hasMoved = true;

        if (_emojiOpen)
            PositionEmojiPopup();

        ResetFadeTimer();
    }

    bool IsOnScrollBar(Vector2 mouse)
    {
        var vbar = _scroll.GetVScrollBar();
        return vbar.Visible && vbar.GetGlobalRect().HasPoint(mouse);
    }

    bool IsInDeferredDragArea(Vector2 mouse)
    {
        if (_emojiOpen && _emojiPopup.GetGlobalRect().HasPoint(mouse))
            return true;

        // Input bar background and emoji button; the text field is excluded so
        // dragging there still selects text.
        return _inputActive
            && _inputBar.Visible
            && _inputBar.GetGlobalRect().HasPoint(mouse)
            && !_chatInput.GetGlobalRect().HasPoint(mouse);
    }

    #endregion

    #region Autocomplete

    void OnChatInputTextChanged(string _)
    {
        if (_inputActive && !_chatInput.HasImeText())
            RefreshAutocomplete(forceOpen: false);
    }

    bool HandleAutocompleteInput(InputEventKey key)
    {
        switch (key.Keycode)
        {
            case Key.Tab:
                return HandleAutocompleteTab(key.ShiftPressed);
            case Key.Up:
                if (!_autocompleteOpen) return false;
                MoveAutocompleteSelection(-1);
                return true;
            case Key.Down:
                if (!_autocompleteOpen) return false;
                MoveAutocompleteSelection(1);
                return true;
            case Key.Enter:
            case Key.KpEnter:
                if (!_autocompleteOpen || _autocompleteSelectedIndex < 0) return false;
                AcceptAutocompleteSelection(_autocompleteSelectedIndex);
                return true;
            case Key.Escape:
                if (!_autocompleteOpen) return false;
                CloseAutocompletePopup();
                return true;
            default:
                return false;
        }
    }

    bool HandleAutocompleteTab(bool reverse)
    {
        bool wasOpen = _autocompleteOpen;
        if (!RefreshAutocomplete(forceOpen: true))
            return false;

        if (!wasOpen || _autocompleteSelectedIndex < 0)
            _autocompleteSelectedIndex = 0;
        else
            MoveAutocompleteSelection(reverse ? -1 : 1);

        RefreshAutocompleteButtons();
        return true;
    }

    bool RefreshAutocomplete(bool forceOpen)
    {
        if (!TryGetAutocompleteContext(out int replaceStart, out int replaceEnd, out string prefix, out bool explicitSearch))
        {
            if (_autocompleteOpen) CloseAutocompletePopup();
            return false;
        }
        if (!explicitSearch && !forceOpen && !_autocompleteOpen)
            return false;

        var matches = ChatItemLink.FindAutocompleteEntries(prefix);
        if (matches.Count == 0)
        {
            CloseAutocompletePopup();
            return false;
        }

        ItemLinkData? selectedLink = _autocompleteSelectedIndex >= 0
            && _autocompleteSelectedIndex < _autocompleteResults.Count
            ? _autocompleteResults[_autocompleteSelectedIndex].Link
            : null;

        _autocompleteReplaceStart = replaceStart;
        _autocompleteReplaceEnd = replaceEnd;
        _autocompleteResults.Clear();
        _autocompleteResults.AddRange(matches);
        _autocompleteSelectedIndex = selectedLink is null
            ? 0
            : _autocompleteResults.FindIndex(entry => entry.Link == selectedLink.Value);
        if (_autocompleteSelectedIndex < 0)
            _autocompleteSelectedIndex = 0;

        EnsureAutocompleteSelectionVisible();

        OpenAutocompletePopup();

        return true;
    }

    bool TryGetAutocompleteContext(out int replaceStart, out int replaceEnd, out string prefix, out bool explicitSearch)
    {
        replaceStart = -1;
        replaceEnd = -1;
        prefix = string.Empty;
        explicitSearch = false;

        string text = _chatInput.Text;
        int caret = GetUtf16Index(text, _chatInput.CaretColumn);
        if (caret == 0)
            return false;

        int at = text.LastIndexOf('@', caret - 1);
        explicitSearch = at >= 0 && (at == 0 || char.IsWhiteSpace(text[at - 1]))
            && text.AsSpan(at + 1, caret - at - 1).IndexOfAny('[', ']') < 0;
        int start = caret;
        if (explicitSearch)
            start = at;
        else
        {
            while (start > 0 && !char.IsWhiteSpace(text[start - 1]))
                start--;
        }

        int end = caret;
        while (end < text.Length && !char.IsWhiteSpace(text[end]))
            end++;

        prefix = text[(explicitSearch ? start + 1 : start)..caret].Trim();
        if (!explicitSearch && prefix.Length == 0)
            return false;

        replaceStart = start;
        replaceEnd = end;
        return true;
    }

    static int GetUtf16Index(string text, int caretColumn)
    {
        int index = 0;
        // Godot LineEdit uses Unicode code points. C# string ranges use UTF-16 code units.
        foreach (var rune in text.EnumerateRunes())
        {
            if (caretColumn-- <= 0) break;
            index += rune.Utf16SequenceLength;
        }
        return index;
    }

    void OpenAutocompletePopup()
    {
        _autocompleteOpen = true;
        PositionAutocompletePopup();
        RefreshAutocompleteButtons();
        _autocompletePopup.Visible = true;
    }

    void CloseAutocompletePopup()
    {
        _autocompleteOpen = false;
        _autocompletePopup.Visible = false;
        _autocompleteResults.Clear();
        _autocompleteSelectedIndex = -1;
        _autocompleteVisibleStart = 0;
        _autocompleteReplaceStart = -1;
        _autocompleteReplaceEnd = -1;

        ClearAutocompleteButtons();
    }

    void RefreshAutocompleteButtons()
    {
        ClearAutocompleteButtons();

        int visibleStart = GetAutocompleteVisibleStart();
        int visibleEnd = Math.Min(visibleStart + AutocompleteMaxResults, _autocompleteResults.Count);

        for (int i = visibleStart; i < visibleEnd; i++)
        {
            int index = i;
            var entry = _autocompleteResults[i];
            string displayName = ChatItemLink.IsAutocompleteTitleAmbiguous(entry.DisplayName)
                ? $"{entry.DisplayName} ({entry.Link.ModelIdStr})"
                : entry.DisplayName;
            var button = new Button
            {
                Text = $"[{ChatItemLink.GetAutocompleteTypeLabel(entry.Link.Type)}] {displayName}",
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(PanelWidth - 16f, AutocompleteItemHeight),
                FocusMode = Control.FocusModeEnum.None,
                ClipText = true,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand
            };
            ApplyAutocompleteButtonStyle(
                button,
                i == _autocompleteSelectedIndex,
                ChatItemLink.GetRarityColor(entry.Link));
            if (_sharpFont != null) button.AddThemeFontOverride("font", _sharpFont);
            button.AddThemeFontSizeOverride("font_size", AutocompleteFontSize);
            button.Pressed += () => AcceptAutocompleteSelection(index);
            _autocompleteList.AddChild(button);
            _autocompleteButtons.Add(button);
        }
    }

    void ClearAutocompleteButtons()
    {
        foreach (var button in _autocompleteButtons)
        {
            _autocompleteList.RemoveChild(button);
            button.QueueFree();
        }
        _autocompleteButtons.Clear();
    }

    void ApplyAutocompleteButtonStyle(Button button, bool selected, Color textColor)
    {
        var normal = new StyleBoxFlat
        {
            BgColor = selected ? new Color(0.22f, 0.27f, 0.4f, 0.95f) : new Color(0f, 0f, 0f, 0.2f),
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 4,
            ContentMarginBottom = 4
        };
        var hover = new StyleBoxFlat
        {
            BgColor = new Color(0.18f, 0.23f, 0.34f, 0.95f),
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 4,
            ContentMarginBottom = 4
        };

        button.AddThemeStyleboxOverride("normal", normal);
        button.AddThemeStyleboxOverride("hover", hover);
        button.AddThemeStyleboxOverride("pressed", hover);
        button.AddThemeStyleboxOverride("focus", normal);
        button.AddThemeColorOverride("font_color", textColor);
        button.AddThemeColorOverride("font_hover_color", textColor);
        button.AddThemeColorOverride("font_pressed_color", textColor);
        button.AddThemeColorOverride("font_focus_color", textColor);
    }

    void MoveAutocompleteSelection(int delta)
    {
        if (_autocompleteResults.Count == 0)
            return;

        _autocompleteSelectedIndex = (_autocompleteSelectedIndex + delta + _autocompleteResults.Count)
            % _autocompleteResults.Count;
        EnsureAutocompleteSelectionVisible();
        RefreshAutocompleteButtons();
    }

    void AcceptAutocompleteSelection(int index)
    {
        if (index < 0 || index >= _autocompleteResults.Count)
            return;

        var entry = _autocompleteResults[index];
        if (!TryGetAutocompleteContext(out int start, out int end, out string prefix, out _)
            || start != _autocompleteReplaceStart || end != _autocompleteReplaceEnd
            || !entry.DisplayName.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase))
        {
            CloseAutocompletePopup();
            return;
        }

        string text = _chatInput.Text;
        string replacement = ChatItemLink.FormatLocalizedShortcut(entry);
        if (end == text.Length)
            replacement += " ";

        CloseAutocompletePopup();
        string beforeCaret = text[..start] + replacement;
        string completed = beforeCaret + text[end..];
        if (completed.EnumerateRunes().Count() > _chatInput.MaxLength)
            return;

        _chatInput.Text = completed;
        _chatInput.CaretColumn = beforeCaret.EnumerateRunes().Count();
        _chatInput.GrabFocus();
        _chatInput.Edit();
    }

    int GetVisibleAutocompleteCount() => Math.Min(_autocompleteResults.Count, AutocompleteMaxResults);

    int GetAutocompleteVisibleStart()
    {
        int visibleCount = GetVisibleAutocompleteCount();
        if (visibleCount == 0)
            return 0;

        int maxStart = Math.Max(0, _autocompleteResults.Count - visibleCount);
        return Math.Clamp(_autocompleteVisibleStart, 0, maxStart);
    }

    void EnsureAutocompleteSelectionVisible()
    {
        int visibleCount = GetVisibleAutocompleteCount();
        if (visibleCount == 0 || _autocompleteSelectedIndex < 0)
        {
            _autocompleteVisibleStart = 0;
            return;
        }

        if (_autocompleteSelectedIndex < _autocompleteVisibleStart)
        {
            _autocompleteVisibleStart = _autocompleteSelectedIndex;
            return;
        }

        if (_autocompleteSelectedIndex >= _autocompleteVisibleStart + visibleCount)
            _autocompleteVisibleStart = _autocompleteSelectedIndex - visibleCount + 1;

        int maxStart = Math.Max(0, _autocompleteResults.Count - visibleCount);
        _autocompleteVisibleStart = Math.Clamp(_autocompleteVisibleStart, 0, maxStart);
    }

    #endregion

    #region Emoji Popup

    void OnEmojiButtonPressed()
    {
        if (_emojiOpen)
            CloseEmojiPopup();
        else
            OpenEmojiPopup();
    }

    void OpenEmojiPopup()
    {
        CloseAutocompletePopup();
        _emojiOpen = true;
        PositionEmojiPopup();
        UpdateEmojiTint();
        _emojiOverlay.Visible = true;
        _emojiPopup.Visible = true;
    }

    void CloseEmojiPopup()
    {
        bool resumeEditing = _emojiOpen && _inputActive;
        _emojiOpen = false;
        _emojiOverlay.Visible = false;
        _emojiPopup.Visible = false;
        if (resumeEditing)
            FocusEditor();
    }

    void OnOverlayInput(InputEvent evt)
    {
        if (evt is InputEventMouseButton { Pressed: true })
        {
            CloseEmojiPopup();
            GetViewport().SetInputAsHandled();
        }
    }

    void OnEmojiSelected(string emojiName)
    {
        CloseEmojiPopup();
        string emojiText = $":{emojiName}:";
        SendText(emojiText);
    }

    void UpdateEmojiTint()
    {
        Color tint = GetLocalPlayerColor();
        foreach (var child in _emojiGrid.GetChildren())
        {
            if (child is TextureButton btn)
                btn.Modulate = tint;
        }
    }

    #endregion

    #region Messaging

    bool SubmitMessage()
    {
        string text = _chatInput.Text.Trim();
        // Shortcut replacement is a nice-to-have; never let it block sending the message.
        try { text = ChatItemLink.ReplaceLocalizedItemShortcuts(text); }
        catch { }
        return string.IsNullOrEmpty(text) || SendText(text);
    }

    bool SendText(string text)
    {
        var previous = _netService;
        ManageNetworkLifecycle();
        if (previous is not null && !ReferenceEquals(previous, _netService))
            return false;

        if (_netService is { } netService)
        {
            ulong senderId;
            try
            {
                senderId = netService.NetId;
                netService.SendMessage(new ChatMessage { text = text });
                if (!ReferenceEquals(_netService, netService) || !netService.IsConnected)
                    return false;
            }
            catch (Exception ex)
            {
                GD.PushWarning($"[Typing] Could not send chat to the current room: {ex.Message}");
                return false;
            }
            AddChatEntry(senderId, text);
        }
        else
        {
            ulong localId = 0;
            try { localId = PlatformUtil.GetLocalPlayerId(PlatformUtil.PrimaryPlatform); }
            catch { }
            AddChatEntry(localId, text);
        }
        return true;
    }

    void HandleChatMessage(long generation, ChatMessage message, ulong senderId)
    {
        if (generation != _networkGeneration || string.IsNullOrWhiteSpace(message.text))
            return;
        CallDeferred(MethodName.DeferredAppendMessage, generation, unchecked((long)senderId), message.text);
    }

    void DeferredAppendMessage(long generation, long senderId, string text)
    {
        if (generation == _networkGeneration && _netService is { IsConnected: true } && IsInsideTree())
            AddChatEntry(unchecked((ulong)senderId), text);
    }

    void AddChatEntry(ulong senderId, string text)
    {
        _messagePanel.Visible = true;

        string playerName = GetPlayerName(senderId);
        Color nameColor = GetPlayerColor(senderId);

        bool isEmoji = EmojiData.IsEmoji(text, out _, out var emojiTex);
        var segments = isEmoji ? null : ChatItemLink.Parse(text);
        bool hasMeta = segments?.Any(segment => segment is LinkSegment or PowerSegment) == true;

        var label = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false,
            MouseFilter = hasMeta ? Control.MouseFilterEnum.Pass : Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        if (_sharpFont != null) label.AddThemeFontOverride("normal_font", _sharpFont);
        label.AddThemeFontSizeOverride("normal_font_size", FontSize);
        label.AddThemeColorOverride("default_color", Colors.White);

        label.PushColor(nameColor);
        label.AddText(playerName);
        label.Pop();

        if (isEmoji)
        {
            label.AddText(": ");
            label.AddImage(emojiTex, EmojiDisplaySize, EmojiDisplaySize, nameColor);
        }
        else
        {
            AppendMessageSegments(label, segments!);
        }

        if (hasMeta)
        {
            label.MetaHoverStarted += meta => OnMetaHoverStarted(meta.AsString());
            label.MetaHoverEnded += meta => OnMetaHoverEnded(meta.AsString());
        }

        _messageList.AddChild(label);
        _messageLabels.Add(label);

        while (_messageLabels.Count > MaxMessages)
        {
            var oldest = _messageLabels[0];
            _messageLabels.RemoveAt(0);
            oldest.QueueFree();
        }

        _pendingScroll = true;
        FadeIn();
        ResetFadeTimer();
    }

    static void AppendMessageSegments(RichTextLabel label, List<MessageSegment> segments)
    {
        label.AddText(segments.FirstOrDefault() switch
        {
            LinkSegment link => $" {ChatItemLink.GetItemTypeLabel(link.Link.Type)}: ",
            PowerSegment or TargetSegment => " ",
            _ => ": "
        });

        foreach (var segment in segments)
        {
            switch (segment)
            {
                case TextSegment text:
                    label.AddText(text.Text);
                    break;
                case LinkSegment item:
                    AppendLinkedText(label, item.Link.MetaTag, ChatItemLink.GetRarityColor(item.Link), item.DisplayName);
                    break;
                case PowerSegment status:
                    var power = status.Power;
                    AppendCreatureMessage(label, "power_status", power.CreatureName, power.CreatureColorHex);
                    bool isPlayer = !power.CreatureColorHex.Equals("FF5555", StringComparison.OrdinalIgnoreCase);
                    string applier = Uri.EscapeDataString(power.ApplierName);
                    string creature = Uri.EscapeDataString(power.CreatureName);
                    string meta = FormattableString.Invariant($"power:{power.PowerIdStr}:{power.Amount}:{(isPlayer ? 1 : 0)}:{applier}:{creature}");
                    string amount = power.Amount == 0 ? "" : $"{power.Amount}";
                    AppendLinkedText(label, meta, ChatItemLink.GetPowerColor(power), status.DisplayName + amount);
                    break;
                case TargetSegment target:
                    AppendCreatureMessage(label, "target_alert", target.Target.CreatureName, target.Target.CreatureColorHex);
                    break;
            }
        }
    }

    static void AppendCreatureMessage(RichTextLabel label, string translation, string creature, string color)
    {
        var parts = L10n.Get(translation).Split("{creature}", 2, StringSplitOptions.None);
        label.AddText(parts[0]);
        label.PushColor(new Color(color));
        label.AddText(creature);
        label.Pop();
        if (parts.Length > 1) label.AddText(parts[1]);
    }

    static void AppendLinkedText(RichTextLabel label, string meta, Color color, string title)
    {
        label.PushMeta(meta);
        label.PushColor(color);
        label.AddText($"[{title}]");
        label.Pop();
        label.Pop();
    }

    void OnScrollRangeChanged()
    {
        if (_pendingScroll)
        {
            _scroll.ScrollVertical = (int)_scroll.GetVScrollBar().MaxValue;
            _pendingScroll = false;
        }
    }

    #endregion

    #region Item Link Sending

    bool TrySendHoveredItemLink()
    {
        var hovered = GetViewport().GuiGetHoveredControl();
        if (hovered is null) return false;
        if (hovered.IsAncestorOf(_root) || _root.IsAncestorOf(hovered) || hovered == _root)
            return false;

        for (Node? current = hovered; current is not null; current = current.GetParent())
        {
            string? link;
            try
            {
                link = current switch
                {
                    NPower { Model: { IsMutable: true, Owner: { } owner } power } => ChatItemLink.EncodePower(power, owner),
                    NCard { Visibility: ModelVisibility.Visible, Model: { } card } => ChatItemLink.EncodeCard(card),
                    NCardHolder { CardNode: null or { Visibility: ModelVisibility.Visible }, CardModel: { } card } => ChatItemLink.EncodeCard(card),
                    NPotionHolder { Potion.Model: { } potion } => ChatItemLink.EncodePotion(potion),
                    NRelicInventoryHolder { Relic.Model: { } relic } => ChatItemLink.EncodeRelic(relic),
                    NCreature { Entity: { } creature } => ChatItemLink.EncodeTarget(creature),
                    _ => GetScreenItemLink(current)
                };
            }
            catch
            {
                // Third-party nodes can still be initializing when hovered.
                continue;
            }

            if (link is null) continue;
            SendText(link);
            return true;
        }

        return false;
    }

    // Keep optional screen APIs separate from inventory sharing on older releases.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static string? GetScreenItemLink(Node node) => node switch
    {
        NDeckHistoryEntry { Card: { } card } => ChatItemLink.EncodeCard(card),
        NMerchantSlot { Entry: MerchantCardEntry { CreationResult.Card: { } card } } => ChatItemLink.EncodeCard(card),
        NMerchantSlot { Entry: MerchantPotionEntry { Model: { } potion } } => ChatItemLink.EncodePotion(potion),
        NMerchantSlot { Entry: MerchantRelicEntry { Model: { } relic } } => ChatItemLink.EncodeRelic(relic),
        NRewardButton { Reward: PotionReward { SuccessfullySelected: false, Potion: { } potion } } => ChatItemLink.EncodePotion(potion),
        NRewardButton { Reward: RelicReward { SuccessfullySelected: false, Relic: { } relic } } => ChatItemLink.EncodeRelic(relic),
        NRelicCollectionEntry { ModelVisibility: ModelVisibility.Visible, relic: { } relic } => ChatItemLink.EncodeRelic(relic),
        NRelicBasicHolder { Relic.Model: { } relic } => ChatItemLink.EncodeRelic(relic),
        NTreasureRoomRelicHolder { Relic.Model: { } relic } => ChatItemLink.EncodeRelic(relic),
        _ => null
    };

    #endregion

    #region Item Link Preview

    void OnMetaHoverStarted(string meta)
    {
        if (_faded) return;
        if (meta == _activePreviewMeta) return;

        DismissPreview();

        Control? preview = null;
        try
        {
            ItemLinkData link = default;
            bool isCard = false;
            if (TryParsePowerMeta(meta, out var powerData, out bool isPlayer))
            {
                preview = CreatePowerPreview(powerData, isPlayer);
            }
            else if (ChatItemLink.TryParseMeta(meta, out link))
            {
                isCard = link.Type == ItemLinkType.Card;
                preview = link.Type switch
                {
                    ItemLinkType.Card => InstantiateCardContainer(),
                    ItemLinkType.Potion => CreatePotionPreview(link),
                    ItemLinkType.Relic => CreateRelicPreview(link),
                    ItemLinkType.Power => CreateStandalonePowerPreview(link),
                    _ => null
                };
            }

            if (preview is null) return;

            preview.MouseFilter = Control.MouseFilterEnum.Ignore;
            _root.AddChild(preview);

            if (isCard && !InitCardPreview(preview, link))
                return;

            SetSubtreeMouseIgnore(preview);
            PositionPreviewAtMouse(preview);
            _activePreview = preview;
            _activePreviewMeta = meta;
        }
        catch
        {
            // A missing asset or broken mod model does not remove the chat message.
        }
        finally
        {
            if (preview is not null && preview != _activePreview)
                preview.QueueFree();
        }
    }

    void OnMetaHoverEnded(string meta)
    {
        if (_activePreviewMeta == meta)
            DismissPreview();
    }

    void DismissPreview()
    {
        if (_activePreview is not null && GodotObject.IsInstanceValid(_activePreview))
            _activePreview.QueueFree();
        _activePreview = null;
        _activePreviewMeta = null;
    }

    void UpdatePreviewPosition()
    {
        if (_activePreview is null || !GodotObject.IsInstanceValid(_activePreview))
            return;
        PositionPreviewAtMouse(_activePreview);
    }

    void PositionPreviewAtMouse(Control preview)
    {
        var mousePos = GetViewport().GetMousePosition();
        var vpSize = GetViewport().GetVisibleRect().Size;

        preview.ResetSize();
        float pw = preview.Size.X;
        float ph = preview.Size.Y;

        float x = mousePos.X - pw - 12f;
        float y = mousePos.Y - ph * 0.5f;

        if (x < 4f) x = mousePos.X + 16f;
        y = Math.Clamp(y, 4f, Math.Max(4f, vpSize.Y - ph - 4f));
        x = Math.Clamp(x, 4f, Math.Max(4f, vpSize.X - pw - 4f));

        preview.Position = new Vector2(x, y);
    }

    static Control? InstantiateCardContainer()
    {
        try
        {
            return PreloadManager.Cache
                .GetScene("res://scenes/ui/card_hover_tip.tscn")
                .Instantiate<Control>();
        }
        catch { return null; }
    }

    static bool InitCardPreview(Control container, ItemLinkData link)
    {
        var card = ChatItemLink.ResolveCard(link);
        if (card is null) return false;

        try
        {
            var nCard = container.GetNode<NCard>("%Card");
            nCard.Model = card;
            nCard.UpdateVisuals(PileType.Deck, CardPreviewMode.Normal);
            return true;
        }
        catch { return false; }
    }

    Control? CreatePotionPreview(ItemLinkData link)
    {
        var potion = ChatItemLink.ResolvePotion(link);
        if (potion is null) return null;
        return CreateHoverTipControl(potion.HoverTip);
    }

    Control? CreateRelicPreview(ItemLinkData link)
    {
        var relic = ChatItemLink.ResolveRelic(link);
        if (relic is null) return null;
        return CreateHoverTipControl(relic.HoverTip);
    }

    Control? CreateStandalonePowerPreview(ItemLinkData link)
    {
        var tip = ChatItemLink.ResolvePowerHoverTip(link);
        if (tip is null) return null;
        return CreateHoverTipControl(tip.Value);
    }

    Control? CreatePowerPreview(PowerLinkData data, bool isPlayer)
    {
        var tip = ChatItemLink.ResolvePowerHoverTip(data, isPlayer);
        if (tip is null) return null;
        return CreateHoverTipControl(tip.Value);
    }

    static bool TryParsePowerMeta(string meta, out PowerLinkData data, out bool isPlayer)
    {
        data = default;
        isPlayer = false;
        string[] parts = meta.Split(':', 6);
        if (parts.Length != 6 || parts[0] != "power" || parts[3] is not ("0" or "1")
            || !int.TryParse(parts[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int amount))
            return false;

        isPlayer = parts[3] == "1";
        data = new PowerLinkData(parts[1], amount, Uri.UnescapeDataString(parts[5]), "", Uri.UnescapeDataString(parts[4]));
        return true;
    }

    static Control? CreateHoverTipControl(HoverTip tip)
    {
        Control? control = null;
        try
        {
            var scene = PreloadManager.Cache.GetScene("res://scenes/ui/hover_tip.tscn");
            control = scene.Instantiate<Control>();

            var title = control.GetNode<MegaLabel>("%Title");
            if (tip.Title is null)
                title.Visible = false;
            else
                title.SetTextAutoSize(tip.Title);

            control.GetNode<MegaRichTextLabel>("%Description").Text = tip.Description;
            control.GetNode<TextureRect>("%Icon").Texture = tip.Icon;

            if (tip.IsDebuff)
            {
                var bg = control.GetNode<CanvasItem>("%Bg");
                bg.Material = PreloadManager.Cache.GetMaterial("res://materials/ui/hover_tip_debuff.tres");
            }

            control.ResetSize();
            return control;
        }
        catch
        {
            control?.QueueFree();
            return null;
        }
    }

    static void SetSubtreeMouseIgnore(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is Control c)
                c.MouseFilter = Control.MouseFilterEnum.Ignore;
            SetSubtreeMouseIgnore(child);
        }
    }

    #endregion

    #region Fade Animation

    void ResetFadeTimer()
    {
        _fadeTimer = FadeDelay;
        _faded = false;
    }

    void FadeIn()
    {
        _fadeTween?.Kill();
        _chatContainer.Show();
        _fadeTween = CreateTween();
        _fadeTween.TweenProperty(_chatContainer, "modulate:a", 1.0f, 0.2f);
        _faded = false;
        ResetFadeTimer();
    }

    void FadeOut()
    {
        if (_inputActive) return;
        DismissPreview();
        _fadeTween?.Kill();
        _fadeTween = CreateTween();
        _fadeTween.TweenProperty(_chatContainer, "modulate:a", 0.0f, FadeDuration);
        // Transparent Controls still take mouse input, including the built-in scrollbar.
        _fadeTween.TweenCallback(Callable.From(_chatContainer.Hide));
        _faded = true;
    }

    #endregion

    #region Network Lifecycle

    void ManageNetworkLifecycle()
    {
        var run = RunManager.Instance;
        var runService = run.IsInProgress ? run.NetService : null;
        if (runService is { IsConnected: true } && runService.Type.IsMultiplayer())
        {
            UseNetService(runService);
            return;
        }

        var lobbyService = ChatLobbyNetwork.Service;
        if (lobbyService is not { IsConnected: true }
            && NGame.Instance?.RootSceneContainer?.CurrentScene is NMainMenu mainMenu
            && mainMenu.SubmenuStack?.Peek() is NCharacterSelectScreen characterSelect)
            lobbyService = characterSelect.Lobby?.NetService;

        UseNetService(lobbyService is { IsConnected: true } && lobbyService.Type.IsMultiplayer() ? lobbyService : null);
    }

    void UseNetService(INetGameService? service, bool clearHistory = true)
    {
        if (!ReferenceEquals(_netService, service))
        {
            var previous = _netService;
            var previousHandler = _chatMessageHandler;
            _netService = service;
            _chatMessageHandler = null;
            _networkGeneration++;
            if (previous is not null && previousHandler is not null)
                RemoveChatHandler(previous, previousHandler);
            if (clearHistory && previous is not null)
                ClearRoomChat();
        }

        if (service is null || _chatMessageHandler is not null)
            return;

        // Capture the registration, including callbacks already queued when a room closes.
        long generation = ++_networkGeneration;
        MessageHandlerDelegate<ChatMessage> handler = (message, senderId) => HandleChatMessage(generation, message, senderId);
        try
        {
            service.RegisterMessageHandler(handler);
            _chatMessageHandler = handler;
        }
        catch (Exception ex)
        {
            _networkGeneration++;
            RemoveChatHandler(service, handler);
            GD.PushWarning($"[Typing] Could not register chat for the current room: {ex.Message}");
        }
    }

    static void RemoveChatHandler(INetGameService service, MessageHandlerDelegate<ChatMessage> handler)
    {
        try
        {
            service.UnregisterMessageHandler(handler);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Typing] Could not unregister the previous chat handler: {ex.Message}");
        }
    }

    void ClearRoomChat()
    {
        _dragging = false;
        _dragPending = false;
        DismissPreview();
        _pendingScroll = false;
        foreach (var label in _messageLabels)
        {
            _messageList.RemoveChild(label);
            label.QueueFree();
        }
        _messageLabels.Clear();
        _messagePanel.Hide();
        _chatInput.Clear();
        if (_inputActive)
            CloseInput(interrupted: true);
        else
            CloseAutocompletePopup();
        _fadeTween?.Kill();
        _chatContainer.Modulate = new Color(1, 1, 1, 0);
        _chatContainer.Hide();
        _faded = true;
    }

    #endregion

    #region Player Info

    string GetPlayerName(ulong senderId)
    {
        try
        {
            var platform = _netService?.Platform ?? PlatformUtil.PrimaryPlatform;
            return PlatformUtil.GetPlayerName(platform, senderId);
        }
        catch
        {
            return senderId.ToString();
        }
    }

    Color GetPlayerColor(ulong senderId)
    {
        try
        {
            var state = RunManager.Instance?.DebugOnlyGetState();
            var player = state?.Players.FirstOrDefault(p => p.NetId == senderId);
            if (player is not null)
                return player.Character.NameColor;
        }
        catch { }

        return DefaultNameColor;
    }

    Color GetLocalPlayerColor()
    {
        ulong localId = 0;
        try { localId = PlatformUtil.GetLocalPlayerId(PlatformUtil.PrimaryPlatform); }
        catch { }
        return GetPlayerColor(localId);
    }

    #endregion
}
