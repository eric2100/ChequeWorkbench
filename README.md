# 支票套印 ChequeWorkbench

繁體中文 · [English](README.en.md)

使用 Lazarus 製作的 Windows 支票套印軟體。可編輯支票和存根、轉換新臺幣中文金額、保存本機紀錄，並用免費的 LazReport 預覽和列印 A4 套印版型。

[下載 Windows x64 最新版](https://github.com/eric2100/ChequeWorkbench/releases/latest)

![支票套印主畫面，畫面中的紀錄為範例資料](docs/main-window.png)

## 使用方式

1. 在 Windows 10／11 x64 執行 `ChequeWorkbench-zh-TW.exe`。
2. 在支票和存根各自選擇日期並填寫抬頭。輸入金額後自動顯示中文大寫金額，可編輯並加上「整」。
3. 按「儲存紀錄」保存資料。右側可搜尋抬頭、備註或日期，雙擊紀錄可重新載入。
4. 按「預覽與列印」，核對欄位後再按印表機圖示。請用 A4 直向、原尺寸測印，並與既有票紙疊合核對欄位位置。

「調整版型」可開啟 LazReport 設計器。移動欄位後儲存 `cheque.lrf`，並保留欄位名稱。

## 更新與資料

- 程式啟動時檢查 GitHub Releases 的正式版。發現新版會詢問是否下載，取得同意後才開始。下載完成後會驗證 SHA-256，再替換執行檔並重新開啟。也可從「說明 → 檢查更新」手動查詢。
- 將執行檔放在使用者可寫入的資料夾。若下載或更新失敗，可從 Releases 下載新版執行檔。
- SQLite 資料庫 `cheques.sqlite3` 和自訂版型 `cheque.lrf` 都在 `%LOCALAPPDATA%\ChequeWorkbench`。更新只替換執行檔。要備份資料，先關閉程式再複製整個資料夾。

## 從原始碼編譯

安裝 Lazarus 4.8 與 Free Pascal 3.2.2，使用 Lazarus 隨附的 LazReport 和 DateTimeCtrls 套件。在 PowerShell 進入專案目錄後執行下列指令。

```powershell
powershell -ExecutionPolicy Bypass -File .\Build.ps1
```

可用 `-LazarusDir` 指定 Lazarus 安裝位置。執行檔輸出到 `bin\ChequeWorkbench-zh-TW.exe`。建置後可直接在 Lazarus 開啟 `ChequeWorkbench.lpi`。

`ChequeWorkbench-zh-TW.exe --smoke-test <新測試目錄>` 驗證中文金額、SQLite 讀寫、單頁套印、版本比對與 SHA-256。安裝 Microsoft Print to PDF 時，測試也會產生 PDF。

## 授權

本專案自有程式碼採 [MIT 授權](LICENSE)，第三方元件與語系檔沿用[各自的授權](licenses/README.md)。
