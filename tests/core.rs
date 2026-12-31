use logslice::{export, search, verify, view};
use std::{
    fs,
    path::{Path, PathBuf},
    sync::atomic::{AtomicU64, Ordering},
};
static ID: AtomicU64 = AtomicU64::new(0);
struct Case {
    dir: PathBuf,
    path: PathBuf,
}
impl Case {
    fn new(data: &[u8]) -> Case {
        let root = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("target")
            .join("synthetic-tests");
        fs::create_dir_all(&root).unwrap();
        loop {
            let dir = root.join(format!(
                "case-{}-{}",
                std::process::id(),
                ID.fetch_add(1, Ordering::Relaxed)
            ));
            match fs::create_dir(&dir) {
                Ok(()) => {
                    let path = dir.join("example.log");
                    fs::write(&path, data).unwrap();
                    return Case { dir, path };
                }
                Err(e) if e.kind() == std::io::ErrorKind::AlreadyExists => continue,
                Err(e) => panic!("{e}"),
            }
        }
    }
    fn receipt(&self) -> PathBuf {
        self.dir.join("receipt.json")
    }
}
impl Drop for Case {
    fn drop(&mut self) {
        let _ = fs::remove_file(self.receipt());
        let _ = fs::remove_file(&self.path);
        let _ = fs::remove_dir(&self.dir);
    }
}
#[test]
fn empty() {
    let f = Case::new(&[]);
    assert!(search(&f.path, "x", 1, 0).unwrap().scan_complete);
    assert!(view(&f.path, 1, 1).is_err());
}
#[test]
fn blank_lf() {
    let f = Case::new(b"\n\n");
    let v = view(&f.path, 1, 2).unwrap();
    assert_eq!((v.byte_start, v.byte_end), (0, 2));
    assert_eq!(v.rows[1].line, 2);
}
#[test]
fn bom_mixed_endings() {
    let f = Case::new(b"\xef\xbb\xbfabc\r\nx\ny");
    let v = view(&f.path, 1, 1).unwrap();
    assert_eq!(v.rows[0].preview, "abc");
    assert_eq!(v.byte_end, 8);
    let r = search(&f.path, "y", 1, 0).unwrap();
    assert_eq!(r.rows[0].byte_start, 10);
}
#[test]
fn literal_not_regex() {
    let f = Case::new(b"abc\n.xxx\n");
    let r = search(&f.path, ".", 3, 0).unwrap();
    assert_eq!(r.matched_lines, 1);
    assert_eq!(r.rows[0].line, 2);
}
#[test]
fn early_limit() {
    let f = Case::new(b"x\ny\nx\nend\n");
    let r = search(&f.path, "x", 1, 1).unwrap();
    assert!(r.match_limit_reached && !r.scan_complete);
    assert_eq!(r.bytes_scanned, 4);
}
#[test]
fn overlap() {
    let f = Case::new(b"a\nx\nb\nx\na");
    let r = search(&f.path, "x", 4, 1).unwrap();
    assert_eq!(
        r.rows.iter().map(|r| r.line).collect::<Vec<_>>(),
        vec![1, 2, 3, 4, 5]
    );
}
#[test]
fn invalid_utf8() {
    let f = Case::new(b"ok\n\x80");
    let e = search(&f.path, "no", 10, 0).err().unwrap();
    assert!(e.contains("byte 3"));
}
#[test]
fn limits() {
    let f = Case::new(b"x\n");
    assert!(view(&f.path, 0, 1).is_err());
    assert!(view(&f.path, 1, u64::MAX).is_err());
    assert!(search(&f.path, "x", 0, 0).is_err());
}
#[test]
fn no_unreviewed_clipped_text() {
    let f = Case::new(&vec![b'X'; 241]);
    let v = view(&f.path, 1, 1).unwrap();
    assert!(v.rows[0].preview_clipped);
    assert!(export(&f.path, 1, 1, &v.range_sha256, &f.receipt(), true).is_err());
    assert!(!f.receipt().exists());
}
#[test]
fn hash_known_answer() {
    let f = Case::new(b"abc");
    let v = view(&f.path, 1, 1).unwrap();
    assert_eq!(
        v.range_sha256,
        "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"
    );
}
#[test]
fn unrelated_tamper() {
    let f = Case::new(b"one\ntwo\n");
    let v = view(&f.path, 1, 1).unwrap();
    export(&f.path, 1, 1, &v.range_sha256, &f.receipt(), false).unwrap();
    verify(&f.path, &f.receipt()).unwrap();
    fs::write(&f.path, b"one\nsix\n").unwrap();
    assert!(verify(&f.path, &f.receipt()).is_err());
}
#[test]
fn refuse_existing_source() {
    let f = Case::new(b"abc");
    let v = view(&f.path, 1, 1).unwrap();
    assert!(export(&f.path, 1, 1, &v.range_sha256, Path::new(&f.path), false).is_err());
    assert_eq!(fs::read(&f.path).unwrap(), b"abc");
}
#[cfg(windows)]
#[test]
fn no_alternate_stream() {
    let f = Case::new(b"abc");
    let v = view(&f.path, 1, 1).unwrap();
    let p = PathBuf::from(format!("{}:receipt", f.path.display()));
    assert!(export(&f.path, 1, 1, &v.range_sha256, &p, false).is_err());
    assert!(!p.exists());
}
#[cfg(windows)]
#[test]
fn refuse_live_writer() {
    let f = Case::new(b"one\n");
    let held = fs::OpenOptions::new().append(true).open(&f.path).unwrap();
    assert!(view(&f.path, 1, 1).is_err());
    drop(held);
    assert!(view(&f.path, 1, 1).is_ok());
}
