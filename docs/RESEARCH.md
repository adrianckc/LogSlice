# Product research and scope

Research cutoff: 31 December 2026 (Asia/Hong_Kong). Upstream descriptions are facts about documented features, not independent proof of speed, adoption or the absence of alternatives.

| Existing tool | Documented strengths | When to use it instead |
|---|---|---|
| [Windows findstr](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/findstr) / [PowerShell Select-String](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.utility/select-string) | Standard Windows command-line and PowerShell line searches; PowerShell exposes structured matching objects | Quick local searches and existing scripts without new tooling |
| [klogg](https://klogg.filimonov.dev/) | Large-file GUI search, regex, matched context and follow/reload | Everyday interactive browsing and changing logs |
| [ripgrep](https://github.com/BurntSushi/ripgrep) | Fast portable literal/regex search, command-line scripting, JSON, byte offsets and compression input | Multi-file search, terminal workflows, flexible matching |
| [lnav](https://docs.lnav.org/en/stable/usage.html), [commands](https://docs.lnav.org/en/stable/commands.html) | Log formats, time ordering, SQL analysis, exports of marked/raw/anonymized views | Structured multi-source analysis |
| [LogViewPlus](https://www.logviewplus.com/docs/save.html), [bookmarks](https://www.logviewplus.com/docs/bookmark_commands.html) | Filter/export to multiple formats, analysis archives and bookmark workflows | Broad interactive log management |

**Evidence workflow hypothesis:** people already have good search, browsing and export tools. LogSlice is intentionally narrower: one stable file, exact byte-and-line ranges, full-source identity, minimal receipt default, explicit selection, independent verification. The public documentation reviewed does not establish that these alternatives have no equivalent verification feature. This is a product hypothesis, not evidence of exclusivity. No faster-than-ripgrep claim.

**SentinelTrace boundary:** leave acquisition, source correlation, investigation timeline, and incident findings to SentinelTrace. A LogSlice receipt may be a portable evidence input; it must not be represented as a verified attribution or case closure. Avoid adding continuous tail, compressed archive extraction, parsers, accounts, AI APIs, central storage or arbitrary third-party plugins merely to match competitors.

**Pilot gate:** ask consenting analysts to locate a synthetic error and transfer independently verifiable selected evidence, using existing tools versus LogSlice. Measure time, successful independent verification, unwanted disclosure and user errors; no completed pilot or demand claim in this RC.

**Measured follow-up (31 December 2026 HKT):** [published v1.0.0 comparison](BENCHMARK-COMPARISON.md) with native Windows findstr and PowerShell Select-String on one 128 MiB sparse ASCII fixture. Other tools remain documentation-only comparisons (ripgrep not available on PATH; GNU grep invocation refused by this executor; no installation). The comparison measures an equivalent user-level matching-line task, not identical parser/output or GUI workflows. No claim that LogSlice is generally faster or unique.
