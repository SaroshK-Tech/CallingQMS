using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Drawing.Text;
using System.Globalization;
using System.Text;

namespace EqmsKiosk
{
    internal sealed class ReceiptData
    {
        public string TicketNumber;
        public string ServiceName;
        public DateTime When;
        public string FeedbackUrl;
    }

    /// <summary>
    /// Prints the ticket receipt with no dialog, no browser and no print spool
    /// confirmation.  Two engines are supported:
    ///
    ///  * <b>GDI</b>   - any Windows printer (inkjet, laser, PDF, label printer),
    ///                   rendered at a custom receipt paper size.
    ///  * <b>ESC/POS</b> - Epson/Bixolon/Star style thermal receipt printers, sent
    ///                   as raw bytes with a rasterised logo and an auto-cut.
    ///
    /// In <c>Auto</c> mode the printer driver name is inspected and ESC/POS is
    /// preferred for known thermal receipt drivers.
    ///
    /// Layout (each block can be switched off in service mode):
    ///   client logo  (100 % of the paper width)
    ///   time (left) ............ date (right)
    ///   TICKET NUMBER (big, centred)
    ///   please be patient and wait for your turn
    ///   AlgoriSync logo + footer text (footnote size)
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
            Print(config, data);
        }

        /// <summary>Renders the GDI receipt to a PNG (used by --diagnose).</summary>
        public static void SavePreview(KioskConfig config, ReceiptData data, string path)
        {
            int width = MmToUnits(config.PaperWidthMm);
            float height = MeasureGdiHeight(config, data, width);
            const int scale = 3;
            int pixelWidth = width * scale;
            int pixelHeight = Math.Max(1, (int)Math.Ceiling(height) * scale);

            using (Bitmap bitmap = new Bitmap(pixelWidth, pixelHeight))
            {
                bitmap.SetResolution(100, 100);
                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    graphics.ScaleTransform(scale, scale);
                    graphics.FillRectangle(Brushes.White, 0, 0, width, height);
                    DrawGdiReceipt(graphics, new RectangleF(0, 0, width, height), config, data);
                }
                bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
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

        /// <summary>Draws the receipt and returns the Y position after the last line.</summary>
        private static float DrawGdiReceipt(Graphics g, RectangleF area, KioskConfig config, ReceiptData data)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float left = area.X;
            float width = area.Width;
            float padding = Math.Max(4f, width * 0.025f);
            float contentWidth = width - padding * 2f;
            float center = left + width / 2f;
            float y = area.Y + 6f;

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
                    y += logoHeight + 8f;
                }

                // 2. Time on the left, date on the right, in a small font.
                if (config.PrintDateTime)
                {
                    using (Font small = FontOf(7.5f, FontStyle.Regular))
                    {
                        float rowHeight = small.GetHeight(g);
                        using (StringFormat leftFormat = new StringFormat())
                        using (StringFormat rightFormat = new StringFormat())
                        {
                            leftFormat.Alignment = StringAlignment.Near;
                            leftFormat.FormatFlags = StringFormatFlags.NoWrap;
                            rightFormat.Alignment = StringAlignment.Far;
                            rightFormat.FormatFlags = StringFormatFlags.NoWrap;
                            g.DrawString(FormatTime(data.When), small, Brushes.Black,
                                new RectangleF(left + padding, y, contentWidth, rowHeight), leftFormat);
                            g.DrawString(FormatDate(data.When), small, Brushes.Black,
                                new RectangleF(left + padding, y, contentWidth, rowHeight), rightFormat);
                        }
                        y += rowHeight + 6f;
                    }
                }

                // 3. Ticket number: full width, as tall as it needs to be.
                float baseWidth = MmToUnits(80);
                float numberPoints = Math.Max(18f, 46f * (width / baseWidth));
                using (StringFormat noWrap = new StringFormat())
                {
                    noWrap.Alignment = StringAlignment.Center;
                    noWrap.FormatFlags = StringFormatFlags.NoWrap;
                    while (numberPoints > 14f)
                    {
                        using (Font probe = FontOf(numberPoints, FontStyle.Bold))
                        {
                            SizeF measured = g.MeasureString(data.TicketNumber, probe, new SizeF(contentWidth, 5000f), noWrap);
                            if (measured.Width <= contentWidth)
                            {
                                break;
                            }
                        }
                        numberPoints -= 2f;
                    }
                    y += DrawText(g, data.TicketNumber, FontOf(numberPoints, FontStyle.Bold), center, y, contentWidth, noWrap) + 4f;
                }

                // 4. Please be patient and wait for your turn.
                if (config.PrintWaitMessage && !string.IsNullOrEmpty(config.WaitMessage))
                {
                    using (Font message = FontOf(8.5f, FontStyle.Bold))
                    {
                        SizeF size = g.MeasureString(config.WaitMessage, message, new SizeF(contentWidth, 5000f), wrapFormat);
                        g.DrawString(config.WaitMessage, message, Brushes.Black,
                            new RectangleF(left + padding, y, contentWidth, size.Height + 2f), wrapFormat);
                        y += size.Height + 6f;
                    }
                }

                // 5. Optional extra lines.
                if (config.PrintCategory && !string.IsNullOrEmpty(data.ServiceName))
                {
                    y += DrawText(g, data.ServiceName.ToUpperInvariant(), FontOf(8f, FontStyle.Regular),
                        center, y, contentWidth, centerFormat) + 4f;
                }
                if (config.PrintFeedback && !string.IsNullOrEmpty(data.FeedbackUrl))
                {
                    y += DrawText(g, "RATE YOUR VISIT", FontOf(7.5f, FontStyle.Bold), center, y, contentWidth, centerFormat);
                    y += DrawTextShrinking(g, data.FeedbackUrl, 6.5f, center, y, contentWidth, centerFormat) + 4f;
                }

                // 6. AlgoriSync footnote: small logo + small footer text.
                if (config.PrintFooter)
                {
                    y += 4f;
                    brandLogo = LoadImage(KioskConfig.LogoPath);
                    if (brandLogo != null)
                    {
                        float logoHeight = 30f;
                        float logoWidth = brandLogo.Width * (logoHeight / brandLogo.Height);
                        if (logoWidth > contentWidth)
                        {
                            logoWidth = contentWidth;
                            logoHeight = brandLogo.Height * (logoWidth / brandLogo.Width);
                        }
                        g.DrawImage(brandLogo, center - logoWidth / 2f, y, logoWidth, logoHeight);
                        y += logoHeight + 3f;
                    }
                    if (!string.IsNullOrEmpty(config.FooterText))
                    {
                        y += DrawText(g, config.FooterText, FontOf(6.5f, FontStyle.Regular),
                            center, y, contentWidth, centerFormat) + 2f;
                    }
                }

                y += 8f;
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

        /// <summary>Raw ESC/POS command stream for one ticket (used by --diagnose too).</summary>
        public static byte[] BuildEscPos(KioskConfig config, ReceiptData data)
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
                // Time left, date right, in the small printer font (font B).
                int narrowWidth = config.PaperWidthMm <= 58 ? 42 : 64;
                string time = FormatTime(data.When);
                string date = FormatDate(data.When);
                int gap = narrowWidth - time.Length - date.Length;
                if (gap < 1)
                {
                    gap = 1;
                }
                bytes.AddRange(new byte[] { 0x1B, 0x61, 0x00 });   // left
                bytes.AddRange(new byte[] { 0x1B, 0x4D, 0x01 });   // font B (small)
                bytes.AddRange(AsciiBytes(time + new string(' ', gap) + date + "\n"));
                bytes.AddRange(new byte[] { 0x1B, 0x4D, 0x00 });   // font A
                bytes.AddRange(new byte[] { 0x1B, 0x61, 0x01 });   // centre
                bytes.AddRange(AsciiBytes("\n"));
            }

            AppendDoubleSize(bytes, true);
            AppendBold(bytes, true);
            bytes.AddRange(AsciiBytes(data.TicketNumber + "\n"));
            AppendBold(bytes, false);
            AppendDoubleSize(bytes, false);
            bytes.AddRange(AsciiBytes("\n"));

            if (config.PrintWaitMessage && !string.IsNullOrEmpty(config.WaitMessage))
            {
                AppendBold(bytes, true);
                bytes.AddRange(AsciiBytes(WrapHard(config.WaitMessage, textWidth) + "\n"));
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
                if (!string.IsNullOrEmpty(config.FooterText))
                {
                    bytes.AddRange(new byte[] { 0x1B, 0x4D, 0x01 });   // font B (small)
                    bytes.AddRange(AsciiBytes(WrapHard(config.FooterText, textWidth + 12) + "\n"));
                    bytes.AddRange(new byte[] { 0x1B, 0x4D, 0x00 });   // font A
                }
            }

            bytes.AddRange(new byte[] { 0x1B, 0x64, 0x04 });    // feed 4 lines
            bytes.AddRange(new byte[] { 0x1D, 0x56, 0x42, 0x00 }); // full cut

            return bytes.ToArray();
        }

        private static void AppendBold(List<byte> bytes, bool bold)
        {
            bytes.AddRange(new byte[] { 0x1B, 0x45, (byte)(bold ? 1 : 0) });
        }

        private static void AppendDoubleSize(List<byte> bytes, bool big)
        {
            bytes.AddRange(new byte[] { 0x1D, 0x21, (byte)(big ? 0x11 : 0x00) });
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

                        int bytesPerRow = (width + 7) / 8;
                        List<byte> payload = new List<byte>(bytesPerRow * height);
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
                                payload.Add((byte)value);
                            }
                        }

                        byte[] command = new byte[8 + payload.Count];
                        command[0] = 0x1D; // GS v 0
                        command[1] = 0x76;
                        command[2] = 0x30;
                        command[3] = 0x00;
                        command[4] = (byte)(bytesPerRow & 0xFF);
                        command[5] = (byte)((bytesPerRow >> 8) & 0xFF);
                        command[6] = (byte)(height & 0xFF);
                        command[7] = (byte)((height >> 8) & 0xFF);
                        payload.CopyTo(command, 8);
                        return command;
                    }
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
