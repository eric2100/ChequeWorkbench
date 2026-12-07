# 印支票（Checkbook）

<!-- impeccable:product-schema 1 -->

在 Windows 上填寫存根和支票欄位，以同一筆金額套印。內建合作金庫版型以舊專案的 `Debug\Win32\gmoney.fr3` 為準，使用 A4 直向與民國日期。存根備註會隨紀錄儲存。

新版主畫面使用 C# 和 Avalonia UI。新版和 Lazarus 版都以 LazReport 預覽和列印，並用本機 SQLite 儲存紀錄。可以搜尋並開啟舊紀錄，也可以在報表設計器調整版型。

合作金庫是內建銀行版型。可匯入其他銀行的單頁 LazReport 版型，程式依報表中定義的欄位建立表單。每筆紀錄都會存下當時使用的版型和自訂欄位內容。
