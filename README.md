# 支票套印 ChequeWorkbench

繁體中文 · [English](README.en.md)

使用 Lazarus 製作的 Windows 支票套印軟體。可切換銀行版型、依報表欄位填單、轉換新臺幣中文金額，並用免費的 LazReport 預覽和列印。填寫的紀錄保存在本機 SQLite。

[下載 Windows x64 最新版](https://github.com/eric2100/ChequeWorkbench/releases/latest)

自 v1.2.0 起提供 [C# Avalonia 版](Avalonia/README.md)，可沿用原有 SQLite 紀錄與 LazReport 版型。以下為 Lazarus 版的使用和建置說明。

![支票套印主畫面，畫面中的紀錄為範例資料](docs/main-window.png)

## 使用方式

1. 在 Windows 10／11 x64 執行 `ChequeWorkbench-zh-TW.exe`。
2. 選擇「銀行版型」。內建版型為合作金庫，亦可匯入其他銀行的 LazReport `.lrf`。如果版型同時定義數字金額和中文金額，輸入數字後會自動轉換，可手動編輯或加上「整」。
3. 按「儲存紀錄」保存資料。右側可搜尋抬頭、備註或日期，雙擊紀錄可重新載入。
4. 按「預覽與列印」，核對欄位後再按印表機圖示。請用 A4 直向、原尺寸測印，並與既有票紙疊合核對欄位位置。

## 製作銀行版型

- 可用「版型 → 複製目前版型」建立其他銀行的獨立版型，再按「調整版型」移動欄位。也可直接匯入現有的單頁 `.lrf`。匯入後以檔名顯示在銀行選單。
- 在 LazReport 新增文字物件，將物件 **名稱（Name）** 設為 `INPUT_欄位代碼`。代碼使用英數字與底線。物件文字的第一行會用作表單標籤，例如名稱 `INPUT_REFERENCE`、文字 `參考編號`。套印時會換成填寫的內容。
- 內建代碼為 `DATE`（支票日期）、`PAYEE`（抬頭）、`AMOUNT`（數字金額）、`WORDS`（中文金額）、`STUB_DATE`（存根日期）、`STUB_PAYEE`（存根抬頭）和 `MEMO`（備註）。其他代碼會產生文字欄位，`INPUT_DATE_` 開頭的物件會產生日曆選擇器。
- 要讓不同位置共用一個值，在第二個物件名稱尾端加上雙底線與位置代號，例如 `INPUT_AMOUNT__STUB` 會與 `INPUT_AMOUNT` 共用輸入。

[下載文字欄位範例](examples/template-example.lrf)。範例用於測試表單與列印。

## 更新與資料

- 程式啟動時檢查 GitHub Releases 的正式版。發現新版會詢問是否下載，取得同意後才開始。下載完成後會驗證 SHA-256，再替換執行檔並重新開啟。也可從「說明 → 檢查更新」手動查詢。
- 將執行檔放在使用者可寫入的資料夾。若下載或更新失敗，可從 Releases 下載新版執行檔。
- SQLite 資料庫 `cheques.sqlite3`、合庫自訂版型 `cheque.lrf` 和其他銀行的 `templates` 資料夾都位於 `%LOCALAPPDATA%\ChequeWorkbench`。開啟舊紀錄會自動選回當時的版型。要備份資料，先關閉程式再複製整個資料夾。

## 從原始碼編譯

安裝 Lazarus 4.8 與 Free Pascal 3.2.2，使用 Lazarus 隨附的 LazReport 和 DateTimeCtrls 套件。在 PowerShell 進入專案目錄後執行下列指令。

```powershell
powershell -ExecutionPolicy Bypass -File .\Build.ps1
```

可用 `-LazarusDir` 指定 Lazarus 安裝位置。執行檔輸出到 `bin\ChequeWorkbench-zh-TW.exe`。建置後可直接在 Lazarus 開啟 `ChequeWorkbench.lpi`。

`ChequeWorkbench-zh-TW.exe --smoke-test <新測試目錄>` 驗證中文金額、SQLite 讀寫、單頁套印、版本比對與 SHA-256。安裝 Microsoft Print to PDF 時，測試也會產生 PDF。

## 授權

本專案自有程式碼採 [MIT 授權](LICENSE)，第三方元件與語系檔沿用[各自的授權](licenses/README.md)。
