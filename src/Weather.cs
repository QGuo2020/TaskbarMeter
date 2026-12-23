using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;

namespace TaskbarMeter
{
    /// <summary>
    /// 可选天气：走 wttr.in（无需 API key、按 IP 定位），成功时每 30 分钟刷新。
    /// 断网 / 请求失败时立刻把天气标记为「无数据」，挂件会自动隐藏这一项，只留本机监控。
    /// </summary>
    internal sealed class Weather : IDisposable
    {
        private static readonly TimeSpan SuccessInterval = TimeSpan.FromMinutes(30);
        private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(2);

        /// <summary>可用环境变量覆盖，便于离线/故障测试。</summary>
        private static string WeatherUrl
        {
            get
            {
                string custom = Environment.GetEnvironmentVariable("TASKBARMETER_WEATHER_URL");
                return string.IsNullOrEmpty(custom) ? "https://wttr.in/?format=%t|%C&m" : custom;
            }
        }

        public volatile bool HasData;
        public volatile int TempC;
        private volatile string _text = "";

        private Timer _timer;
        private int _busy;
        private bool _disposed;
        private DateTime _lastSuccess = DateTime.MinValue;

        public string Text { get { return _text; } }

        public void Start()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            _timer = new Timer(delegate { Refresh(); }, null, 1200, Timeout.Infinite);
        }

        private void Schedule(TimeSpan delay)
        {
            if (_disposed || _timer == null) return;
            try { _timer.Change(delay, Timeout.InfiniteTimeSpan); } catch { }
        }

        private void Refresh()
        {
            if (_disposed) return;
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
            try
            {
                // 系统层面就断网时直接放弃，连请求都不发
                if (!IsNetworkAvailable())
                {
                    Clear();
                    Diag.Write("weather: offline");
                    Schedule(RetryInterval);
                    return;
                }

                string body = HttpGet(WeatherUrl, 9000);
                if (body == null) { Clear(); Schedule(RetryInterval); return; }

                body = body.Trim();
                int bar = body.IndexOf('|');
                if (bar <= 0) { Clear(); Schedule(RetryInterval); return; }

                int temp = ParseTemperature(body.Substring(0, bar));
                if (temp == int.MinValue) { Clear(); Schedule(RetryInterval); return; }

                TempC = temp;
                _text = MapCondition(body.Substring(bar + 1).Trim());
                _lastSuccess = DateTime.UtcNow;
                HasData = true;
                Diag.Write("weather: " + temp + "C " + _text);
                Schedule(SuccessInterval);
            }
            catch (Exception ex)
            {
                Diag.Write("weather failed: " + ex.Message);
                Clear();
                Schedule(RetryInterval);
            }
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
            }
        }

        /// <summary>数据失效：立刻隐藏天气项（挂件会自动重排布局）。</summary>
        private void Clear()
        {
            // 刚成功过就继续沿用，避免网络抖动导致一闪一闪
            if (HasData && (DateTime.UtcNow - _lastSuccess).TotalMinutes < 3) return;
            HasData = false;
            _text = "";
        }

        private static bool IsNetworkAvailable()
        {
            try
            {
                if (!NetworkInterface.GetIsNetworkAvailable()) return false;
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    NetworkInterfaceType type = ni.NetworkInterfaceType;
                    if (type == NetworkInterfaceType.Loopback || type == NetworkInterfaceType.Tunnel) continue;
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static int ParseTemperature(string raw)
        {
            StringBuilder digits = new StringBuilder();
            foreach (char c in raw)
            {
                if (char.IsDigit(c) || (c == '-' && digits.Length == 0)) digits.Append(c);
                else if (digits.Length > 0) break;
            }
            int value;
            if (digits.Length > 0 && int.TryParse(digits.ToString(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out value))
                return value;
            return int.MinValue;
        }

        private static string MapCondition(string english)
        {
            if (string.IsNullOrEmpty(english)) return "";

            bool hasCjk = false;
            foreach (char c in english)
                if (c >= 0x4E00 && c <= 0x9FFF) { hasCjk = true; break; }
            if (hasCjk) return english.Length > 2 ? english.Substring(0, 2) : english;

            string s = english.ToLowerInvariant();
            if (s.Contains("thunder")) return "雷";
            if (s.Contains("snow") || s.Contains("blizzard") || s.Contains("sleet")) return "雪";
            if (s.Contains("drizzle")) return "小雨";
            if (s.Contains("rain") || s.Contains("shower")) return "雨";
            if (s.Contains("fog") || s.Contains("mist") || s.Contains("haze")) return "雾";
            if (s.Contains("overcast")) return "阴";
            if (s.Contains("cloud")) return "多云";
            if (s.Contains("sunny") || s.Contains("clear")) return "晴";
            return "";
        }

        private static string HttpGet(string url, int timeoutMs)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "TaskbarMeter/1.0";
            request.Timeout = timeoutMs;
            request.ReadWriteTimeout = timeoutMs;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (WebResponse response = request.GetResponse())
            using (Stream stream = response.GetResponseStream())
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                return reader.ReadToEnd();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_timer != null)
            {
                _timer.Dispose();
                _timer = null;
            }
        }
    }
}
