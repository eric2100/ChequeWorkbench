using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace ChequeWorkbench.Avalonia;

internal static class SmokeTest
{
    public static async Task<int> Run(string directory, string legacyFixtures)
    {
        Directory.CreateDirectory(directory);
        var result = Path.Combine(directory, "result.txt");
        try
        {
            Require(ChequeFormat.Words(7506254, true) == "柒佰伍拾萬陸仟貳佰伍拾肆元整"
                && ChequeFormat.Words(100000001, false) == "壹億零壹元"
                && ChequeFormat.Words(10001, false) == "壹萬零壹元"
                && ChequeFormat.Words(9999999999, false) == "玖拾玖億玖仟玖佰玖拾玖萬玖仟玖佰玖拾玖元"
                && !ChequeFormat.ReadAmount("１２", out _) && !ChequeFormat.ReadAmount("12.3", out _),
                "中文金額或金額驗證不符。");

            var db = Path.Combine(directory, "test.sqlite3");
            File.Copy(Path.Combine(legacyFixtures, "templates.sqlite3"), db);
            var store = new ChequeStore(db);
            var original = store.Search("O'Neil").Single();
            Require(original.Extra["DATE_DUE"] == "2027-01-06" && original.Amount == 0
                && original.StubDate == "" && original.TemplateId == "範例銀行", "舊 SQLite 紀錄有欄位遺失。");
            var updated = store.Save(original with { Memo = "中文搜尋" });
            Require(updated.Id == original.Id && store.Search("中文搜尋").Single().Id == original.Id,
                "更新紀錄或搜尋失敗。");
            var cheque = store.Save(new Cheque
            {
                StubDate = "2026-12-07", ChequeDate = "2027-01-09", StubPayee = "樣本",
                Payee = "測試 O'Neil [樣本]", Memo = "樣本", Amount = 7506254, Whole = true,
                AmountWords = ChequeFormat.Words(7506254, true)
            });
            Require(cheque.Id != original.Id && store.Search("合作金庫").Single().Id == cheque.Id
                && store.Search("%").Count == 0, "新增或文字搜尋失敗。");

            var builtIn = await ReportClient.Inputs("");
            Require(builtIn.Length == 7 && builtIn.Count(f => f.Kind == FieldKind.Amount) == 1, "內建版型欄位不符。");
            var copied = Path.Combine(directory, "合作金庫測試.lrf");
            await ReportClient.Run("copy", "", destination: copied);
            Require((await ReportClient.Inputs(copied)).SequenceEqual(builtIn), "複製後的欄位不符。");
            var custom = Path.Combine(legacyFixtures, "template-example.lrf");
            var fields = await ReportClient.Inputs(custom);
            Require(fields.Length == 4 && fields.Any(f => f.Key == "DATE_DUE" && f.Kind == FieldKind.Date)
                && fields.Count(f => f.Key == "REFERENCE") == 1, "自訂欄位或重複欄位不符。");
            foreach (var (template, entry, name) in new[] { ("", cheque, "default"), (copied, cheque, "copy"), (custom, original, "custom") })
            {
                var prepared = Path.Combine(directory, name + ".frp");
                await ReportClient.Run("verify", template, entry, prepared);
                Require(new FileInfo(prepared).Length > 0, "單頁報表未產生。");
            }

            const string digest = "sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
            var asset = AppUpdate.AssetFor(AppUpdate.Platform, "99.2.0");
            var json = $$"""{"tag_name":"v99.2.0","assets":[{"name":"{{asset}}","size":3,"digest":"{{digest}}"}]}""";
            Require(AppUpdate.ReadRelease(json)?.Tag == "v99.2.0"
                && AppUpdate.ReadRelease(json.Replace("v99.2.0", "v1.0.0")) is null
                && AppUpdate.ReadRelease(json.Replace(asset, "ChequeWorkbench-zh-TW.exe")) is null
                && AppUpdate.ReadRelease(json.Replace(digest, "invalid")) is null, "更新條件檢查失敗。");
            await File.WriteAllTextAsync(result, "PASS");
            return 0;
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(result, ex.ToString());
            return 1;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
