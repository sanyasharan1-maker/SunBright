using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SunBright
{
    public sealed class PopupForm : Form, IMessageFilter
    {
        private sealed class MonitorEntry
        {
            public string MonitorId;
            public string GdiDeviceName;
            public string FriendlyName;
            public string ConnectionType;
            public int Brightness;
            public int Contrast;
            public int VideoBrightness;
            public bool Connected;
            public bool ManualOverride;
            public int OverrideHour;
            public int LastAppliedScheduleBrightness = -1;
            public int LastAppliedScheduleContrast = -1;
            public int LastAppliedScheduleVideo = int.MinValue;
        }

        private sealed class TargetComboItem
        {
            public string TargetId;
            public string DisplayText;
            public override string ToString() { return DisplayText; }
        }

        private readonly AppConfig _config;
        private readonly DdcController _ddc;
        private readonly List<string> _logs = new List<string>();
        private readonly object _logLock = new object();
        private readonly List<MonitorEntry> _monitors = new List<MonitorEntry>();

        private NotifyIcon _trayIcon;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _menuAutoItem;
        private ToolStripMenuItem _menuApplyNow;
        private ToolStripMenuItem _menuRescan;
        private ToolStripMenuItem _menuSettings;
        private ToolStripMenuItem _menuLog;
        private ToolStripMenuItem _menuDiag;
        private ToolStripMenuItem _menuExit;

        private Panel _headerPanel;
        private Panel _monitorBar;
        private RoundedPanel _slidersPanel;
        private RoundedPanel _schedPanel;

        private ModernVerticalSlider _tbBrightness;
        private ModernVerticalSlider _tbContrast;
        private ModernVerticalSlider _tbVideo;

        private Label _lblTitle;
        private Label _lblBrightnessCaption;
        private Label _lblContrastCaption;
        private Label _lblVideoCaption;
        private RoundedBadge _lblBrightnessVal;
        private RoundedBadge _lblContrastVal;
        private RoundedBadge _lblVideoVal;
        private Label _lblScheduleInfo;
        private Label _lblStatus;

        private RoundedButton _btnRescan;
        private RoundedButton _btnAutoResume;
        private RoundedButton _btnNight;
        private RoundedButton _btnReset;
        private RoundedButton _btnLog;
        private RoundedButton _btnSettings;
        private ToolTip _mainToolTip;

        private System.Windows.Forms.Timer _scheduleTimer;
        private System.Windows.Forms.Timer _wakeApplyTimer;
        private System.Windows.Forms.Timer _postVerifyTimer;

        private IntPtr _powerNotifyHandle = IntPtr.Zero;
        private bool _suppressSliderEvents;
        private DateTime _lastDeactivateUtc = DateTime.MinValue;
        private DateTime _wakeTargetUtc = DateTime.MinValue;
        private bool _modalOpen;
        private bool _isDisplayOff;
        private int _wakeRetryLeft;
        private Icon _generatedIcon;
        private string _selectedTargetId = "ALL";
        private string _lastMonitorSignature = "";
        private bool _dwmRounded;

        private static readonly Guid GUID_CONSOLE_DISPLAY_STATE = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");
        private const int WM_SETTINGCHANGE = 0x001A;
        private const int WM_POWERBROADCAST = 0x0218;
        private const int WM_DISPLAYCHANGE = 0x007E;
        private const int WM_MOUSEWHEEL = 0x020A;
        private const int PBT_APMRESUMESUSPEND = 0x0007;
        private const int PBT_APMRESUMEAUTOMATIC = 0x0012;
        private const int PBT_POWERSETTINGCHANGE = 0x8013;

        [StructLayout(LayoutKind.Sequential)]
        private struct POWERBROADCAST_SETTING
        {
            public Guid PowerSetting;
            public int DataLength;
            public byte Data;
        }

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid PowerSettingGuid, int Flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterPowerSettingNotification(IntPtr Handle);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        public PopupForm()
        {
            _config = AppConfig.Load();
            Lang.ApplyPreference(_config.Language);
            Theme.ApplyPreference(_config.ThemeMode);
            _selectedTargetId = string.IsNullOrWhiteSpace(_config.SelectedTargetId) ? "ALL" : _config.SelectedTargetId;

            _ddc = new DdcController();
            _ddc.OnLog += AddLog;
            _ddc.OnConnectionStatusChanged += OnDdcStatusChanged;
            _ddc.OnCommandCompleted += OnDdcCommandCompleted;

            BuildUi();
            BuildTray();

            IntPtr h = this.Handle;
            Guid g = GUID_CONSOLE_DISPLAY_STATE;
            _powerNotifyHandle = RegisterPowerSettingNotification(h, ref g, 0);

            SystemEvents.PowerModeChanged += OnSystemPowerModeChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            _scheduleTimer = new System.Windows.Forms.Timer { Interval = 20000 };
            _scheduleTimer.Tick += delegate { EvaluateSchedule(false); };
            _scheduleTimer.Start();

            _wakeApplyTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _wakeApplyTimer.Tick += OnWakeApplyTimerTick;

            _postVerifyTimer = new System.Windows.Forms.Timer { Interval = 6000 };
            _postVerifyTimer.Tick += OnPostVerifyTimerTick;

            Application.AddMessageFilter(this);

            AutostartHelper.EnsureDefaultAutostart(_config, Application.ExecutablePath);
            ApplyThemeToUi();
            AddLog(Lang.S("SunBright запущен.", "SunBright started."));
            InitializeMonitorStateOnStart();
        }

        private void BuildUi()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(340, 390);
            BackColor = Color.FromArgb(245, 247, 250);
            Font = new Font("Segoe UI", 9F, FontStyle.Regular);

            _headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 38,
                Padding = new Padding(0, 5, 6, 5),
                BackColor = Theme.HeaderBg
            };

            _lblTitle = new Label
            {
                Text = "SunBright",
                ForeColor = Color.White,
                Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold),
                AutoSize = false,
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(12, 0, 0, 0)
            };

            _btnRescan = new RoundedButton
            {
                Text = "↻",
                Tone = ButtonTone.HeaderIcon,
                CornerRadius = 7,
                Width = 30,
                Dock = DockStyle.Right,
                TabStop = false,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold)
            };
            _btnRescan.Click += delegate { RescanFromMonitor(); };
            _mainToolTip = new ToolTip();
            _mainToolTip.SetToolTip(_btnRescan, Lang.S("Перечитать мониторы и значения (DDC/CI)", "Rescan monitors and values (DDC/CI)"));

            _headerPanel.Controls.Add(_lblTitle);
            _headerPanel.Controls.Add(_btnRescan);

            // Панель выбора мониторов (отображается только при 2+ мониторах)
            _monitorBar = new Panel
            {
                Location = new Point(10, 44),
                Size = new Size(320, 30),
                BackColor = Theme.FormBg,
                Visible = false
            };

            _slidersPanel = new RoundedPanel
            {
                Location = new Point(10, 46),
                Size = new Size(320, 232),
                CornerRadius = 10,
                FillColor = Theme.CardBg,
                BorderColor = Theme.WindowBorder
            };

            _tbBrightness = CreateVerticalColumn(_slidersPanel, 12, Lang.S("Яркость", "Brightness"), 0, 100, _config.LastBrightness, out _lblBrightnessCaption, out _lblBrightnessVal, OnBrightnessSliderChanged);
            _tbContrast = CreateVerticalColumn(_slidersPanel, 116, Lang.S("Контраст", "Contrast"), 0, 100, _config.LastContrast, out _lblContrastCaption, out _lblContrastVal, OnContrastSliderChanged);
            _tbVideo = CreateVerticalColumn(_slidersPanel, 220, Lang.S("Гамма видео", "Video Gamma"), -50, 50, _config.LastVideoBrightness, out _lblVideoCaption, out _lblVideoVal, OnVideoSliderChanged);
            _tbVideo.CenterOrigin = true;

            _schedPanel = new RoundedPanel
            {
                Location = new Point(10, 284),
                Size = new Size(320, 34),
                CornerRadius = 8,
                FillColor = Theme.SubCardBg,
                BorderColor = Theme.WindowBorder
            };

            _lblScheduleInfo = new Label
            {
                Location = new Point(8, 7),
                Size = new Size(226, 20),
                ForeColor = Theme.TextSched,
                BackColor = Theme.SubCardBg,
                Font = new Font("Segoe UI", 8.5F),
                Text = Lang.S("Расписание...", "Schedule...")
            };

            _btnAutoResume = new RoundedButton
            {
                Text = Lang.S("Авто", "Auto"),
                Location = new Point(238, 4),
                Size = new Size(74, 26),
                Tone = ButtonTone.Success,
                CornerRadius = 7,
                Font = new Font("Segoe UI Semibold", 8.5F),
                Visible = false
            };
            _btnAutoResume.Click += delegate
            {
                foreach (var m in GetTargetMonitors())
                    m.ManualOverride = false;
                EvaluateSchedule(true);
            };

            _schedPanel.Controls.Add(_lblScheduleInfo);
            _schedPanel.Controls.Add(_btnAutoResume);

            _btnNight = new RoundedButton
            {
                Text = Lang.S("☾ Ночь", "☾ Night"),
                Location = new Point(10, 326),
                Size = new Size(74, 30),
                CornerRadius = 8
            };
            _btnNight.Click += OnNightClicked;
            _mainToolTip.SetToolTip(_btnNight, Lang.S("Ночной режим (0 / 30 / -14)", "Night mode (0 / 30 / -14)"));

            _btnReset = new RoundedButton
            {
                Text = Lang.S("Сброс", "Reset"),
                Location = new Point(90, 326),
                Size = new Size(66, 30),
                CornerRadius = 8
            };
            _btnReset.Click += OnResetClicked;
            _mainToolTip.SetToolTip(_btnReset, Lang.S("Сброс (80 / 50 / 0)", "Reset (80 / 50 / 0)"));

            _btnLog = new RoundedButton
            {
                Text = Lang.S("Лог", "Log"),
                Location = new Point(162, 326),
                Size = new Size(52, 30),
                CornerRadius = 8
            };
            _btnLog.Click += delegate { ShowLogWindow(false); };

            _btnSettings = new RoundedButton
            {
                Text = Lang.S("Настройки...", "Settings..."),
                Location = new Point(220, 326),
                Size = new Size(110, 30),
                Tone = ButtonTone.Accent,
                CornerRadius = 8
            };
            _btnSettings.Click += delegate { OpenSettings(); };

            _lblStatus = new Label
            {
                Location = new Point(10, 364),
                Size = new Size(320, 20),
                Font = new Font("Segoe UI", 8.2F),
                AutoEllipsis = true,
                ForeColor = Theme.TextMuted,
                Text = Lang.S("DDC/CI: ожидание...", "DDC/CI: waiting...")
            };

            Controls.Add(_headerPanel);
            Controls.Add(_monitorBar);
            Controls.Add(_slidersPanel);
            Controls.Add(_schedPanel);
            Controls.Add(_btnNight);
            Controls.Add(_btnReset);
            Controls.Add(_btnLog);
            Controls.Add(_btnSettings);
            Controls.Add(_lblStatus);

            KeyPreview = true;
            KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) Hide();
            };

            FormClosing += delegate (object s, FormClosingEventArgs e)
            {
                if (e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    Hide();
                }
            };

            Deactivate += delegate
            {
                if (_modalOpen) return;
                _lastDeactivateUtc = DateTime.UtcNow;
                Hide();
            };

            Paint += delegate (object s, PaintEventArgs e)
            {
                if (!_dwmRounded)
                {
                    using (var pen = new Pen(Theme.WindowBorder))
                    {
                        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
                    }
                }
            };
        }

        private ModernVerticalSlider CreateVerticalColumn(Panel parent, int x, string title, int min, int max, int initial, out Label captionLabel, out RoundedBadge valueBadge, EventHandler onChanged)
        {
            var lblCaption = new Label
            {
                Text = title,
                Location = new Point(x - 5, 8),
                Size = new Size(100, 20),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI Semibold", 8.5F),
                ForeColor = Theme.TextMuted,
                BackColor = Theme.CardBg
            };

            var tb = new ModernVerticalSlider
            {
                Minimum = min,
                Maximum = max,
                Value = Clamp(initial, min, max),
                Location = new Point(x + 25, 32),
                Size = new Size(40, 162),
                BackColor = Theme.CardBg
            };
            tb.ValueChanged += onChanged;

            var badge = new RoundedBadge
            {
                Text = tb.Value.ToString(),
                Location = new Point(x + 15, 198),
                Size = new Size(60, 22),
                CornerRadius = 7,
                FillColor = Theme.BadgeBg,
                BorderColor = Theme.WindowBorder,
                ForeColor = Theme.BadgeFg,
                Font = new Font("Segoe UI Semibold", 9.5F)
            };

            parent.Controls.Add(lblCaption);
            parent.Controls.Add(tb);
            parent.Controls.Add(badge);

            captionLabel = lblCaption;
            valueBadge = badge;
            return tb;
        }

        private void BuildTray()
        {
            _generatedIcon = CreateTrayIcon();
            _trayMenu = new ContextMenuStrip();

            _menuAutoItem = new ToolStripMenuItem(Lang.S("Автояркость по расписанию", "Auto brightness schedule"))
            {
                CheckOnClick = true,
                Checked = _config.ScheduleEnabled
            };
            _menuAutoItem.CheckedChanged += delegate
            {
                _config.ScheduleEnabled = _menuAutoItem.Checked;
                foreach (var m in _monitors) m.ManualOverride = false;
                _config.Save();
                if (_config.ScheduleEnabled) EvaluateSchedule(true);
                else UpdateScheduleLabel();
            };

            _menuApplyNow = new ToolStripMenuItem(Lang.S("Применить график сейчас", "Apply schedule now"));
            _menuApplyNow.Click += delegate
            {
                foreach (var m in _monitors) m.ManualOverride = false;
                _config.ScheduleEnabled = true;
                _menuAutoItem.Checked = true;
                _config.Save();
                EvaluateSchedule(true);
            };

            _menuRescan = new ToolStripMenuItem(Lang.S("Переподключить мониторы (DDC/CI)", "Rescan monitors (DDC/CI)"));
            _menuRescan.Click += delegate { RescanFromMonitor(); };

            _menuSettings = new ToolStripMenuItem(Lang.S("Настройки...", "Settings..."));
            _menuSettings.Click += delegate { OpenSettings(); };

            _menuLog = new ToolStripMenuItem(Lang.S("Лог и диагностика...", "Log & Diagnostics..."));
            _menuLog.Click += delegate { ShowLogWindow(false); };

            _menuDiag = new ToolStripMenuItem(Lang.S("Снять отчёт о мониторе (DDC/CI)...", "Run monitor diagnostic report (DDC/CI)..."));
            _menuDiag.Click += delegate { ShowLogWindow(true); };

            _menuExit = new ToolStripMenuItem(Lang.S("Выход", "Exit"));
            _menuExit.Click += delegate { ExitApp(); };

            _trayMenu.Items.Add(_menuAutoItem);
            _trayMenu.Items.Add(_menuApplyNow);
            _trayMenu.Items.Add(_menuRescan);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_menuSettings);
            _trayMenu.Items.Add(_menuLog);
            _trayMenu.Items.Add(_menuDiag);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_menuExit);

            _trayIcon = new NotifyIcon
            {
                Icon = _generatedIcon,
                Text = "SunBright",
                Visible = true,
                ContextMenuStrip = _trayMenu
            };

            _trayIcon.MouseClick += delegate (object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    if ((DateTime.UtcNow - _lastDeactivateUtc).TotalMilliseconds < 250)
                        return;
                    if (Visible) Hide();
                    else ShowNearTray();
                }
            };
        }

        private void ShowNearTray()
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int x = wa.Right - Width - 12;
            int y = wa.Bottom - Height - 12;
            if (x < wa.Left) x = wa.Left;
            if (y < wa.Top) y = wa.Top;
            Location = new Point(x, y);
            Show();
            _dwmRounded = Theme.ApplyNativeWindowStyle(this, true);
            SetForegroundWindow(this.Handle);
            Activate();
            _tbBrightness.Focus();
        }

        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != WM_MOUSEWHEEL || !Visible || _modalOpen)
                return false;

            int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
            if (delta == 0)
                return false;

            int dir = delta > 0 ? 1 : -1;
            Point pt = PointToClient(Cursor.Position);

            ModernVerticalSlider target = _tbBrightness;
            int step = 5;

            int sTop = _slidersPanel.Top;
            int sBottom = _slidersPanel.Bottom;
            if (pt.Y >= sTop && pt.Y <= sBottom)
            {
                if (pt.X >= 118 && pt.X <= 222)
                {
                    target = _tbContrast;
                    step = 5;
                }
                else if (pt.X > 222 && pt.X <= 332)
                {
                    target = _tbVideo;
                    step = 2;
                }
            }

            if ((ModifierKeys & Keys.Control) != 0) step = 1;
            else if ((ModifierKeys & Keys.Shift) != 0) step = (target == _tbVideo) ? 5 : 2;

            target.Value = Clamp(target.Value + dir * step, target.Minimum, target.Maximum);
            return true;
        }

        private void SyncMonitorsListFromSnapshots(List<MonitorSnapshot> snapshots)
        {
            var oldById = new Dictionary<string, MonitorEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var old in _monitors)
                oldById[old.MonitorId] = old;

            _monitors.Clear();
            foreach (var snap in snapshots)
            {
                var saved = _config.GetOrCreateMonitorState(snap.MonitorId);
                MonitorEntry prev;
                oldById.TryGetValue(snap.MonitorId, out prev);

                int brightness = snap.Brightness >= 0 ? Clamp(snap.Brightness, 0, 100) : saved.Brightness;
                int contrast = snap.Contrast >= 0 ? Clamp(snap.Contrast, 0, 100) : saved.Contrast;

                var entry = new MonitorEntry
                {
                    MonitorId = snap.MonitorId,
                    GdiDeviceName = snap.GdiDeviceName,
                    FriendlyName = snap.DeviceName,
                    ConnectionType = snap.ConnectionType ?? "",
                    Brightness = brightness,
                    Contrast = contrast,
                    VideoBrightness = prev != null ? prev.VideoBrightness : saved.VideoBrightness,
                    Connected = snap.Connected,
                    ManualOverride = prev != null && prev.ManualOverride,
                    OverrideHour = prev != null ? prev.OverrideHour : -1,
                    LastAppliedScheduleBrightness = prev != null ? prev.LastAppliedScheduleBrightness : -1,
                    LastAppliedScheduleContrast = prev != null ? prev.LastAppliedScheduleContrast : -1,
                    LastAppliedScheduleVideo = prev != null ? prev.LastAppliedScheduleVideo : int.MinValue
                };
                _monitors.Add(entry);
            }

            // Валидируем выбранную цель
            if (_monitors.Count <= 1)
            {
                _selectedTargetId = _monitors.Count == 1 ? _monitors[0].MonitorId : "ALL";
            }
            else if (_selectedTargetId != "ALL")
            {
                bool found = false;
                foreach (var m in _monitors)
                {
                    if (string.Equals(m.MonitorId, _selectedTargetId, StringComparison.OrdinalIgnoreCase))
                    {
                        found = true;
                        break;
                    }
                }
                if (!found) _selectedTargetId = "ALL";
            }

            RebuildMonitorSelectorLayout();
        }

        private void RebuildMonitorSelectorLayout()
        {
            var sigSb = new StringBuilder();
            foreach (var m in _monitors)
                sigSb.Append(m.MonitorId).Append('|').Append(m.FriendlyName).Append('|').Append(m.ConnectionType).Append(';');
            string sig = sigSb.ToString();

            bool showBar = _monitors.Count > 1;
            int targetOffset = showBar ? 36 : 0;

            _monitorBar.Visible = showBar;
            _slidersPanel.Location = new Point(10, 46 + targetOffset);
            _schedPanel.Location = new Point(10, 284 + targetOffset);
            _btnNight.Location = new Point(10, 326 + targetOffset);
            _btnReset.Location = new Point(90, 326 + targetOffset);
            _btnLog.Location = new Point(162, 326 + targetOffset);
            _btnSettings.Location = new Point(220, 326 + targetOffset);
            _lblStatus.Location = new Point(10, 364 + targetOffset);

            int wantedHeight = 392 + targetOffset;
            if (Height != wantedHeight)
            {
                Height = wantedHeight;
                if (Visible)
                {
                    Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                    int y = wa.Bottom - Height - 12;
                    if (y < wa.Top) y = wa.Top;
                    Top = y;
                }
            }

            if (sig != _lastMonitorSignature)
            {
                _lastMonitorSignature = sig;
                _monitorBar.Controls.Clear();

                if (showBar)
                {
                    if (_monitors.Count <= 3)
                    {
                        int totalCount = _monitors.Count + 1;
                        int gap = 4;
                        int btnW = (320 - gap * (totalCount - 1)) / totalCount;
                        var tt = new ToolTip();

                        var btnAll = CreateMonitorTabButton("ALL", Lang.F("Все ({0})", "All ({0})", _monitors.Count), 0, btnW);
                        tt.SetToolTip(btnAll, Lang.S("Управлять всеми мониторами одновременно", "Control all monitors simultaneously"));
                        _monitorBar.Controls.Add(btnAll);

                        for (int i = 0; i < _monitors.Count; i++)
                        {
                            var m = _monitors[i];
                            string label = (i + 1) + ". " + FormatMonitorLabel(m);
                            var btn = CreateMonitorTabButton(m.MonitorId, label, (i + 1) * (btnW + gap), btnW);
                            tt.SetToolTip(btn, FormatMonitorLabel(m) + " (" + m.GdiDeviceName + ")");
                            _monitorBar.Controls.Add(btn);
                        }
                    }
                    else
                    {
                        var cb = new ComboBox
                        {
                            DropDownStyle = ComboBoxStyle.DropDownList,
                            Location = new Point(0, 3),
                            Width = 320,
                            Font = new Font("Segoe UI", 8.8F)
                        };
                        cb.Items.Add(new TargetComboItem { TargetId = "ALL", DisplayText = Lang.F("Все мониторы ({0})", "All monitors ({0})", _monitors.Count) });
                        for (int i = 0; i < _monitors.Count; i++)
                        {
                            var m = _monitors[i];
                            cb.Items.Add(new TargetComboItem
                            {
                                TargetId = m.MonitorId,
                                DisplayText = (i + 1) + ". " + FormatMonitorLabel(m) + " (" + m.GdiDeviceName + ")"
                            });
                        }
                        for (int i = 0; i < cb.Items.Count; i++)
                        {
                            if (string.Equals(((TargetComboItem)cb.Items[i]).TargetId, _selectedTargetId, StringComparison.OrdinalIgnoreCase))
                            {
                                cb.SelectedIndex = i;
                                break;
                            }
                        }
                        if (cb.SelectedIndex < 0 && cb.Items.Count > 0) cb.SelectedIndex = 0;
                        cb.SelectedIndexChanged += delegate
                        {
                            var item = cb.SelectedItem as TargetComboItem;
                            if (item != null) SelectTarget(item.TargetId);
                        };
                        _monitorBar.Controls.Add(cb);
                    }
                }
            }

            UpdateSelectorHighlights();
            UpdateHeaderAndStatus();
        }

        private RoundedButton CreateMonitorTabButton(string targetId, string text, int x, int width)
        {
            var btn = new RoundedButton
            {
                Text = text,
                Tag = targetId,
                Location = new Point(x, 1),
                Size = new Size(width, 28),
                CornerRadius = 7,
                AutoEllipsis = true,
                Font = new Font("Segoe UI", 8.2F),
                TabStop = false
            };
            btn.Click += delegate { SelectTarget(targetId); };
            return btn;
        }

        private void UpdateSelectorHighlights()
        {
            foreach (Control c in _monitorBar.Controls)
            {
                var btn = c as RoundedButton;
                if (btn != null && btn.Tag is string)
                {
                    bool active = string.Equals((string)btn.Tag, _selectedTargetId, StringComparison.OrdinalIgnoreCase);
                    btn.IsSelectedTab = active;
                    btn.Invalidate();
                }
                var cb = c as ComboBox;
                if (cb != null)
                {
                    cb.BackColor = Theme.InputBg;
                    cb.ForeColor = Theme.InputFg;
                    for (int i = 0; i < cb.Items.Count; i++)
                    {
                        if (string.Equals(((TargetComboItem)cb.Items[i]).TargetId, _selectedTargetId, StringComparison.OrdinalIgnoreCase))
                        {
                            if (cb.SelectedIndex != i) cb.SelectedIndex = i;
                            break;
                        }
                    }
                }
            }
        }

        private void SelectTarget(string targetId)
        {
            _selectedTargetId = string.IsNullOrWhiteSpace(targetId) ? "ALL" : targetId;
            if (_monitors.Count > 1)
            {
                _config.SelectedTargetId = _selectedTargetId;
                _config.Save();
            }
            UpdateSelectorHighlights();
            SyncSlidersFromSelectedTarget();
            UpdateHeaderAndStatus();
            UpdateScheduleLabel();
        }

        private List<MonitorEntry> GetTargetMonitors()
        {
            if (_monitors.Count <= 1 || _selectedTargetId == "ALL")
                return new List<MonitorEntry>(_monitors);

            foreach (var m in _monitors)
            {
                if (string.Equals(m.MonitorId, _selectedTargetId, StringComparison.OrdinalIgnoreCase))
                    return new List<MonitorEntry> { m };
            }
            return new List<MonitorEntry>(_monitors);
        }

        private void SyncSlidersFromSelectedTarget()
        {
            var targets = GetTargetMonitors();
            if (targets.Count == 0) return;

            int bSum = 0, cSum = 0, vSum = 0;
            foreach (var m in targets)
            {
                bSum += m.Brightness;
                cSum += m.Contrast;
                vSum += m.VideoBrightness;
            }

            _suppressSliderEvents = true;
            try
            {
                _tbBrightness.Value = Clamp((int)Math.Round((double)bSum / targets.Count), 0, 100);
                _tbContrast.Value = Clamp((int)Math.Round((double)cSum / targets.Count), 0, 100);
                _tbVideo.Value = Clamp((int)Math.Round((double)vSum / targets.Count), -50, 50);
                _lblBrightnessVal.Text = _tbBrightness.Value.ToString();
                _lblContrastVal.Text = _tbContrast.Value.ToString();
                _lblVideoVal.Text = _tbVideo.Value.ToString();
            }
            finally { _suppressSliderEvents = false; }
        }

        private static string FormatMonitorLabel(MonitorEntry m)
        {
            if (m == null) return Lang.S("Монитор", "Monitor");
            if (!string.IsNullOrWhiteSpace(m.ConnectionType))
                return m.FriendlyName + " (" + m.ConnectionType + ")";
            return m.FriendlyName;
        }

        private void UpdateHeaderAndStatus()
        {
            if (_monitors.Count == 0)
            {
                _lblTitle.Text = Lang.S("SunBright  •  Нет дисплеев", "SunBright  •  No displays");
                _lblStatus.Text = Lang.S("DDC/CI: активные мониторы не найдены", "DDC/CI: no active monitors found");
                _lblStatus.ForeColor = Theme.StatusErr;
                return;
            }

            if (_monitors.Count == 1 || _selectedTargetId != "ALL")
            {
                var m = GetTargetMonitors()[0];
                string dispLabel = FormatMonitorLabel(m);
                _lblTitle.Text = "SunBright  •  " + dispLabel;
                if (m.Connected)
                {
                    _lblStatus.Text = "DDC/CI: OK (" + dispLabel + ")";
                    _lblStatus.ForeColor = Theme.StatusOk;
                }
                else
                {
                    _lblStatus.Text = Lang.F("DDC/CI сбой ({0}): см. лог", "DDC/CI error ({0}): see log", dispLabel);
                    _lblStatus.ForeColor = Theme.StatusErr;
                }
            }
            else
            {
                _lblTitle.Text = Lang.F("SunBright  •  Все мониторы ({0})", "SunBright  •  All monitors ({0})", _monitors.Count);
                int okCount = 0;
                foreach (var m in _monitors)
                    if (m.Connected) okCount++;

                if (okCount == _monitors.Count)
                {
                    _lblStatus.Text = Lang.F("DDC/CI: OK ({0}/{1} активны)", "DDC/CI: OK ({0}/{1} active)", okCount, _monitors.Count);
                    _lblStatus.ForeColor = Theme.StatusOk;
                }
                else
                {
                    _lblStatus.Text = Lang.F("DDC/CI: {0}/{1} отвечают (см. лог)", "DDC/CI: {0}/{1} responding (see log)", okCount, _monitors.Count);
                    _lblStatus.ForeColor = Theme.StatusWarn;
                }
            }
        }

        private void InitializeMonitorStateOnStart()
        {
            var snapshots = _ddc.ReadAllSnapshots();
            SyncMonitorsListFromSnapshots(snapshots);

            foreach (var m in _monitors)
            {
                if (m.VideoBrightness != 0)
                    GammaController.ApplyVideoBrightness(m.GdiDeviceName, m.VideoBrightness);
            }

            SyncSlidersFromSelectedTarget();

            if (_config.ScheduleEnabled)
                EvaluateSchedule(true);
            else
                UpdateScheduleLabel();

            UpdateTrayTooltip();
            SchedulePostVerify(6000);
        }

        private void RescanFromMonitor()
        {
            AddLog(Lang.S("Ручной перескан мониторов (DDC/CI)...", "Manual monitor rescan (DDC/CI)..."));
            var snapshots = _ddc.ReadAllSnapshots();
            SyncMonitorsListFromSnapshots(snapshots);

            foreach (var m in _monitors)
            {
                var st = _config.GetOrCreateMonitorState(m.MonitorId);
                st.Brightness = m.Brightness;
                st.Contrast = m.Contrast;
                st.VideoBrightness = m.VideoBrightness;
            }
            if (_monitors.Count > 0)
            {
                _config.LastBrightness = _monitors[0].Brightness;
                _config.LastContrast = _monitors[0].Contrast;
            }
            _config.Save();

            SyncSlidersFromSelectedTarget();
            UpdateScheduleLabel();
            UpdateTrayTooltip();
        }

        private void EvaluateSchedule(bool forceApply, bool ignoreOverride = false)
        {
            if (!_config.ScheduleEnabled)
            {
                UpdateScheduleLabel();
                return;
            }

            if (_monitors.Count == 0)
            {
                UpdateScheduleLabel();
                return;
            }

            DateTime now = DateTime.Now;
            SchedulePoint nextPt;
            ScheduleTarget target = ScheduleCalculator.ComputeTarget(_config, now, out nextPt);
            bool anyApplied = false;

            foreach (var m in _monitors)
            {
                if (m.ManualOverride && !ignoreOverride)
                {
                    if (now.Hour != m.OverrideHour)
                    {
                        m.ManualOverride = false;
                        AddLog("[" + m.FriendlyName + "] " + Lang.S("Ручная пауза расписания снята по смене часа.", "Manual schedule pause cleared on hour change."));
                    }
                    else
                    {
                        continue;
                    }
                }

                var st = _config.GetOrCreateMonitorState(m.MonitorId);

                if (forceApply || target.Brightness != m.LastAppliedScheduleBrightness || m.Brightness != target.Brightness)
                {
                    m.Brightness = target.Brightness;
                    st.Brightness = target.Brightness;

                    if (!_isDisplayOff || forceApply)
                    {
                        m.LastAppliedScheduleBrightness = target.Brightness;
                        _ddc.EnqueueBrightness(m.MonitorId, target.Brightness, true);
                        anyApplied = true;
                    }
                }

                if (target.Contrast.HasValue)
                {
                    int tc = target.Contrast.Value;
                    if (forceApply || tc != m.LastAppliedScheduleContrast || m.Contrast != tc)
                    {
                        m.Contrast = tc;
                        st.Contrast = tc;

                        if (!_isDisplayOff || forceApply)
                        {
                            m.LastAppliedScheduleContrast = tc;
                            _ddc.EnqueueContrast(m.MonitorId, tc, true);
                            anyApplied = true;
                        }
                    }
                }
                else if (forceApply)
                {
                    // Если график не управляет контрастом — на пробуждении всё равно восстанавливаем текущий контраст
                    _ddc.EnqueueContrast(m.MonitorId, m.Contrast, true);
                }

                if (target.VideoBrightness.HasValue)
                {
                    int tv = target.VideoBrightness.Value;
                    if (forceApply || tv != m.LastAppliedScheduleVideo || m.VideoBrightness != tv)
                    {
                        m.VideoBrightness = tv;
                        st.VideoBrightness = tv;

                        if (!_isDisplayOff || forceApply)
                        {
                            m.LastAppliedScheduleVideo = tv;
                            bool gOk = GammaController.ApplyVideoBrightness(m.GdiDeviceName, tv);
                            if (!gOk)
                                AddLog("[" + m.FriendlyName + "] " + Lang.F("Gamma SetDeviceGammaRamp вернул FALSE для {0}", "Gamma SetDeviceGammaRamp returned FALSE for {0}", tv));
                            anyApplied = true;
                        }
                    }
                }
                else if (forceApply && m.VideoBrightness != 0)
                {
                    GammaController.ApplyVideoBrightness(m.GdiDeviceName, m.VideoBrightness);
                }
            }

            if (anyApplied)
            {
                _config.LastBrightness = target.Brightness;
                if (target.Contrast.HasValue) _config.LastContrast = target.Contrast.Value;
                if (target.VideoBrightness.HasValue) _config.LastVideoBrightness = target.VideoBrightness.Value;
                _config.Save();

                if (target.Contrast.HasValue || target.VideoBrightness.HasValue)
                {
                    string cStr = target.Contrast.HasValue ? target.Contrast.Value.ToString() + "%" : "-";
                    string gStr = target.VideoBrightness.HasValue ? target.VideoBrightness.Value.ToString() : "-";
                    AddLog(Lang.F("График: Я:{0}% К:{1} Г:{2} (след. {3})",
                        "Schedule: B:{0}% C:{1} G:{2} (next {3})",
                        target.Brightness, cStr, gStr, nextPt != null ? nextPt.TimeText : "?"));
                }
                else
                {
                    AddLog(Lang.F("График: применена яркость {0}% (след. точка {1} -> {2}%)",
                        "Schedule: applied brightness {0}% (next point {1} -> {2}%)",
                        target.Brightness, nextPt != null ? nextPt.TimeText : "?", nextPt != null ? nextPt.Brightness : target.Brightness));
                }
            }

            SyncSlidersFromSelectedTarget();
            UpdateScheduleLabel();
            UpdateTrayTooltip();
        }

        private void UpdateScheduleLabel()
        {
            if (!_config.ScheduleEnabled)
            {
                _lblScheduleInfo.Text = Lang.S("Расписание выключено", "Schedule off");
                _btnAutoResume.Visible = false;
                return;
            }

            SchedulePoint nextPt;
            ScheduleTarget target = ScheduleCalculator.ComputeTarget(_config, DateTime.Now, out nextPt);
            bool hasExtra = target.Contrast.HasValue || target.VideoBrightness.HasValue ||
                            (nextPt != null && (nextPt.Contrast.HasValue || nextPt.VideoBrightness.HasValue));

            bool anyOverride = false;
            foreach (var m in GetTargetMonitors())
            {
                if (m.ManualOverride) { anyOverride = true; break; }
            }

            if (anyOverride)
            {
                if (hasExtra)
                {
                    string tc = target.Contrast.HasValue ? target.Contrast.Value.ToString() : "-";
                    string tv = target.VideoBrightness.HasValue ? target.VideoBrightness.Value.ToString() : "-";
                    _lblScheduleInfo.Text = Lang.F("Вручную (график: {0}/{1}/{2})", "Manual (sched: {0}/{1}/{2})",
                        target.Brightness, tc, tv);
                }
                else
                {
                    _lblScheduleInfo.Text = Lang.F("Вручную (график: {0}%)", "Manual (schedule: {0}%)", target.Brightness);
                }
                _btnAutoResume.Visible = true;
            }
            else
            {
                string nextDesc = "";
                if (nextPt != null)
                {
                    if (hasExtra)
                    {
                        string nc = nextPt.Contrast.HasValue ? nextPt.Contrast.Value.ToString() : "-";
                        string nv = nextPt.VideoBrightness.HasValue ? nextPt.VideoBrightness.Value.ToString() : "-";
                        nextDesc = Lang.F("→ {0}/{1}/{2} ({3})", "→ {0}/{1}/{2} ({3})", nextPt.Brightness, nc, nv, nextPt.TimeText);
                    }
                    else
                    {
                        nextDesc = Lang.F("→ {0}% к {1}", "→ {0}% at {1}", nextPt.Brightness, nextPt.TimeText);
                    }
                }
                _lblScheduleInfo.Text = Lang.F("Авто: {0}% {1}", "Auto: {0}% {1}", target.Brightness, nextDesc);
                _btnAutoResume.Visible = false;
            }
        }

        private void OnBrightnessSliderChanged(object sender, EventArgs e)
        {
            int val = _tbBrightness.Value;
            _lblBrightnessVal.Text = val.ToString();
            if (_suppressSliderEvents) return;

            int curHour = DateTime.Now.Hour;
            foreach (var m in GetTargetMonitors())
            {
                m.Brightness = val;
                if (_config.ScheduleEnabled)
                {
                    m.ManualOverride = true;
                    m.OverrideHour = curHour;
                }
                var st = _config.GetOrCreateMonitorState(m.MonitorId);
                st.Brightness = val;
                _ddc.EnqueueBrightness(m.MonitorId, val);
            }

            _config.LastBrightness = val;
            _config.Save();
            UpdateScheduleLabel();
            UpdateTrayTooltip();
        }

        private void OnContrastSliderChanged(object sender, EventArgs e)
        {
            int val = _tbContrast.Value;
            _lblContrastVal.Text = val.ToString();
            if (_suppressSliderEvents) return;

            int curHour = DateTime.Now.Hour;
            foreach (var m in GetTargetMonitors())
            {
                m.Contrast = val;
                if (_config.ScheduleEnabled)
                {
                    m.ManualOverride = true;
                    m.OverrideHour = curHour;
                }
                var st = _config.GetOrCreateMonitorState(m.MonitorId);
                st.Contrast = val;
                _ddc.EnqueueContrast(m.MonitorId, val);
            }

            _config.LastContrast = val;
            _config.Save();
            UpdateScheduleLabel();
            UpdateTrayTooltip();
        }

        private void OnVideoSliderChanged(object sender, EventArgs e)
        {
            int val = _tbVideo.Value;
            _lblVideoVal.Text = val.ToString();
            if (_suppressSliderEvents) return;

            int curHour = DateTime.Now.Hour;
            foreach (var m in GetTargetMonitors())
            {
                m.VideoBrightness = val;
                if (_config.ScheduleEnabled)
                {
                    m.ManualOverride = true;
                    m.OverrideHour = curHour;
                }
                var st = _config.GetOrCreateMonitorState(m.MonitorId);
                st.VideoBrightness = val;
                bool ok = GammaController.ApplyVideoBrightness(m.GdiDeviceName, val);
                if (!ok) AddLog("[" + m.FriendlyName + "] " + Lang.F("Gamma SetDeviceGammaRamp вернул FALSE для {0}", "Gamma SetDeviceGammaRamp returned FALSE for {0}", val));
            }

            _config.LastVideoBrightness = val;
            _config.Save();
            UpdateScheduleLabel();
            UpdateTrayTooltip();
        }

        private void ApplyPresetValues(int brightness, int contrast, int videoGamma, string logRu, string logEn)
        {
            _suppressSliderEvents = true;
            try
            {
                _tbBrightness.Value = brightness;
                _tbContrast.Value = contrast;
                _tbVideo.Value = videoGamma;
                _lblBrightnessVal.Text = brightness.ToString();
                _lblContrastVal.Text = contrast.ToString();
                _lblVideoVal.Text = videoGamma.ToString();
            }
            finally { _suppressSliderEvents = false; }

            int curHour = DateTime.Now.Hour;
            foreach (var m in GetTargetMonitors())
            {
                if (_config.ScheduleEnabled)
                {
                    m.ManualOverride = true;
                    m.OverrideHour = curHour;
                }
                m.Brightness = brightness;
                m.Contrast = contrast;
                m.VideoBrightness = videoGamma;

                var st = _config.GetOrCreateMonitorState(m.MonitorId);
                st.Brightness = brightness;
                st.Contrast = contrast;
                st.VideoBrightness = videoGamma;

                GammaController.ApplyVideoBrightness(m.GdiDeviceName, videoGamma);
                _ddc.EnqueueBrightness(m.MonitorId, brightness, true);
                _ddc.EnqueueContrast(m.MonitorId, contrast, true);
            }

            _config.LastBrightness = brightness;
            _config.LastContrast = contrast;
            _config.LastVideoBrightness = videoGamma;
            _config.Save();

            UpdateScheduleLabel();
            UpdateTrayTooltip();
            AddLog(Lang.S(logRu, logEn));
        }

        private void OnNightClicked(object sender, EventArgs e)
        {
            ApplyPresetValues(0, 30, -14, "Ночной режим: 0 / 30 / -14.", "Night mode: 0 / 30 / -14.");
        }

        private void OnResetClicked(object sender, EventArgs e)
        {
            ApplyPresetValues(80, 50, 0, "Сброс настроек: 80 / 50 / 0.", "Reset values: 80 / 50 / 0.");
        }

        private void ApplyThemeToUi()
        {
            BackColor = Theme.FormBg;
            _headerPanel.BackColor = Theme.HeaderBg;
            _btnRescan.Invalidate();
            _monitorBar.BackColor = Theme.FormBg;

            _slidersPanel.FillColor = Theme.CardBg;
            _slidersPanel.BorderColor = Theme.WindowBorder;
            _slidersPanel.Invalidate();

            _tbBrightness.BackColor = Theme.CardBg;
            _tbContrast.BackColor = Theme.CardBg;
            _tbVideo.BackColor = Theme.CardBg;
            _tbBrightness.Invalidate();
            _tbContrast.Invalidate();
            _tbVideo.Invalidate();

            _lblBrightnessCaption.ForeColor = Theme.TextMuted;
            _lblBrightnessCaption.BackColor = Theme.CardBg;
            _lblContrastCaption.ForeColor = Theme.TextMuted;
            _lblContrastCaption.BackColor = Theme.CardBg;
            _lblVideoCaption.ForeColor = Theme.TextMuted;
            _lblVideoCaption.BackColor = Theme.CardBg;

            ApplyBadgeTheme(_lblBrightnessVal);
            ApplyBadgeTheme(_lblContrastVal);
            ApplyBadgeTheme(_lblVideoVal);

            _schedPanel.FillColor = Theme.SubCardBg;
            _schedPanel.BorderColor = Theme.WindowBorder;
            _schedPanel.Invalidate();
            _lblScheduleInfo.ForeColor = Theme.TextSched;
            _lblScheduleInfo.BackColor = Theme.SubCardBg;

            _btnAutoResume.Invalidate();
            _btnNight.Invalidate();
            _btnReset.Invalidate();
            _btnLog.Invalidate();
            _btnSettings.Invalidate();

            Theme.ApplyMenuTheme(_trayMenu);
            UpdateSelectorHighlights();
            UpdateHeaderAndStatus();
            _dwmRounded = Theme.ApplyNativeWindowStyle(this, true);
            Invalidate();
        }

        private static void ApplyBadgeTheme(RoundedBadge badge)
        {
            badge.FillColor = Theme.BadgeBg;
            badge.BorderColor = Theme.WindowBorder;
            badge.ForeColor = Theme.BadgeFg;
            badge.Invalidate();
        }

        private void ApplyLanguageToUi()
        {
            _lblBrightnessCaption.Text = Lang.S("Яркость", "Brightness");
            _lblContrastCaption.Text = Lang.S("Контраст", "Contrast");
            _lblVideoCaption.Text = Lang.S("Гамма видео", "Video Gamma");
            _btnAutoResume.Text = Lang.S("Авто", "Auto");
            _btnNight.Text = Lang.S("☾ Ночь", "☾ Night");
            _btnReset.Text = Lang.S("Сброс", "Reset");
            _btnLog.Text = Lang.S("Лог", "Log");
            _btnSettings.Text = Lang.S("Настройки...", "Settings...");
            _mainToolTip.SetToolTip(_btnRescan, Lang.S("Перечитать мониторы и значения (DDC/CI)", "Rescan monitors and values (DDC/CI)"));
            _mainToolTip.SetToolTip(_btnNight, Lang.S("Ночной режим (0 / 30 / -14)", "Night mode (0 / 30 / -14)"));
            _mainToolTip.SetToolTip(_btnReset, Lang.S("Сброс (80 / 50 / 0)", "Reset (80 / 50 / 0)"));

            _menuAutoItem.Text = Lang.S("Автояркость по расписанию", "Auto brightness schedule");
            _menuApplyNow.Text = Lang.S("Применить график сейчас", "Apply schedule now");
            _menuRescan.Text = Lang.S("Переподключить мониторы (DDC/CI)", "Rescan monitors (DDC/CI)");
            _menuSettings.Text = Lang.S("Настройки...", "Settings...");
            _menuLog.Text = Lang.S("Лог и диагностика...", "Log & Diagnostics...");
            _menuDiag.Text = Lang.S("Снять отчёт о мониторе (DDC/CI)...", "Run monitor diagnostic report (DDC/CI)...");
            _menuExit.Text = Lang.S("Выход", "Exit");

            _lastMonitorSignature = "";
            RebuildMonitorSelectorLayout();
            UpdateScheduleLabel();
            UpdateTrayTooltip();
        }

        private void OpenSettings()
        {
            _modalOpen = true;
            try
            {
                using (var dlg = new SettingsForm(_config))
                {
                    if (dlg.ShowDialog() == DialogResult.OK)
                    {
                        _menuAutoItem.Checked = _config.ScheduleEnabled;
                        foreach (var m in _monitors) m.ManualOverride = false;
                        ApplyLanguageToUi();
                        ApplyThemeToUi();
                        if (_config.ScheduleEnabled) EvaluateSchedule(true);
                    }
                }
            }
            finally { _modalOpen = false; }
        }

        private string BuildCombinedLogText(string diagHeader)
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(diagHeader))
            {
                sb.AppendLine(diagHeader.TrimEnd());
                sb.AppendLine();
            }
            sb.AppendLine("--- SunBright Event Log ---");
            lock (_logLock)
            {
                foreach (string line in _logs)
                    sb.AppendLine(line);
            }
            return sb.ToString();
        }

        private void ShowLogWindow(bool autoRunDiag)
        {
            var f = new Form
            {
                Text = Lang.S("SunBright — Лог и диагностика DDC/CI", "SunBright — DDC/CI Log & Diagnostics"),
                Size = new Size(740, 500),
                StartPosition = FormStartPosition.CenterScreen,
                BackColor = Theme.FormBg,
                ForeColor = Theme.TextPrimary
            };
            f.HandleCreated += delegate { Theme.ApplyNativeWindowStyle(f, false); };

            var tb = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Theme.InputBg,
                ForeColor = Theme.InputFg,
                Font = new Font("Consolas", 9F),
                Text = BuildCombinedLogText(null)
            };

            var bottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 46,
                Padding = new Padding(8, 7, 8, 7),
                BackColor = Theme.FormBg
            };

            var btnRunDiag = new RoundedButton
            {
                Text = Lang.S("Снять диагностику монитора", "Run monitor diagnostics"),
                Location = new Point(8, 8),
                Size = new Size(216, 30),
                Tone = ButtonTone.Accent,
                CornerRadius = 8
            };

            var btnSave = new RoundedButton
            {
                Text = Lang.S("Сохранить в файл...", "Save to file..."),
                Location = new Point(232, 8),
                Size = new Size(150, 30),
                CornerRadius = 8
            };

            var btnCopy = new RoundedButton
            {
                Text = Lang.S("Копировать всё", "Copy all"),
                Location = new Point(390, 8),
                Size = new Size(130, 30),
                CornerRadius = 8
            };

            Action runScan = delegate
            {
                btnRunDiag.Enabled = false;
                btnRunDiag.Text = Lang.S("Сканирование...", "Scanning...");
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string report = _ddc.RunDiagnosticReport();
                    string combined = BuildCombinedLogText(report);
                    if (!f.IsDisposed)
                    {
                        try
                        {
                            f.BeginInvoke((Action)delegate
                            {
                                tb.Text = combined;
                                btnRunDiag.Text = Lang.S("Снять диагностику монитора", "Run monitor diagnostics");
                                btnRunDiag.Enabled = true;
                            });
                        }
                        catch { }
                    }
                });
            };

            btnRunDiag.Click += delegate { runScan(); };

            btnSave.Click += delegate
            {
                using (var sfd = new SaveFileDialog())
                {
                    sfd.Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*";
                    sfd.InitialDirectory = AppConfig.GetDefaultDiagnosticDirectory();
                    sfd.FileName = "SunBright_diag_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt";
                    if (sfd.ShowDialog(f) == DialogResult.OK)
                    {
                        try
                        {
                            File.WriteAllText(sfd.FileName, tb.Text, Encoding.UTF8);
                            MessageBox.Show(f, Lang.S("Отчёт сохранён:\n", "Report saved:\n") + sfd.FileName, "SunBright", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(f, Lang.S("Ошибка сохранения: ", "Save error: ") + ex.Message, "SunBright", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    }
                }
            };

            btnCopy.Click += delegate
            {
                try
                {
                    Clipboard.SetText(tb.Text);
                    btnCopy.Text = Lang.S("Скопировано!", "Copied!");
                }
                catch { }
            };

            bottom.Controls.Add(btnRunDiag);
            bottom.Controls.Add(btnSave);
            bottom.Controls.Add(btnCopy);

            f.Controls.Add(tb);
            f.Controls.Add(bottom);
            f.Show();

            if (autoRunDiag)
            {
                runScan();
            }
        }

        private void OnDdcStatusChanged(string monitorId, bool ok, string err)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke((Action)delegate
                {
                    foreach (var m in _monitors)
                    {
                        if (string.Equals(m.MonitorId, monitorId, StringComparison.OrdinalIgnoreCase))
                        {
                            m.Connected = ok;
                            break;
                        }
                    }
                    UpdateHeaderAndStatus();
                });
            }
            catch { }
        }

        private void OnDdcCommandCompleted(string monitorId, bool ok)
        {
            if (ok || IsDisposed) return;
            try
            {
                BeginInvoke((Action)delegate
                {
                    if (_wakeRetryLeft > 0 && !_isDisplayOff)
                    {
                        _wakeRetryLeft--;
                        AddLog(Lang.S("Повтор восстановления DDC/CI через 2.5 сек...", "Retrying DDC/CI restore in 2.5 s..."));
                        ScheduleWakeReapply(2500, false);
                    }
                });
            }
            catch { }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_POWERBROADCAST)
            {
                int wp = m.WParam.ToInt32();
                if (wp == PBT_APMRESUMESUSPEND || wp == PBT_APMRESUMEAUTOMATIC)
                {
                    _isDisplayOff = false;
                    AddLog(Lang.S("Событие сна: выход системы из сна.", "Power event: system resumed."));
                    ScheduleWakeReapply(2500, true);
                }
                else if (wp == PBT_POWERSETTINGCHANGE && m.LParam != IntPtr.Zero)
                {
                    try
                    {
                        var pbs = (POWERBROADCAST_SETTING)Marshal.PtrToStructure(m.LParam, typeof(POWERBROADCAST_SETTING));
                        if (pbs.PowerSetting == GUID_CONSOLE_DISPLAY_STATE)
                        {
                            if (pbs.Data == 0)
                            {
                                _isDisplayOff = true;
                                AddLog(Lang.S("Событие дисплея: экран погас (DISPLAY_STATE=0).", "Display event: screen off (DISPLAY_STATE=0)."));
                            }
                            else if (pbs.Data == 1)
                            {
                                _isDisplayOff = false;
                                AddLog(Lang.S("Событие дисплея: экран включился (DISPLAY_STATE=1).", "Display event: screen on (DISPLAY_STATE=1)."));
                                ScheduleWakeReapply(2500, true);
                            }
                        }
                    }
                    catch { }
                }
            }
            else if (m.Msg == WM_DISPLAYCHANGE)
            {
                AddLog(Lang.S("Событие WM_DISPLAYCHANGE: переконфигурация дисплеев.", "Display event: WM_DISPLAYCHANGE topology changed."));
                ScheduleWakeReapply(2000, true);
            }
            else if (m.Msg == WM_SETTINGCHANGE && m.LParam != IntPtr.Zero)
            {
                try
                {
                    string area = Marshal.PtrToStringUni(m.LParam);
                    if (string.Equals(area, "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(_config.ThemeMode, "auto", StringComparison.OrdinalIgnoreCase))
                        {
                            Theme.ApplyPreference("auto");
                            ApplyThemeToUi();
                        }
                    }
                }
                catch { }
            }

            base.WndProc(ref m);
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.VisualStyle)
            {
                if (string.Equals(_config.ThemeMode, "auto", StringComparison.OrdinalIgnoreCase) && !IsDisposed)
                {
                    try
                    {
                        BeginInvoke((Action)delegate
                        {
                            Theme.ApplyPreference("auto");
                            ApplyThemeToUi();
                        });
                    }
                    catch { }
                }
            }
        }

        private void OnSystemPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                _isDisplayOff = false;
                AddLog("PowerModeChanged: Resume.");
                ScheduleWakeReapply(2500, true);
            }
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            AddLog("DisplaySettingsChanged.");
            ScheduleWakeReapply(2000, true);
        }

        private void ScheduleWakeReapply(int delayMs, bool resetRetries)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke((Action)delegate
                {
                    if (resetRetries) _wakeRetryLeft = 2;
                    DateTime candidate = DateTime.UtcNow.AddMilliseconds(delayMs);
                    if (!_wakeApplyTimer.Enabled || candidate > _wakeTargetUtc)
                    {
                        _wakeTargetUtc = candidate;
                        _wakeApplyTimer.Stop();
                        _wakeApplyTimer.Interval = delayMs;
                        _wakeApplyTimer.Start();
                    }
                });
            }
            catch { }
        }

        private void SchedulePostVerify(int delayMs)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke((Action)delegate
                {
                    _postVerifyTimer.Stop();
                    _postVerifyTimer.Interval = delayMs;
                    _postVerifyTimer.Start();
                });
            }
            catch { }
        }

        private void OnPostVerifyTimerTick(object sender, EventArgs e)
        {
            _postVerifyTimer.Stop();
            if (_isDisplayOff || _monitors.Count == 0) return;

            SchedulePoint nextPt;
            bool hasSched = _config.ScheduleEnabled;
            ScheduleTarget schedTarget = hasSched
                ? ScheduleCalculator.ComputeTarget(_config, DateTime.Now, out nextPt)
                : new ScheduleTarget();

            foreach (var m in _monitors)
            {
                bool useSched = hasSched && !m.ManualOverride;
                int expectedB = useSched ? schedTarget.Brightness : m.Brightness;
                int expectedC = (useSched && schedTarget.Contrast.HasValue) ? schedTarget.Contrast.Value : m.Contrast;
                _ddc.EnqueueVerifyBrightness(m.MonitorId, expectedB);
                _ddc.EnqueueVerifyContrast(m.MonitorId, expectedC);
            }
        }

        private void OnWakeApplyTimerTick(object sender, EventArgs e)
        {
            _wakeApplyTimer.Stop();
            _wakeTargetUtc = DateTime.MinValue;

            // Пересканируем топологию (на случай подключения/отключения второго монитора)
            var prevStates = new Dictionary<string, MonitorEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in _monitors) prevStates[m.MonitorId] = m;

            var snapshots = _ddc.ReadAllSnapshots();
            SyncMonitorsListFromSnapshots(snapshots);

            foreach (var m in _monitors)
            {
                MonitorEntry prev;
                if (prevStates.TryGetValue(m.MonitorId, out prev))
                {
                    m.Brightness = prev.Brightness;
                    m.Contrast = prev.Contrast;
                    m.VideoBrightness = prev.VideoBrightness;
                }
            }

            if (!_config.RestoreOnWake)
            {
                SyncSlidersFromSelectedTarget();
                UpdateTrayTooltip();
                return;
            }

            AddLog(Lang.S("Восстановление яркости/гаммы после пробуждения...", "Restoring brightness/gamma after wake..."));
            if (_config.ScheduleEnabled)
            {
                EvaluateSchedule(true, false);
                foreach (var m in _monitors)
                {
                    if (m.ManualOverride)
                    {
                        GammaController.ApplyVideoBrightness(m.GdiDeviceName, m.VideoBrightness);
                        _ddc.EnqueueBrightness(m.MonitorId, m.Brightness, true);
                        _ddc.EnqueueContrast(m.MonitorId, m.Contrast, true);
                    }
                }
            }
            else
            {
                foreach (var m in _monitors)
                {
                    if (m.VideoBrightness != 0)
                        GammaController.ApplyVideoBrightness(m.GdiDeviceName, m.VideoBrightness);
                    _ddc.EnqueueBrightness(m.MonitorId, m.Brightness, true);
                    _ddc.EnqueueContrast(m.MonitorId, m.Contrast, true);
                }
            }

            SyncSlidersFromSelectedTarget();
            UpdateTrayTooltip();
            SchedulePostVerify(6000);
        }

        private void AddLog(string msg)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg;
            lock (_logLock)
            {
                _logs.Add(line);
                if (_logs.Count > 300) _logs.RemoveAt(0);
            }
        }

        private void UpdateTrayTooltip()
        {
            if (_trayIcon == null) return;
            string txt;
            if (_monitors.Count <= 1)
            {
                txt = Lang.F("SunBright | Я:{0}% К:{1}% Г:{2}", "SunBright | B:{0}% C:{1}% G:{2}",
                    _tbBrightness.Value, _tbContrast.Value, _tbVideo.Value);
            }
            else
            {
                var sb = new StringBuilder();
                sb.Append("SunBright (").Append(_monitors.Count).Append(")");
                for (int i = 0; i < _monitors.Count && i < 3; i++)
                {
                    sb.Append(" ").Append(i + 1).Append(":").Append(_monitors[i].Brightness).Append("%");
                }
                txt = sb.ToString();
            }
            if (txt.Length > 63) txt = txt.Substring(0, 63);
            _trayIcon.Text = txt;
        }

        private Icon CreateTrayIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (var bgBrush = new SolidBrush(Color.FromArgb(32, 92, 148)))
                {
                    g.FillEllipse(bgBrush, 1, 1, 30, 30);
                }
                using (var sunBrush = new SolidBrush(Color.FromArgb(255, 214, 64)))
                {
                    g.FillEllipse(sunBrush, 9, 9, 14, 14);
                }
                using (var rayPen = new Pen(Color.FromArgb(255, 214, 64), 2.2f))
                {
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4.0;
                        float x1 = 16 + (float)(Math.Cos(a) * 9.5);
                        float y1 = 16 + (float)(Math.Sin(a) * 9.5);
                        float x2 = 16 + (float)(Math.Cos(a) * 13.0);
                        float y2 = 16 + (float)(Math.Sin(a) * 13.0);
                        g.DrawLine(rayPen, x1, y1, x2, y2);
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        private void ExitApp()
        {
            foreach (var m in _monitors)
            {
                if (m.VideoBrightness != 0)
                    GammaController.ApplyVideoBrightness(m.GdiDeviceName, 0);
            }
            _trayIcon.Visible = false;
            Application.Exit();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Application.RemoveMessageFilter(this);
                SystemEvents.PowerModeChanged -= OnSystemPowerModeChanged;
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

                if (_powerNotifyHandle != IntPtr.Zero)
                {
                    UnregisterPowerSettingNotification(_powerNotifyHandle);
                    _powerNotifyHandle = IntPtr.Zero;
                }
                if (_scheduleTimer != null) _scheduleTimer.Dispose();
                if (_wakeApplyTimer != null) _wakeApplyTimer.Dispose();
                if (_postVerifyTimer != null) _postVerifyTimer.Dispose();
                if (_trayIcon != null) _trayIcon.Dispose();
                if (_trayMenu != null) _trayMenu.Dispose();
                if (_generatedIcon != null)
                {
                    IntPtr h = _generatedIcon.Handle;
                    _generatedIcon.Dispose();
                    DestroyIcon(h);
                }
                _ddc.Dispose();
            }
            base.Dispose(disposing);
        }

        private static int Clamp(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}
