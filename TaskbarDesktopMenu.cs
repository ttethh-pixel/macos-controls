using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Forms;

namespace MacosControls
{
    internal sealed class TaskbarDesktopMenu : IDisposable
    {
        private readonly DesktopRules rules;
        private readonly Control dispatcher = new Control();
        private readonly MouseHook callback;
        private readonly IntPtr hook;
        private bool captured;
        private IntPtr taskbar;
        private Point buttonDownPoint;
        private ContextMenuStrip menu;

        internal TaskbarDesktopMenu(DesktopRules rules)
        {
            this.rules = rules;
            dispatcher.CreateControl();
            callback = OnMouse;
            hook = SetWindowsHookEx(14, callback, GetModuleHandle(null), 0);
        }

        private IntPtr OnMouse(int code, IntPtr message, IntPtr data)
        {
            int kind = message.ToInt32();
            if (code >= 0)
            {
                if (kind == 0x201 || kind == 0x204 || kind == 0x207 || kind == 0x20B)
                    DismissOnOutsideClick(Cursor.Position);
                if (kind == 0x204 || kind == 0x205)
                {
                    var point = (Point)Marshal.PtrToStructure(data, typeof(Point));
                    if (HandleRightButton(point, kind == 0x204, GetAsyncKeyState(0x12) < 0))
                        return new IntPtr(1);
                }
            }
            return CallNextHookEx(hook, code, message, data);
        }

        internal void DismissOnOutsideClick(Point point)
        {
            var openMenu = menu;
            if (openMenu == null || !openMenu.Visible || openMenu.Bounds.Contains(point))
                return;

            // A menu opened from the taskbar may be visible while another process still has focus.
            dispatcher.BeginInvoke(new Action(() =>
            {
                if (menu == openMenu && openMenu.Visible)
                    openMenu.Close();
            }));
        }

        internal bool HandleRightButton(Point point, bool down, bool alt)
        {
            IntPtr window = TaskbarAt(point);
            if (down)
            {
                taskbar = window;
                buttonDownPoint = point;
                captured = alt && taskbar != IntPtr.Zero;
                return captured;
            }

            bool open = taskbar != IntPtr.Zero && window == taskbar && (captured || alt);
            bool suppress = captured || open;
            taskbar = IntPtr.Zero;
            captured = false;
            if (open)
            {
                Point target = buttonDownPoint;
                Point anchor = Cursor.Position;
                dispatcher.BeginInvoke(new Action(() => Open(window, target, anchor)));
            }
            return suppress;
        }

        internal static IntPtr TaskbarAt(Point point)
        {
            IntPtr hit = WindowFromPhysicalPoint(point);
            IntPtr root = GetAncestor(hit, 2);
            string className = Native.ClassName(root == IntPtr.Zero ? hit : root);
            if (className == "Shell_TrayWnd" || className == "Shell_SecondaryTrayWnd")
                return root == IntPtr.Zero ? hit : root;

            // Physical hit-testing can miss the taskbar's XAML surface. Compare physical bounds instead.
            IntPtr previousDpi = SetThreadDpiAwarenessContext(new IntPtr(-4));
            try
            {
                foreach (string taskbarClass in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
                {
                    IntPtr window = IntPtr.Zero;
                    while ((window = FindWindowEx(IntPtr.Zero, window, taskbarClass, null)) != IntPtr.Zero)
                    {
                        Rect bounds;
                        if (Native.IsWindowVisible(window) && GetWindowRect(window, out bounds)
                            && point.X >= bounds.Left && point.X < bounds.Right
                            && point.Y >= bounds.Top && point.Y < bounds.Bottom)
                            return window;
                    }
                }
                return IntPtr.Zero;
            }
            finally
            {
                if (previousDpi != IntPtr.Zero)
                    SetThreadDpiAwarenessContext(previousDpi);
            }
        }

        private void Open(IntPtr taskbar, Point point, Point anchor)
        {
            try
            {
                string buttonLabel;
                string path = FindApplication(taskbar, point, out buttonLabel);
                if (path == null)
                {
                    if (buttonLabel != null)
                        rules.OpenSettings(buttonLabel);
                    return;
                }
                using (var bridge = new DesktopBridge())
                {
                    var desktops = bridge.ListDesktops();
                    if (desktops.Count == 0)
                        return;
                    if (menu != null)
                        menu.Dispose();
                    string app = Path.GetFileName(path);
                    // The global outside-click handler owns dismissal, even when the shell retains focus.
                    menu = new ContextMenuStrip { AutoClose = false, AccessibleName = app };
                    menu.KeyDown += (sender, args) =>
                    {
                        if (args.KeyCode == Keys.Escape)
                        {
                            ((ContextMenuStrip)sender).Close();
                            args.Handled = true;
                        }
                    };
                    menu.Items.Add(new ToolStripLabel(app) { Font = SystemFonts.MenuFont });
                    menu.Items.Add(new ToolStripSeparator());
                    var assigned = rules.AssignedDesktop(path);
                    foreach (var desktop in desktops)
                        AddChoice(app, path, desktop.Name, desktop.Id, assigned);
                    menu.Items.Add(new ToolStripSeparator());
                    AddChoice(app, path, "Без привязки", Guid.Empty, assigned);
                    menu.Show(anchor, ToolStripDropDownDirection.AboveRight);
                }
            }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidCastException) { }
            catch (InvalidOperationException) { }
        }

        private void AddChoice(string app, string path, string name, Guid id, Guid assigned)
        {
            var item = new ToolStripMenuItem(name) { Checked = id == assigned,
                AccessibleName = app + " — " + name };
            var owner = menu;
            item.Click += (sender, args) =>
            {
                try
                {
                    rules.SaveRule(path, id);
                    owner.Close();
                }
                catch (Exception error)
                {
                    if (!DesktopRules.IsSettingsError(error))
                        throw;
                    MessageBox.Show("Не удалось сохранить правило. " + error.Message, Program.Name);
                }
            };
            menu.Items.Add(item);
        }

        private static string FindApplication(IntPtr taskbar, Point point, out string buttonLabel)
        {
            buttonLabel = null;
            var root = AutomationElement.FromHandle(taskbar);
            var buttons = root.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            foreach (AutomationElement element in buttons)
            {
                if (element.Current.ClassName != "Taskbar.TaskListButtonAutomationPeer"
                    || !element.Current.BoundingRectangle.Contains(point.X, point.Y))
                    continue;
                buttonLabel = element.Current.Name;
                const string appIdPrefix = "Appid: ";
                string automationId = element.Current.AutomationId;
                string appId = null;
                if (automationId.StartsWith(appIdPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    appId = automationId.Substring(appIdPrefix.Length);
                    if (appId.Equals("Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase))
                        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                    if (appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                        && Path.IsPathRooted(appId) && File.Exists(appId))
                        return appId;
                }
                string label = buttonLabel;
                if (string.IsNullOrWhiteSpace(label))
                    continue;
                label = label.Replace('\u00a0', ' ').Replace('\u202f', ' ').Trim();
                if (label.StartsWith("Приложение ", StringComparison.OrdinalIgnoreCase))
                    label = label.Substring("Приложение ".Length);
                if (label.StartsWith("Application ", StringComparison.OrdinalIgnoreCase))
                    label = label.Substring("Application ".Length);
                var byId = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var byTitle = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var byName = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Native.EnumWindows((window, unused) =>
                {
                    string windowId;
                    string path = DesktopRules.ApplicationPath(window, appId != null, out windowId);
                    if (path == null)
                        return true;
                    if (windowId != null && windowId.Equals(appId, StringComparison.OrdinalIgnoreCase))
                        byId.Add(path);
                    if (MatchesLabel(label, Native.WindowTitle(window)))
                        byTitle.Add(path);
                    if (seen.Add(path) && MatchesApplication(label, path))
                        byName.Add(path);
                    return true;
                }, IntPtr.Zero);
                // The shell identifier takes precedence over labels and window titles.
                var matches = byId.Count != 0 ? byId : byName.Count != 0 ? byName : byTitle;
                if (matches.Count == 1)
                    foreach (string match in matches)
                        return match;
                return null;
            }
            return null;
        }

        private static bool MatchesLabel(string label, string name)
        {
            return !string.IsNullOrWhiteSpace(name)
                && (label.Equals(name, StringComparison.OrdinalIgnoreCase)
                    || label.StartsWith(name + " - ", StringComparison.OrdinalIgnoreCase)
                    || label.StartsWith(name + " —", StringComparison.OrdinalIgnoreCase)
                    || label.StartsWith(name + ", ", StringComparison.OrdinalIgnoreCase));
        }

        private static bool MatchesApplication(string label, string path)
        {
            string file = Path.GetFileNameWithoutExtension(path);
            if (MatchesLabel(label, file))
                return true;
            try
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                return MatchesLabel(label, info.FileDescription) || MatchesLabel(label, info.ProductName);
            }
            catch (IOException) { return false; }
            catch (Win32Exception) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        public void Dispose()
        {
            if (hook != IntPtr.Zero)
                UnhookWindowsHookEx(hook);
            if (menu != null)
                menu.Dispose();
            dispatcher.Dispose();
            GC.KeepAlive(callback);
        }

        private delegate IntPtr MouseHook(int code, IntPtr message, IntPtr data);
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr previous, string className, string title);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out Rect bounds);
        [DllImport("user32.dll")]
        private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")]
        private static extern IntPtr SetWindowsHookEx(int id, MouseHook handler, IntPtr module, uint thread);
        [DllImport("user32.dll")]
        private static extern bool UnhookWindowsHookEx(IntPtr registration);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr registration, int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPhysicalPoint(Point point);
        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);
    }
}
