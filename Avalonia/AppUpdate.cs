using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ChequeWorkbench.Avalonia;

internal static class AppUpdate
{
    private const string WindowsAsset = "checkbook.exe";
    private static readonly string[] WindowsFileNames =
        [WindowsAsset, "Checkbook-Avalonia-win-x64.exe", "ChequeWorkbench-Avalonia-win-x64.exe"];
    private const string LinuxExecutable = "/usr/lib/chequeworkbench/ChequeWorkbench-Avalonia-ubuntu-x64";
    private const string LinuxInstaller = "/usr/lib/chequeworkbench/install-update";
    private const string LinuxLauncher = "/usr/bin/chequeworkbench";
    private static readonly Version Current = typeof(AppUpdate).Assembly.GetName().Version!;
    public static string Version => Current.ToString(3);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };

    internal enum Distribution { Windows, UbuntuPortable, UbuntuDeb }

    internal static Distribution Platform => !OperatingSystem.IsLinux() ? Distribution.Windows
        : Environment.ProcessPath == LinuxExecutable ? Distribution.UbuntuDeb : Distribution.UbuntuPortable;

    internal static string AssetFor(Distribution distribution, string version) => distribution switch
    {
        Distribution.UbuntuDeb => $"chequeworkbench_{version}_amd64.deb",
        Distribution.UbuntuPortable => "ChequeWorkbench-Avalonia-ubuntu-x64.tar.gz",
        _ => WindowsAsset
    };

    internal static bool IsWindowsUpdateTarget(string path) =>
        WindowsFileNames.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);

    internal sealed record Release(string Tag, string PackageVersion, string Asset, string Digest, long Size,
        string Notes, Distribution Distribution)
    {
        public bool CanInstall => Distribution != Distribution.UbuntuPortable;
    }

    static AppUpdate()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd(App.EnglishName + "/" + Version);
    }

    public static async Task<Release?> Check()
    {
        using var response = await Http.GetAsync($"https://api.github.com/repos/{App.Repository}/releases/latest");
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return ReadRelease(await response.Content.ReadAsStringAsync());
    }

    internal static Release? ReadRelease(string json, Distribution? distribution = null)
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
        var platform = distribution ?? Platform;
        var packageVersion = version.ToString(3);
        var expectedAssets = platform == Distribution.Windows ? WindowsFileNames : [AssetFor(platform, packageVersion)];
        foreach (var expectedAsset in expectedAssets)
        {
            foreach (var asset in root.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != expectedAsset) continue;
                var digest = asset.TryGetProperty("digest", out var value) ? value.GetString() : null;
                var size = asset.GetProperty("size").GetInt64();
                if (digest is not { Length: 71 } || !digest.StartsWith("sha256:", StringComparison.Ordinal)
                    || !digest[7..].All(Uri.IsHexDigit) || size <= 0)
                    continue;
                var notes = root.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String
                    ? body.GetString()!.Trim() : "";
                return new Release(tag, packageVersion, expectedAsset, digest[7..], size, notes, platform);
            }
        }
        return null;
    }

    internal static async Task CopyUpdate(Stream input, Stream output, long expectedSize, Action<int> progress,
        CancellationToken cancellationToken = default)
    {
        if (expectedSize <= 0) throw new ArgumentOutOfRangeException(nameof(expectedSize));
        var buffer = new byte[81920];
        long received = 0;
        var previousPercent = 0;
        progress(0);
        int count;
        while ((count = await input.ReadAsync(buffer.AsMemory(), cancellationToken)) != 0)
        {
            if (expectedSize - received < count)
                throw new InvalidDataException("下載的檔案大小不符。請重新下載。");
            await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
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

    public static async Task<bool> Install(Release release, Action<int> progress, Action<string> status)
    {
        if (!release.CanInstall || release.Distribution != Platform)
            throw new InvalidOperationException("請從 GitHub 發布頁面下載適用於這個版本的更新檔。");
        if (release.Distribution == Distribution.UbuntuDeb)
            return await InstallDebian(release, progress, status);

        var target = Environment.ProcessPath ?? throw new InvalidOperationException("找不到目前的執行檔。");
        if (!IsWindowsUpdateTarget(target))
            throw new InvalidOperationException("請使用正式發布的 Avalonia 執行檔進行自動更新。");

        var stage = target + "." + Guid.NewGuid().ToString("N") + ".update";
        try
        {
            await Download(release, stage, progress);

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
                    [void][System.Windows.Forms.MessageBox]::Show("更新未完成。請重新開啟程式，或從專案網站下載新版。`r`n$_", {{Literal(App.DisplayName)}})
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
            return true;
        }
        catch
        {
            File.Delete(stage);
            throw;
        }
    }

    private static async Task Download(Release release, string stage, Action<int> progress)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        using var response = await Http.GetAsync(
            $"{App.RepositoryUrl}/releases/download/{release.Tag}/{release.Asset}",
            HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        await using var output = new FileStream(stage, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        await CopyUpdate(input, output, release.Size, progress, timeout.Token);
        output.Position = 0;
        if (!Convert.ToHexString(await SHA256.HashDataAsync(output, timeout.Token))
            .Equals(release.Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("更新檔未通過完整性檢查。請重新下載。");
    }

    private static async Task<bool> InstallDebian(Release release, Action<int> progress, Action<string> status)
    {
        if (!File.Exists(LinuxInstaller) || !File.Exists("/usr/bin/pkexec"))
            throw new InvalidOperationException("找不到 Ubuntu 更新元件。請從 GitHub 下載新版 .deb 安裝。");

        var directory = Directory.CreateTempSubdirectory("chequeworkbench-update-");
        try
        {
            var stage = Path.Combine(directory.FullName, release.Asset);
            await Download(release, stage, progress);
            status("等待 Ubuntu 授權並安裝更新…");
            var start = new ProcessStartInfo("/usr/bin/pkexec") { RedirectStandardError = true };
            foreach (var argument in new[] { "--disable-internal-agent", LinuxInstaller, stage, release.Digest, release.PackageVersion })
                start.ArgumentList.Add(argument);
            using var installer = Process.Start(start) ?? throw new InvalidOperationException("無法啟動 Ubuntu 更新程式。");
            var errors = installer.StandardError.ReadToEndAsync();
            await installer.WaitForExitAsync();
            var details = (await errors).Trim();
            if (installer.ExitCode == 126) return false;
            if (installer.ExitCode != 0)
                throw new InvalidOperationException("Ubuntu 無法安裝更新。請確認已授權，或從 GitHub 下載新版 .deb 安裝。",
                    new Exception(details));
            return true;
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    public static void RestartDebian()
    {
        var start = new ProcessStartInfo(LinuxLauncher);
        foreach (var argument in Environment.GetCommandLineArgs().Skip(1)) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("無法重新開啟程式。");
    }
}
