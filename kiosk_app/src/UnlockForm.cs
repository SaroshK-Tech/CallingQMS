using System;
using System.Drawing;
using System.Windows.Forms;

namespace EqmsKiosk
{
    /// <summary>
    /// PIN prompt shown after the hidden tap code.  It carries an on-screen
    /// numpad so the PIN can be entered on a touch screen without a keyboard;
    /// a physical keyboard keeps working at the same time.
    /// </summary>
    internal sealed class UnlockForm : Form
    {
        private const int MaxPinLength = 32;
        private const int MaxDisplayedDots = 20;

        private readonly string _pin;
        private readonly Label _dots = new Label();
        private readonly Label _error = new Label();
        private string _entry = "";

        public UnlockForm(string pin)
        {
            _pin = pin ?? "";

            Text = "EQMS service mode";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(380, 492);
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.White;
            KeyPreview = true;

            Label title = new Label();
            title.Text = "Enter the service PIN";
            title.Font = new Font("Segoe UI", 14f, FontStyle.Bold);
            title.Location = new Point(20, 16);
            title.Size = new Size(340, 28);
            Controls.Add(title);

            Label hint = new Label();
            hint.Text = "Tap the numbers (or type on a keyboard).";
            hint.ForeColor = Color.Gray;
            hint.Location = new Point(20, 46);
            hint.Size = new Size(340, 18);
            Controls.Add(hint);

            Panel display = new Panel();
            display.Location = new Point(32, 74);
            display.Size = new Size(316, 52);
            display.BackColor = Color.FromArgb(246, 248, 251);
            display.BorderStyle = BorderStyle.FixedSingle;
            Controls.Add(display);

            _dots.Dock = DockStyle.Fill;
            _dots.TextAlign = ContentAlignment.MiddleCenter;
            _dots.Font = new Font("Segoe UI", 12f, FontStyle.Regular);
            _dots.ForeColor = Color.Gray;
            _dots.Text = "PIN";
            display.Controls.Add(_dots);

            _error.ForeColor = Color.Firebrick;
            _error.TextAlign = ContentAlignment.MiddleCenter;
            _error.Location = new Point(32, 132);
            _error.Size = new Size(316, 18);
            Controls.Add(_error);

            const int keyWidth = 100;
            const int keyHeight = 56;
            const int keyGap = 8;
            const int keypadX = 32;
            const int keypadY = 160;

            string[] digits = { "1", "2", "3", "4", "5", "6", "7", "8", "9" };
            for (int i = 0; i < digits.Length; i++)
            {
                string digit = digits[i];
                Button key = KeyButton(digit, 14f);
                key.Location = new Point(
                    keypadX + (i % 3) * (keyWidth + keyGap),
                    keypadY + (i / 3) * (keyHeight + keyGap));
                key.Size = new Size(keyWidth, keyHeight);
                key.Click += delegate { Append(digit); };
                Controls.Add(key);
            }

            Button clear = KeyButton("Clear", 10.5f);
            clear.Location = new Point(keypadX, keypadY + 3 * (keyHeight + keyGap));
            clear.Size = new Size(keyWidth, keyHeight);
            clear.Click += delegate { ClearEntry(); };
            Controls.Add(clear);

            Button zero = KeyButton("0", 14f);
            zero.Location = new Point(keypadX + keyWidth + keyGap, keypadY + 3 * (keyHeight + keyGap));
            zero.Size = new Size(keyWidth, keyHeight);
            zero.Click += delegate { Append("0"); };
            Controls.Add(zero);

            Button back = KeyButton("Back", 10.5f);
            back.Location = new Point(keypadX + 2 * (keyWidth + keyGap), keypadY + 3 * (keyHeight + keyGap));
            back.Size = new Size(keyWidth, keyHeight);
            back.Click += delegate { Backspace(); };
            Controls.Add(back);

            Button ok = new Button();
            ok.Text = "Unlock";
            ok.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
            ok.Location = new Point(32, keypadY + 4 * (keyHeight + keyGap) + 10);
            ok.Size = new Size(200, 46);
            ok.BackColor = Color.FromArgb(0, 120, 212);
            ok.ForeColor = Color.White;
            ok.FlatStyle = FlatStyle.Flat;
            ok.FlatAppearance.BorderSize = 0;
            ok.Click += OnOk;
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.Font = new Font("Segoe UI", 10.5f);
            cancel.Location = new Point(240, keypadY + 4 * (keyHeight + keyGap) + 10);
            cancel.Size = new Size(108, 46);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        private static Button KeyButton(string text, float fontSize)
        {
            Button button = new Button();
            button.Text = text;
            button.Font = new Font("Segoe UI", fontSize, FontStyle.Bold);
            button.TabStop = false;
            return button;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Back)
            {
                Backspace();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (e.KeyChar == '\r' || e.KeyChar == '\n')
            {
                return;
            }
            if (!char.IsControl(e.KeyChar))
            {
                Append(e.KeyChar.ToString());
                e.Handled = true;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            UpdateDisplay();
            Focus();
        }

        private void Append(string text)
        {
            if (string.IsNullOrEmpty(text) || _entry.Length >= MaxPinLength)
            {
                return;
            }
            if (text.Length > MaxPinLength - _entry.Length)
            {
                text = text.Substring(0, MaxPinLength - _entry.Length);
            }
            _entry += text;
            _error.Text = "";
            UpdateDisplay();
        }

        private void Backspace()
        {
            if (_entry.Length == 0)
            {
                return;
            }
            _entry = _entry.Substring(0, _entry.Length - 1);
            _error.Text = "";
            UpdateDisplay();
        }

        private void ClearEntry()
        {
            _entry = "";
            _error.Text = "";
            UpdateDisplay();
        }

        private void UpdateDisplay()
        {
            if (_entry.Length == 0)
            {
                _dots.Text = "PIN";
                _dots.ForeColor = Color.Gray;
                _dots.Font = new Font("Segoe UI", 12f, FontStyle.Regular);
                return;
            }
            _dots.Text = new string('*', Math.Min(_entry.Length, MaxDisplayedDots));
            _dots.ForeColor = Color.FromArgb(32, 36, 44);
            _dots.Font = new Font("Segoe UI", 20f, FontStyle.Bold);
        }

        private void OnOk(object sender, EventArgs e)
        {
            if (_entry == _pin)
            {
                DialogResult = DialogResult.OK;
                return;
            }
            ClearEntry();
            _error.Text = "Incorrect PIN.";
            Focus();
        }
    }
}
