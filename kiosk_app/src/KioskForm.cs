using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace EqmsKiosk
{
    /// <summary>
    /// Full-screen kiosk screen.  Everything is drawn by hand so the app matches
    /// the web kiosk and scales to any touch screen.  There are three modes:
    ///
    ///  * locked    - full screen, Windows escape keys swallowed, logo taps counted
    ///  * popup     - ticket confirmation card after dispensing
    ///  * service   - unlocked technician mode (window minimised, desktop restored)
    /// </summary>
    internal sealed class KioskForm : Form
    {
        private readonly KioskConfig _config;
        private KioskApi _api;
        private readonly List<ServiceDto> _services = new List<ServiceDto>();
        private readonly List<RectangleF> _tileRects = new List<RectangleF>();
        private readonly List<DateTime> _tapTimes = new List<DateTime>();

        private readonly System.Windows.Forms.Timer _pollTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _popupTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _statusTimer = new System.Windows.Forms.Timer();

        private Image _clientLogo;   // top of the screen (client's own logo)
        private Image _brandLogo;    // bottom of the screen (AlgoriSync)
        private TicketDto _popup;
        private UnlockPanelForm _servicePanel;
        private bool _unlocked;
        private bool _allowClose;
        private bool _busy;
        private bool _loading = true;
        private bool _offline;
        private bool _requestInFlight;
        private bool _serviceHotkeyBusy;
        private int _busyServiceId;
        private int _hoverIndex = -1;
        private string _offlineMessage = "Cannot reach the server.";
        private string _status;
        private bool _statusIsError;

        private float _fontScale = -1f;
        private Font _fontBrand, _fontTitle, _fontSubtitle, _fontPrefix, _fontTileName,
                     _fontFooter, _fontLabel, _fontNumber, _fontMessage, _fontSmall,
                     _fontButton, _fontStatus, _fontPopupLabel;

        private RectangleF _logoRect;
        private RectangleF _footerRect;
        private RectangleF _secretRect;
        private float _categoriesTop;
        private float _categoriesBottom;
        private RectangleF _retryRect;
        private RectangleF _okRect;

        public KioskForm(KioskConfig config)
        {
            _config = config;
            _api = new KioskApi(config.ServerUrl);

            Text = "EQMS Kiosk";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = Screen.PrimaryScreen.Bounds;
            WindowState = FormWindowState.Maximized;
            BackColor = Color.FromArgb(13, 71, 161);
            TopMost = config.TopMost;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            KeyPreview = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            LoadLogos();

            _pollTimer.Interval = Math.Max(5, config.PollSeconds) * 1000;
            _pollTimer.Tick += delegate { if (!_busy && !_unlocked) LoadServices(false); };

            _popupTimer.Interval = 10000;
            _popupTimer.Tick += delegate { ClosePopup(); };

            _statusTimer.Interval = 6000;
            _statusTimer.Tick += delegate
            {
                _status = null;
                _statusTimer.Stop();
                Invalidate();
            };
        }

        // ------------------------------------------------------------------
        // Branding images: the client's logo on top, AlgoriSync at the bottom.
        // ------------------------------------------------------------------
        private void LoadLogos()
        {
            DisposeLogos();
            _clientLogo = LoadImage(KioskConfig.LogoPath);
            string clientPath = _config.ResolveClientLogoPath();
            if (!string.Equals(clientPath, KioskConfig.LogoPath, StringComparison.OrdinalIgnoreCase))
            {
                Image client = LoadImage(clientPath);
                if (client != null)
                {
                    _clientLogo = client;
                }
            }
            _brandLogo = LoadImage(KioskConfig.LogoPath);
        }

        private static Image LoadImage(string path)
        {
            return ImageTools.Load(path);
        }

        private void DisposeLogos()
        {
            if (_clientLogo != null)
            {
                _clientLogo.Dispose();
                _clientLogo = null;
            }
            if (_brandLogo != null)
            {
                _brandLogo.Dispose();
                _brandLogo = null;
            }
        }

        // ------------------------------------------------------------------
        // Global service hotkey (Ctrl+Shift+F12).  RegisterHotKey is used
        // instead of a low-level keyboard hook: same result, but it is not a
        // keylogger-style behaviour and antivirus engines do not flag it.
        // ------------------------------------------------------------------
        private const int HotkeyId = 0xB001;
        private const int WM_HOTKEY = 0x0312;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const uint VK_F12 = 0x7B;

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr window, int id);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                RegisterHotKey(Handle, HotkeyId, MOD_CONTROL | MOD_SHIFT, VK_F12);
            }
            catch
            {
                // another app owns the combo; the tap code still works
            }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            try
            {
                UnregisterHotKey(Handle, HotkeyId);
            }
            catch
            {
                // ignore
            }
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == WM_HOTKEY && message.WParam.ToInt32() == HotkeyId)
            {
                if (!_serviceHotkeyBusy)
                {
                    _serviceHotkeyBusy = true;
                    try
                    {
                        BeginServiceUnlock();
                    }
                    finally
                    {
                        _serviceHotkeyBusy = false;
                    }
                }
                return;
            }
            base.WndProc(ref message);
        }

        // ------------------------------------------------------------------
        // Lifecycle
        // ------------------------------------------------------------------
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            _pollTimer.Start();
            LoadServices(true);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowClose)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _pollTimer.Dispose();
                _popupTimer.Dispose();
                _statusTimer.Dispose();
                if (_api != null)
                {
                    _api.Dispose();
                    _api = null;
                }
                DisposeLogos();
                DisposeFonts();
            }
            base.Dispose(disposing);
        }

        public void ExitApplication()
        {
            _allowClose = true;
            _unlocked = false;
            UnlockPanelForm panel = _servicePanel;
            _servicePanel = null;
            if (panel != null && !panel.IsDisposed)
            {
                panel.Close();
            }
            Close();
        }

        public void ApplyConfig()
        {
            if (_api != null)
            {
                _api.Dispose();
            }
            _api = new KioskApi(_config.ServerUrl);
            TopMost = _config.TopMost;
            _pollTimer.Interval = Math.Max(5, _config.PollSeconds) * 1000;
            LoadLogos();
            _services.Clear();
            _loading = true;
            _offline = false;
            Invalidate();
            LoadServices(true);
        }

        public void Relock()
        {
            if (!_unlocked)
            {
                return;
            }
            _unlocked = false;
            UnlockPanelForm panel = _servicePanel;
            _servicePanel = null;
            if (panel != null && !panel.IsDisposed)
            {
                panel.Close();
            }
            WindowState = FormWindowState.Maximized;
            TopMost = _config.TopMost;
            ShowInTaskbar = false;
            Activate();
            BringToFront();
            Invalidate();
        }

        // ------------------------------------------------------------------
        // Server calls
        // ------------------------------------------------------------------
        private async void LoadServices(bool initial)
        {
            if (_requestInFlight || _unlocked)
            {
                return;
            }
            _requestInFlight = true;
            KioskApi api = _api;
            if (initial)
            {
                _loading = true;
                _offline = false;
                Invalidate();
            }

            try
            {
                List<ServiceDto> services = await api.GetServicesAsync();
                if (IsDisposed || api != _api)
                {
                    return;
                }
                _services.Clear();
                _services.AddRange(services);
                _offline = false;
                _loading = false;
            }
            catch (Exception ex)
            {
                if (IsDisposed || api != _api)
                {
                    return;
                }
                _loading = false;
                if (_services.Count == 0)
                {
                    _offline = true;
                    _offlineMessage = Describe(ex);
                }
                else
                {
                    ShowStatus("Server unreachable: " + Describe(ex), true);
                }
            }
            finally
            {
                _requestInFlight = false;
                if (!IsDisposed)
                {
                    Invalidate();
                }
            }
        }

        private async void RequestTicket(ServiceDto service)
        {
            if (_busy)
            {
                return;
            }
            if (_offline)
            {
                ShowStatus("Server is offline. Please wait for reconnection.", true);
                return;
            }

            _busy = true;
            _busyServiceId = service.Id;
            Invalidate();
            KioskApi api = _api;

            try
            {
                TicketDto ticket = await api.CreateTicketAsync(service.Id);
                if (IsDisposed || api != _api)
                {
                    return;
                }
                _popup = ticket;
                _popupTimer.Stop();
                _popupTimer.Start();
                PrintTicket(ticket);
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    ShowStatus("Ticket failed: " + Describe(ex), true);
                }
            }
            finally
            {
                _busy = false;
                _busyServiceId = 0;
                if (!IsDisposed)
                {
                    Invalidate();
                }
            }
        }

        private void PrintTicket(TicketDto ticket)
        {
            ReceiptData data = new ReceiptData();
            data.TicketNumber = ticket.TicketNumber;
            data.ServiceName = ticket.ServiceName;
            data.When = ParseTicketTime(ticket.CreatedAt);
            data.FeedbackUrl = ticket.FeedbackUrl;
            data.QrPayload = ticket.QrPayload;
            data.QrPng = ticket.QrPng;
            KioskConfig config = _config;

            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ReceiptPrinter.Print(config, data);
                }
                catch (Exception ex)
                {
                    try
                    {
                        BeginInvoke(new MethodInvoker(delegate
                        {
                            ShowStatus("Print failed: " + ex.Message, true);
                        }));
                    }
                    catch
                    {
                        // form is closing
                    }
                }
            });
        }

        /// <summary>Server timestamps are "yyyy-MM-dd HH:mm:ss" in local time.</summary>
        private static DateTime ParseTicketTime(string text)
        {
            if (!string.IsNullOrEmpty(text))
            {
                DateTime parsed;
                if (DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd HH:mm:ss",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out parsed))
                {
                    return parsed;
                }
                if (DateTime.TryParse(text, out parsed))
                {
                    return parsed;
                }
            }
            return DateTime.Now;
        }

        private void ClosePopup()
        {
            _popupTimer.Stop();
            _popup = null;
            Invalidate();
        }

        private void ShowStatus(string message, bool isError)
        {
            _status = message;
            _statusIsError = isError;
            _statusTimer.Stop();
            _statusTimer.Start();
            Invalidate();
        }

        private static string Describe(Exception ex)
        {
            if (ex is KioskApiException)
            {
                return ex.Message;
            }
            if (ex is System.Net.Http.HttpRequestException)
            {
                return "network error (" + ex.Message + ")";
            }
            if (ex is TaskCanceledException)
            {
                return "timed out";
            }
            return ex.Message;
        }

        // ------------------------------------------------------------------
        // Service (unlocked) mode
        // ------------------------------------------------------------------
        private void BeginServiceUnlock()
        {
            if (_unlocked)
            {
                return;
            }
            if (_config.RequirePin && !string.IsNullOrEmpty(_config.SecretPin))
            {
                using (UnlockForm dialog = new UnlockForm(_config.SecretPin))
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK)
                    {
                        return;
                    }
                }
            }
            EnterServiceMode();
        }

        private void EnterServiceMode()
        {
            if (_unlocked)
            {
                return;
            }
            _unlocked = true;
            _popup = null;
            _popupTimer.Stop();
            _tapTimes.Clear();

            // Minimise the kiosk and give the technician a normal desktop back,
            // even when this EXE is the Windows shell (no explorer.exe running).
            WindowState = FormWindowState.Minimized;
            ShellManager.EnsureExplorerRunning();

            UnlockPanelForm panel = new UnlockPanelForm(this, _config);
            panel.FormClosed += delegate
            {
                if (_unlocked)
                {
                    Relock();
                }
            };
            _servicePanel = panel;
            panel.Show();
        }

        private void RegisterTap()
        {
            DateTime now = DateTime.UtcNow;
            _tapTimes.RemoveAll(delegate(DateTime tap)
            {
                return (now - tap).TotalMilliseconds > _config.SecretTapWindowMs;
            });
            _tapTimes.Add(now);
            if (_tapTimes.Count >= _config.SecretTapCount)
            {
                _tapTimes.Clear();
                BeginServiceUnlock();
            }
        }

        // ------------------------------------------------------------------
        // Input
        // ------------------------------------------------------------------
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hover = -1;
            if (_popup == null && !_offline && !_loading)
            {
                for (int i = 0; i < _tileRects.Count && i < _services.Count; i++)
                {
                    if (_tileRects[i].Contains(e.Location))
                    {
                        hover = i;
                        break;
                    }
                }
            }
            if (hover != _hoverIndex)
            {
                _hoverIndex = hover;
                Cursor = hover >= 0 || _popup != null ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverIndex != -1)
            {
                _hoverIndex = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            if (_popup != null)
            {
                if (_okRect.Contains(e.Location))
                {
                    ClosePopup();
                }
                return;
            }

            if (_offline)
            {
                if (_retryRect.Contains(e.Location))
                {
                    LoadServices(true);
                }
                return;
            }

            if (_secretRect.Contains(e.Location))
            {
                RegisterTap();
                return;
            }

            if (_busy || _loading)
            {
                return;
            }

            for (int i = 0; i < _tileRects.Count && i < _services.Count; i++)
            {
                if (_tileRects[i].Contains(e.Location))
                {
                    RequestTicket(_services[i]);
                    return;
                }
            }
        }

        // ------------------------------------------------------------------
        // Painting
        // ------------------------------------------------------------------
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // fully custom painted
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float w = ClientSize.Width;
            float h = ClientSize.Height;
            float u = Math.Max(0.55f, Math.Min(w / 1920f, h / 1080f));
            EnsureFonts(u);

            using (LinearGradientBrush background = new LinearGradientBrush(
                new Rectangle(0, 0, (int)w, (int)h),
                Color.FromArgb(13, 71, 161), Color.FromArgb(25, 118, 210),
                LinearGradientMode.ForwardDiagonal))
            {
                g.FillRectangle(background, 0, 0, w, h);
            }

            using (SolidBrush glow = new SolidBrush(Color.FromArgb(9, 255, 255, 255)))
            {
                g.FillEllipse(glow, w * 0.70f, -h * 0.38f, h * 0.95f, h * 0.95f);
                g.FillEllipse(glow, -w * 0.12f, h * 0.58f, h * 0.75f, h * 0.75f);
            }

            DrawHeader(g, w, h, u);
            DrawFooter(g, w, h, u);
            DrawCategories(g, w, h, u);

            if (_status != null)
            {
                DrawStatus(g, w, h, u);
            }
            if (_popup != null)
            {
                DrawPopup(g, w, h, u);
            }
            else if (_offline)
            {
                DrawOffline(g, w, h, u);
            }
        }

        /// <summary>
        /// Client logo on top, product title + "Take your ticket" underneath.
        /// The AlgoriSync branding lives in the footer (see DrawFooter).
        /// </summary>
        private void DrawHeader(Graphics g, float w, float h, float u)
        {
            float top = h * 0.045f;
            float logoHeight = Math.Min(170f * u, h * 0.15f);
            float logoWidth;
            if (_clientLogo != null)
            {
                logoWidth = logoHeight * (_clientLogo.Width / (float)_clientLogo.Height);
                float maxWidth = w * 0.72f;
                if (logoWidth > maxWidth)
                {
                    logoWidth = maxWidth;
                    logoHeight = _clientLogo.Height * (logoWidth / _clientLogo.Width);
                }
                _logoRect = new RectangleF((w - logoWidth) / 2f, top, logoWidth, logoHeight);
                g.DrawImage(_clientLogo, _logoRect);
            }
            else
            {
                logoWidth = Math.Min(360f * u, w * 0.5f);
                _logoRect = new RectangleF((w - logoWidth) / 2f, top, logoWidth, logoHeight);
            }

            float y = _logoRect.Bottom + 10f * u;
            y += DrawCentered(g, "Electronic Queue Management System", _fontTitle, Color.White, w / 2f, y, w * 0.94f) + 6f * u;
            y += DrawCentered(g, "Take your ticket", _fontSubtitle, Color.FromArgb(225, 255, 255, 255), w / 2f, y, w * 0.9f);

            _categoriesTop = y + 18f * u;
        }

        /// <summary>
        /// AlgoriSync logo + footer text at the bottom of the screen.  This is
        /// also the hidden service-mode tap target.
        /// </summary>
        private void DrawFooter(Graphics g, float w, float h, float u)
        {
            float logoHeight = Math.Min(80f * u, h * 0.09f);
            float logoWidth = 0f;
            if (_brandLogo != null)
            {
                logoWidth = logoHeight * (_brandLogo.Width / (float)_brandLogo.Height);
                float maxWidth = w * 0.22f;
                if (logoWidth > maxWidth)
                {
                    logoWidth = maxWidth;
                    logoHeight = _brandLogo.Height * (logoWidth / _brandLogo.Width);
                }
            }

            bool hasText = !string.IsNullOrEmpty(_config.FooterText) && _fontFooter != null;
            float textHeight = hasText ? _fontFooter.Height + 4f * u : 0f;
            float blockHeight = logoHeight + (logoWidth > 0f ? 4f * u : 0f) + textHeight;
            float top = h - blockHeight - 20f * u;

            float logoTop = top;
            if (_brandLogo != null)
            {
                _footerRect = new RectangleF((w - logoWidth) / 2f, logoTop, logoWidth, logoHeight);
                g.DrawImage(_brandLogo, _footerRect);
                logoTop += logoHeight + 4f * u;
            }
            else
            {
                _footerRect = new RectangleF(w / 2f - 120f * u, logoTop, 240f * u, logoHeight);
            }
            if (hasText)
            {
                DrawCentered(g, _config.FooterText, _fontFooter, Color.FromArgb(150, 255, 255, 255), w / 2f, logoTop, w);
            }

            _secretRect = RectangleF.Inflate(_footerRect, 60f * u, 26f * u);
            _categoriesBottom = top - 18f * u;
        }

        private void DrawCategories(Graphics g, float w, float h, float u)
        {
            _tileRects.Clear();
            float top = _categoriesTop;
            float bottomLimit = _categoriesBottom;
            if (bottomLimit <= top)
            {
                bottomLimit = h - 40f * u;
            }
            float available = bottomLimit - top;

            if (_loading && _services.Count == 0)
            {
                DrawCentered(g, "Loading categories...", _fontMessage, Color.FromArgb(220, 255, 255, 255),
                    w / 2f, top + available / 2f - _fontMessage.Height, w);
                return;
            }
            if (_services.Count == 0)
            {
                if (!_offline)
                {
                    DrawCentered(g, "No categories are available right now.", _fontMessage,
                        Color.FromArgb(230, 255, 255, 255), w / 2f, top + available / 2f - _fontMessage.Height, w);
                }
                return;
            }

            int count = _services.Count;
            int columns = count <= 3 ? count : (count == 4 ? 2 : 3);
            int rows = (int)Math.Ceiling(count / (float)columns);
            float gap = 20f * u;
            float maxWidth = w * 0.90f;

            // Buttons take the free area between header and footer: with one or two
            // categories they grow into big, easy-to-hit "take a ticket" buttons
            // instead of staying at their old fixed size.
            float tileWidth = Math.Min(560f * u, (maxWidth - (columns - 1) * gap) / columns);
            float tileHeight = Math.Min(320f * u, (available - (rows - 1) * gap) / rows);
            if (tileHeight < 110f * u)
            {
                tileHeight = 110f * u;
            }
            float gridWidth = columns * tileWidth + (columns - 1) * gap;
            float gridHeight = rows * tileHeight + (rows - 1) * gap;
            float startX = (w - gridWidth) / 2f;
            float startY = top + Math.Max(0f, (available - gridHeight) / 2f);

            for (int i = 0; i < count; i++)
            {
                int column = i % columns;
                int row = i / columns;
                RectangleF rect = new RectangleF(
                    startX + column * (tileWidth + gap),
                    startY + row * (tileHeight + gap),
                    tileWidth, tileHeight);
                _tileRects.Add(rect);
                DrawTile(g, rect, _services[i], i == _hoverIndex, _busy && _busyServiceId == _services[i].Id, u);
            }
        }

        private void DrawTile(Graphics g, RectangleF rect, ServiceDto service, bool hovered, bool busy, float u)
        {
            float radius = 22f * u;

            using (GraphicsPath shadow = RoundRect(new RectangleF(rect.X, rect.Y + 6f * u, rect.Width, rect.Height), radius))
            using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(60, 0, 0, 0)))
            {
                g.FillPath(shadowBrush, shadow);
            }

            using (GraphicsPath path = RoundRect(rect, radius))
            {
                Color top = hovered ? Color.FromArgb(255, 160, 30) : Color.FromArgb(255, 143, 0);
                Color bottom = hovered ? Color.FromArgb(255, 111, 0) : Color.FromArgb(240, 101, 0);
                using (LinearGradientBrush brush = new LinearGradientBrush(rect, top, bottom, LinearGradientMode.ForwardDiagonal))
                {
                    g.FillPath(brush, path);
                }
                if (busy || _offline)
                {
                    using (SolidBrush dim = new SolidBrush(Color.FromArgb(busy ? 110 : 90, 0, 0, 0)))
                    {
                        g.FillPath(dim, path);
                    }
                }
            }

            // The button shows the category name - never the serial prefix.
            string label = busy ? "..." : (string.IsNullOrEmpty(service.Label) ? service.Name : service.Label);
            label = (label ?? "").ToUpperInvariant();

            float maxWidth = rect.Width - 30f * u;
            float maxHeight = rect.Height - 28f * u;
            float startSize = Math.Min(60f * u, maxHeight * 0.55f);
            using (Font labelFont = FitTileFont(g, label, maxWidth, maxHeight, startSize))
            using (SolidBrush labelBrush = new SolidBrush(Color.White))
            using (StringFormat labelFormat = new StringFormat())
            {
                labelFormat.Alignment = StringAlignment.Center;
                labelFormat.LineAlignment = StringAlignment.Center;
                labelFormat.Trimming = StringTrimming.EllipsisWord;
                g.DrawString(label, labelFont, labelBrush,
                    new RectangleF(rect.X + 15f * u, rect.Y + 14f * u, maxWidth, maxHeight), labelFormat);
            }
        }

        /// <summary>
        /// Largest bold font that fits a category name inside its button,
        /// wrapping on word boundaries ("Blood Collection" stays on two lines).
        /// </summary>
        private static Font FitTileFont(Graphics g, string text, float maxWidth, float maxHeight, float startSize)
        {
            float size = Math.Max(12f, startSize);
            while (size > 11f)
            {
                Font probe = MakeFont(size, FontStyle.Bold);
                bool fits;
                using (StringFormat measureFormat = new StringFormat())
                {
                    measureFormat.Alignment = StringAlignment.Center;
                    SizeF measured = g.MeasureString(text, probe, new SizeF(maxWidth, maxHeight), measureFormat);
                    fits = measured.Height <= maxHeight && measured.Width <= maxWidth + 1f;
                }
                if (fits)
                {
                    return probe;
                }
                probe.Dispose();
                size -= 2f;
            }
            return MakeFont(11f, FontStyle.Bold);
        }

        private void DrawStatus(Graphics g, float w, float h, float u)
        {
            float boxWidth = Math.Min(w * 0.70f, 980f * u);
            float boxHeight = 46f * u;
            RectangleF box = new RectangleF((w - boxWidth) / 2f, h - 96f * u - boxHeight, boxWidth, boxHeight);
            using (GraphicsPath path = RoundRect(box, 10f * u))
            using (SolidBrush brush = new SolidBrush(_statusIsError ? Color.FromArgb(205, 44, 44) : Color.FromArgb(35, 35, 35)))
            {
                g.FillPath(brush, path);
            }
            using (Font font = new Font("Segoe UI", Math.Max(11f, 15f * u), FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush text = new SolidBrush(Color.White))
            using (StringFormat format = new StringFormat())
            {
                format.Alignment = StringAlignment.Center;
                format.LineAlignment = StringAlignment.Center;
                format.Trimming = StringTrimming.EllipsisCharacter;
                format.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(_status, font, text, RectangleF.Inflate(box, -12f * u, 0f), format);
            }
        }

        private void DrawOffline(Graphics g, float w, float h, float u)
        {
            float boxWidth = Math.Min(w * 0.72f, 1000f * u);
            float boxHeight = 96f * u;
            RectangleF box = new RectangleF((w - boxWidth) / 2f, h - 250f * u, boxWidth, boxHeight);
            using (GraphicsPath path = RoundRect(box, 14f * u))
            using (SolidBrush brush = new SolidBrush(Color.FromArgb(150, 0, 0, 0)))
            {
                g.FillPath(brush, path);
            }

            using (Font title = new Font("Segoe UI", Math.Max(12f, 18f * u), FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font detail = new Font("Segoe UI", Math.Max(10f, 13f * u), FontStyle.Regular, GraphicsUnit.Pixel))
            {
                float textWidth = box.Width - 180f * u;
                DrawCentered(g, "Server offline - kiosk will reconnect automatically", title,
                    Color.FromArgb(255, 205, 205), box.X + 20f * u + textWidth / 2f, box.Y + 16f * u, textWidth);
                DrawCentered(g, _offlineMessage + "  (" + _config.ServerUrl + ")", detail,
                    Color.FromArgb(230, 255, 255, 255), box.X + 20f * u + textWidth / 2f, box.Y + 48f * u, textWidth);

                _retryRect = new RectangleF(box.Right - 150f * u, box.Y + (box.Height - 48f * u) / 2f, 130f * u, 48f * u);
                using (GraphicsPath retryPath = RoundRect(_retryRect, 10f * u))
                using (SolidBrush retryBrush = new SolidBrush(Color.FromArgb(255, 111, 0)))
                {
                    g.FillPath(retryBrush, retryPath);
                }
                DrawCentered(g, "RETRY", title, Color.White, _retryRect.X + _retryRect.Width / 2f,
                    _retryRect.Y + (_retryRect.Height - title.Height) / 2f, _retryRect.Width);
            }
        }

        private void DrawPopup(Graphics g, float w, float h, float u)
        {
            using (SolidBrush dim = new SolidBrush(Color.FromArgb(180, 0, 0, 0)))
            {
                g.FillRectangle(dim, 0, 0, w, h);
            }

            float cardWidth = Math.Min(w * 0.46f, 580f * u);
            float cardHeight = Math.Min(h * 0.82f, 680f * u);
            RectangleF card = new RectangleF((w - cardWidth) / 2f, (h - cardHeight) / 2f, cardWidth, cardHeight);
            float radius = 26f * u;

            using (GraphicsPath shadow = RoundRect(new RectangleF(card.X, card.Y + 10f * u, card.Width, card.Height), radius))
            using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(80, 0, 0, 0)))
            {
                g.FillPath(shadowBrush, shadow);
            }
            using (GraphicsPath path = RoundRect(card, radius))
            using (SolidBrush white = new SolidBrush(Color.White))
            {
                g.FillPath(white, path);
            }

            float center = card.X + card.Width / 2f;
            float y = card.Y + 34f * u;

            float circle = 86f * u;
            RectangleF circleRect = new RectangleF(center - circle / 2f, y, circle, circle);
            using (LinearGradientBrush green = new LinearGradientBrush(circleRect,
                Color.FromArgb(76, 175, 80), Color.FromArgb(46, 125, 50), LinearGradientMode.ForwardDiagonal))
            {
                g.FillEllipse(green, circleRect);
            }
            using (Pen check = new Pen(Color.White, 7f * u))
            using (SolidBrush white = new SolidBrush(Color.White))
            {
                check.StartCap = LineCap.Round;
                check.EndCap = LineCap.Round;
                g.DrawLines(check, new PointF[]
                {
                    new PointF(circleRect.X + circle * 0.28f, circleRect.Y + circle * 0.52f),
                    new PointF(circleRect.X + circle * 0.44f, circleRect.Y + circle * 0.68f),
                    new PointF(circleRect.X + circle * 0.74f, circleRect.Y + circle * 0.34f)
                });
                y = circleRect.Bottom + 16f * u;
            }

            y += DrawCentered(g, "YOUR TICKET NUMBER", _fontPopupLabel, Color.FromArgb(110, 110, 110), center, y, card.Width - 30f * u);
            {
                float numberSize = Math.Min(96f * u, card.Height * 0.18f);
                Font numberFont = new Font("Segoe UI", numberSize, FontStyle.Bold, GraphicsUnit.Pixel);
                using (StringFormat measureFormat = new StringFormat())
                {
                    measureFormat.FormatFlags = StringFormatFlags.NoWrap;
                    SizeF measured = g.MeasureString(_popup.TicketNumber, numberFont, new SizeF(card.Width - 40f * u, 10000f), measureFormat);
                    while (measured.Width > card.Width - 40f * u && numberSize > 24f)
                    {
                        numberSize -= 4f;
                        numberFont.Dispose();
                        numberFont = new Font("Segoe UI", numberSize, FontStyle.Bold, GraphicsUnit.Pixel);
                        measured = g.MeasureString(_popup.TicketNumber, numberFont, new SizeF(card.Width - 40f * u, 10000f), measureFormat);
                    }
                }
                float numberHeight = DrawCentered(g, _popup.TicketNumber, numberFont, Color.FromArgb(25, 118, 210), center, y, card.Width - 30f * u);
                numberFont.Dispose();
                y += numberHeight + 4f * u;
            }

            y += DrawCentered(g, "PLEASE WAIT FOR YOUR TURN", _fontMessage, Color.FromArgb(46, 125, 50), center, y, card.Width - 30f * u) + 2f * u;
            y += DrawCentered(g, _popup.CreatedAt, _fontSmall, Color.FromArgb(120, 120, 120), center, y, card.Width - 30f * u) + 12f * u;

            using (Pen separator = new Pen(Color.FromArgb(220, 220, 220), 1f))
            {
                separator.DashStyle = DashStyle.Dash;
                g.DrawLine(separator, card.X + 30f * u, y, card.Right - 30f * u, y);
            }
            y += 12f * u;

            y += DrawCentered(g, "RATE YOUR VISIT", _fontPopupLabel, Color.FromArgb(110, 110, 110), center, y, card.Width - 30f * u) + 2f * u;

            float urlSize = Math.Max(10f, 15f * u);
            Font urlFont = new Font("Segoe UI", urlSize, FontStyle.Regular, GraphicsUnit.Pixel);
            try
            {
                while (urlSize > 8f && MeasureWidth(g, _popup.FeedbackUrl, urlFont) > card.Width - 40f * u)
                {
                    urlSize -= 0.5f;
                    urlFont.Dispose();
                    urlFont = new Font("Segoe UI", urlSize, FontStyle.Regular, GraphicsUnit.Pixel);
                }
                y += DrawCentered(g, _popup.FeedbackUrl, urlFont, Color.FromArgb(25, 118, 210), center, y, card.Width - 30f * u);
            }
            finally
            {
                urlFont.Dispose();
            }

            float buttonWidth = Math.Min(card.Width - 80f * u, 260f * u);
            float buttonHeight = 54f * u;
            _okRect = new RectangleF(center - buttonWidth / 2f, card.Bottom - buttonHeight - 26f * u, buttonWidth, buttonHeight);
            using (GraphicsPath buttonPath = RoundRect(_okRect, 10f * u))
            using (SolidBrush buttonBrush = new SolidBrush(Color.FromArgb(25, 118, 210)))
            {
                g.FillPath(buttonBrush, buttonPath);
            }
            using (Font buttonFont = new Font("Segoe UI", Math.Max(12f, 18f * u), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                DrawCentered(g, "OK", buttonFont, Color.White, center,
                    _okRect.Y + (_okRect.Height - buttonFont.Height) / 2f + 2f * u, _okRect.Width);
            }
        }

        // ------------------------------------------------------------------
        // Drawing helpers
        // ------------------------------------------------------------------
        private void EnsureFonts(float u)
        {
            if (Math.Abs(u - _fontScale) < 0.02f)
            {
                return;
            }
            DisposeFonts();
            _fontScale = u;
            _fontBrand = MakeFont(15f * u, FontStyle.Bold);
            _fontTitle = MakeFont(46f * u, FontStyle.Bold);
            _fontSubtitle = MakeFont(20f * u, FontStyle.Regular);
            _fontFooter = MakeFont(12f * u, FontStyle.Regular);
            _fontPopupLabel = MakeFont(13f * u, FontStyle.Bold);
            _fontMessage = MakeFont(20f * u, FontStyle.Bold);
            _fontSmall = MakeFont(14f * u, FontStyle.Regular);
        }

        private static Font MakeFont(float pixels, FontStyle style)
        {
            try
            {
                return new Font("Segoe UI", Math.Max(6f, pixels), style, GraphicsUnit.Pixel);
            }
            catch
            {
                return new Font(FontFamily.GenericSansSerif, Math.Max(6f, pixels), style, GraphicsUnit.Pixel);
            }
        }

        private void DisposeFonts()
        {
            Font[] fonts = { _fontBrand, _fontTitle, _fontSubtitle, _fontPrefix, _fontTileName, _fontFooter,
                             _fontLabel, _fontNumber, _fontMessage, _fontSmall, _fontButton, _fontStatus, _fontPopupLabel };
            foreach (Font font in fonts)
            {
                if (font != null)
                {
                    font.Dispose();
                }
            }
            _fontBrand = _fontTitle = _fontSubtitle = _fontPrefix = _fontTileName = _fontFooter =
                _fontLabel = _fontNumber = _fontMessage = _fontSmall = _fontButton = _fontStatus = _fontPopupLabel = null;
            _fontScale = -1f;
        }

        private static float DrawCentered(Graphics g, string text, Font font, Color color, float centerX, float y, float width)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0f;
            }
            using (SolidBrush brush = new SolidBrush(color))
            using (StringFormat format = new StringFormat())
            {
                format.Alignment = StringAlignment.Center;
                format.LineAlignment = StringAlignment.Near;
                format.FormatFlags = StringFormatFlags.NoWrap;
                SizeF size = g.MeasureString(text, font, new SizeF(width, 10000f), format);
                g.DrawString(text, font, brush, new RectangleF(centerX - width / 2f, y, width, size.Height + 2f), format);
                return size.Height;
            }
        }

        private static float MeasureWidth(Graphics g, string text, Font font)
        {
            using (StringFormat format = new StringFormat())
            {
                return g.MeasureString(text, font, new SizeF(100000f, 10000f), format).Width;
            }
        }

        private static GraphicsPath RoundRect(RectangleF rect, float radius)
        {
            float limit = Math.Min(rect.Width, rect.Height) / 2f;
            if (radius > limit)
            {
                radius = limit;
            }
            float diameter = radius * 2f;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(rect.X, rect.Y, diameter, diameter, 180f, 90f);
            path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270f, 90f);
            path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0f, 90f);
            path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90f, 90f);
            path.CloseFigure();
            return path;
        }
    }
}
