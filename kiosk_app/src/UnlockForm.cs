using System;
using System.Drawing;
using System.Windows.Forms;

namespace EqmsKiosk
{
    /// <summary>PIN prompt shown after the hidden tap code.</summary>
    internal sealed class UnlockForm : Form
    {
        private readonly string _pin;
        private readonly TextBox _input = new TextBox();
        private readonly Label _error = new Label();

        public UnlockForm(string pin)
        {
            _pin = pin ?? "";

            Text = "EQMS service mode";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(380, 176);
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.White;

            Label title = new Label();
            title.Text = "Enter the service PIN";
            title.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
            title.Location = new Point(20, 18);
            title.Size = new Size(340, 26);
            Controls.Add(title);

            _input.Location = new Point(20, 52);
            _input.Size = new Size(340, 28);
            _input.Font = new Font("Segoe UI", 12f);
            _input.PasswordChar = '*';
            _input.MaxLength = 32;
            Controls.Add(_input);

            _error.ForeColor = Color.Firebrick;
            _error.Location = new Point(20, 84);
            _error.Size = new Size(340, 20);
            Controls.Add(_error);

            Button ok = new Button();
            ok.Text = "Unlock";
            ok.Location = new Point(180, 116);
            ok.Size = new Size(85, 32);
            ok.Click += OnOk;
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.Location = new Point(275, 116);
            cancel.Size = new Size(85, 32);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _input.Focus();
        }

        private void OnOk(object sender, EventArgs e)
        {
            if (_input.Text == _pin)
            {
                DialogResult = DialogResult.OK;
                return;
            }
            _error.Text = "Incorrect PIN.";
            _input.Clear();
            _input.Focus();
        }
    }
}
