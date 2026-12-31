# Security and limitations

LogSlice is a local single-source reviewer. Treat logs, patterns and receipt JSON as untrusted, but **use a stable authorized original and a trusted parent directory**; this is not an attacker-resistant filesystem sandbox or forensic acquisition utility.

| Risk | Stable supported defense / limitation |
|---|---|
| Huge lines, pathological patterns, hostile manifests | Strict 1 MiB raw-line, 256 KiB range, 2 MiB receipt, 4096-byte query and finite regex-memory/compilation limits. No backreferences/look-around. Bounded streaming and pages. |
| Control characters / misleading text | Terminal JSON escaping; WinForms visibly escaped controls. Search displays raw offsets and clipping markers. Exact review before opt-in content. |
| Source stale / changed | Local file identity checks (Windows handle file ID + size/mtime/creation time/ChangeTime/attributes; Unix inode/device and change time), strict Windows sharing (refuse unreliable handle ChangeTime), digest of full source at review and again at export. Read-only operations do not make atomic snapshots; concurrent malicious changes to path components or files remain outside trust boundary. |
| Remote or device paths, reparse links | Windows syntactic local drive/ADS/UNC guard, path-component and opened handle checks; Unix regular-file/no-follow check. Filesystem mount and OS sync client behavior are outside the app. |
| Output overwrite / interrupted publication | New destination only; same-directory staging synced first, then no-replace operation. Forced process termination may leave staging file; no automatically deleting arbitrary files. No weaker unsafe fallback. |
| Disclosure | No automatic text or paths in receipt default; exact content opt-in only. Shell history, stdout, file chooser state, page cache, remote filesystem clients, hashes and positions can still disclose information. No automatic redaction. |
| Forged receipt | Independent full-file and range verification checks byte consistency, not provenance. Excerpt-only explicitly does not verify original source or coordinate truth. Protect trusted receipt separately. |

Portable Windows EXEs are unsigned. Source build remaps local paths; archive literal-byte scans plus a SHA-256 sidecar are regression/integrity guards, not comprehensive secret/vulnerability scans. Lockfile inventory lists dependency crate checksums; a repository attestation, if generated and independently checked, establishes a build-workflow relationship, not that code is harmless.

Please report security issues through the repository's private security reporting option if enabled, otherwise provide minimal synthetic reproduction only. Never attach production logs, credentials or personal source data to a public issue.
