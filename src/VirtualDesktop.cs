using System;
using System.Runtime.InteropServices;

namespace TaskbarMeter
{
    /// <summary>
    /// 让挂件在 Windows 10 / Windows 11 的所有虚拟桌面上常驻可见。
    ///
    /// 主方案：使用系统外壳的“固定到所有桌面”接口（Task View 里“在所有桌面上显示此窗口”
    /// 走的就是 IVirtualDesktopPinnedApps.PinView），成功后窗口本身属于所有桌面，
    /// 切换虚拟桌面时不会消失。
    ///
    /// 回退方案：若某个系统版本上固定接口不可用，则通过公共 IVirtualDesktopManager
    /// 检测窗口是否仍在当前桌面，并用内部接口取得当前桌面 ID 后把窗口迁移过去；
    /// 任何一步失败都只记录诊断、不抛异常、不隐藏窗口。
    /// </summary>
    internal static class VirtualDesktop
    {
        private static readonly Guid CLSID_ImmersiveShell = new Guid("C2F03A33-21F5-47FA-B4BB-156362A2F239");
        private static readonly Guid IID_IServiceProvider = new Guid("6D5140C1-7436-11CE-8034-00AA006009FA");
        private static readonly Guid CLSID_VirtualDesktopPinnedApps = new Guid("B5A399E7-1C87-46B8-88E9-FC5747B171BD");
        private static readonly Guid IID_IVirtualDesktopPinnedApps = new Guid("4CE81583-1E4C-4632-A621-07A53543148F");
        private static readonly Guid IID_IApplicationViewCollection = new Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5");
        private static readonly Guid CLSID_VirtualDesktopManagerInternal = new Guid("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");
        private const uint CLSCTX_LOCAL_SERVER = 4;

        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IServiceProvider
        {
            [PreserveSig] int QueryService(ref Guid guidService, ref Guid riid,
                [MarshalAs(UnmanagedType.Interface)] out object ppvObject);
        }

        [ComImport, Guid("372E1D3B-38D3-42E4-A15B-8AB2B178F513"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IApplicationView { }

        [ComImport, Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IApplicationViewCollection
        {
            [PreserveSig] int GetViews(out IntPtr array);
            [PreserveSig] int GetViewsByZOrder(out IntPtr array);
            [PreserveSig] int GetViewsByAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string appId, out IntPtr array);
            [PreserveSig] int GetViewForHwnd(IntPtr hwnd, [MarshalAs(UnmanagedType.Interface)] out IApplicationView view);
        }

        [ComImport, Guid("4CE81583-1E4C-4632-A621-07A53543148F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktopPinnedApps
        {
            [PreserveSig] int IsAppIdPinned([MarshalAs(UnmanagedType.LPWStr)] string appId, out bool isPinned);
            [PreserveSig] int PinAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
            [PreserveSig] int UnpinAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
            [PreserveSig] int IsViewPinned([MarshalAs(UnmanagedType.Interface)] IApplicationView view, out bool isPinned);
            [PreserveSig] int PinView([MarshalAs(UnmanagedType.Interface)] IApplicationView view);
            [PreserveSig] int UnpinView([MarshalAs(UnmanagedType.Interface)] IApplicationView view);
        }

        [ComImport, Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A")]
        private class VirtualDesktopManager { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
        private interface IVirtualDesktopManager
        {
            [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr topLevelWindow, out bool onCurrentDesktop);
            [PreserveSig] int GetWindowDesktopId(IntPtr topLevelWindow, out Guid desktopId);
            [PreserveSig] int MoveWindowToDesktop(IntPtr topLevelWindow, ref Guid desktopId);
        }

        // ---- 内部接口（仅在固定失败时用于取得当前桌面 ID 并迁移窗口） ----

        [ComImport, Guid("FF72FFDD-BE7E-43FC-9C03-AD81681E88E4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktop_9000
        {
            [PreserveSig] int IsViewVisible([MarshalAs(UnmanagedType.Interface)] IApplicationView view, out uint visible);
            [PreserveSig] int GetID(out Guid id);
        }

        [ComImport, Guid("F31574D6-B682-4CDC-BD56-1827860ABEC6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktopManagerInternal_9000
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int MoveViewToDesktop([MarshalAs(UnmanagedType.Interface)] IApplicationView view,
                [MarshalAs(UnmanagedType.Interface)] IVirtualDesktop_9000 desktop);
            [PreserveSig] int CanViewMoveDesktops([MarshalAs(UnmanagedType.Interface)] IApplicationView view, out uint canMove);
            [PreserveSig] int GetCurrentDesktop([MarshalAs(UnmanagedType.Interface)] out IVirtualDesktop_9000 desktop);
        }

        [ComImport, Guid("62FDF88B-11CA-4AFB-8BD8-2296DFAE49E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktop_20231
        {
            [PreserveSig] int IsViewVisible([MarshalAs(UnmanagedType.Interface)] IApplicationView view, out uint visible);
            [PreserveSig] int GetID(out Guid id);
        }

        [ComImport, Guid("094AFE11-44F2-4BA0-976F-29A97E263EE0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktopManagerInternal_20231
        {
            [PreserveSig] int GetCount(IntPtr hwnd, out uint count);
            [PreserveSig] int MoveViewToDesktop([MarshalAs(UnmanagedType.Interface)] IApplicationView view,
                [MarshalAs(UnmanagedType.Interface)] IVirtualDesktop_20231 desktop);
            [PreserveSig] int CanViewMoveDesktops([MarshalAs(UnmanagedType.Interface)] IApplicationView view, out uint canMove);
            [PreserveSig] int GetCurrentDesktop(IntPtr hwnd,
                [MarshalAs(UnmanagedType.Interface)] out IVirtualDesktop_20231 desktop);
        }

        [ComImport, Guid("536D3495-B208-4CC9-AE26-DE8111275BF8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktop_21313
        {
            [PreserveSig] int IsViewVisible([MarshalAs(UnmanagedType.Interface)] IApplicationView view, out uint visible);
            [PreserveSig] int GetID(out Guid id);
        }

        [ComImport, Guid("B2F925B9-5A0F-4D2E-9F4D-2B1507593C10"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktopManagerInternal_21313
        {
            [PreserveSig] int GetCount(IntPtr hwnd, out uint count);
            [PreserveSig] int MoveViewToDesktop([MarshalAs(UnmanagedType.Interface)] IApplicationView view,
                [MarshalAs(UnmanagedType.Interface)] IVirtualDesktop_21313 desktop);
            [PreserveSig] int CanViewMoveDesktops([MarshalAs(UnmanagedType.Interface)] IApplicationView view, out uint canMove);
            [PreserveSig] int GetCurrentDesktop(IntPtr hwnd,
                [MarshalAs(UnmanagedType.Interface)] out IVirtualDesktop_21313 desktop);
        }

        [ComImport, Guid("3F07F4BE-B107-441A-AF0F-39D82529072C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktop_Win11
        {
            [PreserveSig] int IsViewVisible([MarshalAs(UnmanagedType.Interface)] IApplicationView view, out uint visible);
            [PreserveSig] int GetID(out Guid id);
        }

        [ComImport, Guid("A3175F2D-239C-4BD2-8AA0-EEBA8B0B138E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktopManagerInternal_22621
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int MoveViewToDesktop([MarshalAs(UnmanagedType.Interface)] IApplicationView view,
                [MarshalAs(UnmanagedType.Interface)] IVirtualDesktop_Win11 desktop);
            [PreserveSig] int CanViewMoveDesktops([MarshalAs(UnmanagedType.Interface)] IApplicationView view, out uint canMove);
            [PreserveSig] int GetCurrentDesktop([MarshalAs(UnmanagedType.Interface)] out IVirtualDesktop_Win11 desktop);
        }

        [ComImport, Guid("4970BA3D-FD4E-4647-BEA3-D89076EF4B9C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktopManagerInternal_22631
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int MoveViewToDesktop([MarshalAs(UnmanagedType.Interface)] IApplicationView view,
                [MarshalAs(UnmanagedType.Interface)] IVirtualDesktop_Win11 desktop);
            [PreserveSig] int CanViewMoveDesktops([MarshalAs(UnmanagedType.Interface)] IApplicationView view, out uint canMove);
            [PreserveSig] int GetCurrentDesktop([MarshalAs(UnmanagedType.Interface)] out IVirtualDesktop_Win11 desktop);
        }

        [ComImport, Guid("53F5CA0B-158F-4124-900C-057158060B27"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktopManagerInternal_26100
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int MoveViewToDesktop([MarshalAs(UnmanagedType.Interface)] IApplicationView view,
                [MarshalAs(UnmanagedType.Interface)] IVirtualDesktop_Win11 desktop);
            [PreserveSig] int CanViewMoveDesktops([MarshalAs(UnmanagedType.Interface)] IApplicationView view, out uint canMove);
            [PreserveSig] int GetCurrentDesktop([MarshalAs(UnmanagedType.Interface)] out IVirtualDesktop_Win11 desktop);
        }

        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(ref Guid rclsid, IntPtr pUnkOuter, uint dwClsContext,
            ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);

        internal sealed class PinResult
        {
            public bool Ok;
            public bool Pinned;
            public string Detail;
        }

        internal sealed class DesktopStatus
        {
            public bool Ok;
            public bool OnCurrent = true;
            public Guid DesktopId;
            public string Detail;
        }

        private static object GetShellService(Guid serviceClsid, Guid iid, out int hr)
        {
            Guid shellClsid = CLSID_ImmersiveShell;
            Guid spIid = IID_IServiceProvider;
            object spObj;
            hr = CoCreateInstance(ref shellClsid, IntPtr.Zero, CLSCTX_LOCAL_SERVER, ref spIid, out spObj);
            if (hr != 0 || spObj == null) return null;
            try
            {
                IServiceProvider sp = (IServiceProvider)spObj;
                object svc;
                hr = sp.QueryService(ref serviceClsid, ref iid, out svc);
                return hr == 0 ? svc : null;
            }
            finally
            {
                Release(spObj);
            }
        }

        private static void Release(object obj)
        {
            if (obj == null) return;
            try
            {
                if (Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
            }
            catch { }
        }

        /// <summary>把窗口固定到所有虚拟桌面；可重复调用，已固定时直接返回。</summary>
        public static PinResult EnsurePinned(IntPtr hwnd)
        {
            PinResult result = new PinResult();
            if (hwnd == IntPtr.Zero) { result.Detail = "pin: hwnd=0"; return result; }
            int hr;
            object pinnedObj = null;
            object viewsObj = null;
            object viewObj = null;
            try
            {
                pinnedObj = GetShellService(CLSID_VirtualDesktopPinnedApps, IID_IVirtualDesktopPinnedApps, out hr);
                if (pinnedObj == null)
                {
                    result.Detail = "pin: PinnedApps unavailable hr=0x" + hr.ToString("X");
                    return result;
                }
                viewsObj = GetShellService(IID_IApplicationViewCollection, IID_IApplicationViewCollection, out hr);
                if (viewsObj == null)
                {
                    result.Detail = "pin: ViewCollection unavailable hr=0x" + hr.ToString("X");
                    return result;
                }

                IApplicationViewCollection views = (IApplicationViewCollection)viewsObj;
                IApplicationView view;
                hr = views.GetViewForHwnd(hwnd, out view);
                if (hr != 0 || view == null)
                {
                    result.Detail = "pin: GetViewForHwnd hr=0x" + hr.ToString("X");
                    return result;
                }
                viewObj = view;

                IVirtualDesktopPinnedApps pinned = (IVirtualDesktopPinnedApps)pinnedObj;
                bool isPinned;
                int qhr = pinned.IsViewPinned(view, out isPinned);
                int pinHr = -1;
                if (qhr == 0 && !isPinned)
                    pinHr = pinned.PinView(view);
                bool nowPinned = false;
                int qhr2 = pinned.IsViewPinned(view, out nowPinned);

                result.Pinned = qhr2 == 0 && nowPinned;
                result.Ok = result.Pinned;
                result.Detail = "pin: view=1 queryHr=0x" + qhr.ToString("X") +
                    " wasPinned=" + (isPinned ? 1 : 0) +
                    " pinHr=0x" + pinHr.ToString("X") +
                    " isPinned=" + (nowPinned ? 1 : 0) +
                    " queryHr2=0x" + qhr2.ToString("X");
                return result;
            }
            catch (Exception ex)
            {
                result.Detail = "pin: EX " + ex.GetType().Name + ": " + ex.Message;
                return result;
            }
            finally
            {
                Release(viewObj);
                Release(viewsObj);
                Release(pinnedObj);
            }
        }

        /// <summary>用公共 IVirtualDesktopManager 查询窗口是否在当前虚拟桌面。</summary>
        public static DesktopStatus GetStatus(IntPtr hwnd)
        {
            DesktopStatus status = new DesktopStatus();
            if (hwnd == IntPtr.Zero) { status.Detail = "vdm: hwnd=0"; return status; }
            IVirtualDesktopManager vdm = null;
            try
            {
                vdm = (IVirtualDesktopManager)new VirtualDesktopManager();
                bool onCurrent;
                int hr = vdm.IsWindowOnCurrentVirtualDesktop(hwnd, out onCurrent);
                if (hr != 0)
                {
                    status.Detail = "vdm: IsWindowOnCurrentVirtualDesktop hr=0x" + hr.ToString("X");
                    return status;
                }
                Guid id = Guid.Empty;
                int ghr = vdm.GetWindowDesktopId(hwnd, out id);
                status.Ok = true;
                status.OnCurrent = onCurrent;
                status.DesktopId = id;
                status.Detail = "vdm: onCurrent=" + (onCurrent ? 1 : 0) +
                    " getHr=0x" + ghr.ToString("X") + " desk=" + id;
                return status;
            }
            catch (Exception ex)
            {
                status.Detail = "vdm: EX " + ex.GetType().Name + ": " + ex.Message;
                return status;
            }
            finally
            {
                Release(vdm);
            }
        }

        /// <summary>
        /// 回退方案：若窗口不在当前虚拟桌面，把它迁移到当前桌面。
        /// 优先用内部 MoveViewToDesktop（Task View 实际使用的接口；在 Windows 10 的提升权限进程中实测
        /// 公共 MoveWindowToDesktop 会返回 E_ACCESSDENIED，所以必须走内部接口），
        /// 失败后再尝试公共接口和前台窗口桌面兜底。返回 true 表示已确认窗口在当前桌面。
        /// </summary>
        public static bool FollowCurrentDesktop(IntPtr hwnd, out string detail)
        {
            detail = "";
            DesktopStatus status = GetStatus(hwnd);
            if (!status.Ok)
            {
                detail = status.Detail;
                return false;
            }
            if (status.OnCurrent)
            {
                detail = status.Detail;
                return true;
            }

            Guid current = Guid.Empty;
            string internalDetail;
            if (TryMoveInternal(hwnd, out current, out internalDetail))
            {
                detail = status.Detail + " internalMove ok current=" + current + " " + internalDetail;
                return true;
            }
            detail = status.Detail + " internalMove fail current=" + current + " " + internalDetail;

            if (current != Guid.Empty)
            {
                string pubDetail;
                if (MoveWithPublic(hwnd, current, out pubDetail))
                {
                    detail += " publicMove ok " + pubDetail;
                    return true;
                }
                detail += " publicMove fail " + pubDetail;
            }

            // 最后兜底：若当前有前台窗口且它在当前桌面，用它的桌面 ID 迁移挂件。
            IntPtr fg = Native.GetForegroundWindow();
            if (fg != IntPtr.Zero && fg != hwnd)
            {
                DesktopStatus fgStatus = GetStatus(fg);
                if (fgStatus.Ok && fgStatus.OnCurrent && fgStatus.DesktopId != Guid.Empty &&
                    fgStatus.DesktopId != current)
                {
                    string pubDetail;
                    if (MoveWithPublic(hwnd, fgStatus.DesktopId, out pubDetail))
                    {
                        detail += " fgPublicMove ok " + pubDetail;
                        return true;
                    }
                    detail += " fgPublicMove fail " + pubDetail;
                }
            }
            return false;
        }

        private static bool MoveWithPublic(IntPtr hwnd, Guid desktopId, out string detail)
        {
            detail = "";
            IVirtualDesktopManager vdm = null;
            try
            {
                vdm = (IVirtualDesktopManager)new VirtualDesktopManager();
                Guid target = desktopId;
                int hr = vdm.MoveWindowToDesktop(hwnd, ref target);
                detail = "hr=0x" + hr.ToString("X");
                return hr == 0;
            }
            catch (Exception ex)
            {
                detail = "EX " + ex.GetType().Name + ": " + ex.Message;
                return false;
            }
            finally { Release(vdm); }
        }

        private static bool TryMoveInternal(IntPtr hwnd, out Guid currentId, out string detail)
        {
            currentId = Guid.Empty;
            detail = "";
            object viewsObj = null;
            object viewObj = null;
            try
            {
                int vhr;
                viewsObj = GetShellService(IID_IApplicationViewCollection, IID_IApplicationViewCollection, out vhr);
                if (viewsObj == null)
                {
                    detail = "viewCollection hr=0x" + vhr.ToString("X");
                    return false;
                }
                IApplicationView view;
                int ghr = ((IApplicationViewCollection)viewsObj).GetViewForHwnd(hwnd, out view);
                if (ghr != 0 || view == null)
                {
                    detail = "GetViewForHwnd hr=0x" + ghr.ToString("X");
                    return false;
                }
                viewObj = view;

                // Windows 11 24H2+ (26100/26300)
                object mgr = GetShellService(CLSID_VirtualDesktopManagerInternal,
                    new Guid("53F5CA0B-158F-4124-900C-057158060B27"), out vhr);
                if (mgr != null)
                {
                    try
                    {
                        IVirtualDesktopManagerInternal_26100 m = (IVirtualDesktopManagerInternal_26100)mgr;
                        IVirtualDesktop_Win11 d;
                        int hr = m.GetCurrentDesktop(out d);
                        if (hr == 0 && d != null)
                        {
                            try
                            {
                                d.GetID(out currentId);
                                int mhr = m.MoveViewToDesktop(view, d);
                                if (mhr == 0) { detail = "26100 move ok"; return true; }
                                detail = "26100 moveHr=0x" + mhr.ToString("X");
                            }
                            finally { Release(d); }
                        }
                        else detail = "26100 getHr=0x" + hr.ToString("X");
                    }
                    catch (Exception ex) { detail = "26100 EX " + ex.GetType().Name; }
                    finally { Release(mgr); }
                }

                // Windows 11 23H2 (22631)
                mgr = GetShellService(CLSID_VirtualDesktopManagerInternal,
                    new Guid("4970BA3D-FD4E-4647-BEA3-D89076EF4B9C"), out vhr);
                if (mgr != null)
                {
                    try
                    {
                        IVirtualDesktopManagerInternal_22631 m = (IVirtualDesktopManagerInternal_22631)mgr;
                        IVirtualDesktop_Win11 d;
                        int hr = m.GetCurrentDesktop(out d);
                        if (hr == 0 && d != null)
                        {
                            try
                            {
                                d.GetID(out currentId);
                                int mhr = m.MoveViewToDesktop(view, d);
                                if (mhr == 0) { detail = "22631 move ok"; return true; }
                                detail = "22631 moveHr=0x" + mhr.ToString("X");
                            }
                            finally { Release(d); }
                        }
                        else detail = "22631 getHr=0x" + hr.ToString("X");
                    }
                    catch (Exception ex) { detail = "22631 EX " + ex.GetType().Name; }
                    finally { Release(mgr); }
                }

                // Windows 11 22H2 (22621)
                mgr = GetShellService(CLSID_VirtualDesktopManagerInternal,
                    new Guid("A3175F2D-239C-4BD2-8AA0-EEBA8B0B138E"), out vhr);
                if (mgr != null)
                {
                    try
                    {
                        IVirtualDesktopManagerInternal_22621 m = (IVirtualDesktopManagerInternal_22621)mgr;
                        IVirtualDesktop_Win11 d;
                        int hr = m.GetCurrentDesktop(out d);
                        if (hr == 0 && d != null)
                        {
                            try
                            {
                                d.GetID(out currentId);
                                int mhr = m.MoveViewToDesktop(view, d);
                                if (mhr == 0) { detail = "22621 move ok"; return true; }
                                detail = "22621 moveHr=0x" + mhr.ToString("X");
                            }
                            finally { Release(d); }
                        }
                        else detail = "22621 getHr=0x" + hr.ToString("X");
                    }
                    catch (Exception ex) { detail = "22621 EX " + ex.GetType().Name; }
                    finally { Release(mgr); }
                }

                // Windows 10 21H2/22H2 (19044-19045) and 22449+ (21313 IID)
                mgr = GetShellService(CLSID_VirtualDesktopManagerInternal,
                    new Guid("B2F925B9-5A0F-4D2E-9F4D-2B1507593C10"), out vhr);
                if (mgr != null)
                {
                    try
                    {
                        IVirtualDesktopManagerInternal_21313 m = (IVirtualDesktopManagerInternal_21313)mgr;
                        IVirtualDesktop_21313 d;
                        int hr = m.GetCurrentDesktop(IntPtr.Zero, out d);
                        if (hr == 0 && d != null)
                        {
                            try
                            {
                                d.GetID(out currentId);
                                int mhr = m.MoveViewToDesktop(view, d);
                                if (mhr == 0) { detail = "21313 move ok"; return true; }
                                detail = "21313 moveHr=0x" + mhr.ToString("X");
                            }
                            finally { Release(d); }
                        }
                        else detail = "21313 getHr=0x" + hr.ToString("X");
                    }
                    catch (Exception ex) { detail = "21313 EX " + ex.GetType().Name; }
                    finally { Release(mgr); }
                }

                // Windows 10 2004 (19041)
                mgr = GetShellService(CLSID_VirtualDesktopManagerInternal,
                    new Guid("094AFE11-44F2-4BA0-976F-29A97E263EE0"), out vhr);
                if (mgr != null)
                {
                    try
                    {
                        IVirtualDesktopManagerInternal_20231 m = (IVirtualDesktopManagerInternal_20231)mgr;
                        IVirtualDesktop_20231 d;
                        int hr = m.GetCurrentDesktop(IntPtr.Zero, out d);
                        if (hr == 0 && d != null)
                        {
                            try
                            {
                                d.GetID(out currentId);
                                int mhr = m.MoveViewToDesktop(view, d);
                                if (mhr == 0) { detail = "20231 move ok"; return true; }
                                detail = "20231 moveHr=0x" + mhr.ToString("X");
                            }
                            finally { Release(d); }
                        }
                        else detail = "20231 getHr=0x" + hr.ToString("X");
                    }
                    catch (Exception ex) { detail = "20231 EX " + ex.GetType().Name; }
                    finally { Release(mgr); }
                }

                // Windows 10 1903/1909 (9000 IID, also accepted by 19045)
                mgr = GetShellService(CLSID_VirtualDesktopManagerInternal,
                    new Guid("F31574D6-B682-4CDC-BD56-1827860ABEC6"), out vhr);
                if (mgr != null)
                {
                    try
                    {
                        IVirtualDesktopManagerInternal_9000 m = (IVirtualDesktopManagerInternal_9000)mgr;
                        IVirtualDesktop_9000 d;
                        int hr = m.GetCurrentDesktop(out d);
                        if (hr == 0 && d != null)
                        {
                            try
                            {
                                d.GetID(out currentId);
                                int mhr = m.MoveViewToDesktop(view, d);
                                if (mhr == 0) { detail = "9000 move ok"; return true; }
                                detail = "9000 moveHr=0x" + mhr.ToString("X");
                            }
                            finally { Release(d); }
                        }
                        else detail = "9000 getHr=0x" + hr.ToString("X");
                    }
                    catch (Exception ex) { detail = "9000 EX " + ex.GetType().Name; }
                    finally { Release(mgr); }
                }
                return false;
            }
            catch (Exception ex)
            {
                detail += " EX " + ex.GetType().Name + ": " + ex.Message;
                return false;
            }
            finally
            {
                Release(viewObj);
                Release(viewsObj);
            }
        }
    }
}
