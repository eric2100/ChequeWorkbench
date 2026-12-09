# 印支票（Checkbook）｜Avalonia 版

適用於 Windows 10／11 x64 及 Ubuntu 24.04 LTS x64 桌面。可填寫支票和存根、轉換中文大寫金額，並搜尋已存的紀錄。發布檔包含 LazReport 和 .NET。

主視窗標題列顯示目前版本。Windows 的主畫面、預覽和版型設計器會依所在螢幕的顯示縮放比例調整。套印依紙張與印表機設定輸出。

## 使用

1. Windows 開啟 `checkbook.exe`。Ubuntu 版請依下方步驟安裝或解壓縮。
2. 選擇銀行版型，填好支票和存根，再按「儲存紀錄」。新增支票時會自動帶入存根抬頭，可另外修改。中文金額可以直接改，也可以按「重算中文金額」，依目前的數字金額重新轉換。
3. 可用抬頭、日期、備註、銀行版型或自訂欄位搜尋。每頁顯示 20 筆。雙擊紀錄可開啟，也可選取紀錄後按「刪除紀錄」並確認。
4. 按「預覽與列印」核對紙張和套印內容。上方會顯示目前選用的印表機，程式啟動時會先帶入系統預設印表機。可用下拉選單切換，再按「列印」開啟系統列印視窗。也可從主畫面按「直接列印」。先用與列印預覽相同尺寸的白紙原尺寸試印，再疊到票紙上核對位置。

內建合作金庫版型依 FastReport 的 `gmoney.fr3` 套印。v1.3.19 的設計頁為 89 × 230 mm，藍色虛線標出紙張範圍，沿用 v1.3.18 向右 8 mm 的套印位置與字體大小。表單日期使用西元，票面印民國年。存根備註會印在存根上，也會留在紀錄裡。

已附加底圖的版型，可用同名的 `.lrf.scan-placement.json` 記錄實際位置。例如 `cheque.lrf.scan.png` 搭配 `cheque.lrf.scan-placement.json`，內容為 `{"widthMm":85,"heightMm":230,"centerMm":42.5,"topMm":0}`，表示把 85 × 230 mm 的掃描圖置中靠上。底圖和範圍線只供對位，套印只輸出支票欄位。

在列印預覽選好印表機、紙張尺寸、紙張種類、紙匣和色彩後，按「設為預設」，就能讓這個版型下次沿用這些設定。預覽上方顯示本次選用的紙張尺寸。若已儲存勾選「直接列印」，從主畫面按「直接列印」也會套用這個版型的設定。各台印表機的紙匣和自訂紙張名稱請以驅動程式提供的選項為準。列印預覽預設勾選「列印後自動關閉」，成功送出列印後會回到主畫面。若要保留預覽，可取消勾選或按 Alt+W。

更新時，若 `cheque.lrf` 和上一版的預設版型完全相同，首次開啟會將它備份成 `cheque.before-v1.3.1.lrf.bak`，再改用修正後的內建版型。調整過的版型會保留原樣。

「管理版型 → 編輯套印位置」會開啟 LazReport 設計器。「管理版型 → 版型檔案」可匯入單頁 LazReport `.lrf`，也可複製或移除目前版型。版型的 `INPUT_` 欄位會出現在主畫面，`INPUT_DATE_` 會產生日期欄位，`__` 後綴可讓同一欄位印於多個位置。

在版型設計器，點選左側清單中的欄位即可定位。方向鍵微調位置，按住 Shift 可一次移動 10 格，按住 Alt 可調整大小。滑鼠移到報表區時，Ctrl+滾輪可縮放，單獨滾動滾輪可上下捲動。

選一個元件，開啟「元件 → 精確定位與旋轉…」（Ctrl+Shift+P），可輸入距紙張左側、距上緣、寬度和高度，單位是毫米。文字元件另可選 0° 或 90°。按住 Shift 點選多個元件，可統一為選取範圍內的最大寬度或高度。至少選取三個元件即可水平或垂直等間距，兩端元件的位置照舊。調整後可用「編輯 → 復原／重做」，確認位置再按 Ctrl+S 儲存。

要指定下次開啟程式時使用的版型，先選取它，再點「管理版型 → 設為預設版型」。

要移除版型（包含內建合作金庫），先選取它，再點「管理版型 → 版型檔案 → 移除目前版型…」。確認後，程式會把版型保留在 `data/templates/archived`，舊支票紀錄仍可按原版型補印。

使用手送進紙匣置中進紙時，可選「管理版型 → 掃描底圖 → 用 A4 底圖置中…」匯入 JPG。匯入完整 A4 掃描時，確認兩條綠線對準支票左右邊界。若 JPG 只保留支票本體，改選「已裁切成支票大小」，輸入支票實際寬度和它距 A4 上緣的距離。程式會讓支票中心對準 A4 中線，保留實際尺寸和上下位置。拖曳欄位後按 Ctrl+S 儲存。掃描底圖只在當次設計顯示。

窄視窗可在「填寫支票」和「支票紀錄」之間切換。載入紀錄後會回到填寫畫面。

## Ubuntu 24.04 LTS x64

### 安裝包

從 GitHub Releases 下載 `chequeworkbench_<版本>_amd64.deb`，可用 Ubuntu 的套件安裝程式開啟，或在下載目錄執行（以下以 1.3.7 為例）：

```bash
sudo apt install ./chequeworkbench_1.3.7_amd64.deb
```

安裝後可從應用程式選單開啟「印支票」，也可在終端機執行 `chequeworkbench`。預設把紀錄與版型放在 `~/.local/share/ChequeWorkbench`。如果有設定 `XDG_DATA_HOME`，則使用該目錄下的 `ChequeWorkbench`。要沿用 Windows 或免安裝版的資料，可先關閉程式，再把舊 `data` 資料夾裡的檔案和子資料夾複製到這個位置。重新安裝或移除套件時，個人資料留在原處。

從 1.3.4 起，`.deb` 安裝版可在「說明 → 檢查更新」閱讀更新說明，按「下載並安裝」後會在主視窗底部顯示下載百分比。下載完成會驗證檔案，再由 Ubuntu 跳出管理員授權視窗。安裝完成後程式會重新開啟，沿用原有銀行版型和支票紀錄。

使用 1.3.3 的 `.deb` 安裝版時，請先關閉程式，再手動安裝一次 1.3.4 或更新的 `.deb`，之後就能在程式內更新。若系統沒有顯示授權視窗，也可從 GitHub 下載新版並用上述指令安裝。

### 免安裝版

下載 `ChequeWorkbench-Avalonia-ubuntu-x64.tar.gz`，解壓縮到自己的資料夾。第一次使用時可在終端機執行：

```bash
sudo apt install libx11-6 libice6 libsm6 libfontconfig1 libgtk2.0-0t64 libcups2t64 libsqlite3-0 fonts-noto-cjk fonts-noto-core
tar -xzf ChequeWorkbench-Avalonia-ubuntu-x64.tar.gz
cd ChequeWorkbench-Avalonia-ubuntu-x64
./ChequeWorkbench-Avalonia-ubuntu-x64
```

免安裝版將資料放在執行檔旁的 `data`。若要沿用 Windows 版的資料與版型，先關閉程式，再把 `data` 整個複製到 Ubuntu 執行檔所在的資料夾。

免安裝版會顯示更新說明和 GitHub 下載頁面。要更新時，先關閉程式，再換上解壓縮後的新版程式。

Ubuntu 透過 CUPS 使用系統印表機。請先從 Ubuntu 的「設定 → 印表機」新增印表機。

## 舊資料與更新

Windows 和 Ubuntu 免安裝版把 `cheques.sqlite3`、`cheque.lrf` 和 `templates` 放在執行檔旁的 `data` 資料夾。Windows 首次啟動若還沒有 `data`，會從舊位置 `%LOCALAPPDATA%\ChequeWorkbench` 複製既有資料。已有 `data` 時，直接使用裡面的檔案。搬移程式或備份時，先關閉程式，再把程式資料夾和 `data` 一起複製。

若要用獨立資料測試，可傳入 `--data-directory "C:\路徑\測試資料"`。

若測試包含更新後重開，可在啟動程式的 PowerShell 設定 `CHEQUEWORKBENCH_DATA_DIRECTORY` 環境變數，讓重新開啟的新版仍使用測試資料夾。

程式開啟時會檢查 GitHub 有沒有新版，也可從「說明 → 檢查更新」手動查詢。找到新版時，可以先在視窗閱讀更新說明。Windows 版下載進度會顯示在主視窗底部，下載完成後會檢查 SHA-256，再換成新版並重新開啟。請把程式放在你有寫入權限的資料夾。

可從「說明 → 關於印支票」查看版本，或開啟 GitHub 專案。

## 鍵盤與螢幕閱讀器

在主畫面或列印預覽按 F1，或點視窗底部的「鍵盤操作」，可查看該視窗的快捷鍵。把滑鼠移到按鈕上也會顯示對應按鍵。Tab 和 Shift+Tab 可在欄位與按鈕間移動。

列印按鈕上的 `(&P)` 表示也可按 Alt+P。遠端操作時若組合鍵沒有傳到程式，可在「鍵盤操作」直接輸入代號。例如輸入 P，在主畫面會開啟預覽，在預覽內會開啟印表機選擇。

- 主畫面可按 Ctrl+P 開啟預覽，Ctrl+Shift+P 直接列印，Ctrl+N 新增支票，Ctrl+S 儲存，Ctrl+F 跳到搜尋欄，F6 在填寫和紀錄之間切換。焦點在日期欄位時，Ctrl+↓ 可開啟月曆。
- 列印預覽顯示報表的寬度與長度。切換印表機時，「紙張種類」和「紙匣」會載入驅動提供的選項，例如厚紙或外送紙匣。從外送紙匣進紙時，在「紙匣」選擇對應項目，再按「列印」。色彩可選黑白、彩色或印表機預設。報表的自訂紙張尺寸會隨列印送出。若印表機拒絕該尺寸，程式會顯示原因並取消列印。
- 在「管理版型 → 掃描底圖 → 儲存支票底圖…」選擇 JPG 或 PNG，框住含存根的整張支票。底圖會依該版型的紙張尺寸對齊，在設計器和列印預覽顯示。預覽可取消勾選「顯示支票底圖」，實際列印只輸出套印欄位。
- 列印預覽可按 Alt+I 開啟印表機選單，Alt+D 切換「直接列印」。Ctrl+P 預設開啟系統列印設定，勾選「直接列印」後會送到目前選擇的印表機。若選擇 PDF 印表機，其驅動程式仍可能要求輸入檔名。
- 「紙張尺寸」預設依銀行版型，可從下拉選單選擇這次要用的紙張。切換紙張會更新預覽的紙邊，套印欄位維持原尺寸。A4 版型改用較窄的紙張時，套印內容會依左右中心線對齊。改選紙張後，如果有已填欄位整個落在可印範圍外，程式會取消列印並提示。要修改版型的紙張尺寸或方向，請到版型設計器儲存設定。
- 在列印預覽選好印表機、色彩、紙張種類、紙匣和直接列印後，可按「設為預設」。下次開啟預覽會自動帶入，紙張尺寸與方向依目前的銀行版型。
- Ctrl+= 放大、Ctrl+- 縮小、Ctrl+0 符合視窗、Ctrl+1 回到 100%，也可按住 Ctrl 滾動滑鼠滾輪。放大後直接按住滑鼠左鍵拖曳紙張。焦點在紙張預覽時，可用方向鍵捲動。Alt+T 切換可選取的套印內容，Esc 關閉預覽。
- 確認視窗可按 Alt+Y 確認或按 Esc 返回。有預設按鈕時，也可按 Enter。

詳見[無障礙檢查紀錄](ACCESSIBILITY.md)。

## 建置與驗證

在本目錄使用 .NET 11 SDK、Lazarus 4.8 及 FPC 3.2.2 建置。

```powershell
powershell -ExecutionPolicy Bypass -File .\Build.ps1
```

以 `-LazarusDir` 指定自訂 Lazarus 安裝目錄。Windows 執行檔 `checkbook.exe` 與授權檔預設輸出到 `bin\publish`，也可用 `-OutputDirectory` 指定新版的獨立目錄。

發布 Windows 版到 GitHub 時，主要下載檔是 `checkbook.exe`。請將同一個執行檔另外上傳為 `Checkbook-Avalonia-win-x64.exe` 和 `ChequeWorkbench-Avalonia-win-x64.exe`，供 v1.3.15 和較早版本從程式內下載更新。舊版更新後會沿用原本的執行檔路徑。

在 Ubuntu 24.04 上使用 .NET 11 SDK、Free Pascal 3.2.2、GTK 2 和已建置 `lazbuild` 的 Lazarus 4.8 原始碼。需安裝 `libgtk2.0-dev`、`libcups2-dev` 及 `libsqlite3-dev`。從專案根目錄執行：

```bash
LAZARUS_DIR=/path/to/lazarus bash Avalonia/build-ubuntu.sh
```

Ubuntu 壓縮檔預設輸出到 `Avalonia/bin/publish-ubuntu`。

也可用已建好的 Ubuntu 壓縮檔產生 `.deb`。先安裝 `python3-pil`，再從專案根目錄執行：

```bash
bash Avalonia/build-deb.sh Avalonia/bin/publish-ubuntu/ChequeWorkbench-Avalonia-ubuntu-x64.tar.gz 1.3.7
```

先以原版 `--smoke-test <舊版測試輸出目錄>` 產生 SQLite 和 .lrf 測試資料，再執行 Avalonia 版 `--smoke-test <新版測試輸出目錄> <舊版測試輸出目錄>`。結果寫入新版目錄的 `result.txt`。裝有 Microsoft Print to PDF 時也會產出 PDF。

建置報表元件後，可在本目錄執行 `dotnet run --project ../Avalonia.Tests -c Release`，驗證新增、儲存、載入和切換版型的表單操作。
