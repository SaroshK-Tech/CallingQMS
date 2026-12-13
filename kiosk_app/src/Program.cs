using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace EqmsKiosk
{
    internal static class Program
    {
        private const string MutexName = "EQMSKioskDispenser";

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            DpiAwareness.Enable();
            PowerGuard.KeepDisplayOn();

            KioskConfig config = KioskConfig.Load();

            string serverArgument = GetArgument(args, "server");
            if (!string.IsNullOrEmpty(serverArgument))
            {
                config.ServerUrl = KioskConfig.NormalizeServerUrl(serverArgument);
                TrySave(config);
            }

            string paperArgument = GetArgument(args, "paper");
            if (!string.IsNullOrEmpty(paperArgument))
            {
                int paperWidth = ParsePaperWidth(paperArgument);
                if (paperWidth < 0)
                {
                    MessageBox.Show("Unknown paper width \"" + paperArgument + "\"." + Environment.NewLine +
                        "Use --paper 58 or --paper 80 (millimetres).", "EQMS Kiosk",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                config.PaperWidthMm = paperWidth;
                TrySave(config);

                // "EQMS-Kiosk.exe --paper 58" on its own just switches the roll size.
                bool onlyPaper = args.Length <= 2 &&
                    !HasFlag(args, "config") && !HasFlag(args, "print-test") &&
                    !HasFlag(args, "diagnose") && !HasFlag(args, "install-shell") &&
                    !HasFlag(args, "restore-shell");
                if (onlyPaper)
                {
                    MessageBox.Show("Receipt paper width set to " + paperWidth + " mm." + Environment.NewLine +
                        "Tickets will print on " + (paperWidth == 58 ? "58 mm" : "80 mm") + " rolls.",
                        "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
            }

            if (HasFlag(args, "install-shell"))
            {
                RunInstallShell();
                return;
            }
            if (HasFlag(args, "restore-shell"))
            {
                RunRestoreShell();
                return;
            }
            if (HasFlag(args, "print-test"))
            {
                RunPrintTest(config);
                return;
            }
            if (HasFlag(args, "diagnose"))
            {
                RunDiagnose(config);
                return;
            }

            bool firstRun = !File.Exists(KioskConfig.ConfigPath) || string.IsNullOrEmpty(config.ServerUrl);
            if (HasFlag(args, "config") || firstRun)
            {
                using (SettingsForm settings = new SettingsForm(config))
                {
                    if (settings.ShowDialog() != DialogResult.OK)
                    {
                        return;
                    }
                }
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("EQMS kiosk is already running." + Environment.NewLine +
                        "Use the secret tap code to open service mode.", "EQMS Kiosk",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    HandleCrash(e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    HandleCrash(e.ExceptionObject as Exception);
                };

                Application.Run(new KioskForm(config));
            }
        }

        private static void RunInstallShell()
        {
            if (!ShellManager.IsAdministrator())
            {
                if (!ShellManager.RelaunchElevated("--install-shell"))
                {
                    MessageBox.Show("Administrator rights are required to install the kiosk shell. UAC was cancelled.",
                        "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }

            try
            {
                ShellManager.InstallAsShell();
                MessageBox.Show("EQMS kiosk installed as the Windows shell." + Environment.NewLine + Environment.NewLine +
                    "Sign out and back in (or reboot). Windows will start EQMS-Kiosk.exe instead of explorer.exe." +
                    Environment.NewLine + Environment.NewLine +
                    "If the kiosk app cannot start, press Ctrl+Alt+Del and use Task Manager, or boot into " +
                    "safe mode / another account to undo the Shell registry value.",
                    "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not install the kiosk shell:" + Environment.NewLine + ex.Message,
                    "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void RunRestoreShell()
        {
            if (!ShellManager.IsAdministrator())
            {
                if (!ShellManager.RelaunchElevated("--restore-shell"))
                {
                    MessageBox.Show("Administrator rights are required to restore Explorer. UAC was cancelled.",
                        "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }

            try
            {
                ShellManager.RestoreExplorerShell();
                MessageBox.Show("Explorer.exe restored as the Windows shell." + Environment.NewLine +
                    "Sign out and back in (or reboot) to see the normal desktop again.",
                    "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not restore Explorer:" + Environment.NewLine + ex.Message,
                    "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void RunPrintTest(KioskConfig config)
        {
            try
            {
                ReceiptPrinter.PrintSample(config);
                MessageBox.Show("Test receipt sent to " + ReceiptPrinter.ResolvePrinterName(config) + ".",
                    "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Test print failed:" + Environment.NewLine + ex.Message,
                    "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// Writes kiosk_diagnose.txt next to the EXE: server reachability, active
        /// categories, installed printers and the resolved shell mode.  Also
        /// renders receipt_preview.png exactly as the ESC/POS engine prints it
        /// (rotated 180°).
        /// </summary>
        private static void RunDiagnose(KioskConfig config)
        {
            StringBuilder report = new StringBuilder();
            report.AppendLine("EQMS kiosk diagnostic - " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine("App          : " + Application.ExecutablePath);
            report.AppendLine("Config file  : " + KioskConfig.ConfigPath);
            report.AppendLine("Server URL   : " + config.ServerUrl);
            report.AppendLine("Printer      : " + ReceiptPrinter.ResolvePrinterName(config));
            report.AppendLine("Print mode   : " + config.PrintMode + "  (paper " + config.PaperWidthMm + " mm)");
            report.AppendLine("Client logo  : " + (config.ClientLogo.Length == 0 ? "(none - bundled AlgoriSync logo)" : config.ClientLogo));
            report.AppendLine("Receipt      : logo=" + config.PrintLogo + " datetime=" + config.PrintDateTime +
                " category=" + config.PrintCategory + " feedback=" + config.PrintFeedback +
                " wait=" + config.PrintWaitMessage + " footer=" + config.PrintFooter +
                " qr=" + config.PrintQr + " ticketSize=" + config.TicketNumberScale + "%");
            report.AppendLine("Secret code  : " + config.SecretTapCount + " taps within " + config.SecretTapWindowMs + " ms");
            report.AppendLine("Shell mode   : " + (ShellManager.IsInstalledAsShell() ? "kiosk (explorer replaced)" : "explorer"));
            report.AppendLine("Administrator: " + ShellManager.IsAdministrator());
            report.AppendLine();

            report.AppendLine("Installed printers:");
            try
            {
                foreach (string printer in System.Drawing.Printing.PrinterSettings.InstalledPrinters)
                {
                    report.AppendLine("  - " + printer);
                }
            }
            catch (Exception ex)
            {
                report.AppendLine("  (could not list printers: " + ex.Message + ")");
            }
            report.AppendLine();

            report.AppendLine("Server check:");
            byte[] qrImage = null;
            try
            {
                using (KioskApi api = new KioskApi(config.ServerUrl))
                {
                    System.Collections.Generic.List<ServiceDto> services =
                        api.GetServicesAsync().GetAwaiter().GetResult();
                    report.AppendLine("  OK - " + services.Count + " active categories");
                    foreach (ServiceDto service in services)
                    {
                        report.AppendLine("  - " + service.Label + "  (id " + service.Id +
                            ", prefix " + service.Prefix + ")");
                    }
                }
            }
            catch (Exception ex)
            {
                report.AppendLine("  FAILED - " + ex.Message);
            }
            try
            {
                string payload = DateTime.Now.ToString("ddMMyy") + "0001";
                using (KioskApi api = new KioskApi(config.ServerUrl))
                {
                    qrImage = api.GetQrPng(payload);
                }
                report.AppendLine("QR endpoint  : " + (qrImage == null
                    ? "NO IMAGE - /api/qr/<payload>.png unavailable"
                    : "OK - " + qrImage.Length + " byte PNG for " + payload));
            }
            catch (Exception ex)
            {
                report.AppendLine("QR endpoint  : FAILED - " + ex.Message);
            }

            try
            {
                ReceiptData sample = new ReceiptData();
                sample.TicketNumber = "A001";
                sample.ServiceName = "General";
                sample.When = DateTime.Now;
                sample.FeedbackUrl = config.ServerUrl + "/feedback/A001/";
                sample.QrPayload = DateTime.Now.ToString("ddMMyy") + "0001";
                sample.QrPng = qrImage;
                string preview = Path.Combine(KioskConfig.AppDir, "receipt_preview.png");
                ReceiptPrinter.SavePreview(config, sample, preview);
                report.AppendLine();
                report.AppendLine("Receipt preview: " + preview);

                // Smoke-test the raw thermal stream without touching the printer.
                byte[] escpos = ReceiptPrinter.BuildEscPos(config, sample);
                report.AppendLine("ESC/POS render : OK - " + (escpos == null ? 0 : escpos.Length) + " bytes");
            }
            catch (Exception ex)
            {
                report.AppendLine();
                report.AppendLine("Receipt preview failed: " + ex.Message);
            }

            try
            {
                File.WriteAllText(Path.Combine(KioskConfig.AppDir, "kiosk_diagnose.txt"), report.ToString(), Encoding.UTF8);
            }
            catch
            {
                // nothing else we can do
            }
        }

        private static bool HasFlag(string[] args, string name)
        {
            foreach (string argument in args)
            {
                if (argument.Equals("--" + name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Accepts <c>58</c>, <c>80</c>, <c>58mm</c>, <c>80 mm</c> … and returns the
        /// matching paper width in millimetres, or -1 when the value is unknown.
        /// </summary>
        private static int ParsePaperWidth(string value)
        {
            string text = value.Trim();
            if (text.EndsWith("mm", StringComparison.OrdinalIgnoreCase))
            {
                text = text.Substring(0, text.Length - 2).Trim();
            }

            int millimetres;
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out millimetres))
            {
                return -1;
            }
            if (millimetres != 58 && millimetres != 80)
            {
                return -1;
            }
            return millimetres;
        }

        private static string GetArgument(string[] args, string name)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].Equals("--" + name, StringComparison.OrdinalIgnoreCase))
                {
                    return i + 1 < args.Length ? args[i + 1] : "";
                }
                string prefix = "--" + name + "=";
                if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return args[i].Substring(prefix.Length);
                }
            }
            return null;
        }

        private static void TrySave(KioskConfig config)
        {
            try
            {
                config.Save();
            }
            catch
            {
                // read-only folder: keep the in-memory value
            }
        }

        private static void HandleCrash(Exception exception)
        {
            if (exception == null)
            {
                return;
            }
            try
            {
                string path = Path.Combine(KioskConfig.AppDir, "kiosk_app_error.log");
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " +
                    exception.GetType().Name + ": " + exception.Message + Environment.NewLine +
                    exception.StackTrace + Environment.NewLine + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // logging must never crash the crash handler
            }

            MessageBox.Show("EQMS kiosk hit an unexpected error:" + Environment.NewLine + Environment.NewLine +
                exception.Message + Environment.NewLine + Environment.NewLine +
                "Details were written to kiosk_app_error.log.",
                "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>Opts the process into per-monitor DPI scaling before any window exists.</summary>
    internal static class DpiAwareness
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        public static void Enable()
        {
            try
            {
                SetProcessDPIAware();
            }
            catch
            {
                // older Windows builds: keep the default scaling
            }
        }
    }

    /// <summary>Stops Windows from blanking the kiosk monitor.</summary>
    internal static class PowerGuard
    {
        private const uint ES_CONTINUOUS = 0x80000000;
        private const uint ES_SYSTEM_REQUIRED = 0x00000001;
        private const uint ES_DISPLAY_REQUIRED = 0x00000002;

        [DllImport("kernel32.dll")]
        private static extern uint SetThreadExecutionState(uint flags);

        public static void KeepDisplayOn()
        {
            try
            {
                SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED);
            }
            catch
            {
                // best effort only
            }
        }
    }
}
