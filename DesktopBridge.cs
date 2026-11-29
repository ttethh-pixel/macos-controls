using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MacosControls
{
    internal sealed class DesktopBridge : IDisposable
    {
        private static readonly Guid ManagerService = new Guid("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");
        private static readonly Guid ShellClass = new Guid("C2F03A33-21F5-47FA-B4BB-156362A2F239");
        private static readonly Guid PublicManagerClass = new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A");

        private ShellServices shell;
        private PrivateDesktopManager manager;
        private ApplicationViews views;
        private PublicDesktopManager windowDesktops;

        internal DesktopBridge()
        {
            try
            {
                shell = (ShellServices)Activator.CreateInstance(Type.GetTypeFromCLSID(ShellClass, true));
                manager = Service<PrivateDesktopManager>(ManagerService);
                views = Service<ApplicationViews>(typeof(ApplicationViews).GUID);
                windowDesktops = (PublicDesktopManager)Activator.CreateInstance(
                    Type.GetTypeFromCLSID(PublicManagerClass, true));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal sealed class Desktop
        {
            internal readonly Guid Id;
            internal readonly string Name;

            internal Desktop(Guid id, string name)
            {
                Id = id;
                Name = name;
            }

            public override string ToString() { return Name; }
        }

        internal List<Desktop> ListDesktops()
        {
            var result = new List<Desktop>();
            ObjectArray array;
            manager.GetDesktops(out array);
            try
            {
                uint count;
                array.GetCount(out count);
                Guid iid = typeof(DesktopCom).GUID;
                for (uint index = 0; index < count; ++index)
                {
                    DesktopCom desktop;
                    array.GetAt(index, ref iid, out desktop);
                    try
                    {
                        Guid id;
                        desktop.GetId(out id);
                        IntPtr name;
                        desktop.GetName(out name);
                        string label;
                        try
                        {
                            uint length;
                            IntPtr buffer = WindowsGetStringRawBuffer(name, out length);
                            label = Marshal.PtrToStringUni(buffer, (int)length);
                        }
                        finally { WindowsDeleteString(name); }
                        result.Add(new Desktop(id, string.IsNullOrEmpty(label)
                            ? "Рабочий стол " + (index + 1) : label));
                    }
                    finally { Release(desktop); }
                }
            }
            finally { Release(array); }
            return result;
        }

        internal Guid CurrentDesktop()
        {
            DesktopCom desktop;
            manager.GetCurrentDesktop(out desktop);
            try
            {
                Guid id;
                desktop.GetId(out id);
                return id;
            }
            finally { Release(desktop); }
        }

        internal Guid WindowDesktop(IntPtr window)
        {
            Guid id;
            windowDesktops.GetWindowDesktopId(window, out id);
            return id;
        }

        internal void PlaceAndFollowNewWindow(IntPtr window, Guid destination)
        {
            Guid source = WindowDesktop(window);
            if (source != destination && !MoveNewWindow(window, source, destination))
                return;
            if (CurrentDesktop() == destination)
                return;

            DesktopCom desktop;
            manager.FindDesktop(ref destination, out desktop);
            if (desktop == null)
                return;
            try
            {
                // Follow only a window that still exists on the assigned desktop.
                if (WindowDesktop(window) == destination)
                    manager.SwitchDesktop(desktop);
            }
            finally { Release(desktop); }
        }

        private bool MoveNewWindow(IntPtr window, Guid source, Guid destination)
        {
            // A window pinned to all desktops does not belong to a single desktop.
            DesktopCom original;
            manager.FindDesktop(ref source, out original);
            if (original == null)
                return false;
            Release(original);
            DesktopCom desktop;
            manager.FindDesktop(ref destination, out desktop);
            if (desktop == null)
                return false;
            try
            {
                IntPtr view;
                views.GetViewForHwnd(window, out view);
                if (view == IntPtr.Zero)
                    return false;
                try
                {
                    int allowed;
                    manager.CanMoveViewBetweenDesktops(view, out allowed);
                    // The user might have moved or closed the window while Explorer resolved the view.
                    if (allowed == 0 || WindowDesktop(window) != source)
                        return false;
                    manager.MoveViewToDesktop(view, desktop);
                    return true;
                }
                finally { Marshal.Release(view); }
            }
            finally { Release(desktop); }
        }

        private T Service<T>(Guid service) where T : class
        {
            Guid iid = typeof(T).GUID;
            IntPtr value;
            shell.QueryService(ref service, ref iid, out value);
            try { return (T)Marshal.GetObjectForIUnknown(value); }
            finally { Marshal.Release(value); }
        }

        private static void Release(object value)
        {
            if (value != null)
                Marshal.ReleaseComObject(value);
        }

        public void Dispose()
        {
            Release(windowDesktops);
            Release(views);
            Release(manager);
            Release(shell);
        }

        [DllImport("combase.dll")]
        private static extern IntPtr WindowsGetStringRawBuffer(IntPtr value, out uint length);

        [DllImport("combase.dll")]
        private static extern int WindowsDeleteString(IntPtr value);

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
            Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
        private interface ShellServices
        {
            void QueryService(ref Guid service, ref Guid iid, out IntPtr result);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
            Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
        private interface PublicDesktopManager
        {
            void IsWindowOnCurrentVirtualDesktop(IntPtr window, [MarshalAs(UnmanagedType.Bool)] out bool current);
            void GetWindowDesktopId(IntPtr window, out Guid id);
        }

        // Private Explorer interfaces. Slot order cross-checked against:
        // https://github.com/Ciantic/VirtualDesktopAccessor/blob/rust/src/interfaces.rs
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
            Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5")]
        private interface ApplicationViews
        {
            void GetViews();
            void GetViewsByZOrder();
            void GetViewsByAppUserModelId();
            void GetViewForHwnd(IntPtr window, out IntPtr view);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
            Guid("53F5CA0B-158F-4124-900C-057158060B27")]
        private interface PrivateDesktopManager
        {
            void GetCount();
            void MoveViewToDesktop(IntPtr view, DesktopCom desktop);
            void CanMoveViewBetweenDesktops(IntPtr view, out int allowed);
            void GetCurrentDesktop(out DesktopCom desktop);
            void GetDesktops(out ObjectArray desktops);
            void GetAdjacentDesktop();
            void SwitchDesktop(DesktopCom desktop);
            void SwitchDesktopAndMoveForegroundView();
            void CreateDesktop();
            void MoveDesktop();
            void RemoveDesktop();
            void FindDesktop(ref Guid id, out DesktopCom desktop);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
            Guid("3F07F4BE-B107-441A-AF0F-39D82529072C")]
        private interface DesktopCom
        {
            void IsViewVisible();
            void GetId(out Guid id);
            void GetName(out IntPtr name);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
            Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9")]
        private interface ObjectArray
        {
            void GetCount(out uint count);
            void GetAt(uint index, ref Guid iid, out DesktopCom desktop);
        }
    }
}
