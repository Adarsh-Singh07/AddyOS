// Which graphics chip draws MacDock: Windows' own per-app graphics preference (the same entry that Windows Settings >
// System > Display > Graphics writes). Windows reads it when a program starts, so a change applies after a restart.

using System;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MacDock
{
    static class GpuChoice
    {
        const string Key = @"Software\Microsoft\DirectX\UserGpuPreferences";
        const string Name = "GpuPreference=";

        public static readonly string[] Options = { "Integrated", "High performance", "Let Windows decide" };
        static readonly int[] Values = { 1, 2, 0 };

        public static int Index
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(Key))
                    {
                        string v = k == null ? null : k.GetValue(Application.ExecutablePath) as string;
                        if (v != null)
                            for (int i = 0; i < Values.Length; i++)
                                if (v.Split(';').Contains(Name + Values[i])) return i;
                    }
                }
                catch (Exception ex) { Program.Log(ex); }
                return 2; // no entry: Windows decides
            }
        }

        // Replaces only the GPU part; other graphics options stored for the program are kept.
        public static bool Set(int index)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                {
                    string old = k.GetValue(Application.ExecutablePath) as string ?? "";
                    var parts = old.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith(Name)).ToList();
                    parts.Add(Name + Values[index]);
                    k.SetValue(Application.ExecutablePath, string.Join(";", parts.ToArray()) + ";", RegistryValueKind.String);
                }
                return true;
            }
            catch (Exception ex) { Program.Log(ex); return false; }
        }
    }
}
