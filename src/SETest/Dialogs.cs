using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using SETest.Core;

namespace SETest
{
    /// <summary>Lists programmable blocks (name, grid, current script stamp) and returns the chosen one.</summary>
    class PickerForm : Form
    {
        readonly ListView _list;
        readonly List<PbBlock> _blocks;
        public PbBlock Selected { get { return _list.SelectedIndices.Count == 1 ? _blocks[_list.SelectedIndices[0]] : null; } }

        public PickerForm(string title, string info, IEnumerable<PbBlock> blocks, string okText)
        {
            _blocks = blocks.ToList();
            Theme.Dialog(this);
            Text = title; ClientSize = new System.Drawing.Size(820, 380);
            var lbl = new Label { Text = info, Dock = DockStyle.Top, Height = 46, Padding = new Padding(12, 10, 12, 0), ForeColor = Theme.Txt };
            _list = new ListView
            {
                View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Dock = DockStyle.Fill,
                BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable,
            };
            _list.Columns.Add("Block", 250); _list.Columns.Add("Grid", 200); _list.Columns.Add("Script in it now (first line stamp)", 340);
            foreach (var b in _blocks)
            {
                var it = new ListViewItem(new[] { b.DisplayName + (b.HasCustomName ? "" : "  (default name)"), b.Grid, b.ScriptSummary });
                if (b.StampCode != null) it.ForeColor = Theme.Warn;
                _list.Items.Add(it);
            }
            if (_list.Items.Count > 0) _list.Items[0].Selected = true;
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
            var ok = Theme.Button(okText, true); ok.DialogResult = DialogResult.OK;
            var cancel = Theme.Button("Cancel"); cancel.DialogResult = DialogResult.Cancel;
            bar.Controls.Add(cancel); bar.Controls.Add(ok);
            AcceptButton = ok; CancelButton = cancel;
            _list.DoubleClick += (s, e) => { if (Selected != null) { DialogResult = DialogResult.OK; Close(); } };
            Controls.Add(_list); Controls.Add(lbl); Controls.Add(bar);
        }
    }

    /// <summary>"Push to all N tagged blocks" / "Choose one" / Cancel.</summary>
    class AllOrOneForm : Form
    {
        public bool All;
        public AllOrOneForm(string bpName, string code, int n)
        {
            Theme.Dialog(this);
            Text = "Several [" + code + "] blocks"; ClientSize = new System.Drawing.Size(460, 130);
            var lbl = new Label { Text = n + " programmable blocks in " + bpName + " are tagged [" + code + "].\nPush to all of them, or choose one?", Dock = DockStyle.Top, Height = 64, Padding = new Padding(14, 14, 14, 0) };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
            var all = Theme.Button("Push to all " + n, true);
            var one = Theme.Button("Choose one…");
            var cancel = Theme.Button("Cancel"); cancel.DialogResult = DialogResult.Cancel;
            all.Click += (s, e) => { All = true; DialogResult = DialogResult.OK; };
            one.Click += (s, e) => { All = false; DialogResult = DialogResult.OK; };
            bar.Controls.Add(cancel); bar.Controls.Add(one); bar.Controls.Add(all);
            CancelButton = cancel;
            Controls.Add(lbl); Controls.Add(bar);
        }
    }

    /// <summary>Any blueprint folder, filtered by typing.</summary>
    class BlueprintChooser : Form
    {
        readonly TextBox _filter;
        readonly ListBox _list;
        readonly List<string> _names;
        public string Selected { get { return _list.SelectedItem as string; } }

        public BlueprintChooser(string root)
        {
            Theme.Dialog(this);
            Text = "Push to another blueprint"; ClientSize = new System.Drawing.Size(520, 480);
            _names = Directory.Exists(root) ? Directory.EnumerateDirectories(root).Where(d => File.Exists(Path.Combine(d, "bp.sbc"))).Select(Path.GetFileName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList() : new List<string>();
            _filter = new TextBox { Dock = DockStyle.Top, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.FixedSingle };
            _list = new ListBox { Dock = DockStyle.Fill, BackColor = Theme.Bg, ForeColor = Theme.Txt, BorderStyle = BorderStyle.None, IntegralHeight = false };
            var lbl = new Label { Text = "Type to filter. Your real blueprints are backed up before any change.", Dock = DockStyle.Top, Height = 28, Padding = new Padding(4, 6, 0, 0), ForeColor = Theme.Dim };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
            var ok = Theme.Button("Select", true); ok.DialogResult = DialogResult.OK;
            var cancel = Theme.Button("Cancel"); cancel.DialogResult = DialogResult.Cancel;
            bar.Controls.Add(cancel); bar.Controls.Add(ok);
            AcceptButton = ok; CancelButton = cancel;
            _filter.TextChanged += (s, e) => Fill();
            _list.DoubleClick += (s, e) => { if (Selected != null) { DialogResult = DialogResult.OK; Close(); } };
            Controls.Add(_list); Controls.Add(_filter); Controls.Add(lbl); Controls.Add(bar);
            Fill();
        }

        void Fill()
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var n in _names.Where(n => n.IndexOf(_filter.Text, StringComparison.OrdinalIgnoreCase) >= 0)) _list.Items.Add(n);
            _list.EndUpdate();
            if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        }
    }

    /// <summary>Asks Daniel through dialogs. Runs on the UI thread.</summary>
    class GuiDecider : IPushDecider
    {
        readonly IWin32Window _owner;
        public GuiDecider(IWin32Window owner) { _owner = owner; }

        public PbBlock PickUntagged(BlueprintFile bp, string code)
        {
            using (var f = new PickerForm("Pick a programmable block for [" + code + "] in " + bp.Name,
                "No block in " + bp.Name + " is tagged [" + code + "]. Pick one: it gets ' [" + code + "]' added to its name and is found automatically from then on.",
                bp.Pbs, "Tag and push"))
                return f.ShowDialog(_owner) == DialogResult.OK ? f.Selected : null;
        }

        public List<PbBlock> ChooseAmongTagged(BlueprintFile bp, string code, List<PbBlock> tagged)
        {
            using (var f = new AllOrOneForm(bp.Name, code, tagged.Count))
            {
                if (f.ShowDialog(_owner) != DialogResult.OK) return null;
                if (f.All) return tagged;
            }
            using (var p = new PickerForm("Choose one [" + code + "] block in " + bp.Name, "Push only to the selected block.", tagged, "Push"))
                return p.ShowDialog(_owner) == DialogResult.OK && p.Selected != null ? new List<PbBlock> { p.Selected } : null;
        }

        public bool ConfirmOverwrite(BlueprintFile bp, PbBlock pb, string otherCode, string code)
        {
            return MessageBox.Show(_owner,
                "'" + pb.DisplayName + "' in " + bp.Name + " holds a " + otherCode + " script:\n\n    " + pb.StampText + "\n\nOverwrite it with " + code + "?",
                "Overwrite another script?", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }
    }
}
