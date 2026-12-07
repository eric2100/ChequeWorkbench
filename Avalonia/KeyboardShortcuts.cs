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
    private bool keyboardOpen;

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

    public Button CreateKeyboardButton()
    {
        var button = new Button { Content = "鍵盤操作", Classes = { "command", "quiet" } };
        AutomationProperties.SetName(button, "鍵盤操作");
        button.Click += async (_, _) => await ShowKeyboard();
        Add("F1", "鍵盤操作", () => _ = ShowKeyboard(), button, alternatives: ["F10", "Alt+K"]);
        SetHint(button, "F1", "查詢快捷鍵，或輸入代號執行。", 'K');
        return button;
    }

    private async Task ShowKeyboard()
    {
        if (keyboardOpen || available?.Invoke() == false) return;
        var choices = shortcuts.Where(item => item.Available?.Invoke() != false).ToArray();
        var dialog = new Window
        {
            Title = "鍵盤操作", Width = Math.Clamp(window.Bounds.Width - 24, 380, 520),
            SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Classes = { "workbench" }
        };
        var input = new TextBox { PlaceholderText = "例如 P", MinHeight = 44 };
        AutomationProperties.SetName(input, "輸入按鈕代號");
        var message = new TextBlock { Text = "輸入代號即可執行功能。", TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
        var rows = new StackPanel();
        foreach (var item in choices) rows.Children.Add(ShortcutRow(item.Letter?.ToString() ?? "", item.Label, Describe(item.Keys, item.Letter)));
        var list = new ScrollViewer
        {
            MaxHeight = 256, Focusable = true, Content = rows
        };
        AutomationProperties.SetName(list, "快捷鍵清單");
        var cancel = new Button { Content = "關閉", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Classes = { "command" } };
        AutomationProperties.SetName(cancel, "關閉");
        SetHint(cancel, "Esc");
        cancel.HotKey = KeyGesture.Parse("Alt+X");
        cancel.Click += (_, _) => dialog.Close();
        input.TextChanged += (_, _) =>
        {
            if (input.Text is not { Length: 1 } value) return;
            var selected = choices.FirstOrDefault(item => item.Letter == char.ToUpperInvariant(value[0]));
            if (selected is null) message.Text = "沒有這個代號。請刪除後重新輸入。";
            else dialog.Close(selected);
        };
        var header = ShortcutRow("代號", "功能", "快捷鍵");
        var table = new StackPanel { Children = { header, list } };
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children = { message, input, table, cancel } };
        dialog.Opened += (_, _) => input.Focus();

        keyboardOpen = true;
        Shortcut? shortcut;
        try { shortcut = await dialog.ShowDialog<Shortcut?>(window); }
        finally { keyboardOpen = false; }
        if (shortcut is not null && shortcut.Available?.Invoke() != false && available?.Invoke() != false)
            shortcut.Invoke();
    }

    private static Control ShortcutRow(string code, string action, string keys)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("42,*,124"), ColumnSpacing = 12 };
        var codeCell = new TextBlock { Text = code, FontWeight = FontWeight.SemiBold };
        var actionCell = new TextBlock { Text = action, TextWrapping = TextWrapping.Wrap };
        var keyCell = new TextBlock { Text = keys, Classes = { "secondary" }, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(actionCell, 1);
        Grid.SetColumn(keyCell, 2);
        row.Children.Add(codeCell);
        row.Children.Add(actionCell);
        row.Children.Add(keyCell);
        return new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1), Classes = { "rule" }, Padding = new Thickness(4, 6), Child = row
        };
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
