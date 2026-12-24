using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

namespace TaskbarMeter
{
    /// <summary>极简 INI 配置。首次运行时自动生成带注释的模板。</summary>
    internal sealed class Config
    {
        public int IntervalMs = 1500;

        /// <summary>要显示的指标，逗号分隔：temp,mem,power,cpu,net,disk,weather</summary>
        public List<string> Chips = new List<string>(new string[] { "temp", "mem", "power", "net", "disk" });

        public bool HideOnFullscreen = true;
        public bool ShowLabels = false;
        public bool ShowWeather = false;

        public Color BackColor = Color.FromArgb(0x0B, 0x0C, 0x0E);
        public int BackAlpha = 180;
        public Color LabelColor = Color.FromArgb(0xB4, 0xBA, 0xC4);
        public Color NormalColor = Color.FromArgb(0x4A, 0xDE, 0x92);
        public Color WarnColor = Color.FromArgb(0xFF, 0xC5, 0x3D);
        public Color BadColor = Color.FromArgb(0xFF, 0x5F, 0x56);
        public Color UnknownColor = Color.FromArgb(0x8A, 0x8F, 0x98);
        public Color NeutralColor = Color.FromArgb(0xC7, 0xCD, 0xD8);

        public float TempWarn = 75f;
        public float TempBad = 88f;
        public float MemWarn = 75f;
        public float MemBad = 90f;
        public float PowerWarn = 35f;
        public float PowerBad = 55f;
        /// <summary>CPU 功率变色方式：auto = 按参考功耗上限百分比（无法识别时回退固定瓦数）；watt = 固定瓦数。</summary>
        public string PowerMode = "auto";
        /// <summary>auto 模式：达到参考功耗上限的该百分比变黄。</summary>
        public float PowerWarnPct = 50f;
        /// <summary>auto 模式：达到参考功耗上限的该百分比变红。</summary>
        public float PowerBadPct = 85f;
        /// <summary>0 = 按 CPU 型号自动估算并用实测峰值学习；&gt;0 = 手动指定 Package 参考功耗上限（瓦）。</summary>
        public float PowerLimitW = 0f;
        public float CpuWarn = 70f;
        public float CpuBad = 90f;

        public float HysteresisTemp = 1.5f;
        public float HysteresisMem = 2f;
        public float HysteresisPower = 2f;
        public float HysteresisCpu = 3f;

        public float FontScale = 0.22f;
        public int PaddingX = 5;
        public int ChipGap = 5;
        public int DotGap = 5;
        public int CornerRadius = -1;   // -1 表示自动做成胶囊
        public int EdgeMargin = 6;
        public int ScanIntervalMs = 8000;

        public static string FilePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TaskbarMeter.ini"); }
        }

        public static Config Load()
        {
            Config c = new Config();
            string path = FilePath;
            try
            {
                if (!File.Exists(path))
                {
                    File.WriteAllText(path, DefaultTemplate, new UTF8Encoding(false));
                    return c;
                }

                Dictionary<string, Dictionary<string, string>> ini = Parse(File.ReadAllText(path, Encoding.UTF8));

                c.IntervalMs = Math.Max(500, Math.Min(60000, GetInt(ini, "General", "IntervalMs", c.IntervalMs)));
                c.HideOnFullscreen = GetBool(ini, "General", "HideOnFullscreen", c.HideOnFullscreen);
                c.ShowLabels = GetBool(ini, "General", "ShowLabels", c.ShowLabels);

                string chips = Get(ini, "General", "Chips");
                if (chips != null)
                {
                    List<string> list = new List<string>();
                    foreach (string part in chips.Split(','))
                    {
                        string k = part.Trim().ToLowerInvariant();
                        if (k.Length == 0) continue;
                        if (IsKnownChip(k) && !list.Contains(k)) list.Add(k);
                    }
                    if (list.Count > 0) c.Chips = list;
                }

                c.BackColor = GetColor(ini, "Colors", "Background", c.BackColor);
                c.LabelColor = GetColor(ini, "Colors", "Label", c.LabelColor);
                c.NormalColor = GetColor(ini, "Colors", "Normal", c.NormalColor);
                c.WarnColor = GetColor(ini, "Colors", "Warn", c.WarnColor);
                c.BadColor = GetColor(ini, "Colors", "Bad", c.BadColor);
                c.UnknownColor = GetColor(ini, "Colors", "Unknown", c.UnknownColor);
                c.NeutralColor = GetColor(ini, "Colors", "Neutral", c.NeutralColor);

                c.BackAlpha = Math.Max(0, Math.Min(255, GetInt(ini, "Appearance", "BackAlpha", c.BackAlpha)));
                c.FontScale = Math.Max(0.15f, Math.Min(0.45f, GetFloat(ini, "Appearance", "FontScale", c.FontScale)));
                c.PaddingX = Math.Max(2, Math.Min(30, GetInt(ini, "Appearance", "PaddingX", c.PaddingX)));
                c.ChipGap = Math.Max(0, Math.Min(40, GetInt(ini, "Appearance", "ChipGap", c.ChipGap)));
                c.DotGap = Math.Max(1, Math.Min(20, GetInt(ini, "Appearance", "DotGap", c.DotGap)));
                c.CornerRadius = Math.Max(-1, Math.Min(30, GetInt(ini, "Appearance", "CornerRadius", c.CornerRadius)));
                c.EdgeMargin = Math.Max(0, Math.Min(80, GetInt(ini, "Appearance", "EdgeMargin", c.EdgeMargin)));
                c.ScanIntervalMs = Math.Max(2000, Math.Min(120000, GetInt(ini, "Appearance", "ScanIntervalMs", c.ScanIntervalMs)));

                c.TempWarn = GetFloat(ini, "Thresholds", "TempWarn", c.TempWarn);
                c.TempBad = GetFloat(ini, "Thresholds", "TempBad", c.TempBad);
                c.MemWarn = GetFloat(ini, "Thresholds", "MemWarn", c.MemWarn);
                c.MemBad = GetFloat(ini, "Thresholds", "MemBad", c.MemBad);
                c.PowerWarn = GetFloat(ini, "Thresholds", "PowerWarn", c.PowerWarn);
                c.PowerBad = GetFloat(ini, "Thresholds", "PowerBad", c.PowerBad);
                string powerMode = Get(ini, "Thresholds", "PowerMode");
                if (!string.IsNullOrEmpty(powerMode))
                {
                    powerMode = powerMode.Trim().ToLowerInvariant();
                    c.PowerMode = powerMode == "watt" || powerMode == "w" || powerMode == "fixed" ? "watt" : "auto";
                }
                c.PowerWarnPct = GetFloat(ini, "Thresholds", "PowerWarnPct", c.PowerWarnPct);
                c.PowerBadPct = GetFloat(ini, "Thresholds", "PowerBadPct", c.PowerBadPct);
                c.PowerLimitW = GetFloat(ini, "Thresholds", "PowerLimitW", c.PowerLimitW);
                c.CpuWarn = GetFloat(ini, "Thresholds", "CpuWarn", c.CpuWarn);
                c.CpuBad = GetFloat(ini, "Thresholds", "CpuBad", c.CpuBad);

                c.ShowWeather = c.Chips.Contains("weather");
            }
            catch
            {
                // 配置损坏时回退默认值，绝不因配置问题崩溃。
            }

            if (c.TempBad <= c.TempWarn) c.TempBad = c.TempWarn + 5f;
            if (c.MemBad <= c.MemWarn) c.MemBad = c.MemWarn + 5f;
            if (c.PowerBad <= c.PowerWarn) c.PowerBad = c.PowerWarn + 5f;
            if (c.PowerLimitW < 0f || c.PowerLimitW > 1000f) c.PowerLimitW = 0f;
            c.PowerWarnPct = Math.Max(1f, Math.Min(200f, c.PowerWarnPct));
            c.PowerBadPct = Math.Max(2f, Math.Min(250f, c.PowerBadPct));
            if (c.PowerBadPct <= c.PowerWarnPct) c.PowerBadPct = c.PowerWarnPct + 5f;
            if (c.CpuBad <= c.CpuWarn) c.CpuBad = c.CpuWarn + 5f;
            return c;
        }

        public static bool IsKnownChip(string k)
        {
            return k == "temp" || k == "mem" || k == "power" || k == "cpu" || k == "net" || k == "disk" || k == "weather";
        }

        private static Dictionary<string, Dictionary<string, string>> Parse(string text)
        {
            Dictionary<string, Dictionary<string, string>> map =
                new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> section = null;
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                if (line[0] == '[')
                {
                    int end = line.IndexOf(']');
                    if (end > 1)
                    {
                        section = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        map[line.Substring(1, end - 1).Trim()] = section;
                    }
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0 || section == null) continue;
                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();
                int comment = val.IndexOf(';');
                if (comment >= 0) val = val.Substring(0, comment).Trim();
                section[key] = val;
            }
            return map;
        }

        private static string Get(Dictionary<string, Dictionary<string, string>> ini, string section, string key)
        {
            Dictionary<string, string> s;
            string v;
            if (ini.TryGetValue(section, out s) && s.TryGetValue(key, out v) && v.Length > 0) return v;
            return null;
        }

        private static int GetInt(Dictionary<string, Dictionary<string, string>> ini, string s, string k, int d)
        {
            string v = Get(ini, s, k);
            int r;
            return v != null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out r) ? r : d;
        }

        private static float GetFloat(Dictionary<string, Dictionary<string, string>> ini, string s, string k, float d)
        {
            string v = Get(ini, s, k);
            float r;
            return v != null && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out r) ? r : d;
        }

        private static bool GetBool(Dictionary<string, Dictionary<string, string>> ini, string s, string k, bool d)
        {
            string v = Get(ini, s, k);
            if (v == null) return d;
            v = v.ToLowerInvariant();
            if (v == "1" || v == "true" || v == "yes" || v == "on") return true;
            if (v == "0" || v == "false" || v == "no" || v == "off") return false;
            return d;
        }

        private static Color GetColor(Dictionary<string, Dictionary<string, string>> ini, string s, string k, Color d)
        {
            string v = Get(ini, s, k);
            if (v == null) return d;
            v = v.Trim();
            if (v.StartsWith("#")) v = v.Substring(1);
            if (v.Length != 6) return d;
            try
            {
                int rgb = int.Parse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            }
            catch { return d; }
        }

        private const string DefaultTemplate =
            "; TaskbarMeter 配置文件 —— 改完在托盘挂件上右键选“重新加载配置”即时生效\r\n" +
            "\r\n" +
            "[General]\r\n" +
            "; 采样间隔（毫秒）\r\n" +
            "IntervalMs=1500\r\n" +
            "; 显示哪些指标，逗号分隔，可任意删减/排序：\r\n" +
            ";   temp=CPU温度  mem=内存  power=CPU功率  cpu=CPU使用率\r\n" +
            ";   net=网速(上下行)  disk=磁盘读写  weather=天气\r\n" +
            "Chips=temp,mem,power,net,disk\r\n" +
            "; 仅当真正铺满整个显示器的全屏应用（全屏远程桌面/游戏/播放器）在前台时自动隐藏；\r\n" +
            "; 普通最大化窗口、失焦、鼠标移开、任务栏提示/输入法切换浮层都不会隐藏挂件；\r\n" +
            "; 挂件会自动固定到所有虚拟桌面（Win10/Win11），切换桌面后仍常驻可见\r\n" +
            "HideOnFullscreen=1\r\n" +
            "; 1 = 数值前显示“温/存/功”等单字标签；0 = 只显示数值，更紧凑\r\n" +
            "ShowLabels=0\r\n" +
            "\r\n" +
            "[Thresholds]\r\n" +
            "; 绿色 < Warn ；黄色 >= Warn ；红色 >= Bad\r\n" +
            "TempWarn=75\r\n" +
            "TempBad=88\r\n" +
            "MemWarn=75\r\n" +
            "MemBad=90\r\n" +
            "; CPU 功率默认按“参考功耗上限”的百分比变色，台式机/服务器/不同 TDP 的笔记本都适用\r\n" +
            "; PowerMode=auto：按 CPU 参考上限百分比（未识别型号时自动回退到下面的固定瓦数）\r\n" +
            "; PowerMode=watt：始终使用下面的固定瓦数阈值\r\n" +
            "PowerMode=auto\r\n" +
            "; auto 模式：达到参考上限的 50% 变黄、85% 变红（按需修改百分比）\r\n" +
            "PowerWarnPct=50\r\n" +
            "PowerBadPct=85\r\n" +
            "; 可选：手动指定 Package 功率参考上限（瓦），例如 65、125、280；0 = 自动\r\n" +
            "PowerLimitW=0\r\n" +
            "; 固定瓦数阈值：PowerMode=watt 或 auto 模式未识别 CPU 型号时使用\r\n" +
            "PowerWarn=35\r\n" +
            "PowerBad=55\r\n" +
            "CpuWarn=70\r\n" +
            "CpuBad=90\r\n" +
            "\r\n" +
            "[Colors]\r\n" +
            "Background=#0B0C0E\r\n" +
            "Label=#B4BAC4\r\n" +
            "Normal=#4ADE92\r\n" +
            "Warn=#FFC53D\r\n" +
            "Bad=#FF5F56\r\n" +
            "Unknown=#8A8F98\r\n" +
            "Neutral=#C7CDD8\r\n" +
            "\r\n" +
            "[Appearance]\r\n" +
            "; 胶囊底色不透明度 0~255，越小越通透\r\n" +
            "BackAlpha=180\r\n" +
            "; 字号 = 任务栏高度 * FontScale\r\n" +
            "FontScale=0.22\r\n" +
            "PaddingX=5\r\n" +
            "ChipGap=5\r\n" +
            "; -1 = 自动胶囊圆角\r\n" +
            "CornerRadius=-1\r\n" +
            "; 与任务栏其他元素保持的最小间距（像素）\r\n" +
            "EdgeMargin=6\r\n" +
            "; 每隔多久重新寻找任务栏空位（毫秒）\r\n" +
            "ScanIntervalMs=8000\r\n";
    }
}
