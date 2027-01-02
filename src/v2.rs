//! Streaming search events and versioned, bounded multi-range receipts.
use crate::safety::{checked_regular, publish, stable, stamp};
use crate::{BUFFER, LINE_CAP, R, RANGE_CAP, hex, ioe, is_digest};
use memchr::{memchr, memmem};
use regex::{Regex, RegexBuilder};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use sha2::{Digest, Sha256};
use std::{
    collections::VecDeque,
    fs::File,
    io::{BufRead, BufReader, Read, Seek, SeekFrom},
    path::{Path, PathBuf},
    time::{Duration, Instant},
};

const MAX_RANGES: usize = 16;
const MAX_LINES: u64 = 128;
const RECEIPT_MAX: usize = 2 * 1024 * 1024;
#[derive(Clone, Copy, Debug, Eq, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "kebab-case")]
pub enum Encoding {
    Utf8,
    Utf8Bom,
    Utf16Le,
    Utf16Be,
}
impl Encoding {
    fn detect(b: &[u8]) -> R<Self> {
        if b.starts_with(&[0xff, 0xfe, 0, 0]) || b.starts_with(&[0, 0, 0xfe, 0xff]) {
            return Err("UTF-32 unsupported".into());
        }
        if b.starts_with(&[0xff, 0xfe]) {
            Ok(Self::Utf16Le)
        } else if b.starts_with(&[0xfe, 0xff]) {
            Ok(Self::Utf16Be)
        } else if b.starts_with(&[0xef, 0xbb, 0xbf]) {
            Ok(Self::Utf8Bom)
        } else {
            Ok(Self::Utf8)
        }
    }
    fn utf16(self) -> bool {
        matches!(self, Self::Utf16Le | Self::Utf16Be)
    }
    fn decode(self, b: &[u8]) -> R<String> {
        if self.utf16() {
            if b.len() % 2 != 0 {
                return Err("truncated UTF-16 code unit".into());
            }
            let words = b.as_chunks::<2>().0.iter().map(|p| {
                if self == Self::Utf16Le {
                    u16::from_le_bytes([p[0], p[1]])
                } else {
                    u16::from_be_bytes([p[0], p[1]])
                }
            });
            let s = char::decode_utf16(words)
                .collect::<Result<String, _>>()
                .map_err(|_| "invalid UTF-16 surrogate")?;
            if s.contains('\0') {
                return Err("NUL/binary content".into());
            }
            Ok(s)
        } else {
            if memchr(0, b).is_some() {
                return Err("NUL/binary content".into());
            }
            Ok(std::str::from_utf8(b)
                .map_err(|_| "invalid UTF-8")?
                .to_owned())
        }
    }
    fn raw_len(self, s: &str) -> u64 {
        if self.utf16() {
            (s.encode_utf16().count() * 2) as u64
        } else {
            s.len() as u64
        }
    }
    fn bom_bytes(self) -> u64 {
        match self {
            Self::Utf8 => 0,
            Self::Utf8Bom => 3,
            _ => 2,
        }
    }
}
struct Lines {
    rd: BufReader<File>,
    raw: Vec<u8>,
    text: String,
    line: u64,
    end: u64,
    encoding: Encoding,
}
impl Lines {
    fn new(file: File) -> R<Self> {
        let mut rd = BufReader::with_capacity(BUFFER, file);
        let encoding = Encoding::detect(rd.fill_buf().map_err(ioe)?)?;
        Ok(Self {
            rd,
            raw: Vec::new(),
            text: String::new(),
            line: 0,
            end: 0,
            encoding,
        })
    }
    fn seek_checkpoint(&mut self, checkpoint: Checkpoint) -> R<()> {
        self.rd
            .seek(SeekFrom::Start(checkpoint.offset))
            .map_err(ioe)?;
        self.raw.clear();
        self.text.clear();
        self.line = checkpoint.line;
        self.end = checkpoint.offset;
        Ok(())
    }
    fn next(&mut self) -> R<bool> {
        self.raw.clear();
        self.text.clear();
        loop {
            let b = self.rd.fill_buf().map_err(ioe)?;
            if b.is_empty() {
                if self.raw.is_empty() {
                    return Ok(false);
                }
                break;
            }
            let stop = if self.encoding.utf16() {
                let nl = if self.encoding == Encoding::Utf16Le {
                    [10, 0]
                } else {
                    [0, 10]
                };
                let odd = self.raw.len() % 2;
                if odd == 1 && [*self.raw.last().unwrap(), b[0]] == nl {
                    Some(1)
                } else {
                    b[odd..]
                        .as_chunks::<2>()
                        .0
                        .iter()
                        .position(|a| *a == nl)
                        .map(|i| odd + 2 * (i + 1))
                }
            } else {
                memchr(b'\n', b).map(|n| n + 1)
            };
            let take = stop.unwrap_or(b.len());
            if take > LINE_CAP - self.raw.len() {
                return Err(format!(
                    "raw line {} exceeds 1 MiB at byte {}",
                    self.line + 1,
                    self.end
                ));
            }
            self.raw.extend_from_slice(&b[..take]);
            self.rd.consume(take);
            if stop.is_some() {
                break;
            }
        }
        self.line += 1;
        self.end += self.raw.len() as u64;
        if self.encoding.utf16() {
            self.text = self
                .encoding
                .decode(&self.raw)
                .map_err(|e| format!("{e} at line {}", self.line))?
        } else if memchr(0, &self.raw).is_some() || std::str::from_utf8(&self.raw).is_err() {
            return Err(format!(
                "invalid UTF-8 or NUL at line {} byte {}",
                self.line,
                self.start()
            ));
        }
        Ok(true)
    }
    fn start(&self) -> u64 {
        self.end - self.raw.len() as u64
    }
    fn decoded(&self) -> &str {
        if self.encoding.utf16() {
            &self.text
        } else {
            std::str::from_utf8(&self.raw).expect("validated")
        }
    }
    fn content(&self) -> &str {
        let s = self.decoded();
        let s = if self.line == 1 && self.encoding.bom_bytes() != 0 {
            s.strip_prefix('\u{feff}').unwrap_or(s)
        } else {
            s
        };
        if let Some(t) = s.strip_suffix('\n') {
            t.strip_suffix('\r').unwrap_or(t)
        } else {
            s
        }
    }
}
enum Matcher<'a> {
    Literal(Box<memmem::Finder<'a>>, usize),
    Regex(Regex),
}
impl<'a> Matcher<'a> {
    fn new(q: &'a str, regex: bool, ignore_case: bool) -> R<Self> {
        if q.is_empty() || q.len() > 4096 || q.contains(['\0', '\n', '\r']) {
            return Err("query must be 1..4096 UTF-8 bytes without NUL, CR or LF".into());
        }
        if !regex && !ignore_case {
            return Ok(Self::Literal(
                Box::new(memmem::Finder::new(q.as_bytes())),
                q.len(),
            ));
        }
        let pattern = if regex {
            q.to_owned()
        } else {
            regex::escape(q)
        };
        RegexBuilder::new(&pattern)
            .case_insensitive(ignore_case)
            .size_limit(2 << 20)
            .dfa_size_limit(2 << 20)
            .nest_limit(100)
            .build()
            .map(Self::Regex)
            .map_err(|_| "invalid or overly complex regex".into())
    }
    fn hit(&self, s: &str) -> Option<(usize, usize)> {
        match self {
            Self::Literal(f, n) => f.find(s.as_bytes()).map(|p| (p, p + n)),
            Self::Regex(r) => r.find(s).map(|m| (m.start(), m.end())),
        }
    }
}
#[derive(Clone, Serialize)]
struct ResultRow {
    line: u64,
    byte_start: u64,
    byte_end: u64,
    matched: bool,
    page_hit: bool,
    preview: String,
    clipped_left: bool,
    clipped_right: bool,
    match_byte_start: Option<u64>,
    match_byte_end: Option<u64>,
}
struct ContextRow {
    line: u64,
    start: u64,
    end: u64,
    bom: u64,
    encoding: Encoding,
    content: String,
    hit: Option<(usize, usize)>,
}
impl ContextRow {
    fn new(l: &Lines, hit: Option<(usize, usize)>, mut content: String) -> Self {
        content.clear();
        content.push_str(l.content());
        Self {
            line: l.line,
            start: l.start(),
            end: l.end,
            bom: if l.line == 1 {
                l.encoding.bom_bytes()
            } else {
                0
            },
            encoding: l.encoding,
            content,
            hit,
        }
    }
    fn display(&self) -> ResultRow {
        display_row(
            self.line,
            self.start,
            self.end,
            self.bom,
            self.encoding,
            &self.content,
            self.hit,
            false,
        )
    }
}
#[allow(clippy::too_many_arguments)]
fn display_row(
    line: u64,
    start: u64,
    end: u64,
    bom: u64,
    encoding: Encoding,
    s: &str,
    hit: Option<(usize, usize)>,
    page_hit: bool,
) -> ResultRow {
    // Context is converted to short previews only when actually emitted.
    let begin = hit.map_or(0, |(a, _)| {
        s[..a].char_indices().rev().nth(80).map_or(0, |(p, _)| p)
    });
    let mut chars = s[begin..].chars();
    let preview = chars.by_ref().take(240).collect();
    let raw_offset = |b: usize| start + bom + encoding.raw_len(&s[..b]);
    ResultRow {
        line,
        byte_start: start,
        byte_end: end,
        matched: hit.is_some(),
        page_hit,
        preview,
        clipped_left: begin != 0,
        clipped_right: chars.next().is_some(),
        match_byte_start: hit.map(|(a, _)| raw_offset(a)),
        match_byte_end: hit.map(|(_, b)| raw_offset(b)),
    }
}
fn row(l: &Lines, hit: Option<(usize, usize)>, page_hit: bool) -> ResultRow {
    display_row(
        l.line,
        l.start(),
        l.end,
        if l.line == 1 {
            l.encoding.bom_bytes()
        } else {
            0
        },
        l.encoding,
        l.content(),
        hit,
        page_hit,
    )
}
pub fn source_info(path: &Path) -> R<Value> {
    let (f, m) = checked_regular(path)?;
    let original = stamp(&f, &m)?;
    let l = Lines::new(f)?;
    stable(path, l.rd.get_ref(), &m, &original)?;
    Ok(
        json!({"source_stamp":original,"source_bytes":m.len(),"encoding":l.encoding,"scope":"metadata identity, not whole-source hash"}),
    )
}
#[derive(Clone, Copy)]
pub struct ScanOptions {
    pub skip: u64,
    pub take: u64,
    pub context: usize,
    pub regex: bool,
    pub ignore_case: bool,
}
type Emit<'a> = dyn FnMut(Value) -> R<()> + 'a;
const CHECKPOINT_INTERVAL: u64 = 8 << 20;
const CHECKPOINT_CAP: usize = 65_536;

#[derive(Clone, Copy, Default)]
struct Checkpoint {
    offset: u64,  // exact next raw line boundary
    line: u64,    // preceding complete lines
    matched: u64, // preceding matching lines
}

/// Experimental session-only index. Never serialized; queries cannot change in a session.
/// Source metadata identity is rechecked before/after every page, as in cached GUI pages.
/// Receipts still independently hash the complete source.
pub struct ScanSession {
    path: PathBuf,
    query: String,
    op: ScanOptions,
    stamp: String,
    size: u64,
    encoding: Encoding,
    lines: u64,
    hits: u64,
    checkpoints: Vec<Checkpoint>,
}

impl ScanSession {
    pub fn first(path: &Path, q: &str, op: ScanOptions, emit: &mut Emit) -> R<Self> {
        let mut checkpoints = vec![Checkpoint::default()];
        let (stamp, size, encoding, lines, hits) =
            scan_inner(path, q, op, None, Some(&mut checkpoints), emit)?;
        Ok(Self {
            path: path.to_owned(),
            query: q.to_owned(),
            op,
            stamp,
            size,
            encoding,
            lines,
            hits,
            checkpoints,
        })
    }

    pub fn verify_source(&self) -> R<String> {
        let (file, meta) = checked_regular(&self.path)?;
        let original = stamp(&file, &meta)?;
        let l = Lines::new(file)?;
        if original != self.stamp || meta.len() != self.size || l.encoding != self.encoding {
            return Err(
                "source changed since session scan; begin a new scan on a stable copy".into(),
            );
        }
        stable(&self.path, l.rd.get_ref(), &meta, &original)?;
        Ok(original)
    }

    pub fn page(&self, skip: u64, emit: &mut Emit) -> R<()> {
        let op = ScanOptions { skip, ..self.op };
        scan_inner(&self.path, &self.query, op, Some(self), None, emit).map(|_| ())
    }
}

pub fn scan(path: &Path, q: &str, op: ScanOptions, emit: &mut Emit) -> R<()> {
    scan_inner(path, q, op, None, None, emit).map(|_| ())
}

fn scan_inner(
    path: &Path,
    q: &str,
    op: ScanOptions,
    session: Option<&ScanSession>,
    mut checkpoints: Option<&mut Vec<Checkpoint>>,
    emit: &mut Emit,
) -> R<(String, u64, Encoding, u64, u64)> {
    if !(1..=200).contains(&op.take) || op.context > 5 || op.skip.checked_add(op.take).is_none() {
        return Err("page size 1..200; context 0..5; bounded hit offset".into());
    }
    let needle = Matcher::new(q, op.regex, op.ignore_case)?;
    let (file, meta) = checked_regular(path)?;
    let original = stamp(&file, &meta)?;
    let mut l = Lines::new(file)?;
    let mut start = Checkpoint::default();
    if let Some(index) = session {
        if original != index.stamp || meta.len() != index.size || l.encoding != index.encoding {
            return Err(
                "source changed since session scan; begin a new scan on a stable copy".into(),
            );
        }
        // Go back one checkpoint to retain at least context=5 preceding raw lines:
        // distinct checkpoints are >=8MiB apart, and a raw line is <=1MiB.
        let upper = index.checkpoints.partition_point(|c| c.matched <= op.skip);
        start = index.checkpoints[upper.saturating_sub(2)];
        l.seek_checkpoint(start)?;
    }
    emit(
        json!({"event":"begin","source_stamp":original,"source_bytes":meta.len(),"encoding":l.encoding}),
    )?;
    let mut last_time = Instant::now();
    let mut next_progress = 8u64 << 20;
    let mut prev: VecDeque<ContextRow> = VecDeque::new();
    let (mut matched, mut returned, mut last_out, mut through) = (start.matched, 0u64, 0u64, 0u64);
    let mut next_checkpoint = if checkpoints.is_some() {
        CHECKPOINT_INTERVAL
    } else {
        u64::MAX
    };
    let need_page = session.is_none_or(|index| op.skip < index.hits);
    while need_page && l.next()? {
        let hit = needle.hit(l.content());
        if hit.is_some() {
            matched += 1
        }
        if l.end >= next_checkpoint {
            if let Some(points) = checkpoints.as_mut() {
                // Fixed memory ceiling. Once exhausted, retain earlier checkpoints and
                // stream from the nearest retained checkpoint, never drop correctness.
                if points.len() < CHECKPOINT_CAP {
                    points.push(Checkpoint {
                        offset: l.end,
                        line: l.line,
                        matched,
                    });
                }
            }
            next_checkpoint = l.end.saturating_add(CHECKPOINT_INTERVAL);
        }
        let selected = hit.is_some() && matched > op.skip && matched <= op.skip + op.take;
        if selected {
            returned += 1;
            through = l.line + op.context as u64;
            for r in prev.drain(..) {
                if r.line > last_out {
                    last_out = r.line;
                    emit(json!({"event":"row","row":r.display()}))?
                }
            }
        }
        if selected || l.line <= through {
            emit(json!({"event":"row","row":row(&l,hit,selected)}))?;
            last_out = l.line;
        } else if op.context > 0 && matched < op.skip + op.take {
            let reused = if prev.len() == op.context {
                prev.pop_front().map(|p| p.content).unwrap_or_default()
            } else {
                String::new()
            };
            prev.push_back(ContextRow::new(&l, hit, reused));
        }
        if let Some(index) = session {
            // All remaining lines were fully validated and counted during the first pass.
            // Do not imply a full reread in progress events. Metadata is checked again below.
            if returned == op.take.min(index.hits.saturating_sub(op.skip)) && l.line >= through {
                break;
            }
        }
        // Bounded events; the first scan finishes all lines for an exact count.
        if session.is_none() && (l.line & 255 == 0 || l.end >= next_progress) {
            next_progress = l.end.saturating_add(8u64 << 20);
            if last_time.elapsed() >= Duration::from_millis(150) {
                emit(
                    json!({"event":"progress","bytes_scanned":l.end,"source_bytes":meta.len(),"lines_scanned":l.line,"matched_lines":matched}),
                )?;
                last_time = Instant::now();
            }
        }
    }
    stable(path, l.rd.get_ref(), &meta, &original)?;
    let (bytes, lines, hits) = if let Some(index) = session {
        if returned != op.take.min(index.hits.saturating_sub(op.skip)) {
            return Err("session index no longer matches source; begin a new scan".into());
        }
        (index.size, index.lines, index.hits)
    } else {
        if l.end != meta.len() {
            return Err("incomplete scan (source length changed)".into());
        }
        (l.end, l.line, matched)
    };
    emit(
        json!({"event":"end","scan_complete":true,"source_stamp":original,"encoding":l.encoding,"bytes_scanned":bytes,"source_bytes":meta.len(),"lines_scanned":lines,"total_hits":hits,"page_hits":returned,"skip":op.skip,"has_more":hits>op.skip+op.take}),
    )?;
    Ok((original, bytes, l.encoding, lines, hits))
}
#[derive(Clone, Debug, Eq, PartialEq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Selection {
    pub first_line: u64,
    pub last_line: u64,
}
fn validate(selection: &[Selection]) -> R<()> {
    if selection.is_empty() || selection.len() > MAX_RANGES {
        return Err("select 1..16 ranges".into());
    }
    let mut sum = 0;
    let mut last = 0;
    for s in selection {
        if s.first_line == 0
            || s.last_line < s.first_line
            || s.first_line <= last
            || s.last_line - s.first_line >= MAX_LINES
        {
            return Err("invalid, unsorted or overlapping line ranges".into());
        }
        sum += s.last_line - s.first_line + 1;
        if sum > MAX_LINES {
            return Err("selection exceeds 128 total lines".into());
        }
        last = s.last_line;
    }
    Ok(())
}
pub fn parse_selection(s: &str) -> R<Vec<Selection>> {
    if s.len() > 1024 {
        return Err("selection text too long".into());
    }
    let mut v = Vec::new();
    for part in s.split(',') {
        let (a, b) = part
            .trim()
            .split_once('-')
            .unwrap_or((part.trim(), part.trim()));
        v.push(Selection {
            first_line: a.trim().parse().map_err(|_| "invalid first line")?,
            last_line: b.trim().parse().map_err(|_| "invalid last line")?,
        });
    }
    validate(&v)?;
    Ok(v)
}
#[derive(Clone, Debug, Eq, PartialEq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Exact {
    pub raw_hex: String,
    pub decoded_text: String,
}
#[derive(Clone, Debug, Eq, PartialEq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Slice {
    pub selection: Selection,
    pub byte_start: u64,
    pub byte_end: u64,
    pub range_sha256: String,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub exact: Option<Exact>,
}
#[derive(Clone, Debug, Eq, PartialEq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Receipt {
    pub schema: String,
    pub encoding: Encoding,
    pub source_bytes: u64,
    pub source_sha256: String,
    pub ranges: Vec<Slice>,
}
#[derive(Clone, Serialize)]
pub struct Preview {
    pub preview_token: String,
    pub source_stamp: String,
    pub encoding: Encoding,
    pub source_bytes: u64,
    pub source_sha256: String,
    pub selected_bytes: u64,
    pub ranges: Vec<Slice>,
}
fn inspect(
    path: &Path,
    select: &[Selection],
    exact: bool,
    emit: &mut Emit,
) -> R<(Receipt, String)> {
    validate(select)?;
    let (f, m) = checked_regular(path)?;
    let original = stamp(&f, &m)?;
    let mut l = Lines::new(f)?;
    let mut whole = Sha256::new();
    let mut idx = 0;
    let mut ranges = Vec::new();
    let mut selected = Vec::new();
    let mut total_selected = 0;
    let mut start = 0;
    let mut range_hash = Sha256::new();
    let mut last = Instant::now();
    emit(
        json!({"event":"begin","source_bytes":m.len(),"source_stamp":original,"encoding":l.encoding}),
    )?;
    while idx < select.len() && l.next()? {
        whole.update(&l.raw);
        if l.line >= select[idx].first_line {
            if l.line == select[idx].first_line {
                start = l.start()
            }
            total_selected += l.raw.len();
            if total_selected > RANGE_CAP {
                return Err("selection exceeds 256 KiB raw".into());
            }
            range_hash.update(&l.raw);
            if exact {
                selected.extend_from_slice(&l.raw)
            }
            if l.line == select[idx].last_line {
                let value = if exact {
                    Some(Exact {
                        raw_hex: hex(&selected),
                        decoded_text: l.encoding.decode(&selected)?,
                    })
                } else {
                    None
                };
                ranges.push(Slice {
                    selection: select[idx].clone(),
                    byte_start: start,
                    byte_end: l.end,
                    range_sha256: hex(&range_hash.finalize_reset()),
                    exact: value,
                });
                selected.clear();
                idx += 1;
            }
        }
        if l.line & 255 == 0 && last.elapsed() >= Duration::from_millis(150) {
            emit(json!({"event":"progress","bytes_scanned":l.end,"source_bytes":m.len()}))?;
            last = Instant::now()
        }
    }
    if idx != select.len() {
        return Err("selection lies beyond end of file".into());
    }
    let mut total = l.end;
    loop {
        let buf = l.rd.fill_buf().map_err(ioe)?;
        if buf.is_empty() {
            break;
        }
        let n = buf.len();
        whole.update(buf);
        total += n as u64;
        l.rd.consume(n);
        if last.elapsed() >= Duration::from_millis(150) {
            emit(json!({"event":"progress","bytes_scanned":total,"source_bytes":m.len()}))?;
            last = Instant::now()
        }
    }
    stable(path, l.rd.get_ref(), &m, &original)?;
    if total != m.len() {
        return Err("source length changed".into());
    }
    Ok((
        Receipt {
            schema: "logslice.receipt.v2".into(),
            encoding: l.encoding,
            source_bytes: total,
            source_sha256: hex(&whole.finalize()),
            ranges,
        },
        original,
    ))
}
fn token(receipt: &Receipt, source_stamp: &str) -> R<String> {
    // Token binds the entire reviewed source and selected coordinates, including
    // exact raw hashes; it is local to the source stamp and never stored in a receipt.
    let mut h = Sha256::new();
    h.update(b"logslice-review-v2");
    h.update(source_stamp.as_bytes());
    h.update(receipt.source_sha256.as_bytes());
    for x in &receipt.ranges {
        for n in [
            x.selection.first_line,
            x.selection.last_line,
            x.byte_start,
            x.byte_end,
        ] {
            h.update(n.to_le_bytes())
        }
        h.update(x.range_sha256.as_bytes())
    }
    Ok(hex(&h.finalize()))
}
pub fn preview(path: &Path, selection: &[Selection], emit: &mut Emit) -> R<Preview> {
    let (r, stamp) = inspect(path, selection, true, emit)?;
    Ok(Preview {
        preview_token: token(&r, &stamp)?,
        source_stamp: stamp,
        encoding: r.encoding,
        source_bytes: r.source_bytes,
        source_sha256: r.source_sha256,
        selected_bytes: r.ranges.iter().map(|s| s.byte_end - s.byte_start).sum(),
        ranges: r.ranges,
    })
}
pub fn seal(
    path: &Path,
    selection: &[Selection],
    expected: &str,
    dest: &Path,
    include: bool,
    emit: &mut Emit,
) -> R<Receipt> {
    if !is_digest(expected) {
        return Err("expected the lowercase review token from preview-ranges".into());
    }
    let (receipt, stamp) = inspect(path, selection, include, emit)?;
    if token(&receipt, &stamp)? != expected {
        return Err(
            "reviewed source or selection changed; repeat preview. Nothing written.".into(),
        );
    }
    let mut data = serde_json::to_vec_pretty(&receipt).map_err(|e| e.to_string())?;
    data.push(b'\n');
    if data.len() > RECEIPT_MAX {
        return Err("receipt exceeds 2 MiB; select fewer lines".into());
    }
    emit(json!({"event":"publishing","source_bytes":receipt.source_bytes}))?;
    publish(dest, &data)?;
    Ok(receipt)
}
fn read_manifest(path: &Path) -> R<Vec<u8>> {
    let (f, m) = checked_regular(path)?;
    let before = stamp(&f, &m)?;
    if m.len() > RECEIPT_MAX as u64 {
        return Err("receipt exceeds 2 MiB".into());
    }
    let mut buf = Vec::new();
    (&f).take(RECEIPT_MAX as u64 + 1)
        .read_to_end(&mut buf)
        .map_err(ioe)?;
    if buf.len() > RECEIPT_MAX {
        return Err("receipt exceeds 2 MiB".into());
    }
    stable(path, &f, &m, &before)?;
    Ok(buf)
}
fn parse_v2(buf: &[u8]) -> R<Receipt> {
    let r: Receipt = serde_json::from_slice(buf).map_err(|_| "invalid v2 receipt schema")?;
    if r.schema != "logslice.receipt.v2" || !is_digest(&r.source_sha256) {
        return Err("unsupported schema or digest".into());
    }
    let select = r
        .ranges
        .iter()
        .map(|x| x.selection.clone())
        .collect::<Vec<_>>();
    validate(&select)?;
    let mut total = 0u64;
    let mut prev = 0;
    let exact = r.ranges.first().is_some_and(|x| x.exact.is_some());
    for x in &r.ranges {
        if x.byte_start < prev
            || x.byte_end <= x.byte_start
            || x.byte_end > r.source_bytes
            || !is_digest(&x.range_sha256)
            || x.exact.is_some() != exact
        {
            return Err("invalid offsets, digest or inconsistent exact-content fields".into());
        }
        total = total
            .checked_add(x.byte_end - x.byte_start)
            .ok_or("range size overflow")?;
        if total > RANGE_CAP as u64 {
            return Err("selection exceeds 256 KiB raw".into());
        }
        prev = x.byte_end;
    }
    Ok(r)
}
pub fn check(path: &Path, manifest: &Path, emit: &mut Emit) -> R<Value> {
    let b = read_manifest(manifest)?;
    let marker: Value = serde_json::from_slice(&b).map_err(|_| "invalid receipt JSON")?;
    if marker.get("schema").and_then(Value::as_str) == Some("logslice.receipt.v1") {
        let r = crate::verify(path, manifest)?;
        return Ok(
            json!({"status":"full-source-verified","schema":"logslice.receipt.v1","verified":true,"source_bytes":r.source_bytes,"ranges":1}),
        );
    }
    let expected = parse_v2(&b)?;
    let select = expected
        .ranges
        .iter()
        .map(|x| x.selection.clone())
        .collect::<Vec<_>>();
    let include = expected.ranges[0].exact.is_some();
    let (actual, _) = inspect(path, &select, include, emit)?;
    if actual != expected {
        if actual.ranges == expected.ranges {
            return Err(
                "source mismatch but selected ranges match; outside-range bytes are NOT verified"
                    .into(),
            );
        }
        return Err("receipt mismatch: selected range, source, coordinates, encoding or included content differs".into());
    }
    Ok(
        json!({"status":"full-source-verified","schema":actual.schema,"verified":true,"source_bytes":actual.source_bytes,"ranges":actual.ranges.len()}),
    )
}
fn unhex(s: &str) -> R<Vec<u8>> {
    if s.len() % 2 != 0 || s.len() > RANGE_CAP * 2 {
        return Err("invalid hex size".into());
    }
    let nibble = |b: u8| match b {
        b'0'..=b'9' => Ok(b - b'0'),
        b'a'..=b'f' => Ok(b - b'a' + 10),
        _ => Err("invalid lowercase hex"),
    };
    s.as_bytes()
        .as_chunks::<2>()
        .0
        .iter()
        .map(|x| Ok((nibble(x[0])? << 4) | nibble(x[1])?))
        .collect()
}
pub fn check_excerpt(manifest: &Path) -> R<Value> {
    let r = parse_v2(&read_manifest(manifest)?)?;
    for x in &r.ranges {
        let exact = x
            .exact
            .as_ref()
            .ok_or("digest-only receipt does not contain excerpt bytes")?;
        let b = unhex(&exact.raw_hex)?;
        if b.len() as u64 != x.byte_end - x.byte_start
            || hex(&Sha256::digest(&b)) != x.range_sha256
            || r.encoding.decode(&b)? != exact.decoded_text
        {
            return Err("embedded excerpt does not match its declared digest, size or text".into());
        }
    }
    Ok(
        json!({"status":"excerpt-self-consistent","verified":false,"full_source_verified":false,"ranges":r.ranges.len(),"warning":"Missing original: source, positions and provenance have not been verified."}),
    )
}
