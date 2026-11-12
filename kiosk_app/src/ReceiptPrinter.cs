using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Drawing.Text;
using System.IO;
using System.Text;

namespace EqmsKiosk
{
    internal sealed class ReceiptData
    {
        public string TicketNumber;
        public string ServiceName;
        public string DateTimeText;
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
            data.DateTimeText = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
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

            float x = area.X + 12f;
            float width = area.Width - 24f;
            float center = area.X + area.Width / 2f;
            float y = area.Y + 14f;
            StringFormat centerFormat = new StringFormat();
            centerFormat.Alignment = StringAlignment.Center;
            centerFormat.LineAlignment = StringAlignment.Near;

            Image logo = null;
            if (config.PrintLogo && File.Exists(KioskConfig.LogoPath))
            {
                try
                {
                    logo = Image.FromFile(KioskConfig.LogoPath);
                }
                catch
                {
                    logo = null;
                }
            }

            using (Pen dashed = new Pen(Color.Black, 2f))
            using (Pen thick = new Pen(Color.Black, 4f))
            {
                dashed.DashStyle = DashStyle.Dash;

                if (logo != null)
                {
                    float logoHeight = 80f;
                    float logoWidth = logo.Width * (logoHeight / logo.Height);
                    if (logoWidth > width)
                    {
                        logoWidth = width;
                        logoHeight = logo.Height * (width / logo.Width);
                    }
                    g.DrawImage(logo, center - logoWidth / 2f, y, logoWidth, logoHeight);
                    y += logoHeight + 10f;
                }

                g.DrawLine(thick, x, y, x + width, y);
                y += 12f;

                y += DrawText(g, "ELECTRONIC QUEUE", FontOf(11f, FontStyle.Bold), center, y, width, centerFormat);
                y += DrawText(g, "MANAGEMENT SYSTEM", FontOf(11f, FontStyle.Bold), center, y, width, centerFormat);
                y += DrawText(g, "AlgoriSync", FontOf(9f, FontStyle.Bold), center, y, width, centerFormat) + 4f;

                g.DrawLine(dashed, x, y, x + width, y);
                y += 10f;

                y += DrawText(g, "YOUR TICKET NUMBER", FontOf(8f, FontStyle.Regular), center, y, width, centerFormat) + 2f;

                float numberSize = 30f;
                using (Font probe = FontOf(numberSize, FontStyle.Bold))
                using (StringFormat noWrap = new StringFormat())
                {
                    noWrap.Alignment = StringAlignment.Center;
                    noWrap.FormatFlags = StringFormatFlags.NoWrap;
                    SizeF measured = g.MeasureString(data.TicketNumber, probe, new SizeF(width, 1000f), noWrap);
                    while (measured.Width > width && numberSize > 12f)
                    {
                        numberSize -= 2f;
                        using (Font next = FontOf(numberSize, FontStyle.Bold))
                        {
                            measured = g.MeasureString(data.TicketNumber, next, new SizeF(width, 1000f), noWrap);
                        }
                    }
                }
                y += DrawText(g, data.TicketNumber, FontOf(numberSize, FontStyle.Bold), center, y, width, centerFormat) + 2f;

                g.DrawLine(dashed, x, y, x + width, y);
                y += 10f;

                y += DrawText(g, "PLEASE WAIT FOR YOUR TURN", FontOf(9f, FontStyle.Bold), center, y, width, centerFormat) + 2f;

                g.DrawLine(dashed, x, y, x + width, y);
                y += 10f;

                y += DrawText(g, data.DateTimeText, FontOf(8f, FontStyle.Regular), center, y, width, centerFormat);
                y += DrawText(g, "RATE YOUR VISIT", FontOf(8f, FontStyle.Bold), center, y, width, centerFormat) + 1f;
                y += DrawTextShrinking(g, data.FeedbackUrl, 7f, center, y, width, centerFormat) + 4f;
                y += DrawText(g, "Thank you for your patience", FontOf(7f, FontStyle.Regular), center, y, width, centerFormat) + 8f;

                if (logo != null)
                {
                    float logoHeight = 90f;
                    float logoWidth = logo.Width * (logoHeight / logo.Height);
                    if (logoWidth > width)
                    {
                        logoWidth = width;
                        logoHeight = logo.Height * (width / logo.Width);
                    }
                    g.DrawImage(logo, center - logoWidth / 2f, y, logoWidth, logoHeight);
                    y += logoHeight + 8f;
                }

                g.DrawLine(thick, x, y, x + width, y);
                y += 14f;
            }

            if (logo != null)
            {
                logo.Dispose();
            }
            centerFormat.Dispose();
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

            int textWidth = config.PaperWidthMm <= 58 ? 32 : 48;
            List<byte> bytes = new List<byte>();
            bytes.AddRange(new byte[] { 0x1B, 0x40 });          // ESC @ initialise
            bytes.AddRange(new byte[] { 0x1B, 0x61, 0x01 });    // centre

            if (config.PrintLogo)
            {
                byte[] logo = PackEscPosLogo(KioskConfig.LogoPath, 384);
                if (logo != null)
                {
                    bytes.AddRange(logo);
                    bytes.AddRange(AsciiBytes("\n"));
                }
            }

            bytes.AddRange(AsciiBytes(new string('=', textWidth) + "\n"));
            AppendBold(bytes, true);
            bytes.AddRange(AsciiBytes("ELECTRONIC QUEUE\n"));
            bytes.AddRange(AsciiBytes("MANAGEMENT SYSTEM\n"));
            AppendBold(bytes, false);
            bytes.AddRange(AsciiBytes("AlgoriSync\n"));
            bytes.AddRange(AsciiBytes(new string('-', textWidth) + "\n"));
            bytes.AddRange(AsciiBytes("YOUR TICKET NUMBER\n"));

            AppendDoubleSize(bytes, true);
            bytes.AddRange(AsciiBytes(data.TicketNumber + "\n"));
            AppendDoubleSize(bytes, false);

            bytes.AddRange(AsciiBytes(new string('-', textWidth) + "\n"));
            AppendBold(bytes, true);
            bytes.AddRange(AsciiBytes("PLEASE WAIT FOR YOUR TURN\n"));
            AppendBold(bytes, false);
            bytes.AddRange(AsciiBytes(new string('-', textWidth) + "\n"));
            bytes.AddRange(AsciiBytes(data.DateTimeText + "\n"));
            AppendBold(bytes, true);
            bytes.AddRange(AsciiBytes("RATE YOUR VISIT\n"));
            AppendBold(bytes, false);
            bytes.AddRange(AsciiBytes(WrapHard(data.FeedbackUrl, textWidth)));
            bytes.AddRange(AsciiBytes("\nThank you for your patience\n"));
            bytes.AddRange(AsciiBytes(new string('=', textWidth) + "\n"));

            bytes.AddRange(new byte[] { 0x1B, 0x64, 0x04 });    // feed 4 lines
            bytes.AddRange(new byte[] { 0x1D, 0x56, 0x42, 0x00 }); // full cut

            RawPrinterHelper.SendBytes(printer, bytes.ToArray());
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
            if (!File.Exists(path))
            {
                return null;
            }
            try
            {
                using (Image image = Image.FromFile(path))
                {
                    int width = Math.Min(maxWidthDots, image.Width);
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
