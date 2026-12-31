"""Release-mode locked Rust build with machine-local source paths remapped.

Run before assembling the portable binaries. Optional --offline uses an already
populated Cargo cache. Refuse user RUSTFLAGS rather than silently override them.
"""
from pathlib import Path
import argparse, os, subprocess

def main():
    p=argparse.ArgumentParser()
    p.add_argument("--offline",action="store_true")
    q=p.parse_args()
    env=os.environ.copy()
    if env.get("RUSTFLAGS") or env.get("CARGO_ENCODED_RUSTFLAGS"):
        p.error("unset RUSTFLAGS and CARGO_ENCODED_RUSTFLAGS before making a release")
    project=Path(__file__).resolve().parent.parent
    home=Path.home().resolve()
    cache=Path(env.get("CARGO_HOME",home/".cargo")).resolve()
    maps=[(home,"/build-home"),(project,"/logslice-source"),(cache,"/cargo-cache")]
    # Supply variants of separators used by Cargo and the compiler. Most-specific
    # mapping is last, so it takes priority when the path starts with two prefixes.
    pairs=list(dict.fromkeys((form,dst) for path,dst in maps for form in (str(path),path.as_posix())))
    env["CARGO_ENCODED_RUSTFLAGS"]="\x1f".join("--remap-path-prefix="+src+"="+dst for src,dst in pairs)
    argv=["cargo","build","--release","--locked"]
    if q.offline: argv.append("--offline")
    subprocess.run(argv,cwd=project,env=env,check=True)
if __name__=="__main__":main()