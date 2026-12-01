//! TaskGuard.cs: the per-user MacDockGuard task through the Task Scheduler COM API (no schtasks.exe, no temp files).
//! The task name is shared with the installed build, so a task that runs another exe is never replaced or deleted,
//! and --test runs never write at all.
use windows::core::BSTR;
use windows::Win32::System::Com::*;
use windows::Win32::System::TaskScheduler::*;
use windows::Win32::System::Variant::VARIANT;

const NAME: &str = "MacDockGuard";

unsafe fn folder() -> windows::core::Result<ITaskFolder> {
    let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
    let svc: ITaskService = CoCreateInstance(&TaskScheduler, None, CLSCTX_INPROC_SERVER)?;
    let e = VARIANT::default();
    svc.Connect(&e, &e, &e, &e)?;
    svc.GetFolder(&BSTR::from("\\"))
}

/// The task's XML, or None when there is no such task.
pub fn xml() -> Option<String> {
    unsafe { Some(folder().ok()?.GetTask(&BSTR::from(NAME)).ok()?.Xml().ok()?.to_string()) }
}

fn escape(s: &str) -> String {
    s.replace('&', "&amp;").replace('<', "&lt;").replace('>', "&gt;").replace('"', "&quot;").replace('\'', "&apos;")
}

fn exe() -> Option<std::path::PathBuf> {
    std::env::current_exe().ok()
}

/// True when the existing task starts this very exe.
fn ours(x: &str) -> bool {
    let Some(e) = exe() else { return false };
    let want = format!("<command>{}</command>", escape(&e.to_string_lossy())).to_lowercase();
    x.to_lowercase().replace("<command>\"", "<command>").replace("\"</command>", "</command>").contains(&want)
}

/// True when MacDock starts at login through the task.
pub fn login_on() -> bool {
    xml().map(|x| x.contains("<LogonTrigger") && ours(&x)).unwrap_or(false)
}

/// Switches the at-logon task on or off. Err carries the reason shown in the log.
pub fn set_login(on: bool) -> Result<(), String> {
    let old = xml();
    if let Some(x) = old.as_deref() {
        if !ours(x) {
            return Err("MacDockGuard belongs to another MacDock install; left unchanged".into());
        }
    }
    unsafe {
        let f = folder().map_err(|e| e.message())?;
        if !on {
            return match old {
                Some(_) => f.DeleteTask(&BSTR::from(NAME), 0).map_err(|e| e.message()),
                None => Ok(()),
            };
        }
        let e = exe().ok_or("no exe path")?;
        let dir = e.parent().map(|p| p.to_string_lossy().to_string()).unwrap_or_default();
        let user = escape(&format!("{}\\{}", std::env::var("USERDOMAIN").unwrap_or_default(), std::env::var("USERNAME").unwrap_or_default()));
        let x = format!(
            "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\
<Triggers><LogonTrigger><UserId>{user}</UserId></LogonTrigger></Triggers>\
<Principals><Principal id=\"Author\"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\
<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit></Settings>\
<Actions Context=\"Author\"><Exec><Command>{}</Command><WorkingDirectory>{}</WorkingDirectory></Exec></Actions></Task>",
            escape(&e.to_string_lossy()),
            escape(&dir)
        );
        let none = VARIANT::default();
        // 6 = create or update, interactive token
        f.RegisterTask(&BSTR::from(NAME), &BSTR::from(x.as_str()), 6, &none, &none, TASK_LOGON_INTERACTIVE_TOKEN, &none)
            .map(|_| ())
            .map_err(|e| e.message())
    }
}
