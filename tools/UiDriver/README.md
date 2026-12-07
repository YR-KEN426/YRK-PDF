# UiDriver: drive the real YRK PDF with Windows UI Automation

Used in 1.2.1 step 11b testing. Computer use was not available, so Claude drove a Release build in a normal window.

- `ui.ps1`: dot-source it in Windows PowerShell 5.1 (`. .\ui.ps1`). It expects the app build in `uiapp\` next to the script:
  `dotnet build src/Yrk.PdfStudio.App -c Release -o tools/UiDriver/uiapp` (do not commit `uiapp/` or `shots/`).
  Helpers: `Open-App <pdf> [-CleanData]`, `Find <name>`, `Click-El`, `Click x y`, `Drag`, `Chord <vk>` (Ctrl+key), `Key <vk>`, `TypeU <text>` (Unicode/Thai), `Shot <name>`.
- Safety: input is sent only while YRK PDF is the foreground window (`Guard`), typing stops if focus leaves, and clicks outside the window are refused. Other windows (for example the Claude app) can take focus at any time.
- `Open-App` directs app logs to `%TEMP%\yrk-uidriver-logs` via `YRK_EASYPDF_LOG_DIR`.
- Lessons: `SendKeys` shortcuts do not reach the app, so use `Chord`/`Key`. Thai typing uses `TypeU`. PasswordBox needs `Key` with virtual keys and does not clear reliably, so reopen the dialog. Do not `Invoke()` a MessageBox button through automation because it blocks; press Enter instead. Common file dialogs: click the file-name box, `Chord 0x41`, `TypeU` the full path, then click Save.
- `FixtureGenerator.cs.txt`: a temporary xUnit test that writes the test PDFs (`text.pdf`, `new-items.pdf`, `legacy-120.pdf`). Copy it into `tests/Yrk.PdfStudio.Core.Tests/` as `.cs`, run with `YRK_UI_FIXTURES=<folder>` and filter `ZzUiFixtureGenerator`, then remove it. Thai test PDF: made with Word COM (`ExportAsFixedFormat`) with TH Sarabun New text (fake names only).
- Message boxes inside the app: `Front`/`Key 0x0D` can hit the main window instead. Get the child `Window` element, `SetForegroundWindow` its handle, then send Enter. Several clicks while a box is open stack more boxes.
- Test files: synthetic only. Never copy files from Ken's folders (a "contract" in Downloads turned out to be a real document). `make-contract.ps1 -Out <pdf>` makes the user-task contract with the fake ID `1-1037-04582-21-0` through Word COM.
- `Open-App` defaults `YRK_EASYPDF_DATA_DIR` to `%TEMP%\yrk-uidriver-data`. Set it to an absolute test path to use another folder. `-CleanData` clears only the default test folder before launch.
