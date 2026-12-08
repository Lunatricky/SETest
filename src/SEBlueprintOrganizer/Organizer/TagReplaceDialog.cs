using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>Asks before a picked PB that carries another project's tag is renamed to the default name + the new tag.</summary>
    class TagReplaceDialog : QuietForm
    {
        public TagReplaceDialog(string blueprint, Project p, List<TagConflict> conflicts)
        {
            Dlg.Sizable(this, 760, 420);
            Text = "Replace another project's tag? · " + blueprint;
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            top.Controls.Add(Dlg.Title("These PBs carry another project's tag"));
            top.Controls.Add(Dlg.Note("Replace it with " + p.PbTag + "? Each PB is renamed to its default block name + " + p.PbTag + ", so the other tag goes (one script per PB). " +
                                      "The script inside the PB is not removed; use Update scripts to write " + p.Code + " into it. The blueprint is snapshotted first.", Theme.Dim, 700));
            var g = Dlg.Grid();
            OrganizerForm.AddCol(g, "num", "#", 50, DataGridViewContentAlignment.MiddleRight);
            OrganizerForm.AddCol(g, "name", "PB name now", 250);
            OrganizerForm.AddCol(g, "other", "Carries", 90);
            OrganizerForm.AddCol(g, "new", "Name after tagging", 250, fill: true);
            foreach (var c in conflicts)
            {
                var i = g.Rows.Add("#" + c.Index, c.Name, string.Join(", ", c.OtherCodes), c.NewName);
                g.Rows[i].Cells["other"].Style.ForeColor = Theme.Warn;
            }
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 8, 0, 0) };
            var yes = Theme.Button("Replace and tag with " + p.PbTag, true); yes.DialogResult = DialogResult.Yes;
            var no = Theme.Button("Cancel"); no.DialogResult = DialogResult.No;
            bottom.Controls.Add(yes); bottom.Controls.Add(no);
            CancelButton = no;
            Controls.Add(g); Controls.Add(bottom); Controls.Add(top);
        }
    }
}
