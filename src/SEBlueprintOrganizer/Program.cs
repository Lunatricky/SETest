using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    static class Program
    {
        public static string ExeDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        public static string SettingsPath { get { return Path.Combine(ExeDir, "settings.json"); } }

        [DllImport("kernel32.dll")] static extern bool FreeConsole();
        [DllImport("kernel32.dll")] static extern uint GetConsoleProcessList(uint[] list, uint count);

        [STAThread]
        static int Main(string[] args)
        {
            Log.Init(Path.Combine(ExeDir, "setest.log"));
            AppSettings s;
            bool created;
            try { s = AppSettings.Load(SettingsPath, out created); }
            catch (Exception ex)
            {
                var msg = "Could not read " + SettingsPath + ": " + ex.Message;
                Log.Error(msg);
                if (args.Length == 0) MessageBox.Show(msg, OrganizerForm.AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
                else Console.Error.WriteLine(msg);
                return 1;
            }
            if (created) Log.Info("Created default " + SettingsPath);

            if (args.Length > 0) return Cli.Run(args, s);

            // Window mode. If Explorer started us, the console belongs only to us: release it.
            try { if (GetConsoleProcessList(new uint[4], 4) <= 1) FreeConsole(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (o, e) => { Log.Error("Unhandled: " + e.Exception); MessageBox.Show(e.Exception.Message, OrganizerForm.AppTitle + " error", MessageBoxButtons.OK, MessageBoxIcon.Error); };
            Application.Run(new OrganizerForm(s));
            return 0;
        }
    }
}
