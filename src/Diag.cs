using System;
using System.IO;
using System.Text;

namespace TaskbarMeter
{
    /// <summary>--diag 时把布局参数写到 %TEMP%\TaskbarMeter-diag.log，便于排查 DPI / 尺寸问题。</summary>
    internal static class Diag
    {
        public static bool Enabled;
        private static readonly object Sync = new object();
        private static string _path;

        public static string Path
        {
            get
            {
                if (_path == null) _path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "TaskbarMeter-diag.log");
                return _path;
            }
        }

        public static void Write(string message)
        {
            if (!Enabled) return;
            try
            {
                lock (Sync)
                    File.AppendAllText(Path, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + message + Environment.NewLine, new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
