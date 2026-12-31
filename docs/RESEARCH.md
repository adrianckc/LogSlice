# Why a log slice, rather than another fast grep?

Research cutoff: 31 December 2026 (Hong Kong). These are technical comparisons, not market-share or adoption estimates.

| Existing option | Already solves | When to use it instead |
| --- | --- | --- |
| [klogg, upstream README](https://github.com/variar/klogg#readme) | Reads large logs directly; regex and context views, follow/reload. Its authors say it can handle 10+ GB. | Browsing huge or changing logs, regular expressions, interactive navigation. This project has not independently reproduced their size claim. |
| [ripgrep, upstream README](https://github.com/BurntSushi/ripgrep#readme) | Fast line-oriented regex and fixed-string search, multi-file workflows and shell integration. | Ad hoc search, recursive queries, regex. LogSlice's literal search is not a ripgrep replacement. |
| Plain copy/paste | Small excerpts can be sent immediately. | Informal reading when the precise byte range and later re-verification don't matter. |

**Product hypothesis, not proven demand:** hashing a chosen excerpt and its parent file while recording line numbers and byte offsets removes a manual evidence handoff step. The recipient with the original file can independently reproduce the exact range. Sending text is optional; no upload or central service is needed.

**Pass/fail bar for this Preview:** the complete workflow must work on a synthetic GiB log with bounded memory, preserve source bytes and CRLF, detect edits inside *and outside* the selected range, and withhold content by default. Runtime measurement is local, not a faster-than-competitors claim. A useful next study would give analysts the same excerpt handoff task in their normal tools and LogSlice; compare successful verification, elapsed human time and unnecessary information disclosed.

**Boundary:** one stable source. No cross-source timeline, attribution, incident verdict, signed chain of custody, regex, decompression, continuous live tail, EVTX or ETL ingestion.
