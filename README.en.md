# ChequeWorkbench

[繁體中文](README.md) · English

ChequeWorkbench is a Windows desktop app for printing cheques and stubs. It converts whole New Taiwan dollar amounts to Traditional Chinese financial numerals, keeps a local history in SQLite, and uses the free LazReport package for A4 preview, layout editing, and printing. The application interface is in Traditional Chinese.

[Download the latest Windows x64 release](https://github.com/eric2100/ChequeWorkbench/releases/latest)

![ChequeWorkbench main window showing sample records](docs/main-window.png)

## Use

1. Run `ChequeWorkbench-zh-TW.exe` on Windows 10 or 11 x64.
2. Pick separate dates for the cheque and its stub, then enter the payee, amount, and any stub note. The Chinese amount is generated automatically and can be edited.
3. Save the record and use the history pane to search by payee, note, or date. Double-click a result to reopen it.
4. Open the print preview, check the placements, and print at actual size on A4 portrait. For the first run on a printer, use plain paper to check alignment with the preprinted stock.

Use the layout designer to adjust field positions. Keep the existing field names when saving the custom `cheque.lrf` template.

## Updates and data

- ChequeWorkbench checks GitHub Releases for stable updates at startup and asks before downloading. It verifies the release asset's SHA-256 before replacing the executable and restarting. You can also check manually from the Help menu.
- Keep the executable in a folder you can write to. If an update fails, download the replacement executable from Releases.
- The SQLite database `cheques.sqlite3` and custom layout `cheque.lrf` live in `%LOCALAPPDATA%\ChequeWorkbench`. To back them up, close the app and copy that folder.

## Build

Install Lazarus 4.8 with Free Pascal 3.2.2. The build uses the bundled LazReport and DateTimeCtrls packages.

```powershell
powershell -ExecutionPolicy Bypass -File .\Build.ps1
```

Pass `-LazarusDir` for a non-default Lazarus installation. The executable is built at `bin\ChequeWorkbench-zh-TW.exe`. After preparing the build, you can open `ChequeWorkbench.lpi` in the IDE.

Run `ChequeWorkbench-zh-TW.exe --smoke-test <fresh-test-directory>` to check amount conversion, SQLite, the single-page report, version comparison, and SHA-256. With Microsoft Print to PDF installed, the test also produces a sample PDF.

## Licensing

Project-owned code is available under the [MIT license](LICENSE). See the [third-party notices](licenses/README.md) for the Lazarus components and language catalogs.
