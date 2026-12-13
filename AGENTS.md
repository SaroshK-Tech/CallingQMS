# AGENTS.md

## Project

EQMS-AlgoriSync: real-time multi-counter queue management (Django + Channels).
Kiosk dispenses tickets, counters call/serve them, display boards and a physical
ESP32/P10 panel mirror the calls. UI is vanilla HTML/CSS/JS (no bundler, no npm).

## Read these first

| File | Why it matters |
|------|----------------|
| `core/queueing.py` | Single source of truth for every queue rule, "today", routing, durations and JSON state |
| `counter/actions.py` | The `HANDLERS` map for all dashboard actions; shared by WebSocket and HTTP |
| `counter/consumers.py`, `eqms/asgi.py` | Real-time wiring (`counter/routing.py` + `display/routing.py`) |
| `counter/views.py`, `kiosk/views.py` | HTTP entrypoints and the JSON APIs used by the kiosk EXE/ESP32 |
| `templates/counter/dashboard.html`, `static/js/main.js` | Counter UI + WebSocket/HTTP fallback and audio |
| `kiosk_app/src/ReceiptPrinter.cs` | Both receipt engines (GDI and ESC/POS raster) |
| `kiosk_app/README.md`, `esp32_display/README.md` | Deployment/flashing details; keep them in sync with code |

Django apps: `core` (models, admin, queueing, audio), `accounts` (login),
`kiosk`, `counter`, `display`. There is **no REST framework, no npm, no CI,
no lint/typecheck/formatter config**; tests are the only automated check.

## Commands

Use the existing venv: `.venv\Scripts\python`. On Windows, `start_server.bat`
creates it, installs requirements, runs `collectstatic` + `migrate`, then starts
Daphne on `0.0.0.0:8000`.

```bat
.venv\Scripts\python manage.py migrate
.venv\Scripts\python manage.py collectstatic --noinput
.venv\Scripts\daphne -b 0.0.0.0 -p 8000 eqms.asgi:application

:: Full suite (currently 115 tests, ~40 s)
.venv\Scripts\python manage.py test

:: One module / one test
.venv\Scripts\python manage.py test counter.tests_updates
.venv\Scripts\python manage.py test counter.tests_updates.CallLifecycleTests.test_recall_does_not_reset_the_station_timer

:: Audio (needs gTTS/edge-tts; ffmpeg for Urdu trimming)
.venv\Scripts\python generate_audio.py
.venv\Scripts\python generate_audio.py --urdu   :: Urdu clips only (no English rewrite)

:: Kiosk EXE -> kiosk_app\dist\EQMS-Kiosk.exe
kiosk_app\build.bat
```

Tests live in `core/tests.py`, `counter/tests.py`, `counter/tests_actions.py`,
`counter/tests_updates.py`, `display/tests.py`, `kiosk/tests.py`. They include
`TransactionTestCase` WebSocket tests; run `manage.py test` as a single process.

Migrations are committed (`core/migrations/`); run `makemigrations` for every
model change. `db.sqlite3`, `media/`, `staticfiles/`, `.venv/`, `kiosk_app/dist/`
and `kiosk_app.ini` are gitignored — never assume their content is reproducible.

## Environment / deployment

`eqms/settings.py` documents the env vars: `EQMS_SECRET_KEY`, `EQMS_DEBUG`,
`EQMS_ALLOWED_HOSTS` (default `*`), `EQMS_CSRF_TRUSTED_ORIGINS`, `EQMS_DB_PATH`,
plus `EQMS_HOST`/`EQMS_PORT` consumed by the launchers. `TIME_ZONE` is
`Asia/Karachi`; timestamps are stored UTC.

- `start_server_on_host.bat` — server on the host PC, detects LAN IP, binds `0.0.0.0`.
- `kiosk.bat` — client kiosk browser; stores the server IP in `kiosk_config.txt`.
- `static/` is served by WhiteNoise under Daphne, so new/changed static files
  require `collectstatic` (restarting Daphne alone is not enough).
- `CHANNEL_LAYERS` is `InMemoryChannelLayer` (Redis/`channels_redis` are not
  installed). Broadcasts do not cross processes: run **one** Daphne process.

## Accounts and roles

- `CounterUser` links a Django `User` to exactly one `Counter`. `/accounts/`
  redirects those users to `/counter/dashboard/`.
- **Staff** is a Django auth group named `Staff` (created in admin, *not* a model).
  Its members reach `/accounts/staff/` (feedbacks + average serving time per
  counter login) but have `is_staff=False`, so they get **no** Django admin.
  Superusers also reach the staff dashboard and keep full `/admin/` access.
  Do **not** equate Staff with `User.is_staff`.
- Login accounts are not seeded. Local dev credentials are in the gitignored
  `credentials.txt` (superuser `sunny`; station logins `cash`, `blood`, `xray`,
  `physical`) and in the local `db.sqlite3`. The old `admin/admin123` and
  `user1/user2` accounts do not necessarily exist.

## How the system fits together

- `Ticket.save()` derives `ticket_number` and `number` from
  `Service.generate_ticket_number()` only when `ticket_number` is blank. Current
  format is `{prefix}{NNN}` (`A001`, `B001`); `ticket_number` is
  `max_length=10`. The prefix is a serial, never a kiosk button label
  (`Service.button_label`).
- `/api/generate/` is `@csrf_exempt` and is the only write path used by the kiosk
  EXE. The public feedback page is `/feedback/<ticket_number>/`, looked up by
  `ticket_number` alone — numbers must stay unique across services/day.
- Feedback terminal for a PC with a keyboard-wedge QR scanner:
  `/feedback/screen/` captures the code, `/feedback/scan/?code=…` resolves it
  with `Ticket.from_qr_code()` (reverse of `Ticket.qr_payload`, i.e. `DDMMYY` +
  the day's 4-digit serial) and shows five emoji ratings. Ratings are stored in
  `Feedback` (`source=PUBLIC`), so they show up on the Staff dashboard; tapping
  again updates the same row. A typed `ticket_number` also works as a fallback.
- Dashboard mutations **must** go through `core.queueing` via
  `counter.actions.perform()`. The WebSocket consumer and
  `POST /counter/api/action/` share the same `HANDLERS`, so adding an action
  means updating `queueing`, `actions.HANDLERS`, the dashboard JS/HTML and tests.
  Rejections return `action_error` with a user-visible `message`; never add a
  silent no-op.
- Queue rules to preserve: usual categories are callable everywhere;
  exceptional ones only where linked through `CounterService`; each counter owns
  its own queue (a ticket can be served at several counters, one `TicketCall`
  each); a no-show is per counter and returns to that counter's list first;
  usual tickets are gated behind the main (`is_main`, fallback name contains
  "cash") counter until Done & Next; Recall does not reset the timer.
- Hold/Recall Hold live on `TicketCall` (`held`, `held_at`, `held_seconds`).
  Held calls are excluded from `open_calls()`, `active_call()`, waiting lists
  and display snapshots; hold time is subtracted from the station duration.
  Cancel/No Show also work on a held call, and Cancel is global: any counter
  handling the ticket may close it, and it leaves every queue/display.
- `manual_call` identifies the ticket by its printed `ticket_number`
  (`TICKET_NUMBER_ACTIONS` in `counter/actions.py`), so it needs no `ticket_id`.
- Same-day filters must use `queueing.is_today()`/`local_date()`, never a Python
  `created_at.date()` (that would be the UTC date before 05:00 local).
- WebSocket groups: `dashboard_<counter_id>`, `all_dashboards`, `display_board`,
  `counter_display_<counter_id>`. Full display shows calls; single-counter
  display and the ESP32 listen to both their group and `display_board`.

## Kiosk EXE (`kiosk_app/`)

Native WinForms EXE, compiled by `build.bat` with the .NET Framework `csc.exe`
(no SDK, NuGet or VS). `dist/` is gitignored; build on the target PC. Antivirus
can block `dist\EQMS-Kiosk.exe`; `EQMS_EXE_NAME` overrides the output name.

- Talks only to `GET /api/services/`, `POST /api/generate/` and
  `GET /api/ticket/<ticket_number>/qr.png`; settings live in
  `kiosk_app.ini` next to the EXE (paths resolve from the EXE because shell mode
  runs in `C:\Windows\System32`).
- Receipt blocks are toggled by `PrintLogo`, `PrintDateTime`, `PrintCategory`,
  `PrintFeedback`, `PrintWaitMessage`, `PrintFooter`, `PrintQr`. **Both** engines
  render the same layout: GDI (`DrawGdiReceipt`, 180° page transform) and ESC/POS
  (that same layout rasterized to a bitmap, rotated 180°, sent as 64-row
  `GS v 0` bands). Add any new receipt block in the shared layout so both
  engines get it.
- The receipt QR is generated **server-side** (`qrcode==8.2`, `kiosk/views.py`)
  because `build.bat` has no NuGet; `Ticket.qr_payload` is `DDMMYY` + the day's
  4-digit serial (e.g. `1312263001`), deliberately different from the displayed
  `{prefix}{NNN}` number. `/api/generate/` returns `qr_payload` + `qr_url`; the
  EXE downloads the PNG from `ServerUrl` (not the absolute `qr_url`) and a failed
  download must never block dispensing. Test print and `--diagnose` render the
  QR through `GET /api/qr/<payload>.png` (10-digit payloads only) so a sample
  receipt never looks like a receipt without a QR.
- `Config.cs` is authoritative for defaults; keep `kiosk_app/README.md` in sync
  (notably `TicketNumberScale`: default **100**, clamp **20–100**).
- Silent printing: `Auto` picks ESC/POS for thermal driver names, GDI otherwise;
  failures fall back to the other engine and never block dispensing.
- Service mode: tap logo `SecretTapCount` times within `SecretTapWindowMs` + PIN
  (default `2468`), or `Ctrl+Shift+F12`. Shell mode and autostart write
  `HKLM`/`HKCU`; use `--restore-shell` to recover.

## ESP32 / P10 panel (`esp32_display/`)

Arduino/PlatformIO firmware for one single-color P10/HUB12 (1/4 scan) panel per
counter. Realtime over `ws/counter-display/<id>/`; snapshot from
`GET /display/api/counter/<id>/` (30 s healthy, 3 s when the socket is down).
`glitch` in the snapshot is a list of pixels kept dark (`GlitchPixel` admin).
Config button (GPIO 0, ~1.5 s) starts AP `EQMS-Display-XXXX` / `eqms1234` with a
captive portal for Wi-Fi, server, counter, font and brightness.

```bat
cd esp32_display
pio run                 :: build
pio run -t upload       :: flash
pio device monitor      :: 115200 baud
```

Pins/defaults in `eqms_display/config.h`; wiring, flashing and troubleshooting in
`esp32_display/README.md`.

## Implemented change request (`new updates.txt` / `NewDash.jpeg`)

`new updates.txt` plus `NewDash.jpeg` hold the dashboard/Staff/QR request; the
features are implemented. Keep both files (the image is the dashboard's visual
reference) and do not reintroduce the old three-button dashboard.

1. **Counter dashboard** — `templates/counter/dashboard.html` plus
   `static/css/style.css` expose all options: Call Next, Recall, Hold, Cancel,
   No Show, Manual Call, Recall Hold, No Show List, Done & Next, with Waiting,
   Held, Called and No-Show lists. Actions are `next_ticket`, `call_ticket`,
   `recall_ticket`, `hold_ticket`, `recall_hold_ticket`, `cancel_ticket`,
   `no_show_ticket`, `manual_call`, `done_ticket`/`done_next_ticket`, plus the
   retained main-counter-only `terminate_ticket`.
2. **Staff dashboard** — `/accounts/staff/` (`accounts/views.py`, template
   `templates/accounts/staff_dashboard.html`) shows feedbacks and average
   serving time per counter login with a period filter. Access is the `Staff`
   auth group or a superuser; Staff members must keep `is_staff=False` so they
   do not get Django admin. There is no Staff model.
3. **Receipt QR** — `Ticket.qr_payload` encodes `DDMMYY` + the day's 4-digit
   serial (`1312263001`, 10 chars). The PNG is generated server-side at
   `GET /api/ticket/<ticket_number>/qr.png` and drawn in the shared receipt
   layout, so changing the displayed `{prefix}{NNN}` number was not necessary.
   The browser kiosk receipt (`printReceipt` in `templates/kiosk/kiosk.html`)
   draws the same `qr_url` from `/api/generate/`; keep it in sync with the EXE
   receipt layout.
4. **Feedback terminal** — `/feedback/screen/` waits for the receipt QR scanner
   and `/feedback/scan/?code=…` shows five emoji ratings (`core/views.py`,
   `templates/feedback/feedback_screen.html`, `feedback_terminal.html`). A
   rating is saved to `Feedback` and the screen resets for the next client.

## Audio

Clips live in `static/audio/` as `{lang}_{type}.mp3` and
`{lang}_n_{token}.mp3`. Numbers are assembled from words; token lists are in
`core/number_words.py`. `generate_audio.py` regenerates English (gTTS) and Urdu
(edge-tts `ur-PK-UzmaNeural`); ffmpeg is required for silence trimming. Urdu is
spoken at `URDU_RATE='-20%'` with a `URDU_TAIL_PAD` gap appended after trimming —
the neural voice is too brisk at its default rate, so keep the slow-down and the
pad (both also apply to Urdu counter-name clips). `python generate_audio.py
--urdu` regenerates only `ur_*.mp3`, `ur_n_*.mp3` and `ur_counter_*.mp3`. Call and
recall announcements are played server-side by `core/audio_player.py`.
