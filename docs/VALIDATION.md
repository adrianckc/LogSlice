# v1.1.0 verification scope

The opt-in candidate's independent historical synthetic performance and failure evidence are retained in [GUI iteration 2](GUI-SESSION-ITERATION2.md). The exact v1.1.0 candidate/main Windows and Linux CI must run the same Rust, CLI, session protocol, archived package, native hidden GUI and lifecycle checks. The new smoke renders disabled dark English and Traditional Chinese checkbox labels in actual WinForms bitmaps and checks light/enabled/high-contrast paint policy. Physical high-contrast and screen-reader testing are not implied. The package and executable versions must all be 1.1.0. The actual successful CI and attestation are specific to the tested commit and are not claimed by this document alone.

# v1.0.0 supported-scope validation

## Published Stable follow-up: bounded search comparison (31 December 2026 HKT)

The exact public v1.0.0 portable ZIP was checked against its SHA-256 sidecar
(58d0eff5a064c8797c7d98ee8ab3ff320db21929626adf9e1816b5a116e8fb99).
An independently extracted published CLI, native Windows findstr and PowerShell
Select-String each returned all three expected line numbers on 128 MiB of
deterministic ASCII synthetic input, in seven randomized warm-style trials each.
LogSlice also passed full byte/line count, original offsets, source and disjoint
range hashes, and independent receipt verification.
[Method, limitations, raw measurements and reproduction](BENCHMARK-COMPARISON.md).
This is not a cold-cache, production-log, ripgrep or GUI comparison. The RC
large-file results below are historical and were not rerun.

## Stable delta (31 December 2026 HKT)

Built from published RC commit `55ebd534842a7b5e2a6192fbee8a615501b981c4`. Actual RC tagged Windows ZIP SHA-256 `f23a2971fa49ba74262a9754597b9fe461dd95ebd9c2677190a1eef27e04958a` was independently downloaded/verified. Its extracted hidden WinForms smoke completed. An exact two-range RC receipt then verified with the Stable CLI and independent Python verifier. This is a clean scratch extraction, not an isolated clean OS.

Published RC tagged [CI run](https://github.com/adrianckc/LogSlice/actions/runs/52914987532) had all three jobs successful. [Actual Linux job](https://github.com/adrianckc/LogSlice/actions/runs/52914987532/job/163821220870) logged 17 applicable Rust tests, 42 legacy + 86 v2 CLI assertions, including real symlink input, symlink output-parent and hardlink output-alias refusals, no skips. The Stable candidate must independently pass its own hosted jobs before release.

| Stable local check | Result |
|---|---|
| Locked build, formatting, Clippy | Passed |
| Rust tests and CLI oracles | 19 Rust, 42 legacy + 88 v2; new same-size edit with ordinary modification time restored invalidated metadata stamp in CLI and actual hidden GUI cache-revisit regression. On Windows the stamp queries handle ChangeTime/CreationTime/attributes as well as identity and size/mtime. |
| Bilingual dark/light GUI | Real WinForms child operations; English and HK Traditional Chinese static labels/accessibility names and dark palette checks passed. Language resets cached results and review. High-contrast mode has priority. |
| Keyboard | Hidden dispatch through actual WinForms KeyDown handler for F3, Shift+F3, Ctrl+R and Esc; successful page, cached page, review and cancellation flows. Accessible action names and tab-stop properties checked. This is handler dispatch, not physical-keyboard or screen-reader validation. |
| Native picker attempt | Real downloaded RC executable opened in fresh scratch; a scoped PID-only UI Automation attempt could not find Choose Log in the executor session and was stopped; native open/save dialog interaction is **not** claimed. Hidden end-to-end tests use explicitly supplied synthetic paths. |
| GUI performance | Hidden stable keyboard smoke: cached previous/next 62.778/78.168 ms (2 observations); actual child cancellation 62.268 ms; parent peak 49,430,528 bytes and largest child peak 5,705,728 bytes over thirteen measured children, upper bound from individual peaks 55,136,256 bytes (not simultaneous tree RSS). |
| DPI | App manifest is system-DPI-aware; inspected nonactivating off-screen render of actual WinForms controls at 96 DPI [100% English/light](demo.png) and [simulated 150% zh-HK/dark](demo-dark-zh-HK.png). No OS-wide DPI setting was changed. Physical 150% monitor, per-monitor switching and full accessibility/user pilot remain untested. |
| Large file performance | Scanner inner loop and receipt range schema remain unchanged since RC; change-time metadata checks occur at source boundaries. Historical 1/10/20 GiB RC results below preserved as RC results, not new Stable 20 GiB measurements. Stable targeted correctness, cache, 128 MiB GUI cancellation and compatibility tests were run instead. |
| Remaining | Unsigned Windows binaries; no true cold-cache/third-party speed comparison, real production logs, hostile directory guarantee, Windows privileged junction/hardlink fixture test, fully manual visible UI pilot or arbitrary sparse line index. |

Stable machine-readable evidence: [CLI](validation-v2.json), [GUI](gui-validation.json), [off-screen layout](gui-layout-validation.json), [published RC compatibility](rc-published-validation.json). New artifact hashes and hosted CI/provenance are verified separately for the exact Stable release; a local test is not hosted CI.

---

# Historical v1.0.0-rc.1 validation (before Stable metadata/UI additions)


Local reference: Windows x64, 31 December 2026 HKT; Rust/Cargo 1.101.0, Python 3.14.0, local filesystem/OS-managed page cache. Only deterministic synthetic data. This document describes local evidence, not hosted CI or a Stable declaration.

| Check | Candidate evidence |
|---|---|
| Locked build, rustfmt, all-target Clippy with warnings denied | Passed locally |
| Rust integration tests | 19/19 (14 legacy + five v2; one v2 test exercises 128 deterministic random-byte inputs, where failure must never produce the complete event) |
| Existing and independent new CLI assertions | 42/42 legacy, 87/87 v2, including Python's independent byte/hash verifier, malformed input, BOM UTF16 and exact coordinates, late matches, regex, bounded pages, stale whole-source detection, v1/v2, default privacy, mutation, and atomic same-destination race |
| Windows alternate streams, UNC and device paths | Refused; open writer refused in legacy test. Actual Windows symlink, hard-link and junction creation was denied by host, and no mapped remote drive was mounted; not claimed as executed. Linux CI has actual link tests when creation permitted. |
| Local CLI cancellation | Child killed after first returned row, no end event; elapsed 1.734 ms in synthetic run (not a general end-to-end GUI guarantee) |
| Native Windows | Hidden WinForms used real CLI children: BOM UTF16 search first and subsequent pages, cached page revisits, two ranges, digest-only and opt-in exact-content exports, full verification, stale source refusal. The historical nonactivating off-screen synthetic render is [shown here](https://github.com/adrianckc/LogSlice/blob/v1.0.0-rc.1/docs/demo.png); actual controls were rendered, but no manual visible picker/DPI/accessibility acceptance is claimed. Hidden real child cancellation 31.788 ms; provisional grid/source state cleared. Cached previous/next 78.920/77.897 ms (two visits only); desktop single-process peak 47,325,184 bytes and maximum measured child peak 5,693,440 bytes across ten observed children; sum-of-individual-peaks upper bound 53,018,624 bytes, not simultaneous tree RSS. See the metrics retained in the [published RC source](https://github.com/adrianckc/LogSlice/blob/v1.0.0-rc.1/docs/gui-validation.json). |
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

Raw records: [1 GiB randomized](benchmark-rc-1gib.json), [10 GiB sparse](benchmark-rc-10gib.json), [20 GiB dense](benchmark-rc-20gib-dense.json). CLI assertion lists: [legacy](cli-validation.json), [RC v2](https://github.com/adrianckc/LogSlice/blob/v1.0.0-rc.1/docs/validation-v2.json).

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
