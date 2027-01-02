"""Create a bounded, wholly synthetic fixture for hidden session cancellation tests."""
from pathlib import Path
import sys

dest=Path(sys.argv[1])
# 256 MiB, 256 planted matching lines; no untrusted source data.
hit=b"SPARSE_HIT "+b"."*(1024-len(b"SPARSE_HIT ")-1)+b"\n"
miss=b"NO_MATCH "+b"."*(1024-len(b"NO_MATCH ")-1)+b"\n"
block=hit+miss*1023
assert len(block)==1024*1024
with dest.open("xb") as f:
    for _ in range(256):
        f.write(block)
assert dest.stat().st_size==256*1024*1024
