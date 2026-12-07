using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace ChequeWorkbench.Avalonia;

internal sealed class WorkbenchWindow : Window
{
    private const string Repository = "https://github.com/eric2100/ChequeWorkbench";
    private readonly string folder;
    private string Library => Path.Combine(folder, "templates");
    private string Coop => Path.Combine(folder, "cheque.lrf");
    private ChequeStore store = null!;
    private Cheque current = new();
    private string layout = "";
    private readonly Dictionary<ReportField, Control> inputs = new();
    private readonly ComboBox templates = new() { MinWidth = 165 };
    private readonly StackPanel fields = new() { Spacing = 12 };
    private readonly TextBlock editTitle = Heading("新增支票", 24);
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBox search = new() { PlaceholderText = "抬頭、備註、日期或版型" };
    private readonly ListBox history = new();
    private readonly DockPanel shell = new() { Margin = new Thickness(24) };
    private TextBox? amount;
    private TextBox? words;
    private CheckBox? whole;
    private bool loading;
    private bool dirty;
    private bool busy;
    private bool closing;

    public WorkbenchWindow(string folder)
    {
        this.folder = folder;
        Title = $"支票套印 · v{AppUpdate.Version}";
        Width = 1130;
        Height = 780;
        MinWidth = 850;
        MinHeight = 590;
        FontFamily = new FontFamily("Microsoft JhengHei");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var help = new MenuItem { Header = "說明" };
        help.Items.Add(MenuAction("檢查更新", () => CheckUpdate(true)));
        help.Items.Add(MenuAction("專案網站", () => { LaunchRepository(); return Task.CompletedTask; }));
        help.Items.Add(MenuAction("關於支票套印", async () => { await Ask("關於支票套印", $"支票套印 {AppUpdate.Version} · C# / Avalonia UI", "關閉"); }));
        var menu = new Menu { Margin = new Thickness(0, 0, 0, 12) };
        var layoutMenu = new MenuItem { Header = "版型" };
        layoutMenu.Items.Add(MenuAction("匯入版型", Import));
        layoutMenu.Items.Add(MenuAction("複製目前版型", Copy));
        layoutMenu.Items.Add(MenuAction("調整版型", Design));
        menu.Items.Add(layoutMenu);
        menu.Items.Add(help);
        DockPanel.SetDock(menu, Dock.Top);
        shell.Children.Add(menu);

        var bar = new WrapPanel { Orientation = Orientation.Horizontal };
        bar.Children.Add(new TextBlock { Text = "銀行版型", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 8) });
        templates.Margin = new Thickness(0, 0, 8, 8);
        AutomationProperties.SetName(templates, "銀行版型");
        bar.Children.Add(templates);
        bar.Children.Add(Button("匯入版型", Import));
        bar.Children.Add(Button("複製版型", Copy));
        bar.Children.Add(Button("調整版型", Design));
        DockPanel.SetDock(bar, Dock.Top);
        shell.Children.Add(bar);

        status.Margin = new Thickness(0, 12, 0, 0);
        DockPanel.SetDock(status, Dock.Bottom);
        shell.Children.Add(status);

        var editor = new DockPanel();
        editTitle.Margin = new Thickness(0, 0, 0, 12);
        DockPanel.SetDock(editTitle, Dock.Top);
        editor.Children.Add(editTitle);
        var actions = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        actions.Children.Add(Button("新增", New));
        actions.Children.Add(Button("儲存紀錄", Save));
        var preview = Button("預覽與列印", async () => { await ReportClient.Run("preview", layout, BuildEntry()); });
        preview.Classes.Add("accent");
        actions.Children.Add(preview);
        DockPanel.SetDock(actions, Dock.Bottom);
        editor.Children.Add(actions);
        editor.Children.Add(new ScrollViewer { Content = fields, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });

        var archive = new DockPanel();
        var archiveTitle = Heading("支票紀錄", 24);
        archiveTitle.Margin = new Thickness(0, 0, 0, 12);
        DockPanel.SetDock(archiveTitle, Dock.Top);
        archive.Children.Add(archiveTitle);
        var searchBar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var searchButton = Button("搜尋", Find);
        searchButton.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(searchButton, Dock.Right);
        searchBar.Children.Add(searchButton);
        AutomationProperties.SetName(search, "搜尋支票紀錄");
        searchBar.Children.Add(search);
        DockPanel.SetDock(searchBar, Dock.Top);
        archive.Children.Add(searchBar);
        var open = Button("載入選取紀錄", Open);
        open.Margin = new Thickness(0, 12, 0, 0);
        DockPanel.SetDock(open, Dock.Bottom);
        archive.Children.Add(open);
        var columns = HistoryRow("編號","銀行版型","支票日期","支票抬頭","金額");
        DockPanel.SetDock(columns, Dock.Top);
        archive.Children.Add(columns);
        history.ItemTemplate = new FuncDataTemplate<Cheque>((entry, _) => entry is null ? null :
            HistoryRow($"#{entry.Id}", DisplayName(entry.TemplateId), entry.ChequeDate, entry.Payee,
                entry.Amount == 0 ? "" : entry.Amount.ToString("N0")));
        AutomationProperties.SetName(history, "支票紀錄");
        archive.Children.Add(history);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("5*,24,6*") };
        body.Children.Add(Card(editor));
        var right = Card(archive);
        Grid.SetColumn(right, 2);
        body.Children.Add(right);
        shell.Children.Add(body);
        Content = shell;

        templates.SelectionChanged += async (_, _) => { if (!loading) await Run(ChangeTemplate); };
        search.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await Run(Find); };
        history.DoubleTapped += async (_, e) =>
        {
            if (e.Source is Visual source && global::Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<ListBoxItem>(source) is not null)
                await Run(Open);
        };
        history.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await Run(Open); };
        Closing += async (_, e) =>
        {
            if (closing) return;
            if (!busy && !dirty) return;
            e.Cancel = true;
            if (busy) return;
            await Run(async () =>
            {
                if (await CanDiscard())
                {
                    closing = true;
                    Close();
                }
            });
        };
        Opened += async (_, _) =>
        {
            await Run(Initialize);
            if (store is not null)
                await CheckUpdate(false);
        };
    }

    private static string DisplayName(string id) => id.Length == 0 ? ChequeStore.DefaultTemplate : id;

    private static TextBlock Heading(string text, double size) =>
        new() { Text = text, FontSize = size, FontWeight = FontWeight.SemiBold };

    private static Border Card(Control content) => new()
    {
        Child = content, Padding = new Thickness(18), CornerRadius = new CornerRadius(12),
        BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.Parse("#657583"))
    };

    private static Grid HistoryRow(params string[] values)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("54,94,96,*,102"), Margin = new Thickness(6, 5) };
        for (var index = 0; index < values.Length; index++)
        {
            var cell = new TextBlock
            {
                Text = values[index], TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 6, 0),
                TextAlignment = index == 4 ? TextAlignment.Right : TextAlignment.Left
            };
            ToolTip.SetTip(cell, values[index]);
            Grid.SetColumn(cell, index);
            row.Children.Add(cell);
        }
        return row;
    }

    private Button Button(string label, Func<Task> action)
    {
        var button = new Button { Content = label, MinHeight = 44, Margin = new Thickness(0, 0, 8, 8), VerticalContentAlignment = VerticalAlignment.Center };
        button.Click += async (_, _) => await Run(action);
        return button;
    }

    private MenuItem MenuAction(string label, Func<Task> action)
    {
        var item = new MenuItem { Header = label };
        item.Click += async (_, _) => await Run(action);
        return item;
    }

    private async Task Run(Func<Task> action)
    {
        if (busy) return;
        busy = true;
        shell.IsEnabled = false;
        try { await action(); }
        catch (Exception ex) { Status(ex.Message, true); }
        finally
        {
            shell.IsEnabled = true;
            busy = false;
        }
    }

    private void Status(string message, bool error = false)
    {
        status.Text = message;
        if (error) status.Foreground = Brushes.IndianRed;
        else status.ClearValue(TextBlock.ForegroundProperty);
    }

    private async Task Initialize()
    {
        Directory.CreateDirectory(Library);
        store = new ChequeStore(Path.Combine(folder, "cheques.sqlite3"));
        ListTemplates();
        try { await Select(new Cheque()); }
        catch (Exception ex) when (File.Exists(Coop))
        {
            ShowEntry(new Cheque(), "", await ReportClient.Inputs(""));
            RefreshHistory();
            Status($"合作金庫自訂版型無法讀取。暫時使用內建版型。{ex.Message}", true);
            return;
        }
        RefreshHistory();
    }

    private void ListTemplates()
    {
        loading = true;
        try
        {
            templates.ItemsSource = new[] { ChequeStore.DefaultTemplate }.Concat(
                Directory.EnumerateFiles(Library, "*.lrf")
                    .Select(file => Path.GetFileNameWithoutExtension(file))
                    .Where(name => !name.Equals(ChequeStore.DefaultTemplate, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(name => name, StringComparer.CurrentCulture)).ToArray();
            templates.SelectedItem = DisplayName(current.TemplateId);
        }
        finally { loading = false; }
    }

    private string LayoutFor(string id)
    {
        if (id.Length == 0) return File.Exists(Coop) ? Coop : "";
        if (Path.GetFileName(id) != id || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidOperationException("紀錄中的版型名稱無效。");
        var path = Path.Combine(Library, id + ".lrf");
        if (!File.Exists(path))
            throw new InvalidOperationException($"找不到版型「{id}」。請重新匯入同名的 .lrf 檔案。");
        return path;
    }

    private async Task Select(Cheque entry)
    {
        var path = LayoutFor(entry.TemplateId);
        ShowEntry(entry, path, await ReportClient.Inputs(path));
    }

    private async Task ChangeTemplate()
    {
        if (templates.SelectedItem is not string name || name == DisplayName(current.TemplateId)) return;
        try
        {
            if (await CanDiscard())
                await Select(new Cheque { TemplateId = name == ChequeStore.DefaultTemplate ? "" : name });
        }
        finally
        {
            loading = true;
            templates.SelectedItem = DisplayName(current.TemplateId);
            loading = false;
        }
    }

    private void ShowEntry(Cheque entry, string path, ReportField[] definitions)
    {
        loading = true;
        try
        {
            current = entry;
            layout = path;
            templates.SelectedItem = DisplayName(entry.TemplateId);
            editTitle.Text = entry.Id == 0 ? "新增支票" : $"編輯紀錄 #{entry.Id}";
            fields.Children.Clear();
            inputs.Clear();
            amount = null;
            words = null;
            var hasConversion = definitions.Any(d => d.Kind == FieldKind.Amount)
                && definitions.Any(d => d.Kind == FieldKind.Words);
            whole = hasConversion ? new CheckBox { Content = "加上「整」", IsChecked = entry.Whole } : null;
            foreach (var group in definitions.OrderBy(d => d.Kind).GroupBy(d => d.Kind switch
            {
                <= FieldKind.Words => "支票",
                <= FieldKind.Memo => "存根",
                _ => "其他欄位"
            }))
            {
                fields.Children.Add(Heading(group.Key, 17));
                Grid? pair = null;
                foreach (var definition in group)
                {
                    var value = Value(entry, definition);
                    Control control;
                    if (definition.Kind is FieldKind.Date or FieldKind.ChequeDate or FieldKind.StubDate)
                    {
                        var day = new CalendarDatePicker
                        {
                            DisplayDateStart = new DateTime(1912, 1, 1),
                            SelectedDate = ChequeFormat.ParseDate(value).Date,
                            SelectedDateFormat = global::Avalonia.Controls.CalendarDatePickerFormat.Custom,
                            CustomDateFormatString = "yyyy-MM-dd",
                            MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Stretch
                        };
                        day.SelectedDateChanged += (_, _) => { if (!loading) dirty = true; };
                        control = day;
                    }
                    else
                    {
                        var edit = new TextBox { Text = value, MinHeight = 44, VerticalContentAlignment = VerticalAlignment.Center };
                        edit.PropertyChanged += (_, change) =>
                        {
                            if (loading || change.Property != TextBox.TextProperty) return;
                            dirty = true;
                            if (definition.Kind == FieldKind.Amount) ConvertAmount();
                        };
                        if (definition.Kind == FieldKind.Amount) amount = edit;
                        if (definition.Kind == FieldKind.Words) words = edit;
                        control = edit;
                    }
                    AutomationProperties.SetName(control, definition.Label);
                    inputs.Add(definition, control);
                    var field = new StackPanel { Spacing = 4 };
                    field.Children.Add(new TextBlock { Text = definition.Label });
                    if (definition.Kind == FieldKind.Amount && whole is { } wholeOption)
                    {
                        var convert = new DockPanel();
                        var convertButton = Button("重新轉換", () =>
                        {
                            ConvertAmount();
                            Status(string.IsNullOrEmpty(words?.Text) ? "請先輸入有效金額。" : "已更新中文金額。", string.IsNullOrEmpty(words?.Text));
                            return Task.CompletedTask;
                        });
                        DockPanel.SetDock(convertButton, Dock.Right);
                        convert.Children.Add(convertButton);
                        wholeOption.IsCheckedChanged += (_, _) => { if (!loading) ConvertAmount(); };
                        DockPanel.SetDock(wholeOption, Dock.Right);
                        convert.Children.Add(wholeOption);
                        convert.Children.Add(control);
                        field.Children.Add(convert);
                    }
                    else field.Children.Add(control);
                    if (definition.Kind is FieldKind.ChequeDate or FieldKind.StubDate
                        && group.Any(d => d.Kind == (definition.Kind == FieldKind.ChequeDate ? FieldKind.Payee : FieldKind.StubPayee)))
                    {
                        pair = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,10,4*") };
                        pair.Children.Add(field);
                        fields.Children.Add(pair);
                    }
                    else if (pair is not null)
                    {
                        Grid.SetColumn(field, 2);
                        pair.Children.Add(field);
                        pair = null;
                    }
                    else fields.Children.Add(field);
                }
            }
            dirty = false;
        }
        finally { loading = false; }
    }

    private static string Value(Cheque entry, ReportField field) => field.Kind switch
    {
        FieldKind.ChequeDate => entry.ChequeDate,
        FieldKind.Payee => entry.Payee,
        FieldKind.Amount => entry.Amount == 0 ? "" : entry.Amount.ToString(),
        FieldKind.Words => entry.AmountWords,
        FieldKind.StubDate => entry.StubDate,
        FieldKind.StubPayee => entry.StubPayee,
        FieldKind.Memo => entry.Memo,
        _ => entry.Extra.GetValueOrDefault(field.Key, "")
    };

    private void ConvertAmount()
    {
        dirty = true;
        if (words is not null && amount is not null)
            words.Text = ChequeFormat.ReadAmount(amount.Text ?? "", out var value)
                ? ChequeFormat.Words(value, whole?.IsChecked == true) : "";
    }

    private Cheque BuildEntry()
    {
        var entry = current with { Extra = new Dictionary<string, string>(current.Extra) };
        if (amount is not null)
        {
            if (!ChequeFormat.ReadAmount(amount.Text ?? "", out var number))
            {
                amount.Focus();
                throw new InvalidOperationException("金額須為 1 至 9,999,999,999 的整數，請輸入半形數字。");
            }
            entry = entry with { Amount = number };
        }
        if (whole is not null)
            entry = entry with { Whole = whole.IsChecked == true };
        foreach (var (field, control) in inputs)
        {
            var value = control is CalendarDatePicker day
                ? day.SelectedDate is { Year: > 1911 } date ? ChequeFormat.Date(date)
                    : throw new InvalidOperationException($"請輸入有效的{field.Label}。")
                : ((TextBox)control).Text?.Trim() ?? "";
            entry = field.Kind switch
            {
                FieldKind.ChequeDate => entry with { ChequeDate = value },
                FieldKind.Payee => entry with { Payee = value },
                FieldKind.Words => entry with { AmountWords = value },
                FieldKind.StubDate => entry with { StubDate = value },
                FieldKind.StubPayee => entry with { StubPayee = value },
                FieldKind.Memo => entry with { Memo = value },
                _ => entry
            };
            if (field.Kind is FieldKind.Text or FieldKind.Date) entry.Extra[field.Key] = value;
        }
        return entry.AmountWords.Length == 0 && entry.Amount > 0
            ? entry with { AmountWords = ChequeFormat.Words(entry.Amount, entry.Whole) } : entry;
    }

    private void RefreshHistory()
    {
        var records = store.Search(search.Text ?? "");
        history.ItemsSource = records;
        Status(records.Count == 0 ? "沒有符合條件的支票紀錄。" : $"共 {records.Count} 筆紀錄");
    }

    private Task Find() { RefreshHistory(); return Task.CompletedTask; }

    private async Task New()
    {
        if (!await CanDiscard()) return;
        ShowEntry(new Cheque { TemplateId = current.TemplateId }, layout, inputs.Keys.ToArray());
        inputs.Values.FirstOrDefault()?.Focus();
        Status("新增支票。");
    }

    private Task Save()
    {
        var saved = store.Save(BuildEntry());
        ShowEntry(saved, layout, inputs.Keys.ToArray());
        RefreshHistory();
        Status($"已儲存紀錄 #{saved.Id}");
        return Task.CompletedTask;
    }

    private async Task Open()
    {
        if (history.SelectedItem is not Cheque entry)
            throw new InvalidOperationException("請先選取一筆紀錄。");
        if (!await CanDiscard()) return;
        await Select(entry);
        Status($"已載入紀錄 #{entry.Id}");
    }

    private async Task Import()
    {
        if (!await CanDiscard()) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "匯入 LazReport 支票版型",
            FileTypeFilter = [new FilePickerFileType("LazReport 版型") { Patterns = ["*.lrf"] }]
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not string source) return;
        if (!Path.GetExtension(source).Equals(".lrf", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("請選擇 LazReport 的 .lrf 檔案。");
        var name = Path.GetFileNameWithoutExtension(source);
        var destination = NewLayoutPath(name);
        var definitions = await ReportClient.Inputs(source);
        File.Copy(source, destination);
        ListTemplates();
        ShowEntry(new Cheque { TemplateId = name }, destination, definitions);
        Status($"已匯入版型「{name}」。");
    }

    private async Task Copy()
    {
        if (!await CanDiscard()) return;
        var input = new TextBox { PlaceholderText = "新銀行或版型名稱" };
        AutomationProperties.SetName(input, "新銀行或版型名稱");
        if (!await Ask("複製版型", "輸入新銀行或版型名稱", "複製", "取消", input)) return;
        var name = input.Text?.Trim() ?? "";
        var destination = NewLayoutPath(name);
        var temporary = Directory.CreateDirectory(Path.Combine(Library, $".{Guid.NewGuid():N}"));
        var stage = Path.Combine(temporary.FullName, "copy.lrf");
        try
        {
            await ReportClient.Run("copy", layout, destination: stage);
            var definitions = await ReportClient.Inputs(stage);
            File.Move(stage, destination);
            ListTemplates();
            ShowEntry(new Cheque { TemplateId = name }, destination, definitions);
            Status($"已複製版型「{name}」。");
        }
        finally { temporary.Delete(recursive: true); }
    }

    private string NewLayoutPath(string name)
    {
        if (name.Length is 0 or > 150 || name.EndsWith('.') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidOperationException("請輸入有效的版型名稱。");
        var destination = Path.Combine(Library, name + ".lrf");
        if (name.Equals(ChequeStore.DefaultTemplate, StringComparison.OrdinalIgnoreCase) || File.Exists(destination))
            throw new InvalidOperationException("已有同名版型，請使用其他名稱。");
        return destination;
    }

    private async Task Design()
    {
        if (!await CanDiscard()) return;
        if (current.TemplateId.Length == 0 && layout.Length == 0 && File.Exists(Coop))
            throw new InvalidOperationException("請先修復資料夾內的合作金庫自訂版型 cheque.lrf。");
        var path = current.TemplateId.Length == 0 ? Coop : LayoutFor(current.TemplateId);
        await ReportClient.Run("design", path);
        await Select(current);
    }

    private Task<bool> CanDiscard() => !dirty ? Task.FromResult(true) :
        Ask("尚未儲存", "捨棄目前尚未儲存的變更？", "捨棄", "繼續編輯");

    private Task<bool> Ask(string title, string message, string accept, string? cancel = null, Control? input = null)
    {
        var dialog = new Window
        {
            Title = title, Width = 440, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = FontFamily
        };
        var content = new StackPanel { Margin = new Thickness(22), Spacing = 16 };
        content.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        if (input is not null) content.Children.Add(input);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        if (cancel is not null)
        {
            var no = new Button { Content = cancel, IsCancel = true, MinHeight = 44 };
            no.Click += (_, _) => dialog.Close(false);
            actions.Children.Add(no);
        }
        var yes = new Button { Content = accept, IsDefault = cancel is null || input is not null, MinHeight = 44 };
        yes.Click += (_, _) => dialog.Close(true);
        actions.Children.Add(yes);
        content.Children.Add(actions);
        dialog.Content = content;
        dialog.Opened += (_, _) => (input ?? actions.Children[0]).Focus();
        return dialog.ShowDialog<bool>(this);
    }

    private static void LaunchRepository() =>
        Process.Start(new ProcessStartInfo(Repository) { UseShellExecute = true });

    private async Task CheckUpdate(bool manual)
    {
        if (manual) await OfferUpdate(true);
        else
        {
            try
            {
                var release = await AppUpdate.Check();
                if (release is not null && !closing)
                    await Run(() => OfferUpdate(false, release));
            }
            catch (Exception) { /* Manual checks display connection errors. */ }
        }
    }

    private async Task OfferUpdate(bool manual, AppUpdate.Release? release = null)
    {
        release ??= await AppUpdate.Check();
        if (release is null)
        {
            if (manual) Status("目前沒有可安裝的 Avalonia 正式更新。");
            return;
        }
        if (!await CanDiscard() || !await Ask("有可用的更新", $"下載並安裝 {release.Tag}？", "下載並安裝", "稍後")) return;
        Status("正在下載並驗證更新…");
        await AppUpdate.Install(release);
        closing = true;
        Close();
    }
}
