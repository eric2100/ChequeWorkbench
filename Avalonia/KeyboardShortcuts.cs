using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace ChequeWorkbench.Avalonia;

internal sealed class KeyboardShortcuts
{
    private sealed record Shortcut(string Label, string Keys, char? Letter, KeyGesture[] Gestures, Action Invoke, Func<bool>? Available);
    private readonly List<Shortcut> shortcuts = new();
    private readonly Window window;
    private readonly Func<bool>? available;
    private bool choosingKey;

    public KeyboardShortcuts(Window window, Func<bool>? available = null)
    {
        this.window = window;
        this.available = available;
        window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Handled || available?.Invoke() == false) return;
            var shortcut = shortcuts.FirstOrDefault(item => item.Gestures.Any(gesture => gesture.Matches(e)));
            if (shortcut is null || shortcut.Available?.Invoke() == false) return;
            e.Handled = true;
            shortcut.Invoke();
        }, RoutingStrategies.Tunnel);
    }

    public void Add(string keys, string label, Action invoke, Control? control = null, Func<bool>? available = null,
        string? display = null, char? letter = null, params string[] alternatives)
    {
        var gestures = alternatives.Prepend(keys).Select(KeyGesture.Parse).ToList();
        if (letter is { } mnemonic)
        {
            if (shortcuts.Any(item => item.Letter == mnemonic))
                throw new InvalidOperationException($"Duplicate single-key shortcut: {mnemonic}");
            var accessKey = KeyGesture.Parse(char.IsAsciiDigit(mnemonic) ? $"Alt+D{mnemonic}" : $"Alt+{mnemonic}");
            if (!gestures.Contains(accessKey)) gestures.Add(accessKey);
        }
        shortcuts.Add(new Shortcut(label, display ?? keys, letter, gestures.ToArray(), invoke, available));
        if (control is not null) SetHint(control, display ?? keys, letter: letter);
    }

    public string Help => string.Join('\n', shortcuts.Select(item => $"{Describe(item.Keys, item.Letter)}　{item.Label}"));

    public Button CreateSingleKeyButton()
    {
        var button = new Button { Content = Label("單鍵操作", 'K'), Classes = { "command" } };
        AutomationProperties.SetName(button, "單鍵操作");
        button.Click += async (_, _) => await ChooseSingleKey();
        Add("F10", "單鍵操作", () => _ = ChooseSingleKey(), button, alternatives: ["Alt+K"]);
        SetHint(button, "F10", "遠端無法傳送組合鍵時，可先開啟這個視窗。", 'K');
        return button;
    }

    private async Task ChooseSingleKey()
    {
        if (choosingKey || available?.Invoke() == false) return;
        var choices = shortcuts.Where(item => item.Letter is not null && item.Available?.Invoke() != false).ToArray();
        var dialog = new Window
        {
            Title = "單鍵操作", Width = 410, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Classes = { "workbench" }
        };
        var input = new TextBox { PlaceholderText = "例如 P" };
        AutomationProperties.SetName(input, "輸入按鈕代號");
        var message = new TextBlock { Text = "輸入下列一個英文字母或數字。執行後會自動關閉。", TextWrapping = TextWrapping.Wrap };
        var list = new ScrollViewer
        {
            MaxHeight = 230, Focusable = true,
            Content = new SelectableTextBlock { Text = string.Join('\n', choices.Select(item => $"{item.Letter}　{item.Label}")) }
        };
        var cancel = new Button { Content = Label("取消", 'X'), IsCancel = true, Classes = { "command" } };
        AutomationProperties.SetName(cancel, "取消");
        SetHint(cancel, "Esc", letter: 'X');
        cancel.HotKey = KeyGesture.Parse("Alt+X");
        cancel.Click += (_, _) => dialog.Close();
        input.TextChanged += (_, _) =>
        {
            if (input.Text is not { Length: 1 } value) return;
            var selected = choices.FirstOrDefault(item => item.Letter == char.ToUpperInvariant(value[0]));
            if (selected is null) message.Text = "沒有這個代號。請刪除後重新輸入。";
            else dialog.Close(selected);
        };
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children = { message, input, list, cancel } };
        dialog.Opened += (_, _) => input.Focus();

        choosingKey = true;
        Shortcut? shortcut;
        try { shortcut = await dialog.ShowDialog<Shortcut?>(window); }
        finally { choosingKey = false; }
        if (shortcut is not null && shortcut.Available?.Invoke() != false && available?.Invoke() != false)
            shortcut.Invoke();
    }

    public static string Label(string label, char letter) => $"{label} (&{letter})";

    private static string Describe(string keys, char? letter) => letter is not null && keys != $"Alt+{letter}"
        ? $"{keys} / Alt+{letter}"
        : keys;

    public static void SetHint(Control control, string keys, string? message = null, char? letter = null)
    {
        AutomationProperties.SetAcceleratorKey(control, keys);
        if (letter is not null) AutomationProperties.SetAccessKey(control, $"Alt+{letter}");
        var hint = Describe(keys, letter);
        ToolTip.SetTip(control, message is null ? hint : $"{hint}　{message}");
    }
}
