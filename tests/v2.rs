use logslice::v2::{self, ScanOptions};
use serde_json::Value;
use std::{
    fs,
    path::PathBuf,
    sync::atomic::{AtomicU64, Ordering},
};
static N: AtomicU64 = AtomicU64::new(0);
struct Case {
    dir: PathBuf,
}
impl Case {
    fn new() -> Self {
        let root = PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("target/synthetic-v2-tests");
        fs::create_dir_all(&root).unwrap();
        loop {
            let d = root.join(format!(
                "{}-{}",
                std::process::id(),
                N.fetch_add(1, Ordering::Relaxed)
            ));
            match fs::create_dir(&d) {
                Ok(()) => return Self { dir: d },
                Err(e) if e.kind() == std::io::ErrorKind::AlreadyExists => continue,
                Err(e) => panic!("{e}"),
            }
        }
    }
    fn path(&self, name: &str) -> PathBuf {
        self.dir.join(name)
    }
}
impl Drop for Case {
    fn drop(&mut self) {
        for n in ["source", "receipt"] {
            let _ = fs::remove_file(self.path(n));
        }
        let _ = fs::remove_dir(&self.dir);
    }
}
fn opts() -> ScanOptions {
    ScanOptions {
        skip: 0,
        take: 5,
        context: 0,
        regex: false,
        ignore_case: false,
    }
}
#[test]
fn valid_and_invalid_range_syntax() {
    assert_eq!(v2::parse_selection("1-2,4,7-8").unwrap().len(), 3);
    for pattern in [
        "",
        "0",
        "3-1",
        "1,1",
        "5,3",
        "1-129",
        "1-5,2",
        "18446744073709551615-18446744073709551614",
    ] {
        assert!(v2::parse_selection(pattern).is_err(), "{pattern}")
    }
}
#[test]
fn utf16_search_raw_byte_offsets() {
    let c = Case::new();
    let path = c.path("source");
    let mut b = vec![0xff, 0xfe];
    for w in "a\r\n🪶HIT".encode_utf16() {
        b.extend(w.to_le_bytes())
    }
    fs::write(&path, b).unwrap();
    let mut events = Vec::<Value>::new();
    v2::scan(&path, "HIT", opts(), &mut |v| {
        events.push(v);
        Ok(())
    })
    .unwrap();
    let row = events.iter().find(|x| x["event"] == "row").unwrap();
    assert_eq!(row["row"]["line"], 2);
    assert_eq!(row["row"]["byte_start"], 8);
    assert_eq!(row["row"]["match_byte_start"], 12);
    assert_eq!(row["row"]["match_byte_end"], 18);
}
#[test]
fn malformed_never_complete() {
    let c = Case::new();
    let path = c.path("source");
    let mut seed = 7u32;
    for length in 0..128usize {
        let mut b = Vec::new();
        for _ in 0..length {
            seed ^= seed << 13;
            seed ^= seed >> 17;
            seed ^= seed << 5;
            b.push(seed as u8);
        }
        fs::write(&path, b).unwrap();
        let mut end = false;
        let result = v2::scan(&path, "X", opts(), &mut |v| {
            if v["event"] == "end" {
                end = true
            }
            Ok(())
        });
        assert_eq!(result.is_ok(), end);
    }
}
#[test]
fn seal_rejects_changes_outside_selected_bytes() {
    let c = Case::new();
    let path = c.path("source");
    let out = c.path("receipt");
    fs::write(&path, b"first\nsecond\n").unwrap();
    let range = v2::parse_selection("1").unwrap();
    let v = v2::preview(&path, &range, &mut |_| Ok(())).unwrap();
    fs::write(&path, b"first\nSECOND\n").unwrap();
    assert!(
        v2::seal(
            &path,
            &range,
            &v.preview_token,
            &out,
            false,
            &mut |_| Ok(())
        )
        .is_err()
    );
    assert!(!out.exists());
}
#[test]
fn receipt_preview_selection_limits_and_legacy_nul() {
    let c = Case::new();
    let p = c.path("source");
    fs::write(&p, vec![b'z'; 262145]).unwrap();
    assert!(v2::preview(&p, &v2::parse_selection("1").unwrap(), &mut |_| Ok(())).is_err());
    fs::write(&p, b"abc\0def").unwrap();
    assert!(v2::scan(&p, "abc", opts(), &mut |_| Ok(())).is_err());
}
