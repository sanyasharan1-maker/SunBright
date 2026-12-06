using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using SunBright;

namespace SunBrightSetup
{
    internal static class SetupProgram
    {
        private const string AppName = "SunBright";
        private const string AppVersion = "1.0.0";
        private const string UninstallRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SunBright";
        private const string RunRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string EmbeddedExeResource = "SunBright.exe";

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static int Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Lang.ApplyPreference("auto");
            Theme.ApplyPreference("auto");

            bool isUninstall = false;
            bool isSilent = false;
            foreach (string raw in args)
            {
                string a = (raw ?? "").Trim();
                if (a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase) ||
                    a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase) ||
                    a.Equals("-uninstall", StringComparison.OrdinalIgnoreCase))
                {
                    isUninstall = true;
                }
                else if (a.Equals("--silent", StringComparison.OrdinalIgnoreCase) ||
                         a.Equals("/silent", StringComparison.OrdinalIgnoreCase) ||
                         a.Equals("/S", StringComparison.OrdinalIgnoreCase) ||
                         a.Equals("-S", StringComparison.OrdinalIgnoreCase))
                {
                    isSilent = true;
                }
            }

            string exeName = Path.GetFileName(Application.ExecutablePath) ?? "";
            if (!isUninstall && exeName.Equals("uninstall.exe", StringComparison.OrdinalIgnoreCase))
                isUninstall = true;

            if (isUninstall)
                return RunUninstall(isSilent);

            return RunInstall(isSilent);
        }

        private static int RunInstall(bool silent)
        {
            string defaultDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                AppName);

            if (silent)
            {
                string err;
                if (!PerformInstall(defaultDir, true, true, false, true, out err))
                    return 1;
                return 0;
            }

            using (var form = new InstallForm(defaultDir))
            {
                Application.Run(form);
                return form.InstallSucceeded ? 0 : 1;
            }
        }

        private static int RunUninstall(bool silent)
        {
            string installDir = DetectInstalledDirectory();
            if (string.IsNullOrEmpty(installDir))
            {
                string selfDir = Path.GetDirectoryName(Application.ExecutablePath);
                if (!string.IsNullOrEmpty(selfDir) && File.Exists(Path.Combine(selfDir, "SunBright.exe")))
                    installDir = selfDir;
            }

            if (silent)
            {
                string err;
                PerformUninstall(installDir, false, out err);
                return string.IsNullOrEmpty(err) ? 0 : 1;
            }

            using (var form = new UninstallForm(installDir))
            {
                Application.Run(form);
                return form.UninstallSucceeded ? 0 : 1;
            }
        }

        internal static string DetectInstalledDirectory()
        {
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var key = hklm.OpenSubKey(UninstallRegKey, false))
                {
                    if (key != null)
                    {
                        string loc = key.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrWhiteSpace(loc))
                            return loc.Trim();
                    }
                }
            }
            catch { }
            return null;
        }

        internal static bool PerformInstall(
            string installDir,
            bool enableAutostart,
            bool startMenuShortcut,
            bool desktopShortcut,
            bool launchAfter,
            out string error)
        {
            error = null;
            try
            {
                if (string.IsNullOrWhiteSpace(installDir))
                {
                    error = Lang.S("Не указана папка установки.", "Installation folder is empty.");
                    return false;
                }

                installDir = Path.GetFullPath(installDir.Trim());
                StopRunningSunBright();

                Directory.CreateDirectory(installDir);

                string targetExe = Path.Combine(installDir, "SunBright.exe");
                ExtractEmbeddedExe(targetExe);

                string targetUninst = Path.Combine(installDir, "uninstall.exe");
                string currentSetup = Path.GetFullPath(Application.ExecutablePath);
                if (!currentSetup.Equals(Path.GetFullPath(targetUninst), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(currentSetup, targetUninst, true);
                }

                // Remove old shortcuts first, then create requested ones
                DeleteShortcuts();
                if (startMenuShortcut)
                {
                    string startDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                        AppName);
                    Directory.CreateDirectory(startDir);
                    CreateShortcut(
                        Path.Combine(startDir, AppName + ".lnk"),
                        targetExe,
                        installDir,
                        Lang.S("Управление яркостью и гаммой монитора", "Monitor brightness & gamma control"),
                        targetExe);
                    CreateShortcut(
                        Path.Combine(startDir, Lang.S("Удалить SunBright.lnk", "Uninstall SunBright.lnk")),
                        targetUninst,
                        installDir,
                        Lang.S("Удалить SunBright", "Uninstall SunBright"),
                        targetUninst,
                        "--uninstall");
                }

                if (desktopShortcut)
                {
                    string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                    if (string.IsNullOrWhiteSpace(desktopDir) || !Directory.Exists(desktopDir))
                        desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                    if (!string.IsNullOrWhiteSpace(desktopDir))
                    {
                        CreateShortcut(
                            Path.Combine(desktopDir, AppName + ".lnk"),
                            targetExe,
                            installDir,
                            Lang.S("Управление яркостью и гаммой монитора", "Monitor brightness & gamma control"),
                            targetExe);
                    }
                }

                // Register in Windows Installed Apps (Programs and Features)
                long sizeKb = 100;
                try
                {
                    long bytes = new FileInfo(targetExe).Length + new FileInfo(targetUninst).Length;
                    sizeKb = Math.Max(1, bytes / 1024);
                }
                catch { }

                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var key = hklm.CreateSubKey(UninstallRegKey))
                {
                    if (key != null)
                    {
                        key.SetValue("DisplayName", AppName, RegistryValueKind.String);
                        key.SetValue("DisplayVersion", AppVersion, RegistryValueKind.String);
                        key.SetValue("Publisher", AppName, RegistryValueKind.String);
                        key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
                        key.SetValue("DisplayIcon", targetExe + ",0", RegistryValueKind.String);
                        key.SetValue("UninstallString", "\"" + targetUninst + "\" --uninstall", RegistryValueKind.String);
                        key.SetValue("QuietUninstallString", "\"" + targetUninst + "\" --uninstall --silent", RegistryValueKind.String);
                        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                        key.SetValue("EstimatedSize", (int)sizeKb, RegistryValueKind.DWord);
                    }
                }

                // Configure autostart for current user
                ConfigureAutostart(enableAutostart, targetExe);

                if (launchAfter)
                {
                    LaunchAsNormalUser(targetExe);
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        internal static bool PerformUninstall(string installDir, bool removeUserConfig, out string error)
        {
            error = null;
            try
            {
                StopRunningSunBright();

                // Remove autostart
                try
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(RunRegKey, true))
                    {
                        if (key != null)
                            key.DeleteValue(AppName, false);
                    }
                }
                catch { }

                // Remove shortcuts
                DeleteShortcuts();

                // Remove Uninstall registry entry
                try
                {
                    using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    {
                        hklm.DeleteSubKeyTree(UninstallRegKey, false);
                    }
                }
                catch { }

                if (removeUserConfig)
                {
                    try
                    {
                        string appDataDir = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                            AppName);
                        if (Directory.Exists(appDataDir))
                            Directory.Delete(appDataDir, true);
                    }
                    catch { }
                }

                if (!string.IsNullOrWhiteSpace(installDir) && Directory.Exists(installDir))
                {
                    string exePath = Path.Combine(installDir, "SunBright.exe");
                    try { if (File.Exists(exePath)) File.Delete(exePath); } catch { }

                    string uninstPath = Path.Combine(installDir, "uninstall.exe");
                    string selfPath = Path.GetFullPath(Application.ExecutablePath);
                    if (File.Exists(uninstPath) &&
                        selfPath.Equals(Path.GetFullPath(uninstPath), StringComparison.OrdinalIgnoreCase))
                    {
                        ScheduleSelfDelete(uninstPath, installDir);
                    }
                    else
                    {
                        try { if (File.Exists(uninstPath)) File.Delete(uninstPath); } catch { }
                        try
                        {
                            if (Directory.GetFileSystemEntries(installDir).Length == 0)
                                Directory.Delete(installDir, false);
                        }
                        catch { }
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static void ExtractEmbeddedExe(string destPath)
        {
            var asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(EmbeddedExeResource))
            {
                if (s == null)
                    throw new InvalidOperationException("Embedded resource SunBright.exe not found.");

                using (var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    s.CopyTo(fs);
                }
            }
        }

        private static void StopRunningSunBright()
        {
            try
            {
                Process[] procs = Process.GetProcessesByName("SunBright");
                foreach (var p in procs)
                {
                    try
                    {
                        p.Kill();
                        p.WaitForExit(3000);
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
                if (procs.Length > 0)
                    Thread.Sleep(250);
            }
            catch { }
        }

        private static void ConfigureAutostart(bool enable, string targetExe)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegKey, true))
                {
                    if (key != null)
                    {
                        if (enable)
                            key.SetValue(AppName, "\"" + targetExe + "\"");
                        else
                            key.DeleteValue(AppName, false);
                    }
                }
            }
            catch { }

            // Mark autostart_initialized=true in %AppData%\SunBright\config.ini so SunBright won't override user's choice
            try
            {
                string cfgDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    AppName);
                Directory.CreateDirectory(cfgDir);
                string cfgPath = Path.Combine(cfgDir, "config.ini");
                if (File.Exists(cfgPath))
                {
                    var lines = new List<string>(File.ReadAllLines(cfgPath, Encoding.UTF8));
                    bool updated = false;
                    for (int i = 0; i < lines.Count; i++)
                    {
                        if (lines[i].Trim().StartsWith("autostart_initialized=", StringComparison.OrdinalIgnoreCase))
                        {
                            lines[i] = "autostart_initialized=true";
                            updated = true;
                            break;
                        }
                    }
                    if (!updated)
                        lines.Add("autostart_initialized=true");
                    File.WriteAllLines(cfgPath, lines.ToArray(), Encoding.UTF8);
                }
                else if (!enable)
                {
                    File.WriteAllText(cfgPath, "autostart_initialized=true\r\n", Encoding.UTF8);
                }
            }
            catch { }
        }

        private static void CreateShortcut(string lnkPath, string targetPath, string workDir, string description, string iconPath, string arguments = null)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            object shell = Activator.CreateInstance(shellType);
            try
            {
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workDir });
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { iconPath + ",0" });
                if (!string.IsNullOrEmpty(arguments))
                    scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { arguments });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            finally
            {
                if (Marshal.IsComObject(shell))
                    Marshal.ReleaseComObject(shell);
            }
        }

        private static void DeleteShortcuts()
        {
            string[] startMenuRoots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs)
            };
            foreach (string root in startMenuRoots)
            {
                if (string.IsNullOrWhiteSpace(root)) continue;
                try
                {
                    string folder = Path.Combine(root, AppName);
                    if (Directory.Exists(folder))
                        Directory.Delete(folder, true);
                }
                catch { }
            }

            string[] desktopRoots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            };
            foreach (string root in desktopRoots)
            {
                if (string.IsNullOrWhiteSpace(root)) continue;
                try
                {
                    string lnk = Path.Combine(root, AppName + ".lnk");
                    if (File.Exists(lnk))
                        File.Delete(lnk);
                }
                catch { }
            }
        }

        private static void LaunchAsNormalUser(string targetExe)
        {
            try
            {
                // explorer.exe runs unelevated in the active desktop session
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = "\"" + targetExe + "\"",
                    UseShellExecute = false
                });
            }
            catch
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = targetExe,
                        WorkingDirectory = Path.GetDirectoryName(targetExe),
                        UseShellExecute = true
                    });
                }
                catch { }
            }
        }

        private static void ScheduleSelfDelete(string uninstPath, string installDir)
        {
            try
            {
                string cmd = string.Format(
                    "/c ping 127.0.0.1 -n 2 >nul & del /f /q \"{0}\" & rmdir \"{1}\"",
                    uninstPath,
                    installDir);
                Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = cmd,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
            }
            catch { }
        }

        internal static Icon GetAppIcon()
        {
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { return SystemIcons.Application; }
        }
    }

    internal sealed class InstallForm : Form
    {
        public bool InstallSucceeded { get; private set; }

        private readonly TextBox _tbPath;
        private readonly CheckBox _chkAutostart;
        private readonly CheckBox _chkStartMenu;
        private readonly CheckBox _chkDesktop;
        private readonly CheckBox _chkLaunch;
        private readonly RoundedButton _btnInstall;
        private readonly RoundedButton _btnCancel;

        public InstallForm(string defaultDir)
        {
            Text = Lang.S("Установка SunBright", "SunBright Setup");
            Icon = SetupProgram.GetAppIcon();
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(460, 352);
            BackColor = Theme.FormBg;
            ForeColor = Theme.TextPrimary;
            Font = new Font("Segoe UI", 9.5f);

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 68,
                BackColor = Theme.HeaderBg,
                Padding = new Padding(18, 12, 18, 10)
            };

            var picIcon = new PictureBox
            {
                Location = new Point(18, 14),
                Size = new Size(40, 40),
                SizeMode = PictureBoxSizeMode.StretchImage,
                BackColor = Color.Transparent,
                Image = SetupProgram.GetAppIcon().ToBitmap()
            };

            var lblTitle = new Label
            {
                Text = "SunBright",
                Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(68, 11),
                AutoSize = true
            };

            var lblSub = new Label
            {
                Text = Lang.S("Управление яркостью, контрастом и гаммой монитора", "Monitor brightness, contrast & video gamma control"),
                Font = new Font("Segoe UI", 8.8f),
                ForeColor = Color.FromArgb(220, 232, 246),
                Location = new Point(69, 37),
                AutoSize = true
            };

            header.Controls.Add(picIcon);
            header.Controls.Add(lblTitle);
            header.Controls.Add(lblSub);
            Controls.Add(header);

            var card = new RoundedPanel
            {
                Location = new Point(16, 82),
                Size = new Size(428, 206),
                CornerRadius = 10,
                FillColor = Theme.CardBg,
                BorderColor = Theme.WindowBorder
            };

            var lblPath = new Label
            {
                Text = Lang.S("Папка установки:", "Destination folder:"),
                Location = new Point(16, 14),
                AutoSize = true,
                ForeColor = Theme.TextPrimary,
                BackColor = Color.Transparent
            };

            _tbPath = new TextBox
            {
                Text = defaultDir,
                Location = new Point(16, 38),
                Size = new Size(304, 25),
                BackColor = Theme.InputBg,
                ForeColor = Theme.InputFg,
                BorderStyle = BorderStyle.FixedSingle
            };

            var btnBrowse = new RoundedButton
            {
                Text = Lang.S("Обзор...", "Browse..."),
                Location = new Point(328, 36),
                Size = new Size(84, 28),
                CornerRadius = 7
            };
            btnBrowse.Click += delegate
            {
                using (var fbd = new FolderBrowserDialog())
                {
                    fbd.SelectedPath = _tbPath.Text;
                    fbd.Description = Lang.S("Выберите папку для установки SunBright", "Select SunBright installation folder");
                    if (fbd.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(fbd.SelectedPath))
                    {
                        string p = fbd.SelectedPath.TrimEnd('\\');
                        if (!p.EndsWith("\\SunBright", StringComparison.OrdinalIgnoreCase) &&
                            !p.Equals("SunBright", StringComparison.OrdinalIgnoreCase))
                        {
                            p = Path.Combine(p, "SunBright");
                        }
                        _tbPath.Text = p;
                        UpdateInstallButtonText();
                    }
                }
            };

            _chkAutostart = new CheckBox
            {
                Text = Lang.S("Запускать автоматически вместе с Windows", "Launch automatically with Windows"),
                Checked = true,
                Location = new Point(16, 78),
                AutoSize = true,
                ForeColor = Theme.TextPrimary,
                BackColor = Color.Transparent
            };

            _chkStartMenu = new CheckBox
            {
                Text = Lang.S("Создать ярлык в меню «Пуск»", "Create Start Menu shortcut"),
                Checked = true,
                Location = new Point(16, 106),
                AutoSize = true,
                ForeColor = Theme.TextPrimary,
                BackColor = Color.Transparent
            };

            _chkDesktop = new CheckBox
            {
                Text = Lang.S("Создать ярлык на Рабочем столе", "Create Desktop shortcut"),
                Checked = false,
                Location = new Point(16, 134),
                AutoSize = true,
                ForeColor = Theme.TextPrimary,
                BackColor = Color.Transparent
            };

            _chkLaunch = new CheckBox
            {
                Text = Lang.S("Запустить SunBright после установки", "Launch SunBright after installation"),
                Checked = true,
                Location = new Point(16, 162),
                AutoSize = true,
                ForeColor = Theme.TextPrimary,
                BackColor = Color.Transparent
            };

            card.Controls.Add(lblPath);
            card.Controls.Add(_tbPath);
            card.Controls.Add(btnBrowse);
            card.Controls.Add(_chkAutostart);
            card.Controls.Add(_chkStartMenu);
            card.Controls.Add(_chkDesktop);
            card.Controls.Add(_chkLaunch);
            Controls.Add(card);

            _btnInstall = new RoundedButton
            {
                Location = new Point(236, 302),
                Size = new Size(110, 34),
                CornerRadius = 8,
                Tone = ButtonTone.Accent,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            UpdateInstallButtonText();
            _btnInstall.Click += OnInstallClick;

            _btnCancel = new RoundedButton
            {
                Text = Lang.S("Отмена", "Cancel"),
                Location = new Point(354, 302),
                Size = new Size(90, 34),
                CornerRadius = 8
            };
            _btnCancel.Click += delegate { Close(); };

            Controls.Add(_btnInstall);
            Controls.Add(_btnCancel);
            AcceptButton = _btnInstall;
            CancelButton = _btnCancel;

            Load += delegate { Theme.ApplyNativeWindowStyle(this, true); };
        }

        private void UpdateInstallButtonText()
        {
            bool exists = File.Exists(Path.Combine(_tbPath.Text.Trim(), "SunBright.exe"));
            _btnInstall.Text = exists
                ? Lang.S("Обновить", "Update")
                : Lang.S("Установить", "Install");
        }

        private void OnInstallClick(object sender, EventArgs e)
        {
            _btnInstall.Enabled = false;
            _btnCancel.Enabled = false;
            Cursor = Cursors.WaitCursor;
            Application.DoEvents();

            string err;
            bool ok = SetupProgram.PerformInstall(
                _tbPath.Text,
                _chkAutostart.Checked,
                _chkStartMenu.Checked,
                _chkDesktop.Checked,
                _chkLaunch.Checked,
                out err);

            Cursor = Cursors.Default;
            if (ok)
            {
                InstallSucceeded = true;
                MessageBox.Show(
                    this,
                    Lang.S("SunBright успешно установлен в:\n", "SunBright has been installed to:\n") + _tbPath.Text.Trim(),
                    Lang.S("Установка завершена", "Installation Complete"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                Close();
            }
            else
            {
                _btnInstall.Enabled = true;
                _btnCancel.Enabled = true;
                MessageBox.Show(
                    this,
                    Lang.S("Ошибка установки:\n", "Installation failed:\n") + (err ?? "Unknown error"),
                    Lang.S("Ошибка", "Error"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }
    }

    internal sealed class UninstallForm : Form
    {
        public bool UninstallSucceeded { get; private set; }

        private readonly string _installDir;
        private readonly CheckBox _chkRemoveConfig;
        private readonly RoundedButton _btnUninstall;
        private readonly RoundedButton _btnCancel;

        public UninstallForm(string installDir)
        {
            _installDir = installDir;
            Text = Lang.S("Удаление SunBright", "Uninstall SunBright");
            Icon = SetupProgram.GetAppIcon();
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(420, 210);
            BackColor = Theme.FormBg;
            ForeColor = Theme.TextPrimary;
            Font = new Font("Segoe UI", 9.5f);

            var card = new RoundedPanel
            {
                Location = new Point(16, 16),
                Size = new Size(388, 130),
                CornerRadius = 10,
                FillColor = Theme.CardBg,
                BorderColor = Theme.WindowBorder
            };

            var lblQuestion = new Label
            {
                Text = Lang.S(
                    "Удалить SunBright с компьютера?\nПрограмма, ярлыки и автозапуск будут удалены.",
                    "Uninstall SunBright from your computer?\nThe application, shortcuts, and autostart entry will be removed."),
                Location = new Point(16, 16),
                Size = new Size(356, 52),
                ForeColor = Theme.TextPrimary,
                BackColor = Color.Transparent
            };

            _chkRemoveConfig = new CheckBox
            {
                Text = Lang.S("Также удалить настройки и расписание (AppData)", "Also remove settings and schedule (AppData)"),
                Checked = false,
                Location = new Point(16, 82),
                AutoSize = true,
                ForeColor = Theme.TextMuted,
                BackColor = Color.Transparent
            };

            card.Controls.Add(lblQuestion);
            card.Controls.Add(_chkRemoveConfig);
            Controls.Add(card);

            _btnUninstall = new RoundedButton
            {
                Text = Lang.S("Удалить", "Uninstall"),
                Location = new Point(204, 160),
                Size = new Size(102, 34),
                CornerRadius = 8,
                Tone = ButtonTone.Accent,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            _btnUninstall.Click += OnUninstallClick;

            _btnCancel = new RoundedButton
            {
                Text = Lang.S("Отмена", "Cancel"),
                Location = new Point(314, 160),
                Size = new Size(90, 34),
                CornerRadius = 8
            };
            _btnCancel.Click += delegate { Close(); };

            Controls.Add(_btnUninstall);
            Controls.Add(_btnCancel);
            AcceptButton = _btnUninstall;
            CancelButton = _btnCancel;

            Load += delegate { Theme.ApplyNativeWindowStyle(this, true); };
        }

        private void OnUninstallClick(object sender, EventArgs e)
        {
            _btnUninstall.Enabled = false;
            _btnCancel.Enabled = false;
            string err;
            bool ok = SetupProgram.PerformUninstall(_installDir, _chkRemoveConfig.Checked, out err);
            if (ok)
            {
                UninstallSucceeded = true;
                MessageBox.Show(
                    this,
                    Lang.S("SunBright полностью удалён.", "SunBright has been uninstalled."),
                    Lang.S("Удаление завершено", "Uninstall Complete"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                Close();
            }
            else
            {
                _btnUninstall.Enabled = true;
                _btnCancel.Enabled = true;
                MessageBox.Show(
                    this,
                    Lang.S("Ошибка удаления:\n", "Uninstall failed:\n") + (err ?? "Unknown error"),
                    Lang.S("Ошибка", "Error"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }
    }
}
