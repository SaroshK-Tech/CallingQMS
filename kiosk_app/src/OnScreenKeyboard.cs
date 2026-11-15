using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace EqmsKiosk
{
    /// <summary>
    /// Touch-friendly on-screen keyboard.  It is docked inside the settings
    /// dialog and types into <see cref="Target"/>, so a kiosk PC with only a
    /// touch screen can still fill in the server URL, texts and the PIN.
    /// </summary>
    internal sealed class OnScreenKeyboard : Panel
    {
        private const int Edge = 8;
        private const int Gap = 6;

        private readonly List<List<Button>> _rows = new List<List<Button>>();
        private readonly List<Button> _letters = new List<Button>();
        private readonly Dictionary<Button, int> _weights = new Dictionary<Button, int>();
        private Button _caseKey;
        private TextBox _target;
        private bool _upper;

        public OnScreenKeyboard()
        {
            BackColor = Color.FromArgb(240, 242, 246);
            BorderStyle = BorderStyle.FixedSingle;

            AddLetterRow("1234567890");
            AddLetterRow("qwertyuiop");
            AddLetterRow("asdfghjkl;");
            AddLetterRow("zxcvbnm.:/");

            List<Button> actions = new List<Button>();
            actions.Add(CharacterKey("-"));
            actions.Add(CharacterKey("_"));
            actions.Add(CharacterKey("@"));
            actions.Add(SpecialKey("Space", 4, OnSpace));
            actions.Add(SpecialKey("Back", 2, OnBackspace));
            actions.Add(SpecialKey("Clear", 2, OnClear));
            _caseKey = SpecialKey("ABC", 2, OnCase);
            actions.Add(_caseKey);
            _rows.Add(actions);
        }

        /// <summary>Text field that receives the typed characters.</summary>
        public TextBox Target
        {
            get { return _target; }
            set { _target = value; }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutKeys();
        }

        private void AddLetterRow(string keys)
        {
            List<Button> row = new List<Button>();
            foreach (char key in keys)
            {
                row.Add(CharacterKey(key.ToString()));
            }
            _rows.Add(row);
        }

        private Button CharacterKey(string label)
        {
            Button button = new Button();
            button.Text = label;
            button.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
            button.TabStop = false;
            button.Click += OnCharacterClick;
            if (label.Length == 1 && char.IsLetter(label[0]))
            {
                _letters.Add(button);
            }
            _weights[button] = 1;
            Controls.Add(button);
            return button;
        }

        private Button SpecialKey(string label, int weight, EventHandler onClick)
        {
            Button button = new Button();
            button.Text = label;
            button.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            button.TabStop = false;
            button.Click += onClick;
            _weights[button] = weight;
            Controls.Add(button);
            return button;
        }

        private void LayoutKeys()
        {
            if (_rows.Count == 0)
            {
                return;
            }
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
            {
                return;
            }

            int availableWidth = ClientSize.Width - Edge * 2;
            int availableHeight = ClientSize.Height - Edge * 2;
            if (availableWidth <= 0 || availableHeight <= 0)
            {
                return;
            }

            int keyHeight = (availableHeight - Gap * (_rows.Count - 1)) / _rows.Count;
            if (keyHeight < 20)
            {
                keyHeight = 20;
            }

            int y = Edge;
            foreach (List<Button> row in _rows)
            {
                int weight = 0;
                foreach (Button key in row)
                {
                    weight += _weights[key];
                }
                int gaps = (row.Count - 1) * Gap;
                int unit = (availableWidth - gaps) / Math.Max(1, weight);
                int x = Edge;
                foreach (Button key in row)
                {
                    int width = unit * _weights[key];
                    key.Bounds = new Rectangle(x, y, width, keyHeight);
                    x += width + Gap;
                }
                y += keyHeight + Gap;
            }
        }

        private void OnCharacterClick(object sender, EventArgs e)
        {
            Button button = sender as Button;
            if (button != null)
            {
                Type(button.Text);
            }
        }

        private void OnSpace(object sender, EventArgs e)
        {
            Type(" ");
        }

        private void OnCase(object sender, EventArgs e)
        {
            _upper = !_upper;
            foreach (Button letter in _letters)
            {
                letter.Text = _upper ? letter.Text.ToUpperInvariant() : letter.Text.ToLowerInvariant();
            }
            if (_caseKey != null)
            {
                _caseKey.Text = _upper ? "abc" : "ABC";
            }
        }

        private void OnBackspace(object sender, EventArgs e)
        {
            TextBox box = _target;
            if (box == null)
            {
                return;
            }

            string text = box.Text ?? "";
            int start = Math.Min(box.SelectionStart, text.Length);
            int length = Math.Min(box.SelectionLength, text.Length - start);

            if (length > 0)
            {
                box.Text = text.Remove(start, length);
            }
            else if (start > 0)
            {
                box.Text = text.Remove(start - 1, 1);
                start--;
            }
            else
            {
                return;
            }

            box.Focus();
            box.SelectionStart = start;
            box.SelectionLength = 0;
        }

        private void OnClear(object sender, EventArgs e)
        {
            TextBox box = _target;
            if (box == null)
            {
                return;
            }
            box.Clear();
            box.Focus();
        }

        private void Type(string text)
        {
            TextBox box = _target;
            if (box == null || string.IsNullOrEmpty(text))
            {
                return;
            }

            string current = box.Text ?? "";
            int start = Math.Min(box.SelectionStart, current.Length);
            int length = Math.Min(box.SelectionLength, current.Length - start);
            string next = current.Substring(0, start) + text + current.Substring(start + length);
            if (box.MaxLength > 0 && next.Length > box.MaxLength)
            {
                return;
            }

            box.Text = next;
            box.Focus();
            box.SelectionStart = start + text.Length;
            box.SelectionLength = 0;
        }
    }
}
