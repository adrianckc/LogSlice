# LogSlice v1.1.0 — supported scope

- Preserves all v1.0.0 default search, bounded I/O, source checks, exact review and receipt semantics below.
- Adds an **experimental**, explicitly opt-in bounded in-memory paging session. The default full scan remains unchanged; every cached or indexed page checks the source identity and subsequent whole-source review still hashes all bytes. No persistent index, external service or implicit inclusion of raw text.
- Corrects dark disabled checkbox text contrast while retaining native behavior, glyph, enabled/light/high-contrast painting, and accessibility names. The independent Windows package smoke checks actual disabled-label bitmap coverage in English and Traditional Chinese and policy selection for enabled/light/high-contrast.
- Historical performance results are from the independently frozen candidate, not from a new physical-disk or universal benchmark. See [iteration 2](GUI-SESSION-ITERATION2.md) and exact commit's Windows/Linux CI, artifact provenance and checksum for release verification. No Linux GUI, actual physical high-DPI, screen-reader or third-party analyst pilot claim. Portable EXEs remain unsigned.

## v1.0.0 historical supported scope


- Streaming large local UTF-8/BOM UTF-16 pages with context, bounded literal/regex search and original byte positions.
- Six-page local memory cache; Windows creation/ChangeTime/attributes now form part of each source stamp. Same-size edits with restored mtime invalidate cached pages in our regression. No persistent or sparse line index.
- Whole-source preview and independently verified multi-range v2 receipts; no-overwrite publication; metadata-only default, exact bytes/text opt-in, v1 compatibility and independent Python verifier.
- Windows light/dark palettes, English/HK Traditional Chinese labels, accessible control names and keyboard commands (system DPI awareness; visual tests at actual 96 DPI and simulated 150% geometry).
- Schema, dependency inventory, path-remapped builds and portable archive checks. See [validation](VALIDATION.md), which separates Stable delta from RC 1/10/20 GiB synthetic benchmarks and remaining test limitations.

Unsigned executable; no legal provenance/chain-of-custody, source authenticity, manual visible native picker/physical high-DPI/screen-reader pilot or actual cold-cache certification. Verify the ZIP SHA-256 and actual released GitHub workflow provenance separately.
