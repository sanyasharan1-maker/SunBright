using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace SunBright
{
    public sealed class SettingsForm : Form
    {
        private readonly AppConfig _config;
        private ComboBox _cbLanguage;
        private ComboBox _cbTheme;
        private CheckBox _chkAutostart;
        private CheckBox _chkSchedule;
        private RadioButton _rbSmooth;
        private RadioButton _rbStep;
        private CheckBox _chkWakeRestore;
        private DataGridView _grid;

        public SettingsForm(AppConfig config)
        {
            _config = config;
            BuildUi();
            LoadFromConfig();
            ApplyTheme();
        }

        private void BuildUi()
        {
            Text = Lang.S("Настройки SunBright", "SunBright Settings");
            Size = new Size(480, 548);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9F);

            var lblLang = new Label
            {
                Text = Lang.S("Язык / Language:", "Language / Язык:"),
                Location = new Point(16, 17),
                AutoSize = true
            };

            _cbLanguage = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(140, 14),
                Size = new Size(190, 24)
            };
            _cbLanguage.Items.Add(Lang.S("Авто (язык Windows)", "Auto (Windows UI)"));
            _cbLanguage.Items.Add("Русский");
            _cbLanguage.Items.Add("English");

            var lblTheme = new Label
            {
                Text = Lang.S("Тема / Theme:", "Theme / Тема:"),
                Location = new Point(16, 47),
                AutoSize = true
            };

            _cbTheme = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(140, 44),
                Size = new Size(190, 24)
            };
            _cbTheme.Items.Add(Lang.S("Авто (как в Windows)", "Auto (Windows theme)"));
            _cbTheme.Items.Add(Lang.S("Светлая", "Light"));
            _cbTheme.Items.Add(Lang.S("Тёмная", "Dark"));

            _chkAutostart = new CheckBox
            {
                Text = Lang.S("Запускать вместе с Windows", "Start with Windows"),
                Location = new Point(16, 78),
                AutoSize = true
            };

            _chkWakeRestore = new CheckBox
            {
                Text = Lang.S("Восстанавливать яркость/гамму после сна и выключения экрана", "Restore brightness/gamma after sleep and display wake"),
                Location = new Point(16, 104),
                AutoSize = true
            };

            _chkSchedule = new CheckBox
            {
                Text = Lang.S("Включить умное расписание по часам Windows", "Enable time-of-day brightness/contrast/gamma schedule"),
                Location = new Point(16, 130),
                AutoSize = true,
                Font = new Font("Segoe UI Semibold", 9F)
            };

            _rbSmooth = new RadioButton
            {
                Text = Lang.S("Плавно менять между точками", "Smoothly interpolate between points"),
                Location = new Point(32, 156),
                AutoSize = true
            };

            _rbStep = new RadioButton
            {
                Text = Lang.S("Ступеньками (переключать ровно в указанное время)", "Step mode (switch exactly at specified time)"),
                Location = new Point(32, 178),
                AutoSize = true
            };

            var lblTable = new Label
            {
                Text = Lang.S("Точки расписания (Контраст и Гамма можно оставить пустыми):", "Schedule points (leave Contrast / Gamma empty to skip them):"),
                Location = new Point(16, 208),
                AutoSize = true
            };

            _grid = new DataGridView
            {
                Location = new Point(16, 230),
                Size = new Size(432, 188),
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BorderStyle = BorderStyle.FixedSingle
            };
            _grid.Columns.Add("Time", Lang.S("Время (ЧЧ:ММ)", "Time (HH:MM)"));
            _grid.Columns.Add("Brightness", Lang.S("Яркость (%)", "Brightness (%)"));
            _grid.Columns.Add("Contrast", Lang.S("Контраст (%)", "Contrast (%)"));
            _grid.Columns.Add("Gamma", Lang.S("Гамма (-50..50)", "Gamma (-50..50)"));

            var btnDefaultSched = new RoundedButton
            {
                Text = Lang.S("По умолчанию", "Default"),
                Location = new Point(16, 426),
                Size = new Size(134, 30),
                CornerRadius = 8
            };
            btnDefaultSched.Click += delegate
            {
                FillGrid(AppConfig.CreateDefaultSchedule());
            };

            var btnNightSched = new RoundedButton
            {
                Text = Lang.S("☾ Ночной профиль", "☾ Night profile"),
                Location = new Point(156, 426),
                Size = new Size(156, 30),
                CornerRadius = 8
            };
            btnNightSched.Click += delegate
            {
                FillGrid(AppConfig.CreateNightComfortSchedule());
            };

            var btnRemoveRow = new RoundedButton
            {
                Text = Lang.S("Удалить строку", "Remove row"),
                Location = new Point(318, 426),
                Size = new Size(130, 30),
                CornerRadius = 8
            };
            btnRemoveRow.Click += delegate
            {
                if (_grid.CurrentRow != null && !_grid.CurrentRow.IsNewRow)
                    _grid.Rows.Remove(_grid.CurrentRow);
            };

            var btnOk = new RoundedButton
            {
                Text = Lang.S("Сохранить", "Save"),
                Location = new Point(262, 468),
                Size = new Size(92, 32),
                Tone = ButtonTone.Accent,
                CornerRadius = 8
            };
            btnOk.Click += OnSaveClicked;

            var btnCancel = new RoundedButton
            {
                Text = Lang.S("Отмена", "Cancel"),
                Location = new Point(360, 468),
                Size = new Size(88, 32),
                CornerRadius = 8,
                DialogResult = DialogResult.Cancel
            };

            AcceptButton = btnOk;
            CancelButton = btnCancel;

            Controls.Add(lblLang);
            Controls.Add(_cbLanguage);
            Controls.Add(lblTheme);
            Controls.Add(_cbTheme);
            Controls.Add(_chkAutostart);
            Controls.Add(_chkWakeRestore);
            Controls.Add(_chkSchedule);
            Controls.Add(_rbSmooth);
            Controls.Add(_rbStep);
            Controls.Add(lblTable);
            Controls.Add(_grid);
            Controls.Add(btnDefaultSched);
            Controls.Add(btnNightSched);
            Controls.Add(btnRemoveRow);
            Controls.Add(btnOk);
            Controls.Add(btnCancel);

            HandleCreated += delegate { Theme.ApplyNativeWindowStyle(this, false); };
        }

        private void ApplyTheme()
        {
            BackColor = Theme.FormBg;
            ForeColor = Theme.TextPrimary;

            foreach (Control c in Controls)
            {
                if (c is Label || c is CheckBox || c is RadioButton)
                {
                    c.ForeColor = Theme.TextPrimary;
                }
                else if (c is ComboBox)
                {
                    c.BackColor = Theme.InputBg;
                    c.ForeColor = Theme.InputFg;
                }
            }

            _grid.BackgroundColor = Theme.CardBg;
            _grid.GridColor = Theme.GridLine;
            _grid.EnableHeadersVisualStyles = false;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.GridHeaderBg;
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.TextPrimary;
            _grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.GridHeaderBg;
            _grid.DefaultCellStyle.BackColor = Theme.InputBg;
            _grid.DefaultCellStyle.ForeColor = Theme.InputFg;
            _grid.DefaultCellStyle.SelectionBackColor = Theme.AccentBg;
            _grid.DefaultCellStyle.SelectionForeColor = Color.White;

            Theme.ApplyNativeWindowStyle(this, false);
        }

        private void LoadFromConfig()
        {
            string l = (_config.Language ?? "auto").ToLowerInvariant();
            if (l == "ru") _cbLanguage.SelectedIndex = 1;
            else if (l == "en") _cbLanguage.SelectedIndex = 2;
            else _cbLanguage.SelectedIndex = 0;

            string th = (_config.ThemeMode ?? "auto").ToLowerInvariant();
            if (th == "light") _cbTheme.SelectedIndex = 1;
            else if (th == "dark") _cbTheme.SelectedIndex = 2;
            else _cbTheme.SelectedIndex = 0;

            _chkAutostart.Checked = AutostartHelper.IsEnabled();
            _chkWakeRestore.Checked = _config.RestoreOnWake;
            _chkSchedule.Checked = _config.ScheduleEnabled;
            _rbSmooth.Checked = _config.SmoothTransitions;
            _rbStep.Checked = !_config.SmoothTransitions;
            FillGrid(_config.Schedule);
        }

        private void FillGrid(List<SchedulePoint> points)
        {
            _grid.Rows.Clear();
            foreach (var p in points)
            {
                _grid.Rows.Add(
                    p.TimeText,
                    p.Brightness.ToString(CultureInfo.InvariantCulture),
                    p.Contrast.HasValue ? p.Contrast.Value.ToString(CultureInfo.InvariantCulture) : "",
                    p.VideoBrightness.HasValue ? p.VideoBrightness.Value.ToString(CultureInfo.InvariantCulture) : "");
            }
        }

        private void OnSaveClicked(object sender, EventArgs e)
        {
            var newPoints = new List<SchedulePoint>();
            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (row.IsNewRow) continue;
                string timeStr = Convert.ToString(row.Cells[0].Value);
                string brightStr = Convert.ToString(row.Cells[1].Value);
                string contrastStr = Convert.ToString(row.Cells[2].Value);
                string gammaStr = Convert.ToString(row.Cells[3].Value);
                if (string.IsNullOrWhiteSpace(timeStr) &&
                    string.IsNullOrWhiteSpace(brightStr) &&
                    string.IsNullOrWhiteSpace(contrastStr) &&
                    string.IsNullOrWhiteSpace(gammaStr))
                    continue;

                int mins;
                if (!SchedulePoint.TryParseTime(timeStr, out mins))
                {
                    MessageBox.Show(
                        Lang.F("Неверное время: '{0}'. Используй формат ЧЧ:ММ, например 21:00.", "Invalid time: '{0}'. Use HH:MM format, e.g. 21:00.", timeStr),
                        Lang.S("Ошибка", "Error"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                int b;
                if (!int.TryParse((brightStr ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out b) || b < 0 || b > 100)
                {
                    MessageBox.Show(
                        Lang.F("Яркость должна быть целым числом от 0 до 100 (строка '{0}').", "Brightness must be an integer from 0 to 100 (row '{0}').", timeStr),
                        Lang.S("Ошибка", "Error"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                int? c = null;
                if (!string.IsNullOrWhiteSpace(contrastStr))
                {
                    int parsedC;
                    if (!int.TryParse(contrastStr.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedC) || parsedC < 0 || parsedC > 100)
                    {
                        MessageBox.Show(
                            Lang.F("Контраст должен быть целым числом от 0 до 100 (строка '{0}').", "Contrast must be an integer from 0 to 100 (row '{0}').", timeStr),
                            Lang.S("Ошибка", "Error"),
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        return;
                    }
                    c = parsedC;
                }

                int? g = null;
                if (!string.IsNullOrWhiteSpace(gammaStr))
                {
                    int parsedG;
                    if (!int.TryParse(gammaStr.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedG) || parsedG < -50 || parsedG > 50)
                    {
                        MessageBox.Show(
                            Lang.F("Гамма должна быть целым числом от -50 до 50 (строка '{0}').", "Gamma must be an integer from -50 to 50 (row '{0}').", timeStr),
                            Lang.S("Ошибка", "Error"),
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        return;
                    }
                    g = parsedG;
                }

                newPoints.Add(new SchedulePoint
                {
                    MinutesFromMidnight = mins,
                    Brightness = b,
                    Contrast = c,
                    VideoBrightness = g
                });
            }

            if (newPoints.Count == 0)
            {
                MessageBox.Show(
                    Lang.S("Добавь хотя бы одну точку расписания.", "Add at least one schedule point."),
                    Lang.S("Ошибка", "Error"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            newPoints.Sort();
            _config.Schedule = newPoints;
            _config.ScheduleEnabled = _chkSchedule.Checked;
            _config.SmoothTransitions = _rbSmooth.Checked;
            _config.RestoreOnWake = _chkWakeRestore.Checked;

            if (_cbLanguage.SelectedIndex == 1) _config.Language = "ru";
            else if (_cbLanguage.SelectedIndex == 2) _config.Language = "en";
            else _config.Language = "auto";

            if (_cbTheme.SelectedIndex == 1) _config.ThemeMode = "light";
            else if (_cbTheme.SelectedIndex == 2) _config.ThemeMode = "dark";
            else _config.ThemeMode = "auto";

            Lang.ApplyPreference(_config.Language);
            Theme.ApplyPreference(_config.ThemeMode);
            _config.Save();

            AutostartHelper.SetEnabled(_chkAutostart.Checked, Application.ExecutablePath);
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
