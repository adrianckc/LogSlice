# Published v1.0.0: search task benchmark and practical comparison

Measured 31 December 2026 (Asia/Hong_Kong), on one Windows x64 reference host
(OS build 26300; PowerShell 7.7.0). This is a **bounded, reproducible local
measurement**, not a universal speed ranking. Only generated data was used.

## What should I use?

If the task is to **find a match**, use your existing search tool. If it is to
**hand over a precisely identified excerpt for independent verification**, LogSlice
combines this with explicit selection, source hashing and receipt verification.

| Tool | Choose it for | Evidence |
|---|---|---|
| Windows findstr | Quick built-in literal/regex line search in Windows scripts | [Microsoft command documentation](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/findstr); tested below |
| PowerShell Select-String | Search and further process matching line objects in PowerShell | [Microsoft cmdlet documentation](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.utility/select-string); tested below |
| ripgrep | General-purpose fast CLI search, recursive filtering, JSON/byte offsets and broader encoding/format support | [Upstream project](https://github.com/BurntSushi/ripgrep), [guide](https://github.com/BurntSushi/ripgrep/blob/master/GUIDE.md); not installed/found on PATH here |
| klogg | Everyday multi-platform large-file browsing, context, highlighting and file watching | [upstream feature list](https://klogg.filimonov.dev/); documentation-only |
| lnav | Structured log exploration across sources with time and SQL analysis, filtering and export/anonymization | [usage](https://docs.lnav.org/en/stable/usage.html), [commands](https://docs.lnav.org/en/stable/commands.html); documentation-only |
| LogViewPlus | Broad interactive filtering, sharing analysis archives, export to common formats | [upstream save/export documentation](https://www.logviewplus.com/docs/save.html); documentation-only |
| LogSlice v1.0.0 | A stable local text file, bounded search, original line/byte coordinates, explicit disjoint selection, minimal JSON receipt and independent verification | [published Stable release](https://github.com/adrianckc/LogSlice/releases/tag/v1.0.0), actual tested workflow below |

Competitor capabilities are descriptions from their own documentation, not an
exhaustive feature audit. Nothing here establishes that another tool cannot
produce an equivalent receipt with built-in features or a script. No ripgrep
performance claim: it was not found on PATH, while the installed Git GNU grep
invocation was blocked by the local MSYS executor environment. Nothing was installed.

## Equivalent matching-line task

Each tool searched the complete single 128 MiB (134,217,728-byte) ASCII file
for the same case-sensitive literal, with exactly three seeded matching
lines (37, 65,537, 131,061) out of 131,072 fixed-width 1,024-byte lines. No
context, early-stop or occurrence-count advantage. All three oracles passed
for every repetition. LogSlice additionally validated total lines and bytes
scanned, and exact raw byte start/end and first-match coordinates.

| Tool | Median wall time (ms) | Range (ms) | Maximum individual child peak working set |
|---|---:|---:|---:|
| LogSlice 1.0.0 | 41.568 | 40.177–44.010 | 4.80 MiB |
| Native Windows findstr | 146.253 | 140.093–148.223 | 133.39 MiB |
| PowerShell 7.7 Select-String | 559.587 | 546.254–572.614 | 129.09 MiB |

One successful preflight per command followed by seven measurements each,
shuffled with seed 20261231. Wall time includes fresh process startup, reading,
and capturing stdout; peak working set is collected from each actual child
process, not combined system use or incremental allocation. The OS manages its
cache, and the fixture was just written. **Warm-style, true cold-cache not tested**.
No cache manipulation or storage throughput claim.

The output and parser semantics are not identical: LogSlice emits bounded
NDJSON previews, raw coordinates, fuller scan metadata and strict decoding;
findstr and Select-String emit full matching text. PowerShell includes a fresh
host startup and object pipeline; an existing session might differ. The test
discloses these rather than presenting the rows as a like-for-like parser
microbenchmark. Different file encoding, size, row length, density, storage,
host and execution mode can change results. Seven repetitions are too few for
robust p95 comparisons. No production logs, competitor GUI workflow, or
analyst time/user study was measured.

## Separate receipt workflow

For the same source, selected original lines 37 and 131,061 (two disjoint
1,024-byte ranges) yielded a 678-byte receipt carrying only source/range
metadata and hashes with the default no-text setting.

| Actual operation | One observation (ms) |
|---|---:|
| Full-source preview and selected-byte review | 83.207 |
| Seal new digest-only receipt | 90.369 |
| Verify receipt against original | 84.299 |
| Independent Python verifier against original | 255.257 |

The full SHA-256 and both range SHA-256/coordinates were independently
calculated and matched. The receipt omitted source filename and original
query/literal; the original synthetic file was unchanged by the workflow.
Verification checks exact bytes against the supplied source, not authenticity,
an acquisition timestamp or a legal chain of custody. The receiver needs a
matching copy of the source; this receipt does not enable reconstruction
of excerpts by itself. These are not timings of competitors' search-only
commands and not an analyst workflow/pilot benchmark.

## Reproduce

Use the [official Windows release](https://github.com/adrianckc/LogSlice/releases/tag/v1.0.0),
verify the SHA-256 sidecar before extraction, and keep its files in a trusted
local scratch directory. The measured archive SHA-256 was
58d0eff5a064c8797c7d98ee8ab3ff320db21929626adf9e1816b5a116e8fb99
and its CLI SHA-256 was
ab8041c595fea0a9d65c3870c725714d2ab95723e7322a7c4cb9602ee4c61ff7.
The release ZIP remains unchanged; the comparison harness is in the later
source documentation branch.

Use Python 3.11+ in a clone containing this comparison script. Replace the
EXE path with the actual extracted release binary:

~~~powershell
New-Item -ItemType Directory -Force .local/compare
python scripts/benchmark_promotion.py PATH_TO_EXTRACTED/logslice.exe --work .local/compare --mib 128 --trials 7 --asset-sha256 58d0eff5a064c8797c7d98ee8ab3ff320db21929626adf9e1816b5a116e8fb99
~~~

The supplied archive hash is recorded as metadata; independently verify the
actual archive as above. The harness computes the executable hash, generates
and removes its own disposable fixture in the specified folder, enforces
128/256/384 MiB choices and 5/7/10 trials, and verifies each result rather than
just exit status. It discovers findstr, PowerShell 7 and optional ripgrep on
PATH (or use --pwsh/--rg pointing at an already installed trusted executable).
If a tool is unavailable it is not measured. A tool that starts but fails
causes the run to fail rather than produce a misleading timing.

[Synthetic raw trial data](benchmark-promotion-v100.json) ·
[Benchmark script](../scripts/benchmark_promotion.py) ·
[Stable and historical large-file validation](VALIDATION.md).
