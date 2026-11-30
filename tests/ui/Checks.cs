using System.Reflection;
using System.Runtime.Loader;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using Typing;

public partial class Checks : Node
{
    readonly SubViewport _viewport = new() { Size = new Vector2I(1280, 720) };
    readonly ChatPanel _chat = new();
    LineEdit _editor = null!;

    public override async void _Ready()
    {
        try
        {
            AddChild(_viewport);
            _viewport.AddChild(_chat);
            _viewport.NotifyMouseEntered();
            await Frame();
            _editor = Child<LineEdit>("ChatInput");
            await CheckResizing();
            CheckTextSubmission();
            CheckFocusAndModals();
            await CheckMouseAndEmoji();
            await CheckConfig();
            CheckLocales();
            _viewport.QueueFree();
            await Frame();
            GD.Print("UI_CHECKS_PASS");
            GetTree().Quit();
        }
        catch (Exception ex)
        {
            GD.PrintErr(ex);
            GetTree().Quit(1);
        }
    }

    void CheckTextSubmission()
    {
        Press(Key.Enter);
        var list = Child<Control>("MessageList");
        int before = list.GetChildCount();
        _editor.InsertTextAtCaret("你好，下一回合 🐱");
        Press(Key.Enter);
        Require(list.GetChildCount() == before + 1
            && list.GetChild<RichTextLabel>(before).GetParsedText().EndsWith("你好，下一回合 🐱")
            && !_editor.IsVisibleInTree(), "Enter sends composed Chinese text and emoji exactly once");
    }

    async Task CheckResizing()
    {
        Press(Key.Enter);
        var container = Child<Control>("ChatContainer");
        var button = Child<Button>("EmojiButton");
        var popup = Child<Control>("EmojiPopup");
        foreach (var size in new[] { new Vector2I(2560, 1600), new Vector2I(1280, 800), new Vector2I(1280, 720) })
        {
            _viewport.Size = size;
            await Frame();
            Click(button.GetGlobalRect().GetCenter());
            await Frame();
            var visible = _viewport.GetVisibleRect();
            Require(visible.Encloses(container.GetGlobalRect()) && visible.Encloses(button.GetGlobalRect())
                && popup.IsVisibleInTree() && visible.Encloses(popup.GetGlobalRect()),
                $"chat and clickable emoji picker fit {size.X}x{size.Y}");
            Press(Key.Escape);
        }
        Press(Key.Escape);
    }

    static void CheckLocales()
    {
        string original = TranslationServer.GetLocale();
        try
        {
            TranslationServer.SetLocale("en");
            string english = L10n.Get("shared_power");
            foreach (string locale in new[] { "zh_CN", "zh_TW", "ja", "ko", "fr", "de", "es", "it",
                "pt_BR", "ru", "pl", "tr", "th", "id" })
            {
                TranslationServer.SetLocale(locale);
                Require(L10n.Get("shared_power") != english, $"localized power sharing in {locale}");
            }
        }
        finally
        {
            TranslationServer.SetLocale(original);
        }
    }

    void CheckFocusAndModals()
    {
        Press(Key.Enter);
        Press(Key.A, 'a');
        Require(_editor.HasFocus() && _editor.Text == "a", "first character after opening");
        var otherEditor = new LineEdit();
        _viewport.AddChild(otherEditor);
        otherEditor.GrabFocus();
        otherEditor.Edit();
        Press(Key.B, 'b');
        Require(otherEditor.Text == "b" && !_editor.IsVisibleInTree(), "other mod receives its text");
        otherEditor.ReleaseFocus();
        Press(Key.KpEnter);
        Require(_editor.HasFocus() && _editor.Text == "a", "draft survives focus interruption");

        var modals = new NModalContainer();
        modals.AddChild(new ColorRect { Name = "Backstop", Visible = false });
        _viewport.AddChild(modals);
        modals.Add(new TestDialog(), showBackstop: false);
        Press(Key.Enter);
        Require(!_editor.IsVisibleInTree(), "a game modal interrupts chat");
        Press(Key.Enter);
        Require(!_editor.IsVisibleInTree(), "Enter stays with the modal");
        modals.Clear();
        Press(Key.Enter);
        Require(_editor.Text == "a", "modal does not discard the draft");
        Press(Key.Escape);
        Press(Key.Enter);
        Require(_editor.Text == "", "explicit cancellation clears the draft");
    }

    async Task CheckMouseAndEmoji()
    {
        var button = Child<Button>("EmojiButton");
        await Frame();
        Click(button.GetGlobalRect().GetCenter());
        Require(Child<Control>("EmojiPopup").IsVisibleInTree(), "mouse opens emoji picker");
        var emoji = Child<TextureButton>("Emoji_smile");
        int messages = Child<Control>("MessageList").GetChildCount();
        await Frame();
        Click(emoji.GetGlobalRect().GetCenter());
        Require(Child<Control>("MessageList").GetChildCount() == messages + 1, "emoji click sends once");
        Press(Key.X, 'x');
        Require(_editor.HasFocus() && _editor.Text == "x", "typing resumes after emoji selection");
        Press(Key.Escape);

        var container = Child<Control>("ChatContainer");
        Vector2 before = container.Position;
        var overlay = new CanvasLayer { Layer = _chat.Layer + 1 };
        _viewport.AddChild(overlay);
        var foreign = new Button { Position = before, Size = new(220, 80) };
        overlay.AddChild(foreign);
        int clicks = 0;
        foreign.Pressed += () => clicks++;
        await Frame();
        Vector2 point = foreign.GetGlobalRect().GetCenter();
        MouseMove(point);
        MouseButtonAt(point, true);
        MouseMove(point + new Vector2(12, 5), MouseButtonMask.Left);
        MouseButtonAt(point + new Vector2(12, 5), false);
        Require(clicks == 1 && container.Position == before, "overlapping mod receives its own mouse gesture");
        foreign.Hide();
        MouseMove(point);
        MouseButtonAt(point, true);
        MouseMove(point - new Vector2(30, 0), MouseButtonMask.Left);
        Require(container.Position != before, "visible chat can still be dragged");
        Vector2 stopped = container.Position;
        GetWindow().EmitSignal(Window.SignalName.FocusExited);
        MouseMove(point - new Vector2(60, 0));
        MouseButtonAt(point - new Vector2(60, 0), false);
        Require(container.Position == stopped, "drag ends when the window loses focus");

        overlay.Layer = _chat.Layer - 1;
        foreign.Position = stopped;
        foreign.Show();
        int wheelEvents = 0;
        foreign.GuiInput += evt =>
        {
            if (evt is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown })
                wheelEvents++;
        };
        _chat._Process(6);
        await ToSignal(GetTree().CreateTimer(0.8), SceneTreeTimer.SignalName.Timeout);
        Require(!container.IsVisibleInTree(), "idle chat becomes hidden");
        point = foreign.GetGlobalRect().GetCenter();
        MouseMove(point);
        using var wheel = new InputEventMouseButton { Position = point, GlobalPosition = point,
            ButtonIndex = MouseButton.WheelDown, Pressed = true };
        _viewport.PushInput(wheel, true);
        Click(point);
        Require(clicks == 2 && wheelEvents == 1, "underlying UI receives clicks and wheel after fade");
        foreign.Hide();
    }

    async Task CheckConfig()
    {
        string? modConfig = System.Environment.GetEnvironmentVariable("TYPING_TEST_MODCONFIG_DLL");
        var bridge = typeof(ChatPanel).Assembly.GetType("Typing.Scripts.ModConfigBridge", true)!;
        var integration = string.IsNullOrEmpty(modConfig) ? null :
            AssemblyLoadContext.GetLoadContext(typeof(ChatPanel).Assembly)!.LoadFromAssemblyPath(Path.GetFullPath(modConfig));
        if (integration != null)
        {
            integration.GetType("ModConfig.MainFile", true)!.GetMethod("Initialize")!.Invoke(null, null);
            using var config = Godot.FileAccess.Open("user://ModConfig/typing.json", Godot.FileAccess.ModeFlags.Write);
            config.StoreString($"{{\"chatToggleKey\":{(long)(Key.T | (Key)KeyModifierMask.MaskAlt)}}}");
        }
        bridge.GetMethod("DeferredRegister", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        await Frame();
        await Frame();
        if (integration == null)
        {
            Press(Key.Enter);
            Require(_editor.IsVisibleInTree(), "default shortcut with optional dependency absent");
            return;
        }

        var api = integration.GetType("ModConfig.ModConfigApi", true)!;
        var setter = api.GetMethod("SetValue")!;
        void Bind(Key value) => setter.Invoke(null, ["typing", "chatToggleKey", (long)value]);
        Press(Key.T, alt: true);
        Require(_editor.IsVisibleInTree(), "persisted Alt+T is restored at registration");
        Press(Key.Escape);
        Bind(Key.M | (Key)KeyModifierMask.MaskCtrl);
        Press(Key.M, 'm');
        Require(!_editor.IsVisibleInTree(), "bare key does not match a configured chord");
        Press(Key.M, ctrl: true);
        Require(_editor.IsVisibleInTree(), "ModConfig Ctrl+M opens chat");
        Press(Key.Escape);
        Bind(Key.Enter | (Key)KeyModifierMask.MaskShift);
        Press(Key.KpEnter, shift: true);
        Require(_editor.IsVisibleInTree(), "modified keypad Enter matches the configured chord");
        Press(Key.Escape);
        Bind(Key.None);
        Press(Key.Enter);
        Require(!_editor.IsVisibleInTree(), "unbound shortcut stays disabled");
    }

    T Child<T>(string name) where T : Node => (T)_chat.FindChild(name, recursive: true, owned: false);
    async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    void Press(Key key, uint unicode = 0, bool ctrl = false, bool shift = false, bool alt = false)
    {
        foreach (bool pressed in new[] { true, false })
        {
            using var evt = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed,
                Unicode = unicode, CtrlPressed = ctrl, ShiftPressed = shift, AltPressed = alt };
            _viewport.PushInput(evt, true);
        }
    }

    void MouseMove(Vector2 point, MouseButtonMask mask = 0)
    {
        using var evt = new InputEventMouseMotion { Position = point, GlobalPosition = point, ButtonMask = mask };
        _viewport.PushInput(evt, true);
    }

    void MouseButtonAt(Vector2 point, bool pressed)
    {
        using var evt = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed,
            Position = point, GlobalPosition = point, ButtonMask = pressed ? MouseButtonMask.Left : 0 };
        _viewport.PushInput(evt, true);
    }

    void Click(Vector2 point)
    {
        MouseMove(point);
        MouseButtonAt(point, true);
        MouseButtonAt(point, false);
    }

    static void Require(bool condition, string scenario)
    {
        if (!condition) throw new InvalidOperationException(scenario);
        GD.Print($"PASS {scenario}");
    }
}
