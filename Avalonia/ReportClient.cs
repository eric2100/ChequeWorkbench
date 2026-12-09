using System;
using System.Diagnostics;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ChequeWorkbench.Avalonia;

internal enum FieldKind { ChequeDate, Payee, Amount, Words, StubDate, StubPayee, Memo, Text, Date }
internal sealed record ReportField(string Key, string Label, FieldKind Kind);
internal sealed record PreviewField(string Label, string Value);
internal sealed record PreviewPage(int Width, int Height, int PaperCode, int Width10, int Height10, PreviewField[] Fields, bool Landscape = false);
internal sealed record PrinterCatalog(string[] Printers, string DefaultPrinter);
internal sealed record PrinterChoice(string Key, string Label);
internal sealed record PrinterPaper(string Key, string Label, int Width10, int Height10);
internal sealed record PrinterOptions(PrinterChoice[] Media, PrinterChoice[] Trays, PrinterPaper[]? Papers = null);
internal sealed record PrintSettings(bool Direct, string Color, string Media, string Tray, string Paper = "");
internal sealed record PrintResult(bool Printed, string? Printer);

internal static class ReportClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        // Free Pascal 3.2.2 can misread adjacent Unicode escapes in Chinese paths and text.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static async Task<ReportField[]> Inputs(string layout)
    {
        var result = await Run("inputs", layout);
        return result.GetProperty("fields").Deserialize<ReportField[]>(Json)!;
    }

    public static async Task<JsonElement> Run(string operation, string layout, Cheque? cheque = null,
        string destination = "", long ownerWindow = 0, string? preferredPrinter = null, TimeSpan? timeout = null,
        string? designScan = null, ScanPlacement? scanPlacement = null, PrintSettings? printSettings = null)
    {
        cheque ??= new();
        var folder = Directory.CreateTempSubdirectory("ChequeReport-");
        try
        {
            var bridge = Path.Combine(AppContext.BaseDirectory, "ReportBridge");
            if (OperatingSystem.IsWindows())
            {
                bridge = Path.Combine(folder.FullName, "ReportBridge.exe");
                await using var binary = typeof(ReportClient).Assembly.GetManifestResourceStream("ReportBridge.exe")
                    ?? throw new InvalidOperationException("找不到報表元件，請使用 Build.ps1 建置。");
                await using var executable = File.Create(bridge);
                await binary.CopyToAsync(executable);
            }
            else if (!File.Exists(bridge))
                throw new InvalidOperationException("找不到報表元件。請完整解壓縮 Ubuntu 版，或使用 build-ubuntu.sh 建置。");

            var request = Path.Combine(folder.FullName, "request.json");
            var response = Path.Combine(folder.FullName, "response.json");
            await File.WriteAllTextAsync(request, JsonSerializer.Serialize(new
            {
                operation, layout, destination, ownerWindow, preferredPrinter = preferredPrinter ?? "",
                designScan = designScan ?? "", scanPlacement, printSettings,
                cheque.StubDate, cheque.ChequeDate,
                cheque.StubPayee, cheque.Payee, cheque.Memo, cheque.Amount, cheque.AmountWords, cheque.Extra
            }, Json));
            var start = new ProcessStartInfo(bridge);
            start.ArgumentList.Add(request);
            start.ArgumentList.Add(response);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("無法開啟報表元件。");
            using var deadline = timeout is { } duration ? new CancellationTokenSource(duration) : null;
            try { await process.WaitForExitAsync(deadline?.Token ?? CancellationToken.None); }
            catch (OperationCanceledException)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) when (process.HasExited) { }
                await process.WaitForExitAsync();
                throw new TimeoutException("讀取印表機逾時。");
            }
            if (process.ExitCode != 0 || !File.Exists(response))
                throw new InvalidOperationException($"報表元件執行失敗（{process.ExitCode}）。");

            using var result = JsonDocument.Parse(await File.ReadAllTextAsync(response));
            if (result.RootElement.TryGetProperty("error", out var error))
                throw new InvalidOperationException(error.GetString());
            return result.RootElement.Clone();
        }
        finally { folder.Delete(recursive: true); }
    }

    public static async Task<PreviewPage> PreparePreview(string layout, Cheque entry, string imageFile)
    {
        var reply = await Run("prepare-preview", layout, entry, imageFile);
        return reply.Deserialize<PreviewPage>(Json) ?? throw new InvalidOperationException("無法讀取預覽。");
    }

    public static async Task<PrinterCatalog> GetPrinters()
    {
        var reply = await Run("printers", "", timeout: TimeSpan.FromSeconds(8));
        return reply.Deserialize<PrinterCatalog>(Json) ?? throw new InvalidOperationException("無法讀取印表機清單。");
    }

    public static async Task<PrinterOptions> GetPrinterOptions(string printer)
    {
        var reply = await Run("printer-options", "", preferredPrinter: printer, timeout: TimeSpan.FromSeconds(8));
        return reply.Deserialize<PrinterOptions>(Json) ?? throw new InvalidOperationException("無法讀取印表機的紙張設定。");
    }

    public static async Task<PrintResult> Print(string layout, Cheque entry, IntPtr ownerWindow, string? preferredPrinter,
        PrintSettings? settings = null)
    {
        var reply = await Run("print", layout, entry, ownerWindow: ownerWindow.ToInt64(), preferredPrinter: preferredPrinter,
            printSettings: settings);
        return reply.Deserialize<PrintResult>(Json) ?? throw new InvalidOperationException("無法讀取列印結果。");
    }
}
