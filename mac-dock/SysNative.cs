// Win32 / COM / WinRT calls behind the Windows settings rows in Settings (SysPages.cs).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;

namespace MacDock
{
    static class SysNative
    {
        // ---------- registry ----------

        public static object Reg(string path, string name, RegistryKey root = null)
        {
            try { using (var k = (root ?? Registry.CurrentUser).OpenSubKey(path)) return k == null ? null : k.GetValue(name); }
            catch { return null; }
        }

        public static int Int(string path, string name, int fallback, RegistryKey root = null)
        {
            object v = Reg(path, name, root);
            return v is int ? (int)v : fallback;
        }

        public static bool Write(string path, string name, object value)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(path))
                    k.SetValue(name, value, value is int ? RegistryValueKind.DWord : value is byte[] ? RegistryValueKind.Binary : RegistryValueKind.String);
                return true;
            }
            catch (Exception e) { Program.Log(e); return false; }
        }

        public static bool Run(string exe, string args, int wait = 20000)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false };
                using (var p = Process.Start(psi)) return wait == 0 || (p.WaitForExit(wait) && p.ExitCode == 0);
            }
            catch (Exception e) { Program.Log(e); return false; }
        }

        // ---------- SystemParametersInfo ----------

        [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint action, uint param, IntPtr value, uint flags);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint flags);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint action, uint param, int[] value, uint flags);
        const uint Save = 3; // write the profile and tell every window

        public static int SpiGet(uint action) { int v = 0; return SystemParametersInfo(action, 0, ref v, 0) ? v : -1; }
        public static bool SpiParam(uint action, int v) { return SystemParametersInfo(action, (uint)v, IntPtr.Zero, Save); }
        public static bool SpiValue(uint action, int v) { return SystemParametersInfo(action, 0, (IntPtr)v, Save); }

        public static bool Precision() { var m = new int[3]; return SystemParametersInfo(3, 0, m, 0) && m[2] != 0; }
        public static bool SetPrecision(bool on) { return SystemParametersInfo(4, 0, on ? new[] { 6, 10, 1 } : new[] { 0, 0, 0 }, Save); }

        // STICKYKEYS / FILTERKEYS / SOUNDSENTRY all start with cbSize, dwFlags; bit 0 is "on".
        public static bool AccessOn(uint get, int size)
        {
            IntPtr p = Marshal.AllocHGlobal(size);
            try
            {
                for (int i = 0; i < size; i += 4) Marshal.WriteInt32(p, i, 0);
                Marshal.WriteInt32(p, size);
                return SystemParametersInfo(get, (uint)size, p, 0) && (Marshal.ReadInt32(p, 4) & 1) != 0;
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        public static bool SetAccess(uint get, uint set, int size, bool on)
        {
            IntPtr p = Marshal.AllocHGlobal(size);
            try
            {
                for (int i = 0; i < size; i += 4) Marshal.WriteInt32(p, i, 0);
                Marshal.WriteInt32(p, size);
                if (!SystemParametersInfo(get, (uint)size, p, 0)) return false;
                int f = Marshal.ReadInt32(p, 4);
                Marshal.WriteInt32(p, 4, on ? f | 1 : f & ~1);
                return SystemParametersInfo(set, (uint)size, p, Save);
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        [DllImport("user32.dll")] public static extern bool SwapMouseButton(bool swap);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
        // Opens a Windows overlay that has no API of its own (emoji panel, voice typing, live captions).
        public static void WinChord(bool ctrl, byte vk)
        {
            keybd_event(0x5B, 0, 0, IntPtr.Zero);
            if (ctrl) keybd_event(0x11, 0, 0, IntPtr.Zero);
            keybd_event(vk, 0, 0, IntPtr.Zero); keybd_event(vk, 0, 2, IntPtr.Zero);
            if (ctrl) keybd_event(0x11, 0, 2, IntPtr.Zero);
            keybd_event(0x5B, 0, 2, IntPtr.Zero);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool SetLocaleInfo(uint locale, uint type, string data);
        public static bool SetClock(bool h24)
        {
            bool ok = SetLocaleInfo(0x400, 0x79, h24 ? "HH:mm" : "h:mm tt") && SetLocaleInfo(0x400, 0x1003, h24 ? "HH:mm:ss" : "h:mm:ss tt");
            System.Globalization.CultureInfo.CurrentCulture.ClearCachedData();
            return ok;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBinW(IntPtr hwnd, string root, uint flags);
        public static void EmptyBin() { SHEmptyRecycleBinW(IntPtr.Zero, null, 7); } // the caller has already asked

        // ---------- taskbar auto-hide ----------

        [StructLayout(LayoutKind.Sequential)]
        struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint msg, edge; public int l, t, r, b; public IntPtr lParam; }
        [DllImport("shell32.dll")] static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA d);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string name);

        public static bool TaskbarAutoHide
        {
            get { var d = new APPBARDATA(); d.cbSize = Marshal.SizeOf(d); return ((long)SHAppBarMessage(4, ref d) & 1) != 0; }
            set { var d = new APPBARDATA(); d.cbSize = Marshal.SizeOf(d); d.hWnd = FindWindow("Shell_TrayWnd", null); d.lParam = (IntPtr)(value ? 1 : 2); SHAppBarMessage(10, ref d); }
        }

        // ---------- display modes ----------

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE dm);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string device, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr param);

        static DEVMODE NewMode() { var d = new DEVMODE(); d.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)); return d; }

        public static DEVMODE CurrentMode() { var d = NewMode(); EnumDisplaySettings(null, -1, ref d); return d; }

        public static List<DEVMODE> Modes()
        {
            var list = new List<DEVMODE>();
            var d = NewMode();
            for (int i = 0; EnumDisplaySettings(null, i, ref d); i++) list.Add(d);
            return list;
        }

        public static bool Apply(DEVMODE d)
        {
            d.dmFields = 0x80 | 0x80000 | 0x100000 | 0x400000; // orientation, width, height, frequency
            return ChangeDisplaySettingsEx(null, ref d, IntPtr.Zero, 2, IntPtr.Zero) == 0 && ChangeDisplaySettingsEx(null, ref d, IntPtr.Zero, 1, IntPtr.Zero) == 0;
        }

        [DllImport("user32.dll")] static extern int SetDisplayConfig(uint paths, IntPtr p, uint modes, IntPtr m, uint flags);
        public static bool Topology(uint t) { return SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, 0x80 | t) == 0; }

        // ---------- HDR (DisplayConfig advanced colour) ----------

        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, IntPtr p, ref uint modes, IntPtr m, IntPtr topology);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(IntPtr packet);
        [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(IntPtr packet);

        // Runs work(packet) for each active display; the packet header (type, size, adapter, target id) is filled in.
        static void Targets(int type, int size, Action<IntPtr> work)
        {
            uint np, nm;
            if (GetDisplayConfigBufferSizes(2, out np, out nm) != 0) return;
            IntPtr p = Marshal.AllocHGlobal((int)np * 72), m = Marshal.AllocHGlobal((int)nm * 64), h = Marshal.AllocHGlobal(size);
            try
            {
                if (QueryDisplayConfig(2, ref np, p, ref nm, m, IntPtr.Zero) != 0) return;
                for (int i = 0; i < np; i++)
                {
                    for (int b = 0; b < size; b += 4) Marshal.WriteInt32(h, b, 0);
                    Marshal.WriteInt32(h, 0, type); Marshal.WriteInt32(h, 4, size);
                    Marshal.WriteInt64(h, 8, Marshal.ReadInt64(p, i * 72 + 20));
                    Marshal.WriteInt32(h, 16, Marshal.ReadInt32(p, i * 72 + 28));
                    work(h);
                }
            }
            finally { Marshal.FreeHGlobal(p); Marshal.FreeHGlobal(m); Marshal.FreeHGlobal(h); }
        }

        // null: no display supports HDR.
        public static bool? Hdr()
        {
            bool? r = null;
            Targets(9, 32, h => { if (DisplayConfigGetDeviceInfo(h) == 0) { int v = Marshal.ReadInt32(h, 20); if ((v & 1) != 0) r = r == true || (v & 2) != 0; } });
            return r;
        }

        public static bool SetHdr(bool on)
        {
            bool ok = false;
            Targets(10, 24, h => { Marshal.WriteInt32(h, 20, on ? 1 : 0); ok |= DisplayConfigSetDeviceInfo(h) == 0; });
            return ok;
        }

        // ---------- microphone (default recording device) ----------

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnum
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out ICol devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDev device);
        }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICol { [PreserveSig] int GetCount(out int n); [PreserveSig] int Item(int i, out IDev d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDev
        {
            [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            [PreserveSig] int OpenPropertyStore(int access, out IStore store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }
        [StructLayout(LayoutKind.Sequential)] struct KEY { public Guid fmtid; public int pid; }
        [StructLayout(LayoutKind.Sequential)] struct VARIANT { public ushort vt, r1, r2, r3; public IntPtr p1, p2; }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IStore { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetAt(int i, out KEY k); [PreserveSig] int GetValue(ref KEY k, out VARIANT v); }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVol
        {
            [PreserveSig] int A(IntPtr n); [PreserveSig] int B(IntPtr n); [PreserveSig] int C(out uint n);
            [PreserveSig] int D(float db, ref Guid ctx);
            [PreserveSig] int SetScalar(float level, ref Guid ctx);
            [PreserveSig] int E(out float db);
            [PreserveSig] int GetScalar(out float level);
        }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref VARIANT v);

        public static List<KeyValuePair<string, string>> Inputs(out string defaultId)
        {
            defaultId = null;
            var list = new List<KeyValuePair<string, string>>();
            try
            {
                var en = (IEnum)CoreAudio.NewEnumerator();
                IDev d; ICol all; int n;
                if (en.GetDefaultAudioEndpoint(1, 0, out d) == 0) d.GetId(out defaultId);
                if (en.EnumAudioEndpoints(1, 1, out all) != 0 || all.GetCount(out n) != 0) return list;
                for (int i = 0; i < n; i++)
                {
                    string id, name = "Microphone";
                    IStore store; VARIANT v;
                    if (all.Item(i, out d) != 0 || d.GetId(out id) != 0) continue;
                    var key = new KEY { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 14 };
                    if (d.OpenPropertyStore(0, out store) == 0 && store.GetValue(ref key, out v) == 0)
                    {
                        if (v.vt == 31) name = Marshal.PtrToStringUni(v.p1);
                        PropVariantClear(ref v);
                    }
                    list.Add(new KeyValuePair<string, string>(id, name));
                }
            }
            catch (Exception e) { Program.Log(e); }
            return list;
        }

        static IVol Mic()
        {
            try
            {
                IDev d; object o; Guid iid = typeof(IVol).GUID;
                if (((IEnum)CoreAudio.NewEnumerator()).GetDefaultAudioEndpoint(1, 0, out d) != 0 || d.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) return null;
                return (IVol)o;
            }
            catch (Exception e) { Program.Log(e); return null; }
        }

        public static float MicLevel { get { var m = Mic(); float f; return m != null && m.GetScalar(out f) == 0 ? f : -1; } }
        public static void SetMicLevel(float f) { var m = Mic(); Guid g = Guid.Empty; if (m != null) m.SetScalar(Math.Max(0, Math.Min(1, f)), ref g); }

        // ---------- saved Wi-Fi networks ----------

        [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(int version, IntPtr reserved, out int negotiated, out IntPtr handle);
        [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern int WlanGetProfileList(IntPtr handle, ref Guid adapter, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)] static extern int WlanDeleteProfile(IntPtr handle, ref Guid adapter, string name, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);

        public static List<KeyValuePair<Guid, string>> SavedWifi()
        {
            var r = new List<KeyValuePair<Guid, string>>();
            IntPtr h; int v;
            if (WlanOpenHandle(2, IntPtr.Zero, out v, out h) != 0) return r;
            try
            {
                IntPtr ifs;
                if (WlanEnumInterfaces(h, IntPtr.Zero, out ifs) != 0) return r;
                for (int i = 0; i < Marshal.ReadInt32(ifs); i++)
                {
                    Guid g = (Guid)Marshal.PtrToStructure(IntPtr.Add(ifs, 8 + i * 532), typeof(Guid));
                    IntPtr list;
                    if (WlanGetProfileList(h, ref g, IntPtr.Zero, out list) != 0) continue;
                    for (int j = 0; j < Marshal.ReadInt32(list); j++) r.Add(new KeyValuePair<Guid, string>(g, Marshal.PtrToStringUni(IntPtr.Add(list, 8 + j * 516))));
                    WlanFreeMemory(list);
                }
                WlanFreeMemory(ifs);
            }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
            return r;
        }

        public static bool ForgetWifi(Guid adapter, string name)
        {
            IntPtr h; int v;
            if (WlanOpenHandle(2, IntPtr.Zero, out v, out h) != 0) return false;
            try { return WlanDeleteProfile(h, ref adapter, name, IntPtr.Zero) == 0; }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
        }

        // ---------- mobile hotspot ----------

        static NetworkOperatorTetheringManager Tether()
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            return profile == null ? null : NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
        }

        public static bool? Hotspot()
        {
            try { var m = Tether(); return m == null ? (bool?)null : m.TetheringOperationalState == TetheringOperationalState.On; }
            catch (Exception e) { Program.Log(e.Message); return null; }
        }

        public static bool SetHotspot(bool on)
        {
            try
            {
                var m = Tether();
                return m != null && WinRt.Wait(on ? m.StartTetheringAsync() : m.StopTetheringAsync()).Status == TetheringOperationStatus.Success;
            }
            catch (Exception e) { Program.Log(e); return false; }
        }

        // ---------- VPN ----------

        public static List<string> VpnNames()
        {
            var r = new List<string>();
            try
            {
                string pbk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Network\Connections\Pbk\rasphone.pbk");
                if (File.Exists(pbk))
                    foreach (string line in File.ReadAllLines(pbk))
                        if (line.StartsWith("[") && line.EndsWith("]")) r.Add(line.Substring(1, line.Length - 2));
            }
            catch (Exception e) { Program.Log(e); }
            return r;
        }

        public static bool VpnUp(string name)
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                if (n.Name == name && n.OperationalStatus == OperationalStatus.Up) return true;
            return false;
        }

        [DllImport("wininet.dll")] static extern bool InternetSetOption(IntPtr h, int option, IntPtr buffer, int length);
        public static void ProxyChanged() { InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0); InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0); }
    }
}
