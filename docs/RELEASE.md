# v0.1.0 Preview

- Windows x64 offline desktop viewer plus Rust CLI, local search, bounded row previews with exact coordinates.
- Explicit receipt export (no text/paths by default); verification checks the whole source and selected bytes.
- Windows Forms native file pickers, cancellable child, optional content sharing only after range preview.
- This is a Preview, not a signed installer or a forensic chain-of-custody platform. See the README and validation record for supported input and test limits.
- Download the Windows ZIP and matching .sha256. Compare via `Get-FileHash .\LogSlice-0.1.0-windows-x64.zip -Algorithm SHA256`; same-channel digest is an integrity check, not a publisher signature.
