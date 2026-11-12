using System;
using System.Drawing;
using System.Windows.Forms;

namespace EqmsKiosk
{
    /// <summary>
    /// Small technician window shown while the kiosk is unlocked.  Closing it
    /// (or "Lock kiosk") returns to full screen immediately.
    /// </summary>
    internal sealed class UnlockPanelForm : Form
    {
        private readonly KioskForm _kiosk;
        private readonly KioskConfig _config;
        private readonly Label _serverValue = new Label();
        private readonly Label _printerValue = new Label();
        private readonly Label _shellValue = new Label();

        public UnlockPanelForm(KioskForm kiosk, KioskConfig config)
        {
            _kiosk = kiosk;
            _config = config;

            Text = "EQMS Kiosk - service mode";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(540, 380);
            MaximizeBox = false;
            MinimizeBox = true;
            ShowInTaskbar = true;
            TopMost = true;
            BackColor = Color.White;

            Label title = new Label();
            title.Text = "Service mode - the kiosk is paused";
            title.Font = new Font("Segoe UI", 13f, FontStyle.Bold);
            title.Location = new Point(20, 16);
            title.Size = new Size(500, 28);
            Controls.Add(title);

            Label hint = new Label();
            hint.Text = "Close this window when you are done to lock the kiosk again.";
            hint.ForeColor = Color.DimGray;
            hint.Location = new Point(20, 46);
            hint.Size = new Size(500, 20);
            Controls.Add(hint);

            AddInfoRow("Server", 76, _serverValue);
            AddInfoRow("Printer", 102, _printerValue);
            AddInfoRow("Windows shell", 128, _shellValue);

            int y = 168;
            AddButton("Settings, printer and secret code...", 20, y, 240, OnSettings);
            AddButton("Test print", 270, y, 110, OnTestPrint);
            AddButton("Show desktop", 390, y, 130, delegate { ShellManager.EnsureExplorerRunning(); });
            y += 50;
            AddButton("Lock kiosk now", 20, y, 240, delegate { _kiosk.Relock(); });
            AddButton("Restart kiosk app", 270, y, 250, OnRestart);
            y += 50;
            AddButton("Exit kiosk app (back to Windows)", 20, y, 500, OnExit);

            Label tip = new Label();
            tip.Text = "Locked mode taps: " + config.SecretTapCount + " taps on the logo within " +
                Math.Max(1, config.SecretTapWindowMs / 1000) + " s.  Keyboard: Ctrl+Shift+F12.";
            tip.ForeColor = Color.Gray;
            tip.Location = new Point(20, y + 62);
            tip.Size = new Size(500, 20);
            Controls.Add(tip);

            UpdateInfo();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            UpdateInfo();
        }

        private void UpdateInfo()
        {
            _serverValue.Text = _config.ServerUrl;
            _printerValue.Text = string.IsNullOrEmpty(_config.PrinterName)
                ? ReceiptPrinter.ResolvePrinterName(_config) + "  (Windows default)"
                : _config.PrinterName;
            _shellValue.Text = ShellManager.IsInstalledAsShell()
                ? "EQMS kiosk (explorer replaced)"
                : "Explorer (normal desktop)";
        }

        private void AddInfoRow(string caption, int y, Label value)
        {
            Label label = new Label();
            label.Text = caption;
            label.ForeColor = Color.DimGray;
            label.Location = new Point(20, y + 2);
            label.Size = new Size(100, 20);
            Controls.Add(label);

            value.Location = new Point(130, y + 2);
            value.Size = new Size(390, 20);
            value.AutoEllipsis = true;
            Controls.Add(value);
        }

        private Button AddButton(string text, int x, int y, int width, EventHandler onClick)
        {
            Button button = new Button();
            button.Text = text;
            button.Location = new Point(x, y);
            button.Size = new Size(width, 38);
            button.Click += onClick;
            Controls.Add(button);
            return button;
        }

        private void OnSettings(object sender, EventArgs e)
        {
            using (SettingsForm settings = new SettingsForm(_config))
            {
                if (settings.ShowDialog(this) == DialogResult.OK)
                {
                    _kiosk.ApplyConfig();
                    UpdateInfo();
                    MessageBox.Show(this, "Settings saved. The kiosk will apply them now.", "EQMS Kiosk",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        private void OnTestPrint(object sender, EventArgs e)
        {
            Cursor previous = Cursor;
            Cursor = Cursors.WaitCursor;
            try
            {
                ReceiptPrinter.PrintSample(_config);
                MessageBox.Show(this, "Test receipt sent to the printer.", "EQMS Kiosk",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Test print failed:" + Environment.NewLine + ex.Message, "EQMS Kiosk",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = previous;
            }
        }

        private void OnRestart(object sender, EventArgs e)
        {
            if (MessageBox.Show(this, "Restart the kiosk app now?", "EQMS Kiosk",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            Application.Restart();
        }

        private void OnExit(object sender, EventArgs e)
        {
            string message = "Exit the kiosk app and leave the machine unlocked?" + Environment.NewLine + Environment.NewLine;
            if (ShellManager.IsInstalledAsShell())
            {
                message += "This app is the Windows shell, so Windows may sign out when it exits." + Environment.NewLine +
                    "Use \"Restore Explorer shell\" first if you want a normal desktop.";
            }
            else
            {
                message += "The kiosk will close; the desktop stays available.";
            }
            if (MessageBox.Show(this, message, "EQMS Kiosk", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                return;
            }
            ShellManager.EnsureExplorerRunning();
            _kiosk.ExitApplication();
        }
    }
}
