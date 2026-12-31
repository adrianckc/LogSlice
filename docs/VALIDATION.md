# v1.0.0-rc.1 validation

Local reference: Windows x64, 31 December 2026 HKT; Rust/Cargo 1.101.0, Python 3.14.0, local filesystem/OS-managed page cache. Only deterministic synthetic data. This document describes local evidence, not hosted CI or a Stable declaration.

| Check | Candidate evidence |
|---|---|
| Locked build, rustfmt, all-target Clippy with warnings denied | Passed locally |
| Rust integration tests | 19/19 (14 legacy + five v2; one v2 test exercises 128 deterministic random-byte inputs, where failure must never produce the complete event) |
| Existing and independent new CLI assertions | 42/42 legacy, 87/87 v2, including Python's independent byte/hash verifier, malformed input, BOM UTF16 and exact coordinates, late matches, regex, bounded pages, stale whole-source detection, v1/v2, default privacy, mutation, and atomic same-destination race |
| Windows alternate streams, UNC and device paths | Refused; open writer refused in legacy test. Actual Windows symlink, hard-link and junction creation was denied by host, and no mapped remote drive was mounted; not claimed as executed. Linux CI has actual link tests when creation permitted. |
| Local CLI cancellation | Child killed after first returned row, no end event; elapsed 1.734 ms in synthetic run (not a general end-to-end GUI guarantee) |
| Native Windows | Hidden WinForms used real CLI children: BOM UTF16 search first and subsequent pages, cached page revisits, two ranges, digest-only and opt-in exact-content exports, full verification, stale source refusal. The nonactivating off-screen synthetic render is [shown here](demo.png); actual controls were rendered, but no manual visible picker/DPI/accessibility acceptance is claimed. Hidden real child cancellation 31.788 ms; provisional grid/source state cleared. Cached previous/next 78.920/77.897 ms (two visits only); desktop single-process peak 47,325,184 bytes and maximum measured child peak 5,693,440 bytes across ten observed children; sum-of-individual-peaks upper bound 53,018,624 bytes, not simultaneous tree RSS. See [GUI metrics](gui-validation.json). |
| Repeated warm-style performance regression | Passed the ≤15% median target on equivalent 1 GiB sparse fixture |
| 10 and 20 GiB | Both exact seeded and dense full scans, exact page byte/line boundaries, 2 disjoint ranges, Python-independent source/range SHA-256 matched |
| True cold-cache / competing apps / real production logs / user pilot / signed EXE | Not tested |
| Hosted Windows/Linux / provenance | Check actual published workflow/attestations; this local test does not prove them |

## 1 GiB reproducible comparison

Exact 1,073,741,824 bytes, 1,048,576 × 1,024-byte rows, three known matches. 20 randomized runs each; legacy search and streaming scan with equivalent literal, context=0, limit/page size 5. All read to EOF; first row streams before EOF in RC. OS page cache not forcibly cleared. Child Windows process peak working set excludes parent, system page cache and other apps.

| Build / search mode | Median wall seconds | p95 seconds | Maximum child peak bytes |
|---|---:|---:|---:|
| v0.1 verified binary, search | 0.206530 | 0.259706 | 4,714,496 |
| RC legacy search | 0.215668 | 0.261686 | 4,976,640 |
| RC new streaming scan | 0.203194 | 0.248173 | 5,038,080 |

Legacy compatibility command +4.4% median; new scan −1.6% median relative to tested v0.1. Treat differences as specific to this fixture, not a universal speedup. Stream first result ranged 10.7–15.2 ms. No cross-tool performance claims.

## Staged large synthetic fixtures

| Size / density | Exact total hits | Page | Full scan (s) | Peak CLI working set (bytes) |
|---|---:|---|---:|---:|
| 10 GiB sparse | 3 | all | 1.864418 | 5,029,888 |
| 20 GiB dense | 20,971,520 | last five | 3.749625 | 5,013,504 |

These fixtures were written locally immediately before use and processed one at a time, with no OS cache manipulation. For 10 GiB first returned row was 12.8 ms. The 20 GiB dense test deliberately requested the **last** page, so first returned row was 3.743 s (not a latency failure for an available early hit). Both passed the default 64 MiB CLI memory target. The full-source-review/export/verify workflow read the actual whole source and two disjoint single-line ranges, and matched the independent Python SHA-256 calculations and coordinates.

| Size | Review (s) | Seal (s) | Verify (s) | Digest-only v2 JSON bytes |
|---|---:|---:|---:|---:|
| 1 GiB | 0.575782 | 0.589575 | 0.605950 | 699 |
| 10 GiB | 5.660336 | 5.631438 | 5.616083 | 708 |
| 20 GiB | 11.270794 | 11.554508 | 11.176148 | 712 |

The staged fixture directories were removed after completion. None is distributed. These timings/peaks are measured from actual child processes with bounded output, not estimates and not storage throughput benchmarks. Different storage, contention, encoding, subject width and regex complexity change results.

Raw records: [1 GiB randomized](benchmark-rc-1gib.json), [10 GiB sparse](benchmark-rc-10gib.json), [20 GiB dense](benchmark-rc-20gib-dense.json). CLI assertion lists: [legacy](cli-validation.json), [v2](validation-v2.json).

## Reproduce

Build the remapped release binary. Python 3.11+; use explicit test directory with sufficient space. Don't overlap large trials or clear OS caches on a working device.

~~~powershell
New-Item -ItemType Directory -Force target/benchmark
python scripts/benchmark_rc.py target/release/logslice.exe --work target/benchmark --size 1 --baseline PATH_TO_VERIFIED_V0_1_EXE
python scripts/benchmark_rc.py target/release/logslice.exe --work target/benchmark --size 10
python scripts/benchmark_rc.py target/release/logslice.exe --work target/benchmark --size 20 --dense
~~~

The first run executes 60 total randomized scans, then a review/seal/check. Larger sizes run once each. The harness refuses insufficient disk headroom and owns its temporary fixture folder. Earlier Preview record: [v0.1 validation](VALIDATION-v0.1.md).

A package artifact is independently checked after assembly and extraction. The final archive's exact SHA-256 is recorded by the matching sidecar rather than self-referentially inside the ZIP.
