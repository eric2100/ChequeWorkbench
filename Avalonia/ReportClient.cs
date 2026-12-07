using System;
using System.Diagnostics;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;

namespace ChequeWorkbench.Avalonia;

internal enum FieldKind { ChequeDate, Payee, Amount, Words, StubDate, StubPayee, Memo, Text, Date }
internal sealed record ReportField(string Key, string Label, FieldKind Kind);
internal sealed record PreviewField(string Label, string Value);
internal sealed record PreviewPage(int Width, int Height, PreviewField[] Fields);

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
        string destination = "", long ownerWindow = 0)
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
                operation, layout, destination, ownerWindow, cheque.StubDate, cheque.ChequeDate,
                cheque.StubPayee, cheque.Payee, cheque.Memo, cheque.Amount, cheque.AmountWords, cheque.Extra
            }, Json));
            var start = new ProcessStartInfo(bridge);
            start.ArgumentList.Add(request);
            start.ArgumentList.Add(response);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("無法開啟報表元件。");
            await process.WaitForExitAsync();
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

    public static async Task<bool> Print(string layout, Cheque entry, IntPtr ownerWindow)
    {
        var reply = await Run("print", layout, entry, ownerWindow: ownerWindow.ToInt64());
        return reply.GetProperty("printed").GetBoolean();
    }
}
