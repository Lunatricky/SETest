using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// The one search box used everywhere (blueprint search, scripts search, project finder, blueprint picker). A small ✕ sits inside it on the
    /// right and shows only while there is text. Clicking it clears the text (TextChanged fires, so the filter is applied again) and puts the
    /// focus back in the box. Esc clears it too (only when there is text; an empty box lets Esc through, e.g. to close a dialog).
    /// </summary>
    sealed class SearchBox : TextBox
    {
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        const int EM_SETMARGINS = 0xD3, EC_RIGHTMARGIN = 2, EM_SETCUEBANNER = 0x1501;

        readonly Label _x;
        string _cue;

        public SearchBox(string cue = null, string accessibleName = null)
        {
            BackColor = Theme.Panel; ForeColor = Theme.Txt; BorderStyle = BorderStyle.FixedSingle;
            if (accessibleName != null) AccessibleName = accessibleName;
            _x = new Label
            {
                Text = "\u2715", Dock = DockStyle.Right, Width = 22, TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand,
                Font = new Font("Segoe UI Symbol", 8.5f), ForeColor = Theme.Dim, BackColor = Theme.Panel, Visible = false, AccessibleName = "Clear search",
            };
            _x.MouseEnter += (o, e) => _x.ForeColor = Theme.Txt;
            _x.MouseLeave += (o, e) => _x.ForeColor = Theme.Dim;
            _x.Click += (o, e) => ClearAndFocus();
            new ToolTip().SetToolTip(_x, "Clear (Esc)");
            Controls.Add(_x);
            Cue = cue;
            TextChanged += (o, e) => UpdateX();
        }

        /// <summary>The grey hint shown while the box is empty.</summary>
        public string Cue
        {
            get { return _cue; }
            set { _cue = value; if (IsHandleCreated) SendMessage(Handle, EM_SETCUEBANNER, (IntPtr)1, _cue ?? ""); }
        }

        /// <summary>True while the ✕ is showing (there is text).</summary>
        public bool ClearVisible { get { return _x.Visible; } }

        /// <summary>The ✕ itself (for tests and screenshots).</summary>
        public Control ClearButton { get { return _x; } }

        public void ClearAndFocus()
        {
            Text = "";          // raises TextChanged: whoever filters on the text applies the empty filter
            Focus();
        }

        void UpdateX()
        {
            var show = Text.Length > 0;
            if (_x.Visible == show) return;
            _x.Visible = show;
            ApplyMargin();
        }

        void ApplyMargin()
        {
            if (!IsHandleCreated) return;
            SendMessage(Handle, EM_SETMARGINS, (IntPtr)EC_RIGHTMARGIN, (IntPtr)((_x.Visible ? _x.Width : 0) << 16));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (_cue != null) SendMessage(Handle, EM_SETCUEBANNER, (IntPtr)1, _cue);
            ApplyMargin();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape && Text.Length > 0) { Text = ""; return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
