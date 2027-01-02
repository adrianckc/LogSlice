use logslice::{R, export, search, v2, verify, view};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::{
    env,
    ffi::{OsStr, OsString},
    io::{self, BufRead, Read, Write},
    path::Path,
    process::ExitCode,
};

const HELP: &str = "LogSlice | local, bounded single-file evidence viewer
  logslice scan FILE LITERAL [--skip 0] [--take 50] [--context 1] [--regex] [--ignore-case]
  logslice scan-stdin FILE [options]   (exact query on stdin; no trailing newline)
  logslice scan-session-stdin FILE [options]   (experimental, JSON query then skip messages on stdin)
  logslice preview-ranges FILE 2-4,10,20-22 [--events]
  logslice seal FILE 2-4,10,20-22 REVIEW_TOKEN NEW.json [--include-text] [--events]
  logslice check FILE RECEIPT.json [--events]
  logslice check-excerpt RECEIPT.json
  Legacy v1: search, search-stdin, view, export, verify (same positional arguments as v0.1).

Scan emits bounded newline-delimited JSON begin/row/progress/end events. Each page scans
the stable source to EOF so total_hits is exact; changing page re-scans from the start.
UTF-8/BOM, UTF-16LE/BE with BOM, LF/CRLF, and unterminated final line. Raw offsets include
BOM and terminators. preview-ranges hashes the whole source, prints exact selected text
AND hex locally, and returns a preview_token; seal rechecks before creating a new receipt.
Default receipt contains digests and coordinates (no path or text). --include-text embeds
exact raw bytes and decoded text; only share after reviewing. check verifies v1 or v2.
check-excerpt verifies internal excerpt consistency, NOT original source or provenance.
Ctrl+C cancels. No automatic network, disk index or history. See README for constraints.";
fn print_json<T: Serialize>(v: &T, compact: bool) -> R<()> {
    let raw = if compact {
        serde_json::to_string(v)
    } else {
        serde_json::to_string_pretty(v)
    }
    .map_err(|e| e.to_string())?;
    // Prevent C1 and bidi controls from influencing the terminal display.
    let mut stdout = io::stdout().lock();
    for line in raw.lines() {
        let mut output = String::with_capacity(line.len());
        for c in line.chars() {
            if matches!(c,'\u{007f}'..='\u{009f}'|'\u{061c}'|'\u{200e}'|'\u{200f}'|'\u{2028}'..='\u{202e}'|'\u{2066}'..='\u{2069}'|'\u{feff}')
            {
                use std::fmt::Write;
                write!(&mut output, "\\u{:04x}", c as u32).unwrap();
            } else {
                output.push(c);
            }
        }
        writeln!(stdout, "{output}").map_err(|e| e.to_string())?;
    }
    if compact {
        stdout.flush().map_err(|e| e.to_string())?
    }
    Ok(())
}
fn string(s: &OsStr) -> R<&str> {
    s.to_str().ok_or_else(|| "argument is not Unicode".into())
}
fn num(s: &OsStr) -> R<u64> {
    string(s)?
        .parse()
        .map_err(|_| "expected a nonnegative integer".into())
}
fn stdin_query() -> R<String> {
    let mut b = Vec::new();
    io::stdin()
        .lock()
        .take(4097)
        .read_to_end(&mut b)
        .map_err(|e| e.to_string())?;
    String::from_utf8(b).map_err(|_| "stdin query must be UTF-8".into())
}
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct SessionQuery {
    query: String,
}
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct SessionPage {
    skip: u64,
}
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct SessionVerify {
    verify: bool,
}
#[derive(Deserialize)]
#[serde(untagged)]
enum SessionRequest {
    Page(SessionPage),
    Verify(SessionVerify),
}
fn session_line<T: serde::de::DeserializeOwned>(rd: &mut impl BufRead) -> R<Option<T>> {
    const MAX: u64 = 32 * 1024;
    let mut b = Vec::new();
    let n = rd
        .take(MAX + 1)
        .read_until(b'\n', &mut b)
        .map_err(|e| e.to_string())?;
    if n == 0 {
        return Ok(None);
    }
    if n as u64 > MAX || b.last() != Some(&b'\n') {
        return Err("session request must be a bounded newline-terminated JSON message".into());
    }
    serde_json::from_slice(&b)
        .map(Some)
        .map_err(|_| "invalid session JSON request".into())
}
fn progress(events: bool) -> impl FnMut(Value) -> R<()> {
    move |v| if events { print_json(&v, true) } else { Ok(()) }
}
fn result(value: Value, events: bool) -> R<()> {
    if events {
        print_json(&json!({"event":"result","result":value}), true)
    } else {
        print_json(&value, false)
    }
}
fn run(args: &[OsString]) -> R<()> {
    let cmd = args
        .first()
        .map(|s| string(s))
        .transpose()?
        .unwrap_or("help");
    if matches!(cmd, "--version" | "-V") {
        println!("logslice {}", env!("CARGO_PKG_VERSION"));
        return Ok(());
    }
    if matches!(cmd, "--help" | "-h" | "help") {
        println!("Version {}\n{HELP}", env!("CARGO_PKG_VERSION"));
        return Ok(());
    }
    let p = Path::new(args.get(1).ok_or("missing source path; use --help")?);
    match cmd {
        "scan" | "scan-stdin" | "scan-session-stdin" => {
            let mut session_input = io::stdin().lock();
            let (q, mut i) = if cmd == "scan" {
                (string(args.get(2).ok_or("missing literal")?)?.to_owned(), 3)
            } else if cmd == "scan-session-stdin" {
                let q: SessionQuery =
                    session_line(&mut session_input)?.ok_or("missing session query")?;
                (q.query, 2)
            } else {
                // Preserve old EOF-delimited query protocol.
                let mut bytes = Vec::new();
                session_input
                    .by_ref()
                    .take(4097)
                    .read_to_end(&mut bytes)
                    .map_err(|e| e.to_string())?;
                (
                    String::from_utf8(bytes).map_err(|_| "stdin query must be UTF-8")?,
                    2,
                )
            };
            let mut op = v2::ScanOptions {
                skip: 0,
                take: 50,
                context: 1,
                regex: false,
                ignore_case: false,
            };
            while i < args.len() {
                match string(&args[i])? {
                    "--regex" => {
                        op.regex = true;
                        i += 1;
                        continue;
                    }
                    "--ignore-case" => {
                        op.ignore_case = true;
                        i += 1;
                        continue;
                    }
                    "--skip" | "--take" | "--context" => {
                        let n = num(args.get(i + 1).ok_or("missing option value")?)?;
                        match string(&args[i])? {
                            "--skip" => op.skip = n,
                            "--take" => op.take = n,
                            _ => {
                                op.context = usize::try_from(n).map_err(|_| "context too large")?
                            }
                        };
                        i += 2
                    }
                    _ => return Err("unknown scan option".into()),
                }
            }
            if cmd == "scan-session-stdin" {
                let mut emit = progress(true);
                let index = v2::ScanSession::first(p, &q, op, &mut emit)?;
                while let Some(request) = session_line::<SessionRequest>(&mut session_input)? {
                    match request {
                        SessionRequest::Page(page) => index.page(page.skip, &mut emit)?,
                        SessionRequest::Verify(v) if v.verify => {
                            emit(
                                json!({"event": "verified", "source_stamp": index.verify_source()?}),
                            )?;
                        }
                        _ => return Err("invalid session verification request".into()),
                    }
                }
                Ok(())
            } else {
                v2::scan(p, &q, op, &mut progress(true))
            }
        }
        "preview-ranges" if args.len() == 3 || (args.len() == 4 && args[3] == "--events") => {
            let events = args.len() == 4;
            let sel = v2::parse_selection(string(&args[2])?)?;
            let v = v2::preview(p, &sel, &mut progress(events))?;
            result(serde_json::to_value(v).map_err(|e| e.to_string())?, events)
        }
        "seal" if (5..=7).contains(&args.len()) => {
            let mut events = false;
            let mut include = false;
            for opt in &args[5..] {
                match string(opt)? {
                    "--events" if !events => events = true,
                    "--include-text" if !include => include = true,
                    _ => return Err("unknown or duplicate seal option".into()),
                }
            }
            let sel = v2::parse_selection(string(&args[2])?)?;
            let r = v2::seal(
                p,
                &sel,
                string(&args[3])?,
                Path::new(&args[4]),
                include,
                &mut progress(events),
            )?;
            result(
                json!({"created":true,"schema":r.schema,"source_bytes":r.source_bytes,"ranges":r.ranges.len(),"text_included":include}),
                events,
            )
        }
        "check" if args.len() == 3 || (args.len() == 4 && args[3] == "--events") => {
            let events = args.len() == 4;
            let v = v2::check(p, Path::new(&args[2]), &mut progress(events))?;
            result(v, events)
        }
        "source-info" if args.len() == 2 || (args.len() == 3 && args[2] == "--events") => {
            result(v2::source_info(p)?, args.len() == 3)
        }
        "check-excerpt" if args.len() == 2 => print_json(&v2::check_excerpt(p)?, false),
        "search" | "search-stdin" => {
            let (query, mut i) = if cmd == "search" {
                (string(args.get(2).ok_or("missing literal")?)?.to_owned(), 3)
            } else {
                (stdin_query()?, 2)
            };
            let mut limit = 20;
            let mut context = 1;
            while i < args.len() {
                let k = string(&args[i])?;
                let n = num(args.get(i + 1).ok_or("missing option value")?)?;
                match k {
                    "--limit" => limit = n,
                    "--context" => context = usize::try_from(n).map_err(|_| "context too large")?,
                    _ => return Err("unknown search option".into()),
                };
                i += 2;
            }
            print_json(&search(p, &query, limit, context)?, false)
        }
        "view" if args.len() == 4 => print_json(&view(p, num(&args[2])?, num(&args[3])?)?, false),
        "export"
            if (args.len() == 6 || args.len() == 7)
                && args.get(6).is_none_or(|a| a == "--include-text") =>
        {
            let r = export(
                p,
                num(&args[2])?,
                num(&args[3])?,
                string(&args[4])?,
                Path::new(&args[5]),
                args.len() == 7,
            )?;
            print_json(
                &json!({"created":true,"text_included":r.selected_utf8.is_some(),"byte_start":r.byte_start,"byte_end":r.byte_end,"range_sha256":r.range_sha256}),
                false,
            )
        }
        "verify" if args.len() == 3 => {
            let r = verify(p, Path::new(&args[2]))?;
            print_json(
                &json!({"verified":true,"scope":"whole source and exact range","source_bytes":r.source_bytes,"first_line":r.first_line,"last_line":r.last_line,"range_sha256":r.range_sha256,"text_included":r.selected_utf8.is_some()}),
                false,
            )
        }
        _ => Err("unknown command, option or argument count; use --help".into()),
    }
}
fn main() -> ExitCode {
    let args: Vec<_> = env::args_os().skip(1).collect();
    match run(&args) {
        Ok(()) => ExitCode::SUCCESS,
        Err(e) => {
            eprintln!("logslice: {e}");
            ExitCode::from(2)
        }
    }
}
