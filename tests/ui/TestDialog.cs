using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;

public partial class TestDialog : Control, IScreenContext
{
    public Control DefaultFocusedControl => this;
}
