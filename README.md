# LogSlice — large log viewer and verifiable evidence receipts

Search a large local text log, identify the exact original byte ranges, and share an independently verifiable receipt instead of copying the whole file.

**[Latest stable Windows x64 portable ZIP and SHA-256](https://github.com/adrianckc/LogSlice/releases/latest)** · [Previous v1.0.0 stable](https://github.com/adrianckc/LogSlice/releases/tag/v1.0.0) · [繁體中文](README.zh-HK.md)

[Watch the 30-second demo](docs/promotion-demo-v100.mp4) | Actual offscreen v1.0.0 UI states, synthetic data, English on-screen captions (silent).

Windows portable desktop (.NET Framework 4.x) + Rust CLI. No account, telemetry, background monitor or external API. EXEs are unsigned; use the release checksum and follow your organisation's endpoint controls.

- **Find:** bounded streaming literal/regex search with contextual lines and exact byte offsets.
- **Review:** explicitly select one or more ranges and hash the whole source.
- **Share & verify:** default JSON receipts omit log text, filenames, paths and search terms. A receiver with the original file can independently check the source hash and selected ranges.

![Off-screen native Windows form showing the synthetic example](docs/demo.png)

*Actual nonactivating off-screen WinForms render at 96 DPI, with the displayed synthetic path shortened. No production inputs. [繁體中文／dark mode at simulated 150% layout](docs/demo-dark-zh-HK.png).*

For a deterministic 128 MiB synthetic log, the published v1.0.0 CLI returned all three planted matching lines with a median 41.6 ms wall time and a maximum 4.8 MiB child peak working set (seven randomized warm-style trials on one Windows host). These are fixture-specific search results, not a storage or universal speed claim. [Reproduce and compare with Windows findstr and PowerShell](docs/BENCHMARK-COMPARISON.md).

Verification means byte equality to the supplied source, not its origin, trustworthiness or legal chain of custody.

## Try it

1. Extract the Windows x64 ZIP into a trusted local directory, keeping the two EXEs together. Open **LogSliceDesk.exe**, choose **examples/demo.log**, search **WARN**. Results arrive as the file is read, with original line/byte coordinates and context. Choose literal or bounded regex, with optional case-insensitive search.
2. Double-click a row or select rows and choose **Use selected rows**. Edit line ranges (for example `2-4,8`). Choose **Preview & hash**: this independently reads and hashes the complete source, then displays all selected text with control characters and line endings visibly escaped. Earlier search results are provisional until the scan completes.
3. **Save receipt…** creates a new file only. Keep **Include exact bytes/text** unchecked to omit original text. Enable it only after reviewing all selected information. **Verify receipt…** verifies a v1 or v2 receipt against an identical source copy, even if the file has been renamed.
4. **Cancel** stops reading. Use **繁體中文 / English** and **Dark / Light** to change the app's labels and palette. Language changes invalidate the result cache and review, but retain the selected source and query; native dialogs and scrollbars follow the OS theme. High-contrast mode takes priority. Settings are session-only. During final publication the GUI attempts to disable cancellation. The application never deliberately replaces an existing destination.

| Keyboard | Action |
| --- | --- |
| Ctrl+O | Choose local log |
| Ctrl+F | Query field |
| Enter | Start a new search |
| F3 / Shift+F3 | Next / previous page |
| Ctrl+R | Preview and hash |
| Ctrl+S | Save new receipt |
| Ctrl+Shift+V | Verify receipt |
| Esc | Cancel active read (when permitted) |

The Windows UI displays 50 hits per page plus one surrounding line. Previously visited pages (up to six) are kept only in memory, and rechecked using file identity, size, modification and change timestamps before reuse (Windows also includes creation time and file attributes). Restoring the ordinary modification time after a same-size edit does not preserve the tested metadata stamp. This remains a fast metadata guard, **not** a cryptographic source check. By default, new pages scan the source from the beginning; the complete pass counts all matching lines exactly. Optional in-memory checkpoints are described below; no stored index or constant-time random line jump is claimed. Before exporting, the complete source bytes are independently hashed regardless of any cache.

### v1.1.0 scope: optional fast paging

**Fast pages (experimental)** is local-only and off by default. When explicitly enabled, the first search fully validates the source, and later pages use bounded in-memory checkpoints and an identity-verified six-page FIFO. An indexed result is displayed only after validation; no on-disk index, added telemetry or change to whole-source receipt hashing. The v1.1.0 dark disabled checkbox label has improved contrast while enabled, light and high-contrast controls retain native drawing. See [independent historical candidate measurements](docs/GUI-SESSION-ITERATION2.md) and [release scope](docs/RELEASE.md). Use the latest actual GitHub Release for the stable package; CI artifacts alone do not constitute a release.

## CLI

~~~powershell
.\logslice.exe scan .\examples\demo.log WARN --take 50 --context 1
$v = .\logslice.exe preview-ranges .\examples\demo.log 2-4,5 | ConvertFrom-Json
.\logslice.exe seal .\examples\demo.log 2-4,5 $v.preview_token .\case.receipt.json
.\logslice.exe check .\examples\demo.log .\case.receipt.json
# Optional independent Python 3.11+ verifier:
python scripts/verify_receipt.py .\examples\demo.log .\case.receipt.json
~~~

`scan` emits newline-delimited JSON (begin, row, progress, end). Without a successful final end event, rows are provisional. Use `--skip N --take N` (matching lines, not occurrence count), `--context 0..5`, `--regex`, `--ignore-case`. Sensitive queries should be sent with `scan-stdin FILE` (query on stdin, no added newline); process command lines and terminal history may otherwise retain them. `preview-ranges`, `seal`, and `check` accept `--events` for streaming progress and a final result. Preview stdout includes exact text and raw hex; don't redirect it to shared logs.

`seal --include-text` explicitly embeds both exact raw bytes and decoded text; no masking or anonymization is performed. `check-excerpt RECEIPT` checks embedded excerpt self-consistency only; it returns `verified:false` because the original source and byte positions have not been independently verified. `source-info FILE` reports a local metadata stamp, **not a full-source digest**. Older v1 commands (`search`, `search-stdin`, `view`, `export`, `verify`) remain available with their original UTF-8-only interface and limits.

On Linux build and use `./logslice`. Exit 0 is successful; 2 is invalid input, read/write failure or verification mismatch. The portable Windows distribution targets Windows 10/11 with the .NET Framework 4.x installed for the UI, not for the Rust CLI. The desktop manifest is system-DPI-aware at startup. Physical 150% monitor switching and screen-reader/manual UI pilot are not claimed; see the actual and simulated renders in validation.

## Scope and safety

- UTF-8 (with or without BOM), BOM UTF-16LE/BE, LF/CRLF or an unterminated final line. No implicit conversion, replacement decoding, UTF-32, NUL or binary input. Each parsed raw line is limited to 1 MiB. Search checks the complete input; preview and verification parse only through the final selected line and then hash the remaining raw bytes without text validation.
- Lines are one-based/inclusive; byte offsets are zero-based/[start,end), including original BOM and terminators. Search shows up to 240 Unicode characters centered near the first hit, with clipping markers and exact match byte offsets. Page maximum 200 hits; context maximum five each side. Regex uses bounded Rust regex compilation, without backreferences/look-around; query maximum 4096 UTF-8 bytes.
- v2 selection: at most 16 sorted non-overlapping ranges, 128 total logical lines, 256 KiB total raw bytes, 2 MiB receipt size. Preview token binds full-file SHA-256, selection digests/coordinates and local source metadata; it is not copied into a receipt. Any changed original bytes after review fail seal.
- Use an authorised stable regular file in a **trusted local directory**. On Windows the tool rejects UNC/device paths, remote/unknown drives, alternate streams and reparse/junction/symlink components; read handles deny concurrent file writers/deletion while scanning. A filesystem that fails to supply a reliable handle change timestamp is refused; copy to a trusted local NTFS volume. Unix refuses symlinks and uses nonblocking/no-follow regular-file opening plus identity/time checks; its mountpoints can still be remote. Neither is an atomic snapshot or protection against arbitrary concurrent adversarial filesystem manipulation. Sync/cloud clients, file-dialog recent items, OS page cache and other software may independently retain or transfer data.
- Receipts are staged beside a new destination, flushed, and published without replacement using a same-volume Win32 move or Unix hard-link creation. If the filesystem refuses this, the tool fails rather than overwrite. A forced process/OS crash may leave an identifiable `.logslice-…tmp` staging file (potentially containing opted-in text); inspect and remove only your own known abandoned staging file. Original file **content** is read-only; access-time/OS cache behavior is outside the tool's control.
- Full verification means byte equality against a supplied copy with the recorded coordinates; it does **not** certify who produced the file, acquisition time, legal chain of custody or authenticity. Someone who can replace both source and receipt can create a new matching pair. Keep trusted receipts separately; even metadata-only receipts can fingerprint source information.

## Build and release evidence

Rust toolchain + Python 3.11+ for independent tests/distribution. The Windows viewer uses the in-box .NET Framework compiler.

~~~text
cargo test --locked
cargo clippy --locked --all-targets -- -D warnings
python scripts/build_release.py
python scripts/check.py target/release/logslice
python scripts/check_v2.py target/release/logslice
~~~

On Windows use the `.exe` suffix, run `scripts/build-desk.ps1` and `scripts/package.ps1`. The release build remaps compiler-embedded machine paths. The package supplies a SHA-256 sidecar; run `scripts/check_archive.py` on the ZIP to check CRC and common local path markers. This is not a general secret scanner. Portable EXEs are unsigned; do not bypass organisation endpoint controls. GitHub provenance, if available for a published artifact, identifies the generating workflow and does not provide Windows Authenticode signing.

[Stable-scope and prior RC validation](docs/VALIDATION.md) · [Scope and competitors](docs/RESEARCH.md) · [Receipt schema](docs/receipt-v2.schema.json) · [Security](SECURITY.md) · [Roadmap](docs/ROADMAP.md) · [Lock dependency inventory](docs/dependency-sbom.cdx.json).

MIT OR Apache-2.0. Third-party notices are bundled.

## Help test the workflow

Try the bundled synthetic example first. If you have feedback, [open a GitHub issue](https://github.com/adrianckc/LogSlice/issues/new) with the OS version, app version, expected and actual behavior, and whether the receipt verified. Describe timing for that task if useful. Please use only synthetic or sanitized fixtures; do not include real logs, full receipts, proprietary paths, credentials or private data. No external user pilot has yet been completed.
