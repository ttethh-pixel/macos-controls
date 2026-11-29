using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Windows.Forms;

namespace MacosControls
{
    internal sealed class DesktopRules : IDisposable
    {
        private const uint Create = 0x8000;
        private const uint Destroy = 0x8001;
        private const uint Show = 0x8002;
        private const int ChildStyle = 0x40000000;
        private const int NoActivateStyle = 0x08000000;
        private readonly HashSet<IntPtr> newWindows = new HashSet<IntPtr>();
        private readonly string rulesPath;
        private readonly WinEvent callback;
        private readonly IntPtr hook;
        private Dictionary<string, Guid> rules;

        internal DesktopRules() : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MacosControls", "desktop-rules.txt")) { }

        internal DesktopRules(string rulesPath)
        {
            this.rulesPath = rulesPath;
            rules = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (string line in File.ReadLines(rulesPath, Encoding.UTF8))
                {
                    int separator = line.IndexOf('\t');
                    Guid desktop;
                    if (separator >= 0 && separator < line.Length - 1
                        && Guid.TryParse(line.Substring(0, separator), out desktop) && desktop != Guid.Empty)
                        rules[line.Substring(separator + 1)] = desktop;
                }
            }
            catch (Exception error)
            {
                if (!IsSettingsError(error))
                    throw;
            }

            callback = OnWindowEvent;
            // WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS, delivered on the tray UI thread.
            hook = SetWinEventHook(Create, Show, IntPtr.Zero, callback, 0, 0, 2);
        }

        internal void OpenSettings(string unresolvedApp = null)
        {
            List<DesktopBridge.Desktop> desktops;
            try
            {
                if (hook == IntPtr.Zero)
                    throw new InvalidOperationException();
                using (var bridge = new DesktopBridge())
                {
                    desktops = bridge.ListDesktops();
                    Guid current = bridge.CurrentDesktop();
                    if (!desktops.Exists(desktop => desktop.Id == current))
                        throw new InvalidOperationException();
                }
            }
            catch (Exception error)
            {
                if (!IsDesktopError(error))
                    throw;
                MessageBox.Show("Windows не предоставила доступ к управлению виртуальными рабочими столами.",
                    Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var paths = new SortedSet<string>(rules.Keys, StringComparer.OrdinalIgnoreCase);
            Native.EnumWindows((window, unused) =>
            {
                string path = ApplicationPath(window);
                if (path != null)
                    paths.Add(path);
                return true;
            }, IntPtr.Zero);

            if (paths.Count == 0)
            {
                MessageBox.Show("Откройте окно приложения и снова выберите этот пункт.", Program.Name);
                return;
            }
            using (var settings = new DesktopRuleSettings(paths, desktops, rules, SaveRule, unresolvedApp))
                settings.ShowDialog();
        }

        internal void SaveRule(string path, Guid desktop)
        {
            var updated = new Dictionary<string, Guid>(rules, StringComparer.OrdinalIgnoreCase);
            if (desktop == Guid.Empty)
                updated.Remove(path);
            else
                updated[path] = desktop;

            Directory.CreateDirectory(Path.GetDirectoryName(rulesPath));
            string temporary = rulesPath + ".tmp";
            using (var writer = new StreamWriter(temporary, false, Encoding.UTF8))
            {
                foreach (var rule in updated)
                    writer.WriteLine(rule.Value.ToString("D") + "\t" + rule.Key);
            }
            if (File.Exists(rulesPath))
                File.Replace(temporary, rulesPath, null);
            else
                File.Move(temporary, rulesPath);
            rules = updated;
        }

        private void OnWindowEvent(IntPtr handle, uint kind, IntPtr window, int objectId,
            int childId, uint thread, uint timestamp)
        {
            if (objectId != 0 || childId != 0 || window == IntPtr.Zero)
                return;
            if (kind == Destroy)
            {
                newWindows.Remove(window);
                return;
            }
            if (kind == Create)
            {
                if (rules.Count != 0 && (Native.GetWindowLong(window, -16) & ChildStyle) == 0)
                    newWindows.Add(window);
                return;
            }

            // Only the first SHOW of a window created while the hook was active can apply a rule.
            if (!newWindows.Remove(window))
                return;
            Guid target;
            string path = ApplicationPath(window);
            if (path == null || !rules.TryGetValue(path, out target))
                return;
            try
            {
                using (var bridge = new DesktopBridge())
                {
                    Guid source = bridge.WindowDesktop(window);
                    if (source != target)
                        bridge.MoveNewWindow(window, source, target);
                }
            }
            catch (Exception error)
            {
                if (!IsDesktopError(error))
                    throw;
                // A desktop may have been deleted or Explorer may still be registering the window.
            }
        }

        internal Guid AssignedDesktop(string path)
        {
            Guid desktop;
            return rules.TryGetValue(path, out desktop) ? desktop : Guid.Empty;
        }

        internal static string ApplicationPath(IntPtr window)
        {
            string appId;
            return ApplicationPath(window, false, out appId);
        }

        internal static string ApplicationPath(IntPtr window, bool readAppId, out string appId)
        {
            appId = null;
            if ((Native.GetWindowLong(window, -16) & ChildStyle) != 0
                || (Native.GetWindowLong(window, -20) & NoActivateStyle) != 0
                || !ApplicationWindows.IsMainWindow(window))
                return null;
            uint processId = Native.ProcessId(window);
            if (processId == 0 || processId == Native.GetCurrentProcessId())
                return null;
            string windowClass = Native.ClassName(window);
            if (windowClass == "ApplicationFrameWindow"
                || (processId == Native.ProcessId(Native.GetShellWindow())
                    && !ApplicationWindows.IsFolderWindow(windowClass)))
                return null;

            IntPtr process = OpenProcess(0x1000, false, processId); // PROCESS_QUERY_LIMITED_INFORMATION
            if (process == IntPtr.Zero)
                return null;
            try
            {
                if (readAppId)
                {
                    uint size = 0;
                    if (GetApplicationUserModelId(process, ref size, null) == 122)
                    {
                        var identifier = new StringBuilder((int)size);
                        if (GetApplicationUserModelId(process, ref size, identifier) == 0)
                            appId = identifier.ToString();
                    }
                }
                var path = new StringBuilder(32768);
                int length = path.Capacity;
                return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString() : null;
            }
            finally { CloseHandle(process); }
        }

        private static bool IsDesktopError(Exception error)
        {
            return error is COMException || error is UnauthorizedAccessException
                || error is InvalidCastException || error is InvalidOperationException;
        }

        internal static bool IsSettingsError(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException || error is SecurityException;
        }

        public void Dispose()
        {
            if (hook != IntPtr.Zero)
                UnhookWinEvent(hook);
            GC.KeepAlive(callback);
        }

        private delegate void WinEvent(IntPtr hook, uint kind, IntPtr window, int objectId,
            int childId, uint thread, uint timestamp);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent callback,
            uint process, uint thread, uint flags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hook);

        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetApplicationUserModelId(IntPtr process, ref uint size, StringBuilder appId);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
    }

    internal sealed class DesktopRuleSettings : Form
    {
        internal DesktopRuleSettings(IEnumerable<string> paths, List<DesktopBridge.Desktop> desktops,
            Dictionary<string, Guid> rules, Action<string, Guid> saveRule, string unresolvedApp = null)
        {
            Text = "Приложения и рабочие столы";
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Font;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(12),
                ColumnCount = 1 };
            var applications = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 580,
                AccessibleName = "Приложение" };
            foreach (string path in paths)
                applications.Items.Add(path);
            var targets = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 580,
                AccessibleName = "Рабочий стол" };
            var save = new Button { Text = "Сохранить", AutoSize = true, Enabled = false };
            var cancel = new Button { Text = "Отмена", AutoSize = true, DialogResult = DialogResult.Cancel };
            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft,
                Dock = DockStyle.Fill, WrapContents = false };
            buttons.Controls.AddRange(new Control[] { cancel, save });
            if (unresolvedApp != null)
                layout.Controls.Add(new Label { AutoSize = true, MaximumSize = new System.Drawing.Size(580, 0),
                    Text = "Не удалось определить приложение по значку «" + unresolvedApp + "». Выберите его из списка." });
            layout.Controls.Add(new Label { Text = "Приложение", AutoSize = true });
            layout.Controls.Add(applications);
            layout.Controls.Add(new Label { Text = "Рабочий стол для новых окон", AutoSize = true });
            layout.Controls.Add(targets);
            layout.Controls.Add(buttons);
            Controls.Add(layout);
            AcceptButton = save;
            CancelButton = cancel;

            targets.SelectedIndexChanged += (sender, args) =>
            {
                var target = targets.SelectedItem as DesktopBridge.Desktop;
                save.Enabled = applications.SelectedItem != null && target != null
                    && (target.Id == Guid.Empty || desktops.Contains(target));
            };
            applications.SelectedIndexChanged += (sender, args) =>
            {
                targets.Items.Clear();
                targets.Enabled = applications.SelectedItem != null;
                if (!targets.Enabled)
                    return;
                Guid assigned;
                rules.TryGetValue((string)applications.SelectedItem, out assigned);
                targets.Items.Add(new DesktopBridge.Desktop(Guid.Empty, "Текущий стол при запуске (без правила)"));
                foreach (var desktop in desktops)
                    targets.Items.Add(desktop);
                int index = desktops.FindIndex(desktop => desktop.Id == assigned) + 1;
                if (index == 0 && assigned != Guid.Empty)
                    index = targets.Items.Add(new DesktopBridge.Desktop(assigned, "Назначенный стол удалён"));
                targets.SelectedIndex = index;
            };
            save.Click += (sender, args) =>
            {
                try
                {
                    saveRule((string)applications.SelectedItem, ((DesktopBridge.Desktop)targets.SelectedItem).Id);
                    Close();
                }
                catch (Exception error)
                {
                    if (!DesktopRules.IsSettingsError(error))
                        throw;
                    MessageBox.Show(this, "Не удалось сохранить правило. " + error.Message, Program.Name,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            if (unresolvedApp == null)
                applications.SelectedIndex = 0;
            else
                targets.Enabled = false;
        }
    }
}
