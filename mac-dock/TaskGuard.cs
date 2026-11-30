// The per-user MacDockGuard task, through the Task Scheduler COM API: no schtasks.exe child processes, no temp XML files.
using System;
using System.Reflection;

namespace MacDock
{
    static class TaskGuard
    {
        const string Name = "MacDockGuard";

        static object Call(object o, string member, BindingFlags kind, params object[] args)
        {
            return o.GetType().InvokeMember(member, kind, null, o, args);
        }
        static object Invoke(object o, string method, params object[] args) { return Call(o, method, BindingFlags.InvokeMethod, args); }

        static object Folder()
        {
            object service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            Invoke(service, "Connect");
            return Invoke(service, "GetFolder", "\\");
        }

        static bool With(Action<object, object> action)
        {
            try { object f = Folder(); action(f, Invoke(f, "GetTask", Name)); return true; }
            catch (Exception ex) { Program.Log("task " + Name + ": " + (ex.InnerException ?? ex).Message); return false; }
        }

        // The task's XML, or null when there is no such task.
        public static string Xml()
        {
            try { return (string)Call(Invoke(Folder(), "GetTask", Name), "Xml", BindingFlags.GetProperty); }
            catch { return null; }
        }

        public static bool Run() { return With((f, t) => Invoke(t, "Run", new object[] { null })); }
        public static bool Stop() { return With((f, t) => Invoke(t, "Stop", 0)); }
        public static bool Delete() { return With((f, t) => Invoke(f, "DeleteTask", Name, 0)); }
        public static bool Enable(bool on)
        {
            return With((f, t) => { if ((bool)Call(t, "Enabled", BindingFlags.GetProperty) != on) Call(t, "Enabled", BindingFlags.SetProperty, on); });
        }

        // Creates or replaces the task (6) for the signed-in user (interactive token, 3).
        public static bool Register(string xml)
        {
            try { Invoke(Folder(), "RegisterTask", Name, xml, 6, null, null, 3, null); return true; }
            catch (Exception ex) { Program.Log("task register: " + (ex.InnerException ?? ex).Message); return false; }
        }
    }
}
