using Godot;
using MegaCrit.Sts2.Core.AutoSlay;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Runs;

[ModInitializer(nameof(Initialize))]
internal static class TypingRunCheck
{
    public static void Initialize()
    {
        var trace = System.Environment.GetEnvironmentVariable("TYPING_QA_TRACE");
        if (string.IsNullOrWhiteSpace(trace)) return;
        var tree = (SceneTree)Engine.GetMainLoop();
        tree.ProcessFrame += StartAtMenu;

        void StartAtMenu()
        {
            var menu = tree.Root.GetNodeOrNull("Game/RootSceneContainer/MainMenu");
            if (menu?.IsNodeReady() != true) return;
            tree.ProcessFrame -= StartAtMenu;
            var mode = System.Environment.GetEnvironmentVariable("TYPING_QA_MODE");
            if (mode == "resume") CheckResume(tree, menu);
            else if (mode == "shop") MerchantSharingCheck.Run(tree, (MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu)menu);
            else new AutoSlayer().Start(System.Environment.GetEnvironmentVariable("TYPING_QA_SEED") ?? "TYPINGQA10", mode, trace);
        }
    }

    static async void CheckResume(SceneTree tree, Node menu)
    {
        try
        {
            var button = menu.GetNode<NButton>("MainMenuTextButtons/ContinueButton");
            await tree.ToSignal(tree.CreateTimer(1.5), SceneTreeTimer.SignalName.Timeout);
            if (!button.IsVisibleInTree() || !button.IsEnabled) throw new InvalidOperationException("Continue unavailable");
            button.ForceClick();
            for (int frame = 0; frame < 1800; frame++)
            {
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                var state = RunManager.Instance.DebugOnlyGetState();
                if (state?.CurrentRoom == null || (GodotObject.IsInstanceValid(menu) && menu.IsInsideTree())) continue;
                await tree.ToSignal(tree.CreateTimer(1.5), SceneTreeTimer.SignalName.Timeout);
                var input = (LineEdit)tree.Root.FindChild("ChatInput", true, false);
                Press(tree.Root, Key.Enter);
                if (!input.HasFocus()) throw new InvalidOperationException("Chat did not take focus after Continue");
                Press(tree.Root, Key.Z, 'z');
                Press(tree.Root, Key.Enter);
                var list = tree.Root.FindChild("MessageList", true, false);
                if (!list.GetChildren().OfType<RichTextLabel>().Any(row => row.GetParsedText().EndsWith("z")))
                    throw new InvalidOperationException("Resumed run did not display the sent message");
                GD.Print($"TYPING_RESUME_PASS mode={state.GameMode} floor={state.TotalFloor}");
                tree.Quit();
                return;
            }
            throw new TimeoutException("Continue did not enter the saved room");
        }
        catch (Exception ex)
        {
            GD.PrintErr(ex);
            tree.Quit(1);
        }
    }

    static void Press(Viewport viewport, Key key, uint unicode = 0)
    {
        foreach (bool pressed in new[] { true, false })
        {
            using var evt = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed, Unicode = unicode };
            viewport.PushInput(evt, true);
        }
    }
}
