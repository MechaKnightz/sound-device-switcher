// AudioToggle - press Ctrl+Win+A to pick the default Windows sound output device.
// Build with build.cmd (uses the C# 5 compiler that ships with Windows).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("AudioToggle")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace AudioToggle
{
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            bool isFirst;
            using (var mutex = new Mutex(true, "AudioToggle.SingleInstance", out isFirst))
            {
                if (!isFirst) return;
                SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Log.Write("Started");
                Application.ThreadException += (s, e) =>
                {
                    Log.Write("Unexpected error: " + e.Exception);
                    using (var dialog = new ThreadExceptionDialog(e.Exception))
                        if (dialog.ShowDialog() == DialogResult.Abort) Application.Exit();
                };
                SystemEvents.DisplaySettingsChanged += delegate { Log.Write("Display settings changed"); };

                using (var popup = new PopupForm())
                using (var tray = new Tray(popup))
                {
                    bool registered = popup.RegisterShortcut();
                    Log.Write(registered ? "Shortcut registered" : "Shortcut is used by another program");
                    if (!registered)
                        MessageBox.Show("Another program is already using Ctrl+Win+A, so the shortcut won't work.\n" +
                            "You can still click the tray icon to switch devices.", "AudioToggle");
                    Application.Run();
                    Log.Write("Exited");
                }
                GC.KeepAlive(mutex);
            }
        }
    }

    // ---------------------------------------------------------------- Audio

    public class AudioDevice
    {
        public string Id;
        public string Name;   // e.g. "Speakers"
        public string Detail; // e.g. "Realtek USB Audio"
        public bool IsDefault;
        public bool IsFavorite;
        public int Order;     // position in the Windows device list

        public string FullName { get { return Detail.Length > 0 ? Name + " (" + Detail + ")" : Name; } }
    }

    public static class Audio
    {
        const int Render = 0;
        const int StateActive = 1;
        public const string UnknownName = "Unknown device";

        public static List<AudioDevice> GetOutputs()
        {
            var result = new List<AudioDevice>();
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            try
            {
                string defaultId = GetDefaultId(1);
                IMMDeviceCollection devices;
                Check(enumerator.EnumAudioEndpoints(Render, StateActive, out devices));
                int count;
                Check(devices.GetCount(out count));
                for (int i = 0; i < count; i++)
                {
                    IMMDevice device;
                    // A device can be unplugged while we enumerate; just skip it.
                    if (devices.Item(i, out device) != 0) continue;
                    string id;
                    if (device.GetId(out id) != 0) continue;

                    string name = GetFriendlyName(device), detail = "";
                    int paren = name.IndexOf(" (", StringComparison.Ordinal);
                    if (paren > 0 && name.EndsWith(")"))
                    {
                        detail = name.Substring(paren + 2, name.Length - paren - 3);
                        name = name.Substring(0, paren);
                    }
                    result.Add(new AudioDevice { Id = id, Name = name, Detail = detail, IsDefault = id == defaultId });
                }
            }
            finally { Marshal.ReleaseComObject(enumerator); }
            return result;
        }

        // role: 0 = console, 1 = multimedia, 2 = communications
        public static string GetDefaultId(int role)
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            try
            {
                IMMDevice device;
                string id;
                if (enumerator.GetDefaultAudioEndpoint(Render, role, out device) != 0) return null;
                return device.GetId(out id) == 0 ? id : null;
            }
            finally { Marshal.ReleaseComObject(enumerator); }
        }

        public static void SetDefault(string id)
        {
            // All three roles, including communications (2), so call apps like Discord follow too.
            for (int role = 0; role <= 2; role++) SetDefault(id, role);
        }

        public static void SetDefault(string id, int role)
        {
            // Undocumented, but it is what the Windows sound panel itself uses.
            var policy = (IPolicyConfig)new PolicyConfigClient();
            try { Check(policy.SetDefaultEndpoint(id, role)); }
            finally { Marshal.ReleaseComObject(policy); }
        }

        static string GetFriendlyName(IMMDevice device)
        {
            IPropertyStore store;
            if (device.OpenPropertyStore(0, out store) != 0) return UnknownName;
            var key = new PropertyKey { FormatId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), PropertyId = 14 };
            PropVariant value;
            if (store.GetValue(ref key, out value) != 0) return UnknownName;
            try
            {
                const ushort VT_LPWSTR = 31;
                return value.Type == VT_LPWSTR ? Marshal.PtrToStringUni(value.Pointer) : UnknownName;
            }
            finally { PropVariantClear(ref value); }
        }

        static void Check(int hresult) { Marshal.ThrowExceptionForHR(hresult); }

        [DllImport("ole32.dll")]
        static extern int PropVariantClear(ref PropVariant value);

        [StructLayout(LayoutKind.Sequential)]
        struct PropertyKey { public Guid FormatId; public int PropertyId; }

        [StructLayout(LayoutKind.Sequential)]
        struct PropVariant
        {
            public ushort Type, Reserved1, Reserved2, Reserved3;
            public IntPtr Pointer, Pointer2;
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            void NotUsed_Activate();
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            void NotUsed_GetCount();
            void NotUsed_GetAt();
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        }

        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        class PolicyConfigClient { }

        // Only SetDefaultEndpoint is called; the rest hold its place in the vtable.
        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            void NotUsed_GetMixFormat();
            void NotUsed_GetDeviceFormat();
            void NotUsed_ResetDeviceFormat();
            void NotUsed_SetDeviceFormat();
            void NotUsed_GetProcessingPeriod();
            void NotUsed_SetProcessingPeriod();
            void NotUsed_GetShareMode();
            void NotUsed_SetShareMode();
            void NotUsed_GetPropertyValue();
            void NotUsed_SetPropertyValue();
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        }
    }

    // ------------------------------------------------------------- Settings

    static class Settings
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AudioToggle");
        static readonly string HiddenFile = Path.Combine(Folder, "hidden-devices.txt");
        static readonly string FavoritesFile = Path.Combine(Folder, "favorite-devices.txt");

        // Both return the IDs of the connected devices that are hidden or favorites.
        public static HashSet<string> LoadHidden(List<AudioDevice> connected) { return Load(HiddenFile, connected); }
        public static HashSet<string> LoadFavorites(List<AudioDevice> connected) { return Load(FavoritesFile, connected); }
        public static void ToggleHidden(AudioDevice device, List<AudioDevice> connected) { Toggle(HiddenFile, device, connected); }
        public static void ToggleFavorite(AudioDevice device, List<AudioDevice> connected) { Toggle(FavoritesFile, device, connected); }

        static HashSet<string> Load(string file, List<AudioDevice> connected)
        {
            var saved = Read(file);
            if (SavedDevice.UpdateNames(saved, connected))
            {
                try { Write(file, saved); }
                catch (Exception ex) { Log.Write("Could not save device names: " + ex.Message); }
            }
            return SavedDevice.Match(saved, connected);
        }

        static void Toggle(string file, AudioDevice device, List<AudioDevice> connected)
        {
            var saved = Read(file);
            SavedDevice.Toggle(saved, device, connected);
            Write(file, saved);
        }

        static List<SavedDevice> Read(string file)
        {
            try { return File.ReadAllLines(file).Where(l => l.Length > 0).Select(SavedDevice.Parse).ToList(); }
            catch (IOException) { return new List<SavedDevice>(); }
        }

        static void Write(string file, List<SavedDevice> saved)
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllLines(file, saved.Select(d => d.ToString()));
        }

        static string RunCommand { get { return "\"" + Application.ExecutablePath + "\""; } }

        public static bool StartWithWindows
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && RunCommand.Equals(key.GetValue("AudioToggle") as string, StringComparison.OrdinalIgnoreCase);
            }
            set
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) key.SetValue("AudioToggle", RunCommand);
                    else key.DeleteValue("AudioToggle", false);
                }
            }
        }
    }

    // Windows can give a device a new ID when it reconnects, for example a monitor that was
    // powered off. The name is saved too, so the device is still recognized when that happens.
    class SavedDevice
    {
        public string Id;
        public string Name; // empty in files from version 1.1 until the device is next seen

        public static SavedDevice Parse(string line)
        {
            var parts = line.Split(new[] { '\t' }, 2);
            return new SavedDevice { Id = parts[0], Name = parts.Length > 1 ? parts[1] : "" };
        }

        public override string ToString() { return Name.Length > 0 ? Id + "\t" + Name : Id; }

        public static bool UpdateNames(List<SavedDevice> saved, List<AudioDevice> connected)
        {
            bool changed = false;
            foreach (var entry in saved)
            {
                var device = connected.Find(d => d.Id == entry.Id);
                if (device == null || device.FullName == Audio.UnknownName || device.FullName == entry.Name) continue;
                entry.Name = device.FullName;
                changed = true;
            }
            return changed;
        }

        // An entry whose ID is gone stands for one connected device of the same name, if any is left.
        public static HashSet<string> Match(List<SavedDevice> saved, List<AudioDevice> connected)
        {
            var ids = new HashSet<string>(saved.Select(e => e.Id).Where(id => connected.Any(d => d.Id == id)));
            foreach (var entry in saved.Where(e => IsMissing(e, connected)))
            {
                var device = connected.Find(d => d.FullName == entry.Name && !ids.Contains(d.Id));
                if (device != null) ids.Add(device.Id);
            }
            return ids;
        }

        public static void Toggle(List<SavedDevice> saved, AudioDevice device, List<AudioDevice> connected)
        {
            // Old IDs of the same device must go too, or they would match it again.
            if (Match(saved, connected).Contains(device.Id))
                saved.RemoveAll(e => e.Id == device.Id || (IsMissing(e, connected) && e.Name == device.FullName));
            else
                saved.Add(new SavedDevice { Id = device.Id, Name = device.FullName == Audio.UnknownName ? "" : device.FullName });
        }

        static bool IsMissing(SavedDevice entry, List<AudioDevice> connected)
        {
            return entry.Name.Length > 0 && !connected.Any(d => d.Id == entry.Id);
        }
    }

    // ------------------------------------------------------------------ Log

    // A small local file for troubleshooting. It starts over when it gets too big.
    static class Log
    {
        const int MaxBytes = 256 * 1024;
        static readonly string LogFile = Path.Combine(Settings.Folder, "log.txt");

        public static void Write(string message)
        {
            try
            {
                Directory.CreateDirectory(Settings.Folder);
                var info = new FileInfo(LogFile);
                if (info.Exists && info.Length > MaxBytes) info.Delete();
                File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine);
            }
            catch (Exception) { } // logging must never break the program
        }
    }

    // ---------------------------------------------------------------- Popup

    // Never takes focus, so it doesn't interrupt games or typing.
    class PopupForm : Form
    {
        const int CloseAfterMs = 5000;
        const int CloseAfterToggleMs = 2000;
        const int SectionGap = 44; // room for the "Other devices" heading

        static readonly Color Back = Color.FromArgb(32, 32, 32);
        static readonly Color Hover = Color.FromArgb(58, 58, 58);
        static readonly Color Accent = Color.FromArgb(76, 194, 255);
        static readonly Color Dim = Color.FromArgb(160, 160, 160);
        static readonly Color Gold = Color.FromArgb(255, 200, 60);
        static readonly Color FavoritesBack = Color.FromArgb(48, 43, 30);
        static readonly Color FavoritesBorder = Color.FromArgb(110, 90, 40);
        static readonly Color FavoritesHover = Color.FromArgb(78, 69, 45);

        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 50 };
        readonly Font titleFont = new Font("Segoe UI", 9f);
        readonly Font nameFont = new Font("Segoe UI Semibold", 11f);
        readonly Font detailFont = new Font("Segoe UI", 9f);
        readonly Font starFont = new Font("Segoe MDL2 Assets", 12f);
        readonly float scale;

        List<AudioDevice> connected = new List<AudioDevice>(); // including hidden ones
        List<AudioDevice> devices = new List<AudioDevice>();
        int selected;
        int favoriteCount; // favorites are always first in the list
        int lastActivity;
        string error;
        Point lastMouse;
        bool isOpen;

        public bool IsOpen { get { return isOpen; } }

        public PopupForm()
        {
            Text = "AudioToggle";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = Back;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            timer.Tick += delegate { OnTick(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                const int WS_EX_TOPMOST = 0x8, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
                const int CS_DROPSHADOW = 0x20000;
                var p = base.CreateParams;
                p.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                p.ClassStyle |= CS_DROPSHADOW;
                return p;
            }
        }

        const int WM_HOTKEY = 0x312;
        const int MOD_CONTROL = 2, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;
        const int ShortcutId = 1;
        static readonly Keys[] NavigationKeys = { Keys.Up, Keys.Down, Keys.Enter, Keys.Escape };

        public bool RegisterShortcut()
        {
            return RegisterHotKey(Handle, ShortcutId, MOD_CONTROL | MOD_WIN | MOD_NOREPEAT, (int)Keys.A);
        }

        // The popup never has focus, so it borrows these keys only while it is open.
        void BorrowNavigationKeys(bool borrow)
        {
            foreach (var key in NavigationKeys)
            {
                UnregisterHotKey(Handle, (int)key);
                if (borrow) RegisterHotKey(Handle, (int)key, 0, (int)key);
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                int id = (int)m.WParam;
                if (id == ShortcutId) OnHotkey();
                else if (isOpen)
                {
                    switch ((Keys)id)
                    {
                        case Keys.Up: MoveSelection(-1); break;
                        case Keys.Down: MoveSelection(1); break;
                        case Keys.Enter: ApplySelection(); break;
                        case Keys.Escape: ClosePopup(); break;
                    }
                }
            }
            base.WndProc(ref m);
        }

        [DllImport("user32.dll")]
        static extern bool RegisterHotKey(IntPtr window, int id, int modifiers, int vk);
        [DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr window, int id);

        int S(int value) { return (int)Math.Round(value * scale); }

        // With favorites: every press switches to the next favorite, and the popup just confirms it.
        // Without: the first press opens the popup, and pressing again switches to the next device.
        public void OnHotkey()
        {
            Log.Write("Shortcut pressed");
            bool wasOpen = isOpen;
            if (!wasOpen) Open();
            if (devices.Count == 0) return;

            var favorites = devices.Where(d => d.IsFavorite).ToList();
            if (favorites.Count == 0)
            {
                if (!wasOpen) return;
                selected = (devices.FindIndex(d => d.IsDefault) + 1) % devices.Count;
                SwitchTo(selected);
                return;
            }

            var next = favorites[(favorites.FindIndex(d => d.IsDefault) + 1) % favorites.Count];
            selected = devices.IndexOf(next);
            if (SwitchTo(selected)) CloseIn(CloseAfterToggleMs);
        }

        public void Open()
        {
            error = null;
            try
            {
                connected = Audio.GetOutputs();
                var hidden = Settings.LoadHidden(connected);
                devices = connected.Where(d => !hidden.Contains(d.Id)).ToList();
                if (devices.Count == 0) devices = connected.ToList();
                var favorites = Settings.LoadFavorites(connected);
                for (int i = 0; i < devices.Count; i++)
                {
                    devices[i].Order = i;
                    devices[i].IsFavorite = favorites.Contains(devices[i].Id);
                }
            }
            catch (Exception ex)
            {
                devices = new List<AudioDevice>();
                error = ex.Message;
                Log.Write("Could not list devices: " + ex);
            }
            Arrange();
            selected = Math.Max(0, devices.FindIndex(d => d.IsDefault));

            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(area.X + (area.Width - Width) / 2, area.Y + (area.Height - Height) / 2);

            lastMouse = Cursor.Position;
            Touch();
            isOpen = true;
            Show();
            BorrowNavigationKeys(true);
            Invalidate();
            timer.Start();
            Log.Write("Popup opened at " + Bounds + " with " + devices.Count + " devices, " + favoriteCount + " favorites");
        }

        // Puts favorites in their own section on top and sizes the window to fit.
        void Arrange()
        {
            devices = devices.OrderByDescending(d => d.IsFavorite).ThenBy(d => d.Order).ToList();
            favoriteCount = devices.Count(d => d.IsFavorite);
            bool twoSections = favoriteCount > 0 && favoriteCount < devices.Count;
            Size = new Size(S(380), S(44) + S(54) * Math.Max(1, devices.Count) + (twoSections ? S(SectionGap) : 0) + S(8));
            using (var path = Rounded(new Rectangle(0, 0, Width, Height), S(10)))
            {
                var old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        public void ClosePopup()
        {
            isOpen = false;
            timer.Stop();
            BorrowNavigationKeys(false);
            Hide();
        }

        public void MoveSelection(int delta)
        {
            if (devices.Count == 0) return;
            selected = (selected + delta + devices.Count) % devices.Count;
            Touch();
            Invalidate();
        }

        public void ApplySelection()
        {
            if (!isOpen || devices.Count == 0) return;
            if (SwitchTo(selected)) CloseIn(500); // brief confirmation
        }

        bool SwitchTo(int index)
        {
            Touch();
            try
            {
                Audio.SetDefault(devices[index].Id);
                for (int i = 0; i < devices.Count; i++) devices[i].IsDefault = i == index;
                error = null;
                Log.Write("Switched to " + devices[index].FullName);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Write("Could not switch to " + devices[index].FullName + ": " + ex);
            }
            Invalidate();
            return error == null;
        }

        void ToggleFavorite(int index)
        {
            Touch();
            try
            {
                Settings.ToggleFavorite(devices[index], connected);
                var device = devices[index];
                device.IsFavorite = !device.IsFavorite;
                Arrange();
                selected = devices.IndexOf(device);
                error = null;
            }
            catch (Exception ex) { error = ex.Message; }
            Invalidate();
        }

        void Touch() { lastActivity = Environment.TickCount; }
        void CloseIn(int ms) { lastActivity = Environment.TickCount - CloseAfterMs + ms; }

        void OnTick()
        {
            bool inside = Bounds.Contains(Cursor.Position);
            if (!inside && (MouseButtons != MouseButtons.None)) ClosePopup();
            else if (Environment.TickCount - lastActivity > CloseAfterMs) ClosePopup();
        }

        Rectangle RowBounds(int index)
        {
            int gap = favoriteCount > 0 && index >= favoriteCount ? S(SectionGap) : 0;
            return new Rectangle(S(8), S(44) + index * S(54) + gap, Width - S(16), S(50));
        }

        Rectangle StarBounds(int index)
        {
            var row = RowBounds(index);
            return new Rectangle(row.Right - S(46), row.Y, S(46), row.Height);
        }

        int RowAt(Point point)
        {
            for (int i = 0; i < devices.Count; i++)
                if (RowBounds(i).Contains(point)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            // Windows sends a move event when the popup appears under a still cursor; ignore it.
            if (Cursor.Position == lastMouse) return;
            lastMouse = Cursor.Position;
            Touch();
            int row = RowAt(e.Location);
            if (row >= 0 && row != selected) { selected = row; Invalidate(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            int row = RowAt(e.Location);
            if (e.Button != MouseButtons.Left || row < 0) return;
            selected = row;
            if (StarBounds(row).Contains(e.Location)) ToggleFavorite(row);
            else ApplySelection();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            const TextFormatFlags flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                                          TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;

            string title = error ?? (devices.Count == 0 ? "No output devices found"
                : favoriteCount > 0 ? "Favorites" : "Sound output");
            TextRenderer.DrawText(g, title, titleFont, new Rectangle(S(18), S(8), Width - S(36), S(30)),
                error != null ? Color.Salmon : favoriteCount > 0 ? Gold : Dim, flags);

            if (favoriteCount > 0)
            {
                var panel = Rectangle.Union(RowBounds(0), RowBounds(favoriteCount - 1));
                using (var path = Rounded(panel, S(6)))
                using (var brush = new SolidBrush(FavoritesBack))
                using (var pen = new Pen(FavoritesBorder)) { g.FillPath(brush, path); g.DrawPath(pen, path); }

                if (favoriteCount < devices.Count)
                    TextRenderer.DrawText(g, "Other devices", titleFont,
                        new Rectangle(S(18), RowBounds(favoriteCount).Y - S(34), Width - S(36), S(30)), Dim, flags);
            }

            for (int i = 0; i < devices.Count; i++)
            {
                var device = devices[i];
                var row = RowBounds(i);
                if (i == selected)
                    using (var path = Rounded(row, S(6)))
                    using (var brush = new SolidBrush(device.IsFavorite ? FavoritesHover : Hover)) g.FillPath(brush, path);
                if (device.IsDefault)
                    using (var path = Rounded(new Rectangle(row.X, row.Y + S(13), S(4), row.Height - S(26)), S(2)))
                    using (var brush = new SolidBrush(Accent)) g.FillPath(brush, path);

                int x = row.X + S(16), width = row.Width - S(16) - S(46);
                TextRenderer.DrawText(g, device.IsFavorite ? "\uE735" : "\uE734", starFont, StarBounds(i),
                    device.IsFavorite ? Gold : Dim, flags | TextFormatFlags.HorizontalCenter);
                bool hasDetail = device.Detail.Length > 0;
                TextRenderer.DrawText(g, device.Name, nameFont,
                    new Rectangle(x, row.Y + S(4), width, hasDetail ? S(24) : row.Height - S(8)),
                    device.IsDefault ? Accent : Color.White, flags);
                if (hasDetail)
                    TextRenderer.DrawText(g, device.Detail, detailFont,
                        new Rectangle(x, row.Y + S(26), width, S(20)), Dim, flags);
            }
        }

        static GraphicsPath Rounded(Rectangle r, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    // ----------------------------------------------------------------- Tray

    class Tray : IDisposable
    {
        readonly NotifyIcon icon = new NotifyIcon();
        readonly ContextMenuStrip menu = new ContextMenuStrip();

        public Tray(PopupForm popup)
        {
            menu.Opening += (s, e) => { Rebuild(); e.Cancel = false; };
            icon.Text = "AudioToggle (Ctrl+Win+A)";
            icon.Icon = CreateIcon();
            icon.ContextMenuStrip = menu;
            icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) popup.Open(); };
            icon.Visible = true;
        }

        void Rebuild()
        {
            menu.Items.Clear();
            menu.Items.Add(new ToolStripMenuItem("Show in popup:") { Enabled = false });
            try
            {
                var connected = Audio.GetOutputs();
                var hidden = Settings.LoadHidden(connected);
                foreach (var output in connected)
                {
                    var device = output;
                    var item = new ToolStripMenuItem(device.FullName.Replace("&", "&&")) { Checked = !hidden.Contains(device.Id) };
                    item.Click += delegate { Settings.ToggleHidden(device, connected); };
                    menu.Items.Add(item);
                }
            }
            catch (Exception ex) { menu.Items.Add(new ToolStripMenuItem(ex.Message) { Enabled = false }); }

            menu.Items.Add(new ToolStripSeparator());
            var startup = new ToolStripMenuItem("Start with Windows") { Checked = Settings.StartWithWindows };
            startup.Click += delegate { Settings.StartWithWindows = !Settings.StartWithWindows; };
            menu.Items.Add(startup);
            menu.Items.Add("Exit", null, delegate { Application.Exit(); });
        }

        static Icon CreateIcon()
        {
            using (var bitmap = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bitmap))
            using (var font = new Font("Segoe MDL2 Assets", 26, GraphicsUnit.Pixel))
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.DrawString("\uE767", font, Brushes.White, new RectangleF(0, 0, 32, 32), format);
                return Icon.FromHandle(bitmap.GetHicon());
            }
        }

        public void Dispose()
        {
            icon.Visible = false;
            icon.Dispose();
            menu.Dispose();
        }
    }
}
