# EQMS standalone kiosk dispenser (Windows EXE)

A native Windows kiosk application that replaces the browser kiosk page. It shows the
category buttons, dispenses a ticket and prints the receipt **with no print dialog,
no browser and no user prompts**, and it can start automatically as the Windows shell
so the ticket screen is what appears after boot.

```
kiosk_app/
├─ build.bat                 # compile with the .NET Framework csc.exe (no SDK needed)
├─ install_as_shell.bat      # make EQMS-Kiosk.exe the Windows shell (UAC)
├─ uninstall_shell.bat       # put explorer.exe back (UAC)
├─ app.manifest              # DPI aware, asInvoker
├─ assets/
│  ├─ logo01.png             # brand logo (screen + receipt), copied to dist/ by build.bat
│  └─ eqms.ico               # EXE icon
└─ src/
   ├─ Program.cs             # entry point, command-line modes, crash log
   ├─ KioskForm.cs           # full-screen kiosk UI, tap code, popup, Ctrl+Shift+F12 hotkey
   ├─ SettingsForm.cs        # technician settings (server, printer, PIN, shell install)
   ├─ OnScreenKeyboard.cs    # touch keyboard docked in the settings dialog
   ├─ UnlockForm.cs          # touch PIN numpad shown after the secret tap code
   ├─ UnlockPanelForm.cs     # small "service mode" window shown while unlocked
   ├─ KioskApi.cs            # JSON client for /api/services/ and /api/generate/
   ├─ ReceiptPrinter.cs      # GDI + ESC/POS printing, PNG receipt preview
   ├─ ImageTools.cs          # logo loading, border trimming for the printer
   ├─ RawPrinterHelper.cs    # raw spooler writes for ESC/POS
   ├─ ShellManager.cs        # Winlogon shell, Run-key autostart, UAC elevation
   └─ Config.cs              # kiosk_app.ini reader/writer
```

The build output is `dist/EQMS-Kiosk.exe` (single file, no installer, no dependencies
beyond .NET Framework 4.x, which ships with every Windows 10/11 install).

## What it talks to

| Endpoint | Used for |
|----------|----------|
| `GET /api/services/` | Active categories (`id`, `name`, `label`, `prefix`) and the on-screen branding, polled every `PollSeconds` |
| `POST /api/generate/` | Dispenses the ticket: returns `ticket_number`, `service`, `created_at`, `feedback_url`, `qr_payload`, `qr_url` |
| `GET /api/ticket/<ticket_number>/qr.png` | Receipt QR image (PNG), generated server-side after dispensing |
| `GET /api/qr/<payload>.png` | QR for a 10-digit receipt payload, used only by the test print and `--diagnose` |

The receipt QR (`PrintQr`) encodes `DDMMYY` + the day's 4-digit serial, and is
read by the feedback terminal (`/feedback/screen/`) through a keyboard-wedge QR
scanner attached to the display PC. The EXE downloads it from the configured
`ServerUrl` (not the absolute `qr_url` in the reply), so a proxy or host rewrite
cannot point the download at an unreachable host. If the download still fails,
the numeric code prints on its own and the ticket is dispensed normally; the
feedback terminal accepts that code typed in.

Both endpoints are served by the Django app (`kiosk/views.py`), so the kiosk EXE needs
the EQMS server reachable over the LAN. Nothing else on the PC has to be installed.

## Category buttons

Each button shows the category **name** in large text — never the serial prefix:

* `Service.display_name` (admin → Services → *Display name*) is used when set, so the
  button can read "General" while the category itself is "General OPD".
* Otherwise the button falls back to `Service.name`.
* The `prefix` (`A`, `3`, …) is only used to build ticket numbers (`A001`); it is not
  displayed on the kiosk screen or on the receipt.

The button label is delivered as `label` by `/api/services/`, drawn centred and
word-wrapped (auto-shrinking) in `KioskForm.DrawTile`, so long names such as
"Blood Collection" fit without clipping. The web kiosk (`/`) shows the same label via
`Service.button_label`.

## Screen branding

The kiosk screen is painted in `KioskForm.cs` and has two logo slots:

* **Top** – the client logo (`ClientLogo` setting, any PNG/JPG). Without it the bundled
  AlgoriSync logo appears instead. Under it the screen reads
  *"Electronic Queue Management System"* and *"Take your ticket"*.
* **Bottom** – the AlgoriSync logo (bundled `logo01.png`) with the small footer text
  `FooterText` (default *Powered by AlgoriSync*).

Pick the client logo in **service mode → Settings → Client logo → Browse…** (or set
`ClientLogo=` in the INI by hand); **Clear** falls back to the bundled AlgoriSync logo.
Transparency is kept on screen, and the file is only read when it exists — a missing path
shows the bundled logo, it never breaks the screen.

## Build

```bat
cd kiosk_app
build.bat
```

`build.bat` uses `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`, so **no Visual
Studio, .NET SDK, NuGet or internet access is required**. It writes
`dist\EQMS-Kiosk.exe` and copies `assets\logo01.png` next to it (the logo path is
resolved relative to the EXE, never the working directory — important when the app runs
as the shell, where the current directory is `C:\Windows\System32`).

The EXE is not committed to git (`dist/` is ignored); build it on the machine that will
run it, or copy the whole `dist` folder together with the EXE.

If the compile fails with

```
error CS0016: Could not write to output file '...\dist\EQMS-Kiosk.exe' -- 'Access is denied.'
```

an antivirus (Avast, etc.) is blocking that exact file path/name — the folder is writable,
only `dist\EQMS-Kiosk.exe` is refused. Either clear the block / add an exclusion for
`kiosk_app\dist`, or build under a different name:

```bat
set EQMS_EXE_NAME=EQMS-Kiosk-App.exe
build.bat
```

Everything except `install_as_shell.bat` / `uninstall_shell.bat` (which hard-code the
default name) is name-agnostic: autostart and shell mode store
`Application.ExecutablePath`. Use the **Install as shell** buttons in the settings dialog
with a renamed EXE.

## First start and configuration

The first start (no `kiosk_app.ini` next to the EXE) opens the settings window instead
of the kiosk screen. Enter the server URL, e.g. `http://192.168.1.10:8000`, pick the
printer, press **Save** and the kiosk opens immediately.

Settings are stored in `kiosk_app.ini` **next to the EXE**:

| Key | Default | Meaning |
|-----|---------|---------|
| `ServerUrl` | `http://localhost:8000` | EQMS server, with or without `http://`, trailing slash removed |
| `PrinterName` | *(empty)* | Windows printer name; empty = the Windows default printer |
| `PaperWidthMm` | `80` | Receipt paper width, `80` or `58` |
| `PrintMode` | `Auto` | `Auto`, `Gdi` or `EscPos` (see [Printing](#printing)) |
| `ClientLogo` | *(empty)* | Client logo path for the screen top + receipt top; empty = bundled AlgoriSync logo |
| `PrintLogo` | `True` | Print the client logo across the top of the receipt |
| `PrintDateTime` | `True` | Small row with time (left) and date (right) under the logo |
| `PrintCategory` | `False` | Print the category name under the ticket number |
| `PrintFeedback` | `False` | Print the feedback heading + link |
| `PrintWaitMessage` | `True` | Print the wait message under the ticket number |
| `PrintFooter` | `True` | Print the AlgoriSync logo at the bottom of the receipt |
| `PrintQr` | `True` | Print the receipt QR code (`DDMMYY` + the day's 4-digit serial, e.g. `1312263001`) |
| `WaitMessage` | `Please be patient and wait for your turn` | Text of the wait line |
| `FooterText` | `Powered by AlgoriSync` | Text under the AlgoriSync logo on the **kiosk screen** (not printed) |
| `TicketNumberScale` | `100` | Printed ticket number width as a percentage of the receipt width (`20`–`100`; `100` = full width) |
| `SecretTapCount` | `5` | Taps on the logo needed to unlock service mode |
| `SecretTapWindowMs` | `3000` | Taps must happen inside this window (ms) |
| `SecretPin` | `2468` | PIN asked after the tap code (**change it before deployment**) |
| `RequirePin` | `True` | Ask for the PIN; `False` unlocks on the tap code alone |
| `TopMost` | `True` | Keep the kiosk window above other windows |
| `PollSeconds` | `30` | How often the category list is refreshed |

The same file can be edited by hand (INI format, `;` starts a comment) or from
**service mode → Settings**, which also validates the URL and shows the two shell
buttons. Handy to pre-stage a machine: write `kiosk_app.ini`, copy it next to the EXE,
and the app starts straight into the kiosk screen. On a touch-only PC, press
**Keyboard** in the settings bottom bar to dock the on-screen keyboard — see
[Touch screens](#touch-screens).

### Switching between 58 mm and 80 mm paper

Three equivalent ways, whichever is handiest:

* **Settings window** — **Paper width** drop-down (`80 mm (receipt)` / `58 mm (receipt)`).
* **Command line** — `EQMS-Kiosk.exe --paper 58` (or `--paper 80`) saves the width and
  exits. Combine it with a test print to check the new roll straight away:
  `EQMS-Kiosk.exe --paper 58 --print-test`.
* **INI file** — set `PaperWidthMm=58` or `PaperWidthMm=80` in `kiosk_app.ini`.

Any value other than 58 or 80 is snapped to the nearer one, so a typo cannot produce a
clipped receipt. The receipt layout is identical on both sizes; the ticket number,
fonts and logos simply scale to the paper width.

## Day-to-day use

* **Get a ticket** – tap a category tile. The ticket number appears in a confirmation
  card, the receipt is printed silently, and the card closes after 10 s or on **OK**.
* **Server unreachable** – a red bar appears and the tiles are dimmed; the app retries
  every `PollSeconds`, or press **RETRY**. The last category list stays on screen so the
  kiosk never looks broken.
* **Print failed** – the ticket is still dispensed and shown; a banner explains the
  printer error. Fix the printer in service mode, no restart needed.

## Service mode (unlock for configuration / debugging)

Two ways in:

1. **Secret tap code** – tap the logo **5 times within 3 seconds** (both values are
   configurable), then enter the PIN (`2468` by default). The PIN screen shows a large
   **on-screen numpad** (1–9, 0, Clear, Back, Unlock) for touch screens; a physical
   keyboard still works at the same time. The taps must land on the logo or the padding
   around it, not on a category tile.
2. **Keyboard** – `Ctrl+Shift+F12` anywhere on the kiosk screen.

The kiosk minimises and a small **EQMS Kiosk – service mode** window opens:

| Button | Effect |
|--------|--------|
| Settings, printer and secret code… | Server URL, printer, paper width, engine, PIN, tap code, autostart, shell install/restore |
| Test print | Prints a sample receipt with the current settings |
| Show desktop | Starts `explorer.exe` if the app is running as the shell |
| Lock kiosk now | Returns to the full-screen ticket screen immediately |
| Restart kiosk app | Restarts the process (useful after a printer change) |
| Exit kiosk app (back to Windows) | Closes the kiosk; with `explorer.exe` restored the desktop stays |

Anything that leaves service mode (closing the panel, **Lock kiosk now**) puts the kiosk
back to full screen. The tap counter and PIN are only active while locked.

### Touch screens

Every screen a technician has to type on is touch-only friendly — no physical keyboard
and no Windows soft keyboard needed (which also matters when the kiosk is the shell and
`osk.exe` may not start):

* the PIN prompt is a large numpad with a masked display (`*` per digit),
* the settings dialog has a **Keyboard** button in its bottom bar that docks a full
  on-screen keyboard (letters, digits, `. : / - _ @ ;`, Space, Back, Clear, `ABC`/`abc`
  case toggle) into the dialog. It types into the field that had focus last — Server
  URL, Client logo path, Wait text, Footer text or Service PIN — and the action bar,
  Save/Cancel and the receipt toggles stay reachable above it. **Hide keys** docks it
  away again; the kiosk does not remember the state between restarts.

## Receipt layout

The receipt is built from blocks, top to bottom; every block can be switched off in
**service mode → Settings → Receipt – what to print**, so "what to print" is a
configuration choice, not a code change:

| # | Block | Toggle |
|---|-------|--------|
| 1 | Client logo, **full paper width** (empty border trimmed so the artwork fills 58/80 mm) | `PrintLogo` |
| 2 | Small-font row: **date `DD-MMM-YYYY` on the left, time `HH:MM:SS AM/PM` on the right** | `PrintDateTime` |
| 3 | **Ticket number**, centred, sized by `TicketNumberScale` (auto-shrinks to fit the width) | always printed |
| 4 | **QR code** with its numeric code underneath (`DDMMYY` + the day's 4-digit serial, e.g. `1312263001`) | `PrintQr` |
| 5 | *Please be patient and wait for your turn* (editable `WaitMessage`, wrapped on word boundaries) | `PrintWaitMessage` |
| 6 | Category name | `PrintCategory` |
| 7 | Feedback heading + link | `PrintFeedback` (off by default) |
| 8 | AlgoriSync logo (about a third of the paper width) | `PrintFooter` |

Both engines render the same layout in the same order. GDI draws it directly and applies
a page transform so the slip prints rotated 180° (client logo at the bottom, AlgoriSync
logo at the top); ESC/POS renders the identical layout into a receipt-dot bitmap, rotates
that bitmap in software and sends it as short `GS v 0` bands — the printers' own
upside-down command rotates images but leaves characters upright on many clones.
Two details keep a full-width 80 mm ticket quick: blank gaps between blocks go out as
`ESC J` paper feeds instead of blank dot lines, and the image is sent in 64-row bands so
the printer starts before the whole image has arrived. `--diagnose` writes
`receipt_preview.png` exactly as the ESC/POS engine prints it (including the test
QR) **and** reports the size of the generated ESC/POS stream without printing
anything, so the layout can be checked on a PC with no printer. The text-only
ESC/POS fallback also carries the QR image and its numeric code.

## Printing

Printing is silent: `StandardPrintController` plus a custom receipt page size, so no
dialog ever appears.

| Mode | When to use | How it works |
|------|-------------|--------------|
| `Auto` *(default)* | Recommended | Reads the printer driver name from the spooler registry; thermal receipt drivers (EPSON `TM-`, `receipt`, `thermal`, `bixolon`, `star`, `xprinter`, …) get ESC/POS, everything else gets GDI |
| `Gdi` | Any Windows printer (laser, inkjet, PDF, label) | The receipt is drawn with GDI at `PaperWidthMm` and sent through the normal print queue — WYSIWYG, works with any driver |
| `EscPos` | Epson/Bixolon/Star compatible thermal printers | Raw ESC/POS bytes (`ESC @`, the receipt as banded `GS v 0` rasters with `ESC J` feeds for the blank gaps, `GS V` auto-cut) written straight to the spooler |

If the preferred engine throws, the other one is tried automatically, and a failure in
both only produces an on-screen banner — a broken printer never blocks ticket
dispensing.

**No printer installed?** The kiosk still runs: the ticket is created and shown, and the
receipt step reports `Print failed: …`. Install/select the receipt printer in service
mode before going live. Use **Test print** to verify the engine and paper width.

`--diagnose` renders the receipt exactly as the ESC/POS engine prints it (rotated 180°)
to `receipt_preview.png` without touching a printer, which is handy for checking layout
on a machine that has no receipt printer attached.

## Automatic start

Two independent options — pick one (or both):

1. **Start with Windows (recommended for a normal desktop boot)** – tick *Start this app
   automatically when Windows starts* in settings. This writes
   `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\EQMSKiosk`. Explorer and the
   taskbar still load, the kiosk simply covers the screen.
2. **Run as the Windows shell (locked-down kiosk PC)** – Windows starts
   `EQMS-Kiosk.exe` **instead of** `explorer.exe`:

   ```bat
   kiosk_app\install_as_shell.bat     :: or settings → Install as Windows shell
   kiosk_app\uninstall_shell.bat      :: or settings → Restore Explorer shell
   ```

   The install writes `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon\Shell`
   and remembers the previous value in `HKLM\SOFTWARE\EQMS\Kiosk\PreviousShell` so
   *Restore Explorer shell* can put it back. Both scripts and buttons need admin rights;
   the EXE self-elevates through UAC, so just approve the prompt.

   With no `explorer.exe` running there is no taskbar, no Start menu and no `Alt+Tab`
   escape from the kiosk screen — that is the point. Service mode's *Show desktop*
   starts Explorer when a technician needs it.

   **Emergency exit:** press `Ctrl+Alt+Del` → *Task Manager* → *File* → *Run new task* →
   `explorer.exe` (to get a desktop) and then `dist\EQMS-Kiosk.exe --restore-shell`, or
   open `regedit` and set the Winlogon `Shell` value back to `explorer.exe`. Safe mode
   works too because the shell value is not used there.

Also enable automatic sign-in for the kiosk account (`netplwiz` → untick *Users must
enter a user name and password*), otherwise the machine stops at the login screen
before the shell starts.

## Deploying to another PC (checklist)

1. Install **.NET Framework 4.x** (built into Windows 10/11; Windows 7/8 need it).
2. Get the app onto the PC: copy the `kiosk_app` folder and run `build.bat`, or copy a
   ready `dist\EQMS-Kiosk.exe` + `dist\logo01.png`.
3. Make sure the PC can reach the EQMS server: open `http://<server-ip>:8000/` in Edge.
   If it fails, check the server's firewall (port 8000) and that the server was started
   with `start_server_on_host.bat` (binds `0.0.0.0`).
4. Start `EQMS-Kiosk.exe`, enter the server URL, choose the receipt printer, press
   **Save**, then **service mode → Test print**.
5. Change the default PIN (`2468`) and, if you like, the tap code.
6. Choose the autostart method: Run-key checkbox, or `install_as_shell.bat` for a fully
   locked kiosk. Sign out/in to verify the kiosk appears by itself.
7. Optional: hide the mouse pointer, disable Windows updates during opening hours and
   set the monitor to never sleep (the app already requests *display required* via
   `SetThreadExecutionState`).

What to copy to the kiosk PC: either the whole `kiosk_app` folder (then build there), or
just these two files — `dist\EQMS-Kiosk.exe` and `dist\logo01.png` — plus a prepared
`kiosk_app.ini` in the same folder. If the files came from a zip/USB stick, Windows may
show *"Windows protected your PC"* on the first start: **More info → Run anyway** (or
right-click the EXE → *Properties* → *Unblock*). That prompt never appears again.

## Command-line switches

| Switch | Purpose |
|--------|---------|
| *(none)* | Start the kiosk (first run opens settings) |
| `--config` | Open the settings window, then start the kiosk |
| `--server http://IP:8000` | Set and save the server URL, then start the kiosk |
| `--paper 58` / `--paper 80` | Set and save the receipt paper width (`58mm`/`80mm` also accepted). Alone it confirms and exits; with `--print-test` it prints the test receipt on that roll |
| `--print-test` | Print a sample receipt (including the QR block) and exit |
| `--diagnose` | Write `kiosk_diagnose.txt` (server reachability, categories, printers, shell state, receipt options, QR endpoint), render `receipt_preview.png` with the test QR and smoke-test the ESC/POS stream; print nothing |
| `--install-shell` | Make this EXE the Windows shell (elevates via UAC) |
| `--restore-shell` | Put the previous shell back (elevates via UAC) |

Only one instance runs at a time (named mutex); a second launch shows a hint to use the
tap code instead of starting another window.

## Files the app writes

| File | Where | Purpose |
|------|-------|---------|
| `kiosk_app.ini` | next to the EXE | All settings |
| `kiosk_app_error.log` | next to the EXE | Stack trace if the app hits an unexpected error (also shown in a dialog) |
| `kiosk_diagnose.txt` | next to the EXE | `--diagnose` report |
| `receipt_preview.png` | next to the EXE | `--diagnose` render of the printed receipt (rotated 180°) |

## Troubleshooting

| Symptom | Fix |
|---------|-----|
| `Server offline – kiosk will reconnect automatically` | Server not running or wrong URL. Check `http://<ip>:8000/` in a browser, then `--diagnose`. |
| Tiles stay empty but the server is up | No active categories in Django admin (`Service.is_active`). |
| `Ticket failed: …` | Server rejected `POST /api/generate/` (inactive category, DB error). The message comes from the server. |
| `Print failed: …` | No printer selected/installed, printer offline, or wrong engine. Service mode → select printer → **Test print**. |
| Receipt is cut off or too small | Wrong `PaperWidthMm` (80 vs 58) or engine; try `Gdi` for non-Epson printers. |
| QR missing from the receipt | Tick **Receipt – QR code** (`PrintQr`), then **Test print**; the test receipt now prints the QR block too. `--diagnose` reports a `QR endpoint` line — if it says `NO IMAGE`, the server is old or unreachable, so redeploy the Django app and restart Daphne. A missing image still prints the numeric code. |
| 80 mm tickets print slowly | Thermal printers print images (logo + text as dots) slower than plain text, and an 80 mm slip carries ~50 % more dots per line. The app already prints blank gaps as fast paper feeds and streams the image in 64-row bands (`ReceiptPrinter.RasterBandRows`). If it is still slow, raise the printer's own speed in its driver/settings, check the cable (a USB-serial adapter stuck at 9600 baud is very slow) or try `PrintMode=Gdi`. |
| Client logo missing on screen/receipt | `ClientLogo` path is wrong or the file was moved; pick it again in settings (the screen falls back to the bundled AlgoriSync logo, the receipt just omits it). |
| Date/time or wait text missing on the receipt | The matching block is switched off in **Receipt – what to print** (`PrintDateTime`, `PrintWaitMessage`). |
| Tap code does nothing | Taps must be on the logo and inside the configured window; or the app is already in service mode. `Ctrl+Shift+F12` always works. |
| `EQMS kiosk is already running` | Another instance holds the mutex; use the tap code / hotkey instead of launching a new one. |
| Settings will not save | The folder is read-only (e.g. `C:\Program Files`). Keep the app in a writable folder. |
| Antivirus quarantines the EXE | False positive (self-contained kiosk EXE with a hotkey). Restore it and add the `kiosk_app` folder to the antivirus exclusions. |
| After shell install the screen is black / app fails | The app could not start: `Ctrl+Alt+Del` → Task Manager → run `explorer.exe`, then `--restore-shell` (see [Emergency exit](#automatic-start)). |
| Kiosk does not appear after reboot | Not signed in (enable auto-logon), or the Run key/shell value was removed — check `--diagnose` → *Shell mode*. |

## Relationship to the browser kiosk

Both front-ends use the same Django backend and the same ticket rules; they can run side
by side (browser kiosk at `/`, EXE on the tablet/PC). The EXE does not use the HTML page,
so styling changes in `templates/kiosk/kiosk.html` or `static/css` do not affect it —
its look is painted in `KioskForm.cs`. Both print the same receipt QR: the browser
receipt (`printReceipt` in `kiosk.html`) draws `qr_url` straight from the
`/api/generate/` reply, the EXE downloads it and prints it as a dot image.
