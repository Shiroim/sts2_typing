using Godot;
using MegaCrit.Sts2.Core.AutoSlay;
using MegaCrit.Sts2.Core.AutoSlay.Helpers;
using MegaCrit.Sts2.Core.AutoSlay.Launchers;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

internal static class MerchantSharingCheck
{
    public static async void Run(SceneTree tree, NMainMenu menu)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            SaveManager.Instance.SetFtuesEnabled(false);
            AutoSlayUnlocks.Apply(SaveManager.Instance.Progress, AutoSlayMode.Standard);
            await new StandardRunLauncher().LaunchAsync(menu, new Rng(1), "TYPINGSHOP", timeout.Token);
            var run = RunManager.Instance;
            await WaitHelper.Until(() => run.DebugOnlyGetState()?.CurrentRoom != null, timeout.Token);
            await tree.ToSignal(tree.CreateTimer(1.5), SceneTreeTimer.SignalName.Timeout);
            await run.EnterRoomDebug(RoomType.Shop);
            var room = NMerchantRoom.Instance ?? throw new InvalidOperationException("Merchant room missing");
            room.OpenInventory();
            await tree.ToSignal(tree.CreateTimer(1), SceneTreeTimer.SignalName.Timeout);
            var slots = room.Inventory.GetAllSlots().Where(s => s.Entry.IsStocked).ToList();
            await PlayerCmd.GainGold(1000, slots.First().Entry.Player);
            var messages = tree.Root.FindChild("MessageList", true, false);
            var failures = new List<string>();
            foreach (var slot in new NMerchantSlot[] {slots.OfType<NMerchantCard>().Last(),
                slots.OfType<NMerchantPotion>().Last(), slots.OfType<NMerchantRelic>().Last()})
            {
                string title = slot.Entry switch
                {
                    MerchantCardEntry card => card.CreationResult!.Card.Title,
                    MerchantPotionEntry potion => potion.Model!.Title.GetFormattedText(),
                    MerchantRelicEntry relic => relic.Model!.Title.GetFormattedText(),
                    _ => throw new InvalidOperationException("Unknown merchandise")
                };
                int before = messages.GetChildCount(), gold = slot.Entry.Player.Gold, purchases = 0;
                slot.Entry.PurchaseCompleted += (_, _) => purchases++;
                slot.Entry.PurchaseFailed += _ => purchases++;
                var point = slot.Hitbox.GetGlobalTransformWithCanvas() * (slot.Hitbox.Size / 2);
                using var move = new InputEventMouseMotion { Position = point, GlobalPosition = point };
                tree.Root.PushInput(move, true);
                var hovered = tree.Root.GuiGetHoveredControl();
                if (hovered != slot && (hovered == null || !slot.IsAncestorOf(hovered)))
                    throw new InvalidOperationException($"Missed {slot.Name} at {point}. Hovered {hovered?.GetPath()}");
                foreach (bool down in new[] { true, false })
                {
                    using var click = new InputEventMouseButton { Position = point, GlobalPosition = point,
                        ButtonIndex = MouseButton.Left, AltPressed = true, Pressed = down,
                        ButtonMask = down ? MouseButtonMask.Left : 0 };
                    tree.Root.PushInput(click, true);
                    await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                }
                await tree.ToSignal(tree.CreateTimer(0.4), SceneTreeTimer.SignalName.Timeout);
                string text = messages.GetChildCount() > before ? messages.GetChild<RichTextLabel>(before).GetParsedText() : "";
                if (messages.GetChildCount() != before + 1 || !text.Contains($"[{title}]", StringComparison.Ordinal)
                    || purchases != 0 || slot.Entry.Player.Gold != gold || !slot.Entry.IsStocked)
                {
                    string failure = $"{slot.GetType().Name} {title}: message='{text}', purchases={purchases}, gold={gold}->{slot.Entry.Player.Gold}";
                    failures.Add(failure);
                    GD.Print($"SHOP_ITEM_FAIL {failure}");
                }
                else GD.Print($"SHOP_ITEM_PASS {slot.GetType().Name}: {text} | purchases={purchases} | gold={gold} | in stock");
            }
            if (failures.Count != 0) throw new InvalidOperationException(string.Join(System.Environment.NewLine, failures));
            GD.Print("TYPING_SHOP_PASS");
            tree.Quit();
        }
        catch (Exception ex)
        {
            GD.PrintErr(ex);
            tree.Quit(1);
        }
    }
}
