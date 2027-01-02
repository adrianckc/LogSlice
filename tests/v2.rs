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

fn collect_scan(path: &std::path::Path, query: &str, op: ScanOptions) -> Vec<Value> {
    let mut events = Vec::new();
    v2::scan(path, query, op, &mut |v| {
        if v["event"] != "progress" {
            events.push(v);
        }
        Ok(())
    })
    .unwrap();
    events
}
#[test]
fn session_checkpoint_preserves_context_order_raw_offsets_and_totals() {
    let c = Case::new();
    let path = c.path("source");
    // Force multiple 8MiB checkpoints with matching lines across their boundaries.
    // Both distant and adjacent matches, Unicode/raw offsets, CRLF, EOF without LF.
    for mode in [0, 1, 2, 3] {
        let mut raw = match mode {
            1 => vec![0xef, 0xbb, 0xbf],
            2 => vec![0xff, 0xfe],
            3 => vec![0xfe, 0xff],
            _ => vec![],
        };
        let hits = [
            2usize, 4097, 4098, 8193, 8194, 12289, 16000, 16385, 16400, 20000,
        ];
        for i in 1..=20000 {
            let word = if hits.contains(&i) { "HIT" } else { "..." };
            let mut line = format!("{word} 中 {}", "x".repeat(1014));
            if i != 20000 {
                line.push_str("\r\n");
            }
            match mode {
                2 => {
                    for w in line.encode_utf16() {
                        raw.extend(w.to_le_bytes());
                    }
                }
                3 => {
                    for w in line.encode_utf16() {
                        raw.extend(w.to_be_bytes());
                    }
                }
                _ => raw.extend(line.as_bytes()),
            }
        }
        fs::write(&path, &raw).unwrap();
        let op = ScanOptions {
            take: 2,
            context: 5,
            ..opts()
        };
        let mut first = Vec::new();
        let session = v2::ScanSession::first(&path, "HIT", op, &mut |v| {
            if v["event"] != "progress" {
                first.push(v);
            }
            Ok(())
        })
        .unwrap();
        assert_eq!(first, collect_scan(&path, "HIT", op));
        for skip in [8, 2, 0, 3, 6, 9, 10, 50] {
            let mut actual = Vec::new();
            session
                .page(skip, &mut |v| {
                    actual.push(v);
                    Ok(())
                })
                .unwrap();
            assert_eq!(
                actual,
                collect_scan(&path, "HIT", ScanOptions { skip, ..op })
            );
            let page_hits: Vec<_> = actual
                .iter()
                .filter(|v| v["event"] == "row" && v["row"]["page_hit"] == true)
                .map(|v| v["row"]["line"].as_u64().unwrap() as usize)
                .collect();
            assert_eq!(
                page_hits,
                hits.iter()
                    .skip(skip as usize)
                    .take(2)
                    .copied()
                    .collect::<Vec<_>>()
            );
            assert_eq!(actual.last().unwrap()["total_hits"], hits.len());
        }
    }
}
#[test]
fn session_rejects_source_change_same_length_restored_mtime() {
    let c = Case::new();
    let path = c.path("source");
    fs::write(&path, b"HIT\nabc\nHIT\n").unwrap();
    let mtime = fs::metadata(&path).unwrap().modified().unwrap();
    let idx = v2::ScanSession::first(&path, "HIT", opts(), &mut |_| Ok(())).unwrap();
    std::thread::sleep(std::time::Duration::from_millis(30));
    fs::write(&path, b"abc\nHIT\nHIT\n").unwrap();
    let f = fs::OpenOptions::new().write(true).open(&path).unwrap();
    f.set_times(std::fs::FileTimes::new().set_modified(mtime))
        .unwrap();
    drop(f);
    assert_eq!(fs::metadata(&path).unwrap().modified().unwrap(), mtime);
    let mut received = 0;
    assert!(
        idx.page(0, &mut |_| {
            received += 1;
            Ok(())
        })
        .is_err()
    );
    assert_eq!(received, 0);
}
#[test]
fn session_first_scan_validates_later_malformed_input() {
    let c = Case::new();
    let path = c.path("source");
    let mut buf = b"HIT\n".repeat(500);
    buf.extend(b"later malformed \xff\n");
    fs::write(&path, buf).unwrap();
    let mut end = false;
    assert!(
        v2::ScanSession::first(&path, "HIT", opts(), &mut |v| {
            end |= v["event"] == "end";
            Ok(())
        })
        .is_err()
    );
    assert!(!end);
}
#[test]
fn session_regex_ignore_case_overflow_and_empty_pages() {
    let c = Case::new();
    let path = c.path("source");
    fs::write(&path, "Hit1\nnoise🙂\nHIT2\nhitX\nhit3").unwrap();
    let op = ScanOptions {
        take: 1,
        context: 5,
        regex: true,
        ignore_case: true,
        ..opts()
    };
    let idx = v2::ScanSession::first(&path, "HIT[0-9]", op, &mut |_| Ok(())).unwrap();
    for skip in [0, 2, 1, 3, 99] {
        let mut actual = Vec::new();
        idx.page(skip, &mut |v| {
            actual.push(v);
            Ok(())
        })
        .unwrap();
        assert_eq!(
            actual,
            collect_scan(&path, "HIT[0-9]", ScanOptions { skip, ..op })
        );
    }
    assert!(idx.page(u64::MAX, &mut |_| Ok(())).is_err());
}
