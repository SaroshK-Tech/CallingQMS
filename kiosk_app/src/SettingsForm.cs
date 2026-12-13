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
        private readonly Panel _content = new Panel();
        private readonly OnScreenKeyboard _keyboard = new OnScreenKeyboard();
        private readonly Button _keyboardButton = new Button();
        private readonly ToolTip _keyboardTip = new ToolTip();

        private readonly TextBox _server = new TextBox();
        private readonly ComboBox _printers = new ComboBox();
        private readonly ComboBox _paperWidth = new ComboBox();
        private readonly ComboBox _engine = new ComboBox();
        private readonly TextBox _clientLogo = new TextBox();
        private readonly CheckBox _printLogo = new CheckBox();
        private readonly CheckBox _printDateTime = new CheckBox();
        private readonly CheckBox _printCategory = new CheckBox();
        private readonly CheckBox _printFeedback = new CheckBox();
        private readonly CheckBox _printWaitMessage = new CheckBox();
        private readonly CheckBox _printFooter = new CheckBox();
        private readonly CheckBox _printQr = new CheckBox();
        private readonly TextBox _waitMessage = new TextBox();
        private readonly NumericUpDown _ticketScale = new NumericUpDown();
        private readonly TextBox _footerText = new TextBox();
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
            _content.Controls.Add(_server);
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
            _content.Controls.Add(_printers);
            y += 34;

            AddLabel("Paper width", labelX, y + 4);
            _paperWidth.Location = new Point(controlX, y);
            _paperWidth.Size = new Size(160, 26);
            _paperWidth.DropDownStyle = ComboBoxStyle.DropDownList;
            _paperWidth.Items.Add("80 mm (receipt)");
            _paperWidth.Items.Add("58 mm (receipt)");
            _paperWidth.SelectedIndex = config.PaperWidthMm == 58 ? 1 : 0;
            _content.Controls.Add(_paperWidth);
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
            _content.Controls.Add(_engine);
            y += 38;

            _printLogo.Text = "Print the client logo at the top of the receipt";
            _printLogo.Location = new Point(controlX, y);
            _printLogo.Size = new Size(controlWidth, 24);
            _printLogo.Checked = config.PrintLogo;
            _content.Controls.Add(_printLogo);
            y += 38;

            AddLabel("Client logo", labelX, y + 4);
            _clientLogo.Location = new Point(controlX, y);
            _clientLogo.Size = new Size(240, 26);
            _clientLogo.Text = config.ClientLogo;
            _content.Controls.Add(_clientLogo);

            Button browseLogo = new Button();
            browseLogo.Text = "Browse...";
            browseLogo.Location = new Point(controlX + 246, y - 1);
            browseLogo.Size = new Size(80, 27);
            browseLogo.Click += OnBrowseLogo;
            _content.Controls.Add(browseLogo);

            Button clearLogo = new Button();
            clearLogo.Text = "Clear";
            clearLogo.Location = new Point(controlX + 330, y - 1);
            clearLogo.Size = new Size(70, 27);
            clearLogo.Click += delegate { _clientLogo.Text = ""; };
            _content.Controls.Add(clearLogo);
            AddHint("PNG/JPG for the top of the kiosk screen; empty = AlgoriSync logo", controlX, y + 29, 440);
            y += 58;

            GroupBox receiptGroup = new GroupBox();
            receiptGroup.Text = "Receipt - what to print";
            receiptGroup.Location = new Point(labelX, y);
            receiptGroup.Size = new Size(590, 158);
            _content.Controls.Add(receiptGroup);

            _printDateTime.Text = "Date && time row";
            _printDateTime.Location = new Point(14, 22);
            _printDateTime.Size = new Size(180, 24);
            _printDateTime.Checked = config.PrintDateTime;
            receiptGroup.Controls.Add(_printDateTime);

            _printCategory.Text = "Category name";
            _printCategory.Location = new Point(200, 22);
            _printCategory.Size = new Size(180, 24);
            _printCategory.Checked = config.PrintCategory;
            receiptGroup.Controls.Add(_printCategory);

            _printFeedback.Text = "Feedback link";
            _printFeedback.Location = new Point(380, 22);
            _printFeedback.Size = new Size(180, 24);
            _printFeedback.Checked = config.PrintFeedback;
            receiptGroup.Controls.Add(_printFeedback);

            _printWaitMessage.Text = "Wait message";
            _printWaitMessage.Location = new Point(14, 50);
            _printWaitMessage.Size = new Size(180, 24);
            _printWaitMessage.Checked = config.PrintWaitMessage;
            receiptGroup.Controls.Add(_printWaitMessage);

            _printFooter.Text = "AlgoriSync logo";
            _printFooter.Location = new Point(200, 50);
            _printFooter.Size = new Size(180, 24);
            _printFooter.Checked = config.PrintFooter;
            receiptGroup.Controls.Add(_printFooter);

            _printQr.Text = "QR code";
            _printQr.Location = new Point(380, 50);
            _printQr.Size = new Size(180, 24);
            _printQr.Checked = config.PrintQr;
            receiptGroup.Controls.Add(_printQr);

            Label waitLabel = new Label();
            waitLabel.Text = "Wait text";
            waitLabel.Location = new Point(14, 84);
            waitLabel.Size = new Size(70, 20);
            receiptGroup.Controls.Add(waitLabel);

            _waitMessage.Location = new Point(90, 80);
            _waitMessage.Size = new Size(484, 26);
            _waitMessage.Text = config.WaitMessage;
            receiptGroup.Controls.Add(_waitMessage);

            Label scaleLabel = new Label();
            scaleLabel.Text = "Ticket number size";
            scaleLabel.Location = new Point(14, 120);
            scaleLabel.Size = new Size(130, 20);
            receiptGroup.Controls.Add(scaleLabel);

            _ticketScale.Location = new Point(150, 116);
            _ticketScale.Size = new Size(80, 26);
            _ticketScale.Minimum = 20;
            _ticketScale.Maximum = 100;
            _ticketScale.Increment = 5;
            _ticketScale.Value = Math.Min(100, Math.Max(20, config.TicketNumberScale));
            receiptGroup.Controls.Add(_ticketScale);

            Label scaleHint = new Label();
            scaleHint.Text = "% of receipt width (100 = full width)";
            scaleHint.ForeColor = Color.Gray;
            scaleHint.Font = new Font("Segoe UI", 8.5f);
            scaleHint.Location = new Point(240, 121);
            scaleHint.Size = new Size(330, 18);
            receiptGroup.Controls.Add(scaleHint);
            y += 170;

            AddLabel("Screen footer text", labelX, y + 4);
            _footerText.Location = new Point(controlX, y);
            _footerText.Size = new Size(controlWidth, 26);
            _footerText.Text = config.FooterText;
            _content.Controls.Add(_footerText);
            AddHint("under the AlgoriSync logo on the kiosk screen", controlX, y + 29, 440);
            y += 58;

            AddLabel("Secret tap code", labelX, y + 4);
            _tapCount.Location = new Point(controlX, y);
            _tapCount.Size = new Size(70, 26);
            _tapCount.Minimum = 2;
            _tapCount.Maximum = 20;
            _tapCount.Value = Math.Min(20, Math.Max(2, config.SecretTapCount));
            _content.Controls.Add(_tapCount);
            AddHint("taps", controlX + 76, y + 5);
            _tapWindow.Location = new Point(controlX + 130, y);
            _tapWindow.Size = new Size(70, 26);
            _tapWindow.Minimum = 1;
            _tapWindow.Maximum = 20;
            _tapWindow.Value = Math.Min(20, Math.Max(1, config.SecretTapWindowMs / 1000));
            _content.Controls.Add(_tapWindow);
            AddHint("seconds", controlX + 206, y + 5);
            y += 38;

            AddLabel("Service PIN", labelX, y + 4);
            _pin.Location = new Point(controlX, y);
            _pin.Size = new Size(140, 26);
            _pin.Text = config.SecretPin;
            _pin.MaxLength = 32;
            _content.Controls.Add(_pin);
            _requirePin.Text = "Ask for PIN";
            _requirePin.Location = new Point(controlX + 160, y + 3);
            _requirePin.Size = new Size(160, 24);
            _requirePin.Checked = config.RequirePin;
            _content.Controls.Add(_requirePin);
            y += 38;

            _topMost.Text = "Keep the kiosk always on top";
            _topMost.Location = new Point(controlX, y);
            _topMost.Size = new Size(controlWidth, 24);
            _topMost.Checked = config.TopMost;
            _content.Controls.Add(_topMost);
            y += 32;

            AddLabel("Refresh categories", labelX, y + 4);
            _poll.Location = new Point(controlX, y);
            _poll.Size = new Size(70, 26);
            _poll.Minimum = 5;
            _poll.Maximum = 600;
            _poll.Value = Math.Min(600, Math.Max(5, config.PollSeconds));
            _content.Controls.Add(_poll);
            AddHint("seconds", controlX + 76, y + 5);
            y += 38;

            _startWithWindows.Text = "Start this app automatically when Windows starts";
            _startWithWindows.Location = new Point(controlX, y);
            _startWithWindows.Size = new Size(controlWidth, 24);
            _startWithWindows.Checked = ShellManager.StartsWithWindows();
            _content.Controls.Add(_startWithWindows);
            y += 38;

            GroupBox shellGroup = new GroupBox();
            shellGroup.Text = "Windows shell (kiosk replaces explorer.exe)";
            shellGroup.Location = new Point(labelX, y);
            shellGroup.Size = new Size(590, 122);
            _content.Controls.Add(shellGroup);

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

            // Touch screen support: every free-text field feeds the docked
            // on-screen keyboard, so no physical keyboard is needed.
            ListenForKeyboard(_server);
            ListenForKeyboard(_clientLogo);
            ListenForKeyboard(_waitMessage);
            ListenForKeyboard(_footerText);
            ListenForKeyboard(_pin);
            _keyboard.Target = _server;

            Panel actions = new Panel();
            actions.Dock = DockStyle.Bottom;
            actions.Height = 54;

            Button testPrint = new Button();
            testPrint.Text = "Test print";
            testPrint.Location = new Point(labelX, 10);
            testPrint.Size = new Size(120, 34);
            testPrint.Click += OnTestPrint;
            actions.Controls.Add(testPrint);

            _keyboardButton.Text = "Keyboard";
            _keyboardButton.Location = new Point(148, 10);
            _keyboardButton.Size = new Size(110, 34);
            _keyboardButton.Click += delegate { ToggleKeyboard(); };
            actions.Controls.Add(_keyboardButton);

            _keyboardTip.SetToolTip(_keyboardButton, "Show an on-screen keyboard for touch screens");

            Button save = new Button();
            save.Text = "Save";
            save.Location = new Point(440, 10);
            save.Size = new Size(100, 34);
            save.Click += OnSave;
            actions.Controls.Add(save);

            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.Location = new Point(548, 10);
            cancel.Size = new Size(80, 34);
            cancel.DialogResult = DialogResult.Cancel;
            actions.Controls.Add(cancel);

            AcceptButton = save;
            CancelButton = cancel;

            // The dialog grew with the receipt options; the content panel scrolls
            // on small screens while the action buttons stay pinned to the bottom.
            _content.AutoScroll = true;
            _content.AutoScrollMinSize = new Size(0, y + 8);
            _content.Dock = DockStyle.Fill;
            _content.BackColor = Color.White;

            _keyboard.Dock = DockStyle.Bottom;
            _keyboard.Height = 276;
            _keyboard.Visible = false;

            Controls.Add(_content);
            Controls.Add(_keyboard);
            Controls.Add(actions);

            int wantedHeight = y + actions.Height + 8;
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            int maxHeight = Math.Max(480, work.Height - 80);
            ClientSize = new Size(640, Math.Min(wantedHeight, maxHeight));
            Shown += delegate
            {
                _content.AutoScrollPosition = new Point(0, 0);
                _server.Focus();
            };

            UpdateShellStatus();
        }

        private void OnBrowseLogo(object sender, EventArgs e)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "Client logo (shown at the top of the kiosk screen and receipt)";
                dialog.Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All files (*.*)|*.*";
                dialog.CheckFileExists = true;
                string current = _clientLogo.Text.Trim();
                if (current.Length > 0)
                {
                    try
                    {
                        string directory = System.IO.Path.GetDirectoryName(current);
                        if (!string.IsNullOrEmpty(directory) && System.IO.Directory.Exists(directory))
                        {
                            dialog.InitialDirectory = directory;
                        }
                    }
                    catch
                    {
                        // ignore, keep the default folder
                    }
                }
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _clientLogo.Text = dialog.FileName;
                }
            }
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
            _content.Controls.Add(label);
            return label;
        }

        private Label AddHint(string text, int x, int y)
        {
            return AddHint(text, x, y, 220);
        }

        private Label AddHint(string text, int x, int y, int width)
        {
            Label label = new Label();
            label.Text = text;
            label.ForeColor = Color.Gray;
            label.Font = new Font("Segoe UI", 8.5f);
            label.Location = new Point(x, y);
            label.Size = new Size(width, 18);
            _content.Controls.Add(label);
            return label;
        }

        /// <summary>Points the on-screen keyboard at a text field whenever it is focused.</summary>
        private void ListenForKeyboard(TextBox box)
        {
            box.Enter += delegate
            {
                _keyboard.Target = box;
                if (_keyboard.Visible)
                {
                    try
                    {
                        _content.ScrollControlIntoView(box);
                    }
                    catch
                    {
                        // scrolling is cosmetic only
                    }
                }
            };
        }

        private void ToggleKeyboard()
        {
            _keyboard.Visible = !_keyboard.Visible;
            _keyboardButton.Text = _keyboard.Visible ? "Hide keys" : "Keyboard";
            if (_keyboard.Visible && _keyboard.Target != null)
            {
                TextBox target = _keyboard.Target;
                try
                {
                    _content.ScrollControlIntoView(target);
                }
                catch
                {
                    // scrolling is cosmetic only
                }
                target.Focus();
                // Refocusing a field can leave its whole text selected; start at
                // the end so the first key press appends instead of replacing.
                target.SelectionStart = target.TextLength;
                target.SelectionLength = 0;
            }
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
            probe.ClientLogo = _clientLogo.Text.Trim();
            probe.PrintDateTime = _printDateTime.Checked;
            probe.PrintCategory = _printCategory.Checked;
            probe.PrintFeedback = _printFeedback.Checked;
            probe.PrintWaitMessage = _printWaitMessage.Checked;
            probe.PrintFooter = _printFooter.Checked;
            probe.PrintQr = _printQr.Checked;
            probe.WaitMessage = _waitMessage.Text.Trim();
            probe.FooterText = _footerText.Text.Trim();
            probe.TicketNumberScale = (int)_ticketScale.Value;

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

            string clientLogo = _clientLogo.Text.Trim();
            if (clientLogo.Length > 0 && !System.IO.File.Exists(clientLogo))
            {
                MessageBox.Show(this, "The client logo file was not found:" + Environment.NewLine + clientLogo +
                    Environment.NewLine + Environment.NewLine + "Pick the file again or press Clear.",
                    "EQMS Kiosk", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _clientLogo.Focus();
                return;
            }

            _config.ServerUrl = url;
            _config.PrinterName = _printers.SelectedIndex <= 0 ? "" : Convert.ToString(_printers.SelectedItem);
            _config.PaperWidthMm = _paperWidth.SelectedIndex == 1 ? 58 : 80;
            _config.PrintMode = _engine.SelectedIndex == 0 ? "Auto" : (_engine.SelectedIndex == 1 ? "Gdi" : "EscPos");
            _config.PrintLogo = _printLogo.Checked;
            _config.ClientLogo = clientLogo;
            _config.PrintDateTime = _printDateTime.Checked;
            _config.PrintCategory = _printCategory.Checked;
            _config.PrintFeedback = _printFeedback.Checked;
            _config.PrintWaitMessage = _printWaitMessage.Checked;
            _config.PrintFooter = _printFooter.Checked;
            _config.PrintQr = _printQr.Checked;
            _config.WaitMessage = _waitMessage.Text.Trim().Length == 0 ? "Please be patient and wait for your turn" : _waitMessage.Text.Trim();
            _config.FooterText = _footerText.Text.Trim();
            _config.TicketNumberScale = (int)_ticketScale.Value;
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
