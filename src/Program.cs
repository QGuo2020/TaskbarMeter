using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace TaskbarMeter
{
    internal static class Program
    {
        private const string MutexName = @"Local\TaskbarMeter.SingleInstance";
        private const string TaskName = "TaskbarMeter";

        [STAThread]
        private static void Main(string[] args)
        {
            // 先挂上嵌入资源解析器，后面任何依赖都能从 exe 内部加载。
            EmbeddedLibs.Install();

            bool force = false;
            bool toggle = false;
            bool quiet = false;
            if (args != null)
            {
                foreach (string a in args)
                {
                    if (string.Equals(a, "--force", StringComparison.OrdinalIgnoreCase)) force = true;
                    if (string.Equals(a, "--toggle", StringComparison.OrdinalIgnoreCase)) toggle = true;
                    if (string.Equals(a, "--diag", StringComparison.OrdinalIgnoreCase)) Diag.Enabled = true;
                    if (string.Equals(a, "--quiet", StringComparison.OrdinalIgnoreCase)) quiet = true;
                }
            }

            // 桌面快捷方式走这里：开着就关掉，关着就打开
            if (toggle)
            {
                Toggle(quiet);
                return;
            }

            string shotPath = GetArgumentValue(args, "--shot");
            if (shotPath != null) WidgetForm.ShotPath = shotPath;

            if (CommandLineHas(args, "--preview")) WidgetForm.PreviewMode = true;

            if (CommandLineHas(args, "--selftest"))
            {
                SelfTest();
                return;
            }

            Mutex mutex = null;
            if (!force)
            {
                bool owned = false;
                mutex = new Mutex(false, MutexName, out owned);
                bool taken;
                try { taken = mutex.WaitOne(0, false); }
                catch (AbandonedMutexException) { taken = true; }
                if (!taken)
                {
                    mutex.Dispose();
                    return;
                }
            }

            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    Diag.Write("UI exception: " + e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    Diag.Write("fatal: " + e.ExceptionObject);
                };
                Application.Run(new WidgetForm(Config.Load()));
            }
            finally
            {
                if (mutex != null)
                {
                    try { mutex.ReleaseMutex(); } catch { }
                    mutex.Dispose();
                }
            }
        }

        private static string GetArgumentValue(string[] args, string key)
        {
            if (args == null) return null;
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        private static bool CommandLineHas(string[] args, string flag)
        {
            if (args == null) return false;
            foreach (string a in args)
                if (string.Equals(a, flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>部署自检：确认内嵌依赖能加载（不需要管理员权限）。</summary>
        private static void SelfTest()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine("exe: " + Application.ExecutablePath);
            sb.AppendLine("size: " + new FileInfo(Application.ExecutablePath).Length + " bytes");
            sb.AppendLine("lib dir exists: " + Directory.Exists(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "lib")));
            sb.AppendLine("assemblies: " + AppDomain.CurrentDomain.GetAssemblies().Length);

            string[] names = new string[]
            {
                "LibreHardwareMonitorLib", "HidSharp", "System.Memory",
                "System.Buffers", "System.Numerics.Vectors",
                "System.Runtime.CompilerServices.Unsafe", "DiskInfoToolkit", "RAMSPDToolkit-NDD"
            };
            foreach (string name in names)
            {
                try
                {
                    Assembly asm = EmbeddedLibs.Load(name);
                    sb.AppendLine(name + ": " + (asm == null ? "MISSING" : asm.GetName().Version.ToString()));
                }
                catch (Exception ex) { sb.AppendLine(name + ": FAIL " + ex.Message); }
            }

            // 触发一次真实的类型解析，验证依赖链（System.Memory -> Unsafe 等）
            try
            {
                Assembly lhm = EmbeddedLibs.Load("LibreHardwareMonitorLib");
                Type computer = lhm == null ? null : lhm.GetType("LibreHardwareMonitor.Hardware.Computer", false);
                sb.AppendLine("Computer type: " + (computer == null ? "null" : computer.FullName));
                if (computer != null)
                {
                    object instance = Activator.CreateInstance(computer);
                    sb.AppendLine("Computer instance: " + (instance == null ? "null" : "ok"));
                }
            }
            catch (Exception ex)
            {
                Exception e = ex;
                while (e.InnerException != null) e = e.InnerException;
                sb.AppendLine("type resolve FAIL: " + e.GetType().Name + ": " + e.Message);
            }

            string outPath = Path.Combine(Path.GetTempPath(), "TaskbarMeter-selftest.log");
            File.WriteAllText(outPath, sb.ToString(), System.Text.Encoding.UTF8);
        }

        private static bool IsRunning()
        {
            int self = Process.GetCurrentProcess().Id;
            try
            {
                foreach (Process p in Process.GetProcessesByName("TaskbarMeter"))
                {
                    if (p.Id != self) return true;
                }
            }
            catch { }
            return false;
        }

        private static void RequestQuit()
        {
            try
            {
                string flag = Path.Combine(Path.GetTempPath(), "TaskbarMeter.quit");
                File.WriteAllText(flag, "1");
            }
            catch { }
        }

        /// <summary>用计划任务在后台以最高权限拉起（没有 UAC 弹窗）。</summary>
        private static bool RunScheduledTask()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("schtasks.exe",
                    "/Run /TN \"" + TaskName + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(6000)) return false;
                    if (p.ExitCode != 0) return false;
                }
                // 等待实例真正起来
                for (int i = 0; i < 20; i++)
                {
                    Thread.Sleep(150);
                    if (IsRunning()) return true;
                }
                return false;
            }
            catch { return false; }
        }

        private static void Toggle(bool quiet)
        {
            if (IsRunning())
            {
                RequestQuit();
                if (!quiet) Thread.Sleep(600);
                return;
            }

            if (RunScheduledTask()) return;

            // 没有计划任务时退回 UAC 提权启动
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                if (!quiet)
                {
                    MessageBox.Show(
                        "没有找到开机自启的计划任务，提权启动也被取消：\n" + ex.Message +
                        "\n\n请运行 dist\\install.ps1 完成安装（只需一次）。",
                        "TaskbarMeter", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }
    }
}
