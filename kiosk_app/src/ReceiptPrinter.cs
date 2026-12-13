using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace EqmsKiosk
{
    internal sealed class ReceiptData
    {
        public string TicketNumber;
        public string ServiceName;
        public DateTime When;
        public string FeedbackUrl;
        /// <summary>Receipt-only QR code: DDMMYY + the day's 4-digit serial.</summary>
        public string QrPayload;
        /// <summary>QR PNG downloaded from the server, or null when unavailable.</summary>
        public byte[] QrPng;
    }

    /// <summary>
    /// Prints the ticket receipt with no dialog, no browser and no print spool
    /// confirmation.  Two engines are supported:
    ///
    ///  * <b>GDI</b>   - any Windows printer (inkjet, laser, PDF, label printer),
    ///                   rendered at a custom receipt paper size.
    ///  * <b>ESC/POS</b> - Epson/Bixolon/Star style thermal receipt printers, sent
    ///                   as raw bytes: the receipt is rendered to a bitmap and sent
    ///                   as a <c>GS v 0</c> raster image with an auto-cut.
    ///
    /// In <c>Auto</c> mode the printer driver name is inspected and ESC/POS is
    /// preferred for known thermal receipt drivers.
    ///
    /// Layout (each block can be switched off in service mode), then the whole
    /// receipt is rotated 180 degrees (upside down):
    ///   client logo  (100 % of the paper width)
    ///   DD-MMM-YYYY date (left) ............ time (right)
    ///   TICKET NUMBER (big, centred, size set by TicketNumberScale)
    ///   please be patient and wait for your turn
    ///   AlgoriSync logo (footnote size)
    /// </summary>
    internal static class ReceiptPrinter
    {
        private static readonly object PrintLock = new object();

        public static void Print(KioskConfig config, ReceiptData data)
        {
            lock (PrintLock)
            {
                bool preferEscPos = config.PrintMode.Equals("EscPos", StringComparison.OrdinalIgnoreCase) ||
                    (config.PrintMode.Equals("Auto", StringComparison.OrdinalIgnoreCase) && LooksLikeEscPos(config));

                Exception firstError = null;
                if (preferEscPos)
                {
                    try
                    {
                        PrintEscPos(config, data);
                        return;
                    }
                    catch (Exception ex)
                    {
                        firstError = ex;
                    }
                    try
                    {
                        PrintGdi(config, data);
                        return;
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException(
                            "Neither ESC/POS nor GDI printing worked. ESC/POS: " + firstError.Message + " | GDI: " + ex.Message, ex);
                    }
                }

                try
                {
                    PrintGdi(config, data);
                    return;
                }
                catch (Exception ex)
                {
                    firstError = ex;
                }
                try
                {
                    PrintEscPos(config, data);
                    return;
                }
                catch
                {
                    throw new InvalidOperationException("Printing failed: " + firstError.Message, firstError);
                }
            }
        }

        public static void PrintSample(KioskConfig config)
        {
            ReceiptData data = new ReceiptData();
            data.TicketNumber = "A001";
            data.ServiceName = "General";
            data.When = DateTime.Now;
            data.FeedbackUrl = config.ServerUrl + "/feedback/A001/";
            // The test receipt must show the same QR block as a real ticket, or a
            // missing download looks like "the QR is not implemented". The payload
            // still prints when the server is unreachable.
            data.QrPayload = data.When.ToString("ddMMyy", CultureInfo.InvariantCulture) + "0001";
            try
            {
                // A test print must not hang the settings window when the server
                // is offline, so this probe uses a short timeout.
                using (KioskApi api = new KioskApi(config.ServerUrl, TimeSpan.FromSeconds(5)))
                {
                    data.QrPng = api.GetQrPng(data.QrPayload);
                }
            }
            catch
            {
                data.QrPng = null;
            }
            Print(config, data);
        }

        /// <summary>
        /// Renders the receipt exactly as the ESC/POS engine prints it (rotated 180°)
        /// to a PNG (used by --diagnose).
        /// </summary>
        public static void SavePreview(KioskConfig config, ReceiptData data, string path)
        {
            int dotWidth = config.PaperWidthMm <= 58 ? 384 : 576;
            using (Bitmap bitmap = RenderReceiptBitmap(config, data, dotWidth))
            {
                bitmap.Save(path, ImageFormat.Png);
            }
        }

        // ------------------------------------------------------------------
        // Printer discovery
        // ------------------------------------------------------------------
        public static string ResolvePrinterName(KioskConfig config)
        {
            if (!string.IsNullOrEmpty(config.PrinterName))
            {
                return config.PrinterName;
            }
            try
            {
                PrinterSettings settings = new PrinterSettings();
                return settings.PrinterName;
            }
            catch
            {
                return "";
            }
        }

        private static bool LooksLikeEscPos(KioskConfig config)
        {
            try
            {
                string printer = ResolvePrinterName(config);
                if (string.IsNullOrEmpty(printer))
                {
                    return false;
                }
                string driver = GetDriverName(printer).ToLowerInvariant();
                string[] hints = { "tm-", "tm_", "receipt", "thermal", "pos-", "pos ", "esc/pos", "bixolon", "star ", "sewoo", "rongta", "xprinter" };
                foreach (string hint in hints)
                {
                    if (driver.Contains(hint))
                    {
                        return true;
                    }
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Driver name for a printer, read from the spooler registry.  Used to
        /// decide whether ESC/POS raw commands are safe for this device.
        /// </summary>
        private static string GetDriverName(string printerName)
        {
            try
            {
                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Print\Printers\" + printerName, false))
                {
                    if (key != null)
                    {
                        object driver = key.GetValue("Printer Driver");
                        if (driver != null)
                        {
                            return driver.ToString();
                        }
                        object name = key.GetValue("Name");
                        if (name != null)
                        {
                            return name.ToString();
                        }
                    }
                }
            }
            catch
            {
                // fall through to the printer name
            }
            return printerName;
        }

        // ------------------------------------------------------------------
        // Shared formatting
        // ------------------------------------------------------------------
        public static string FormatDate(DateTime when)
        {
            return when.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture);
        }

        public static string FormatTime(DateTime when)
        {
            return when.ToString("hh:mm:ss tt", CultureInfo.InvariantCulture);
        }

        private static Image LoadImage(string path)
        {
            // Trim the empty border so the logo fills the paper width.
            return ImageTools.LoadTrimmed(path, 238);
        }

        // ------------------------------------------------------------------
        // GDI engine
        // ------------------------------------------------------------------
        private static void PrintGdi(KioskConfig config, ReceiptData data)
        {
            using (PrintDocument document = new PrintDocument())
            {
                document.DocumentName = "EQMS Ticket " + data.TicketNumber;
                string printer = ResolvePrinterName(config);
                if (!string.IsNullOrEmpty(printer))
                {
                    document.PrinterSettings.PrinterName = printer;
                }
                if (!document.PrinterSettings.IsValid)
                {
                    throw new InvalidOperationException("Printer not found: \"" + printer + "\". Choose one in service mode.");
                }

                // Silent: no print dialog at all.
                document.PrintController = new StandardPrintController();
                document.OriginAtMargins = false;
                document.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);

                int widthUnits = MmToUnits(config.PaperWidthMm);
                float contentHeight = MeasureGdiHeight(config, data, widthUnits);
                int heightUnits = (int)Math.Ceiling(contentHeight) + MmToUnits(6);
                if (heightUnits < MmToUnits(80))
                {
                    heightUnits = MmToUnits(80);
                }
                document.DefaultPageSettings.PaperSize = new PaperSize("EQMS Receipt", widthUnits, heightUnits);

                bool painted = false;
                document.PrintPage += delegate(object sender, PrintPageEventArgs e)
                {
                    e.Graphics.FillRectangle(Brushes.White, e.PageBounds);
                    // Rotate the whole receipt 180 degrees (upside down).
                    e.Graphics.TranslateTransform(e.PageBounds.Width / 2f, e.PageBounds.Height / 2f);
                    e.Graphics.RotateTransform(180f);
                    e.Graphics.TranslateTransform(-e.PageBounds.Width / 2f, -e.PageBounds.Height / 2f);
                    DrawGdiReceipt(e.Graphics, new RectangleF(0, 0, e.PageBounds.Width, e.PageBounds.Height), config, data);
                    e.HasMorePages = false;
                    painted = true;
                };

                try
                {
                    document.Print();
                }
                catch (InvalidPrinterException)
                {
                    // Some drivers reject custom paper. Fall back to their default size.
                    if (document.PrinterSettings.PaperSizes.Count == 0)
                    {
                        throw;
                    }
                    document.DefaultPageSettings.PaperSize = document.PrinterSettings.PaperSizes[0];
                    document.Print();
                }

                if (!painted)
                {
                    throw new InvalidOperationException("The printer did not accept the receipt page.");
                }
            }
        }

        private static int MmToUnits(double mm)
        {
            return (int)Math.Round(mm / 25.4 * 100.0);
        }

        private static float MeasureGdiHeight(KioskConfig config, ReceiptData data, int widthUnits)
        {
            using (Bitmap bitmap = new Bitmap(widthUnits, MmToUnits(400)))
            {
                bitmap.SetResolution(100, 100);
                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    return DrawGdiReceipt(graphics, new RectangleF(0, 0, widthUnits, MmToUnits(400)), config, data);
                }
            }
        }

        /// <summary>
        /// Draws the receipt and returns the Y position after the last line.
        /// <paramref name="fontScale"/> enlarges every font so the same layout can be
        /// rendered into a receipt-dot bitmap (used by the ESC/POS raster path).
        /// </summary>
        private static float DrawGdiReceipt(Graphics g, RectangleF area, KioskConfig config, ReceiptData data, float fontScale = 1f)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float left = area.X;
            float width = area.Width;
            float padding = Math.Max(4f * fontScale, width * 0.025f);
            float contentWidth = width - padding * 2f;
            float center = left + width / 2f;
            float y = area.Y + 6f * fontScale;

            StringFormat centerFormat = new StringFormat();
            centerFormat.Alignment = StringAlignment.Center;
            centerFormat.LineAlignment = StringAlignment.Near;
            centerFormat.FormatFlags = StringFormatFlags.NoWrap;

            StringFormat wrapFormat = new StringFormat();
            wrapFormat.Alignment = StringAlignment.Center;
            wrapFormat.LineAlignment = StringAlignment.Near;

            Image clientLogo = null;
            Image brandLogo = null;
            try
            {
                // 1. Client logo across the full paper width.
                if (config.PrintLogo)
                {
                    clientLogo = LoadImage(config.ResolveClientLogoPath());
                }
                if (clientLogo != null)
                {
                    float logoWidth = width;
                    float logoHeight = clientLogo.Height * (logoWidth / clientLogo.Width);
                    float maxHeight = area.Height * 0.45f;
                    if (logoHeight > maxHeight)
                    {
                        logoHeight = maxHeight;
                        logoWidth = clientLogo.Width * (logoHeight / clientLogo.Height);
                    }
                    g.DrawImage(clientLogo, left + (width - logoWidth) / 2f, y, logoWidth, logoHeight);
                    y += logoHeight + 8f * fontScale;
                }

                // 2. Date on the left, time on the right, in one line, in a small font.
                if (config.PrintDateTime)
                {
                    float totalWidth = contentWidth - padding * 2f;
                    float dateWidth = totalWidth / 2f;
                    float timeWidth = totalWidth / 2f;

                    // Grow the row while both halves still fit, so it reads well on
                    // 58 mm and 80 mm paper without wrapping "PM" to the next line.
                    float rowPoints = 14f * fontScale;
                    while (rowPoints > 6f * fontScale)
                    {
                        using (Font probe = FontOf(rowPoints, FontStyle.Regular))
                        {
                            if (g.MeasureString(FormatDate(data.When), probe).Width <= dateWidth &&
                                g.MeasureString(FormatTime(data.When), probe).Width <= timeWidth)
                            {
                                break;
                            }
                        }
                        rowPoints -= 0.5f * fontScale;
                    }

                    using (Font small = FontOf(rowPoints, FontStyle.Regular))
                    {
                        float rowHeight = small.GetHeight(g);
                        // Draw date on the left side
                        g.DrawString(FormatDate(data.When), small, Brushes.Black,
                            new RectangleF(left + padding, y, dateWidth, rowHeight));
                        // Draw time on the right side, starting after date + padding
                        g.DrawString(FormatTime(data.When), small, Brushes.Black,
                            new RectangleF(left + padding + dateWidth, y, timeWidth, rowHeight));
                        y += rowHeight + 6f * fontScale;
                    }
                }

                // 3. Ticket number: full width of receipt, scales with TicketNumberScale setting.
                //    The ticket number always spans the full receipt width.
                float baseWidth = MmToUnits(80);
                float sizeScale = Math.Max(0.5f, config.TicketNumberScale / 100f);
                float numberPoints = Math.Max(18f, 46f * (width / baseWidth) * sizeScale);
                using (StringFormat noWrap = new StringFormat())
                {
                    noWrap.Alignment = StringAlignment.Center;
                    noWrap.FormatFlags = StringFormatFlags.NoWrap;
                    while (numberPoints > 14f)
                    {
                        using (Font probe = FontOf(numberPoints, FontStyle.Bold))
                        {
                            SizeF measured = g.MeasureString(data.TicketNumber, probe, new SizeF(width, 5000f), noWrap);
                            if (measured.Width <= width)
                            {
                                break;
                            }
                        }
                        numberPoints -= 2f;
                    }
                    y += DrawText(g, data.TicketNumber, FontOf(numberPoints, FontStyle.Bold), center, y, width, noWrap) + 4f * fontScale;
                }

                // 4. Receipt QR: DDMMYY + the day's 4-digit serial, rendered by
                //    the server and drawn in this shared layout so both engines
                //    print it.
                y += DrawQr(g, config, data, center, y, contentWidth, width, centerFormat, fontScale);

                // 5. Please be patient and wait for your turn.
                if (config.PrintWaitMessage && !string.IsNullOrEmpty(config.WaitMessage))
                {
                    using (Font message = FontOf(13f * fontScale, FontStyle.Bold))
                    {
                        SizeF size = g.MeasureString(config.WaitMessage, message, new SizeF(contentWidth, 5000f), wrapFormat);
                        g.DrawString(config.WaitMessage, message, Brushes.Black,
                            new RectangleF(left + padding, y, contentWidth, size.Height + 2f * fontScale), wrapFormat);
                        y += size.Height + 6f * fontScale;
                    }
                }

                // 5. Optional extra lines.
                if (config.PrintCategory && !string.IsNullOrEmpty(data.ServiceName))
                {
                    y += DrawText(g, data.ServiceName.ToUpperInvariant(), FontOf(11f * fontScale, FontStyle.Regular),
                        center, y, contentWidth, centerFormat) + 4f * fontScale;
                }
                if (config.PrintFeedback && !string.IsNullOrEmpty(data.FeedbackUrl))
                {
                    y += DrawText(g, "RATE YOUR VISIT", FontOf(10f * fontScale, FontStyle.Bold), center, y, contentWidth, centerFormat);
                    y += DrawTextShrinking(g, data.FeedbackUrl, 9f * fontScale, center, y, contentWidth, centerFormat) + 4f * fontScale;
                }

                // 6. AlgoriSync footnote: small logo only.
                if (config.PrintFooter)
                {
                    y += 4f * fontScale;
                    brandLogo = LoadImage(KioskConfig.LogoPath);
                    if (brandLogo != null)
                    {
                        // Sized by width (about a third of the paper), like the old
                        // text stream's 192-dot footer logo, so it stays readable.
                        float logoWidth = Math.Min(contentWidth, width * 0.33f);
                        float logoHeight = brandLogo.Height * (logoWidth / brandLogo.Width);
                        g.DrawImage(brandLogo, center - logoWidth / 2f, y, logoWidth, logoHeight);
                        y += logoHeight + 3f * fontScale;
                    }
                }

                y += 8f * fontScale;
            }
            finally
            {
                if (clientLogo != null)
                {
                    clientLogo.Dispose();
                }
                if (brandLogo != null)
                {
                    brandLogo.Dispose();
                }
                centerFormat.Dispose();
                wrapFormat.Dispose();
            }
            return y;
        }

        private static Font FontOf(float points, FontStyle style)
        {
            try
            {
                return new Font("Courier New", points, style, GraphicsUnit.Point);
            }
            catch
            {
                return new Font(FontFamily.GenericMonospace, points, style, GraphicsUnit.Point);
            }
        }

        /// <summary>
        /// Draws the server-rendered QR and its numeric code, centred.  Returns the
        /// height used.  A failed download never stops the receipt: the numeric
        /// code still prints because the feedback terminal accepts it typed in.
        /// </summary>
        private static float DrawQr(Graphics g, KioskConfig config, ReceiptData data,
            float center, float y, float contentWidth, float width,
            StringFormat centerFormat, float fontScale)
        {
            if (!config.PrintQr)
            {
                return 0f;
            }

            float start = y;
            if (data.QrPng != null && data.QrPng.Length > 0)
            {
                try
                {
                    using (MemoryStream stream = new MemoryStream(data.QrPng))
                    using (Image qr = Image.FromStream(stream))
                    {
                        float size = Math.Min(contentWidth, width * 0.42f);
                        g.DrawImage(qr, center - size / 2f, y, size, size);
                        y += size + 3f * fontScale;
                    }
                }
                catch
                {
                    // Corrupt download: keep whatever space the code below uses.
                    y = start;
                }
            }

            if (!string.IsNullOrEmpty(data.QrPayload))
            {
                y += DrawText(g, data.QrPayload, FontOf(11f * fontScale, FontStyle.Bold),
                    center, y, contentWidth, centerFormat) + 4f * fontScale;
            }
            return y - start;
        }

        private static float DrawText(Graphics g, string text, Font font, float center, float y, float width, StringFormat format)
        {
            using (font)
            {
                SizeF size = g.MeasureString(text, font, new SizeF(width, 2000f), format);
                g.DrawString(text, font, Brushes.Black, new RectangleF(center - width / 2f, y, width, size.Height + 2f), format);
                return size.Height;
            }
        }

        private static float DrawTextShrinking(Graphics g, string text, float startPoints, float center, float y, float width, StringFormat format)
        {
            float points = startPoints;
            SizeF measured;
            using (StringFormat noWrap = new StringFormat())
            {
                noWrap.Alignment = StringAlignment.Center;
                noWrap.FormatFlags = StringFormatFlags.NoWrap;
                using (Font probe = FontOf(points, FontStyle.Regular))
                {
                    measured = g.MeasureString(text, probe, new SizeF(width, 2000f), noWrap);
                }
                while (measured.Width > width && points > 4.5f)
                {
                    points -= 0.5f;
                    using (Font probe = FontOf(points, FontStyle.Regular))
                    {
                        measured = g.MeasureString(text, probe, new SizeF(width, 2000f), noWrap);
                    }
                }
            }
            return DrawText(g, text, FontOf(points, FontStyle.Regular), center, y, width, format);
        }

        // ------------------------------------------------------------------
        // ESC/POS engine
        // ------------------------------------------------------------------
        private static void PrintEscPos(KioskConfig config, ReceiptData data)
        {
            string printer = ResolvePrinterName(config);
            if (string.IsNullOrEmpty(printer))
            {
                throw new InvalidOperationException("No printer selected.");
            }

            RawPrinterHelper.SendBytes(printer, BuildEscPos(config, data));
        }

        private static string WrapWords(string text, int maxWidth)
        {
            if (string.IsNullOrEmpty(text) || maxWidth <= 0)
                return text;

            var lines = new List<string>();
            foreach (var paragraph in text.Replace("\r\n", "\n").Split('\n'))
            {
                var words = paragraph.Split(' ');
                var currentLine = "";

                foreach (var word in words)
                {
                    if (currentLine.Length == 0)
                    {
                        currentLine = word;
                    }
                    else if (currentLine.Length + 1 + word.Length <= maxWidth)
                    {
                        currentLine += " " + word;
                    }
                    else
                    {
                        lines.Add(currentLine);
                        currentLine = word;
                    }
                }

                lines.Add(currentLine);
            }

            return string.Join("\n", lines);
        }

        /// <summary>Raw ESC/POS command stream for one ticket (used by --diagnose too).</summary>
        public static byte[] BuildEscPos(KioskConfig config, ReceiptData data)
        {
            int dotsPerLine = config.PaperWidthMm <= 58 ? 384 : 576;

            try
            {
                byte[] raster = BuildRasterReceipt(config, data, dotsPerLine);
                if (raster != null)
                {
                    List<byte> bytes = new List<byte>();
                    bytes.AddRange(new byte[] { 0x1B, 0x40 });          // ESC @ initialise
                    bytes.AddRange(new byte[] { 0x1B, 0x55, 0x00 });    // ESC U 0: bidirectional (fast)
                    bytes.AddRange(raster);
                    bytes.AddRange(AsciiBytes("\n"));
                    bytes.AddRange(new byte[] { 0x1B, 0x64, 0x04 });     // feed 4 lines
                    bytes.AddRange(new byte[] { 0x1D, 0x56, 0x42, 0x00 }); // full cut
                    return bytes.ToArray();
                }
            }
            catch
            {
                // fall through to the plain-text stream below
            }

            return BuildEscPosText(config, data);
        }

        /// <summary>
        /// Renders the receipt with the GDI layout into a receipt-dot bitmap and rotates
        /// it 180° in software. Software rotation keeps text and logos consistent - the
        /// printer's own upside-down mode rotates raster images but leaves characters
        /// upright on many clones. The caller disposes the bitmap.
        /// </summary>
        private static Bitmap RenderReceiptBitmap(KioskConfig config, ReceiptData data, int dotWidth)
        {
            // The layout works in 100-per-inch units, fonts in points at 96 dpi:
            // scale them so the printed slip keeps the same proportions on the paper.
            float unitsWidth = MmToUnits(config.PaperWidthMm);
            float fontScale = (dotWidth / unitsWidth) * (100f / 96f);
            int maxHeight = Math.Max(dotWidth * 4, 2048);

            using (Bitmap canvas = new Bitmap(dotWidth, maxHeight))
            {
                // 96 dpi keeps the fontScale maths exact regardless of Windows scaling.
                canvas.SetResolution(96f, 96f);
                float contentHeight;
                using (Graphics g = Graphics.FromImage(canvas))
                {
                    g.Clear(Color.White);
                    contentHeight = DrawGdiReceipt(
                        g, new RectangleF(0, 0, dotWidth, maxHeight), config, data, fontScale);
                }

                int height = (int)Math.Ceiling(contentHeight) + 4;
                if (height < 1)
                {
                    height = 1;
                }
                if (height > maxHeight)
                {
                    height = maxHeight;
                }

                Bitmap page = new Bitmap(dotWidth, height);
                try
                {
                    page.SetResolution(96f, 96f);
                    using (Graphics pageGraphics = Graphics.FromImage(page))
                    {
                        pageGraphics.Clear(Color.White);
                        pageGraphics.DrawImage(canvas,
                            new Rectangle(0, 0, dotWidth, height),
                            0, 0, dotWidth, height, GraphicsUnit.Pixel);
                    }

                    page.RotateFlip(RotateFlipType.Rotate180FlipNone);
                    return page;
                }
                catch
                {
                    page.Dispose();
                    throw;
                }
            }
        }

        /// <summary>Renders the receipt and returns the ESC/POS raster commands.</summary>
        private static byte[] BuildRasterReceipt(KioskConfig config, ReceiptData data, int dotsPerLine)
        {
            using (Bitmap page = RenderReceiptBitmap(config, data, dotsPerLine))
            {
                List<byte> raster = new List<byte>();
                AppendEscPosRaster(raster, page);
                return raster.ToArray();
            }
        }

        /// <summary>Rows per <c>GS v 0</c> block. Small blocks start printing sooner.</summary>
        private const int RasterBandRows = 64;

        /// <summary>
        /// Blank rows at least this tall (1.5 mm) between receipt blocks are printed
        /// as a paper feed instead: feeding is much faster than sending and printing
        /// blank dot lines, which is what makes a full-width 80 mm ticket feel slow
        /// on a thermal printer.
        /// </summary>
        private const int RasterFeedRows = 12;

        /// <summary>
        /// Appends the receipt bitmap as ESC/POS raster data: blank gaps become paper
        /// feeds, the rest is sent in short <c>GS v 0</c> bands so the printer starts
        /// before the whole image has arrived.
        /// </summary>
        private static void AppendEscPosRaster(List<byte> bytes, Bitmap bitmap)
        {
            int bytesPerRow;
            byte[] rows = PackRasterRows(bitmap, out bytesPerRow);
            int height = rows.Length / bytesPerRow;
            bool[] blank = new bool[height];
            for (int row = 0; row < height; row++)
            {
                blank[row] = RowIsBlank(rows, row, bytesPerRow);
            }

            int index = 0;
            while (index < height)
            {
                int gap = blank[index] ? BlankRows(blank, index) : 0;
                if (gap >= RasterFeedRows)
                {
                    FeedDots(bytes, gap);
                    index += gap;
                    continue;
                }

                int start = index;
                int end = index;
                while (end < height && end - start < RasterBandRows)
                {
                    if (blank[end] && BlankRows(blank, end) >= RasterFeedRows)
                    {
                        break;
                    }
                    end++;
                }
                if (end <= start)
                {
                    break;
                }

                WriteRasterBand(bytes, rows, bytesPerRow, start, end - start);
                index = end;
            }
        }

        /// <summary>Packs the bitmap into 1-bit rows (1 = black).</summary>
        private static byte[] PackRasterRows(Bitmap bitmap, out int bytesPerRow)
        {
            int width = bitmap.Width;
            int height = bitmap.Height;
            bytesPerRow = (width + 7) / 8;
            byte[] rows = new byte[bytesPerRow * height];

            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = Math.Abs(data.Stride);
                byte[] pixels = new byte[stride * height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);

                for (int row = 0; row < height; row++)
                {
                    int sourceRow = data.Stride < 0 ? (height - 1 - row) : row;
                    int rowStart = sourceRow * stride;
                    int target = row * bytesPerRow;
                    for (int block = 0; block < bytesPerRow; block++)
                    {
                        int value = 0;
                        for (int bit = 0; bit < 8; bit++)
                        {
                            int px = block * 8 + bit;
                            if (px >= width)
                            {
                                continue;
                            }
                            int offset = rowStart + px * 4;
                            int luminance = (pixels[offset + 2] * 299 + pixels[offset + 1] * 587 + pixels[offset] * 114) / 1000;
                            if (luminance < 160)
                            {
                                value |= 1 << (7 - bit);
                            }
                        }
                        rows[target + block] = (byte)value;
                    }
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            return rows;
        }

        private static bool RowIsBlank(byte[] rows, int row, int bytesPerRow)
        {
            int offset = row * bytesPerRow;
            for (int i = 0; i < bytesPerRow; i++)
            {
                if (rows[offset + i] != 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static int BlankRows(bool[] blank, int start)
        {
            int count = 0;
            while (start + count < blank.Length && blank[start + count])
            {
                count++;
            }
            return count;
        }

        /// <summary><c>ESC J n</c> - print and feed n dot lines (no ink).</summary>
        private static void FeedDots(List<byte> bytes, int dots)
        {
            while (dots > 0)
            {
                int chunk = Math.Min(255, dots);
                bytes.Add(0x1B);
                bytes.Add(0x4A);
                bytes.Add((byte)chunk);
                dots -= chunk;
            }
        }

        /// <summary>One <c>GS v 0</c> block for <paramref name="rowCount"/> rows.</summary>
        private static void WriteRasterBand(List<byte> bytes, byte[] rows, int bytesPerRow,
            int startRow, int rowCount)
        {
            bytes.Add(0x1D); // GS v 0
            bytes.Add(0x76);
            bytes.Add(0x30);
            bytes.Add(0x00);
            bytes.Add((byte)(bytesPerRow & 0xFF));
            bytes.Add((byte)((bytesPerRow >> 8) & 0xFF));
            bytes.Add((byte)(rowCount & 0xFF));
            bytes.Add((byte)((rowCount >> 8) & 0xFF));

            byte[] band = new byte[rowCount * bytesPerRow];
            Array.Copy(rows, startRow * bytesPerRow, band, 0, band.Length);
            bytes.AddRange(band);
        }

        /// <summary>
        /// Plain text ESC/POS stream, used only when the raster receipt cannot be
        /// rendered.  Printed in normal orientation (the raster path handles rotation).
        /// </summary>
        private static byte[] BuildEscPosText(KioskConfig config, ReceiptData data)
        {
            int textWidth = config.PaperWidthMm <= 58 ? 32 : 48;
            int dotsPerLine = config.PaperWidthMm <= 58 ? 384 : 576;
            List<byte> bytes = new List<byte>();
            bytes.AddRange(new byte[] { 0x1B, 0x40 });          // ESC @ initialise
            bytes.AddRange(new byte[] { 0x1B, 0x61, 0x01 });    // centre

            if (config.PrintLogo)
            {
                byte[] logo = PackEscPosLogo(config.ResolveClientLogoPath(), dotsPerLine);
                if (logo != null)
                {
                    bytes.AddRange(logo);
                    bytes.AddRange(AsciiBytes("\n"));
                }
            }

            if (config.PrintDateTime)
            {
                // Date left, time right, in one line, in the small printer font (font B).
                int narrowWidth = config.PaperWidthMm <= 58 ? 42 : 64;
                string date = FormatDate(data.When);
                string time = FormatTime(data.When);
                // Use fixed positioning: date takes first half, time takes second half
                int dateChars = (narrowWidth / 2) - 1;
                int timeChars = narrowWidth - dateChars;
                string datePortion = date.Length > dateChars ? date.Substring(0, dateChars) : date.PadRight(dateChars);
                string timePortion = time.Length > timeChars ? time.Substring(0, timeChars) : time.PadRight(timeChars);
                // Ensure we don't exceed narrowWidth
                int actualChars = Math.Min(narrowWidth, dateChars + timeChars);
                bytes.AddRange(new byte[] { 0x1B, 0x61, 0x00 });   // left
                bytes.AddRange(new byte[] { 0x1B, 0x4D, 0x01 });   // font B (small)
                bytes.AddRange(AsciiBytes(date.PadRight(dateChars) + new string(' ', Math.Max(0, narrowWidth - dateChars - timeChars)) + time.PadRight(timeChars)));
                // Trim to exact narrowWidth by taking only first actualChars
                string trimmed = (new string(' ', Math.Max(0, narrowWidth))).Substring(0, actualChars);
                bytes.AddRange(AsciiBytes(trimmed + "\n"));
                bytes.AddRange(new byte[] { 0x1B, 0x61, 0x01 });   // centre
                //bytes.AddRange(AsciiBytes("\n"));
            }

            AppendSize(bytes, TicketNumberMagnification(config));
            AppendBold(bytes, true);
            bytes.AddRange(AsciiBytes(data.TicketNumber + "\n"));
            AppendBold(bytes, false);
            AppendSize(bytes, 1);
            bytes.AddRange(AsciiBytes("\n"));

            // The text engine is the fallback when the layout cannot be
            // rasterised, so it must still carry the QR (this is the stream that
            // used to drop it entirely).
            if (config.PrintQr)
            {
                if (data.QrPng != null && data.QrPng.Length > 0)
                {
                    byte[] qr = PackEscPosImage(data.QrPng, dotsPerLine);
                    if (qr != null)
                    {
                        bytes.AddRange(qr);
                        bytes.AddRange(AsciiBytes("\n"));
                    }
                }
                if (!string.IsNullOrEmpty(data.QrPayload))
                {
                    bytes.AddRange(AsciiBytes(data.QrPayload + "\n"));
                }
            }

            // if (config.PrintWaitMessage && !string.IsNullOrEmpty(config.WaitMessage))
            // {
            //     AppendBold(bytes, true);
            //     bytes.AddRange(AsciiBytes(WrapHard(config.WaitMessage, textWidth)));
            //     AppendBold(bytes, false);
            // }

            if (config.PrintWaitMessage && !string.IsNullOrEmpty(config.WaitMessage))
            {
                AppendBold(bytes, true);
                int boldWidth = Math.Max(1, textWidth - 2); // Adjust for wider bold characters
                bytes.AddRange(AsciiBytes(WrapWords(config.WaitMessage, boldWidth)));
                AppendBold(bytes, false);
            }

            if (config.PrintCategory && !string.IsNullOrEmpty(data.ServiceName))
            {
                bytes.AddRange(AsciiBytes(data.ServiceName.ToUpperInvariant() + "\n"));
            }

            if (config.PrintFeedback && !string.IsNullOrEmpty(data.FeedbackUrl))
            {
                bytes.AddRange(AsciiBytes("\n"));
                AppendBold(bytes, true);
                bytes.AddRange(AsciiBytes("RATE YOUR VISIT\n"));
                AppendBold(bytes, false);
                bytes.AddRange(AsciiBytes(WrapHard(data.FeedbackUrl, textWidth)));
                bytes.AddRange(AsciiBytes("\n"));
            }

            if (config.PrintFooter)
            {
                bytes.AddRange(AsciiBytes("\n"));
                byte[] brand = PackEscPosLogo(KioskConfig.LogoPath, Math.Min(dotsPerLine, 192));
                if (brand != null)
                {
                    bytes.AddRange(brand);
                    bytes.AddRange(AsciiBytes("\n"));
                }
            }

            bytes.AddRange(new byte[] { 0x1B, 0x64, 0x04 });    // feed 4 lines
            bytes.AddRange(new byte[] { 0x1D, 0x56, 0x42, 0x00 }); // full cut

            return bytes.ToArray();
        }

        /// <summary>
        /// ESC/POS character magnification for the ticket number, derived from
        /// <c>TicketNumberScale</c> (100 % = double size, 50 % = normal, up to
        /// 8x on printers that support it).
        /// </summary>
        private static int TicketNumberMagnification(KioskConfig config)
        {
            int magnification = (int)Math.Round(config.TicketNumberScale / 50.0);
            if (magnification < 1)
            {
                magnification = 1;
            }
            if (magnification > 8)
            {
                magnification = 8;
            }
            return magnification;
        }

        private static void AppendBold(List<byte> bytes, bool bold)
        {
            bytes.AddRange(new byte[] { 0x1B, 0x45, (byte)(bold ? 1 : 0) });
        }

        /// <summary>GS ! n: width and height magnification, 1x (n=0x00) to 8x.</summary>
        private static void AppendSize(List<byte> bytes, int magnification)
        {
            int mag = magnification;
            if (mag < 1)
            {
                mag = 1;
            }
            if (mag > 8)
            {
                mag = 8;
            }
            int value = ((mag - 1) << 4) | (mag - 1);
            bytes.AddRange(new byte[] { 0x1D, 0x21, (byte)value });
        }

        private static byte[] AsciiBytes(string text)
        {
            char[] chars = new char[text.Length];
            for (int i = 0; i < text.Length; i++)
            {
                chars[i] = text[i] <= 127 ? text[i] : '?';
            }
            return Encoding.ASCII.GetBytes(chars);
        }

        private static string WrapHard(string text, int width)
        {
            if (string.IsNullOrEmpty(text) || width <= 0)
            {
                return text ?? "";
            }
            if (text.Length <= width)
            {
                return text;
            }
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < text.Length; i += width)
            {
                if (i > 0)
                {
                    builder.Append('\n');
                }
                builder.Append(text.Substring(i, Math.Min(width, text.Length - i)));
            }
            return builder.ToString();
        }

        private static byte[] PackEscPosLogo(string path, int maxWidthDots)
        {
            try
            {
                // Trim the empty border, then scale to the full printable width.
                using (Image image = ImageTools.LoadTrimmed(path, 238))
                {
                    if (image == null)
                    {
                        return null;
                    }
                    int width = Math.Max(1, maxWidthDots);
                    int height = Math.Max(1, (int)Math.Round(image.Height * (width / (double)image.Width)));
                    using (Bitmap bitmap = new Bitmap(width, height))
                    {
                        using (Graphics graphics = Graphics.FromImage(bitmap))
                        {
                            graphics.Clear(Color.White);
                            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            graphics.DrawImage(image, 0, 0, width, height);
                        }

                        return PackEscPosBitmap(bitmap);
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Wraps a QR PNG in one <c>GS v 0</c> block, centred on the paper. The
        /// image is never enlarged (upscaling blurs the modules); very wide images
        /// are shrunk with nearest-neighbour sampling.
        /// </summary>
        private static byte[] PackEscPosImage(byte[] imageBytes, int dotsPerLine)
        {
            try
            {
                using (MemoryStream stream = new MemoryStream(imageBytes))
                using (Image source = Image.FromStream(stream))
                {
                    int paperWidth = Math.Max(1, dotsPerLine);
                    int width = Math.Min(Math.Max(1, source.Width), paperWidth);
                    int height = Math.Max(1, (int)Math.Round(source.Height * (width / (double)source.Width)));
                    using (Bitmap bitmap = new Bitmap(paperWidth, height))
                    {
                        using (Graphics graphics = Graphics.FromImage(bitmap))
                        {
                            graphics.Clear(Color.White);
                            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                            graphics.PixelOffsetMode = PixelOffsetMode.Half;
                            graphics.DrawImage(source, (paperWidth - width) / 2, 0, width, height);
                        }

                        return PackEscPosBitmap(bitmap);
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary><c>GS v 0</c> raster command for a bitmap (1 bit per dot, 1 = black).</summary>
        private static byte[] PackEscPosBitmap(Bitmap bitmap)
        {
            int width = bitmap.Width;
            int height = bitmap.Height;
            int bytesPerRow = (width + 7) / 8;
            List<byte> command = new List<byte>(8 + bytesPerRow * height);
            command.Add(0x1D); // GS v 0
            command.Add(0x76);
            command.Add(0x30);
            command.Add(0x00);
            command.Add((byte)(bytesPerRow & 0xFF));
            command.Add((byte)((bytesPerRow >> 8) & 0xFF));
            command.Add((byte)(height & 0xFF));
            command.Add((byte)((height >> 8) & 0xFF));
            for (int row = 0; row < height; row++)
            {
                for (int block = 0; block < bytesPerRow; block++)
                {
                    int value = 0;
                    for (int bit = 0; bit < 8; bit++)
                    {
                        int px = block * 8 + bit;
                        if (px >= width)
                        {
                            continue;
                        }
                        Color color = bitmap.GetPixel(px, row);
                        int luminance = (color.R * 299 + color.G * 587 + color.B * 114) / 1000;
                        if (luminance < 160)
                        {
                            value |= 1 << (7 - bit);
                        }
                    }
                    command.Add((byte)value);
                }
            }
            return command.ToArray();
        }
    }
}
