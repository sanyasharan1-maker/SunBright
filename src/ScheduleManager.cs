using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace SunBright
{
    public sealed class SchedulePoint : IComparable<SchedulePoint>
    {
        public int MinutesFromMidnight { get; set; }
        public int Brightness { get; set; }
        public int? Contrast { get; set; }
        public int? VideoBrightness { get; set; }

        public SchedulePoint()
        {
            Brightness = 80;
            Contrast = null;
            VideoBrightness = null;
        }

        public string TimeText
        {
            get
            {
                int h = (MinutesFromMidnight / 60) % 24;
                int m = MinutesFromMidnight % 60;
                return string.Format("{0:00}:{1:00}", h, m);
            }
        }

        public int CompareTo(SchedulePoint other)
        {
            if (other == null) return 1;
            return MinutesFromMidnight.CompareTo(other.MinutesFromMidnight);
        }

        public static bool TryParseTime(string text, out int minutes)
        {
            minutes = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = text.Trim().Split(':');
            if (parts.Length != 2) return false;
            int h, m;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out h)) return false;
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out m)) return false;
            if (h < 0 || h > 23 || m < 0 || m > 59) return false;
            minutes = h * 60 + m;
            return true;
        }
    }

    public sealed class MonitorSavedState
    {
        public int Brightness { get; set; }
        public int Contrast { get; set; }
        public int VideoBrightness { get; set; }
    }

    public sealed class AppConfig
    {
        public bool ScheduleEnabled { get; set; }
        public bool SmoothTransitions { get; set; }
        public bool RestoreOnWake { get; set; }
        public bool AutostartInitialized { get; set; }
        public string Language { get; set; }
        public string ThemeMode { get; set; }
        public string SelectedTargetId { get; set; }
        public int LastBrightness { get; set; }
        public int LastContrast { get; set; }
        public int LastVideoBrightness { get; set; }
        public List<SchedulePoint> Schedule { get; set; }
        public Dictionary<string, MonitorSavedState> MonitorStates { get; set; }

        public AppConfig()
        {
            ScheduleEnabled = true;
            SmoothTransitions = true;
            RestoreOnWake = true;
            AutostartInitialized = false;
            Language = "auto";
            ThemeMode = "auto";
            SelectedTargetId = "ALL";
            LastBrightness = 80;
            LastContrast = 50;
            LastVideoBrightness = 0;
            Schedule = CreateDefaultSchedule();
            MonitorStates = new Dictionary<string, MonitorSavedState>(StringComparer.OrdinalIgnoreCase);
        }

        public static string SanitizeMonitorKey(string monitorId)
        {
            if (string.IsNullOrWhiteSpace(monitorId)) return "default";
            var sb = new StringBuilder();
            foreach (char c in monitorId)
            {
                if (char.IsLetterOrDigit(c) || c == '_')
                    sb.Append(c);
                else if (c == '#')
                    sb.Append('_');
            }
            return sb.Length > 0 ? sb.ToString() : "default";
        }

        public MonitorSavedState GetOrCreateMonitorState(string monitorId)
        {
            string key = SanitizeMonitorKey(monitorId);
            MonitorSavedState st;
            if (!MonitorStates.TryGetValue(key, out st))
            {
                st = new MonitorSavedState
                {
                    Brightness = LastBrightness,
                    Contrast = LastContrast,
                    VideoBrightness = LastVideoBrightness
                };
                MonitorStates[key] = st;
            }
            return st;
        }

        public static List<SchedulePoint> CreateDefaultSchedule()
        {
            return new List<SchedulePoint>
            {
                new SchedulePoint { MinutesFromMidnight = 6 * 60,  Brightness = 10 },
                new SchedulePoint { MinutesFromMidnight = 9 * 60,  Brightness = 80 },
                new SchedulePoint { MinutesFromMidnight = 18 * 60, Brightness = 80 },
                new SchedulePoint { MinutesFromMidnight = 21 * 60, Brightness = 20 },
                new SchedulePoint { MinutesFromMidnight = 22 * 60, Brightness = 10 },
            };
        }

        public static List<SchedulePoint> CreateNightComfortSchedule()
        {
            return new List<SchedulePoint>
            {
                new SchedulePoint { MinutesFromMidnight = 0,       Brightness = 10, Contrast = 30, VideoBrightness = -14 },
                new SchedulePoint { MinutesFromMidnight = 6 * 60,  Brightness = 10, Contrast = 30, VideoBrightness = -14 },
                new SchedulePoint { MinutesFromMidnight = 9 * 60,  Brightness = 80, Contrast = 50, VideoBrightness = 0 },
                new SchedulePoint { MinutesFromMidnight = 18 * 60, Brightness = 80, Contrast = 50, VideoBrightness = 0 },
                new SchedulePoint { MinutesFromMidnight = 21 * 60, Brightness = 20, Contrast = 50, VideoBrightness = 0 },
                new SchedulePoint { MinutesFromMidnight = 22 * 60, Brightness = 10, Contrast = 50, VideoBrightness = 0 },
            };
        }

        private static bool IsUnderDirectory(string path, string root)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root)) return false;
            try
            {
                string fullPath = Path.GetFullPath(path).TrimEnd('\\', '/') + "\\";
                string fullRoot = Path.GetFullPath(root).TrimEnd('\\', '/') + "\\";
                return fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static bool IsInstalledInProgramFiles()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            return IsUnderDirectory(baseDir, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) ||
                   IsUnderDirectory(baseDir, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        }

        public static string GetConfigDirectory()
        {
            if (IsInstalledInProgramFiles())
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "SunBright");
            }
            return AppDomain.CurrentDomain.BaseDirectory;
        }

        public static string GetDefaultDiagnosticDirectory()
        {
            if (IsInstalledInProgramFiles())
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (!string.IsNullOrWhiteSpace(desktop) && Directory.Exists(desktop))
                    return desktop;
                return GetConfigDirectory();
            }
            return AppDomain.CurrentDomain.BaseDirectory;
        }

        public static string GetConfigPath()
        {
            return Path.Combine(GetConfigDirectory(), "config.ini");
        }

        public static AppConfig Load()
        {
            var cfg = new AppConfig();
            string path = GetConfigPath();
            if (!File.Exists(path))
            {
                cfg.Save();
                return cfg;
            }

            try
            {
                var parsedPoints = new List<SchedulePoint>();
                bool hasPoints = false;
                foreach (string rawLine in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";"))
                        continue;

                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    string keyLower = key.ToLowerInvariant();

                    if (keyLower.StartsWith("mon."))
                    {
                        ParseMonitorLine(cfg, key.Substring(4), val);
                        continue;
                    }

                    switch (keyLower)
                    {
                        case "schedule_enabled":
                            cfg.ScheduleEnabled = ParseBool(val, true);
                            break;
                        case "smooth_transitions":
                            cfg.SmoothTransitions = ParseBool(val, true);
                            break;
                        case "restore_on_wake":
                            cfg.RestoreOnWake = ParseBool(val, true);
                            break;
                        case "autostart_initialized":
                            cfg.AutostartInitialized = ParseBool(val, false);
                            break;
                        case "language":
                            string l = (val ?? "").Trim().ToLowerInvariant();
                            if (l == "ru" || l == "en" || l == "auto")
                                cfg.Language = l;
                            break;
                        case "theme":
                            string th = (val ?? "").Trim().ToLowerInvariant();
                            if (th == "light" || th == "dark" || th == "auto")
                                cfg.ThemeMode = th;
                            break;
                        case "selected_target":
                            if (!string.IsNullOrWhiteSpace(val))
                                cfg.SelectedTargetId = val;
                            break;
                        case "last_brightness":
                            cfg.LastBrightness = Clamp(ParseInt(val, 80), 0, 100);
                            break;
                        case "last_contrast":
                            cfg.LastContrast = Clamp(ParseInt(val, 50), 0, 100);
                            break;
                        case "last_video_brightness":
                            cfg.LastVideoBrightness = Clamp(ParseInt(val, 0), -50, 50);
                            break;
                        case "point":
                            var p = ParsePoint(val);
                            if (p != null)
                            {
                                parsedPoints.Add(p);
                                hasPoints = true;
                            }
                            break;
                    }
                }

                if (hasPoints && parsedPoints.Count > 0)
                {
                    parsedPoints.Sort();
                    cfg.Schedule = parsedPoints;
                }
            }
            catch { }

            return cfg;
        }

        private static void ParseMonitorLine(AppConfig cfg, string rest, string val)
        {
            int dot = rest.LastIndexOf('.');
            if (dot <= 0) return;
            string monKey = rest.Substring(0, dot).Trim();
            string prop = rest.Substring(dot + 1).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(monKey)) return;

            MonitorSavedState st;
            if (!cfg.MonitorStates.TryGetValue(monKey, out st))
            {
                st = new MonitorSavedState
                {
                    Brightness = cfg.LastBrightness,
                    Contrast = cfg.LastContrast,
                    VideoBrightness = cfg.LastVideoBrightness
                };
                cfg.MonitorStates[monKey] = st;
            }

            switch (prop)
            {
                case "brightness":
                    st.Brightness = Clamp(ParseInt(val, cfg.LastBrightness), 0, 100);
                    break;
                case "contrast":
                    st.Contrast = Clamp(ParseInt(val, cfg.LastContrast), 0, 100);
                    break;
                case "video":
                    st.VideoBrightness = Clamp(ParseInt(val, cfg.LastVideoBrightness), -50, 50);
                    break;
            }
        }

        public void Save()
        {
            Schedule.Sort();
            var sb = new StringBuilder();
            sb.AppendLine("# SunBright configuration");
            sb.AppendLine("schedule_enabled=" + (ScheduleEnabled ? "1" : "0"));
            sb.AppendLine("smooth_transitions=" + (SmoothTransitions ? "1" : "0"));
            sb.AppendLine("restore_on_wake=" + (RestoreOnWake ? "1" : "0"));
            sb.AppendLine("autostart_initialized=" + (AutostartInitialized ? "1" : "0"));
            sb.AppendLine("language=" + (string.IsNullOrWhiteSpace(Language) ? "auto" : Language));
            sb.AppendLine("theme=" + (string.IsNullOrWhiteSpace(ThemeMode) ? "auto" : ThemeMode));
            sb.AppendLine("selected_target=" + (string.IsNullOrWhiteSpace(SelectedTargetId) ? "ALL" : SelectedTargetId));
            sb.AppendLine("last_brightness=" + Clamp(LastBrightness, 0, 100));
            sb.AppendLine("last_contrast=" + Clamp(LastContrast, 0, 100));
            sb.AppendLine("last_video_brightness=" + Clamp(LastVideoBrightness, -50, 50));

            foreach (var kv in MonitorStates)
            {
                sb.AppendLine(string.Format("mon.{0}.brightness={1}", kv.Key, Clamp(kv.Value.Brightness, 0, 100)));
                sb.AppendLine(string.Format("mon.{0}.contrast={1}", kv.Key, Clamp(kv.Value.Contrast, 0, 100)));
                sb.AppendLine(string.Format("mon.{0}.video={1}", kv.Key, Clamp(kv.Value.VideoBrightness, -50, 50)));
            }

            sb.AppendLine("# Schedule points: point=HH:MM,Brightness(0-100)[,Contrast(0-100),Gamma(-50..50)]");
            foreach (var p in Schedule)
            {
                if (!p.Contrast.HasValue && !p.VideoBrightness.HasValue)
                {
                    sb.AppendLine(string.Format("point={0},{1}",
                        p.TimeText,
                        Clamp(p.Brightness, 0, 100)));
                }
                else
                {
                    string cText = p.Contrast.HasValue ? Clamp(p.Contrast.Value, 0, 100).ToString(CultureInfo.InvariantCulture) : "";
                    string gText = p.VideoBrightness.HasValue ? Clamp(p.VideoBrightness.Value, -50, 50).ToString(CultureInfo.InvariantCulture) : "";
                    sb.AppendLine(string.Format("point={0},{1},{2},{3}",
                        p.TimeText,
                        Clamp(p.Brightness, 0, 100),
                        cText,
                        gText));
                }
            }

            try
            {
                string path = GetConfigPath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                string tmpPath = path + ".tmp";
                File.WriteAllText(tmpPath, sb.ToString(), Encoding.UTF8);
                if (File.Exists(path))
                {
                    try { File.Replace(tmpPath, path, null); }
                    catch
                    {
                        File.Copy(tmpPath, path, true);
                        try { File.Delete(tmpPath); } catch { }
                    }
                }
                else
                {
                    File.Move(tmpPath, path);
                }
            }
            catch { }
        }

        private static SchedulePoint ParsePoint(string val)
        {
            var parts = val.Split(',');
            if (parts.Length < 2 || parts.Length > 4) return null;
            int mins;
            if (!SchedulePoint.TryParseTime(parts[0], out mins)) return null;
            int b;
            if (!int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out b)) return null;

            int? c = null;
            if (parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[2]))
            {
                int parsedC;
                if (!int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedC)) return null;
                c = Clamp(parsedC, 0, 100);
            }

            int? v = null;
            if (parts.Length >= 4 && !string.IsNullOrWhiteSpace(parts[3]))
            {
                int parsedV;
                if (!int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedV)) return null;
                v = Clamp(parsedV, -50, 50);
            }

            return new SchedulePoint
            {
                MinutesFromMidnight = mins,
                Brightness = Clamp(b, 0, 100),
                Contrast = c,
                VideoBrightness = v
            };
        }

        private static bool ParseBool(string val, bool defVal)
        {
            if (val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
            if (val == "0" || val.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            return defVal;
        }

        private static int ParseInt(string val, int defVal)
        {
            int r;
            return int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out r) ? r : defVal;
        }

        private static int Clamp(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }

    public struct ScheduleTarget
    {
        public int Brightness;
        public int? Contrast;
        public int? VideoBrightness;
    }

    public static class ScheduleCalculator
    {
        private static int LerpClamp(int a, int b, double t, int min, int max)
        {
            int r = (int)Math.Round(a + (b - a) * t);
            if (r < min) return min;
            if (r > max) return max;
            return r;
        }

        private static int? LerpNullable(int? a, int? b, double t, int fallback, int min, int max)
        {
            if (!a.HasValue && !b.HasValue) return null;
            int va = a.HasValue ? a.Value : fallback;
            int vb = b.HasValue ? b.Value : fallback;
            return LerpClamp(va, vb, t, min, max);
        }

        public static ScheduleTarget ComputeTarget(AppConfig cfg, DateTime localNow, out SchedulePoint nextPoint)
        {
            nextPoint = null;
            var fallback = new ScheduleTarget { Brightness = 80, Contrast = null, VideoBrightness = null };
            if (cfg == null || cfg.Schedule == null || cfg.Schedule.Count == 0)
                return fallback;

            var pts = new List<SchedulePoint>(cfg.Schedule);
            pts.Sort();

            if (pts.Count == 1)
            {
                nextPoint = pts[0];
                return new ScheduleTarget
                {
                    Brightness = pts[0].Brightness,
                    Contrast = pts[0].Contrast,
                    VideoBrightness = pts[0].VideoBrightness
                };
            }

            double nowMins = localNow.Hour * 60.0 + localNow.Minute + localNow.Second / 60.0;

            int nextIdx = -1;
            for (int i = 0; i < pts.Count; i++)
            {
                if (pts[i].MinutesFromMidnight > nowMins)
                {
                    nextIdx = i;
                    break;
                }
            }

            SchedulePoint prev, next;
            double prevMins, nextMins;

            if (nextIdx == -1)
            {
                prev = pts[pts.Count - 1];
                next = pts[0];
                prevMins = prev.MinutesFromMidnight;
                nextMins = next.MinutesFromMidnight + 1440.0;
            }
            else if (nextIdx == 0)
            {
                prev = pts[pts.Count - 1];
                next = pts[0];
                prevMins = prev.MinutesFromMidnight - 1440.0;
                nextMins = next.MinutesFromMidnight;
            }
            else
            {
                prev = pts[nextIdx - 1];
                next = pts[nextIdx];
                prevMins = prev.MinutesFromMidnight;
                nextMins = next.MinutesFromMidnight;
            }

            nextPoint = next;

            if (!cfg.SmoothTransitions)
            {
                return new ScheduleTarget
                {
                    Brightness = prev.Brightness,
                    Contrast = prev.Contrast,
                    VideoBrightness = prev.VideoBrightness
                };
            }

            double span = nextMins - prevMins;
            if (span <= 0.001)
            {
                return new ScheduleTarget
                {
                    Brightness = next.Brightness,
                    Contrast = next.Contrast,
                    VideoBrightness = next.VideoBrightness
                };
            }

            double t = (nowMins - prevMins) / span;
            if (t < 0) t = 0;
            if (t > 1) t = 1;

            return new ScheduleTarget
            {
                Brightness = LerpClamp(prev.Brightness, next.Brightness, t, 0, 100),
                Contrast = LerpNullable(prev.Contrast, next.Contrast, t, 50, 0, 100),
                VideoBrightness = LerpNullable(prev.VideoBrightness, next.VideoBrightness, t, 0, -50, 50)
            };
        }

        public static int ComputeTargetBrightness(AppConfig cfg, DateTime localNow, out SchedulePoint nextPoint)
        {
            return ComputeTarget(cfg, localNow, out nextPoint).Brightness;
        }
    }

    public static class AutostartHelper
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppValueName = "SunBright";

        public static bool IsEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppValueName);
                    return val != null && !string.IsNullOrWhiteSpace(val.ToString());
                }
            }
            catch { return false; }
        }

        public static void EnsureDefaultAutostart(AppConfig cfg, string exePath)
        {
            if (cfg == null) return;
            if (!cfg.AutostartInitialized)
            {
                SetEnabled(true, exePath);
                cfg.AutostartInitialized = true;
                cfg.Save();
            }
            else if (IsEnabled())
            {
                SetEnabled(true, exePath);
            }
        }

        public static void SetEnabled(bool enabled, string exePath)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key == null) return;
                    if (enabled)
                        key.SetValue(AppValueName, "\"" + exePath + "\"");
                    else
                        key.DeleteValue(AppValueName, false);
                }
            }
            catch { }
        }
    }
}
