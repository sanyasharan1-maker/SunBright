using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SunBright
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (TryHandleDiagnosticCli(args))
            {
                return;
            }

            bool createdNew;
            using (var mutex = new Mutex(true, @"Global\SunBright_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                using (var form = new PopupForm())
                {
                    Application.Run();
                }
            }
        }

        private static bool TryHandleDiagnosticCli(string[] args)
        {
            if (args == null || args.Length == 0)
                return false;

            bool isDiag = false;
            bool silent = false;
            string customPath = null;

            foreach (string arg in args)
            {
                if (string.IsNullOrWhiteSpace(arg)) continue;
                string a = arg.Trim();
                if (a.Equals("--diag", StringComparison.OrdinalIgnoreCase) ||
                    a.Equals("/diag", StringComparison.OrdinalIgnoreCase) ||
                    a.Equals("-diag", StringComparison.OrdinalIgnoreCase))
                {
                    isDiag = true;
                }
                else if (a.StartsWith("--diag=", StringComparison.OrdinalIgnoreCase))
                {
                    isDiag = true;
                    customPath = a.Substring("--diag=".Length).Trim('"');
                }
                else if (a.Equals("--silent", StringComparison.OrdinalIgnoreCase) ||
                         a.Equals("/silent", StringComparison.OrdinalIgnoreCase))
                {
                    silent = true;
                }
            }

            if (!isDiag)
                return false;

            Lang.ApplyPreference(AppConfig.Load().Language);

            string outPath = !string.IsNullOrWhiteSpace(customPath)
                ? customPath
                : Path.Combine(AppConfig.GetDefaultDiagnosticDirectory(),
                    "SunBright_diag_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt");

            using (var ddc = new DdcController())
            {
                string report = ddc.RunDiagnosticReport();
                File.WriteAllText(outPath, report, Encoding.UTF8);
                if (!silent)
                {
                    Application.EnableVisualStyles();
                    MessageBox.Show(
                        Lang.S("Диагностика DDC/CI сохранена в файл:\n", "DDC/CI diagnostics saved to:\n") + outPath,
                        Lang.S("SunBright — Диагностика", "SunBright — Diagnostics"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
            return true;
        }
    }
}
