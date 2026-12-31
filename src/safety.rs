//! File identity and no-replace publication helpers, for a trusted local parent.
use crate::{R, ioe};
use sha2::{Digest, Sha256};
use std::{
    fs::{self, File, Metadata, OpenOptions},
    io::Write,
    path::{Path, PathBuf},
    sync::atomic::{AtomicU64, Ordering},
    time::{SystemTime, UNIX_EPOCH},
};
#[cfg(windows)]
pub fn local_path(path: &Path) -> R<()> {
    use std::{
        os::windows::ffi::OsStrExt,
        path::{Component, Prefix},
    };
    use windows_sys::Win32::Storage::FileSystem::GetDriveTypeW;
    let p = std::path::absolute(path).map_err(ioe)?;
    if p.components()
        .any(|c| matches!(c,Component::Normal(n) if n.to_string_lossy().contains(':')))
    {
        return Err("alternate data streams unsupported".into());
    }
    let letter = match p.components().next() {
        Some(Component::Prefix(pre)) => match pre.kind() {
            Prefix::Disk(d) | Prefix::VerbatimDisk(d) => d,
            _ => return Err("UNC/device paths unsupported; use a stable local file".into()),
        },
        _ => return Err("expected a local absolute file".into()),
    };
    let wide: Vec<u16> = std::ffi::OsString::from(format!("{}:\\", letter as char))
        .encode_wide()
        .chain(Some(0))
        .collect();
    if !matches!(unsafe { GetDriveTypeW(wide.as_ptr()) }, 2 | 3 | 5 | 6) {
        return Err("remote or unknown drive unsupported".into());
    }
    Ok(())
}
#[cfg(not(windows))]
pub fn local_path(_path: &Path) -> R<()> {
    Ok(())
}
fn no_links(path: &Path) -> R<()> {
    local_path(path)?;
    let p = std::path::absolute(path).map_err(ioe)?;
    for a in p.ancestors() {
        if a.as_os_str().is_empty() {
            continue;
        }
        let m = fs::symlink_metadata(a).map_err(ioe)?;
        if m.file_type().is_symlink() {
            return Err("symbolic links unsupported; select the stable file itself".into());
        }
        #[cfg(windows)]
        {
            use std::os::windows::fs::MetadataExt;
            if m.file_attributes() & 0x400 != 0 {
                return Err("reparse point/junction unsupported; use a regular local file".into());
            }
        }
    }
    Ok(())
}
#[cfg(windows)]
fn identity(f: &File) -> R<Vec<u8>> {
    use std::os::windows::io::AsRawHandle;
    use windows_sys::Win32::Storage::FileSystem::{
        BY_HANDLE_FILE_INFORMATION, FILE_TYPE_DISK, GetFileInformationByHandle, GetFileType,
    };
    let handle = f.as_raw_handle() as windows_sys::Win32::Foundation::HANDLE;
    if unsafe { GetFileType(handle) } != FILE_TYPE_DISK {
        return Err("only regular disk files supported".into());
    }
    let mut data: BY_HANDLE_FILE_INFORMATION = unsafe { std::mem::zeroed() };
    if unsafe { GetFileInformationByHandle(handle, &mut data) } == 0 {
        return Err(ioe(std::io::Error::last_os_error()));
    }
    let mut out = Vec::new();
    for n in [
        data.dwVolumeSerialNumber,
        data.nFileIndexHigh,
        data.nFileIndexLow,
    ] {
        out.extend(n.to_le_bytes())
    }
    Ok(out)
}
#[cfg(unix)]
fn identity(f: &File) -> R<Vec<u8>> {
    use std::os::unix::fs::MetadataExt;
    let m = f.metadata().map_err(ioe)?;
    Ok([m.dev().to_le_bytes(), m.ino().to_le_bytes()].concat())
}
#[cfg(windows)]
fn validate_handle_path(f: &File) -> R<()> {
    use std::{
        ffi::OsString,
        os::windows::{ffi::OsStringExt, io::AsRawHandle},
    };
    use windows_sys::Win32::Storage::FileSystem::GetFinalPathNameByHandleW;
    let mut buf = vec![0u16; 32768];
    let n = unsafe {
        GetFinalPathNameByHandleW(
            f.as_raw_handle() as _,
            buf.as_mut_ptr(),
            buf.len() as u32,
            0,
        )
    } as usize;
    if n == 0 || n >= buf.len() {
        return Err("could not verify opened file's local path".into());
    }
    local_path(Path::new(&OsString::from_wide(&buf[..n])))
}
#[cfg(windows)]
fn change_stamp(f: &File) -> R<(i64, i64, u32)> {
    use std::os::windows::io::AsRawHandle;
    use windows_sys::Win32::Storage::FileSystem::{
        FILE_BASIC_INFO, FileBasicInfo, GetFileInformationByHandleEx,
    };
    let mut info: FILE_BASIC_INFO = unsafe { std::mem::zeroed() };
    let ok = unsafe {
        GetFileInformationByHandleEx(
            f.as_raw_handle() as _,
            FileBasicInfo,
            (&mut info as *mut FILE_BASIC_INFO).cast(),
            std::mem::size_of::<FILE_BASIC_INFO>() as u32,
        )
    };
    if ok == 0 {
        return Err(ioe(std::io::Error::last_os_error()));
    }
    if info.ChangeTime <= 0 {
        return Err(
            "filesystem did not supply a reliable change timestamp; use a stable local NTFS copy"
                .into(),
        );
    }
    Ok((info.CreationTime, info.ChangeTime, info.FileAttributes))
}
pub fn stamp(f: &File, m: &Metadata) -> R<String> {
    let mut h = Sha256::new();
    h.update(b"logslice-local-file-stamp-2");
    h.update(identity(f)?);
    h.update(m.len().to_le_bytes());
    let mt = m.modified().map_err(ioe)?;
    let (sign, span) = match mt.duration_since(UNIX_EPOCH) {
        Ok(t) => (0u8, t),
        Err(t) => (1u8, t.duration()),
    };
    h.update([sign]);
    h.update(span.as_secs().to_le_bytes());
    h.update(span.subsec_nanos().to_le_bytes());
    #[cfg(windows)]
    {
        let (created, changed, attributes) = change_stamp(f)?;
        h.update(created.to_le_bytes());
        h.update(changed.to_le_bytes());
        h.update(attributes.to_le_bytes());
    }
    #[cfg(unix)]
    {
        use std::os::unix::fs::MetadataExt;
        h.update(m.ctime().to_le_bytes());
        h.update(m.ctime_nsec().to_le_bytes());
    }
    Ok(crate::hex(&h.finalize()))
}
pub fn same_identity(a: &File, b: &File) -> R<bool> {
    Ok(identity(a)? == identity(b)?)
}
pub fn checked_regular(path: &Path) -> R<(File, Metadata)> {
    no_links(path)?;
    if !fs::metadata(path).map_err(ioe)?.is_file() {
        return Err("expected a regular file".into());
    }
    let real = fs::canonicalize(path).map_err(ioe)?;
    no_links(&real)?;
    let mut options = OpenOptions::new();
    options.read(true);
    #[cfg(windows)]
    {
        use std::os::windows::fs::OpenOptionsExt;
        options.share_mode(1);
    }
    #[cfg(unix)]
    {
        use std::os::unix::fs::OpenOptionsExt;
        options.custom_flags(libc::O_NONBLOCK | libc::O_NOFOLLOW);
    }
    let f = options.open(&real).map_err(ioe)?;
    let m = f.metadata().map_err(ioe)?;
    if !m.is_file() {
        return Err("expected a regular file".into());
    }
    identity(&f)?;
    #[cfg(windows)]
    validate_handle_path(&f)?;
    Ok((f, m))
}
pub fn stable(path: &Path, f: &File, before: &Metadata, original_stamp: &str) -> R<()> {
    let after = f.metadata().map_err(ioe)?;
    let (named, m) = checked_regular(path)?;
    if after.len() != before.len()
        || !same_identity(f, &named)?
        || stamp(f, &after)? != original_stamp
        || stamp(&named, &m)? != original_stamp
    {
        return Err("source changed during operation; retry on a stable copy".into());
    }
    Ok(())
}
static ID: AtomicU64 = AtomicU64::new(0);
struct Temp {
    p: PathBuf,
    identity: Vec<u8>,
    owned: bool,
}
impl Drop for Temp {
    fn drop(&mut self) {
        // Under the documented trusted parent boundary, don't unlink a missing
        // or substituted staging path. This is not a defense against a racing
        // adversary with write access to the destination directory.
        if self.owned
            && let Ok((f, _)) = checked_regular(&self.p)
            && identity(&f).is_ok_and(|i| i == self.identity)
        {
            drop(f);
            let _ = fs::remove_file(&self.p);
        }
    }
}
#[cfg(windows)]
fn publish_no_replace(temp: &Path, dest: &Path) -> R<()> {
    use std::os::windows::ffi::OsStrExt;
    use windows_sys::Win32::Storage::FileSystem::{MOVEFILE_WRITE_THROUGH, MoveFileExW};
    let a: Vec<u16> = temp.as_os_str().encode_wide().chain(Some(0)).collect();
    let b: Vec<u16> = dest.as_os_str().encode_wide().chain(Some(0)).collect();
    // No MOVEFILE_REPLACE_EXISTING and no COPY_ALLOWED: same-volume no-replace.
    if unsafe { MoveFileExW(a.as_ptr(), b.as_ptr(), MOVEFILE_WRITE_THROUGH) } == 0 {
        return Err(ioe(std::io::Error::last_os_error()));
    }
    Ok(())
}
#[cfg(unix)]
fn publish_no_replace(temp: &Path, dest: &Path) -> R<()> {
    fs::hard_link(temp, dest).map_err(ioe)
}
/// Stage and sync a complete file, then publish without replacement. No unsafe
/// downgrade to overwriting if the filesystem refuses this operation.
pub fn publish(dest: &Path, bytes: &[u8]) -> R<()> {
    local_path(dest)?;
    let parent = dest
        .parent()
        .filter(|p| !p.as_os_str().is_empty())
        .unwrap_or(Path::new("."));
    no_links(parent)?;
    let parent = fs::canonicalize(parent).map_err(ioe)?;
    no_links(&parent)?;
    let name = dest.file_name().ok_or("missing receipt filename")?;
    let final_path = parent.join(name);
    if fs::symlink_metadata(&final_path).is_ok() {
        return Err("destination already exists; nothing written".into());
    }
    let mut created = None;
    for _ in 0..16 {
        let t = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map_err(|_| "invalid system clock")?
            .as_nanos();
        let temp = parent.join(format!(
            ".logslice-{}-{t}-{}.tmp",
            std::process::id(),
            ID.fetch_add(1, Ordering::Relaxed)
        ));
        let mut opt = OpenOptions::new();
        opt.write(true).create_new(true);
        #[cfg(unix)]
        {
            use std::os::unix::fs::OpenOptionsExt;
            opt.mode(0o600);
        }
        match opt.open(&temp) {
            Ok(file) => {
                let id = identity(&file)?;
                created = Some((
                    Temp {
                        p: temp,
                        identity: id,
                        owned: true,
                    },
                    file,
                ));
                break;
            }
            Err(e) if e.kind() == std::io::ErrorKind::AlreadyExists => continue,
            Err(e) => return Err(ioe(e)),
        }
    }
    let (temp, mut f) = created.ok_or("could not allocate receipt staging file")?;
    f.write_all(bytes).and_then(|_| f.sync_all()).map_err(ioe)?;
    drop(f);
    no_links(&parent)?;
    let (check, _) = checked_regular(&temp.p)?;
    if identity(&check)? != temp.identity {
        return Err("staging identity changed; nothing published".into());
    }
    drop(check);
    publish_no_replace(&temp.p,&final_path).map_err(|e|format!("complete receipt not published (destination exists or no-replace operation failed): {e}"))?;
    // On Windows MoveFileExW consumed the temp path. On Unix Drop unlinks our
    // staging hard link, leaving the new receipt link intact.
    #[cfg(windows)]
    {
        let mut temp = temp;
        temp.owned = false;
    }
    Ok(())
}
