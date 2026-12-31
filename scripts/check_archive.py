"""Check portable ZIP integrity and absence of common private build-path markers.

A literal-byte audit is a regression guard for accidental compiler paths, not
a proof that the archive is free of all secrets or personally identifying data.
Only ZIPs produced by this project should be opened by this script.
"""
import argparse, os, re, zipfile
from pathlib import Path

def main():
    p=argparse.ArgumentParser()
    p.add_argument("archive",type=Path)
    p.add_argument("--forbid",action="append",default=[],
                   help="optional additional literal string to reject")
    args=p.parse_args()
    project=Path(__file__).resolve().parent.parent
    home=Path.home().resolve()
    cache=Path(os.environ.get("CARGO_HOME",home/".cargo")).resolve()
    roots=[home,project,cache]
    literals=sorted(set([*args.forbid,*[s for path in roots for s in (str(path),path.as_posix())]]))
    patterns=[]
    for s in literals:
        if not s or len(s)<4: p.error("source paths and forbidden strings must have >=4 characters")
        for enc in ("utf-8","utf-16le","utf-16be"):
            patterns.append(s.lower().encode(enc))
    with zipfile.ZipFile(args.archive) as z:
        if z.testzip() is not None: raise SystemExit("ZIP CRC failure")
        bad=[]
        for info in z.infolist():
            if info.file_size>16*1024*1024:
                raise SystemExit("archive entry exceeds portable package size cap")
            b=z.read(info.filename).lower()
            name=info.filename.lower().encode("utf-8")
            if any(mark in b or mark in name for mark in patterns):
                bad.append(info.filename)
        if bad: raise SystemExit("Private build-path marker in ZIP entries: "+", ".join(bad))
        print(f"PASS: {len(z.infolist())} ZIP entries, CRC and literal build-path scan (UTF-8, UTF-16LE/BE)")
if __name__=="__main__":main()