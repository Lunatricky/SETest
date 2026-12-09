using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// v12b: the "Filters…" button that sits right after the search box, and the active filters as removable labels ("Type: exact, near ✕")
    /// in the same head row. The drop-down lists every filter of the tab with check boxes; a date range uses two date pickers.
    /// </summary>
    sealed class FilterBar
    {
        public readonly Button Button;
        readonly ToolStripDropDown _drop = new ToolStripDropDown { Padding = Padding.Empty };
        ToolStripControlHost _host;
        readonly FlowLayoutPanel _chips;
        readonly FlowLayoutPanel _panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10, 8, 12, 8) };
        readonly List<KeyValuePair<FilterChoice, List<ToolStripMenuItem>>> _items = new List<KeyValuePair<FilterChoice, List<ToolStripMenuItem>>>();
        readonly Action _changed;
        DateTimePicker _from, _to;
        CheckBox _fromOn, _toOn;
        readonly Func<DateTime?> _getFrom, _getTo;
        readonly Action<DateTime?, DateTime?> _setRange;
        CheckBox _flag;
        readonly Func<bool> _getFlag;
        readonly Action<bool> _setFlag;
        readonly Action _clearAll;
        bool _syncing;

        /// <param name="chips">The flow panel of the head row; the chips are added to it right after the button.</param>
        public FilterBar(FlowLayoutPanel chips, Action changed, Action clearAll,
            Func<DateTime?> getFrom = null, Func<DateTime?> getTo = null, Action<DateTime?, DateTime?> setRange = null,
            string flagLabel = null, Func<bool> getFlag = null, Action<bool> setFlag = null)
        {
            _chips = chips;
            _changed = changed;
            _clearAll = clearAll;
            _getFrom = getFrom; _getTo = getTo; _setRange = setRange;
            _getFlag = getFlag; _setFlag = setFlag;
            Button = Theme.Button("Filters…");
            Button.AccessibleName = "Filters";
            Button.Margin = new Padding(0, 3, 8, 0);
            new ToolTip().SetToolTip(Button, "Filter the rows. The filters combine with each other and with the search.");
            Button.Click += (o, e) => ShowDropDown();
            _panel.BackColor = Theme.Panel;
            _flagLabel = flagLabel;
        }
        readonly string _flagLabel;

        public void Add(FilterChoice c)
        {
            var title = new Label { Text = c.Label, AutoSize = true, ForeColor = Theme.Dim, Font = Theme.UiBold, Margin = new Padding(0, 6, 0, 2) };
            _panel.Controls.Add(title);
            var list = new List<ToolStripMenuItem>();
            foreach (var opt in c.Options)
            {
                var cb = new CheckBox { Text = opt, AutoSize = true, ForeColor = Theme.Txt, BackColor = Theme.Panel, Margin = new Padding(12, 1, 0, 1), Tag = opt };
                var choice = c;
                cb.CheckedChanged += (o, e) =>
                {
                    if (_syncing) return;
                    if (cb.Checked) choice.Selected.Add(opt); else choice.Selected.Remove(opt);
                    Refresh();
                };
                _panel.Controls.Add(cb);
                _checks.Add(new KeyValuePair<FilterChoice, CheckBox>(c, cb));
            }
            _items.Add(new KeyValuePair<FilterChoice, List<ToolStripMenuItem>>(c, list));
        }
        readonly List<KeyValuePair<FilterChoice, CheckBox>> _checks = new List<KeyValuePair<FilterChoice, CheckBox>>();

        bool _built;
        void Build()
        {
            if (_built) return;
            _built = true;
            if (_setRange != null)
            {
                _panel.Controls.Add(new Label { Text = "Date range", AutoSize = true, ForeColor = Theme.Dim, Font = Theme.UiBold, Margin = new Padding(0, 6, 0, 2) });
                var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Panel, Margin = new Padding(12, 0, 0, 0) };
                _fromOn = new CheckBox { Text = "from", AutoSize = true, ForeColor = Theme.Txt, Margin = new Padding(0, 4, 4, 0) };
                _from = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Width = 110, Enabled = false };
                _toOn = new CheckBox { Text = "to", AutoSize = true, ForeColor = Theme.Txt, Margin = new Padding(10, 4, 4, 0) };
                _to = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Width = 110, Enabled = false };
                EventHandler upd = (o, e) =>
                {
                    if (_syncing) return;
                    _from.Enabled = _fromOn.Checked; _to.Enabled = _toOn.Checked;
                    _setRange(_fromOn.Checked ? _from.Value.Date : (DateTime?)null, _toOn.Checked ? _to.Value.Date : (DateTime?)null);
                    Refresh();
                };
                _fromOn.CheckedChanged += upd; _toOn.CheckedChanged += upd;
                _from.ValueChanged += upd; _to.ValueChanged += upd;
                row.Controls.AddRange(new Control[] { _fromOn, _from, _toOn, _to });
                _panel.Controls.Add(row);
            }
            if (_flagLabel != null)
            {
                _flag = new CheckBox { Text = _flagLabel, AutoSize = true, ForeColor = Theme.Txt, BackColor = Theme.Panel, Margin = new Padding(0, 8, 0, 1) };
                _flag.CheckedChanged += (o, e) => { if (_syncing) return; _setFlag(_flag.Checked); Refresh(); };
                _panel.Controls.Add(_flag);
            }
            var clear = Theme.Button("Clear all filters");
            clear.Margin = new Padding(0, 8, 0, 0);
            clear.Click += (o, e) => { _clearAll(); SyncChecks(); Refresh(); };
            _panel.Controls.Add(clear);
            var host = new ToolStripControlHost(_panel) { Padding = Padding.Empty, Margin = Padding.Empty };
            _host = host;
            _drop.Items.Add(host);
            _drop.BackColor = Theme.Panel;
        }

        /// <summary>The drop-down's content size: the panel plus every child with its margins (GetPreferredSize of a TopDown flow panel can be too narrow).</summary>
        Size ContentSize()
        {
            int w = 0, h = _panel.Padding.Vertical;
            foreach (Control c in _panel.Controls)
            {
                var cs = c.GetPreferredSize(Size.Empty);
                cs = new Size(Math.Max(cs.Width, c.Width), Math.Max(cs.Height, c.Height));
                w = Math.Max(w, cs.Width + c.Margin.Horizontal);
                h += cs.Height + c.Margin.Vertical;
            }
            w += _panel.Padding.Horizontal + 8;
            return new Size(Math.Max(w, 160), h);
        }

        void ShowDropDown()
        {
            Build();
            SyncChecks();
            // v12b: size the drop-down to its content (a ToolStripControlHost keeps its default 23 px width otherwise, which cuts the option texts)
            _panel.PerformLayout();
            var pref = ContentSize();
            if (_host != null) _host.Size = pref;
            _drop.AutoSize = false;
            // plus room for the drop-down's border and scroll-bar strips, which otherwise cut "Clear all filters"
            var want = new Size(pref.Width + 2 + SystemInformation.VerticalScrollBarWidth, pref.Height + 16 + SystemInformation.HorizontalScrollBarHeight);
            _drop.Size = want;
            _drop.Show(Button, new Point(0, Button.Height));
            _drop.Size = want;   // again after showing: the drop-down lays out its items when it opens
        }

        void SyncChecks()
        {
            _syncing = true;
            try
            {
                foreach (var kv in _checks) kv.Value.Checked = kv.Key.Selected.Contains((string)kv.Value.Tag);
                if (_fromOn != null)
                {
                    var f = _getFrom(); var t = _getTo();
                    _fromOn.Checked = f != null; _from.Enabled = f != null; if (f != null) _from.Value = f.Value;
                    _toOn.Checked = t != null; _to.Enabled = t != null; if (t != null) _to.Value = t.Value;
                }
                if (_flag != null) _flag.Checked = _getFlag();
            }
            finally { _syncing = false; }
        }

        /// <summary>Rebuilds the removable labels and tells the tab to refilter.</summary>
        public void Refresh()
        {
            foreach (var c in _chipControls) _chips.Controls.Remove(c);
            _chipControls.Clear();
            int at = _chips.Controls.IndexOf(Button) + 1;
            Action<string, Action> addChip = (text, remove) =>
            {
                var chip = new Label
                {
                    Text = text + "   ✕", AutoSize = true, ForeColor = Theme.Txt, BackColor = Theme.Panel, Cursor = Cursors.Hand,
                    Padding = new Padding(6, 4, 4, 4), Margin = new Padding(0, 4, 6, 0), BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Filter " + text
                };
                new ToolTip().SetToolTip(chip, "Remove this filter");
                chip.Click += (o, e) => { remove(); SyncChecks(); Refresh(); };
                _chips.Controls.Add(chip);
                _chips.Controls.SetChildIndex(chip, at++);
                _chipControls.Add(chip);
            };
            foreach (var kv in _items) if (kv.Key.Active) { var c = kv.Key; addChip(c.ChipText, () => c.Selected.Clear()); }
            if (_setRange != null && (_getFrom() != null || _getTo() != null))
            {
                var f = _getFrom(); var t = _getTo();
                addChip("Date: " + (f == null ? "…" : f.Value.ToString("yyyy-MM-dd")) + " – " + (t == null ? "…" : t.Value.ToString("yyyy-MM-dd")), () => _setRange(null, null));
            }
            if (_flag != null && _getFlag()) addChip(_flagLabel, () => _setFlag(false));
            Button.Text = _chipControls.Count == 0 ? "Filters…" : "Filters… (" + _chipControls.Count + ")";
            if (_changed != null) _changed();
        }
        readonly List<Control> _chipControls = new List<Control>();
    }
}
