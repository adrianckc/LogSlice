# LogSlice

**Find a few lines in a large local log, then hand over a receipt someone else can verify.** Windows desktop viewer + portable Rust CLI · v0.1.0 Preview · [繁體中文](README.zh-HK.md)

A screenshot or a pasted error line doesn't say exactly which file or bytes it came from. LogSlice records the original line numbers, half-open byte range, SHA-256 of that range, and SHA-256 of the whole source. The receipt leaves out log text and file paths by default. Anyone with the same file can verify it, even after it has been renamed.

## Try it on Windows

1. Extract the Windows x64 ZIP. Keep **LogSliceDesk.exe** and **logslice.exe** together. This Preview is unsigned. If your organisation requires signed software, use an approved build instead; don't disable endpoint protections.
2. Launch **LogSliceDesk.exe**, choose **examples/demo.log**, and search for **WARN**. The table shows the match, context, and original byte offsets. A double-click selects a single row; edit **Lines … to …** to include its context.
3. Choose **Preview range**, then **Save receipt…**. Saving is explicit, and an existing file will never be replaced. **Include exact text** is off by default. Review the selection before sending anything.
4. Choose **Verify receipt…** against the original or an identical copy. Verification reads the whole source and independently derives the selected range again. **Cancel** stops a running operation.

The viewer uses Windows Forms on .NET Framework 4.x. No installer, account, server, background watcher or search index. The CLI also builds on Linux. Use a stable, local, regular file. Network shares and synced folders are outside the privacy boundary: your OS/cloud client may transfer their data.

## Command line

~~~powershell
.\logslice.exe search .\examples\demo.log WARN --context 1 --limit 20
$v = .\logslice.exe view .\examples\demo.log 2 4 | ConvertFrom-Json
.\logslice.exe export .\examples\demo.log 2 4 $v.range_sha256 .\example.receipt.json
.\logslice.exe verify .\examples\demo.log .\example.receipt.json
~~~

The JSON export defaults to **digest + coordinates only**. Add `--include-text` only to deliberately embed the selected original UTF-8, including line endings. If the chosen range changes between review and export, export refuses. The full-source digest describes the source at export, not an earlier search. On Linux use the same commands as `./logslice`. CLI exit code 0 = success (including zero matches); 2 = invalid input, I/O error or verification mismatch.

Searching writes the term to the command line, so a shell/process monitor may retain it. Use the desktop search for sensitive literals (the GUI pipes them to the child). CLI `search-stdin FILE` accepts an exact UTF-8 literal on standard input, without an added newline.

## What the numbers mean

- Lines are **one-based and inclusive**. Bytes are **zero-based, [start, end)**, including original CRLF/LF. Optional UTF-8 BOM is kept when hashing. An unterminated last line is valid; a trailing LF does not create an extra line.
- Literal case-sensitive search, one report per matching line. Context windows overlap only once. Defaults: 20 hits, 1 nearby line each side; maxima: 100 hits, 5 lines each side. The query is limited to 4096 bytes. JSON reports bytes/lines scanned, whether EOF was reached and whether the match limit was reached. Once the limit is hit, any remaining displayed trailing context is not tested for additional matches.
- A row preview is at most 240 Unicode characters. Longer rows are visibly marked. To avoid sharing unreviewed text, content-bearing receipts refuse such rows; digest-only receipts still work. A selection is capped at 128 lines and 256 KiB raw. The reader uses a 128 KiB buffer and caps each parsed raw line at 1 MiB, including its terminator.
- UTF-8 only. UTF-16 BOM, embedded NUL, invalid UTF-8, or an overlong parsed record fails explicitly. A partial search does not validate unread data. During export/verify, bytes after the selected end are hashed, not parsed as text. Convert a *copy* of unsupported input if appropriate: coordinates and digests will then apply only to the converted copy.
- Search and view never write a file. Export creates a new receipt (owner-only creation mode on Unix; inherited ACL on Windows). If interrupted during the final write, discard any incomplete output. No automatic uploads. Previews, search JSON and opt-in excerpts can contain sensitive information; no detection/redaction is performed.

## Trust boundary

The receipt proves byte equality relative to a particular copy, **not provenance, authorship, time of acquisition or legal chain of custody**. An attacker able to replace both files can create a fresh matching pair. Protect trusted receipts separately. Even without text, file length, hashes and positions may reveal information. The tool does not anonymise data or attest the machine.

On Windows a read handle opened during the operation denies concurrent write/delete access; a live writer can prevent the file opening. On Unix identity, size and metadata change checks are best effort, not atomic snapshots. Work on an authorised, stable copy. The shareable receipt contains no original path, search term or timestamp. Windows may maintain normal file-dialog recent-file entries independently.

## Build and check

Install a normal Rust toolchain separately if building from source. No installation is needed for the Windows ZIP.

~~~text
cargo build --release --locked
cargo test --locked
cargo clippy --locked --all-targets -- -D warnings
python scripts/check.py target/release/logslice
~~~

On Windows use `target/release/logslice.exe`. For a redistributable build, use `python scripts/build_release.py` to remap compiler-embedded local source and dependency paths, then `scripts/build-desk.ps1` to build the optional .NET viewer and `scripts/package.ps1` to assemble a new portable ZIP and checksum. Run `python scripts/check_archive.py dist/LogSlice-0.1.0-windows-x64.zip` as a build-path leakage regression guard (not a general-purpose secret scanner). [Validation and synthetic benchmark](docs/VALIDATION.md) · [Alternatives and scope](docs/RESEARCH.md). Windows/Linux CI is defined in the repository; a definition is not proof that a run passed.

Project code: **MIT OR Apache-2.0**, at your option. Dependency notices: [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
