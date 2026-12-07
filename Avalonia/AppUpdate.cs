using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace ChequeWorkbench.Avalonia;

internal static class AppUpdate
{
    private const string Repository = "eric2100/ChequeWorkbench";
    internal static string AssetName => OperatingSystem.IsLinux()
        ? "ChequeWorkbench-Avalonia-ubuntu-x64.tar.gz" : "ChequeWorkbench-Avalonia-win-x64.exe";
    private static readonly Version Current = typeof(AppUpdate).Assembly.GetName().Version!;
    public static string Version => Current.ToString(3);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };

    internal sealed record Release(string Tag, string Digest, long Size, string Notes);

    static AppUpdate()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("ChequeWorkbench-Avalonia/" + Version);
    }

    public static async Task<Release?> Check()
    {
        using var response = await Http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest");
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return ReadRelease(await response.Content.ReadAsStringAsync());
    }

    internal static Release? ReadRelease(string json)
    {
        using var release = JsonDocument.Parse(json);
        var root = release.RootElement;
        if (root.TryGetProperty("draft", out var draft) && draft.GetBoolean()
            || root.TryGetProperty("prerelease", out var preview) && preview.GetBoolean())
            return null;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        var parts = (tag.StartsWith('v') ? tag[1..] : tag).Split('.');
        if (parts.Length != 3 || parts.Any(part => part.Length == 0 || part.Any(ch => !char.IsAsciiDigit(ch)))
            || !System.Version.TryParse(string.Join(".", parts) + ".0", out var version) || version <= Current)
            return null;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != AssetName) continue;
            var digest = asset.TryGetProperty("digest", out var value) ? value.GetString() : null;
            var size = asset.GetProperty("size").GetInt64();
            if (digest is { Length: 71 } && digest.StartsWith("sha256:", StringComparison.Ordinal)
                && digest[7..].All(Uri.IsHexDigit) && size > 0)
            {
                var notes = root.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String
                    ? body.GetString()!.Trim() : "";
                return new Release(tag, digest[7..], size, notes);
            }
        }
        return null;
    }

    internal static async Task CopyUpdate(Stream input, Stream output, long expectedSize, Action<int> progress)
    {
        if (expectedSize <= 0) throw new ArgumentOutOfRangeException(nameof(expectedSize));
        var buffer = new byte[81920];
        long received = 0;
        var previousPercent = 0;
        progress(0);
        int count;
        while ((count = await input.ReadAsync(buffer.AsMemory())) != 0)
        {
            if (expectedSize - received < count)
                throw new InvalidDataException("下載的檔案大小不符。請重新下載。");
            await output.WriteAsync(buffer.AsMemory(0, count));
            received += count;
            var percent = Math.Min(99, (int)(100.0 * received / expectedSize));
            if (percent == previousPercent) continue;
            previousPercent = percent;
            progress(percent);
        }
        if (received != expectedSize)
            throw new InvalidDataException("更新檔沒有下載完整。請重新下載。");
        progress(100);
    }

    public static async Task Install(Release release, Action<int> progress)
    {
        var target = Environment.ProcessPath ?? throw new InvalidOperationException("找不到目前的執行檔。");
        if (!Path.GetFileName(target).Equals(AssetName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("請使用正式發布的 Avalonia 執行檔進行自動更新。");

        var stage = target + "." + Guid.NewGuid().ToString("N") + ".update";
        try
        {
            using var response = await Http.GetAsync(
                $"https://github.com/{Repository}/releases/download/{release.Tag}/{AssetName}",
                HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            await using (var input = await response.Content.ReadAsStreamAsync())
            await using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                await CopyUpdate(input, output, release.Size, progress);
                output.Position = 0;
                if (!Convert.ToHexString(await SHA256.HashDataAsync(output))
                    .Equals(release.Digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("更新檔未通過完整性檢查。請重新下載。");
            }

            static string Literal(string value) => "'" + value.Replace("'", "''") + "'";
            var script = $$"""
                $ErrorActionPreference = 'Stop'
                $target = {{Literal(target)}}
                $stage = {{Literal(stage)}}
                $backup = $stage + '.bak'
                try {
                    Wait-Process -Id {{Environment.ProcessId}} -ErrorAction SilentlyContinue
                    $algorithm = [Security.Cryptography.SHA256]::Create()
                    try {
                        $stream = [IO.File]::OpenRead($stage)
                        try { $hash = [BitConverter]::ToString($algorithm.ComputeHash($stream)).Replace('-', '') }
                        finally { $stream.Dispose() }
                    } finally { $algorithm.Dispose() }
                    if ($hash -ne '{{release.Digest}}') {
                        throw 'SHA-256 mismatch'
                    }
                    [IO.File]::Replace($stage, $target, $backup)
                    try { Start-Process -FilePath $target -ErrorAction Stop }
                    catch {
                        [IO.File]::Replace($backup, $target, $null)
                        throw
                    }
                    [IO.File]::Delete($backup)
                } catch {
                    Add-Type -AssemblyName System.Windows.Forms
                    [void][System.Windows.Forms.MessageBox]::Show("更新未完成。請重新開啟程式，或從專案網站下載新版。`r`n$_", "支票套印")
                } finally {
                    [IO.File]::Delete($stage)
                }
                """;
            var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
                @"WindowsPowerShell\v1.0\powershell.exe"))
            { CreateNoWindow = true, UseShellExecute = false };
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-EncodedCommand");
            start.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(script)));
            using var updater = Process.Start(start) ?? throw new InvalidOperationException("無法啟動更新程式。");
        }
        catch
        {
            File.Delete(stage);
            throw;
        }
    }
}
