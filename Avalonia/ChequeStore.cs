using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace ChequeWorkbench.Avalonia;

internal sealed record Cheque
{
    public long Id { get; init; }
    public string StubDate { get; init; } = "";
    public string ChequeDate { get; init; } = "";
    public string StubPayee { get; init; } = "";
    public string Payee { get; init; } = "";
    public string Memo { get; init; } = "";
    public long Amount { get; init; }
    public string AmountWords { get; init; } = "";
    public bool Whole { get; init; }
    public string TemplateId { get; init; } = "";
    public Dictionary<string, string> Extra { get; init; } = new();
}

internal static class ChequeFormat
{
    private const long Maximum = 9999999999;

    public static bool ReadAmount(string text, out long amount) =>
        long.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out amount)
        && amount is > 0 and <= Maximum;

    public static string Date(DateTimeOffset date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateTimeOffset ParseDate(string text) =>
        DateTimeOffset.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        && date.Year > 1911 ? date : DateTimeOffset.Now;

    public static string Words(long amount, bool whole)
    {
        if (amount is < 1 or > Maximum)
            return "";

        string[] groups = ["", "萬", "億"];
        string[] units = ["", "拾", "佰", "仟"];
        long[] divisors = [1, 10_000, 100_000_000];
        int[] places = [1, 10, 100, 1000];
        var words = new StringBuilder();
        var pendingZero = false;
        for (var group = 2; group >= 0; group--)
        {
            var part = (int)(amount / divisors[group] % 10_000);
            if (part == 0)
            {
                pendingZero = words.Length > 0;
                continue;
            }
            for (var place = 3; place >= 0; place--)
            {
                var digit = part / places[place] % 10;
                if (digit == 0)
                {
                    pendingZero = words.Length > 0;
                    continue;
                }
                if (pendingZero)
                    words.Append('零');
                pendingZero = false;
                words.Append("零壹貳參肆伍陸柒捌玖"[digit]).Append(units[place]);
            }
            words.Append(groups[group]);
            pendingZero = false;
        }
        return words.Append(whole ? "元整" : "元").ToString();
    }
}

internal sealed class ChequeStore
{
    public const string DefaultTemplate = "合作金庫";
    private const string LegacyColumns = "id,stub_date,cheque_date,stub_payee,payee,memo,amount,amount_words,whole";
    private readonly string connectionString;

    public ChequeStore(string file)
    {
        connectionString = new SqliteConnectionStringBuilder { DataSource = file, DefaultTimeout = 5 }.ToString();
        using var connection = Open();
        using var migration = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = migration;
        command.CommandText = "PRAGMA user_version";
        var version = (long)command.ExecuteScalar()!;
        if (version > 2)
            throw new InvalidOperationException($"請使用較新版的「{App.DisplayName}」開啟資料庫。");

        if (version < 2)
        {
            command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='cheques'";
            var existing = command.ExecuteScalar() is not null;
            if (existing)
            {
                command.CommandText = "ALTER TABLE cheques RENAME TO cheques_legacy";
                command.ExecuteNonQuery();
            }
            command.CommandText = """
                CREATE TABLE cheques (
                    id INTEGER PRIMARY KEY, stub_date TEXT NOT NULL, cheque_date TEXT NOT NULL,
                    stub_payee TEXT NOT NULL, payee TEXT NOT NULL, memo TEXT NOT NULL,
                    amount INTEGER NOT NULL CHECK(amount BETWEEN 0 AND 9999999999),
                    amount_words TEXT NOT NULL, whole INTEGER NOT NULL CHECK(whole IN (0,1)),
                    template_id TEXT NOT NULL DEFAULT '', extra_json TEXT NOT NULL DEFAULT '{}'
                );
                """;
            command.ExecuteNonQuery();
            if (existing)
            {
                command.CommandText = $"INSERT INTO cheques ({LegacyColumns}) SELECT {LegacyColumns} FROM cheques_legacy; DROP TABLE cheques_legacy;";
                command.ExecuteNonQuery();
            }
            command.CommandText = "PRAGMA user_version = 2";
            command.ExecuteNonQuery();
        }
        migration.Commit();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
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

    public Cheque Save(Cheque cheque)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = cheque.Id == 0 ? """
            INSERT INTO cheques (stub_date,cheque_date,stub_payee,payee,memo,amount,amount_words,whole,template_id,extra_json)
            VALUES ($stubDate,$date,$stubPayee,$payee,$memo,$amount,$words,$whole,$template,$extra)
            RETURNING id
            """ : """
            UPDATE cheques SET stub_date=$stubDate,cheque_date=$date,stub_payee=$stubPayee,payee=$payee,
                memo=$memo,amount=$amount,amount_words=$words,whole=$whole,template_id=$template,extra_json=$extra
            WHERE id=$id RETURNING id
            """;
        command.Parameters.AddWithValue("$stubDate", cheque.StubDate);
        command.Parameters.AddWithValue("$date", cheque.ChequeDate);
        command.Parameters.AddWithValue("$stubPayee", cheque.StubPayee);
        command.Parameters.AddWithValue("$payee", cheque.Payee);
        command.Parameters.AddWithValue("$memo", cheque.Memo);
        command.Parameters.AddWithValue("$amount", cheque.Amount);
        command.Parameters.AddWithValue("$words", cheque.AmountWords);
        command.Parameters.AddWithValue("$whole", cheque.Whole);
        command.Parameters.AddWithValue("$template", cheque.TemplateId);
        command.Parameters.AddWithValue("$extra", JsonSerializer.Serialize(cheque.Extra,
            new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        if (cheque.Id != 0)
            command.Parameters.AddWithValue("$id", cheque.Id);
        var id = command.ExecuteScalar() as long? ?? throw new InvalidOperationException("找不到要更新的紀錄。");
        return cheque with { Id = id };
    }

    public bool Delete(long id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM cheques WHERE id=$id";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() == 1;
    }

    public List<Cheque> Search(string filter)
    {
        using var connection = Open();
        using var command = SearchCommand(connection, filter);
        command.CommandText = $"SELECT {LegacyColumns},template_id,extra_json FROM cheques {SearchFilter} ORDER BY id DESC";
        return ReadMatches(command);
    }

    public (List<Cheque> Records, int Count, int Page) SearchPage(string filter, int page, int pageSize)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: true);
        using var command = SearchCommand(connection, filter);
        command.Transaction = transaction;
        command.CommandText = $"SELECT count(*) FROM cheques {SearchFilter}";
        var count = checked((int)(long)command.ExecuteScalar()!);
        page = Math.Clamp(page, 0, Math.Max(0, count - 1) / pageSize);
        command.CommandText = $"""
            SELECT {LegacyColumns},template_id,extra_json FROM cheques {SearchFilter}
            ORDER BY id DESC LIMIT $limit OFFSET $offset
            """;
        command.Parameters.AddWithValue("$limit", pageSize);
        command.Parameters.AddWithValue("$offset", page * pageSize);
        var records = ReadMatches(command);
        transaction.Commit();
        return (records, count, page);
    }

    private const string SearchFilter = """
        WHERE $filter='' OR instr(payee,$filter)>0 OR instr(stub_payee,$filter)>0
            OR instr(memo,$filter)>0 OR instr(cheque_date,$filter)>0 OR instr(stub_date,$filter)>0
            OR instr(coalesce(nullif(template_id,''),$default),$filter)>0
            OR instr(extra_json,$filter)>0
        """;

    private static SqliteCommand SearchCommand(SqliteConnection connection, string filter)
    {
        var command = connection.CreateCommand();
        command.Parameters.AddWithValue("$filter", filter.Trim());
        command.Parameters.AddWithValue("$default", DefaultTemplate);
        return command;
    }

    private static List<Cheque> ReadMatches(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        var results = new List<Cheque>();
        while (reader.Read())
        {
            results.Add(new Cheque
            {
                Id = reader.GetInt64(0), StubDate = reader.GetString(1), ChequeDate = reader.GetString(2),
                StubPayee = reader.GetString(3), Payee = reader.GetString(4), Memo = reader.GetString(5),
                Amount = reader.GetInt64(6), AmountWords = reader.GetString(7), Whole = reader.GetBoolean(8),
                TemplateId = reader.GetString(9),
                Extra = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(10))
                    ?? throw new InvalidOperationException("自訂欄位資料格式錯誤。")
            });
        }
        return results;
    }
}
