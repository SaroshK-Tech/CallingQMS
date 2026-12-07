# AGENTS.md

## Project

EQMS-AlgoriSync: Real-time multi-counter queue management system (Django + Channels). Ticket generation at kiosk, live display boards, counter stations, and user dashboards.

## Tech Stack

- **Backend**: Django 6.1 + Django Channels (WebSocket support)
- **Frontend**: Vanilla HTML/CSS/JS with WebSocket communication
- **Database**: SQLite (development), easily swappable
- **ASGI Server**: Daphne
- **Static files**: WhiteNoise (serves `/static/` under Daphne; requires `collectstatic`)
- **Audio**: pre-generated files — English via gTTS, Urdu via edge-tts neural voice (`ur-PK-UzmaNeural`), trimmed with ffmpeg

## Project Structure

```
eqms/           # Django project settings
core/           # Shared models, admin config
accounts/       # Login/logout, user management
kiosk/          # Ticket generation kiosk screen
kiosk_app/      # Standalone Windows kiosk dispenser EXE (C#, silent printing, shell mode)
counter/        # Counter dashboard, WebSocket consumers
display/        # Full display board (1:3 calls:ads ratio)
esp32_display/  # ESP32 + P10 (HUB12) counter display firmware
static/         # CSS, JS, images, audio files
templates/      # All HTML templates
```

## Key URLs

| Path | Description |
|------|-------------|
| `/` | Kiosk screen (public, ticket generation) |
| `/api/services/` | Active categories + branding (JSON, used by the standalone kiosk EXE) |
| `/api/generate/` | Dispense a ticket (POST JSON `service_id`, also used by the EXE) |
| `/accounts/login/` | Counter user login |
| `/accounts/` | Dashboard redirect |
| `/counter/dashboard/` | Counter control panel (requires login) |
| `/counter/api/state/` | Dashboard state (JSON, polled by the page) |
| `/counter/api/action/` | Dashboard actions over HTTP (fallback when the WebSocket is unavailable) |
| `/counter/display/<id>/` | Single counter display |
| `/display/` | Full display board |
| `/display/api/counter/<id>/` | Current call for one counter + `glitch` pixel mask (JSON, used by the ESP32 panel) |
| `/feedback/<ticket_number>/` | Public per-ticket feedback page |
| `/admin/` | Django admin |

## Default Credentials

- **Admin**: `admin` / `admin123`
- **Counter 1 User**: `user1` / `user123`
- **Counter 2 User**: `user2` / `user123`

## Commands

```bash
# Setup once (creates .venv, installs deps, migrates DB)
start_server.bat                # Windows double-click launcher

# Or manually with the virtual environment
python -m venv .venv
.venv\Scripts\pip install -r requirements.txt
.venv\Scripts\python manage.py migrate

# Run development server
.venv\Scripts\python manage.py runserver

# Run with Daphne (WebSocket support), bound to all interfaces
.venv\Scripts\daphne -b 0.0.0.0 -p 8000 eqms.asgi:application

# Generate audio files
.venv\Scripts\python generate_audio.py

# Create superuser
.venv\Scripts\python manage.py createsuperuser

# Build the standalone Windows kiosk dispenser EXE (kiosk_app\dist\EQMS-Kiosk.exe)
kiosk_app\build.bat
```

## Deployment on a LAN / different IPs

The server binds to `0.0.0.0` so any machine on the network can reach it; pages/open
WebSockets use relative host detection, so they work from any IP automatically.

1. Run `start_server.bat` on the host machine (creates/uses `.venv`, installs deps, migrates, starts Daphne).
2. Find the host's LAN IP (e.g. `ipconfig`) and open:
   - Kiosk: `http://<host-ip>:8000/`
   - Display: `http://<host-ip>:8000/display/`
   - Counter login: `http://<host-ip>:8000/accounts/login/`
3. Optional env vars (set before running `start_server.bat`):
   - `EQMS_HOST` — bind address (default `0.0.0.0`)
   - `EQMS_PORT` — port (default `8000`)
   - `EQMS_DEBUG` — `True`/`False`
   - `EQMS_ALLOWED_HOSTS` — comma list of hosts/IPs (default `*`)
   - `EQMS_CSRF_TRUSTED_ORIGINS` — comma list, e.g. `http://192.168.1.10:8000`
   - `EQMS_SECRET_KEY`, `EQMS_DB_PATH`
   Full list is documented at the top of `eqms/settings.py`.
4. For production set `EQMS_DEBUG=False`, a real `EQMS_SECRET_KEY`, firewall port 8000 (or the chosen port) open for the LAN.

### Ready-made launchers

- `start_server_on_host.bat` — server launcher on the HOST machine. Detects the machine's
  LAN IP automatically (`scripts/get_ip.ps1`), shows the URLs for it, binds `0.0.0.0`
  (override port with `EQMS_PORT`). Use this on the server PC.
- `kiosk.bat` — kiosk launcher on any CLIENT PC. First run asks for the server's IP and
  stores it in `kiosk_config.txt`; later runs reuse it silently. To change the server IP,
  delete `kiosk_config.txt` (or edit it). Opens the kiosk `http://<server-ip>:<port>/` in
  fullscreen kiosk mode (Chrome, else Edge). Port can be overridden with `EQMS_PORT`
  (must match the server).

## Audio System

- Files stored in `static/audio/` as MP3
- Naming: `{lang}_{type}.mp3` (e.g., `en_ticket.mp3`, `ur_A.mp3`, `en_counter_counter_1.mp3`)
- Numbers are spoken as whole numbers built from word clips: `{lang}_n_{token}.mp3`
  (e.g. `en_n_20.mp3` = "twenty", `ur_n_21.mp3` = "اکیس"). Token lists come from
  `core/number_words.py` (321 → EN `3,100,and,20,1`, UR `3,100,21`).
- Regenerate with `python generate_audio.py` when adding new counters
- For production: replace gTTS with professional voice service

## ESP32 / P10 Counter Display Firmware

`esp32_display/` holds an Arduino/PlatformIO firmware for a physical per-counter
display: ESP32 + single-color **P10 / HUB12 (1/4 scan)** panel just like the
browser's single counter display.

- **Realtime**: WebSocket `ws://<server>:<port>/ws/counter-display/<counter-id>/`
  (`SingleCounterConsumer`); initial/reconnect state from
  `GET /display/api/counter/<counter-id>/` (`display.views.api_counter_now_serving`).
  Snapshot polling: 30 s with WS up, 3 s without.
- **Display**: ticket number, flash on call/recall, `---` when idle. Font =
  library `Font5x7b`, stretched vertically 1×–2× (effective max
  `panel height / 7`, so 2× on a 16 px panel); falls back to the narrow
  `Font3x5` when a ticket is too wide for the panel.
- **Glitch mask**: `glitch` in the snapshot JSON lists panel pixels to keep dark
  (`GlitchPixel` in admin, up to `MAX_GLITCH_PIXELS` = 64); blanked after every
  frame so dead/stuck LEDs stay off.
- **Config button** (default GPIO 0, hold ~1.5 s): starts AP
  `EQMS-Display-XXXX` / `eqms1234`, captive-portal DNS, page at
  `http://192.168.4.1/` for Wi-Fi + password, server host/port, counter id,
  font size and brightness %. Same page also reachable at the device's LAN IP.
- **Stack**: `FansElectronics_DMD32` (v1.1.0), `WebSockets` (Links2004),
  `ArduinoJson` v7. Pins/defaults live in `esp32_display/eqms_display/config.h`.
- **Backend tests**: `display/tests.py::CounterDisplayApiTests` covers the JSON
  snapshot endpoint.
- Full wiring, flashing, setup, panel sizing and troubleshooting:
  `esp32_display/README.md`.

## Standalone Kiosk Dispenser (`kiosk_app/`)

Native WinForms EXE that replaces the browser kiosk page on a Windows kiosk PC:
full-screen category tiles, silent receipt printing, no prompts, and optional
startup as the Windows shell.

- **Build**: `kiosk_app\build.bat` → `dist\EQMS-Kiosk.exe`, compiled with the
  .NET Framework `csc.exe` (no SDK/VS/NuGet). `dist/` and `kiosk_app.ini` are
  git-ignored; build on the target PC.
- **Talks to**: `GET /api/services/` (categories + branding, polled every
  `PollSeconds`) and `POST /api/generate/` (dispense). No other dependency.
- **Branding**: the screen shows the client logo at the top (`ClientLogo` setting,
  file picker in settings; empty = bundled AlgoriSync logo) over the title and
  "Take your ticket", and the AlgoriSync logo + `FooterText` at the bottom. The same
  client logo heads the receipt.
- **Receipt**: block layout top→bottom — client logo at 100 % of the 58/80 mm paper
  width, one small row with `DD-MMM-YYYY` date (left) + time (right), the ticket
  number (GDI sizes it to span the receipt width, scaled by `TicketNumberScale`),
  wait message (`WaitMessage`, wrapped on word boundaries so a line never splits
  mid-word), optional category/feedback blocks, and the AlgoriSync
  logo only (footer text is kiosk-screen only, never printed). The whole receipt is
  rotated **180° (upside down)**, so the client logo lands at the bottom of the slip and
  the AlgoriSync logo at the top: GDI applies a 180° transform around the page centre,
  while the ESC/POS engine renders the same GDI layout (same fonts and block sizes, via
  `DrawGdiReceipt`'s `fontScale`) into a monochrome bitmap, rotates that bitmap 180° in
  software and sends it as banded `GS v 0` blocks — the printer's own upside-down command
  `ESC { 1` rotates raster images but leaves characters upright on many clones, which
  produced mixed results. To keep a full-width 80 mm ticket quick, blank gaps between
  blocks are sent as `ESC J` paper feeds (much faster than blank dot lines) and the
  image goes out in short bands (`RasterBandRows`, 64 rows) so printing starts before
  the whole image has arrived. A plain-text stream (`BuildEscPosText`) is used only if the
  raster cannot be rendered. Each block has a toggle
  (`PrintLogo`, `PrintDateTime`, `PrintCategory`, `PrintFeedback`,
  `PrintWaitMessage`, `PrintFooter`) in the settings dialog; both the GDI and ESC/POS
  engines render the same order.
- **Printing**: silent, via `StandardPrintController`. `PrintMode=Auto` picks
  ESC/POS raw for thermal receipt drivers (EPSON TM-, receipt, thermal, bixolon,
  star, xprinter…) and GDI for anything else; a failed engine falls back to the
  other, a double failure only shows a banner (ticket is still dispensed).
- **Service mode**: logo tapped `SecretTapCount` (default 5) times within
  `SecretTapWindowMs` (3000) + `SecretPin` (default `2468`), or `Ctrl+Shift+F12`
  (`RegisterHotKey` — deliberately not a `WH_KEYBOARD_LL` hook, which antivirus
  engines flag). Unlocking minimises the kiosk and starts `explorer.exe` when the
  app is the shell; closing the panel re-locks.
- **Autostart**: Run-key checkbox in settings, or
  `install_as_shell.bat` / `uninstall_shell.bat` (and the same buttons in
  settings) set `Winlogon\Shell` to the EXE, saving the previous value under
  `HKLM\SOFTWARE\EQMS\Kiosk`. Needs admin; the EXE self-elevates via UAC.
- **CLI**: `--config`, `--server URL`, `--paper 58|80` (saves `PaperWidthMm`; alone it
  confirms and exits, with `--print-test` it prints a test on that roll),
  `--print-test`, `--diagnose` (writes
  `kiosk_diagnose.txt` + `receipt_preview.png`, smoke-tests the ESC/POS stream),
  `--install-shell`, `--restore-shell`.
- **Config/state files** live next to the EXE (`kiosk_app.ini`,
  `kiosk_app_error.log`), resolved from the executable path because the working
  directory is `C:\Windows\System32` in shell mode.
- Deployment, printer modes, shell recovery and troubleshooting:
  `kiosk_app/README.md`.

## Models

- **Service**: Ticket category (A=General, B=VIP, …). `is_usual=True` means the
  category is callable at every active counter; otherwise it is exceptional and only
  callable at the counters linked through `CounterService`. `display_name` is the text
  printed on the kiosk buttons (falls back to `name` via `Service.button_label`);
  `prefix` is only the ticket-number serial and is never shown as a button label
- **Counter**: Physical counter/station. `display_name` is the text shown on the full display board, single-counter display and dashboard; `display_slot` (admin) pins it to the cash feature card or one of the three station rows when its name no longer matches the legacy hints
- **CounterService**: Links counters to services with sequence order (admin routing)
- **Ticket**: Generated ticket with number, status, current counter, `no_show_count`;
  `created_at` is the dispensing time used on the dashboard
- **TicketCall**: Audit log of calls/recalls, with `served_at`, `duration_seconds`
  (time on station), `no_show` and `recall_count`
- **Feedback**: One per ticket (1–5 stars + comment), from the counter or the public page
- **CounterUser**: Links User to Counter
- **Advertisement**: Display board ads (images/videos)
- **GlitchPixel**: Panel pixels kept dark on the physical P10 display (`x`, `y`,
  optional counter; blank counter = every panel), edited in admin and sent to the
  panel as `glitch` in `/display/api/counter/<id>/`; hides dead/stuck LEDs

## WebSocket Groups

- `dashboard_{counter_id}`: Counter user dashboard updates
- `all_dashboards`: Every counter control panel (queue changes, no-shows, done)
- `display_board`: Full display board broadcasts
- `counter_display_{counter_id}`: Single counter display

## Key Features

1. **Kiosk**: Brand screen with one button per active category (admin-defined, the
   button shows the category name/`display_name`, not the serial prefix), ticket
   popup + silent receipt with the public feedback URL
2. **Display Board**: cash-counter card + three fixed station rows, auto-refresh via WebSocket; row labels come from `Counter.display_name` (fallback: `name`, then the legacy role name), counters can be pinned to a slot via `Counter.display_slot` in admin; ads are admin/API only; no-show calls are removed
3. **Counter Control Panel**: three columns — waiting queue (dispensing time, `No show` badge), called clients (time on station), and the active client with a live timer and `No Show` / `Done & Next` / `Recall`
4. **Queue rules** (`core/queueing.py`): usual categories everywhere, exceptional ones only where assigned; **every counter owns its queue** — a ticket leaves a counter's waiting list only when *that* counter calls or finishes it, so the same ticket can be served at several counters (one `TicketCall` duration per station); a no-show is per counter (ticket returns to that counter's list with a `No show` badge and sorts first); Done & Next completes the current client at that counter and calls the next; Recall re-announces without resetting the timer
5. **Feedback**: public `/feedback/<ticket>/` page only (link printed on the kiosk ticket); Done & Next never prompts for a rating
6. **Audio Announcements**: English + Urdu, parametric generation for dynamic counter names
7. **Single Counter Display**: Shows current ticket for waiting area
8. **Same-day only**: Waiting lists, display board, and selection show only today's tickets (no back-dates, regardless of status)
9. **ESP32 P10 Counter Display**: physical single-color P10/HUB12 panel per counter; shows the called ticket in realtime over `ws/counter-display/<id>/`, with a config button that opens a Wi-Fi setup portal (network/password, server, counter, font size, brightness)
10. **Standalone Kiosk EXE** (`kiosk_app/`): native Windows dispenser that replaces the browser kiosk — full-screen tiles from `/api/services/`, client logo on the screen + receipt, configurable receipt blocks, ticket printing with no dialog (GDI or ESC/POS), secret tap code + PIN for service mode (touch-friendly: on-screen PIN numpad, and a docked on-screen keyboard in the settings dialog), and autostart as the Windows shell; see `kiosk_app/README.md`

## Setup Notes

1. First run: `python manage.py migrate && python manage.py createsuperuser`
2. Create services and counters in Django admin
3. Create user accounts and link to counters via admin
4. Generate audio files: `python generate_audio.py`
5. Run with Daphne for WebSocket support

## Development

- Queue rules live in `core/queueing.py`; the dashboard page, `/counter/api/state/`
  and the WebSocket consumer all go through it (single source of truth)
- Dashboard actions live in `counter/actions.py`, shared by `DashboardConsumer` and
  `POST /counter/api/action/` (the page falls back to HTTP when its WebSocket is not
  open). A rejected action answers with an `action_error` payload whose `message` the
  dashboard shows as a banner — never silent no-ops
- "Today" always means `queueing.is_today()` / `local_date()` (local `TIME_ZONE`), never
  `created_at.date()`: timestamps are stored in UTC, so a plain `.date()` is the UTC
  date and every ticket dispensed before the UTC offset (00:00–05:00 in Asia/Karachi)
  would look like yesterday
- WebSocket consumers in `counter/consumers.py`
- Real-time updates broadcast to all connected clients (`all_dashboards`, `display_board`)
- Audio playback in `static/js/main.js` via AudioAnnouncer class; call/recall announcements are triggered server-side
- ESP32/P10 firmware lives in `esp32_display/` (see its `README.md`); its state
  endpoint is `display/api/counter/<id>/` and it listens on the same
  `counter-display` WebSocket as the browser's single counter display
- Tests: `python manage.py test` (queueing, dashboard API, public feedback, kiosk, WebSocket broadcasts, display board, single-counter JSON API)
