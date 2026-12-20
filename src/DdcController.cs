using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace SunBright
{
    public sealed class MonitorDevice
    {
        public string Id { get; set; }
        public string GdiDeviceName { get; set; }
        public int PhysicalIndex { get; set; }
        public string FriendlyName { get; set; }
        public string ConnectionType { get; set; }
        public bool IsPrimary { get; set; }
    }

    public sealed class MonitorSnapshot
    {
        public string MonitorId { get; set; }
        public string GdiDeviceName { get; set; }
        public string DeviceName { get; set; }
        public string ConnectionType { get; set; }
        public bool Connected { get; set; }
        public int Brightness { get; set; }
        public int Contrast { get; set; }
        public string LastError { get; set; }
    }

    public sealed class DisplayMeta
    {
        public string FriendlyName { get; set; }
        public string ConnectionType { get; set; }
    }

    public sealed class DdcController : IDisposable
    {
        public const byte VcpBrightness = 0x10;
        public const byte VcpContrast = 0x12;

        private const int MinCommandIntervalMs = 110;
        private const int MaxRetries = 4;
        private static readonly int[] RetryDelaysMs = new int[] { 200, 450, 900 };

        private sealed class PendingTarget
        {
            public int? Brightness;
            public bool VerifyBrightness;
            public int? Contrast;
            public bool VerifyContrast;
            public int? ExpectedBrightness;
            public int? ExpectedContrast;
            public DateTime BrightnessVerifyAfterUtc;
            public DateTime ContrastVerifyAfterUtc;
        }

        private readonly object _sync = new object();
        private readonly object _busLock = new object();
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private readonly Thread _worker;
        private volatile bool _disposed;

        private readonly Dictionary<string, PendingTarget> _pendingByMonitor = new Dictionary<string, PendingTarget>();
        private readonly Dictionary<string, DateTime> _lastBusTickByMonitor = new Dictionary<string, DateTime>();
        private readonly Dictionary<string, DateTime> _lastFlushUtcByMonitor = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, uint> _vcpMaxByKey = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _lastOkByMonitor = new Dictionary<string, bool>();
        private readonly Dictionary<string, string> _lastErrByMonitor = new Dictionary<string, string>();

        public event Action<string> OnLog;
        public event Action<string, bool, string> OnConnectionStatusChanged;
        public event Action<string, bool> OnCommandCompleted;

        public DdcController()
        {
            _worker = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "DDC_Worker"
            };
            _worker.Start();
        }

        private void Log(string msg)
        {
            var handler = OnLog;
            if (handler != null)
            {
                try { handler(msg); } catch { }
            }
        }

        public void EnqueueBrightness(string monitorId, int value, bool verify = false)
        {
            if (string.IsNullOrEmpty(monitorId)) return;
            value = Clamp(value, 0, 100);
            lock (_sync)
            {
                PendingTarget pt;
                if (!_pendingByMonitor.TryGetValue(monitorId, out pt))
                {
                    pt = new PendingTarget();
                    _pendingByMonitor[monitorId] = pt;
                }
                pt.Brightness = value;
                if (verify)
                {
                    pt.VerifyBrightness = true;
                    pt.ExpectedBrightness = null;
                }
                else
                {
                    pt.ExpectedBrightness = value;
                    pt.BrightnessVerifyAfterUtc = DateTime.UtcNow.AddMilliseconds(300);
                }
            }
            _signal.Set();
        }

        public void EnqueueVerifyBrightness(string monitorId, int expectedValue)
        {
            if (string.IsNullOrEmpty(monitorId)) return;
            expectedValue = Clamp(expectedValue, 0, 100);
            lock (_sync)
            {
                PendingTarget pt;
                if (!_pendingByMonitor.TryGetValue(monitorId, out pt))
                {
                    pt = new PendingTarget();
                    _pendingByMonitor[monitorId] = pt;
                }
                if (!pt.Brightness.HasValue)
                {
                    pt.ExpectedBrightness = expectedValue;
                    pt.BrightnessVerifyAfterUtc = DateTime.MinValue;
                }
            }
            _signal.Set();
        }

        public void EnqueueVerifyContrast(string monitorId, int expectedValue)
        {
            if (string.IsNullOrEmpty(monitorId)) return;
            expectedValue = Clamp(expectedValue, 0, 100);
            lock (_sync)
            {
                PendingTarget pt;
                if (!_pendingByMonitor.TryGetValue(monitorId, out pt))
                {
                    pt = new PendingTarget();
                    _pendingByMonitor[monitorId] = pt;
                }
                if (!pt.Contrast.HasValue)
                {
                    pt.ExpectedContrast = expectedValue;
                    pt.ContrastVerifyAfterUtc = DateTime.MinValue;
                }
            }
            _signal.Set();
        }

        public void EnqueueContrast(string monitorId, int value, bool verify = false)
        {
            if (string.IsNullOrEmpty(monitorId)) return;
            value = Clamp(value, 0, 100);
            lock (_sync)
            {
                PendingTarget pt;
                if (!_pendingByMonitor.TryGetValue(monitorId, out pt))
                {
                    pt = new PendingTarget();
                    _pendingByMonitor[monitorId] = pt;
                }
                pt.Contrast = value;
                if (verify)
                {
                    pt.VerifyContrast = true;
                    pt.ExpectedContrast = null;
                }
                else
                {
                    pt.ExpectedContrast = value;
                    pt.ContrastVerifyAfterUtc = DateTime.UtcNow.AddMilliseconds(280);
                }
            }
            _signal.Set();
        }

        public List<MonitorDevice> DiscoverMonitors()
        {
            var gdiMeta = BuildGdiDisplayMetaMap();
            var rawList = new List<MonitorDevice>();

            var hMonitors = new List<IntPtr>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate (IntPtr hMon, IntPtr hdc, ref RECT rc, IntPtr data)
            {
                hMonitors.Add(hMon);
                return true;
            }, IntPtr.Zero);

            foreach (var hMon in hMonitors)
            {
                var mi = new MONITORINFOEX();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
                if (!GetMonitorInfo(hMon, ref mi))
                    continue;

                string gdiName = (mi.szDevice ?? "").Trim();
                bool isPrimary = (mi.dwFlags & 1) != 0;

                uint count;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out count) || count == 0)
                    continue;

                var pms = new PHYSICAL_MONITOR[count];
                if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, pms))
                    continue;

                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        DisplayMeta meta;
                        gdiMeta.TryGetValue(gdiName, out meta);
                        string friendly = meta != null ? meta.FriendlyName : null;
                        string connType = meta != null ? meta.ConnectionType : "";
                        if (string.IsNullOrWhiteSpace(friendly))
                        {
                            friendly = !string.IsNullOrWhiteSpace(pms[i].szPhysicalMonitorDescription)
                                ? pms[i].szPhysicalMonitorDescription.Trim()
                                : Lang.S("Монитор", "Monitor");
                        }

                        rawList.Add(new MonitorDevice
                        {
                            Id = gdiName + "#" + i,
                            GdiDeviceName = gdiName,
                            PhysicalIndex = i,
                            FriendlyName = friendly,
                            ConnectionType = connType ?? "",
                            IsPrimary = isPrimary
                        });
                    }
                }
                finally
                {
                    DestroyPhysicalMonitors(count, pms);
                }
            }

            // Основной монитор — первым
            rawList.Sort(delegate (MonitorDevice a, MonitorDevice b)
            {
                if (a.IsPrimary != b.IsPrimary) return a.IsPrimary ? -1 : 1;
                return string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);
            });

            // Если два одинаковых монитора — добавляем индексы (1), (2)
            var nameCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in rawList)
            {
                int c;
                nameCounts.TryGetValue(m.FriendlyName, out c);
                nameCounts[m.FriendlyName] = c + 1;
            }
            var nameRunningIdx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in rawList)
            {
                if (nameCounts[m.FriendlyName] > 1)
                {
                    int idx;
                    nameRunningIdx.TryGetValue(m.FriendlyName, out idx);
                    idx++;
                    nameRunningIdx[m.FriendlyName] = idx;
                    m.FriendlyName = m.FriendlyName + " #" + idx;
                }
            }

            return rawList;
        }

        private void RecordVcpMax(string monitorId, byte code, uint max)
        {
            if (max < 10 || max > 10000) return;
            string key = monitorId + ":" + code;
            lock (_sync)
            {
                _vcpMaxByKey[key] = max;
            }
        }

        private uint PercentToRaw(string monitorId, byte code, int percent)
        {
            percent = Clamp(percent, 0, 100);
            uint max = 100;
            string key = monitorId + ":" + code;
            lock (_sync)
            {
                uint stored;
                if (_vcpMaxByKey.TryGetValue(key, out stored) && stored >= 10)
                    max = stored;
            }
            if (max == 100) return (uint)percent;
            return (uint)Math.Round(percent * (double)max / 100.0);
        }

        private static int RawToPercent(uint cur, uint max)
        {
            if (max == 0 || max == 100) return Clamp((int)cur, 0, 100);
            return Clamp((int)Math.Round(cur * 100.0 / max), 0, 100);
        }

        public List<MonitorSnapshot> ReadAllSnapshots()
        {
            lock (_busLock)
            {
                var devices = DiscoverMonitors();
                var result = new List<MonitorSnapshot>(devices.Count);

                foreach (var dev in devices)
                {
                    var snap = new MonitorSnapshot
                    {
                        MonitorId = dev.Id,
                        GdiDeviceName = dev.GdiDeviceName,
                        DeviceName = dev.FriendlyName,
                        ConnectionType = dev.ConnectionType,
                        Connected = false,
                        Brightness = -1,
                        Contrast = -1,
                        LastError = ""
                    };

                    try
                    {
                        WithFreshMonitorById(dev.Id, hPhys =>
                        {
                            uint pvct, cur, max;
                            RespectBusPause(dev.Id);
                            if (GetVCPFeatureAndVCPFeatureReply(hPhys, VcpBrightness, out pvct, out cur, out max))
                            {
                                RecordVcpMax(dev.Id, VcpBrightness, max);
                                snap.Brightness = RawToPercent(cur, max);
                                snap.Connected = true;
                            }
                            else
                            {
                                snap.LastError = FmtWin32Err("GetVCP(0x10)");
                            }
                            MarkBusTransaction(dev.Id);

                            RespectBusPause(dev.Id);
                            if (GetVCPFeatureAndVCPFeatureReply(hPhys, VcpContrast, out pvct, out cur, out max))
                            {
                                RecordVcpMax(dev.Id, VcpContrast, max);
                                snap.Contrast = RawToPercent(cur, max);
                                snap.Connected = true;
                            }
                            else if (string.IsNullOrEmpty(snap.LastError))
                            {
                                snap.LastError = FmtWin32Err("GetVCP(0x12)");
                            }
                            MarkBusTransaction(dev.Id);
                        });
                    }
                    catch (Exception ex)
                    {
                        snap.LastError = ex.Message;
                    }

                    UpdateStatus(dev.Id, snap.Connected, snap.LastError);
                    result.Add(snap);
                }

                return result;
            }
        }

        private void WorkerLoop()
        {
            while (!_disposed)
            {
                _signal.WaitOne(100);
                if (_disposed) break;

                while (!_disposed)
                {
                    string nextMonitorId = null;
                    DateTime nowUtc = DateTime.UtcNow;
                    lock (_sync)
                    {
                        foreach (var kv in _pendingByMonitor)
                        {
                            var v = kv.Value;
                            bool readyVerifyB = v.ExpectedBrightness.HasValue && nowUtc >= v.BrightnessVerifyAfterUtc;
                            bool readyVerifyC = v.ExpectedContrast.HasValue && nowUtc >= v.ContrastVerifyAfterUtc;
                            if (v.Brightness.HasValue || v.Contrast.HasValue || readyVerifyB || readyVerifyC)
                            {
                                nextMonitorId = kv.Key;
                                break;
                            }
                        }
                    }

                    if (nextMonitorId == null)
                        break;

                    // Склейка быстрых сдвигов ползунка (debounce)
                    Thread.Sleep(70);

                    int? targetB = null;
                    bool verifyB = false;
                    int? targetC = null;
                    bool verifyC = false;
                    int? expectedB = null;
                    int? expectedC = null;
                    nowUtc = DateTime.UtcNow;
                    lock (_sync)
                    {
                        PendingTarget pt;
                        if (_pendingByMonitor.TryGetValue(nextMonitorId, out pt))
                        {
                            targetB = pt.Brightness;
                            verifyB = pt.VerifyBrightness;
                            targetC = pt.Contrast;
                            verifyC = pt.VerifyContrast;
                            pt.Brightness = null;
                            pt.VerifyBrightness = false;
                            pt.Contrast = null;
                            pt.VerifyContrast = false;

                            if (!targetB.HasValue && pt.ExpectedBrightness.HasValue && nowUtc >= pt.BrightnessVerifyAfterUtc)
                            {
                                expectedB = pt.ExpectedBrightness;
                                pt.ExpectedBrightness = null;
                            }
                            if (!targetC.HasValue && pt.ExpectedContrast.HasValue && nowUtc >= pt.ContrastVerifyAfterUtc)
                            {
                                expectedC = pt.ExpectedContrast;
                                pt.ExpectedContrast = null;
                            }
                        }
                    }

                    if (targetB.HasValue)
                    {
                        lock (_sync)
                        {
                            PendingTarget pt;
                            if (_pendingByMonitor.TryGetValue(nextMonitorId, out pt) && pt.Brightness.HasValue)
                            {
                                targetB = pt.Brightness;
                                verifyB = verifyB || pt.VerifyBrightness;
                                pt.Brightness = null;
                                pt.VerifyBrightness = false;
                            }
                        }

                        lock (_busLock)
                        {
                            ExecuteSetVcpWithRetry(nextMonitorId, VcpBrightness, targetB.Value, verifyB);
                        }

                        if (!verifyB)
                        {
                            lock (_sync)
                            {
                                PendingTarget pt;
                                if (_pendingByMonitor.TryGetValue(nextMonitorId, out pt) && pt.ExpectedBrightness.HasValue)
                                    pt.BrightnessVerifyAfterUtc = DateTime.UtcNow.AddMilliseconds(300);
                            }
                        }
                    }

                    if (targetC.HasValue)
                    {
                        lock (_sync)
                        {
                            PendingTarget pt;
                            if (_pendingByMonitor.TryGetValue(nextMonitorId, out pt) && pt.Contrast.HasValue)
                            {
                                targetC = pt.Contrast;
                                verifyC = verifyC || pt.VerifyContrast;
                                pt.Contrast = null;
                                pt.VerifyContrast = false;
                            }
                        }

                        lock (_busLock)
                        {
                            ExecuteSetVcpWithRetry(nextMonitorId, VcpContrast, targetC.Value, verifyC);
                        }

                        if (!verifyC)
                        {
                            lock (_sync)
                            {
                                PendingTarget pt;
                                if (_pendingByMonitor.TryGetValue(nextMonitorId, out pt) && pt.ExpectedContrast.HasValue)
                                    pt.ContrastVerifyAfterUtc = DateTime.UtcNow.AddMilliseconds(280);
                            }
                        }
                    }

                    if (!targetB.HasValue && expectedB.HasValue)
                    {
                        lock (_busLock)
                        {
                            VerifyAndRepairVcp(nextMonitorId, VcpBrightness, expectedB.Value);
                        }
                    }

                    if (!targetC.HasValue && expectedC.HasValue)
                    {
                        lock (_busLock)
                        {
                            VerifyAndRepairVcp(nextMonitorId, VcpContrast, expectedC.Value);
                        }
                    }
                }
            }
        }

        private static bool IsDdcProtocolError(int err)
        {
            return err == unchecked((int)0xC0262589) ||
                   err == unchecked((int)0xC026258B) ||
                   err == unchecked((int)0xC026258A);
        }

        private void TryFlushDdcBuffer(string monitorId)
        {
            DateTime now = DateTime.UtcNow;
            DateTime lastFlush;
            if (_lastFlushUtcByMonitor.TryGetValue(monitorId, out lastFlush) && (now - lastFlush).TotalMilliseconds < 2000)
                return;
            _lastFlushUtcByMonitor[monitorId] = now;

            try
            {
                WithFreshMonitorById(monitorId, hPhys =>
                {
                    uint dummyLen;
                    GetCapabilitiesStringLength(hPhys, out dummyLen);
                    MarkBusTransaction(monitorId);
                });
                Thread.Sleep(150);
            }
            catch { }
        }

        private void VerifyAndRepairVcp(string monitorId, byte code, int expectedPercent)
        {
            int actualPercent = -1;
            bool readOk = false;
            int readErr = 0;
            try
            {
                WithFreshMonitorById(monitorId, hPhys =>
                {
                    RespectBusPause(monitorId);
                    uint pvct, cur, max;
                    if (GetVCPFeatureAndVCPFeatureReply(hPhys, code, out pvct, out cur, out max))
                    {
                        RecordVcpMax(monitorId, code, max);
                        actualPercent = RawToPercent(cur, max);
                        readOk = true;
                    }
                    else
                    {
                        readErr = Marshal.GetLastWin32Error();
                    }
                    MarkBusTransaction(monitorId);
                });
            }
            catch
            {
                readOk = false;
            }

            if (!readOk && !IsDdcProtocolError(readErr))
            {
                // Монитор не поддерживает чтение этого VCP (или не протокольный сбой) — не спамим повторами
                return;
            }

            if (!readOk && IsDdcProtocolError(readErr))
            {
                Log(Lang.F("[{0}] Сброс буфера DDC/CI после ошибки 0x{1:X8}...",
                    "[{0}] Flushing DDC/CI buffer after 0x{1:X8}...", monitorId, readErr));
                TryFlushDdcBuffer(monitorId);
                try
                {
                    WithFreshMonitorById(monitorId, hPhys =>
                    {
                        RespectBusPause(monitorId);
                        uint pvct, cur, max;
                        if (GetVCPFeatureAndVCPFeatureReply(hPhys, code, out pvct, out cur, out max))
                        {
                            RecordVcpMax(monitorId, code, max);
                            actualPercent = RawToPercent(cur, max);
                            readOk = true;
                        }
                        MarkBusTransaction(monitorId);
                    });
                }
                catch { readOk = false; }
            }

            if (!readOk || Math.Abs(actualPercent - expectedPercent) > 1)
            {
                string paramRu = (code == VcpContrast) ? "контраста" : "яркости";
                string paramEn = (code == VcpContrast) ? "Contrast" : "Brightness";
                Log(Lang.F("[{0}] Рассинхрон {1} (монитор {2}%, цель {3}%) — повторная отправка...",
                    "[{0}] {1} mismatch (monitor {2}%, expected {3}%) — re-applying...",
                    monitorId, Lang.S(paramRu, paramEn), readOk ? actualPercent.ToString() : "?", expectedPercent));
                ExecuteSetVcpWithRetry(monitorId, code, expectedPercent, true);
            }
        }

        private bool ExecuteSetVcpWithRetry(string monitorId, byte code, int percentValue, bool verify)
        {
            string lastErr = "";
            for (int attempt = 1; attempt <= MaxRetries; attempt++)
            {
                bool needBusFlush = false;
                uint rawValue = PercentToRaw(monitorId, code, percentValue);
                try
                {
                    bool ok = false;
                    int setErr = 0;
                    WithFreshMonitorById(monitorId, hPhys =>
                    {
                        RespectBusPause(monitorId);
                        ok = SetVCPFeature(hPhys, code, rawValue);
                        if (!ok)
                        {
                            setErr = Marshal.GetLastWin32Error();
                            lastErr = FmtWin32Err(string.Format("[{0}] SetVCP(0x{1:X2}={2}, try {3})", monitorId, code, rawValue, attempt));
                            if (IsDdcProtocolError(setErr) || (setErr == 0x1F && attempt >= 2))
                                needBusFlush = true;
                        }
                        MarkBusTransaction(monitorId);
                    });

                    if (ok && verify)
                    {
                        Thread.Sleep(110);
                        bool readOk = false;
                        uint actual = 0;
                        uint readMax = 100;
                        int readErr = 0;
                        WithFreshMonitorById(monitorId, hPhys =>
                        {
                            RespectBusPause(monitorId);
                            uint pvct, cur, max;
                            readOk = GetVCPFeatureAndVCPFeatureReply(hPhys, code, out pvct, out cur, out max);
                            if (readOk)
                            {
                                RecordVcpMax(monitorId, code, max);
                                actual = cur;
                                readMax = max;
                            }
                            else
                            {
                                readErr = Marshal.GetLastWin32Error();
                            }
                            MarkBusTransaction(monitorId);
                        });

                        if (!readOk && IsDdcProtocolError(readErr))
                        {
                            ok = false;
                            needBusFlush = true;
                            lastErr = string.Format("[{0}] Verify VCP(0x{1:X2}) DDC error 0x{2:X8} (try {3})",
                                monitorId, code, readErr, attempt);
                        }
                        else if (readOk)
                        {
                            uint expectedRaw = PercentToRaw(monitorId, code, percentValue);
                            if (Math.Abs((int)actual - (int)expectedRaw) > 1)
                            {
                                ok = false;
                                lastErr = string.Format("[{0}] Verify VCP(0x{1:X2}): sent {2}, monitor reports {3}/{4} (try {5})",
                                    monitorId, code, expectedRaw, actual, readMax, attempt);
                            }
                        }
                    }

                    if (ok)
                    {
                        UpdateStatus(monitorId, true, "");
                        NotifyCompleted(monitorId, true);
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    lastErr = "[" + monitorId + "] " + ex.Message;
                }

                Log("DDC retry " + attempt + "/" + MaxRetries + ": " + lastErr);
                if (attempt < MaxRetries)
                {
                    if (needBusFlush)
                        TryFlushDdcBuffer(monitorId);
                    int idx = Math.Min(attempt - 1, RetryDelaysMs.Length - 1);
                    Thread.Sleep(RetryDelaysMs[idx]);
                }
            }

            UpdateStatus(monitorId, false, lastErr);
            NotifyCompleted(monitorId, false);
            Log("DDC FAILED: " + lastErr);
            return false;
        }

        private void NotifyCompleted(string monitorId, bool ok)
        {
            var h = OnCommandCompleted;
            if (h != null)
            {
                try { h(monitorId, ok); } catch { }
            }
        }

        private void UpdateStatus(string monitorId, bool ok, string err)
        {
            bool changed;
            lock (_sync)
            {
                bool prevOk;
                string prevErr;
                bool hasPrev = _lastOkByMonitor.TryGetValue(monitorId, out prevOk);
                _lastErrByMonitor.TryGetValue(monitorId, out prevErr);

                changed = !hasPrev || (prevOk != ok) || (!ok && prevErr != err);
                _lastOkByMonitor[monitorId] = ok;
                _lastErrByMonitor[monitorId] = err ?? "";
            }

            if (changed)
            {
                var h = OnConnectionStatusChanged;
                if (h != null)
                {
                    try { h(monitorId, ok, err ?? ""); } catch { }
                }
            }
        }

        private void RespectBusPause(string monitorId)
        {
            DateTime lastTick;
            if (!_lastBusTickByMonitor.TryGetValue(monitorId, out lastTick) || lastTick == DateTime.MinValue)
                return;

            double elapsed = (DateTime.UtcNow - lastTick).TotalMilliseconds;
            int wait = MinCommandIntervalMs - (int)elapsed;
            if (wait > 0 && wait <= 500)
                Thread.Sleep(wait);
        }

        private void MarkBusTransaction(string monitorId)
        {
            _lastBusTickByMonitor[monitorId] = DateTime.UtcNow;
        }

        private static void WithFreshMonitorById(string monitorId, Action<IntPtr> action)
        {
            string targetGdi = monitorId;
            int targetIdx = 0;
            int sharp = monitorId.LastIndexOf('#');
            if (sharp > 0)
            {
                targetGdi = monitorId.Substring(0, sharp);
                int.TryParse(monitorId.Substring(sharp + 1), out targetIdx);
            }

            var hMonitors = new List<IntPtr>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate (IntPtr hMon, IntPtr hdc, ref RECT rc, IntPtr data)
            {
                hMonitors.Add(hMon);
                return true;
            }, IntPtr.Zero);

            if (hMonitors.Count == 0)
                throw new InvalidOperationException(Lang.S("Активные дисплеи (HMONITOR) не найдены.", "No active displays (HMONITOR) found."));

            Exception firstError = null;
            bool executed = false;

            foreach (var hMon in hMonitors)
            {
                var mi = new MONITORINFOEX();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
                if (!GetMonitorInfo(hMon, ref mi))
                    continue;

                string gdiName = (mi.szDevice ?? "").Trim();
                if (!string.Equals(gdiName, targetGdi, StringComparison.OrdinalIgnoreCase))
                    continue;

                uint count;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out count) || count == 0)
                    continue;

                var pms = new PHYSICAL_MONITOR[count];
                if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, pms))
                {
                    if (firstError == null)
                        firstError = new Win32Exception(Marshal.GetLastWin32Error());
                    continue;
                }

                try
                {
                    if (targetIdx >= 0 && targetIdx < (int)count)
                    {
                        action(pms[targetIdx].hPhysicalMonitor);
                        executed = true;
                    }
                }
                finally
                {
                    DestroyPhysicalMonitors(count, pms);
                }

                if (executed) break;
            }

            if (!executed && firstError != null)
                throw firstError;
            if (!executed)
                throw new InvalidOperationException(Lang.F("Не удалось получить физический монитор ({0}).", "Failed to acquire physical monitor ({0}).", monitorId));
        }

        public static string ShortTechName(uint t)
        {
            switch (t)
            {
                case 0: return "VGA";
                case 4: return "DVI";
                case 5: return "HDMI";
                case 6: return "LVDS";
                case 10: return "DP";
                case 11: return "eDP";
                case 15: return "Internal";
                default: return "";
            }
        }

        public static Dictionary<string, DisplayMeta> BuildGdiDisplayMetaMap()
        {
            var map = new Dictionary<string, DisplayMeta>(StringComparer.OrdinalIgnoreCase);
            try
            {
                uint numPaths, numModes;
                if (GetDisplayConfigBufferSizes(2 /*QDC_ONLY_ACTIVE_PATHS*/, out numPaths, out numModes) != 0 || numPaths == 0)
                    return map;

                var paths = new DISPLAYCONFIG_PATH_INFO[numPaths];
                var modes = new DISPLAYCONFIG_MODE_INFO[numModes];
                if (QueryDisplayConfig(2, ref numPaths, paths, ref numModes, modes, IntPtr.Zero) != 0)
                    return map;

                for (int i = 0; i < numPaths; i++)
                {
                    var sdn = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                    sdn.header.type = 1; // DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME
                    sdn.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME));
                    sdn.header.adapterId = paths[i].sourceInfo.adapterId;
                    sdn.header.id = paths[i].sourceInfo.id;
                    if (DisplayConfigGetDeviceInfo(ref sdn) != 0 || string.IsNullOrWhiteSpace(sdn.viewGdiDeviceName))
                        continue;

                    var tdn = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
                    tdn.header.type = 2; // DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME
                    tdn.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_TARGET_DEVICE_NAME));
                    tdn.header.adapterId = paths[i].targetInfo.adapterId;
                    tdn.header.id = paths[i].targetInfo.id;

                    string friendly = "";
                    if (DisplayConfigGetDeviceInfo(ref tdn) == 0 && !string.IsNullOrWhiteSpace(tdn.monitorFriendlyDeviceName))
                        friendly = tdn.monitorFriendlyDeviceName.Trim();

                    string gdi = sdn.viewGdiDeviceName.Trim();
                    if (!map.ContainsKey(gdi))
                    {
                        map[gdi] = new DisplayMeta
                        {
                            FriendlyName = friendly,
                            ConnectionType = ShortTechName(paths[i].targetInfo.outputTechnology)
                        };
                    }
                }
            }
            catch { }
            return map;
        }

        public string RunDiagnosticReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== SunBright DDC/CI Diagnostic Report ===");
            sb.AppendLine("Time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("OS: " + Environment.OSVersion + " | Arch: " + (IntPtr.Size == 8 ? "x64" : "x86"));

            AppendRegistryGpuInfo(sb);
            AppendDisplayConfigReport(sb);

            lock (_busLock)
            {
                var gdiMap = BuildGdiDisplayMetaMap();
                sb.AppendLine();
                sb.AppendLine("--- DXVA2 / DDC/CI Probe (Read-Only) ---");
                var hMonitors = new List<IntPtr>();
                EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate (IntPtr hMon, IntPtr hdc, ref RECT rc, IntPtr data)
                {
                    hMonitors.Add(hMon);
                    return true;
                }, IntPtr.Zero);

                sb.AppendLine("HMONITOR count: " + hMonitors.Count);
                foreach (var hMon in hMonitors)
                {
                    var mi = new MONITORINFOEX();
                    mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
                    string gdi = "";
                    if (GetMonitorInfo(hMon, ref mi))
                    {
                        gdi = (mi.szDevice ?? "").Trim();
                        DisplayMeta meta;
                        gdiMap.TryGetValue(gdi, out meta);
                        string friendly = meta != null ? meta.FriendlyName : "";
                        string conn = meta != null ? meta.ConnectionType : "";
                        sb.AppendLine(string.Format("HMONITOR 0x{0:X} | Device={1} | Friendly='{2}' | Conn='{3}' | Rect=({4},{5})-({6},{7}) | Flags={8}",
                            hMon.ToInt64(), gdi, friendly ?? "", conn ?? "", mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom, mi.dwFlags));
                    }

                    uint count;
                    if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out count))
                    {
                        sb.AppendLine("  GetNumberOfPhysicalMonitorsFromHMONITOR FAILED: " + FmtWin32Err("Err"));
                        continue;
                    }
                    sb.AppendLine("  Physical monitor count: " + count);
                    if (count == 0) continue;

                    var pms = new PHYSICAL_MONITOR[count];
                    if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, pms))
                    {
                        sb.AppendLine("  GetPhysicalMonitorsFromHMONITOR FAILED: " + FmtWin32Err("Err"));
                        continue;
                    }

                    try
                    {
                        for (int i = 0; i < count; i++)
                        {
                            string monKey = gdi + "#" + i;
                            var pm = pms[i];
                            sb.AppendLine(string.Format("  Physical[{0}] ({1}): Desc='{2}'", i, monKey, pm.szPhysicalMonitorDescription));

                            byte[] vcpCodes = new byte[] { 0x10, 0x12, 0xD6, 0x60 };
                            foreach (byte code in vcpCodes)
                            {
                                uint pvct, curV, maxV;
                                RespectBusPause(monKey);
                                if (GetVCPFeatureAndVCPFeatureReply(pm.hPhysicalMonitor, code, out pvct, out curV, out maxV))
                                    sb.AppendLine(string.Format("    GetVCP(0x{0:X2}) OK: type={1}, cur={2}, max={3}", code, pvct, curV, maxV));
                                else
                                    sb.AppendLine("    " + FmtWin32Err(string.Format("GetVCP(0x{0:X2}) FAILED", code)));
                                MarkBusTransaction(monKey);
                            }

                            uint minB, curB, maxB;
                            RespectBusPause(monKey);
                            if (GetMonitorBrightness(pm.hPhysicalMonitor, out minB, out curB, out maxB))
                                sb.AppendLine(string.Format("    GetMonitorBrightness OK: min={0}, cur={1}, max={2}", minB, curB, maxB));
                            else
                                sb.AppendLine("    " + FmtWin32Err("GetMonitorBrightness FAILED"));
                            MarkBusTransaction(monKey);

                            uint minC, curC, maxC;
                            RespectBusPause(monKey);
                            if (GetMonitorContrast(pm.hPhysicalMonitor, out minC, out curC, out maxC))
                                sb.AppendLine(string.Format("    GetMonitorContrast OK: min={0}, cur={1}, max={2}", minC, curC, maxC));
                            else
                                sb.AppendLine("    " + FmtWin32Err("GetMonitorContrast FAILED"));
                            MarkBusTransaction(monKey);

                            uint caps, colorTemps;
                            RespectBusPause(monKey);
                            if (GetMonitorCapabilities(pm.hPhysicalMonitor, out caps, out colorTemps))
                                sb.AppendLine(string.Format("    GetMonitorCapabilities OK: caps=0x{0:X}, colorTemps=0x{1:X}", caps, colorTemps));
                            else
                                sb.AppendLine("    " + FmtWin32Err("GetMonitorCapabilities FAILED"));
                            MarkBusTransaction(monKey);

                            uint capLen;
                            RespectBusPause(monKey);
                            if (GetCapabilitiesStringLength(pm.hPhysicalMonitor, out capLen))
                            {
                                var capSb = new StringBuilder((int)capLen);
                                RespectBusPause(monKey);
                                if (CapabilitiesRequestAndCapabilitiesReply(pm.hPhysicalMonitor, capSb, capLen))
                                    sb.AppendLine("    CapabilitiesString OK: " + capSb.ToString());
                                else
                                    sb.AppendLine("    " + FmtWin32Err("CapabilitiesReply FAILED"));
                            }
                            else
                            {
                                sb.AppendLine("    " + FmtWin32Err("GetCapabilitiesStringLength FAILED"));
                            }
                            MarkBusTransaction(monKey);
                        }
                    }
                    finally
                    {
                        DestroyPhysicalMonitors(count, pms);
                    }
                }
            }

            return sb.ToString();
        }

        private static void AppendRegistryGpuInfo(StringBuilder sb)
        {
            sb.AppendLine();
            sb.AppendLine("--- GPU Drivers & Power ---");
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power"))
                {
                    sb.AppendLine("FastStartup (HiberbootEnabled): " + (k != null ? k.GetValue("HiberbootEnabled") : "null"));
                }
                using (var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (cls != null)
                    {
                        foreach (string sub in cls.GetSubKeyNames())
                        {
                            if (!sub.StartsWith("0")) continue;
                            using (var sk = cls.OpenSubKey(sub))
                            {
                                if (sk == null) continue;
                                object desc = sk.GetValue("DriverDesc");
                                if (desc == null) continue;
                                object ver = sk.GetValue("DriverVersion");
                                object radeon = sk.GetValue("RadeonSoftwareVersion");
                                object ulps = sk.GetValue("EnableUlps");
                                sb.AppendLine(string.Format("GPU[{0}]: {1} | Driver={2} | Adrenalin={3} | EnableUlps={4}",
                                    sub, desc, ver, radeon, ulps));
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { sb.AppendLine("GPU Registry err: " + ex.Message); }
        }

        private static string TechName(uint t)
        {
            switch (t)
            {
                case 0: return "HD15(VGA)";
                case 4: return "DVI";
                case 5: return "HDMI";
                case 10: return "DisplayPort_External";
                case 11: return "DisplayPort_Embedded";
                default: return "Tech(" + t + ")";
            }
        }

        private static void AppendDisplayConfigReport(StringBuilder sb)
        {
            sb.AppendLine();
            sb.AppendLine("--- Windows DisplayConfig (CCD) ---");
            try
            {
                uint numPaths, numModes;
                int r = GetDisplayConfigBufferSizes(2, out numPaths, out numModes);
                if (r != 0) { sb.AppendLine("GetDisplayConfigBufferSizes failed: " + r); return; }
                var paths = new DISPLAYCONFIG_PATH_INFO[numPaths];
                var modes = new DISPLAYCONFIG_MODE_INFO[numModes];
                r = QueryDisplayConfig(2, ref numPaths, paths, ref numModes, modes, IntPtr.Zero);
                if (r != 0) { sb.AppendLine("QueryDisplayConfig failed: " + r); return; }

                for (int i = 0; i < numPaths; i++)
                {
                    var p = paths[i];
                    double hz = p.targetInfo.refreshRate.Denominator > 0
                        ? (double)p.targetInfo.refreshRate.Numerator / p.targetInfo.refreshRate.Denominator
                        : 0;

                    var sdn = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                    sdn.header.type = 1;
                    sdn.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME));
                    sdn.header.adapterId = p.sourceInfo.adapterId;
                    sdn.header.id = p.sourceInfo.id;
                    int rSrc = DisplayConfigGetDeviceInfo(ref sdn);

                    var tdn = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
                    tdn.header.type = 2;
                    tdn.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_TARGET_DEVICE_NAME));
                    tdn.header.adapterId = p.targetInfo.adapterId;
                    tdn.header.id = p.targetInfo.id;
                    int rName = DisplayConfigGetDeviceInfo(ref tdn);

                    var hdr = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
                    hdr.header.type = 9;
                    hdr.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO));
                    hdr.header.adapterId = p.targetInfo.adapterId;
                    hdr.header.id = p.targetInfo.id;
                    int rHdr = DisplayConfigGetDeviceInfo(ref hdr);

                    bool hdrSupp = (hdr.value & 1) != 0;
                    bool hdrEn = (hdr.value & 2) != 0;

                    sb.AppendLine(string.Format("Path[{0}]: GDI={1} | Name={2} | MfrId=0x{3:X4} | ProdId=0x{4:X4} | Tech={5} | Hz={6:F3} | HDR(supp={7},en={8},bpc={9})",
                        i,
                        rSrc == 0 ? sdn.viewGdiDeviceName : ("err=" + rSrc),
                        rName == 0 ? tdn.monitorFriendlyDeviceName : ("err=" + rName),
                        tdn.edidManufactureId,
                        tdn.edidProductCodeId,
                        TechName(p.targetInfo.outputTechnology),
                        hz,
                        rHdr == 0 ? hdrSupp.ToString() : ("err=" + rHdr),
                        hdrEn,
                        hdr.bitsPerColorChannel));
                }
            }
            catch (Exception ex) { sb.AppendLine("DisplayConfig err: " + ex.Message); }
        }

        private static string FmtWin32Err(string prefix)
        {
            int err = Marshal.GetLastWin32Error();
            return string.Format("{0}: 0x{1:X8} ({2})", prefix, err, new Win32Exception(err).Message);
        }

        private static int Clamp(int val, int min, int max)
        {
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }

        public void Dispose()
        {
            _disposed = true;
            _signal.Set();
            try { _worker.Join(500); } catch { }
            _signal.Dispose();
        }

        // ================= Win32 P/Invoke =================
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szPhysicalMonitorDescription;
        }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetMonitorCapabilities(IntPtr hMonitor, out uint pdwMonitorCapabilities, out uint pdwSupportedColorTemperatures);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetCapabilitiesStringLength(IntPtr hMonitor, out uint pdwCapabilitiesStringLengthInCharacters);

        [DllImport("dxva2.dll", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern bool CapabilitiesRequestAndCapabilitiesReply(IntPtr hMonitor, StringBuilder pszASCIICapabilitiesString, uint dwCapabilitiesStringLengthInCharacters);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetMonitorContrast(IntPtr hMonitor, out uint pdwMinimumContrast, out uint pdwCurrentContrast, out uint pdwMaximumContrast);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hMonitor, byte bVCPCode, out uint pvct, out uint pdwCurrentValue, out uint pdwMaximumValue);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool SetVCPFeature(IntPtr hMonitor, byte bVCPCode, uint dwNewValue);

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID { public uint LowPart; public int HighPart; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_RATIONAL { public uint Numerator; public uint Denominator; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_SOURCE_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint outputTechnology;
            public uint rotation;
            public uint scaling;
            public DISPLAYCONFIG_RATIONAL refreshRate;
            public uint scanLineOrdering;
            public int targetAvailable;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_INFO
        {
            public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
            public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
            public uint flags;
        }

        [StructLayout(LayoutKind.Explicit, Size = 64)]
        private struct DISPLAYCONFIG_MODE_INFO
        {
            [FieldOffset(0)] public uint infoType;
            [FieldOffset(4)] public uint id;
            [FieldOffset(8)] public LUID adapterId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
        {
            public uint type;
            public uint size;
            public LUID adapterId;
            public uint id;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string viewGdiDeviceName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_TARGET_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint flags;
            public uint outputTechnology;
            public ushort edidManufactureId;
            public ushort edidProductCodeId;
            public uint connectorInstance;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            public string monitorFriendlyDeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string monitorDevicePath;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint value;
            public uint colorEncoding;
            public int bitsPerColorChannel;
        }

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
            ref uint numModeInfoArrayElements, [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, IntPtr currentTopologyId);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME requestPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO requestPacket);
    }

    public static class GammaController
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RAMP
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
            public ushort[] Red;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
            public ushort[] Green;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
            public ushort[] Blue;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern bool SetDeviceGammaRamp(IntPtr hDC, ref RAMP lpRamp);

        [DllImport("gdi32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr CreateDC(string lpszDriver, string lpszDevice, string lpszOutput, IntPtr lpInitData);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        public static bool ApplyVideoBrightness(string gdiDeviceName, int level)
        {
            if (level < -50) level = -50;
            if (level > 50) level = 50;

            var ramp = new RAMP
            {
                Red = new ushort[256],
                Green = new ushort[256],
                Blue = new ushort[256]
            };

            for (int i = 0; i < 256; i++)
            {
                double norm = i / 255.0;
                double mapped;

                if (level == 0)
                {
                    mapped = norm;
                }
                else if (level < 0)
                {
                    double scale = 1.0 + (level / 115.0);
                    double gamma = 1.0 + ((-level) / 85.0);
                    mapped = Math.Pow(norm, gamma) * scale;
                }
                else
                {
                    double gamma = 1.0 + (level / 55.0);
                    mapped = Math.Pow(norm, 1.0 / gamma);
                }

                int val = (int)Math.Round(mapped * 65535.0);
                if (val < 0) val = 0;
                if (val > 65535) val = 65535;
                ushort u = (ushort)val;

                ramp.Red[i] = u;
                ramp.Green[i] = u;
                ramp.Blue[i] = u;
            }

            bool applied = false;
            if (!string.IsNullOrWhiteSpace(gdiDeviceName))
            {
                IntPtr hdcMon = CreateDC("DISPLAY", gdiDeviceName, null, IntPtr.Zero);
                if (hdcMon != IntPtr.Zero)
                {
                    try { applied = SetDeviceGammaRamp(hdcMon, ref ramp); }
                    finally { DeleteDC(hdcMon); }
                }
            }

            if (!applied)
            {
                IntPtr hdcScreen = GetDC(IntPtr.Zero);
                if (hdcScreen != IntPtr.Zero)
                {
                    try { applied = SetDeviceGammaRamp(hdcScreen, ref ramp); }
                    finally { ReleaseDC(IntPtr.Zero, hdcScreen); }
                }
            }

            return applied;
        }
    }
}
