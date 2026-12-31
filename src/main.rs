use logslice::{R, export, search, verify, view};
use serde::Serialize;
use std::{
    env,
    ffi::{OsStr, OsString},
    io::{self, Read, Write},
    path::Path,
    process::ExitCode,
};

const HELP: &str = "LogSlice 0.1.0 Preview | local, bounded UTF-8 log inspection
  logslice search FILE LITERAL [--limit 20] [--context 1]
  logslice search-stdin FILE [--limit 20] [--context 1]     (literal on stdin, no trailing newline)
  logslice view FILE FIRST_LINE LAST_LINE
  logslice export FILE FIRST_LINE LAST_LINE RANGE_SHA256 NEW.json [--include-text]
  logslice verify FILE RECEIPT.json

One-based inclusive lines; zero-based half-open byte ranges include original line endings.
Search and view write JSON only to stdout. To save a shareable receipt, run export explicitly
with the range_sha256 from view. Default receipt contains digests/coordinates, NOT text or paths.
--include-text includes exact selected text, NOT redacted. No network, index, or telemetry.
UTF-8 (optional BOM); LF, CRLF, and unterminated final line. Ctrl+C cancels.
See README.md for limits, mutable logs, verification scope and examples.";
fn print_json<T: Serialize>(v: &T) -> R<()> {
    let raw = serde_json::to_string_pretty(v).map_err(|e| e.to_string())?;
    // Keep invisible bidirectional controls and C1 controls inert in terminal previews, without
    // changing the JSON's decoded values. JSON already escapes C0 controls, quotes and backslashes.
    let mut stdout = io::stdout().lock();
    for line in raw.lines() {
        let mut output = String::with_capacity(line.len());
        for c in line.chars() {
            if matches!(c, '\u{007f}'..='\u{009f}'|'\u{061c}'|'\u{200e}'|'\u{200f}'|'\u{2028}'..='\u{202e}'|'\u{2066}'..='\u{2069}'|'\u{feff}')
            {
                use std::fmt::Write;
                write!(&mut output, "\\u{:04x}", c as u32).unwrap();
            } else {
                output.push(c);
            }
        }
        writeln!(stdout, "{output}").map_err(|e| e.to_string())?;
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
fn run(args: &[OsString]) -> R<()> {
    let cmd = args
        .first()
        .map(|s| string(s))
        .transpose()?
        .unwrap_or("help");
    if matches!(cmd, "--version" | "-V") {
        println!("logslice 0.1.0 Preview");
        return Ok(());
    }
    if matches!(cmd, "--help" | "-h" | "help") {
        println!("{HELP}");
        return Ok(());
    }
    let p = Path::new(args.get(1).ok_or("missing source path; use --help")?);
    match cmd {
        "search" | "search-stdin" => {
            let mut i;
            let query = if cmd == "search" {
                i = 3;
                string(args.get(2).ok_or("missing literal")?)?.to_owned()
            } else {
                i = 2;
                let mut b = Vec::new();
                io::stdin()
                    .lock()
                    .take(4097)
                    .read_to_end(&mut b)
                    .map_err(|e| e.to_string())?;
                String::from_utf8(b).map_err(|_| "stdin literal must be UTF-8")?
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
            print_json(&search(p, &query, limit, context)?)
        }
        "view" if args.len() == 4 => print_json(&view(p, num(&args[2])?, num(&args[3])?)?),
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
                &serde_json::json!({"created":true,"text_included":r.selected_utf8.is_some(),"byte_start":r.byte_start,"byte_end":r.byte_end,"range_sha256":r.range_sha256}),
            )
        }
        "verify" if args.len() == 3 => {
            let r = verify(p, Path::new(&args[2]))?;
            print_json(
                &serde_json::json!({"verified":true,"scope":"whole source and exact range","source_bytes":r.source_bytes,"first_line":r.first_line,"last_line":r.last_line,"range_sha256":r.range_sha256,"text_included":r.selected_utf8.is_some()}),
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
