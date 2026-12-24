using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace TaskbarMeter
{
    /// <summary>
    /// 常见 CPU 的 Package 功率参考上限（瓦）。
    /// 这不是厂商的完整规格数据库，而是按型号族给出的保守参考值：
    ///   - 移动版优先取该型号族的加速/持续释放上限；
    ///   - 台式机/服务器取 TDP 或常见的持续释放上限；
    ///   - PowerScale 会自动用实际观测到的更高 Package 功率抬高参考值，
    ///     所以这里只需给一个合理的起点，不必覆盖每颗 CPU 的精确 PL1/PL2。
    /// 用户可在 TaskbarMeter.ini 用 PowerLimitW 手动覆盖。
    /// </summary>
    internal static class CpuPowerModel
    {
        public static string ReadCpuName()
        {
            try
            {
                object value = Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
                    "ProcessorNameString", null);
                string name = value as string;
                if (!string.IsNullOrEmpty(name)) return name.Trim();
            }
            catch { }
            return "";
        }

        public static float GuessLimitW(string cpuName, out string rule)
        {
            rule = "";
            if (string.IsNullOrEmpty(cpuName)) return 0f;

            string s = cpuName.ToLowerInvariant()
                .Replace("(r)", "").Replace("(tm)", "").Replace("(c)", "");
            s = Regex.Replace(s, "[^a-z0-9]+", " ").Trim();

            // ---------------- AMD ----------------
            if (Regex.IsMatch(s, @"\bepyc\b"))
            {
                if (Regex.IsMatch(s, @"\b9\d{3}[a-z0-9]*\b"))
                {
                    rule = "AMD EPYC 9000 series (reference 360W)";
                    return 360f;
                }
                rule = "AMD EPYC (reference 240W)";
                return 240f;
            }
            if (s.Contains("threadripper"))
            {
                rule = "AMD Ryzen Threadripper (reference 280W)";
                return 280f;
            }
            if (Regex.IsMatch(s, @"\bryzen\b"))
            {
                if (Regex.IsMatch(s, @"(?:\d|\s)hx\b"))
                {
                    rule = "AMD Ryzen HX mobile (reference 65W)";
                    return 65f;
                }
                if (Regex.IsMatch(s, @"(?:\d|\s)hs\b"))
                {
                    rule = "AMD Ryzen HS mobile (reference 45W)";
                    return 45f;
                }
                if (Regex.IsMatch(s, @"(?:\d|\s)h\b"))
                {
                    rule = "AMD Ryzen H mobile (reference 54W)";
                    return 54f;
                }
                if (Regex.IsMatch(s, @"(?:\d|\s)c\b"))
                {
                    rule = "AMD Ryzen C mobile (reference 28W)";
                    return 28f;
                }
                if (Regex.IsMatch(s, @"(?:\d|\s)u\b"))
                {
                    rule = "AMD Ryzen U mobile (reference 28W)";
                    return 28f;
                }
                if (Regex.IsMatch(s, @"(?:\d|\s)g\b"))
                {
                    rule = "AMD Ryzen G desktop APU (reference 88W)";
                    return 88f;
                }
                if (Regex.IsMatch(s, @"(?:\d|\s)e\b"))
                {
                    rule = "AMD Ryzen embedded (reference 35W)";
                    return 35f;
                }

                Match ryzen = Regex.Match(s, @"\bryzen\s+[3579]\s+(\d{4})[a-z0-9]*\b");
                if (ryzen.Success)
                {
                    int model = int.Parse(ryzen.Groups[1].Value, CultureInfo.InvariantCulture);
                    if (model >= 7000)
                    {
                        rule = "AMD Ryzen 7000/9000 desktop class (reference 170W)";
                        return 170f;
                    }
                    rule = "AMD Ryzen desktop class (reference 142W)";
                    return 142f;
                }
                return 0f;
            }
            if (Regex.IsMatch(s, @"\bathlon\b"))
            {
                if (Regex.IsMatch(s, @"\b(silver|gold)\b"))
                {
                    rule = "AMD Athlon Silver/Gold mobile (reference 35W)";
                    return 35f;
                }
                rule = "AMD Athlon desktop class (reference 88W)";
                return 88f;
            }

            // ---------------- Intel ----------------
            if (Regex.IsMatch(s, @"\bxeon\b"))
            {
                if (Regex.IsMatch(s, @"\bxeon\s+d\s*\d"))
                {
                    rule = "Intel Xeon D (reference 100W)";
                    return 100f;
                }
                if (s.Contains("phi"))
                {
                    rule = "Intel Xeon Phi (reference 245W)";
                    return 245f;
                }
                rule = "Intel Xeon (reference 240W)";
                return 240f;
            }
            if (s.Contains("core ultra") || Regex.IsMatch(s, @"\bultra\s+[3579]\b"))
            {
                if (Regex.IsMatch(s, @"(?:\d|\s)hx\b"))
                {
                    rule = "Intel Core Ultra HX (reference 160W)";
                    return 160f;
                }
                if (Regex.IsMatch(s, @"(?:\d|\s)h\b"))
                {
                    rule = "Intel Core Ultra H (reference 115W)";
                    return 115f;
                }
                if (Regex.IsMatch(s, @"(?:\d|\s)u\b"))
                {
                    rule = "Intel Core Ultra U (reference 38W)";
                    return 38f;
                }
                if (Regex.IsMatch(s, @"(?:\d|\s)v\b"))
                {
                    rule = "Intel Core Ultra V (reference 38W)";
                    return 38f;
                }
                rule = "Intel Core Ultra desktop (reference 250W)";
                return 250f;
            }
            if (Regex.IsMatch(s, @"\bintel\b") && s.Contains("core"))
            {
                Match m = Regex.Match(s, @"\bi([3579])\s+(\d{4,5})([a-z][a-z0-9]*)?\b");
                if (m.Success)
                {
                    int tier = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    int model = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    string suffix = m.Groups[3].Value;

                    if (suffix == "hx")
                    {
                        rule = "Intel Core HX mobile (reference 157W)";
                        return 157f;
                    }
                    if (suffix == "h")
                    {
                        if (model >= 12000)
                        {
                            rule = "Intel Core 12th+ H mobile (reference 115W)";
                            return 115f;
                        }
                        rule = "Intel Core H mobile (reference 65W)";
                        return 65f;
                    }
                    if (suffix == "p")
                    {
                        rule = "Intel Core P mobile (reference 64W)";
                        return 64f;
                    }
                    if (suffix == "hk" || suffix == "hq")
                    {
                        rule = "Intel Core HK/HQ mobile (reference 65W)";
                        return 65f;
                    }
                    if (suffix == "u" || suffix == "y")
                    {
                        if (model >= 12000)
                        {
                            rule = "Intel Core 12th+ U/Y mobile (reference 55W)";
                            return 55f;
                        }
                        rule = "Intel Core U/Y mobile (reference 35W)";
                        return 35f;
                    }
                    if (suffix.StartsWith("g", StringComparison.Ordinal))
                    {
                        rule = "Intel Core G mobile (reference 64W)";
                        return 64f;
                    }
                    if (suffix.IndexOf('k') >= 0)
                    {
                        if (model >= 13000)
                        {
                            if (tier >= 7) { rule = "Intel Core 13th/14th gen K (reference 253W)"; return 253f; }
                            if (tier == 5) { rule = "Intel Core 13th/14th gen i5 K (reference 181W)"; return 181f; }
                        }
                        if (model >= 12000)
                        {
                            if (tier == 9) { rule = "Intel Core i9 12th gen K (reference 253W)"; return 253f; }
                            if (tier == 7) { rule = "Intel Core i7 12th gen K (reference 190W)"; return 190f; }
                            if (tier == 5) { rule = "Intel Core i5 12th gen K (reference 150W)"; return 150f; }
                        }
                        if (model >= 8000)
                        {
                            if (tier >= 9) { rule = "Intel Core i9 8th-11th gen K (reference 150W)"; return 150f; }
                            if (tier >= 7) { rule = "Intel Core i7 8th-11th gen K (reference 125W)"; return 125f; }
                            rule = "Intel Core i5 8th-11th gen K (reference 115W)";
                            return 115f;
                        }
                        rule = "Intel Core K desktop (reference 125W)";
                        return 125f;
                    }

                    // Non-K desktop parts.
                    if (model >= 12000)
                    {
                        if (tier == 9) { rule = "Intel Core i9 12th+ desktop (reference 200W)"; return 200f; }
                        if (tier == 7) { rule = "Intel Core i7 12th+ desktop (reference 180W)"; return 180f; }
                        if (tier == 5) { rule = "Intel Core i5 12th+ desktop (reference 117W)"; return 117f; }
                        if (tier == 3) { rule = "Intel Core i3 12th+ desktop (reference 65W)"; return 65f; }
                    }
                    if (model >= 8000)
                    {
                        if (tier >= 7) { rule = "Intel Core i7/i9 8th-11th desktop (reference 95W)"; return 95f; }
                        if (tier == 5) { rule = "Intel Core i5 8th-11th desktop (reference 88W)"; return 88f; }
                        rule = "Intel Core i3 8th-11th desktop (reference 65W)";
                        return 65f;
                    }
                    rule = "Intel Core desktop/mobile legacy (reference 65W)";
                    return 65f;
                }
                return 0f;
            }
            if (s.Contains("pentium") || s.Contains("celeron"))
            {
                rule = "Intel Pentium/Celeron (reference 35W)";
                return 35f;
            }
            if (Regex.IsMatch(s, @"\batom\b"))
            {
                rule = "Intel Atom (reference 15W)";
                return 15f;
            }
            return 0f;
        }
    }

    /// <summary>
    /// 把"当前 Package 功率"换算成带颜色的阈值。
    /// auto（默认）：按 CPU 参考功耗上限的百分比；手动 PowerLimitW 优先；
    ///               未识别型号回退到固定瓦数 PowerWarn/PowerBad。
    /// watt：传统的固定瓦数模式。
    /// 自动模式下参考上限 = max(型号参考值, 向上取整到 5W 的已观测最高 Package 功率)。
    /// </summary>
    internal sealed class PowerScale
    {
        private readonly Config _cfg;
        private readonly string _cpuName;
        private readonly float _modelLimitW;
        private readonly string _modelRule;
        private float _observedMaxW;

        public PowerScale(Config cfg)
            : this(cfg, CpuPowerModel.ReadCpuName())
        {
        }

        internal PowerScale(Config cfg, string cpuName)
        {
            _cfg = cfg;
            _cpuName = cpuName ?? "";
            _modelLimitW = CpuPowerModel.GuessLimitW(_cpuName, out _modelRule);
        }

        public string CpuName { get { return _cpuName; } }

        private bool IsWattMode
        {
            get { return string.Equals(_cfg.PowerMode, "watt", StringComparison.OrdinalIgnoreCase); }
        }

        public bool UsePercent
        {
            get { return !IsWattMode && ReferenceLimitW > 0f; }
        }

        private float ReferenceLimitW
        {
            get
            {
                if (_cfg.PowerLimitW > 0f) return _cfg.PowerLimitW;
                if (_modelLimitW <= 0f) return 0f;
                // 观察到的峰值向上取整到 5W，避免阈值随小数抖动；只升不降。
                float learned = (float)(Math.Ceiling(_observedMaxW / 5.0) * 5.0);
                return Math.Max(_modelLimitW, learned);
            }
        }

        public float LimitW
        {
            get { return UsePercent ? ReferenceLimitW : 0f; }
        }

        public float WarnW
        {
            get
            {
                if (!UsePercent) return _cfg.PowerWarn;
                return ReferenceLimitW * _cfg.PowerWarnPct / 100f;
            }
        }

        public float BadW
        {
            get
            {
                if (!UsePercent) return _cfg.PowerBad;
                return ReferenceLimitW * _cfg.PowerBadPct / 100f;
            }
        }

        public void Observe(float watts)
        {
            if (float.IsNaN(watts) || float.IsInfinity(watts) || watts < 0f || watts > 600f) return;
            float before = ReferenceLimitW;
            if (watts > _observedMaxW) _observedMaxW = watts;
            float after = ReferenceLimitW;
            if (UsePercent && after > before + 0.01f)
            {
                Diag.Write("power ceiling learned -> " + after.ToString("0.#", CultureInfo.InvariantCulture) +
                           "W (observed max " + _observedMaxW.ToString("0.#", CultureInfo.InvariantCulture) + "W)");
            }
        }

        public float PercentOf(float watts)
        {
            float limit = LimitW;
            return limit > 0f ? watts / limit * 100f : 0f;
        }

        public string SourceLabel
        {
            get
            {
                if (_cfg.PowerLimitW > 0f) return "手动 PowerLimitW";
                if (_modelLimitW <= 0f) return "未识别型号";
                if (ReferenceLimitW > _modelLimitW + 0.01f) return _modelRule + " + 实测峰值";
                return _modelRule;
            }
        }

        public string Describe()
        {
            if (UsePercent)
            {
                return string.Format(CultureInfo.InvariantCulture,
                    "mode=percent limit={0:0.#}W source=\"{1}\" warn={2:0.#}W({3:0.#}%) bad={4:0.#}W({5:0.#}%) observedMax={6:0.#}W",
                    ReferenceLimitW, SourceLabel, WarnW, _cfg.PowerWarnPct, BadW, _cfg.PowerBadPct, _observedMaxW);
            }
            return string.Format(CultureInfo.InvariantCulture,
                "mode=watt warn={0:0.#}W bad={1:0.#}W (requested={2}, cpu=\"{3}\", modelGuess={4:0.#}W {5})",
                _cfg.PowerWarn, _cfg.PowerBad, _cfg.PowerMode, _cpuName, _modelLimitW, _modelRule);
        }

        public void LogConfiguration()
        {
            Diag.Write("power scale: cpu=\"" + _cpuName + "\" " + Describe());
        }
    }
}
