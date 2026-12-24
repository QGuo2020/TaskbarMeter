using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TaskbarMeter
{
    internal enum Level
    {
        Unknown = 0,
        Neutral = 1,
        Normal = 2,
        Warn = 3,
        Bad = 4
    }

    internal enum MetricKind
    {
        Temperature = 0,
        Memory = 1,
        Power = 2,
        Cpu = 3,
        Net = 4,
        Disk = 5,
        Weather = 6
    }

    /// <summary>每个指标前面画的小图标。</summary>
    internal enum IconKind
    {
        None = 0,
        Thermometer = 1,
        Memory = 2,
        Bolt = 3,
        Cpu = 4,
        Disk = 5
    }

    /// <summary>
    /// 任务栏挂件：无边框、置顶、分层透明（per-pixel alpha）的胶囊，    /// 自动寻找任务栏右侧的空位停靠，全屏窗口（含远程桌面）出现时自动隐藏。
    /// </summary>
    internal sealed class WidgetForm : Form
    {
        private const string TaskName = "TaskbarMeter";

        /// <summary>--shot 模式：把渲染结果存成 PNG 后退出（自检用）。</summary>
        public static string ShotPath;
        public static bool PreviewMode;

        private readonly Config _cfg;
        private readonly Sampler _sampler = new Sampler();
        private readonly Weather _weather = new Weather();
        private readonly Sample _sample = new Sample();
        private readonly PowerScale _powerScale;

        private readonly List<ChipSpec> _chips = new List<ChipSpec>();
        private readonly Dictionary<MetricKind, Level> _levels = new Dictionary<MetricKind, Level>();
        private readonly ToolTip _tip = new ToolTip();
        private readonly Timer _sampleTimer = new Timer();
        private readonly Timer _dockTimer = new Timer();

        private Bitmap _surface;
        private Graphics _surfaceG;
        private IntPtr _surfaceDc = IntPtr.Zero;
        private IntPtr _surfaceBitmap = IntPtr.Zero;
        private IntPtr _surfaceOld = IntPtr.Zero;
        private int _iconSize = 12;
        private Bitmap _measureBitmap;
        private Graphics _measureGraphics;
        private Font _fontValue;
        private Font _fontLabel;
        private ContextMenuStrip _menu;

        private int _barHeight;
        private int _width = 120;
        private int _height = 30;
        private int _posX = -1;
        private int _posY = -1;
        private DateTime _lastScan = DateTime.MinValue;
        private bool _renderDirty = true;
        private string _lastTip = "";
        private string _lastKey = "";
        private string _availSignature = "";
        private int _hideStreak;
        private string _lastDockState = "";
        private DateTime _lastDockDiagAt = DateTime.MinValue;
        private string _fullscreenDiag = "";
        private string _coveredDiag = "";
        private int _lastTrayLimit = int.MinValue;
        private bool _vdPinned;
        private bool _vdPinChecked;
        private string _vdPinDetail = "";
        private string _vdFollowDiag = "";
        private DateTime _lastVdPinCheck = DateTime.MinValue;
        private DateTime _lastVdFollow = DateTime.MinValue;
        private bool _disposed;

        private sealed class ChipSpec
        {
            public MetricKind Kind;
            public string Label;
            public string Worst;
            public IconKind Icon = IconKind.None;
            public int Width;
            public bool Visible = true;
        }
        public WidgetForm(Config cfg)
        {
            _cfg = cfg;
            _powerScale = new PowerScale(cfg);
            _powerScale.LogConfiguration();
            _sampler.Initialize();
            if (cfg.ShowWeather) _weather.Start();

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.Black;
            Text = "TaskbarMeter";
            MinimizeBox = false;
            MaximizeBox = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);

            _tip.ShowAlways = true;
            _tip.InitialDelay = 400;
            _tip.AutoPopDelay = 20000;
            _tip.ReshowDelay = 100;
            _tip.UseAnimation = false;
            _tip.UseFading = false;

            BuildChips();

            _sampleTimer.Interval = cfg.IntervalMs;
            _sampleTimer.Tick += OnSampleTick;
            _dockTimer.Interval = 700;
            _dockTimer.Tick += delegate
            {
                MaintainVirtualDesktop();
                UpdateDock();
                CheckQuitSignal();
            };
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        // 分层窗口的内容全部由 UpdateLayeredWindow 提供，WinForms 自身不要绘制。
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            // 预热采样：让网速/磁盘在第一帧就有值，避免窗口出现后再重排一次
            Stopwatch warm = Stopwatch.StartNew();
            for (int i = 0; i < 4; i++)
            {
                _sampler.Sample(_sample);
                if (i >= 1 && _sample.HasNet && _sample.HasDisk && _sample.MemTotalGb > 0) break;
                System.Threading.Thread.Sleep(70);
            }
            if (PreviewMode)
            {
                _sample.HasTemp = true; _sample.Temp = 62f;
                _sample.HasCoreMax = true; _sample.CoreMax = 74f;
                _sample.HasPower = true; _sample.PowerW = 18.4f;
                _sample.HasCoresPower = true; _sample.CoresPowerW = 9.1f;
                _sample.MemTotalGb = 32.0; _sample.MemUsedGb = 15.7; _sample.MemPct = 49f;
                _sample.CpuLoad = 23f;
                _sample.HasNet = true; _sample.NetUpBps = 1.2e6; _sample.NetDownBps = 8.4e6;
                _sample.HasDisk = true; _sample.DiskReadBps = 2.1e6; _sample.DiskWriteBps = 350e3;
            }
            UpdateLevels();
            Diag.Write("warmup " + warm.ElapsedMilliseconds + "ms");
            UpdateDock();
            EnsureVirtualDesktopPin(true);
            _availSignature = AvailabilitySignature();   // 首帧即定型，避免下一拍冗余重排
            if (ShotPath != null)
            {
                // 延时保存：OnLoad 里直接 Close() 会把消息循环卡住
                Timer shotTimer = new Timer();
                shotTimer.Interval = 1500;
                shotTimer.Tick += delegate
                {
                    shotTimer.Stop();
                    try
                    {
                        Render();
                        using (Bitmap shot = new Bitmap(_width, _height, PixelFormat.Format32bppArgb))
                        {
                            using (Graphics sg = Graphics.FromImage(shot))
                                sg.DrawImageUnscaled(_surface, 0, 0);
                            shot.Save(ShotPath, ImageFormat.Png);
                        }
                        Diag.Write("shot saved: " + ShotPath + " " + _width + "x" + _height);
                    }
                    catch (Exception ex) { Diag.Write("shot failed: " + ex); }
                };
                shotTimer.Start();
            }
            // 硬件传感器初始化很慢（约 1~2 秒），放后台，窗口先出来
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { _sampler.InitializeHardware(); });
            _sampleTimer.Start();
            _dockTimer.Start();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            EnsureVirtualDesktopPin(false);
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_SETTINGCHANGE = 0x001A;
            const int WM_DISPLAYCHANGE = 0x007E;
            base.WndProc(ref m);
            if (m.Msg == WM_SETTINGCHANGE || m.Msg == WM_DISPLAYCHANGE)
            {
                _lastScan = DateTime.MinValue;
                _lastVdPinCheck = DateTime.MinValue;
                try { UpdateDock(); } catch { }
            }
        }

        private void CheckQuitSignal()
        {
            try
            {
                string flag = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "TaskbarMeter.quit");
                if (System.IO.File.Exists(flag))
                {
                    System.IO.File.Delete(flag);
                    Close();
                }
            }
            catch { }
        }

        // ---------------- 布局 ----------------

        private void BuildChips()
        {
            _chips.Clear();
            foreach (string key in _cfg.Chips)
            {
                ChipSpec spec = new ChipSpec();
                switch (key)
                {
                    case "temp": spec.Kind = MetricKind.Temperature; spec.Label = "温"; spec.Worst = "100°"; spec.Icon = IconKind.Thermometer; break;
                    case "mem": spec.Kind = MetricKind.Memory; spec.Label = "存"; spec.Worst = "100%"; spec.Icon = IconKind.Memory; break;
                    case "power": spec.Kind = MetricKind.Power; spec.Label = "功"; spec.Worst = "100W"; spec.Icon = IconKind.Bolt; break;
                    case "cpu": spec.Kind = MetricKind.Cpu; spec.Label = "负"; spec.Worst = "100%"; spec.Icon = IconKind.Cpu; break;
                    case "net": spec.Kind = MetricKind.Net; spec.Label = "网"; spec.Worst = "↑999M↓999M"; spec.Icon = IconKind.None; break;
                    case "disk": spec.Kind = MetricKind.Disk; spec.Label = "盘"; spec.Worst = "R999M W999M"; spec.Icon = IconKind.Disk; break;
                    case "weather": spec.Kind = MetricKind.Weather; spec.Label = "天"; spec.Worst = "-20°阴"; spec.Icon = IconKind.None; break;
                    default: continue;
                }
                _chips.Add(spec);
            }
            if (_chips.Count == 0)
            {
                ChipSpec spec = new ChipSpec();
                spec.Kind = MetricKind.Memory;
                spec.Label = "存";
                spec.Icon = IconKind.Memory;
                _chips.Add(spec);
            }
        }
        private void RebuildLayout()
        {
            int px = Math.Max(9, (int)Math.Round(_barHeight * _cfg.FontScale));
            // Win10 任务栏通常只有 40 逻辑像素高（高 DPI 下按比例算出的字号偏小），
            // 这里按当前显示器 DPI 给字号一个 10 逻辑像素的下限；
            // Win11 任务栏 48 逻辑像素时 0.22 倍率本身已大于该下限，行为不变。
            uint dpi = 96;
            try
            {
                if (IsHandleCreated) dpi = Native.GetDpiForWindow(Handle);
            }
            catch { }
            if (dpi < 96) dpi = 96;
            int minPx = (int)Math.Round(10.0 * dpi / 96.0);
            if (px < minPx) px = minPx;
            if (px > 40) px = 40;

            if (_fontValue != null) _fontValue.Dispose();
            if (_fontLabel != null) _fontLabel.Dispose();
            _fontValue = new Font("Microsoft YaHei UI", px, FontStyle.Regular, GraphicsUnit.Pixel);
            _fontLabel = new Font("Microsoft YaHei UI", Math.Max(8, px - 1), FontStyle.Regular, GraphicsUnit.Pixel);
            _iconSize = Math.Max(9, (int)Math.Round(px * 0.92f));

            _height = Math.Max(16, (int)Math.Round(_barHeight * 0.80));

            int visibleCount = 0;
            for (int i = 0; i < _chips.Count; i++)
                if (IsAvailable(_chips[i].Kind)) visibleCount++;
            // 一个都不可用时至少留一个（避免出现空气囊）
            if (visibleCount == 0) _chips[0].Kind = MetricKind.Memory;

            Graphics measure = MeasureGraphics();
            foreach (ChipSpec chip in _chips)
            {
                chip.Visible = visibleCount == 0 ? ReferenceEquals(chip, _chips[0]) : IsAvailable(chip.Kind);
                chip.Width = chip.Visible ? MeasureChip(measure, chip) : 0;
            }

            RecomputeWidth();
            _renderDirty = true;
            Diag.Write("layout bar=" + _barHeight + " charPx=" + px + " icon=" + _iconSize +
                       " width=" + _width + " height=" + _height + " chips=" + _chips.Count);
        }

        /// <summary>按“图标 + 当前数值”算这个格子的宽度（不再预留最坏情况，避免大片空白）。</summary>
        private int MeasureChip(Graphics g, ChipSpec chip)
        {
            int w = chip.Icon != IconKind.None ? _iconSize + 5 : 0;
            if (_cfg.ShowLabels) w += (int)Math.Ceiling(Measure(g, chip.Label, _fontLabel)) + 3;
            // 用“当前数量级下最宽的占位文本”测宽（见 CapacityOf），
            // 同一档位内数值变化不会改变宽度，也不会出现磁盘 W / 网速被裁切。
            w += (int)Math.Ceiling(Measure(g, CapacityOf(chip.Kind), _fontValue) * 1.02f) + 8;
            return w;
        }

        /// <summary>当前数值所在数量级的“容量文本”，宽度只随数量级变化，不随具体数字抖动。</summary>
        private string CapacityOf(MetricKind kind)
        {
            switch (kind)
            {
                case MetricKind.Temperature:
                    return NumberCapacity(_sample.HasTemp ? _sample.Temp : 0f, "°");
                case MetricKind.Memory:
                    return NumberCapacity(_sample.MemTotalGb > 0 ? _sample.MemPct : 0f, "%");
                case MetricKind.Power:
                    return NumberCapacity(_sample.HasPower ? _sample.PowerW : 0f, "W");
                case MetricKind.Cpu:
                    return NumberCapacity(_sample.CpuLoad, "%");
                case MetricKind.Net:
                    return "↑" + RateCapacity(_sample.NetUpBps) + "↓" + RateCapacity(_sample.NetDownBps);
                case MetricKind.Disk:
                    return "R" + RateCapacity(_sample.DiskReadBps) + " W" + RateCapacity(_sample.DiskWriteBps);
                default:
                    return ValueOf(kind);
            }
        }

        private static string NumberCapacity(float value, string suffix)
        {
            if (value >= 100f) return "888" + suffix;
            if (value >= 10f) return "88" + suffix;
            return "8" + suffix;
        }

        private static string RateCapacity(double bytesPerSecond)
        {
            if (bytesPerSecond <= 0) return "0";
            if (bytesPerSecond < 1000)
                return bytesPerSecond < 10 ? "9" : (bytesPerSecond < 100 ? "99" : "999");
            double value;
            string unit;
            if (bytesPerSecond >= 1e9) { value = bytesPerSecond / 1e9; unit = "G"; }
            else if (bytesPerSecond >= 1e6) { value = bytesPerSecond / 1e6; unit = "M"; }
            else { value = bytesPerSecond / 1e3; unit = "K"; }
            if (value < 10) return "9.9" + unit;
            if (value < 100) return "99" + unit;
            return "999" + unit;
        }

        private void RecomputeWidth()
        {
            int total = _cfg.PaddingX * 2;
            bool first = true;
            foreach (ChipSpec chip in _chips)
            {
                if (!chip.Visible) continue;
                if (!first) total += _cfg.ChipGap;
                total += chip.Width;
                first = false;
            }
            _width = Math.Max(48, total);
        }

        private Graphics MeasureGraphics()
        {
            if (_measureGraphics != null) return _measureGraphics;
            _measureBitmap = new Bitmap(1, 1);
            _measureGraphics = Graphics.FromImage(_measureBitmap);
            _measureGraphics.TextRenderingHint = TextRenderingHint.AntiAlias;
            return _measureGraphics;
        }
        private static float Measure(Graphics g, string text, Font font)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            using (StringFormat sf = new StringFormat(StringFormat.GenericDefault))
            {
                sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
                return g.MeasureString(text, font, new PointF(0, 0), sf).Width;
            }
        }

        // ---------------- 停靠 ----------------

        /// <summary>
        /// 让挂件在切换虚拟桌面后仍然可见。
        /// 主方案把窗口固定到所有桌面；若系统不支持固定，则检测到窗口不在当前桌面时迁移过去。
        /// 失败只记录诊断，不影响挂件显示。
        /// </summary>
        private void MaintainVirtualDesktop()
        {
            if (!IsHandleCreated) return;
            DateTime now = DateTime.UtcNow;
            if (!_vdPinned)
            {
                if (!_vdPinChecked || (now - _lastVdPinCheck).TotalMilliseconds >= 5000)
                {
                    _lastVdPinCheck = now;
                    EnsureVirtualDesktopPin(false);
                }
                if (!_vdPinned && (now - _lastVdFollow).TotalMilliseconds >= 700)
                {
                    _lastVdFollow = now;
                    string detail;
                    bool ok = VirtualDesktop.FollowCurrentDesktop(Handle, out detail);
                    if (detail != _vdFollowDiag)
                    {
                        _vdFollowDiag = detail;
                        Diag.Write("vd follow " + (ok ? "ok " : "fail ") + detail);
                    }
                    if (ok) _renderDirty = true;
                }
            }
            else if ((now - _lastVdPinCheck).TotalMilliseconds >= 10000)
            {
                _lastVdPinCheck = now;
                EnsureVirtualDesktopPin(false);
            }
        }

        private void EnsureVirtualDesktopPin(bool forceLog)
        {
            if (!IsHandleCreated) return;
            VirtualDesktop.PinResult result = VirtualDesktop.EnsurePinned(Handle);
            bool changed = _vdPinned != result.Pinned ||
                           !string.Equals(_vdPinDetail, result.Detail, StringComparison.Ordinal);
            _vdPinned = result.Pinned;
            _vdPinChecked = true;
            _vdPinDetail = result.Detail;
            if (changed || forceLog)
            {
                _vdPinDetail = result.Detail;
                Diag.Write("virtual desktop " + result.Detail + " ok=" + (result.Ok ? 1 : 0));
            }
        }

        private void UpdateDock()
        {
            IntPtr taskbar = Native.FindWindow("Shell_TrayWnd", null);
            if (taskbar == IntPtr.Zero) return;

            Native.RECT bar;
            if (!Native.GetWindowRect(taskbar, out bar)) return;
            if (bar.Width <= 0 || bar.Height <= 0) return;

            bool vertical = bar.Width < bar.Height;
            int barHeight = vertical ? bar.Width : bar.Height;

            Rectangle barRect = new Rectangle(bar.Left, bar.Top, bar.Width, bar.Height);
            Rectangle screen = Screen.FromHandle(taskbar).Bounds;
            Rectangle visible = Rectangle.Intersect(barRect, screen);
            bool onScreen = visible.Width >= bar.Width / 2 && visible.Height >= bar.Height / 2;

            bool fullscreen = IsObscuredByFullscreen(screen);
            bool covered = IsTaskbarCovered(taskbar, screen);
            bool shouldHide = !onScreen || fullscreen || covered;
            string state = (shouldHide ? "HIDE" : "SHOW") +
                " onScreen=" + (onScreen ? 1 : 0) +
                " fullscreen=" + (fullscreen ? 1 : 0) +
                " covered=" + (covered ? 1 : 0);
            DateTime now = DateTime.UtcNow;
            bool stateChanged = state != _lastDockState;
            bool due = (now - _lastDockDiagAt).TotalMilliseconds >= (shouldHide ? 2000 : 15000);
            if (Diag.Enabled && (stateChanged || due))
            {
                _lastDockState = state;
                _lastDockDiagAt = now;
                Diag.Write("dock " + state +
                    " hideStreak=" + _hideStreak +
                    " visible=" + (Visible ? 1 : 0) +
                    " winVisible=" + (IsHandleCreated && Native.IsWindowVisible(Handle) ? 1 : 0) +
                    " vdPin=" + (_vdPinned ? 1 : 0) +
                    " | " + _fullscreenDiag + " | " + _coveredDiag);
            }
            if (shouldHide)
            {
                _hideStreak++;
                if (_hideStreak >= 2 && Visible)
                {
                    Visible = false;
                    Diag.Write("dock ACTION Visible=false (" + state + ")");
                }
                return;
            }
            _hideStreak = 0;
            if (!Visible)
            {
                Visible = true;
                _renderDirty = true;
                Diag.Write("dock ACTION Visible=true (" + state + ")");
            }

            if (barHeight != _barHeight)
            {
                _barHeight = barHeight;
                RebuildLayout();
            }

            int y = bar.Top + (barHeight - _height) / 2;

            // 托盘区宽度会随输入法指示器等出现/消失而变化（实测可相差约 33px）。
            // 一旦托盘左边界变化就立刻重新定位，避免挂件压住托盘图标。
            IntPtr tray = Native.FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            Native.RECT trayRect = new Native.RECT();
            bool haveTray = tray != IntPtr.Zero && Native.GetWindowRect(tray, out trayRect);
            int trayLimit = haveTray
                ? trayRect.Left - Math.Max(2, _cfg.EdgeMargin)
                : bar.Right - Math.Max(2, _cfg.EdgeMargin);
            if (trayLimit != _lastTrayLimit)
            {
                _lastTrayLimit = trayLimit;
                _lastScan = DateTime.MinValue;
            }

            bool needScan = !vertical &&
                (DateTime.UtcNow - _lastScan).TotalMilliseconds >= _cfg.ScanIntervalMs;
            if (needScan)
            {
                _lastScan = DateTime.UtcNow;
                int found;
                if (TryFindFreeSlot(bar, _width, out found))
                {
                    if (found != _posX) Diag.Write("dock scan -> x=" + found);
                    _posX = found;
                }
            }

            if (_posX < 0 || vertical || _posX + _width > trayLimit) _posX = FallbackX(bar);

            bool moved = y != _posY;
            _posY = y;

            if (moved || _renderDirty) Render();

            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        }

        private int FallbackX(Native.RECT bar)
        {
            IntPtr taskbar = Native.FindWindow("Shell_TrayWnd", null);
            IntPtr tray = taskbar == IntPtr.Zero ? IntPtr.Zero
                : Native.FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            Native.RECT trayRect;
            if (tray != IntPtr.Zero && Native.GetWindowRect(tray, out trayRect))
                return trayRect.Left - _width - _cfg.EdgeMargin;
            return bar.Right - _width - _cfg.EdgeMargin;
        }

        /// <summary>
        /// 扫描任务栏右侧像素，找一段足够宽且没有内容（图标/天气/时钟）的空位。
        /// 这样无论任务栏上放了什么，挂件都不会压住它们。
        /// </summary>
        private bool TryFindFreeSlot(Native.RECT bar, int width, out int x)
        {
            x = -1;
            IntPtr taskbar = Native.FindWindow("Shell_TrayWnd", null);
            if (taskbar == IntPtr.Zero) return false;
            IntPtr tray = Native.FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            Native.RECT trayRect;
            if (tray == IntPtr.Zero || !Native.GetWindowRect(tray, out trayRect)) return false;

            int margin = Math.Max(2, _cfg.EdgeMargin);
            int scanRight = trayRect.Left - margin;
            int target = Math.Min(scanRight - bar.Left - 4, Math.Max(width + 40, (int)(bar.Height * 20.0)));
            if (target < width + 12) return false;
            int scanLeft = scanRight - target;

            int bandH = Math.Max(8, (int)(bar.Height * 0.5));
            int bandY = bar.Top + (bar.Height - bandH) / 2;

            bool[] free;
            try
            {
                free = BuildFreeMask(scanLeft, bandY, target, bandH, width);
            }
            catch
            {
                return false;
            }
            if (free == null) return false;

            // 从右往左找第一个能完整放下 width 的位置（纯循环，不做越界跳跃）
            for (int p = target - width - 1; p >= 0; p--)
            {
                bool ok = true;
                for (int k = 0; k < width; k++)
                {
                    if (free[p + k]) continue;
                    ok = false;
                    break;
                }
                if (!ok) continue;
                x = scanLeft + p;
                return true;
            }
            return false;
        }

        /// <summary>true = 该列是空的（没有图标像素）。</summary>
        private bool[] BuildFreeMask(int scanLeft, int bandY, int scanWidth, int bandHeight, int needWidth)
        {
            using (Bitmap bmp = new Bitmap(scanWidth, bandHeight, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                    g.CopyFromScreen(scanLeft, bandY, 0, 0, new Size(scanWidth, bandHeight), CopyPixelOperation.SourceCopy);

                BitmapData data = bmp.LockBits(new Rectangle(0, 0, scanWidth, bandHeight),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                byte[] bytes;
                int stride;
                try
                {
                    stride = data.Stride;
                    bytes = new byte[stride * bandHeight];
                    Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                }
                finally
                {
                    bmp.UnlockBits(data);
                }

                int[] busy = new int[scanWidth];
                const int threshold = 16;
                for (int yy = 0; yy < bandHeight; yy++)
                {
                    int row = yy * stride;
                    for (int xx = 0; xx < scanWidth - 1; xx++)
                    {
                        int i = row + xx * 4;
                        int d = Math.Abs(bytes[i] - bytes[i + 4]) +
                                Math.Abs(bytes[i + 1] - bytes[i + 5]) +
                                Math.Abs(bytes[i + 2] - bytes[i + 6]);
                        if (d > threshold && d > busy[xx]) busy[xx] = d;
                    }
                }

                // 忽略自己的窗口占用的列，避免每次扫描都因为自己而换位置
                int selfLeft = _posX - scanLeft;
                int selfRight = selfLeft + _width;
                for (int i = 0; i < scanWidth; i++)
                    if (i >= selfLeft - 1 && i <= selfRight + 1) busy[i] = 0;

                bool[] free = new bool[scanWidth];
                for (int i = 0; i < scanWidth; i++)
                {
                    bool ok = busy[i] <= threshold;
                    if (ok)
                    {
                        for (int k = 1; k <= 2 && ok; k++)
                        {
                            if (i + k < scanWidth && busy[i + k] > threshold) ok = false;
                            if (i - k >= 0 && busy[i - k] > threshold) ok = false;
                        }
                    }
                    free[i] = ok;
                }
                return free;
            }
        }

        /// <summary>
        /// 外壳/临时窗口：提示框、右键菜单、输入法/输入切换浮层、桌面与任务栏等。
        /// 它们可能正好盖在托盘探测点上，但不代表“全屏应用盖住了任务栏”。
        /// </summary>
        private static bool IsShellOrTransientClass(string cls)
        {
            if (string.IsNullOrEmpty(cls)) return true;
            if (cls == "#32768" || cls == "tooltips_class32" ||
                cls.IndexOf("tooltips", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (cls == "Progman" || cls == "WorkerW" ||
                cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd" ||
                cls == "NotifyIconOverflowWindow" || cls == "ForegroundStaging" ||
                cls == "MultitaskingViewFrame")
                return true;
            // Shell_InputSwitchDismissOverlay 等 Shell 浮层/助手窗口
            if (cls.StartsWith("Shell_", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>
        /// 系统外壳 UI 进程（输入法宿主、开始菜单、搜索、操作中心）的窗口；
        /// 它们即使铺满屏幕（如 TextInputHost 的 3840x2160 CoreWindow）也不是全屏应用。
        /// </summary>
        private static bool IsShellUiProcess(IntPtr hwnd)
        {
            try
            {
                uint pid;
                Native.GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0) return false;
                using (Process p = Process.GetProcessById((int)pid))
                {
                    string name = p.ProcessName;
                    return string.Equals(name, "TextInputHost", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(name, "StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(name, "SearchApp", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(name, "ShellExperienceHost", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(name, "ShellHost", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        /// <summary>不接收激活的透明/覆盖层（如输入切换的关闭遮罩）不算真正盖住任务栏。</summary>
        private static bool IsNonActivatingOverlay(IntPtr hwnd)
        {
            int ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
            return (ex & (Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE)) != 0;
        }

        private static bool CoversMonitor(Native.RECT r, Rectangle monitor)
        {
            return r.Left <= monitor.Left + 2 && r.Top <= monitor.Top + 2 &&
                   r.Right >= monitor.Right - 2 && r.Bottom >= monitor.Bottom - 2;
        }

        /// <summary>
        /// 任务栏托盘区是否被真正全屏的窗口盖住（补充前台判定）。
        /// 只把铺满整个显示器、且不是 Shell 浮层/提示/输入法窗口的顶层窗口算作遮挡；
        /// 普通最大化窗口、小弹窗、tooltip、输入切换遮罩一律忽略，避免挂件被误隐藏。
        /// </summary>
        private bool IsTaskbarCovered(IntPtr taskbar, Rectangle monitor)
        {
            if (!_cfg.HideOnFullscreen)
            {
                _coveredDiag = "covered=skip(HideOnFullscreen=0)";
                return false;
            }
            // 前台是 Shell 浮层/系统外壳时（输入法切换遮罩、开始菜单、Task View 等），
            // 即使它下面还有全屏窗口，也按“外壳浮层不误隐藏”保守处理。
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == Handle)
            {
                _coveredDiag = "covered=skip(fg=self)";
                return false;
            }
            if (fg != IntPtr.Zero && fg != Handle)
            {
                string fgCls = Native.ClassNameOf(fg);
                if (IsShellOrTransientClass(fgCls) || IsShellUiProcess(fg) ||
                    IsNonActivatingOverlay(fg) || Native.IsCloaked(fg))
                {
                    _coveredDiag = "covered=skip(shell-fg class=" + fgCls + ")";
                    return false;
                }
            }
            IntPtr tray = Native.FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            Native.RECT trayRect;
            if (tray == IntPtr.Zero || !Native.GetWindowRect(tray, out trayRect))
            {
                _coveredDiag = "covered=no-tray";
                return false;
            }

            Native.POINT probe = new Native.POINT();
            probe.X = trayRect.Left + trayRect.Width / 2;
            probe.Y = trayRect.Top + trayRect.Height / 2;

            IntPtr hit = Native.WindowFromPoint(probe);
            if (hit == IntPtr.Zero)
            {
                _coveredDiag = "covered hit=0 probe=" + probe.X + "," + probe.Y;
                return false;
            }

            string hitClass = Native.ClassNameOf(hit);
            IntPtr hitRoot = Native.GetAncestor(hit, Native.GA_ROOT);
            if (hitRoot == IntPtr.Zero) hitRoot = hit;
            string rootClass = Native.ClassNameOf(hitRoot);
            _coveredDiag = "trayProbe=" + probe.X + "," + probe.Y +
                " hit=0x" + hit.ToString("X") + " hitClass=" + hitClass +
                " hitRoot=0x" + hitRoot.ToString("X") + " rootClass=" + rootClass +
                " rootIsTaskbar=" + (hitRoot == taskbar ? 1 : 0);

            if (hitRoot == taskbar) return false;
            if (IsShellOrTransientClass(hitClass) || IsShellOrTransientClass(rootClass)) return false;
            if (IsShellUiProcess(hitRoot) || IsNonActivatingOverlay(hitRoot)) return false;
            if (Native.IsCloaked(hitRoot)) return false;
            if (!Native.IsWindowVisible(hitRoot) || Native.IsIconic(hitRoot)) return false;

            Native.RECT hr;
            if (!Native.GetWindowRect(hitRoot, out hr)) return false;
            bool covers = CoversMonitor(hr, monitor);
            _coveredDiag += " hitRect=" + hr.Left + "," + hr.Top + "," + hr.Right + "," + hr.Bottom +
                " coversMonitor=" + (covers ? 1 : 0);
            return covers;
        }

        /// <summary>
        /// 前台窗口是否真正全屏覆盖挂件所在显示器（比如全屏的远程桌面、游戏、播放器）。
        /// 排除失焦过渡窗口、Shell 浮层、输入法宿主、普通最大化窗口等误判来源。
        /// </summary>
        private bool IsObscuredByFullscreen(Rectangle monitor)
        {
            if (!_cfg.HideOnFullscreen)
            {
                _fullscreenDiag = "fg=skip(HideOnFullscreen=0)";
                return false;
            }
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero)
            {
                _fullscreenDiag = "fg=0 (none)";
                return false;
            }
            if (fg == Handle)
            {
                _fullscreenDiag = "fg=self";
                return false;
            }

            string cls = Native.ClassNameOf(fg);
            Native.RECT fr;
            bool gotRect = Native.GetWindowRect(fg, out fr);
            string rectText = gotRect
                ? fr.Left + "," + fr.Top + "," + fr.Right + "," + fr.Bottom
                : "fail";
            if (IsShellOrTransientClass(cls))
            {
                _fullscreenDiag = "fg=0x" + fg.ToString("X") + " class=" + cls +
                    " rect=" + rectText + " excluded=1";
                return false;
            }
            if (IsShellUiProcess(fg) || IsNonActivatingOverlay(fg) ||
                Native.IsCloaked(fg) || !Native.IsWindowVisible(fg) || Native.IsIconic(fg))
            {
                _fullscreenDiag = "fg=0x" + fg.ToString("X") + " class=" + cls +
                    " rect=" + rectText + " excluded=shell-or-inactive";
                return false;
            }
            if (!gotRect)
            {
                _fullscreenDiag = "fg=0x" + fg.ToString("X") + " class=" + cls +
                    " rect=fail";
                return false;
            }

            bool full = CoversMonitor(fr, monitor);
            _fullscreenDiag = "fg=0x" + fg.ToString("X") + " class=" + cls +
                " rect=" + rectText +
                " mon=" + monitor.Left + "," + monitor.Top + "," + monitor.Right + "," + monitor.Bottom +
                " full=" + (full ? 1 : 0);
            return full;
        }

        // ---------------- 渲染 ----------------

        private void Render()
        {
            if (!IsHandleCreated) return;
            if (_fontValue == null)
            {
                // 启动时若前台是全屏窗口，挂件会被隐藏、不会触发 RebuildLayout
                if (_barHeight <= 0)
                {
                    IntPtr tb = Native.FindWindow("Shell_TrayWnd", null);
                    Native.RECT bar;
                    _barHeight = (tb != IntPtr.Zero && Native.GetWindowRect(tb, out bar) && bar.Height > 0)
                        ? bar.Height : 48;
                }
                RebuildLayout();
            }
            if (_width <= 0 || _height <= 0) return;
            _renderDirty = false;

            EnsureSurface();
            _surfaceG.Clear(Color.Transparent);
            DrawContent(_surfaceG);
            _surfaceG.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
            BlitLayered();
        }

        /// <summary>
        /// 复用同一块 DIB 表面：避免每次刷新都分配 Bitmap（否则长期运行内存会缓慢上涨）。
        /// </summary>
        private void EnsureSurface()
        {
            if (_surface != null && _surface.Width == _width && _surface.Height == _height) return;

            DisposeSurface();

            _surfaceDc = Native.CreateCompatibleDC(IntPtr.Zero);
            Native.BITMAPINFO info = new Native.BITMAPINFO();
            info.bmiHeader.biSize = Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER));
            info.bmiHeader.biWidth = _width;
            info.bmiHeader.biHeight = -_height;   // 负数 = 自上而下
            info.bmiHeader.biPlanes = 1;
            info.bmiHeader.biBitCount = 32;
            info.bmiHeader.biCompression = 0;     // BI_RGB

            IntPtr bits;
            _surfaceBitmap = Native.CreateDIBSection(_surfaceDc, ref info, 0, out bits, IntPtr.Zero, 0);
            if (_surfaceBitmap == IntPtr.Zero) throw new InvalidOperationException("CreateDIBSection failed");
            _surfaceOld = Native.SelectObject(_surfaceDc, _surfaceBitmap);

            _surface = new Bitmap(_width, _height, _width * 4, PixelFormat.Format32bppPArgb, bits);
            _surfaceG = Graphics.FromImage(_surface);
            _surfaceG.SmoothingMode = SmoothingMode.AntiAlias;
            _surfaceG.PixelOffsetMode = PixelOffsetMode.HighQuality;
            _surfaceG.TextRenderingHint = TextRenderingHint.AntiAlias;
        }

        private void DisposeSurface()
        {
            if (_surfaceG != null) { _surfaceG.Dispose(); _surfaceG = null; }
            if (_surface != null) { _surface.Dispose(); _surface = null; }
            if (_surfaceDc != IntPtr.Zero)
            {
                if (_surfaceOld != IntPtr.Zero) Native.SelectObject(_surfaceDc, _surfaceOld);
                if (_surfaceBitmap != IntPtr.Zero) Native.DeleteObject(_surfaceBitmap);
                Native.DeleteDC(_surfaceDc);
                _surfaceDc = IntPtr.Zero;
                _surfaceBitmap = IntPtr.Zero;
                _surfaceOld = IntPtr.Zero;
            }
        }

        private void BlitLayered()
        {
            IntPtr screenDc = Native.GetDC(IntPtr.Zero);
            try
            {
                Native.SIZE size = new Native.SIZE();
                size.cx = _width;
                size.cy = _height;
                Native.POINT src = new Native.POINT();
                Native.POINT dst = new Native.POINT();
                dst.X = _posX;
                dst.Y = _posY;

                Native.BLENDFUNCTION blend = new Native.BLENDFUNCTION();
                blend.BlendOp = Native.AC_SRC_OVER;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = 255;
                blend.AlphaFormat = Native.AC_SRC_ALPHA;

                Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, _surfaceDc, ref src, 0,
                    ref blend, Native.ULW_ALPHA);
            }
            finally
            {
                Native.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
        /// <summary>用矢量线条画小图标，颜色跟随告警等级。</summary>
        private void DrawIcon(Graphics g, IconKind kind, RectangleF box, Color color)
        {
            float scale = box.Width / 12f;
            float penW = Math.Max(1.1f, 1.35f * scale);
            using (Pen pen = new Pen(color, penW))
            using (SolidBrush brush = new SolidBrush(color))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                float cx = box.X + box.Width / 2f;
                float top = box.Y + 0.8f * scale;
                float bottom = box.Bottom - 0.8f * scale;

                switch (kind)
                {
                    case IconKind.Thermometer:
                        {
                            float bulbR = 2.5f * scale;
                            float bulbCy = bottom - bulbR;
                            g.FillEllipse(brush, cx - bulbR, bulbCy - bulbR, bulbR * 2, bulbR * 2);
                            g.DrawLine(pen, cx, top + 1.4f * scale, cx, bulbCy - bulbR + 0.5f * scale);
                            g.DrawArc(pen, cx - 1.8f * scale, top, 3.6f * scale, 3.6f * scale, 180, 180);
                            break;
                        }
                    case IconKind.Memory:
                        {
                            float left = box.X + 0.5f * scale;
                            float right = box.Right - 0.5f * scale;
                            float y0 = box.Y + 2.8f * scale;
                            float y1 = box.Bottom - 4.6f * scale;
                            if (y1 - y0 < 2f * scale) y1 = y0 + 2f * scale;
                            g.DrawRectangle(pen, left, y0, right - left, y1 - y0);
                            for (int i = 1; i <= 4; i++)
                            {
                                float lx = left + (right - left) * i / 5f;
                                g.DrawLine(pen, lx, y0 + 1.1f * scale, lx, y1 - 1.1f * scale);
                            }
                            float leg = 1.8f * scale;
                            g.DrawLine(pen, left + leg, y1, left + leg, box.Bottom - 1.2f * scale);
                            g.DrawLine(pen, right - leg, y1, right - leg, box.Bottom - 1.2f * scale);
                            break;
                        }
                    case IconKind.Bolt:
                        {
                            PointF[] points = new PointF[]
                            {
                                new PointF(cx + 1.7f * scale, top),
                                new PointF(cx - 2.7f * scale, box.Y + box.Height * 0.56f),
                                new PointF(cx - 0.2f * scale, box.Y + box.Height * 0.56f),
                                new PointF(cx - 1.5f * scale, bottom),
                                new PointF(cx + 2.8f * scale, box.Y + box.Height * 0.43f),
                                new PointF(cx + 0.3f * scale, box.Y + box.Height * 0.43f)
                            };
                            g.FillPolygon(brush, points);
                            break;
                        }
                    case IconKind.Cpu:
                        {
                            float pad = 2.2f * scale;
                            RectangleF outer = new RectangleF(box.X + pad, box.Y + pad,
                                box.Width - pad * 2, box.Height - pad * 2);
                            g.DrawRectangle(pen, outer.X, outer.Y, outer.Width, outer.Height);
                            float innerPad = 1.9f * scale;
                            g.FillRectangle(brush, outer.X + innerPad, outer.Y + innerPad,
                                Math.Max(1f, outer.Width - innerPad * 2), Math.Max(1f, outer.Height - innerPad * 2));
                            break;
                        }
                    case IconKind.Disk:
                        {
                            RectangleF body = new RectangleF(box.X + 0.7f * scale, box.Y + 2.6f * scale,
                                box.Width - 1.4f * scale, box.Height - 5.2f * scale);
                            g.DrawRectangle(pen, body.X, body.Y, body.Width, body.Height);
                            float cr = 1.5f * scale;
                            g.DrawEllipse(pen, cx - cr, body.Y + body.Height / 2f - cr, cr * 2, cr * 2);
                            break;
                        }
                }
            }
        }

        private void DrawContent(Graphics g)        {
            int radius = _cfg.CornerRadius < 0 ? _height / 2 : _cfg.CornerRadius;
            Rectangle bounds = new Rectangle(0, 0, _width - 1, _height - 1);

            using (GraphicsPath path = RoundedPath(bounds, radius))
            {
                if (_cfg.BackAlpha > 0)
                {
                    using (SolidBrush back = new SolidBrush(Color.FromArgb(_cfg.BackAlpha,
                        _cfg.BackColor.R, _cfg.BackColor.G, _cfg.BackColor.B)))
                        g.FillPath(back, path);

                    // 顶部一条极淡高光，让胶囊有玻璃质感
                    Rectangle hi = new Rectangle(1, 1, _width - 3, Math.Max(1, _height / 2 - 2));
                    using (GraphicsPath hiPath = RoundedPath(hi, Math.Max(0, radius - 1)))
                    using (SolidBrush hiBrush = new SolidBrush(Color.FromArgb(14, 255, 255, 255)))
                        g.FillPath(hiBrush, hiPath);
                }
                using (Pen edge = new Pen(Color.FromArgb(30, 255, 255, 255)))
                    g.DrawPath(edge, path);
            }

            int x = _cfg.PaddingX;
            int midY = _height / 2;
            using (StringFormat sf = new StringFormat(StringFormat.GenericDefault))
            {
                sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
                sf.LineAlignment = StringAlignment.Center;
                sf.Alignment = StringAlignment.Near;

                foreach (ChipSpec chip in _chips)
                {
                    if (!chip.Visible) continue;
                    Level level;
                    if (!_levels.TryGetValue(chip.Kind, out level)) level = Level.Neutral;
                    Color color = ColorOf(level);

                    int chipX = x;
                    int textX = chipX;
                    if (chip.Icon != IconKind.None)
                    {
                        RectangleF iconBox = new RectangleF(chipX, midY - _iconSize / 2f, _iconSize, _iconSize);
                        DrawIcon(g, chip.Icon, iconBox, color);
                        textX += _iconSize + 5;
                    }

                    if (_cfg.ShowLabels)
                    {
                        using (SolidBrush lb = new SolidBrush(Color.FromArgb(200, _cfg.LabelColor)))
                            g.DrawString(chip.Label, _fontLabel, lb,
                                new RectangleF(textX, 0, chip.Width, _height), sf);
                        textX += (int)Math.Ceiling(Measure(g, chip.Label, _fontLabel)) + 3;
                    }

                    string text = ValueOf(chip.Kind);
                    using (SolidBrush b = new SolidBrush(color))
                        g.DrawString(text, _fontValue, b,
                            new RectangleF(textX, 0, chip.Width - (textX - chipX), _height), sf);

                    x = chipX + chip.Width + _cfg.ChipGap;
                }
            }
        }
        internal static GraphicsPath RoundedPath(Rectangle rect, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (radius <= 0 || rect.Width <= 2 || rect.Height <= 2)
            {
                path.AddRectangle(rect);
                return path;
            }
            int d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        // ---------------- 采样 ----------------

        private void OnSampleTick(object sender, EventArgs e)
        {
            _sampler.Sample(_sample);
            if (_sample.HasPower) _powerScale.Observe(_sample.PowerW);
            UpdateLevels();

            // 可用指标集合变化时（驱动就绪 / 天气到达 / 网卡计数首次有效）重排布局
            string signature = AvailabilitySignature();
            if (signature != _availSignature)
            {
                Diag.Write("availability " + _availSignature + " -> " + signature);
                _availSignature = signature;
                if (_barHeight > 0)
                {
                    int oldX = _posX;
                    int oldWidth = _width;
                    RebuildLayout();
                    // 保持右边缘不动，向左长/缩，视觉上不跳
                    if (oldX >= 0) _posX = oldX + oldWidth - _width;
                    UpdateDock();
                }
            }

            string key = BuildKey();
            if (key != _lastKey)
            {
                _lastKey = key;
                _renderDirty = true;
                UpdateTooltip();
            }

            ApplyWidthsWithDebounce();
        }

        /// <summary>
        /// 宽度按数量级取“容量宽度”（见 CapacityOf）：同一档位内数值变化不改宽度；
        /// 需要变宽时立即增长、永不收缩，避免数值频繁波动导致一直不扩宽而裁切文字。
        /// </summary>
        private void ApplyWidthsWithDebounce()
        {
            if (_barHeight <= 0 || _fontValue == null) return;
            Graphics g = MeasureGraphics();
            bool changed = false;

            foreach (ChipSpec chip in _chips)
            {
                if (!chip.Visible) continue;
                int need = MeasureChip(g, chip);
                if (need <= chip.Width) continue;
                chip.Width = need;
                changed = true;
            }

            if (!changed) return;
            Diag.Write("width adjust -> " + _width);
            int old = _width;
            RecomputeWidth();
            if (_posX >= 0) _posX = Math.Max(6, _posX + old - _width);
            _renderDirty = true;
            UpdateDock();
        }

        private bool IsAvailable(MetricKind kind)
        {
            switch (kind)
            {
                case MetricKind.Temperature: return _sample.HasTemp;
                case MetricKind.Memory: return _sample.MemTotalGb > 0;
                case MetricKind.Power: return _sample.HasPower;
                case MetricKind.Cpu: return true;
                case MetricKind.Net: return _sample.HasNet;
                case MetricKind.Disk: return _sample.HasDisk;
                default: return _weather.HasData;
            }
        }

        private string AvailabilitySignature()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            foreach (ChipSpec chip in _chips) sb.Append(IsAvailable(chip.Kind) ? '1' : '0');
            return sb.ToString();
        }

        private void UpdateLevels()
        {
            _levels[MetricKind.Temperature] = _sample.HasTemp
                ? Levels.Next(_sample.Temp, _cfg.TempWarn, _cfg.TempBad, _cfg.HysteresisTemp,
                    GetLevel(MetricKind.Temperature), false)
                : Level.Unknown;

            _levels[MetricKind.Memory] = _sample.MemTotalGb > 0
                ? Levels.Next(_sample.MemPct, _cfg.MemWarn, _cfg.MemBad, _cfg.HysteresisMem,
                    GetLevel(MetricKind.Memory), false)
                : Level.Unknown;

            _levels[MetricKind.Power] = _sample.HasPower
                ? Levels.Next(_sample.PowerW, _powerScale.WarnW, _powerScale.BadW, _cfg.HysteresisPower,
                    GetLevel(MetricKind.Power), false)
                : Level.Unknown;

            _levels[MetricKind.Cpu] = Levels.Next(_sample.CpuLoad, _cfg.CpuWarn, _cfg.CpuBad,
                _cfg.HysteresisCpu, GetLevel(MetricKind.Cpu), false);

            _levels[MetricKind.Net] = _sample.HasNet ? Level.Neutral : Level.Unknown;
            _levels[MetricKind.Disk] = _sample.HasDisk ? Level.Neutral : Level.Unknown;
            _levels[MetricKind.Weather] = _weather.HasData ? Level.Neutral : Level.Unknown;
        }

        private Level GetLevel(MetricKind kind)
        {
            Level level;
            return _levels.TryGetValue(kind, out level) ? level : Level.Unknown;
        }

        private string BuildKey()
        {
            return ValueOf(MetricKind.Temperature) + "|" + ValueOf(MetricKind.Memory) + "|" +
                   ValueOf(MetricKind.Power) + "|" + ValueOf(MetricKind.Cpu) + "|" +
                   ValueOf(MetricKind.Net) + "|" + ValueOf(MetricKind.Disk) + "|" +
                   ValueOf(MetricKind.Weather) + "|" + _width;
        }

        private string ValueOf(MetricKind kind)
        {
            switch (kind)
            {
                case MetricKind.Temperature:
                    return _sample.HasTemp ? _sample.Temp.ToString("0") + "°" : "—";
                case MetricKind.Memory:
                    return _sample.MemTotalGb > 0 ? _sample.MemPct.ToString("0") + "%" : "—";
                case MetricKind.Power:
                    return _sample.HasPower ? _sample.PowerW.ToString("0") + "W" : "—";
                case MetricKind.Cpu:
                    return _sample.CpuLoad.ToString("0") + "%";
                case MetricKind.Net:
                    return _sample.HasNet
                        ? "↑" + FormatRate(_sample.NetUpBps) + "↓" + FormatRate(_sample.NetDownBps)
                        : "—";
                case MetricKind.Disk:
                    return _sample.HasDisk
                        ? "R" + FormatRate(_sample.DiskReadBps) + " W" + FormatRate(_sample.DiskWriteBps)
                        : "—";
                default:
                    return _weather.HasData ? _weather.TempC.ToString("0") + "°" + _weather.Text : "—";
            }
        }

        /// <summary>
        /// 速率格式化：十进制单位、最多 4 个字符（0 / 999K / 9.9M / 999M / 9.9G），
        /// 保证永远不会超过预留宽度，胶囊不会跳动或截断。
        /// </summary>
        internal static string FormatRate(double bytesPerSecond)
        {
            if (bytesPerSecond <= 0) return "0";
            if (bytesPerSecond < 1000) return ((long)bytesPerSecond).ToString();

            double value;
            string unit;
            if (bytesPerSecond >= 1e9) { value = bytesPerSecond / 1e9; unit = "G"; }
            else if (bytesPerSecond >= 1e6) { value = bytesPerSecond / 1e6; unit = "M"; }
            else { value = bytesPerSecond / 1e3; unit = "K"; }

            string text = value < 10
                ? (Math.Floor(value * 10) / 10).ToString("0.#")
                : Math.Floor(value).ToString("0");
            return text + unit;
        }

        private Color ColorOf(Level level)
        {
            switch (level)
            {
                case Level.Normal: return _cfg.NormalColor;
                case Level.Warn: return _cfg.WarnColor;
                case Level.Bad: return _cfg.BadColor;
                case Level.Neutral: return _cfg.NeutralColor;
                default: return _cfg.UnknownColor;
            }
        }

        private void UpdateTooltip()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("CPU 使用率  ").Append(_sample.CpuLoad.ToString("0")).Append("%\r\n");
            sb.Append("CPU 温度    ").Append(_sample.HasTemp ? _sample.Temp.ToString("0") + " °C" : "--");
            if (_sample.HasCoreMax && _sample.HasTemp && Math.Abs(_sample.CoreMax - _sample.Temp) >= 1f)
                sb.Append("（核心最高 ").Append(_sample.CoreMax.ToString("0")).Append(" °C）");
            sb.Append("\r\n");

            sb.Append("CPU 功率    ").Append(_sample.HasPower ? _sample.PowerW.ToString("0.0") + " W" : "--");
            if (_sample.HasPower && _powerScale.UsePercent)
                sb.Append("（").Append(_powerScale.PercentOf(_sample.PowerW).ToString("0"))
                  .Append("% · 参考上限 ").Append(_powerScale.LimitW.ToString("0.#")).Append(" W）");
            if (_sample.HasCoresPower)
                sb.Append("（核心 ").Append(_sample.CoresPowerW.ToString("0.0")).Append(" W）");
            sb.Append("\r\n");

            sb.Append("内存        ").Append(_sample.MemUsedGb.ToString("0.0")).Append(" / ")
              .Append(_sample.MemTotalGb.ToString("0.0")).Append(" GB（")
              .Append(_sample.MemPct.ToString("0")).Append("%）\r\n");

            if (_sample.HasNet)
                sb.Append("网络        下行 ").Append(FormatRate(_sample.NetDownBps))
                  .Append("/s  上行 ").Append(FormatRate(_sample.NetUpBps)).Append("/s\r\n");
            if (_sample.HasDisk)
                sb.Append("磁盘        读 ").Append(FormatRate(_sample.DiskReadBps))
                  .Append("/s  写 ").Append(FormatRate(_sample.DiskWriteBps)).Append("/s\r\n");
            if (_weather.HasData)
                sb.Append("天气        ").Append(_weather.TempC).Append(" °C ").Append(_weather.Text).Append("\r\n");

            sb.Append(_sampler.StatusText);

            string text = sb.ToString();
            if (text != _lastTip)
            {
                _lastTip = text;
                _tip.SetToolTip(this, text);
            }
        }

        // ---------------- 交互 ----------------

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right) ShowMenu();
        }

        private void ShowMenu()
        {
            if (_menu == null)
            {
                _menu = new ContextMenuStrip();
                _menu.ShowImageMargin = false;
                _menu.Font = new Font("Microsoft YaHei UI", 9f);
            }
            // 复用实例：在 Closed 里 Dispose 会触发 WinForms 内部 ObjectDisposedException。
            _menu.Items.Clear();

            ToolStripMenuItem status = new ToolStripMenuItem(_sampler.LhmActive
                ? "温度/功率: 已连接 PawnIO"
                : "温度/功率: " + _sampler.LhmError);
            status.Enabled = false;
            _menu.Items.Add(status);

            ToolStripMenuItem detail = new ToolStripMenuItem("温度 " + ValueOf(MetricKind.Temperature) +
                " · 内存 " + ValueOf(MetricKind.Memory) + " · 功率 " + ValueOf(MetricKind.Power));
            detail.Enabled = false;
            _menu.Items.Add(detail);
            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem autostart = new ToolStripMenuItem("开机自启动");
            autostart.Checked = AutoStart.IsEnabled();
            autostart.Click += delegate
            {
                string error = AutoStart.Toggle();
                if (error != null)
                    MessageBox.Show(this, error, "TaskbarMeter", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            _menu.Items.Add(autostart);

            ToolStripMenuItem reposition = new ToolStripMenuItem("重新定位");
            reposition.Click += delegate
            {
                _lastScan = DateTime.MinValue;
                _posX = -1;
                UpdateDock();
            };
            _menu.Items.Add(reposition);

            ToolStripMenuItem reload = new ToolStripMenuItem("重新加载配置");
            reload.Click += delegate { ReloadConfig(); };
            _menu.Items.Add(reload);

            ToolStripMenuItem openCfg = new ToolStripMenuItem("编辑配置文件");
            openCfg.Click += delegate
            {
                try
                {
                    if (!System.IO.File.Exists(Config.FilePath)) Config.Load();
                    Process.Start("notepad.exe", Config.FilePath);
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "TaskbarMeter"); }
            };
            _menu.Items.Add(openCfg);

            if (!_sampler.LhmActive && _sampler.HasPawnIo)
            {
                ToolStripMenuItem elevate = new ToolStripMenuItem("以管理员身份重启（启用温度/功率）");
                elevate.Click += delegate { RestartElevated(); };
                _menu.Items.Add(elevate);
            }

            _menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem quit = new ToolStripMenuItem("退出");
            quit.Click += delegate { Close(); };
            _menu.Items.Add(quit);

            _menu.Show(Cursor.Position);
        }

        private void ReloadConfig()
        {
            Config fresh = Config.Load();
            _cfg.Chips = fresh.Chips;
            _cfg.IntervalMs = fresh.IntervalMs;
            _cfg.HideOnFullscreen = fresh.HideOnFullscreen;
            _cfg.ShowLabels = fresh.ShowLabels;
            _cfg.BackColor = fresh.BackColor;
            _cfg.BackAlpha = fresh.BackAlpha;
            _cfg.LabelColor = fresh.LabelColor;
            _cfg.NormalColor = fresh.NormalColor;
            _cfg.WarnColor = fresh.WarnColor;
            _cfg.BadColor = fresh.BadColor;
            _cfg.UnknownColor = fresh.UnknownColor;
            _cfg.NeutralColor = fresh.NeutralColor;
            _cfg.TempWarn = fresh.TempWarn;
            _cfg.TempBad = fresh.TempBad;
            _cfg.MemWarn = fresh.MemWarn;
            _cfg.MemBad = fresh.MemBad;
            _cfg.PowerWarn = fresh.PowerWarn;
            _cfg.PowerBad = fresh.PowerBad;
            _cfg.PowerMode = fresh.PowerMode;
            _cfg.PowerWarnPct = fresh.PowerWarnPct;
            _cfg.PowerBadPct = fresh.PowerBadPct;
            _cfg.PowerLimitW = fresh.PowerLimitW;
            _cfg.CpuWarn = fresh.CpuWarn;
            _cfg.CpuBad = fresh.CpuBad;
            _cfg.FontScale = fresh.FontScale;
            _cfg.PaddingX = fresh.PaddingX;
            _cfg.ChipGap = fresh.ChipGap;
            _cfg.DotGap = fresh.DotGap;
            _cfg.CornerRadius = fresh.CornerRadius;
            _cfg.EdgeMargin = fresh.EdgeMargin;
            _cfg.ScanIntervalMs = fresh.ScanIntervalMs;

            BuildChips();
            _sampleTimer.Interval = _cfg.IntervalMs;
            _lastScan = DateTime.MinValue;
            _posX = -1;
            _lastKey = "";
            _powerScale.LogConfiguration();
            RebuildLayout();
            UpdateDock();
        }

        private void RestartElevated()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath, "--force");
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法提权: " + ex.Message, "TaskbarMeter",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _sampleTimer.Stop();
            _dockTimer.Stop();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                _disposed = true;
                if (disposing)
                {
                    _sampleTimer.Dispose();
                    _dockTimer.Dispose();
                    _tip.Dispose();
                    _sampler.Dispose();
                    _weather.Dispose();
                    if (_menu != null) _menu.Dispose();
                    DisposeSurface();
                    if (_fontValue != null) _fontValue.Dispose();
                    if (_fontLabel != null) _fontLabel.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }

    internal static class Levels
    {
        /// <summary>带迟滞的等级判定，避免数值在阈值附近来回跳色。</summary>
        public static Level Next(float value, float warn, float bad, float hysteresis, Level previous, bool neutral)
        {
            if (neutral) return Level.Neutral;
            if (previous == Level.Unknown || previous == Level.Neutral)
                return value >= bad ? Level.Bad : (value >= warn ? Level.Warn : Level.Normal);

            if (previous == Level.Bad)
            {
                if (value < bad - hysteresis)
                    return value < warn - hysteresis ? Level.Normal : Level.Warn;
                return Level.Bad;
            }
            if (previous == Level.Warn)
            {
                if (value >= bad) return Level.Bad;
                if (value < warn - hysteresis) return Level.Normal;
                return Level.Warn;
            }
            if (value >= bad) return Level.Bad;
            if (value >= warn) return Level.Warn;
            return Level.Normal;
        }
    }

    /// <summary>通过计划任务实现“开机自启 + 免 UAC 提权”。</summary>
    internal static class AutoStart
    {
        public static bool IsEnabled()
        {
            try
            {
                using (Process p = Start("schtasks.exe", "/Query /TN \"" + "TaskbarMeter" + "\""))
                {
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    p.WaitForExit(4000);
                    return p.HasExited && p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        /// <summary>切换自启动；成功返回 null，失败返回给用户看的说明。</summary>
        public static string Toggle()
        {
            bool enabled = IsEnabled();
            try
            {
                if (enabled)
                {
                    using (Process p = Start("schtasks.exe", "/Delete /TN \"TaskbarMeter\" /F"))
                    {
                        p.StandardOutput.ReadToEnd();
                        p.StandardError.ReadToEnd();
                        p.WaitForExit(8000);
                        if (p.ExitCode != 0) return "关闭自启动失败：请以管理员身份运行后重试。";
                    }
                    return null;
                }

                string exe = Application.ExecutablePath;
                string args = "/Create /TN \"TaskbarMeter\" /TR \"\\\"" + exe + "\\\"\" /SC ONLOGON /RL HIGHEST /F";
                using (Process p = Start("schtasks.exe", args))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    string error = p.StandardError.ReadToEnd();
                    p.WaitForExit(8000);
                    if (p.ExitCode != 0)
                        return "创建自启动失败（需要管理员权限）。\r\n\r\n" + error + output;
                }
                return null;
            }
            catch (Exception ex)
            {
                return "操作失败: " + ex.Message;
            }
        }

        private static Process Start(string file, string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(file, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            return Process.Start(psi);
        }
    }
}
