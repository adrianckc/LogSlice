//! Local, bounded single-source text inspection. Output coordinates always refer to raw source bytes.
use memchr::{memchr, memmem};
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};
use std::{
    collections::VecDeque,
    fs::{File, Metadata, OpenOptions},
    io::{self, BufRead, BufReader, Read, Write},
    path::Path,
};

pub const LINE_CAP: usize = 1 << 20;
pub const RANGE_CAP: usize = 256 << 10;
pub const BUFFER: usize = 128 << 10;
const RECEIPT_CAP: usize = 2 << 20;
pub type R<T> = Result<T, String>;
fn ioe(e: io::Error) -> String {
    format!("I/O: {e}")
}
fn open_regular(path: &Path) -> R<(File, Metadata)> {
    // Check before open so a FIFO or device isn't read as an ordinary log.
    if !std::fs::metadata(path).map_err(ioe)?.is_file() {
        return Err("expected a regular file".into());
    }
    let mut options = OpenOptions::new();
    options.read(true);
    // Windows: permit other readers, but not concurrent write/delete opens while scanning.
    #[cfg(windows)]
    {
        use std::os::windows::fs::OpenOptionsExt;
        options.share_mode(1);
    }
    let file = options.open(path).map_err(ioe)?;
    let meta = file.metadata().map_err(ioe)?;
    if !meta.is_file() {
        return Err("expected a regular file".into());
    }
    Ok((file, meta))
}
fn unchanged(path: &Path, file: &File, before: &Metadata) -> R<()> {
    for after in [
        file.metadata().map_err(ioe)?,
        std::fs::metadata(path).map_err(ioe)?,
    ] {
        #[cfg(unix)]
        {
            use std::os::unix::fs::MetadataExt;
            if after.dev() != before.dev()
                || after.ino() != before.ino()
                || (after.ctime(), after.ctime_nsec()) != (before.ctime(), before.ctime_nsec())
            {
                return Err("source changed during read; retry on a stable copy".into());
            }
        }
        if after.len() != before.len()
            || after.modified().map_err(ioe)? != before.modified().map_err(ioe)?
        {
            return Err("source changed during read; retry on a stable copy".into());
        }
    }
    Ok(())
}
struct Lines {
    rd: BufReader<File>,
    row: Vec<u8>,
    line: u64,
    end: u64,
}
impl Lines {
    fn new(f: File) -> Self {
        Self {
            rd: BufReader::with_capacity(BUFFER, f),
            row: Vec::new(),
            line: 0,
            end: 0,
        }
    }
    fn next(&mut self) -> R<bool> {
        self.row.clear();
        loop {
            let buf = self.rd.fill_buf().map_err(ioe)?;
            if buf.is_empty() {
                if self.row.is_empty() {
                    return Ok(false);
                } else {
                    break;
                }
            }
            let lf = memchr(b'\n', buf);
            let take = lf.map_or(buf.len(), |n| n + 1);
            if take > LINE_CAP - self.row.len() {
                return Err(format!(
                    "line {} exceeds 1 MiB raw limit at byte {}; no result",
                    self.line + 1,
                    self.end
                ));
            }
            self.row.extend_from_slice(&buf[..take]);
            self.rd.consume(take);
            if lf.is_some() {
                break;
            }
        }
        self.line += 1;
        self.end += self.row.len() as u64;
        if self.line == 1
            && (self.row.starts_with(&[255, 254]) || self.row.starts_with(&[254, 255]))
        {
            return Err("UTF-16/32 is not supported; convert a copy to UTF-8 (offsets will then identify the copy)".into());
        }
        if memchr(0, &self.row).is_some() {
            return Err(format!(
                "NUL/binary or unsupported encoding at line {}",
                self.line
            ));
        }
        std::str::from_utf8(&self.row).map_err(|e| {
            format!(
                "invalid UTF-8 at byte {}",
                self.start() + e.valid_up_to() as u64
            )
        })?;
        Ok(true)
    }
    fn start(&self) -> u64 {
        self.end - self.row.len() as u64
    }
    fn content(&self) -> &str {
        let s = std::str::from_utf8(&self.row).expect("validated UTF-8");
        let s = if self.line == 1 {
            s.strip_prefix('\u{feff}').unwrap_or(s)
        } else {
            s
        };
        if let Some(l) = s.strip_suffix('\n') {
            l.strip_suffix('\r').unwrap_or(l)
        } else {
            s
        }
    }
}
#[derive(Clone, Debug, Serialize)]
pub struct Row {
    pub line: u64,
    pub byte_start: u64,
    pub byte_end: u64,
    pub matched: bool,
    pub preview: String,
    pub preview_clipped: bool,
}
fn row(s: &Lines, matched: bool) -> Row {
    let mut chars = s.content().chars();
    let preview = chars.by_ref().take(240).collect();
    Row {
        line: s.line,
        byte_start: s.start(),
        byte_end: s.end,
        matched,
        preview,
        preview_clipped: chars.next().is_some(),
    }
}
#[derive(Serialize)]
pub struct Search {
    pub matched_lines: u64,
    pub match_limit_reached: bool,
    pub lines_scanned: u64,
    pub bytes_scanned: u64,
    pub source_bytes: u64,
    pub scan_complete: bool,
    pub rows: Vec<Row>,
}
pub fn search(path: &Path, q: &str, limit: u64, context: usize) -> R<Search> {
    if q.is_empty() || q.len() > 4096 || q.contains(['\n', '\r', '\0']) {
        return Err("literal must be 1..4096 bytes without NUL, CR or LF".into());
    }
    if !(1..=100).contains(&limit) || context > 5 {
        return Err("limit must be 1..100; context must be 0..5".into());
    }
    let (file, meta) = open_regular(path)?;
    let mut s = Lines::new(file);
    let needle = memmem::Finder::new(q.as_bytes());
    let mut matched = 0u64;
    let mut rows = Vec::new();
    let mut prev: VecDeque<Row> = VecDeque::new();
    let mut last_out = 0;
    let mut through = 0;
    while s.next()? {
        let hit = matched < limit && needle.find(s.content().as_bytes()).is_some();
        if hit {
            matched += 1;
            through = s.line + context as u64;
            for v in prev.drain(..) {
                if v.line > last_out {
                    last_out = v.line;
                    rows.push(v)
                }
            }
        }
        if hit || s.line <= through {
            rows.push(row(&s, hit));
            last_out = s.line;
        } else if context > 0 {
            if prev.len() == context {
                prev.pop_front();
            }
            prev.push_back(row(&s, false));
        }
        if matched == limit && s.line >= through {
            break;
        }
    }
    unchanged(path, s.rd.get_ref(), &meta)?;
    Ok(Search {
        matched_lines: matched,
        match_limit_reached: matched >= limit,
        lines_scanned: s.line,
        bytes_scanned: s.end,
        source_bytes: meta.len(),
        scan_complete: s.end == meta.len(),
        rows,
    })
}
#[derive(Debug, PartialEq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Receipt {
    pub schema: String,
    pub source_bytes: u64,
    pub source_sha256: String,
    pub first_line: u64,
    pub last_line: u64,
    pub byte_start: u64,
    pub byte_end: u64,
    pub range_sha256: String,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub selected_utf8: Option<String>,
}
#[derive(Serialize)]
pub struct View {
    pub first_line: u64,
    pub last_line: u64,
    pub byte_start: u64,
    pub byte_end: u64,
    pub range_sha256: String,
    pub rows: Vec<Row>,
}
fn valid_bounds(a: u64, b: u64) -> R<()> {
    if a == 0 || b < a || b - a >= 128 {
        Err("select 1..128 lines, using one-based inclusive line numbers".into())
    } else {
        Ok(())
    }
}
fn hex(h: &[u8]) -> String {
    h.iter().map(|x| format!("{x:02x}")).collect()
}
fn is_digest(s: &str) -> bool {
    s.len() == 64
        && s.bytes()
            .all(|b| b.is_ascii_digit() || (b'a'..=b'f').contains(&b))
}
fn inspect(
    path: &Path,
    a: u64,
    b: u64,
    full: bool,
    include_text: bool,
) -> R<(View, Option<Receipt>)> {
    valid_bounds(a, b)?;
    let (f, m) = open_regular(path)?;
    let mut s = Lines::new(f);
    let mut whole = Sha256::new();
    let mut range = Sha256::new();
    let mut selected = Vec::new();
    let mut start = 0;
    let mut rows = Vec::new();
    while s.line < b && s.next()? {
        if full {
            whole.update(&s.row)
        }
        if s.line >= a {
            if s.line == a {
                start = s.start()
            }
            if s.end - start > RANGE_CAP as u64 {
                return Err("range exceeds 256 KiB; select fewer lines".into());
            }
            range.update(&s.row);
            if include_text {
                if s.content().chars().nth(240).is_some() {
                    return Err("text export refused: at least one line exceeds the 240-character preview; export a digest-only receipt instead".into());
                }
                selected.extend_from_slice(&s.row)
            }
            if !full {
                rows.push(row(&s, false))
            }
        }
    }
    if s.line != b {
        return Err(format!(
            "requested line {b} is past end of file ({} lines)",
            s.line
        ));
    }
    let range_hash = hex(&range.finalize());
    let r = if full {
        let mut total = s.end;
        loop {
            let buf = s.rd.fill_buf().map_err(ioe)?;
            if buf.is_empty() {
                break;
            }
            let n = buf.len();
            whole.update(buf);
            total += n as u64;
            s.rd.consume(n);
        }
        if total != m.len() {
            return Err("source length changed".into());
        }
        Some(Receipt {
            schema: "logslice.receipt.v1".into(),
            source_bytes: total,
            source_sha256: hex(&whole.finalize()),
            first_line: a,
            last_line: b,
            byte_start: start,
            byte_end: s.end,
            range_sha256: range_hash.clone(),
            selected_utf8: if include_text {
                Some(String::from_utf8(selected).map_err(|_| "invalid UTF-8")?)
            } else {
                None
            },
        })
    } else {
        None
    };
    unchanged(path, s.rd.get_ref(), &m)?;
    Ok((
        View {
            first_line: a,
            last_line: b,
            byte_start: start,
            byte_end: s.end,
            range_sha256: range_hash,
            rows,
        },
        r,
    ))
}
pub fn view(path: &Path, a: u64, b: u64) -> R<View> {
    Ok(inspect(path, a, b, false, false)?.0)
}
pub fn export(path: &Path, a: u64, b: u64, expected: &str, dest: &Path, txt: bool) -> R<Receipt> {
    if !is_digest(expected) {
        return Err("expected a lowercase 64-digit range_sha256 from view".into());
    }
    let receipt = inspect(path, a, b, true, txt)?.1.expect("full receipt");
    if expected != receipt.range_sha256 {
        return Err("selected bytes differ from preview; re-run view. Nothing written.".into());
    }
    let mut bytes = serde_json::to_vec_pretty(&receipt).map_err(|e| e.to_string())?;
    bytes.push(b'\n');
    #[cfg(windows)]
    if dest
        .components()
        .any(|c| matches!(c, std::path::Component::Normal(n) if n.to_string_lossy().contains(':')))
    {
        return Err("alternate data stream destinations are not supported".into());
    }
    let mut out = OpenOptions::new();
    out.write(true).create_new(true);
    #[cfg(unix)]
    {
        use std::os::unix::fs::OpenOptionsExt;
        out.mode(0o600);
    }
    let mut out = out.open(dest).map_err(ioe)?;
    out.write_all(&bytes)
        .and_then(|_| out.sync_all())
        .map_err(|e| format!("output may be incomplete: {e}"))?;
    Ok(receipt)
}
pub fn verify(path: &Path, receipt_path: &Path) -> R<Receipt> {
    let (f, m) = open_regular(receipt_path)?;
    if m.len() > RECEIPT_CAP as u64 {
        return Err("receipt exceeds 2 MiB".into());
    }
    let mut bytes = Vec::new();
    (&f).take(RECEIPT_CAP as u64 + 1)
        .read_to_end(&mut bytes)
        .map_err(ioe)?;
    if bytes.len() > RECEIPT_CAP {
        return Err("receipt exceeds 2 MiB".into());
    }
    unchanged(receipt_path, &f, &m)?;
    let receipt: Receipt =
        serde_json::from_slice(&bytes).map_err(|_| "invalid receipt JSON/schema")?;
    if receipt.schema != "logslice.receipt.v1"
        || !is_digest(&receipt.range_sha256)
        || !is_digest(&receipt.source_sha256)
    {
        return Err("unsupported schema or malformed digest".into());
    }
    let actual = inspect(
        path,
        receipt.first_line,
        receipt.last_line,
        true,
        receipt.selected_utf8.is_some(),
    )?
    .1
    .expect("full receipt");
    if receipt != actual {
        return Err("MISMATCH: source, coordinates, digest or included excerpt differs".into());
    }
    Ok(actual)
}
