using System;
using System.Drawing;
using System.Drawing.Printing;
using System.Windows.Forms;

namespace EqmsKiosk
{
    /// <summary>Technician settings, reachable only from service mode.</summary>
    internal sealed class SettingsForm : Form
    {
        private readonly KioskConfig _config;

        private readonly TextBox _server = new TextBox();
        private readonly ComboBox _printers = new ComboBox();
        private readonly ComboBox _paperWidth = new ComboBox();
        private readonly ComboBox _engine = new ComboBox();
        private readonly CheckBox _printLogo = new CheckBox();
        private readonly NumericUpDown _tapCount = new NumericUpDown();
        private readonly NumericUpDown _tapWindow = new NumericUpDown();
        private readonly TextBox _pin = new TextBox();
        private readonly CheckBox _requirePin = new CheckBox();
        private readonly CheckBox _topMost = new CheckBox();
        private readonly NumericUpDown _poll = new NumericUpDown();
        private readonly CheckBox _startWithWindows = new CheckBox();
        private readonly Label _shellStatus = new Label();

        public SettingsForm(KioskConfig config)
        {
            _config = config;

            Text = "EQMS Kiosk - settings";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);
            BackColor = Color.White;

            const int labelX = 20;
            const int controlX = 210;
            const int controlWidth = 400;
            int y = 18;

            AddLabel("Server URL", labelX, y + 4);
            _server.Location = new Point(controlX, y);
            _server.Size = new Size(controlWidth, 26);
            _server.Text = config.ServerUrl;
            Controls.Add(_server);
            AddHint("e.g. http://192.168.1.10:8000", controlX, y + 29);
            y += 58;

            AddLabel("Printer", labelX, y + 4);
            _printers.Location = new Point(controlX, y);
            _printers.Size = new Size(controlWidth, 26);
            _printers.DropDownStyle = ComboBoxStyle.DropDownList;
            _printers.Items.Add("(Windows default printer)");
            try
            {
                foreach (string printer in PrinterSettings.InstalledPrinters)
                {
                    _printers.Items.Add(printer);
                }
            }
            catch
            {
                // no printers installed
            }
            SelectPrinter(config.PrinterName);
            Controls.Add(_printers);
            y += 34;

            AddLabel("Paper width", labelX, y + 4);
            _paperWidth.Location = new Point(controlX, y);
            _paperWidth.Size = new Size(160, 26);
            _paperWidth.DropDownStyle = ComboBoxStyle.DropDownList;
            _paperWidth.Items.Add("80 mm (receipt)");
            _paperWidth.Items.Add("58 mm (receipt)");
            _paperWidth.SelectedIndex = config.PaperWidthMm == 58 ? 1 : 0;
            Controls.Add(_paperWidth);
            y += 34;

            AddLabel("Print engine", labelX, y + 4);
            _engine.Location = new Point(controlX, y);
            _engine.Size = new Size(220, 26);
            _engine.DropDownStyle = ComboBoxStyle.DropDownList;
            _engine.Items.Add("Auto (recommended)");
            _engine.Items.Add("Windows GDI (any printer)");
            _engine.Items.Add("ESC/POS raw (thermal)");
            if (config.PrintMode.Equals("Gdi", StringComparison.OrdinalIgnoreCase))
            {
                _engine.SelectedIndex = 1;
            }
            else if (config.PrintMode.Equals("EscPos", StringComparison.OrdinalIgnoreCase))
            {
                _engine.SelectedIndex = 2;
            }
            else
            {
                _engine.SelectedIndex = 0;
            }
            Controls.Add(_engine);
            y += 38;

            _printLogo.Text = "Print the logo on the receipt";
            _printLogo.Location = new Point(controlX, y);
            _printLogo.Size = new Size(controlWidth, 24);
            _printLogo.Checked = config.PrintLogo;
            Controls.Add(_printLogo);
            y += 38;

            AddLabel("Secret tap code", labelX, y + 4);
            _tapCount.Location = new Point(controlX, y);
            _tapCount.Size = new Size(70, 26);
            _tapCount.Minimum = 2;
            _tapCount.Maximum = 20;
            _tapCount.Value = Math.Min(20, Math.Max(2, config.SecretTapCount));
            Controls.Add(_tapCount);
            AddHint("taps", controlX + 76, y + 5);
            _tapWindow.Location = new Point(controlX + 130, y);
            _tapWindow.Size = new Size(70, 26);
            _tapWindow.Minimum = 1;
            _tapWindow.Maximum = 20;
            _tapWindow.Value = Math.Min(20, Math.Max(1, config.SecretTapWindowMs / 1000));
            Controls.Add(_tapWindow);
            AddHint("seconds", controlX + 206, y + 5);
            y += 38;

            AddLabel("Service PIN", labelX, y + 4);
            _pin.Location = new Point(controlX, y);
            _pin.Size = new Size(140, 26);
            _pin.Text = config.SecretPin;
            _pin.MaxLength = 32;
            Controls.Add(_pin);
            _requirePin.Text = "Ask for PIN";
            _requirePin.Location = new Point(controlX + 160, y + 3);
            _requirePin.Size = new Size(160, 24);
            _requirePin.Checked = config.RequirePin;
            Controls.Add(_requirePin);
            y += 38;

            _topMost.Text = "Keep the kiosk always on top";
            _topMost.Location = new Point(controlX, y);
            _topMost.Size = new Size(controlWidth, 24);
            _topMost.Checked = config.TopMost;
            Controls.Add(_topMost);
            y += 32;

            AddLabel("Refresh categories", labelX, y + 4);
            _poll.Location = new Point(controlX, y);
            _poll.Size = new Size(70, 26);
            _poll.Minimum = 5;
            _poll.Maximum = 600;
            _poll.Value = Math.Min(600, Math.Max(5, config.PollSeconds));
            Controls.Add(_poll);
            AddHint("seconds", controlX + 76, y + 5);
            y += 38;

            _startWithWindows.Text = "Start this app automatically when Windows starts";
            _startWithWindows.Location = new Point(controlX, y);
            _startWithWindows.Size = new Size(controlWidth, 24);
            _startWithWindows.Checked = ShellManager.StartsWithWindows();
            Controls.Add(_startWithWindows);
            y += 38;

            GroupBox shellGroup = new GroupBox();
            shellGroup.Text = "Windows shell (kiosk replaces explorer.exe)";
            shellGroup.Location = new Point(labelX, y);
            shellGroup.Size = new Size(590, 122);
            Controls.Add(shellGroup);

            _shellStatus.Location = new Point(14, 24);
            _shellStatus.Size = new Size(560, 42);
            shellGroup.Controls.Add(_shellStatus);

            Button install = new Button();
            install.Text = "Install as Windows shell";
            install.Location = new Point(14, 74);
            install.Size = new Size(180, 32);
            install.Click += OnInstallShell;
            shellGroup.Controls.Add(install);

            Button restore = new Button();
            restore.Text = "Restore Explorer shell";
            restore.Location = new Point(204, 74);
            restore.Size = new Size(170, 32);
            restore.Click += OnRestoreShell;
            shellGroup.Controls.Add(restore);

            Button explorerNow = new Button();
            explorerNow.Text = "Show desktop";
            explorerNow.Location = new Point(384, 74);
            explorerNow.Size = new Size(120, 32);
            explorerNow.Click += delegate { ShellManager.EnsureExplorerRunning(); };
            shellGroup.Controls.Add(explorerNow);

            y += 134;

            Button testPrint = new Button();
            testPrint.Text = "Test print";
            testPrint.Location = new Point(labelX, y);
            testPrint.Size = new Size(120, 34);
            testPrint.Click += OnTestPrint;
            Controls.Add(testPrint);

            Button save = new Button();
            save.Text = "Save";
            save.Location = new Point(470, y);
            save.Size = new Size(100, 34);
            save.Click += OnSave;
            Controls.Add(save);

            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.Location = new Point(580, y);
            cancel.Size = new Size(80, 34);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = save;
            CancelButton = cancel;
            ClientSize = new Size(640, y + 56);

            UpdateShellStatus();
        }

        private void SelectPrinter(string printerName)
        {
            _printers.SelectedIndex = 0;
            if (string.IsNullOrEmpty(printerName))
            {
                return;
            }
            for (int i = 1; i < _printers.Items.Count; i++)
            {
                if (string.Equals(Convert.ToString(_printers.Items[i]), printerName, StringComparison.OrdinalIgnoreCase))
                {
                    _printers.SelectedIndex = i;
                    return;
                }
            }
        }

        private Label AddLabel(string text, int x, int y)
        {
            Label label = new Label();
            label.Text = text;
            label.Location = new Point(x, y);
            label.Size = new Size(180, 22);
            Controls.Add(label);
            return label;
        }

        private Label AddHint(string text, int x, int y)
        {
            Label label = new Label();
            label.Text = text;
            label.ForeColor = Color.Gray;
            label.Font = new Font("Segoe UI", 8.5f);
            label.Location = new Point(x, y);
            label.Size = new Size(220, 18);
            Controls.Add(label);
            return label;
        }

        private void UpdateShellStatus()
        {
            string shell = ShellManager.CurrentShell();
            if (string.IsNullOrEmpty(shell))
            {
                shell = "explorer.exe (Windows default)";
            }
            _shellStatus.Text = "Current shell: " + shell + Environment.NewLine +
                (ShellManager.IsInstalledAsShell()
                    ? "This app starts instead of Explorer when the PC boots."
                    : "Explorer starts normally; use \"Install as Windows shell\" for a locked kiosk PC.");
        }

        private void OnTestPrint(object sender, EventArgs e)
        {
            KioskConfig probe = new KioskConfig();
            probe.ServerUrl = KioskConfig.NormalizeServerUrl(_server.Text);
            probe.PrinterName = _printers.SelectedIndex <= 0 ? "" : Convert.ToString(_printers.SelectedItem);
            probe.PaperWidthMm = _paperWidth.SelectedIndex == 1 ? 58 : 80;
            probe.PrintMode = _engine.SelectedIndex == 0 ? "Auto" : (_engine.SelectedIndex == 1 ? "Gdi" : "EscPos");
            probe.PrintLogo = _printLogo.Checked;

            Cursor previous = Cursor;
            Cursor = Cursors.WaitCursor;
            try
            {
                ReceiptPrinter.PrintSample(probe);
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

        private void OnSave(object sender, EventArgs e)
        {
            string url = KioskConfig.NormalizeServerUrl(_server.Text);
            Uri parsed;
            if (!Uri.TryCreate(url, UriKind.Absolute, out parsed) ||
                (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
            {
                MessageBox.Show(this, "Enter a valid server URL, e.g. http://192.168.1.10:8000", "EQMS Kiosk",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _server.Focus();
                return;
            }

            if (_requirePin.Checked && _pin.Text.Trim().Length == 0)
            {
                MessageBox.Show(this, "Enter a service PIN or untick \"Ask for PIN\".", "EQMS Kiosk",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _pin.Focus();
                return;
            }

            _config.ServerUrl = url;
            _config.PrinterName = _printers.SelectedIndex <= 0 ? "" : Convert.ToString(_printers.SelectedItem);
            _config.PaperWidthMm = _paperWidth.SelectedIndex == 1 ? 58 : 80;
            _config.PrintMode = _engine.SelectedIndex == 0 ? "Auto" : (_engine.SelectedIndex == 1 ? "Gdi" : "EscPos");
            _config.PrintLogo = _printLogo.Checked;
            _config.SecretTapCount = (int)_tapCount.Value;
            _config.SecretTapWindowMs = (int)_tapWindow.Value * 1000;
            _config.SecretPin = _pin.Text.Trim();
            _config.RequirePin = _requirePin.Checked;
            _config.TopMost = _topMost.Checked;
            _config.PollSeconds = (int)_poll.Value;

            try
            {
                ShellManager.SetStartWithWindows(_startWithWindows.Checked);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not update the Windows startup entry:" + Environment.NewLine + ex.Message,
                    "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            try
            {
                _config.Save();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not save kiosk_app.ini:" + Environment.NewLine + ex.Message,
                    "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            DialogResult = DialogResult.OK;
        }

        private void OnInstallShell(object sender, EventArgs e)
        {
            string answer = "Install this app as the Windows shell?" + Environment.NewLine + Environment.NewLine +
                "Windows will start EQMS-Kiosk.exe instead of explorer.exe at the next sign-in. " +
                "Keep the service PIN and tap code available so you can get back to the desktop.";
            if (MessageBox.Show(this, answer, "EQMS Kiosk", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            if (!ShellManager.IsAdministrator())
            {
                bool started = ShellManager.RelaunchElevated("--install-shell");
                MessageBox.Show(this, started
                    ? "Approve the UAC prompt to finish installing the shell."
                    : "Administrator rights are required and the UAC prompt was cancelled.",
                    "EQMS Kiosk", MessageBoxButtons.OK,
                    started ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                return;
            }

            try
            {
                ShellManager.InstallAsShell();
                UpdateShellStatus();
                MessageBox.Show(this, "Installed. Sign out and back in (or reboot) to start the kiosk as the shell.",
                    "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not install the shell:" + Environment.NewLine + ex.Message,
                    "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnRestoreShell(object sender, EventArgs e)
        {
            if (MessageBox.Show(this, "Restore explorer.exe as the Windows shell?", "EQMS Kiosk",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            if (!ShellManager.IsAdministrator())
            {
                bool started = ShellManager.RelaunchElevated("--restore-shell");
                MessageBox.Show(this, started
                    ? "Approve the UAC prompt to restore Explorer."
                    : "Administrator rights are required and the UAC prompt was cancelled.",
                    "EQMS Kiosk", MessageBoxButtons.OK,
                    started ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                return;
            }

            try
            {
                ShellManager.RestoreExplorerShell();
                UpdateShellStatus();
                MessageBox.Show(this, "Explorer restored. Sign out and back in (or reboot) for the change to take effect.",
                    "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not restore the shell:" + Environment.NewLine + ex.Message,
                    "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
