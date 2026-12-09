using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace ChequeWorkbench.Avalonia;

internal sealed partial class WorkbenchWindow : Window
{
    private readonly string folder;
    private readonly string? previousFolder;
    private string Library => Path.Combine(folder, "templates");
    private string ArchivedLibrary => Path.Combine(Library, PortableData.ArchivedTemplates);
    private string Coop => Path.Combine(folder, "cheque.lrf");
    private string ArchivedCoop => Path.Combine(ArchivedLibrary, ChequeStore.DefaultTemplate + ".lrf");
    private ChequeStore store = null!;
    private Cheque current = new();
    private string layout = "";
    private bool IsArchivedLayout => Path.GetDirectoryName(layout) == ArchivedLibrary;
    private bool entryAvailable;
    private bool CanManageTemplate => entryAvailable && !IsArchivedLayout;
    private const int HistoryPageSize = 20;
    private int historyPage;
    private string historyFilter = "";
    private readonly Dictionary<ReportField, (Control Control, string Original)> inputs = new();
    private readonly ComboBox templates = new();
    private readonly StackPanel fields = new();
    private readonly TextBlock editTitle = Heading("新增支票", 24);
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBox search = new();
    private readonly ListBox history = new();
    private readonly Grid shell = new() { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
    private readonly KeyboardShortcuts shortcuts;
    private const string AmountShortcut = "Ctrl+R";
    private const string WholeShortcut = "Alt+W";
    private const string AmountHelp = "請輸入半形整數，金額上限為 9,999,999,999 元。";
    private TextBox? amount;
    private TextBlock? amountError;
    private Border? amountErrorFrame;
    private TextBox? stubPayee;
    private string? suggestedStubPayee;
    private TextBox? words;
    private CheckBox? whole;
    private bool loading;
    private bool dirty;
    private bool busy;
    private bool closing;
    private Control? focusAfterAction;
    private Task<PrinterCatalog?>? startupPrinters;
    private string? selectedPrinter;

    public WorkbenchWindow(string folder, string? previousFolder = null)
    {
        this.folder = folder;
        this.previousFolder = previousFolder;
        Title = $"{App.DisplayName} · v{AppUpdate.Version}";
        Width = 1200;
        Height = 810;
        MinWidth = 440;
        MinHeight = 520;
        Classes.Add("workbench");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        shortcuts = new KeyboardShortcuts(this, () => !busy && !closing);
        ComposeWorkspace();

        templates.SelectionChanged += async (_, _) => { if (!loading) await Run(ChangeTemplate); };
        search.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await Run(Find); };
        history.DoubleTapped += async (_, e) =>
        {
            if (e.Source is Visual source && global::Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<ListBoxItem>(source) is not null)
                await Run(Open);
        };
        history.KeyDown += async (_, e) =>
        {
            if (history.SelectedItem is not Cheque || e.Key is not (Key.Enter or Key.Delete)) return;
            e.Handled = true;
            await Run(e.Key == Key.Enter ? Open : DeleteRecord);
        };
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
            FitInitialWindow();
            startupPrinters = LoadPrinters();
            await Run(Initialize);
            if (store is not null)
                await CheckUpdate(false);
        };
    }

    private static string DisplayName(string id) => id.Length == 0 ? ChequeStore.DefaultTemplate : id;

    private async Task Run(Func<Task> action)
    {
        if (busy) return;
        var lastFocus = FocusManager?.GetFocusedElement() as Control;
        busy = true;
        SetBusy(true);
        try { await action(); }
        catch (Exception ex) { ReportError(ex); }
        finally
        {
            SetBusy(false);
            busy = false;
            if (focusAfterAction is { } target)
            {
                focusAfterAction = null;
                target.Focus();
                target.BringIntoView();
            }
            else if (lastFocus is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true }
                && FocusManager?.GetFocusedElement() is not Control { IsEffectivelyEnabled: true })
                lastFocus.Focus();
        }
    }

    private async Task Initialize()
    {
        try { PortableData.Prepare(folder, previousFolder); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Status("無法在執行檔旁建立 data。請把程式移到你可以寫入的資料夾。", true, error.Message);
            return;
        }
        Directory.CreateDirectory(Library);
        store = new ChequeStore(Path.Combine(folder, "cheques.sqlite3"));
        var archivedDefault = false;
        Exception? archiveError = null;
        try { archivedDefault = ArchivePreviousDefaultTemplate(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { archiveError = ex; }
        ListTemplates();
        try { await SelectStartupTemplate(); }
        catch (Exception ex) when (File.Exists(Coop) && !File.Exists(ArchivedCoop))
        {
            ShowEntry(new Cheque(), "", await ReportClient.Inputs(""));
            RefreshHistory();
            Status("打不開合作金庫的自訂版型，已暫時改用內建版型。", true, ex.Message);
            return;
        }
        RefreshHistory();
        if (archiveError is not null)
            Status("無法備份舊版型，已保留目前的合作金庫版型。", true, archiveError.Message);
        else
            Status(archivedDefault ? "已備份舊合作金庫版型，改用修正後的內建版型。" : "");
    }

    private async Task SelectStartupTemplate()
    {
        var saved = DisplayName(PortableData.ReadDefaultTemplate(folder));
        var names = templates.Items.OfType<string>().OrderByDescending(name => name == saved);
        foreach (var name in names)
        {
            try
            {
                await Select(new Cheque { TemplateId = TemplateId(name) });
                return;
            }
            catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning("Could not open template {0}: {1}", name, error.Message);
                if (name == ChequeStore.DefaultTemplate && File.Exists(Coop))
                {
                    ShowEntry(new Cheque(), "", await ReportClient.Inputs(""));
                    Status("打不開合作金庫的自訂版型，已暫時改用內建版型。", true, error.Message);
                    return;
                }
            }
        }

        ShowEntry(new Cheque(), "", [], available: false);
    }

    private static string TemplateId(string name) => name == ChequeStore.DefaultTemplate ? "" : name;

    private Task SetDefaultTemplate()
    {
        if (!CanManageTemplate) throw new InvalidOperationException("請先選擇銀行版型清單中的版型。");
        PortableData.SaveDefaultTemplate(folder, current.TemplateId);
        Status($"下次開啟程式會先選用「{DisplayName(current.TemplateId)}」。");
        return Task.CompletedTask;
    }

    private bool ArchivePreviousDefaultTemplate()
    {
        if (!File.Exists(Coop)) return false;
        string? backup = null;

        try
        {
            using var oldTemplate = new FileStream(Coop, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            // Files with other fingerprints may contain user alignment changes.
            var backupName = Convert.ToHexString(SHA256.HashData(oldTemplate)) switch
            {
                "534C139F578A0CC1531D24C98BB964F2DB0BF71575CF6E3B8021C43AD406AECC" => "cheque.before-v1.3.1.lrf.bak",
                "3E1C792BC47B3810677925CBFBC8CEA7D8211A3D7BF6A93AA838CA313F8F4478" => "cheque.before-v1.3.10.lrf.bak",
                _ => null
            };
            if (backupName is null) return false;
            backup = Path.Combine(folder, backupName);
            if (File.Exists(backup)) return false;
            File.Move(Coop, backup);
            return true;
        }
        catch (IOException) when (!File.Exists(Coop) || (backup is not null && File.Exists(backup)))
        {
            return false;
        }
    }

    private void ListTemplates()
    {
        loading = true;
        try
        {
            var names = Directory.EnumerateFiles(Library, "*.lrf")
                .Select(file => Path.GetFileNameWithoutExtension(file))
                .Where(name => !name.Equals(ChequeStore.DefaultTemplate, StringComparison.OrdinalIgnoreCase))
                .OrderBy(name => name, StringComparer.CurrentCulture);
            templates.ItemsSource = File.Exists(ArchivedCoop)
                ? names.ToArray()
                : names.Prepend(ChequeStore.DefaultTemplate).ToArray();
            templates.IsEnabled = templates.ItemCount > 0;
            UpdateTemplateSelection();
        }
        finally { loading = false; }
    }

    private void UpdateTemplateSelection()
    {
        var name = DisplayName(current.TemplateId);
        templates.PlaceholderText = IsArchivedLayout ? $"{name}（已刪除）"
            : !entryAvailable ? (templates.ItemCount == 0 ? "沒有銀行版型" : "選擇銀行版型") : "";
        templates.SelectedItem = CanManageTemplate ? name : null;
        foreach (var action in activeTemplateActions) action.IsEnabled = CanManageTemplate;
        copyTemplate.IsEnabled = entryAvailable;
        deleteTemplate.IsEnabled = CanManageTemplate;
    }

    private string LayoutFor(string id)
    {
        if (id.Length == 0)
            return File.Exists(ArchivedCoop) ? ArchivedCoop : File.Exists(Coop) ? Coop : "";
        if (Path.GetFileName(id) != id || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidOperationException("紀錄中的版型名稱無效。");
        var path = Path.Combine(Library, id + ".lrf");
        if (File.Exists(path)) return path;
        var archived = Path.Combine(ArchivedLibrary, id + ".lrf");
        if (File.Exists(archived)) return archived;
        throw new InvalidOperationException($"找不到版型「{id}」。請重新匯入同名的 .lrf 檔案。");
    }

    private async Task Select(Cheque entry)
    {
        var path = LayoutFor(entry.TemplateId);
        ShowEntry(entry, path, await ReportClient.Inputs(path));
    }

    private async Task ChangeTemplate()
    {
        if (templates.SelectedItem is not string name || (CanManageTemplate && name == DisplayName(current.TemplateId))) return;
        try
        {
            if (await CanDiscard())
                await Select(new Cheque { TemplateId = TemplateId(name) });
        }
        finally
        {
            loading = true;
            UpdateTemplateSelection();
            loading = false;
        }
    }

    private void ShowEntry(Cheque entry, string path, ReportField[] definitions, bool available = true)
    {
        loading = true;
        try
        {
            current = entry;
            layout = path;
            entryAvailable = available;
            editorCommands.IsEnabled = available;
            UpdateTemplateSelection();
            editTitle.Text = !available ? "選擇銀行版型" : entry.Id == 0 ? "新增支票" : $"編輯支票 #{entry.Id}";
            fields.Children.Clear();
            inputs.Clear();
            amount = null;
            amountError = null;
            amountErrorFrame = null;
            stubPayee = null;
            suggestedStubPayee = entry.Id == 0 && entry.StubPayee.Length == 0 ? entry.Payee : null;
            words = null;
            if (!available)
                fields.Children.Add(new TextBlock
                {
                    Text = "請選擇版型，或從「管理版型」匯入版型。也可以開啟已儲存的支票紀錄。",
                    TextWrapping = TextWrapping.Wrap, Classes = { "secondary" }
                });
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
                fields.Children.Add(new Border
                {
                    Classes = { "rule" },
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(0, 2, 0, 7),
                    Child = Heading(group.Key, 17, 3)
                });
                Grid? pair = null;
                foreach (var definition in group)
                {
                    var value = definition.Kind == FieldKind.StubPayee && suggestedStubPayee is { } suggestion
                        ? suggestion : Value(entry, definition);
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
                        day.SelectedDateChanged += (_, _) => { if (!loading) TrackChanges(); };
                        control = day;
                    }
                    else
                    {
                        var edit = new TextBox
                        {
                            Text = value, MinHeight = 44, VerticalContentAlignment = VerticalAlignment.Center
                        };
                        edit.PropertyChanged += (_, change) =>
                        {
                            if (loading || change.Property != TextBox.TextProperty) return;
                            var text = edit.Text ?? "";
                            if (string.Equals(change.GetOldValue<string?>() ?? "", text, StringComparison.Ordinal)) return;
                            if (ReferenceEquals(amount, edit))
                            {
                                SetAmountError(null);
                                ConvertAmount();
                                return;
                            }
                            if (definition.Kind == FieldKind.Payee && stubPayee is not null && suggestedStubPayee is not null)
                            {
                                suggestedStubPayee = text;
                                stubPayee.Text = text;
                            }
                            if (ReferenceEquals(stubPayee, edit) && text != suggestedStubPayee)
                                suggestedStubPayee = null;
                            TrackChanges();
                        };
                        if (definition.Kind == FieldKind.Amount)
                        {
                            edit.TextAlignment = TextAlignment.Right;
                            amount = edit;
                        }
                        if (definition.Kind == FieldKind.StubPayee) stubPayee = edit;
                        if (definition.Kind == FieldKind.Words) words = edit;
                        control = edit;
                    }
                    AutomationProperties.SetName(control, definition.Label);
                    inputs.Add(definition, (control, ReadControl(control)));
                    var field = new StackPanel { Spacing = 4 };
                    var label = new TextBlock { Text = definition.Label, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
                    AutomationProperties.SetLabeledBy(control, label);
                    if (definition.Kind is FieldKind.Date or FieldKind.ChequeDate or FieldKind.StubDate)
                        AutomationProperties.SetHelpText(control, "請輸入西元日期，格式為年、月、日，例如 2026-12-07。");
                    if (definition.Kind == FieldKind.Amount)
                        AutomationProperties.SetHelpText(control, AmountHelp);
                    field.Children.Add(label);
                    var editor = control;
                    if (definition.Kind == FieldKind.Amount)
                    {
                        amountErrorFrame = new Border
                        {
                            Classes = { "amount-error-frame" }, IsHitTestVisible = false, IsVisible = false
                        };
                        editor = new Grid { Children = { control, amountErrorFrame } };
                    }
                    if (definition.Kind == FieldKind.Amount && whole is { } wholeOption)
                    {
                        var convert = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
                        var convertButton = Command("重算中文金額", "↻", RecalculateAmount);
                        KeyboardShortcuts.SetHint(convertButton, AmountShortcut, letter: 'R');
                        AutomationProperties.SetName(wholeOption, "加上「整」");
                        KeyboardShortcuts.SetHint(wholeOption, WholeShortcut, letter: 'W');
                        convertButton.Margin = new Thickness(8, 0, 0, 0);
                        Grid.SetColumn(convertButton, 2);
                        wholeOption.IsCheckedChanged += (_, _) =>
                        {
                            if (!loading && ReferenceEquals(whole, wholeOption)) ConvertAmount();
                        };
                        wholeOption.Margin = new Thickness(10, 0, 0, 0);
                        Grid.SetColumn(wholeOption, 1);
                        convert.Children.Add(editor);
                        convert.Children.Add(wholeOption);
                        convert.Children.Add(convertButton);
                        field.Children.Add(convert);
                    }
                    else field.Children.Add(editor);
                    if (definition.Kind == FieldKind.Amount)
                    {
                        amountError = new TextBlock { Classes = { "error" }, IsVisible = false, TextWrapping = TextWrapping.Wrap };
                        AutomationProperties.SetLiveSetting(amountError, AutomationLiveSetting.Assertive);
                        field.Children.Add(amountError);
                    }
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
            SetDirty(false);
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
        if (words is not null && amount is not null)
            words.Text = ChequeFormat.ReadAmount(amount.Text ?? "", out var value)
                ? ChequeFormat.Words(value, whole?.IsChecked == true) : "";
        TrackChanges();
    }

    private static string ReadControl(Control control) => control is CalendarDatePicker day
        ? day.SelectedDate is { } date ? ChequeFormat.Date(date) : ""
        : ((TextBox)control).Text ?? "";

    private void TrackChanges() =>
        SetDirty((whole is not null && (whole.IsChecked == true) != current.Whole)
            || inputs.Values.Any(field => ReadControl(field.Control) != field.Original));

    private void SetAmountError(string? message)
    {
        if (amount is null || amountError is null || amountErrorFrame is null) return;
        if (message is null && amountError.IsVisible && status.Text == amountError.Text)
            Status("");
        amountError.Text = message;
        amountError.IsVisible = message is not null;
        amountErrorFrame.IsVisible = message is not null;
        AutomationProperties.SetHelpText(amount, message ?? AmountHelp);
    }

    private long ReadEnteredAmount()
    {
        var text = amount!.Text ?? "";
        if (ChequeFormat.ReadAmount(text, out var number)) return number;

        var message = string.IsNullOrWhiteSpace(text)
            ? "請輸入金額。" : "金額須為 1 至 9,999,999,999 的整數，請輸入半形數字。";
        editorTab.IsChecked = true;
        SetAmountError(message);
        focusAfterAction = amount;
        throw new InvalidOperationException(message);
    }

    private Cheque BuildEntry()
    {
        var entry = current with { Extra = new Dictionary<string, string>(current.Extra) };
        if (amount is not null)
            entry = entry with { Amount = ReadEnteredAmount() };
        if (whole is not null)
            entry = entry with { Whole = whole.IsChecked == true };
        foreach (var (field, input) in inputs)
        {
            if (input.Control is CalendarDatePicker day && day.SelectedDate is not { Year: > 1911 })
                throw new InvalidOperationException($"請檢查「{field.Label}」的日期。");
            var value = ReadControl(input.Control).Trim();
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
        var (records, count, page) = store.SearchPage(historyFilter, historyPage, HistoryPageSize);
        historyPage = page;
        UpdateArchive(records, count);
    }

    private Task Find()
    {
        archiveTab.IsChecked = true;
        historyFilter = search.Text?.Trim() ?? "";
        historyPage = 0;
        RefreshHistory();
        Status("");
        return Task.CompletedTask;
    }

    private Task ChangeHistoryPage(int step)
    {
        historyPage += step;
        RefreshHistory();
        var pageButton = step < 0 ? previousPage : nextPage;
        focusAfterAction = historyPagination.IsVisible && pageButton.IsEnabled ? pageButton
            : history.IsVisible ? history : search;
        return Task.CompletedTask;
    }

    private async Task DeleteRecord()
    {
        if (history.SelectedItem is not Cheque entry) return;
        var deletingOpenRecord = current.Id == entry.Id;
        var note = deletingOpenRecord && dirty ? " 目前尚未儲存的變更也會一併捨棄。" : "";
        if (!await Ask("刪除支票紀錄", $"要刪除紀錄 #{entry.Id} 嗎？刪除後無法復原。{note}", "刪除", "取消")) return;

        var deleted = store.Delete(entry.Id);
        if (deletingOpenRecord)
        {
            if (IsArchivedLayout) await SelectStartupTemplate();
            else ShowEntry(new Cheque { TemplateId = current.TemplateId }, layout, inputs.Keys.ToArray());
        }
        RefreshHistory();
        focusAfterAction = history.IsVisible ? history : search;
        Status(deleted ? $"已刪除紀錄 #{entry.Id}。" : $"找不到紀錄 #{entry.Id}，可能已被刪除。");
    }

    private Task RecalculateAmount()
    {
        ReadEnteredAmount();
        ConvertAmount();
        Status("已更新中文金額。");
        return Task.CompletedTask;
    }

    private async Task New()
    {
        if (!await CanDiscard()) return;
        if (IsArchivedLayout) await SelectStartupTemplate();
        else ShowEntry(new Cheque { TemplateId = current.TemplateId }, layout, inputs.Keys.ToArray());
        global::Avalonia.Threading.Dispatcher.UIThread.Post(FocusEditor);
        Status("新增支票。");
    }

    private async Task DirectPrint()
    {
        var entry = BuildEntry();
        var printingLayout = layout;
        var preset = PrintPreferences.LoadForLayout(ScanLayout(entry.TemplateId));
        var catalog = await ReadPrinters();
        if (preset is not null && catalog?.Printers.Contains(preset.Printer, StringComparer.Ordinal) != true)
            throw new InvalidOperationException("找不到這個版型的預設印表機，請在列印預覽中重新選擇。");
        Status(preset?.Settings.Direct == true ? "正在送出列印…" : "正在開啟列印對話框…");
        var result = await ReportClient.Print(printingLayout, entry, TryGetPlatformHandle()?.Handle ?? IntPtr.Zero,
            preset?.Printer ?? (catalog is null ? null : selectedPrinter), preset?.Settings);
        if (result.Printed && result.Printer is { Length: > 0 } actualPrinter) selectedPrinter = actualPrinter;
        Status(result.Printed ? "已送到列印佇列。" : "已取消列印。");
    }

    private static async Task<PrinterCatalog?> LoadPrinters()
    {
        try { return await ReportClient.GetPrinters(); }
        catch (Exception error)
        {
            Trace.TraceWarning("Could not read printers: {0}", error.Message);
            return null;
        }
    }

    private async Task<PrinterCatalog?> ReadPrinters()
    {
        var pending = startupPrinters ?? LoadPrinters();
        startupPrinters = null;
        var catalog = await pending;
        if (catalog is null) return null;
        if (!catalog.Printers.Contains(selectedPrinter, StringComparer.Ordinal))
        {
            selectedPrinter = catalog.Printers.Contains(catalog.DefaultPrinter, StringComparer.Ordinal)
                ? catalog.DefaultPrinter
                : catalog.Printers.FirstOrDefault();
        }
        return catalog;
    }

    private async Task ShowPrintPreview()
    {
        var entry = BuildEntry();
        var preferencesLayout = ScanLayout(entry.TemplateId);
        var temporary = Directory.CreateTempSubdirectory("ChequePreview-");
        try
        {
            Status("正在準備列印預覽…");
            var previewLayout = "";
            if (layout.Length != 0)
            {
                previewLayout = Path.Combine(temporary.FullName, "preview.lrf");
                File.Copy(layout, previewLayout);
            }
            var image = Path.Combine(temporary.FullName, "preview.png");
            var printers = ReadPrinters();
            var page = await ReportClient.PreparePreview(previewLayout, entry, image);
            var catalog = await printers;
            using var bitmap = new Bitmap(image);
            using var guide = PreviewGuide(preferencesLayout, bitmap, page);
            var preview = new PrintPreviewWindow(DisplayName(entry.TemplateId), page, bitmap, catalog, selectedPrinter,
                (owner, printer, settings) => ReportClient.Print(previewLayout, entry, owner, printer, settings),
                defaults: PrintPreferences.LoadForLayout(preferencesLayout) ?? PrintPreferences.Load(folder),
                saveDefaults: preferences => preferences.SaveForLayout(preferencesLayout),
                scanPreview: guide);
            await preview.ShowDialog(this);
            if (preview.SelectedPrinter is { } printer) selectedPrinter = printer;
            Status(preview.HasSubmittedPrint ? "已送到列印佇列。" : "");
        }
        finally { temporary.Delete(recursive: true); }
    }

    private static Bitmap? PreviewGuide(string layout, Bitmap printing, PreviewPage page)
    {
        if (ChequeScan.AttachedTo(layout) is not { } path) return null;
        try
        {
            using var guide = new Bitmap(path);
            return ChequeScan.Overlay(printing, guide, page, ChequeScan.ReadPlacement(layout));
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException
            or UnauthorizedAccessException) { return null; }
    }

    private Task Save()
    {
        var saved = store.Save(BuildEntry());
        ShowEntry(saved, layout, inputs.Keys.ToArray());
        historyPage = 0;
        RefreshHistory();
        Status($"已儲存紀錄 #{saved.Id}");
        return Task.CompletedTask;
    }

    private async Task Open()
    {
        if (history.SelectedItem is not Cheque entry)
            throw new InvalidOperationException("請先選一筆紀錄。");
        if (!await CanDiscard()) return;
        await Select(entry);
        editorTab.IsChecked = true;
        global::Avalonia.Threading.Dispatcher.UIThread.Post(FocusEditor);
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
            throw new InvalidOperationException("請選擇副檔名為 .lrf 的 LazReport 版型。");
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
            throw new InvalidOperationException("請換個版型名稱，最多 150 個字，結尾不能是句點。");
        var destination = Path.Combine(Library, name + ".lrf");
        if (name.Equals(ChequeStore.DefaultTemplate, StringComparison.OrdinalIgnoreCase) || File.Exists(destination))
            throw new InvalidOperationException("這個名稱已有版型使用，請換個名稱。");
        if (File.Exists(Path.Combine(ArchivedLibrary, name + ".lrf")))
            throw new InvalidOperationException("同名版型已保留供舊紀錄使用，請換個名稱。");
        return destination;
    }

    private async Task DeleteTemplate()
    {
        if (!CanManageTemplate || !await CanDiscard()) return;
        var name = DisplayName(current.TemplateId);
        if (!await Ask("移除銀行版型", $"要從清單移除「{name}」嗎？已儲存的支票仍可使用這個版型補印。", "移除", "取消")) return;

        Directory.CreateDirectory(ArchivedLibrary);
        var archived = Path.Combine(ArchivedLibrary, name + ".lrf");
        if (layout.Length > 0)
            File.Move(layout, archived);
        else
        {
            var staged = Path.Combine(ArchivedLibrary, $".{Guid.NewGuid():N}.lrf");
            try
            {
                await ReportClient.Run("copy", "", destination: staged);
                File.Move(staged, archived);
            }
            finally { File.Delete(staged); }
        }

        ListTemplates();
        await SelectStartupTemplate();
        if (DisplayName(PortableData.ReadDefaultTemplate(folder)) == name)
            PortableData.SaveDefaultTemplate(folder, current.TemplateId);
        Status($"已從銀行版型清單移除「{name}」。");
    }

    private string ScanLayout(string templateId) => templateId.Length == 0
        ? Coop : Path.Combine(Library, templateId + ".lrf");

    private Task Design()
    {
        var scanLayout = ScanLayout(current.TemplateId);
        return OpenDesigner(ChequeScan.AttachedTo(scanLayout), ChequeScan.ReadPlacement(scanLayout));
    }

    private async Task SetChequeScan()
    {
        var images = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "選擇支票掃描圖",
            FileTypeFilter = [new FilePickerFileType("支票掃描圖")
                { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.JPG", "*.JPEG", "*.PNG"] }]
        });
        if (images.Count == 0) return;
        var image = images[0].TryGetLocalPath()
            ?? throw new InvalidOperationException("請選擇已下載到這台電腦的圖片。");
        using var scan = new Bitmap(image);
        var crop = await new ChequeScanWindow(scan).ShowDialog<Rect?>(this);
        if (crop is not { } area) return;
        var scanLayout = ScanLayout(current.TemplateId);
        ChequeScan.Save(scan, area, scanLayout + ChequeScan.Suffix);
        File.Delete(scanLayout + ChequeScan.PlacementSuffix);
        Status("已設定支票底圖。可在版型設計和列印預覽核對位置。");
    }

    private async Task DesignWithScan()
    {
        var images = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "選擇 A4 掃描圖",
            FileTypeFilter = [new FilePickerFileType("JPEG 掃描圖") { Patterns = ["*.jpg", "*.jpeg", "*.JPG", "*.JPEG"] }]
        });
        if (images.Count == 0) return;
        var image = images[0].TryGetLocalPath()
            ?? throw new InvalidOperationException("請選擇已下載到這台電腦的 JPG 檔案。");
        Bitmap scan;
        try { scan = new Bitmap(image); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException)
        {
            throw new InvalidOperationException("無法讀取這張掃描圖。請選擇有效的 JPG 檔案。", error);
        }
        using (scan)
        {
            var placement = await new ScanAlignmentWindow(scan).ShowDialog<ScanPlacement?>(this);
            if (placement is not null) await OpenDesigner(image, placement);
        }
    }

    private async Task OpenDesigner(string? scan, ScanPlacement? placement = null)
    {
        if (!await CanDiscard()) return;
        if (current.TemplateId.Length == 0 && layout.Length == 0 && File.Exists(Coop))
            throw new InvalidOperationException("請先修復合作金庫的自訂版型 cheque.lrf，再調整版型。");
        var path = current.TemplateId.Length == 0 ? Coop : LayoutFor(current.TemplateId);
        await ReportClient.Run("design", path, designScan: scan, scanPlacement: placement);
        await Select(current);
    }

    private Task<bool> CanDiscard() => !dirty ? Task.FromResult(true) :
        Ask("尚未儲存", "變更還沒儲存。要捨棄這些變更嗎？", "捨棄", "繼續編輯");

    private Task<bool> Ask(string title, string message, string accept, string? cancel = null,
        Control? input = null, Control? details = null) => Ask(this, title, message, accept, cancel, input, details);

    private static Task<bool> Ask(Window owner, string title, string message, string accept, string? cancel = null,
        Control? input = null, Control? details = null)
    {
        var dialog = new Window
        {
            Title = title, Width = 460, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Classes = { "workbench" }
        };
        var content = new StackPanel { Margin = new Thickness(24), Spacing = 18 };
        content.Children.Add(Heading(title, 20));
        content.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        if (details is not null) content.Children.Add(details);
        if (input is not null) content.Children.Add(input);
        var keys = new KeyboardShortcuts(dialog);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        if (cancel is not null)
        {
            var no = new Button { Content = cancel, IsCancel = true, Classes = { "command" } };
            AutomationProperties.SetName(no, cancel);
            no.Click += (_, _) => dialog.Close(false);
            keys.Add("Escape", cancel, () => dialog.Close(false), no, display: "Esc", letter: 'X');
            actions.Children.Add(no);
        }
        var yes = new Button
        {
            Content = accept,
            IsDefault = cancel is null || input is not null, Classes = { "command" }
        };
        AutomationProperties.SetName(yes, accept);
        if (cancel is null || input is not null || details is not null) yes.Classes.Add("primary");
        yes.Click += (_, _) => dialog.Close(true);
        if (cancel is null) keys.Add("Escape", accept, () => dialog.Close(true), yes, display: "Esc / Enter", letter: 'X');
        else keys.Add("Alt+Y", accept, () => dialog.Close(true), yes, display: input is null ? "Alt+Y" : "Alt+Y / Enter", letter: 'Y');
        actions.Children.Add(yes);
        content.Children.Add(actions);
        dialog.Content = content;
        dialog.Opened += (_, _) => (input ?? actions.Children[0]).Focus();
        return dialog.ShowDialog<bool>(owner);
    }

    private static HyperlinkButton DialogLink(string label, string address)
    {
        var link = new HyperlinkButton
        {
            Content = label, NavigateUri = new Uri(address), HotKey = KeyGesture.Parse("Alt+G"),
            MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetName(link, label);
        KeyboardShortcuts.SetHint(link, "Alt+G", letter: 'G');
        return link;
    }

    private static void OpenWebsite(string address) =>
        Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });

    private static string ReleaseUrl(AppUpdate.Release release) => $"{App.RepositoryUrl}/releases/tag/{release.Tag}";

    internal Task<bool> ConfirmUpdate(AppUpdate.Release release)
    {
        var display = Regex.Replace(release.Notes, @"(?m)^ {0,3}(?:#{1,6}[ \t]+|[-+*][ \t]+)",
            match => match.Value.TrimStart().StartsWith('#') ? "" : "• ");
        display = Regex.Replace(display, @"(?<!\x60)\x60([^\x60\r\n]+)\x60(?!\x60)", "$1");
        var text = new SelectableTextBlock
        {
            Text = string.IsNullOrWhiteSpace(display) ? "這個版本沒有提供更新說明。" : display,
            TextWrapping = TextWrapping.Wrap
        };
        var notes = new ScrollViewer
        {
            MaxHeight = 224, Focusable = true, Content = text,
            HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        };
        AutomationProperties.SetName(notes, "更新說明");
        var details = new StackPanel { Spacing = 8 };
        details.Children.Add(Heading("更新說明", 16, 2));
        details.Children.Add(new Border
        {
            Classes = { "paper", "rule" }, Padding = new Thickness(12),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = notes
        });
        if (release.CanInstall) details.Children.Add(DialogLink("GitHub 發布頁面", ReleaseUrl(release)));
        return release.CanInstall
            ? Ask("有新版本", release.Distribution == AppUpdate.Distribution.UbuntuDeb
                ? $"要下載並安裝 {release.Tag} 嗎？安裝時請依 Ubuntu 的提示授權。"
                : $"要下載並安裝 {release.Tag} 嗎？", "下載並安裝", "稍後", details: details)
            : Ask("有新版本", $"{release.Tag} 已提供 Ubuntu 版。", "開啟下載頁面", "稍後", details: details);
    }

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
        if (release is null)
        {
            Status("正在檢查更新…");
            release = await AppUpdate.Check();
        }
        if (release is null)
        {
            if (manual) Status("目前沒有新版可下載。");
            return;
        }
        if (!await ConfirmUpdate(release)) return;
        if (!release.CanInstall)
        {
            OpenWebsite(ReleaseUrl(release));
            Status("已開啟 GitHub 下載頁面。");
            return;
        }
        if (!await CanDiscard()) return;
        Status("正在下載更新…");
        try
        {
            if (!await AppUpdate.Install(release, ShowDownloadProgress, message => Status(message)))
            {
                Status("已取消安裝更新。");
                return;
            }
            if (release.Distribution == AppUpdate.Distribution.UbuntuDeb)
            {
                try { AppUpdate.RestartDebian(); }
                catch (Exception error)
                {
                    await Ask("更新已安裝", $"{release.Tag} 已安裝。請從應用程式選單重新開啟「{App.DisplayName}」。", "關閉程式");
                    Trace.TraceWarning(error.ToString());
                }
            }
        }
        finally { downloadProgress.IsVisible = false; }
        closing = true;
        Close();
    }
}
