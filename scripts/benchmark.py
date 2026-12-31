"""Deterministic fixed-width UTF-8 1 GiB search; no real user logs or downloads.

Usage: python scripts/benchmark.py target/release/logslice[.exe] --work EXISTING_DIR
Windows peak working set collected from the actual child handle, not the generator.
"""
import argparse,ctypes,hashlib,json,os,platform,subprocess,tempfile,time
from pathlib import Path
WIDTH=1024; N=1024*1024
LOC=(37,524289,N-11)
def make(p):
    ordinary=b"INFO synthetic "+b"."*(WIDTH-16)+b"\n"
    hit=b"TRACE_EXPECTED "+b"."*(WIDTH-16)+b"\n"
    assert len(ordinary)==len(hit)==WIDTH
    with open(p,"xb") as f:
        block=ordinary*1024
        for n in range(N//1024):
            base=n*1024
            if any(base<i<=base+1024 for i in LOC):
                b=bytearray(block)
                for i in LOC:
                    if base<i<=base+1024:
                        j=(i-base-1)*WIDTH;b[j:j+WIDTH]=hit
                f.write(b)
            else:f.write(block)
def peak(p):
    if os.name!="nt":return None
    from ctypes import wintypes as w
    class PMC(ctypes.Structure):
        _fields_=[("cb",w.DWORD),("fault",w.DWORD)]+[(x,ctypes.c_size_t) for x in ("peak","ws","qpp","qp","qnp","qn","page","max_page")]
    z=PMC();z.cb=ctypes.sizeof(z)
    fn=ctypes.WinDLL("psapi",use_last_error=True).GetProcessMemoryInfo
    fn.argtypes=[w.HANDLE,ctypes.POINTER(PMC),w.DWORD];fn.restype=w.BOOL
    if not fn(w.HANDLE(int(p._handle)),ctypes.byref(z),z.cb):raise ctypes.WinError(ctypes.get_last_error())
    return z.peak
def main():
    ap=argparse.ArgumentParser();ap.add_argument("exe",type=Path);ap.add_argument("--work",type=Path,required=True);args=ap.parse_args()
    exe=args.exe.resolve();r=[]
    with tempfile.TemporaryDirectory(dir=args.work) as d:
        p=Path(d)/"fixture.log";make(p);assert p.stat().st_size==1<<30
        for i in range(3):
            start=time.perf_counter()
            child=subprocess.Popen([str(exe),"search",str(p),"TRACE_EXPECTED","--limit","5","--context","0"],stdout=subprocess.PIPE,stderr=subprocess.PIPE)
            out,err=child.communicate(timeout=240);end=time.perf_counter();assert child.returncode==0,err
            data=json.loads(out)
            actual=[(x["line"],x["byte_start"],x["byte_end"]) for x in data["rows"]]
            assert actual==[(n,(n-1)*WIDTH,n*WIDTH) for n in LOC] and data["scan_complete"] and data["lines_scanned"]==N and data["bytes_scanned"]==1<<30
            r.append({"trial":i+1,"seconds":round(end-start,5),"process_peak_working_set_bytes":peak(child)})
        # Cross-check a middle three-line receipt against Python's independent hashlib.
        middle=LOC[1];a=middle-1;b=middle+1
        with p.open("rb") as f: whole=hashlib.file_digest(f,"sha256").hexdigest()
        with p.open("rb") as f:
            f.seek((a-1)*WIDTH); slice_hash=hashlib.sha256(f.read(3*WIDTH)).hexdigest()
        receipt=p.parent/"selected.json";ops=[]
        for name,argv in [("view",["view",p,a,b]),("export",["export",p,a,b,slice_hash,receipt]),("verify",["verify",p,receipt])]:
            start=time.perf_counter();child=subprocess.Popen([str(exe),*map(str,argv)],stdout=subprocess.PIPE,stderr=subprocess.PIPE)
            out,err=child.communicate(timeout=240);elapsed=time.perf_counter()-start
            assert child.returncode==0,err; response=json.loads(out)
            assert response["range_sha256"]==slice_hash
            ops.append({"operation":name,"seconds":round(elapsed,5),"process_peak_working_set_bytes":peak(child)})
        manifest=json.loads(receipt.read_bytes())
        assert manifest["source_sha256"]==whole and manifest["source_bytes"]==1<<30 and manifest["byte_start"]==(a-1)*WIDTH and manifest["byte_end"]==b*WIDTH and "selected_utf8" not in manifest
        print(json.dumps({"receipt_workflow":ops,"receipt_bytes":receipt.stat().st_size,"whole_sha256":whole,"selected_sha256":slice_hash,"system":platform.system(),"arch":platform.machine(),"fixture_bytes":1<<30,"lines":N,"line_bytes":WIDTH,"expected_matches":LOC,"validation":"exact line/start/end plus complete byte count; all trials passed","operation":"single file literal search, full scan, zero context; JSON output included; child only","cache":"OS-managed, just-written synthetic file; no cold-cache or storage throughput claim","runs":r},indent=2))
if __name__=="__main__":main()
