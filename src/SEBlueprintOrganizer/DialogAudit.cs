using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// v12 rule: every dialog that offers actions has an explicit Cancel button, and Esc / the title-bar ✕ are Cancel (CancelButton set).
    /// Cancel does nothing. Cancel is never the default (blue / Enter) button unless the action is destructive.
    /// A dialog whose only button dismisses it (a results view) may say Close. Used by <c>bpo dialog-audit</c>.
    /// </summary>
    static class DialogAudit
    {
        public sealed class Row
        {
            public string Name, Title, Buttons, Problem;
            public bool OffersActions, HasCancel, EscIsCancel, CancelIsDefault;
        }

        /// <summary>
        /// v12c: head-row layout. On Duplicates, History and Projections (with and without filter labels) every button in the head row shares the
        /// same Top and Height, and the search box and the filter labels are vertically centred on the buttons (within ±1 px). Prints the values.
        /// </summary>
        static int HeadRowCheck(OrganizerForm f)
        {
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-20000, 100);
            f.ShowInTaskbar = false;
            f.Size = new Size(2400, 900);   // wide, so a head row does not wrap to a second line
            var _ = f.Handle;   // lays out without showing the window
            var bad = 0; var rows = 0;
            foreach (var tab in new[] { "dup", "hist", "proj" })
            {
                f.ShowTab(tab);
                f.PerformLayout();
                var bar = HeadBarOf(f, tab);
                if (bar == null) { Console.WriteLine("FAIL  head row " + tab + ": button row not found"); bad++; continue; }
                foreach (var withChips in new[] { false, true })
                {
                    SetChips(f, tab, withChips);
                    bar.PerformLayout();
                    rows++;
                    bad += CheckRow(tab + (withChips ? " (with filter labels)" : ""), bar);
                }
                SetChips(f, tab, false);
            }
            Console.WriteLine(rows + " head rows checked, " + bad + " break the head-row rule");
            return bad;
        }

        static FlowLayoutPanel HeadBarOf(OrganizerForm f, string tab)
        {
            var name = tab == "dup" ? "_dupSearch" : tab == "hist" ? "_histSearch" : "_projSearch";
            var sb = Field(f, name) as Control;
            return sb == null ? null : sb.Parent as FlowLayoutPanel;
        }

        static object Field(object o, string name)
        {
            var fi = o.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            return fi == null ? null : fi.GetValue(o);
        }

        /// <summary>Turns on one filter of the tab (so its removable label shows) or clears them.</summary>
        static void SetChips(OrganizerForm f, string tab, bool on)
        {
            var filters = Field(f, tab == "dup" ? "_dupFilters" : tab == "hist" ? "_histFilters" : "_projFilters");
            var fb = Field(f, tab == "dup" ? "_dupFilterBar" : tab == "hist" ? "_histFilterBar" : "_projFilterBar");
            if (filters == null || fb == null) return;
            var choiceName = tab == "dup" ? "Type" : tab == "hist" ? "Action" : "Depth";
            var choice = filters.GetType().GetField(choiceName).GetValue(filters);
            var sel = (HashSet<string>)choice.GetType().GetField("Selected").GetValue(choice);
            var opts = (System.Collections.IList)choice.GetType().GetField("Options").GetValue(choice);
            sel.Clear();
            if (on && opts.Count > 0) sel.Add((string)opts[opts.Count - 1]);
            fb.GetType().GetMethod("Refresh", Type.EmptyTypes).Invoke(fb, null);
        }

        /// <summary>The control's own Visible setting (Control.Visible is also false while the window is not shown).</summary>
        static bool OwnVisible(Control c)
        {
            var m = typeof(Control).GetMethod("GetState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            return m == null || (bool)m.Invoke(c, new object[] { 2 });
        }

        static int CheckRow(string name, FlowLayoutPanel bar)
        {
            var buttons = new List<Control>(); var shorter = new List<Control>();
            foreach (Control c in bar.Controls)
            {
                if (!OwnVisible(c)) continue;
                if (c is Button) buttons.Add(c); else shorter.Add(c);
            }
            var problems = new List<string>();
            var vals = new List<string>();
            if (buttons.Count == 0) problems.Add("no buttons");
            else
            {
                var top = buttons[0].Top; var h = buttons[0].Height;
                foreach (var b in buttons)
                {
                    vals.Add(b.Text + " top " + b.Top + " h " + b.Height);
                    if (b.Top != top) problems.Add("button '" + b.Text + "' top " + b.Top + " differs from " + top);
                    if (b.Height != h) problems.Add("button '" + b.Text + "' height " + b.Height + " differs from " + h);
                }
                var centre = top + h / 2.0;
                foreach (var c in shorter)
                {
                    if (c.Height >= h) continue;
                    if (c.Top < top - 1) continue;   // a wrapped second line of filter labels
                    var cc = c.Top + c.Height / 2.0;
                    var label = c is SearchBox ? "search box" : "'" + c.Text.Trim() + "'";
                    vals.Add(label + " top " + c.Top + " h " + c.Height + " centre off " + (cc - centre).ToString("+0.#;-0.#;0"));
                    if (Math.Abs(cc - centre) > 1) problems.Add(label + " is not centred (off by " + (cc - centre).ToString("0.#") + " px)");
                }
            }
            Console.WriteLine((problems.Count == 0 ? "ok    " : "FAIL  ") + "head row " + name + ": " + string.Join(" | ", vals)
                + (problems.Count == 0 ? "" : "\n        " + string.Join("; ", problems)));
            return problems.Count == 0 ? 0 : 1;
        }

        public static IEnumerable<Button> Buttons(Control root)
        {
            foreach (Control c in root.Controls)
            {
                var b = c as Button;
                if (b != null) yield return b;
                foreach (var x in Buttons(c)) yield return x;
            }
        }

        static bool IsDismiss(Button b) { var t = b.Text ?? ""; return t == "Cancel" || t == "Close" || t.Contains("Back to library"); }

        /// <summary>Buttons inside the dialog that are not on its button row (add tag, browse, scan, select all...).</summary>
        static bool IsToolButton(Button b)
        {
            var t = b.Text ?? "";
            return t.StartsWith("+") || t.StartsWith("Browse") || t.StartsWith("Scan") || t.StartsWith("Change") || t.StartsWith("Re-check") || t.StartsWith("Pick PB") || t.StartsWith("Select all") || t.StartsWith("Select none") || t.StartsWith("Copy report") || t == "Compare" || t == "Run static test" || t == "Abort";
        }

        public static Row Check(string name, Form f, bool destructiveDefaultAllowed = false, bool displayOnly = false)
        {
            var buttons = Buttons(f).Where(b => b is Button).Distinct().ToList();
            var dismiss = buttons.Where(IsDismiss).ToList();
            var actions = buttons.Where(b => !IsDismiss(b) && !IsToolButton(b)).ToList();
            var r = new Row
            {
                Name = name,
                Title = f.Text,
                Buttons = string.Join(" | ", buttons.Select(b => b.Text)),
                OffersActions = actions.Count > 0,
                HasCancel = buttons.Any(b => b.Text == "Cancel"),
                EscIsCancel = f.CancelButton != null,
                CancelIsDefault = f.AcceptButton != null && IsDismiss(f.AcceptButton as Button),
            };
            var problems = new List<string>();
            if (dismiss.Count == 0) problems.Add("no Cancel button");
            if (f.CancelButton == null) problems.Add("Esc / ✕ are not Cancel (no CancelButton)");
            if (actions.Count > 0 && !r.HasCancel && !displayOnly) problems.Add("offers actions but no button labelled Cancel");
            if (r.CancelIsDefault && actions.Count > 0 && !destructiveDefaultAllowed) problems.Add("Cancel is the default button");
            r.Problem = problems.Count == 0 ? null : string.Join("; ", problems);
            return r;
        }

        /// <summary>Null when the dialog follows the rule, else what is wrong.</summary>
        public static string Problem(Form f) { return Check("", f).Problem; }

        /// <summary>
        /// Builds every dialog of the app (never shown) with dummy data in a sandbox folder and checks the Cancel rule.
        /// Returns 0 when all follow the rule.
        /// </summary>
        public static int Run(AppSettings s)
        {
            var sandbox = Path.Combine(Path.GetTempPath(), "bpo-dialog-audit");
            var bpDir = Path.Combine(sandbox, "Blueprints", "local", "Sample");
            Directory.CreateDirectory(bpDir);
            var p = new Pusher(s);
            var index = new BlueprintIndex(Path.Combine(sandbox, "bpindex.json"), Path.Combine(sandbox, "Blueprints", "local"));
            var e = new BpEntry { Name = "Sample", Path = bpDir, RelPath = "Sample" };
            var rows = new List<Row>();
            OrganizerForm f = null;
            Func<OrganizerForm> form = () => f ?? (f = new OrganizerForm(s));

            void Try(string name, Func<Form> make, bool destructive = false, bool displayOnly = false)
            {
                try
                {
                    using (var d = make()) rows.Add(Check(name, d, destructive, displayOnly));
                }
                catch (Exception ex)
                {
                    var inner = ex;
                    while (inner is System.Reflection.TargetInvocationException && inner.InnerException != null) inner = inner.InnerException;
                    rows.Add(new Row { Name = name, Problem = "could not be built: " + inner.GetType().Name + ": " + inner.Message });
                }
            }

            var cd = typeof(ChoiceDialog);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            Try("ChoiceDialog: Yes / Cancel", () => (Form)Activator.CreateInstance(cd, flags, null, new object[] { "Snapshot and delete?", "Delete 3 blueprints?", false, new[] { ChoiceDialog.Action("Delete", DialogResult.Yes) } }, null));
            Try("ChoiceDialog: destructive, Cancel is the default", () => (Form)Activator.CreateInstance(cd, flags, null, new object[] { "Snapshot and delete?", "Delete 3 blueprints?", true, new[] { ChoiceDialog.Action("Snapshot and delete", DialogResult.Yes) } }, null), true);
            Try("ChoiceDialog: three choices (Replace tags?)", () => (Form)Activator.CreateInstance(cd, flags, null, new object[] { "Replace tags?", "Some PBs carry another tag.", false, new[] { ChoiceDialog.Action("Replace", DialogResult.Yes), ChoiceDialog.Action("Leave those PBs out", DialogResult.No) } }, null));
            Try("Clean up first? (CleanupAdviceDialog)", () => new CleanupAdviceDialog(new CleanupAdvice { ExactGroups = 1, ExactCopies = 1, NestedBlueprints = 1 }));
            Try("Tag replace (TagReplaceDialog)", () => new TagReplaceDialog("Sample", new Project(s, sandbox, new Manifest { Code = "FS" }), new List<TagConflict>()));
            Try("Pick programmable blocks (PickerForm)", () => new PickerForm("Pick", "Pick the PBs", new List<PbInfo>(), "OK"));
            Try("Push to all or one (AllOrOneForm)", () => new AllOrOneForm("Sample", "[FS]", 2));
            Try("Blueprint chooser / Families (BlueprintChooser)", () => new BlueprintChooser(index, new List<Project>()));
            Try("Families (BlueprintChooser, families mode)", () => new BlueprintChooser(index, new List<Project>(), p, null, null, true));
            Try("New project (NewProjectForm)", () => new NewProjectForm(sandbox, s));
            Try("Make test copy (CopyTestForm)", () => new CopyTestForm(new List<Project>(), null, "Sample", "TEST-"));
            Try("Notes file (SidecarForm)", () => new SidecarForm(p, index, bpDir, new List<Project>(), null));
            Try("Check / apply setup (SetupForm)", () => new SetupForm(p, bpDir, null));
            Try("Delete older versions: date (Families dialog)", () => BlueprintChooser.OlderThanDialog("Sample family", DateTime.Today));
            Try("Missing notes files (MissingSidecarsForm)", () => new MissingSidecarsForm(p, index));
            Try("Find projects (ProjectFinderDialog)", () => new ProjectFinderDialog(s));
            Try("Move (MoveDialog)", () => new MoveDialog(e, new List<string> { "Ships" }));
            Try("Update scripts (UpdateDialog)", () => new UpdateDialog(form(), new List<BpEntry> { e }, (List<string>)null));
            Try("Tests (TestsDialog)", () => new TestsDialog(form(), e, null));
            Try("Assign script (AssignScriptDialog)", () => new AssignScriptDialog(form(), e, null));
            Try("Projections (ProjectionsDialog)", () => new ProjectionsDialog(form(), e));
            Try("Compare (CompareDialog)", () => new CompareDialog(form(), e, null, null));
            Try("Find blueprints (FindGridsDialog)", () => new FindGridsDialog(form(), new FindResult { Script = new ScriptSource { Title = "Sample", Text = "" } }));
            Try("Find blueprints for all Workshop scripts (FindAllDialog)", () => new FindAllDialog(form(), new BulkFindResult()));
            Try("Results (ResultsDialog, display only)", () => new ResultsDialog(new List<GridUpdateResult>()), false, true);
            Try("Static test summary (StaticSummaryDialog, display only)", () => new StaticSummaryDialog(new List<StaticReport>()), false, true);

            var headBad = 0;
            try { headBad = HeadRowCheck(form()); }
            catch (Exception ex) { Console.WriteLine("FAIL  head rows could not be checked: " + ex.GetType().Name + ": " + ex.Message); headBad = 1; }

            try { if (f != null) { f.Dispose(); } } catch { }

            int bad = 0;
            foreach (var r in rows)
            {
                var ok = r.Problem == null;
                if (!ok) bad++;
                Console.WriteLine((ok ? "ok    " : "FAIL  ") + r.Name + (string.IsNullOrEmpty(r.Title) ? "" : "  [" + r.Title + "]")
                    + (string.IsNullOrEmpty(r.Buttons) ? "" : "\n        buttons: " + r.Buttons)
                    + (ok ? "" : "\n        " + r.Problem));
            }
            Console.WriteLine(rows.Count + " dialogs checked, " + bad + " break the Cancel rule");
            return bad == 0 && headBad == 0 ? 0 : 1;
        }
    }
}
