extern crate self as pulse_ui;
pub mod store;
pub use store::save;
#[path = r"..\..\..\src\desk.rs"]
pub mod desk;
#[path = r"..\..\..\src\native.rs"]
pub mod platform;
#[path = r"..\..\..\src\restore.rs"]
pub mod restore;
#[cfg(test)]
#[path = r"..\..\..\src\tests.rs"]
mod tests;

// The classic adapter excludes its own process; also exclude the WinUI host.
pub mod native {
    use std::{
        path::PathBuf,
        sync::atomic::{AtomicU32, Ordering},
    };
    use windows::{
        Win32::{Foundation::CloseHandle, System::Threading::*},
        core::PWSTR,
    };

    static HOST: AtomicU32 = AtomicU32::new(0);
    pub fn exclude(host: u32) {
        HOST.store(host, Ordering::Relaxed);
    }

    pub fn executable(pid: u32) -> Option<PathBuf> {
        if HOST.load(Ordering::Relaxed) == pid {
            return None;
        }
        unsafe {
            let process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid).ok()?;
            let mut buffer = [0u16; 4096];
            let mut size = buffer.len() as u32;
            let result = QueryFullProcessImageNameW(
                process,
                PROCESS_NAME_WIN32,
                PWSTR(buffer.as_mut_ptr()),
                &mut size,
            );
            let _ = CloseHandle(process);
            result
                .ok()
                .map(|_| PathBuf::from(String::from_utf16_lossy(&buffer[..size as usize])))
        }
    }
}
