using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace ChequeWorkbench.Avalonia;

internal sealed record PrintPreferences(string Printer, PrintSettings Settings)
{
    public const string FileName = "print-defaults.json";
    public const string LayoutSuffix = ".print-defaults.json";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static PrintPreferences? Load(string folder) => Read(Path.Combine(folder, FileName));

    public static PrintPreferences? LoadForLayout(string layout) => Read(layout + LayoutSuffix);

    private static PrintPreferences? Read(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var preferences = JsonSerializer.Deserialize<PrintPreferences>(File.ReadAllText(path), Json);
            return string.IsNullOrWhiteSpace(preferences?.Printer) || preferences.Settings is null ? null : preferences;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("Could not read print defaults: {0}", error.Message);
            return null;
        }
    }

    public void Save(string folder) => Write(Path.Combine(folder, FileName));

    public void SaveForLayout(string layout) => Write(layout + LayoutSuffix);

    private void Write(string path)
    {
        var pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(pending, JsonSerializer.Serialize(this, Json));
            File.Move(pending, path, overwrite: true);
        }
        finally { File.Delete(pending); }
    }
}
