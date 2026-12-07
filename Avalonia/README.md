# 支票套印｜Avalonia 版

Windows 10／11 x64 桌面程式。主畫面、支票與存根輸入、中文大寫金額、紀錄查詢及更新流程使用 C# 和 Avalonia UI。執行檔內含原專案的 LazReport 元件，供 .lrf 版型讀取、設計、預覽及列印使用。執行時無須另外安裝 Lazarus 或 .NET。

主視窗標題列顯示目前版本。主畫面、預覽和版型設計器會依所在螢幕的 Windows 顯示縮放比例調整。套印仍依紙張與印表機設定輸出。

## 使用

1. 開啟 `bin\publish\ChequeWorkbench-Avalonia-win-x64.exe`。
2. 選擇銀行版型，輸入支票與存根資料，再按「儲存紀錄」。可手動編輯中文金額，或按「重新轉換」以目前數字金額重算。
3. 右側可搜尋抬頭、日期、備註、銀行版型或自訂欄位。雙擊紀錄或按「載入選取紀錄」可回到原版型編輯。
4. 按「預覽與列印」確認內容。用 A4 直向、原尺寸在白紙測印，再與票紙疊合核對位置。

「匯入版型」接受既有單頁 LazReport .lrf。「複製版型」另存新銀行版型，「調整版型」開啟 LazReport 設計器。模板的 `INPUT_` 欄位會出現在主畫面，`INPUT_DATE_` 會產生日期欄位，`__` 後綴可讓同一欄位印於多個位置。

## 舊資料與更新

預設共用 `%LOCALAPPDATA%\ChequeWorkbench` 內的 `cheques.sqlite3`、`cheque.lrf` 和 `templates\*.lrf`。備份時請關閉兩個版本後複製整個資料夾。若要用獨立資料測試，可傳入 `--data-directory "C:\路徑\測試資料"`。

程式啟動時檢查專案的 GitHub 正式版，也可在「說明 → 檢查更新」手動查詢。只有帶有 `ChequeWorkbench-Avalonia-win-x64.exe` 和 SHA-256 摘要的新版才會進入更新流程。確認後下載、驗證、替換執行檔並重新啟動。請把發布的執行檔放在有寫入權限的目錄。

## 建置與驗證

在本目錄使用 .NET 11 SDK、Lazarus 4.8 及 FPC 3.2.2 建置。

```powershell
powershell -ExecutionPolicy Bypass -File .\Build.ps1
```

以 `-LazarusDir` 指定自訂 Lazarus 安裝目錄。發布檔與授權檔預設輸出到 `bin\publish`，也可用 `-OutputDirectory` 指定新版的獨立目錄。

先以原版 `--smoke-test <舊版測試輸出目錄>` 產生 SQLite 和 .lrf 測試資料，再執行 Avalonia 版 `--smoke-test <新版測試輸出目錄> <舊版測試輸出目錄>`。結果寫入新版目錄的 `result.txt`。裝有 Microsoft Print to PDF 時也會產出 PDF。

建置報表元件後，可在本目錄執行 `dotnet run --project ../Avalonia.Tests -c Release`，驗證新增、儲存、載入和切換版型的表單操作。
