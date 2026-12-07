# ChequeWorkbench

[繁體中文](README.md) · English

ChequeWorkbench is a Windows desktop app for printing cheques and stubs. It switches between bank templates, builds its input form from the selected report, and keeps a local history in SQLite. The Traditional Chinese interface uses LazReport for preview, layout editing, and printing.

[Download the latest Windows x64 or Ubuntu x64 release](https://github.com/eric2100/ChequeWorkbench/releases/latest)

The [C# Avalonia edition](Avalonia/README.md) can open existing SQLite records and LazReport templates. Starting with v1.3.2, it stores its data in the `data` folder beside the executable by default. The instructions below apply to the Lazarus edition.

![ChequeWorkbench main window showing sample records](docs/main-window.png)

## Use

1. Run `ChequeWorkbench-zh-TW.exe` on Windows 10 or 11 x64.
2. Select a bank template. The built-in layout is for Taiwan Cooperative Bank. Fill in the fields shown for that template. When supported by the layout, the Chinese amount is generated automatically and can be edited.
3. Save the record and use the history pane to search by payee, note, or date. Double-click a result to reopen it.
4. Open the print preview, check the placements, and print at actual size on A4 portrait. For the first run on a printer, use plain paper to check alignment with the preprinted stock.

## Bank templates

- Import a single-page LazReport `.lrf` file, or use the Template menu to duplicate the current layout and adjust it in the designer. The imported filename becomes the template name.
- Add a Memo object with a name such as `INPUT_REFERENCE`. The first line of its design-time text becomes the input label, and the user's value is printed in its place.
- Reserved keys are `DATE`, `PAYEE`, `AMOUNT`, `WORDS`, `STUB_DATE`, `STUB_PAYEE`, and `MEMO`. Other keys generate text inputs. An object name beginning with `INPUT_DATE_` generates a date picker.
- Append a double underscore and a suffix to reuse one value in multiple positions. For example, `INPUT_AMOUNT__STUB` and `INPUT_AMOUNT` share an input.

[Download an example template](examples/template-example.lrf) to try the dynamic form and print preview.

## Updates and data

- ChequeWorkbench checks GitHub Releases for stable updates at startup and asks before downloading. It verifies the release asset's SHA-256 before replacing the executable and restarting. You can also check manually from the Help menu.
- Keep the executable in a folder you can write to. If an update fails, download the replacement executable from Releases.
- The SQLite database `cheques.sqlite3`, the custom Taiwan Cooperative Bank layout `cheque.lrf`, and other bank layouts under `templates` live in `%LOCALAPPDATA%\ChequeWorkbench`. Reopening a record selects its saved template. To back them up, close the app and copy that folder.

## Build

Install Lazarus 4.8 with Free Pascal 3.2.2. The build uses the bundled LazReport and DateTimeCtrls packages.

```powershell
powershell -ExecutionPolicy Bypass -File .\Build.ps1
```

Pass `-LazarusDir` for a non-default Lazarus installation. The executable is built at `bin\ChequeWorkbench-zh-TW.exe`. After preparing the build, you can open `ChequeWorkbench.lpi` in the IDE.

Run `ChequeWorkbench-zh-TW.exe --smoke-test <fresh-test-directory>` to check amount conversion, SQLite, the single-page report, version comparison, and SHA-256. With Microsoft Print to PDF installed, the test also produces a sample PDF.

## Licensing

Project-owned code is available under the [MIT license](LICENSE). See the [third-party notices](licenses/README.md) for the Lazarus components and language catalogs.
