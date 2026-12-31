# Preview validation

Local acceptance date: 31 December 2026 (Hong Kong). Windows x64 release build, Rust/Cargo 1.101.0, Python 3.14.0. Synthetic data only.

| Check | Local result |
| --- | --- |
| Locked build; rustfmt; Clippy all targets with warnings denied | Passed |
| Rust integration tests | 14/14 on Windows; 2 of these target Windows-only writer sharing and alternate stream safety |
| End-to-end CLI against an independent Python oracle | 42/42 assertions. Includes raw multibyte/CRLF offsets, bounds, escaping, receipt failures, renamed files, no overwriting, and source immutability. See [full check list](cli-validation.json). |
| Desktop flow | Hidden WinForms controls and actual CLI child: searched non-ASCII filename with a literal containing quotes; rendered expected rows; previewed a range; saved and verified a text-free receipt; changing a bound invalidated prior approval. This is not a visual/a11y test or a manual click through the native file picker. |
| Synthetic full search / receipt verification | See below; independent Python hashlib used to check whole and selected digests. |
| Cold-cache / competing tool / live log / authentication | Not tested. No cold-cache or faster-than-ripgrep claim; no signed provenance. No synchronous capture of changing logs. |
| Linux | CI is configured to run build, formatter, Clippy, Rust suite and CLI oracle; check the actual published run. The Windows check does not constitute a Linux result. |

### Portable artifact privacy regression

An initial internal build retained absolute dependency source paths in its executable. The redistributable build remaps project, home and dependency cache paths during compilation. The corrected portable archive is checked for CRC and these build-path markers in every member (UTF-8 and both UTF-16 byte orders). This is a bounded literal scan, not a proof that the artifact contains no possible secrets. The released CLI, hidden desktop smoke, and benchmark use the remapped build.

### One GiB, not a projection

A fresh synthetic **1,073,741,824-byte** file held 1,048,576 fixed-width UTF-8 rows. Matching records were planted at lines 37, 524289 and 1048565; expected byte boundaries were calculated from line width independently of LogSlice. All three runs scanned to EOF and matched all three lines and offsets.

| Process / trial | Wall seconds | Child peak working set |
| --- | ---: | ---: |
| Full search 1 | 0.31400 | 4,706,304 bytes |
| Full search 2 | 0.22306 | 4,710,400 bytes |
| Full search 3 | 0.24541 | 4,702,208 bytes |
| Preview rows 524288–524290 | 0.11609 | 4,698,112 bytes |
| Export metadata-only receipt | 0.58179 | 4,714,496 bytes |
| Verify against full source | 0.58526 | 4,722,688 bytes |

Result: a **340-byte** receipt describing the three rows; no source path or excerpt was embedded. These are child-process peaks from Windows GetProcessMemoryInfo, not total machine, OS page cache, Python, or GUI memory. Trials include child launch and bounded JSON result. OS cache was not cleared, data was just generated, and no slowdown/speedup relative to another program is claimed. Timing and memory vary with storage, machine, log shape, encoding, match density and other workloads.

[Machine-readable record](benchmark-windows.json). To rerun (allow at least 1 GiB free and Python 3.11+):

~~~powershell
New-Item -ItemType Directory -Force target/benchmark
python scripts/benchmark.py target/release/logslice.exe --work target/benchmark
~~~

The generator uses a temporary directory and removes its synthetic fixture when done. Neither the release nor the repository contains the GiB fixture. Search, view and export work without creating an index.
