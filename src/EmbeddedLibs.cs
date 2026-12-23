using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace TaskbarMeter
{
    /// <summary>
    /// 单文件发布支持：依赖 DLL 作为嵌入资源打包进 exe，
    /// 运行时从资源里加载，因此不需要 lib 目录也能读温度。
    /// </summary>
    internal static class EmbeddedLibs
    {
        private const string Prefix = "TaskbarMeter.Libs.";

        private static readonly Dictionary<string, string> Known =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "LibreHardwareMonitorLib", "LibreHardwareMonitorLib.dll" },
                { "HidSharp", "HidSharp.dll" },
                { "System.Memory", "System.Memory.dll" },
                { "System.Buffers", "System.Buffers.dll" },
                { "System.Numerics.Vectors", "System.Numerics.Vectors.dll" },
                { "System.Runtime.CompilerServices.Unsafe", "System.Runtime.CompilerServices.Unsafe.dll" },
                { "DiskInfoToolkit", "DiskInfoToolkit.dll" },
                { "RAMSPDToolkit-NDD", "RAMSPDToolkit-NDD.dll" }
            };

        private static bool _installed;

        public static void Install()
        {
            if (_installed) return;
            _installed = true;
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs args)
            {
                try { return Load(new AssemblyName(args.Name).Name); }
                catch { return null; }
            };
        }

        /// <summary>按简单名称从嵌入资源加载程序集；找不到返回 null。</summary>
        public static Assembly Load(string simpleName)
        {
            if (string.IsNullOrEmpty(simpleName)) return null;

            string fileName;
            if (!Known.TryGetValue(simpleName, out fileName)) return null;

            Stream stream = typeof(EmbeddedLibs).Assembly.GetManifestResourceStream(Prefix + fileName);
            if (stream == null) return null;

            using (stream)
            using (MemoryStream buffer = new MemoryStream())
            {
                stream.CopyTo(buffer);
                return Assembly.Load(buffer.ToArray());
            }
        }
    }
}
