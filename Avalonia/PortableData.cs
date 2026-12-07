using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace ChequeWorkbench.Avalonia;

internal static class PortableData
{
    internal const string ArchivedTemplates = "archived";

    public static void Prepare(string destination, string? previous)
    {
        if (Directory.Exists(destination)) return;
        if (previous is null || !Directory.Exists(previous))
        {
            Directory.CreateDirectory(destination);
            return;
        }

        // Move the complete import into place together, so a second copy of the app
        // never opens a half-copied database or overwrites data already in use.
        var stage = destination + ".import-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        try
        {
            var database = Path.Combine(previous, "cheques.sqlite3");
            if (File.Exists(database))
            {
                using var source = Open(database, SqliteOpenMode.ReadOnly);
                using var copy = Open(Path.Combine(stage, "cheques.sqlite3"), SqliteOpenMode.ReadWriteCreate);
                source.BackupDatabase(copy);
            }

            foreach (var source in Directory.EnumerateFiles(previous, "cheque*.lrf*")
                .Where(path => path.EndsWith(".lrf", StringComparison.OrdinalIgnoreCase)
                    || path.EndsWith(".lrf.bak", StringComparison.OrdinalIgnoreCase)))
                File.Copy(source, Path.Combine(stage, Path.GetFileName(source)));

            foreach (var subdirectory in new[] { "templates", Path.Combine("templates", ArchivedTemplates) })
            {
                var previousTemplates = Path.Combine(previous, subdirectory);
                if (!Directory.Exists(previousTemplates)) continue;
                var templates = Directory.CreateDirectory(Path.Combine(stage, subdirectory));
                foreach (var source in Directory.EnumerateFiles(previousTemplates, "*.lrf"))
                    File.Copy(source, Path.Combine(templates.FullName, Path.GetFileName(source)));
            }

            try { Directory.Move(stage, destination); }
            catch (IOException) when (Directory.Exists(destination)) { }
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        }
    }

    private static SqliteConnection Open(string file, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = file, Mode = mode, Pooling = false, DefaultTimeout = 5
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
