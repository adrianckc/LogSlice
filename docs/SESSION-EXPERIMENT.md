# Historical experimental local session checkpoints (not the stable/default interface)

This records the initial CLI-only experiment. For the later opt-in GUI and source-only cache verification request, see [iteration 2](GUI-SESSION-ITERATION2.md).

This independent candidate does not change the GUI or the normal `scan` / `scan-stdin` interface. The prototype is deliberately opt-in, local-only, read-only, and uses no on-disk index or history. It is not an approved release.

Example protocol (input is UTF-8 JSON records, each newline terminated, maximum 32 KiB per record):

    logslice scan-session-stdin FILE --take 20 --context 5
    {"query":"EXAMPLE"}
    {"skip":20}
    {"skip":40}

The first request scans the entire source with the existing validation and matcher. Subsequent requests use a bounded in-memory index of exact line boundaries, preceding line counts and matched-line counts (8 MiB minimum spacing, at most 65,536 checkpoints); the query, match options and source path cannot change within a session. Every page reopens the regular local file and revalidates the same source metadata stamp before and after reading. It returns the same full-source logical counts and source stamp as the normal scan. On indexed pages, `bytes_scanned` denotes the logically scanned and validated source in that session, not physical bytes reread for that page. Only the first full scan emits progress events. A consumer must treat rows as provisional until a successful end event and discard the page on errors.

The metadata check does not claim a whole-source content hash or absolute protection against privileged timestamp manipulation. Exact preview/seal/check remain independent whole-source cryptographic checks, unchanged. On source change, restart with a fresh session. EOF closes the process; malformed, excessive, incomplete or unknown-field JSON messages fail closed. Queries and checkpoints are not serialized to disk. Checkpoints may reach their cap on exceptionally huge sources; scanning from the last retained checkpoint remains correct but speed gains may diminish. The old CLI remains an independent fallback.

GUI wiring, process lifecycle/cancellation and Windows/Linux parity must be reviewed separately before the candidate can be used by default. No stable or remote repository changes were made by the local experiment.

