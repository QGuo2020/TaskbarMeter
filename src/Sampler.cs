using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace TaskbarMeter
{
    /// <summary>一次采样得到的全部指标。</summary>
    internal sealed class Sample
    {
        public float CpuLoad;

        public bool HasTemp;
        public float Temp;
        public bool HasCoreMax;
        public float CoreMax;

        public bool HasPower;
        public float PowerW;
        public bool HasCoresPower;
        public float CoresPowerW;

        public float MemPct;
        public double MemUsedGb;
        public double MemTotalGb;

        public bool HasNet;
        public double NetUpBps;
        public double NetDownBps;

        public bool HasDisk;
        public double DiskReadBps;
        public double DiskWriteBps;
    }

    /// <summary>
    /// 指标采集器：
    /// CPU/内存/网速/磁盘走系统 API（零依赖、无需提权）；
    /// 温度与功率通过反射调用 LibreHardwareMonitorLib（需 PawnIO 驱动 + 管理员权限），
    /// 不可用时自动降级为“--”，不影响其他指标。
    /// </summary>
    internal sealed class Sampler : IDisposable
    {
        private static bool _resolverInstalled;
        private const int IfRowSize = 860;

        private ulong _prevIdle;
        private ulong _prevTotal;
        private bool _havePrev;
        private float _lastCpuLoad;

        private Dictionary<int, NetCounter> _netCounters = new Dictionary<int, NetCounter>();
        private HashSet<int> _netIndices;
        private DateTime _netIndexTime = DateTime.MinValue;
        private long _netTimestamp;
        private bool _netPrimed;

        private PerformanceCounter _diskRead;
        private PerformanceCounter _diskWrite;
        private bool _diskOk;
        private long _diskTimestamp;

        private Type _computerType;
        private object _computer;
        private object _cpu;
        private MethodInfo _cpuUpdate;
        private PropertyInfo _sensorValueProp;
        private object _tempSensor;
        private object _coreMaxSensor;
        private object _packageSensor;
        private object _coresPowerSensor;
        private readonly List<object> _sumPowerSensors = new List<object>();
        private string _sensorSummary = "";

        private volatile bool _lhmOk;
        private string _lhmError = "";
        private string _lhmVersion = "";
        private int _consecutiveFailures;
        private bool _disposed;

        private struct NetCounter
        {
            public uint In;
            public uint Out;
        }

        public bool HasAdmin { get; private set; }
        public bool HasPawnIo { get; private set; }
        public bool LhmActive { get { return _lhmOk; } }
        public string LhmError { get { return _lhmError; } }
        public string LhmVersion { get { return _lhmVersion; } }

        public string StatusText
        {
            get
            {
                if (_lhmOk) return "温度/功率: LibreHardwareMonitor " + _lhmVersion + " + PawnIO";
                return "温度/功率不可用: " + _lhmError;
            }
        }

        /// <summary>轻量初始化：只做毫秒级的检测，让挂件立刻出现。</summary>
        public void Initialize()
        {
            Stopwatch sw = Stopwatch.StartNew();
            HasAdmin = IsAdministrator();
            HasPawnIo = PawnIoInstalled();
            long t0 = sw.ElapsedMilliseconds;
            try { InitDisk(); }
            catch (Exception ex) { Diag.Write("disk init failed: " + ex.Message); }
            Diag.Write("sampler init admin=" + HasAdmin + " pawnio=" + HasPawnIo +
                       " detect=" + t0 + "ms disk=" + (sw.ElapsedMilliseconds - t0) + "ms");
        }

        /// <summary>
        /// 硬件监控初始化（LibreHardwareMonitor + PawnIO，约 1~2 秒）。
        /// 必须在后台线程调用：只在这里最后一步把 _lhmOk 置真，
        /// 避免 UI 线程在半初始化状态下读传感器。
        /// </summary>
        public void InitializeHardware()
        {
            try { LoadLhm(); }
            catch (Exception ex)
            {
                _lhmError = Describe(ex);
                _lhmOk = false;
            }
            Diag.Write("sampler hardware: lhmOk=" + _lhmOk + " err=" + _lhmError +
                       " ver=" + _lhmVersion);
        }
        private static bool IsAdministrator()
        {
            try
            {
                return new WindowsPrincipal(WindowsIdentity.GetCurrent())
                    .IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        private static bool PawnIoInstalled()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine
                    .OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO"))
                {
                    return k != null;
                }
            }
            catch { return false; }
        }

        private void InitDisk()
        {
            try
            {
                _diskRead = new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", "_Total", true);
                _diskWrite = new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", "_Total", true);
                _diskRead.NextValue();
                _diskWrite.NextValue();
                _diskTimestamp = Stopwatch.GetTimestamp();
                _diskOk = true;
            }
            catch (Exception ex)
            {
                Diag.Write("PhysicalDisk counters unavailable: " + ex.Message);
                _diskOk = false;
            }
        }

        private void LoadLhm()
        {
            string libDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "lib");
            string libPath = Path.Combine(libDir, "LibreHardwareMonitorLib.dll");



            // 非提权虽然能打开 PawnIO，但 MSR 读出来是 0/空，属于假数据，
            // 所以仍然要求管理员权限，且失败时直接不显示这两项。
            if (!HasAdmin)
            {
                _lhmError = "需要管理员权限（右键菜单 → 以管理员身份重启）";
                return;
            }

            Assembly asm;
            if (File.Exists(libPath))
            {
                if (!_resolverInstalled)
                {
                    AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs args)
                    {
                        try
                        {
                            string simple = new AssemblyName(args.Name).Name + ".dll";
                            string candidate = Path.Combine(libDir, simple);
                            if (File.Exists(candidate)) return Assembly.LoadFrom(candidate);
                        }
                        catch { }
                        return null;
                    };
                    _resolverInstalled = true;
                }
                asm = Assembly.LoadFrom(libPath);
            }
            else
            {
                // 单文件发布：依赖打包在 exe 里
                asm = EmbeddedLibs.Load("LibreHardwareMonitorLib");
                if (asm == null)
                {
                    _lhmError = "缺少硬件监控库（lib 目录或内置资源）";
                    return;
                }
            }
            _lhmVersion = asm.GetName().Version.ToString(3);

            _computerType = asm.GetType("LibreHardwareMonitor.Hardware.Computer", true);
            _computer = Activator.CreateInstance(_computerType);
            // 只启用 CPU：避免 SMBus / 存储 / 显卡探测，省资源也少碰硬件。
            SetComputerFlag("IsCpuEnabled", true);
            SetComputerFlag("IsMotherboardEnabled", false);
            SetComputerFlag("IsControllerEnabled", false);
            SetComputerFlag("IsStorageEnabled", false);
            SetComputerFlag("IsGpuEnabled", false);
            SetComputerFlag("IsMemoryEnabled", false);

            _computerType.GetMethod("Open").Invoke(_computer, null);

            object hardware = _computerType.GetProperty("Hardware").GetValue(_computer, null);
            foreach (object hw in (IEnumerable)hardware)
            {
                Type th = hw.GetType();
                if (Convert.ToString(th.GetProperty("HardwareType").GetValue(hw, null)) != "Cpu") continue;
                _cpu = hw;
                _cpuUpdate = th.GetMethod("Update");
                break;
            }

            if (_cpu == null)
            {
                _lhmError = "未检测到 CPU 硬件对象";
                return;
            }

            Type sensorType = null;
            object sensors = _cpu.GetType().GetProperty("Sensors").GetValue(_cpu, null);
            List<object> tempSensors = new List<object>();
            List<object> powerSensors = new List<object>();
            StringBuilder available = new StringBuilder();
            foreach (object s in (IEnumerable)sensors)
            {
                if (sensorType == null)
                {
                    sensorType = s.GetType();
                    _sensorValueProp = sensorType.GetProperty("Value");
                }
                string st = Convert.ToString(sensorType.GetProperty("SensorType").GetValue(s, null));
                string sn = Convert.ToString(sensorType.GetProperty("Name").GetValue(s, null));
                if (st == "Temperature")
                {
                    tempSensors.Add(s);
                }
                else if (st == "Power")
                {
                    powerSensors.Add(s);
                }
                if (st == "Temperature" || st == "Power")
                {
                    if (available.Length > 0) available.Append(", ");
                    available.Append(st).Append(':').Append(sn);
                }
            }

            // 不同平台 / LibreHardwareMonitor 版本的传感器命名不同：
            //   Intel：CPU Package / Core Max / CPU Cores
            //   AMD Ryzen：Core (Tctl/Tdie) / Package / Core #N (SMU)
            // 按优先级匹配，并保留通用兜底，避免只认 Intel 名字导致 AMD 上温度/功率永久缺失。
            _tempSensor = PickSensor(tempSensors, new string[] {
                "CPU Package", "Core (Tctl/Tdie)", "Core (Tdie)", "Core (Tctl)",
                "Tctl/Tdie", "Package", "Core Max"
            });
            if (_tempSensor == null) _tempSensor = FirstSensor(tempSensors);

            _coreMaxSensor = PickSensor(tempSensors, new string[] {
                "Core Max", "CCD1 (Tdie)", "Core (Tctl/Tdie)", "Core (Tdie)"
            });
            if (ReferenceEquals(_coreMaxSensor, _tempSensor)) _coreMaxSensor = null;

            _packageSensor = PickSensor(powerSensors, new string[] {
                "CPU Package", "Package", "CPU Cores", "Cores", "CPU"
            });
            _coresPowerSensor = PickSensor(powerSensors, new string[] {
                "CPU Cores", "Cores"
            });
            if (ReferenceEquals(_coresPowerSensor, _packageSensor)) _coresPowerSensor = null;

            // 部分 AMD 平台只有每核心 SMU 功率、没有 Package 总功率：求和兜底。
            _sumPowerSensors.Clear();
            if (_packageSensor == null)
            {
                foreach (object s in powerSensors)
                {
                    string sn = Convert.ToString(sensorType.GetProperty("Name").GetValue(s, null));
                    if (sn != null && sn.IndexOf("(SMU)", StringComparison.OrdinalIgnoreCase) >= 0)
                        _sumPowerSensors.Add(s);
                }
            }

            _sensorSummary = "temp=" + SensorName(_tempSensor) +
                             " coreMax=" + SensorName(_coreMaxSensor) +
                             " power=" + SensorName(_packageSensor) +
                             (_sumPowerSensors.Count > 0 ? ("(sum" + _sumPowerSensors.Count + ")") : "") +
                             " coresPower=" + SensorName(_coresPowerSensor);
            Diag.Write("lhm sensors: " + _sensorSummary + " | available: " + available);

            bool ok = true;
            _lhmError = "";

            for (int i = 0; i < 3; i++)
            {
                try { _cpuUpdate.Invoke(_cpu, null); } catch { }
                if (ReadFloat(_tempSensor).HasValue || ReadFloat(_packageSensor).HasValue) break;
                System.Threading.Thread.Sleep(120);
            }

            if (_tempSensor == null && _packageSensor == null && _sumPowerSensors.Count == 0)
            {
                ok = false;
                _lhmError = "未找到 CPU 温度/功率传感器";
            }
            else if (!ReadFloat(_tempSensor).HasValue && !ReadFloat(_packageSensor).HasValue &&
                     _sumPowerSensors.Count == 0)
            {
                if (!HasPawnIo)
                {
                    ok = false;
                    _lhmError = "未安装 PawnIO 驱动（需管理员安装一次）";
                }
                else
                {
                    _lhmError = "传感器暂无数值";
                }
            }
            _lhmOk = ok;
        }

        private static object PickSensor(List<object> sensors, string[] preferredNames)
        {
            if (sensors == null || sensors.Count == 0) return null;
            foreach (string want in preferredNames)
            {
                foreach (object s in sensors)
                {
                    string sn = Convert.ToString(s.GetType().GetProperty("Name").GetValue(s, null));
                    if (string.Equals(sn, want, StringComparison.OrdinalIgnoreCase)) return s;
                }
            }
            return null;
        }

        private static object FirstSensor(List<object> sensors)
        {
            if (sensors == null) return null;
            foreach (object s in sensors) return s;
            return null;
        }

        private static string SensorName(object sensor)
        {
            if (sensor == null) return "-";
            try
            {
                object n = sensor.GetType().GetProperty("Name").GetValue(sensor, null);
                return n == null ? "-" : Convert.ToString(n);
            }
            catch { return "?"; }
        }

        private void SetComputerFlag(string name, bool value)
        {
            try
            {
                PropertyInfo p = _computerType.GetProperty(name);
                if (p != null) p.SetValue(_computer, value, null);
            }
            catch { }
        }

        public void Sample(Sample s)
        {
            s.CpuLoad = ReadCpuLoad();
            ReadMemory(s);
            ReadNetwork(s);
            ReadDisk(s);

            if (!_lhmOk || _cpu == null) return;

            try
            {
                _cpuUpdate.Invoke(_cpu, null);
                _consecutiveFailures = 0;
            }
            catch (Exception ex)
            {
                _consecutiveFailures++;
                if (_consecutiveFailures >= 3)
                {
                    _lhmOk = false;
                    _lhmError = "传感器读取失败: " + Describe(ex);
                }
                return;
            }

            float? t = ReadFloat(_tempSensor);
            if (!IsValidTemp(t)) t = ReadFloat(_coreMaxSensor);
            if (IsValidTemp(t))
            {
                s.HasTemp = true;
                s.Temp = t.Value;
            }

            float? cm = ReadFloat(_coreMaxSensor);
            if (IsValidTemp(cm))
            {
                s.HasCoreMax = true;
                s.CoreMax = cm.Value;
            }

            float? p = ReadFloat(_packageSensor);
            if (!p.HasValue && _sumPowerSensors.Count > 0)
            {
                float sum = 0f;
                bool any = false;
                foreach (object ps in _sumPowerSensors)
                {
                    float? v = ReadFloat(ps);
                    if (v.HasValue && v.Value >= 0f && v.Value < 500f) { sum += v.Value; any = true; }
                }
                if (any) p = sum;
            }
            if (p.HasValue && p.Value >= 0f && p.Value < 500f)
            {
                s.HasPower = true;
                s.PowerW = p.Value;
            }

            float? cp = ReadFloat(_coresPowerSensor);
            if (cp.HasValue && cp.Value >= 0f && cp.Value < 500f)
            {
                s.HasCoresPower = true;
                s.CoresPowerW = cp.Value;
            }
        }

        private static bool IsValidTemp(float? t)
        {
            return t.HasValue && t.Value > 0f && t.Value < 130f;
        }

        private float? ReadFloat(object sensor)
        {
            if (sensor == null || _sensorValueProp == null) return null;
            try
            {
                object v = _sensorValueProp.GetValue(sensor, null);
                if (v == null) return null;
                float f = Convert.ToSingle(v);
                if (float.IsNaN(f) || float.IsInfinity(f)) return null;
                return f;
            }
            catch { return null; }
        }

        private float ReadCpuLoad()
        {
            Native.FILETIME idle, kernel, user;
            if (!Native.GetSystemTimes(out idle, out kernel, out user)) return _lastCpuLoad;

            ulong i = idle.ToUInt64();
            ulong total = kernel.ToUInt64() + user.ToUInt64();

            if (!_havePrev)
            {
                _prevIdle = i;
                _prevTotal = total;
                _havePrev = true;
                return 0f;
            }

            ulong di = i - _prevIdle;
            ulong dt = total - _prevTotal;
            _prevIdle = i;
            _prevTotal = total;
            if (dt == 0) return _lastCpuLoad;

            double v = 100.0 * (double)(dt - di) / (double)dt;
            if (v < 0) v = 0;
            if (v > 100) v = 100;
            _lastCpuLoad = (float)v;
            return _lastCpuLoad;
        }

        private static void ReadMemory(Sample s)
        {
            Native.MEMORYSTATUSEX m = new Native.MEMORYSTATUSEX();
            m.Length = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX));
            if (!Native.GlobalMemoryStatusEx(ref m)) return;

            const double gb = 1024.0 * 1024.0 * 1024.0;
            s.MemTotalGb = m.TotalPhys / gb;
            s.MemUsedGb = (m.TotalPhys - m.AvailPhys) / gb;
            s.MemPct = m.MemoryLoad;
        }

        /// <summary>
        /// 网速：遍历已启用的网卡，累计收/发字节数并做差。
        /// .NET 的 GetIPStatistics 统计 IPv4+IPv6 总量，比 GetIfTable 的
        /// 旧版 oper 状态可靠（现代网卡常把 oper 报成 dormant）。
        /// </summary>
        /// <summary>
        /// 网速：网卡索引每 30 秒刷新一次（NetworkInterface 枚举约 50ms，太慢），
        /// 每次采样只做一次 GetIfTable 读取全部接口计数，再按索引求和。
        /// </summary>
        private void ReadNetwork(Sample s)
        {
            long now = Stopwatch.GetTimestamp();
            HashSet<int> indices = GetNetIndices();
            if (indices.Count == 0) return;

            double inBytes = 0;
            double outBytes = 0;
            bool ok = false;

            uint size = 0;
            Native.GetIfTable(IntPtr.Zero, ref size, false);
            if (size == 0) return;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (Native.GetIfTable(buffer, ref size, false) != 0) return;
                int count = Marshal.ReadInt32(buffer);
                long baseAddr = buffer.ToInt64() + 4;
                for (int i = 0; i < count; i++)
                {
                    IntPtr row = new IntPtr(baseAddr + (long)i * IfRowSize);
                    int index = Marshal.ReadInt32(row, 512);
                    if (!indices.Contains(index)) continue;

                    uint inOct = unchecked((uint)Marshal.ReadInt32(row, 552));
                    uint outOct = unchecked((uint)Marshal.ReadInt32(row, 576));

                    NetCounter prev;
                    if (_netCounters.TryGetValue(index, out prev))
                    {
                        inBytes += unchecked(inOct - prev.In);
                        outBytes += unchecked(outOct - prev.Out);
                    }
                    NetCounter cur;
                    cur.In = inOct;
                    cur.Out = outOct;
                    _netCounters[index] = cur;
                    ok = true;
                }
            }
            catch (Exception ex)
            {
                Diag.Write("net table read failed: " + ex.Message);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            if (!ok) return;
            if (!_netPrimed)
            {
                _netPrimed = true;
                _netTimestamp = now;
                return;
            }

            double seconds = (now - _netTimestamp) / (double)Stopwatch.Frequency;
            _netTimestamp = now;
            if (seconds <= 0.001) return;

            s.HasNet = true;
            s.NetDownBps = inBytes / seconds;
            s.NetUpBps = outBytes / seconds;
        }

        /// <summary>当前处于 Up 状态、非环回/非隧道的网卡索引（缓存 30 秒）。</summary>
        private HashSet<int> GetNetIndices()
        {
            DateTime now = DateTime.UtcNow;
            if (_netIndices != null && (now - _netIndexTime).TotalSeconds < 30) return _netIndices;

            HashSet<int> set = new HashSet<int>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    try
                    {
                        if (ni.OperationalStatus != OperationalStatus.Up) continue;
                        NetworkInterfaceType type = ni.NetworkInterfaceType;
                        if (type == NetworkInterfaceType.Loopback || type == NetworkInterfaceType.Tunnel) continue;
                        IPInterfaceProperties props = ni.GetIPProperties();
                        try { set.Add(props.GetIPv4Properties().Index); } catch { }
                        try { set.Add(props.GetIPv6Properties().Index); } catch { }
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                Diag.Write("net index refresh failed: " + ex.Message);
            }

            _netIndices = set;
            _netIndexTime = now;
            return set;
        }
        private void ReadDisk(Sample s)
        {
            if (!_diskOk) return;
            try
            {
                float read = _diskRead.NextValue();
                float write = _diskWrite.NextValue();
                if (read >= 0 && write >= 0)
                {
                    s.HasDisk = true;
                    s.DiskReadBps = read;
                    s.DiskWriteBps = write;
                    _diskTimestamp = Stopwatch.GetTimestamp();
                }
            }
            catch (Exception ex)
            {
                _diskOk = false;
                Diag.Write("disk read failed: " + ex.Message);
            }
        }

        private static string Describe(Exception ex)
        {
            Exception e = ex;
            for (int i = 0; i < 4 && e != null; i++)
            {
                if (e is TargetInvocationException && e.InnerException != null)
                {
                    e = e.InnerException;
                    continue;
                }
                if (e is FileNotFoundException)
                    return "缺少依赖库 (" + e.Message + ")";
                if (e is UnauthorizedAccessException)
                    return "权限不足，无法访问硬件驱动";
                if (e.Message != null && e.Message.Length > 0)
                    return e.GetType().Name + ": " + e.Message;
                break;
            }
            return "未知错误";
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_computer != null)
                {
                    MethodInfo close = _computerType.GetMethod("Close");
                    if (close != null) close.Invoke(_computer, null);
                }
            }
            catch { }
            try
            {
                if (_diskRead != null) _diskRead.Dispose();
                if (_diskWrite != null) _diskWrite.Dispose();
            }
            catch { }
            _computer = null;
            _cpu = null;
        }
    }
}
