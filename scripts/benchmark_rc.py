"""Bounded, staged synthetic benchmark for the RC. No cache clearing or live logs.

--size 1 with --baseline <v0.1 binary>: randomized repeated warm-style comparison
--size 10 or 20: one complete page scan and v2 review/seal/check
All fixture files live under a fresh owned TemporaryDirectory, one size at a time.
"""
from pathlib import Path
import argparse, hashlib, json, os, platform, random, shutil, statistics, subprocess, tempfile, threading, time
from benchmark import peak

WIDTH=1024
ORDINARY=b"INFO synthetic "+b"."*(WIDTH-16)+b"\n"
HIT=b"TRACE_EXPECTED "+b"."*(WIDTH-16)+b"\n"

def fixture(path,n,dense):
    loc=(37,n//2+1,n-11)
    ordinary=(HIT if dense else ORDINARY)*1024
    with path.open("xb") as f:
        for i in range(n//1024):
            base=i*1024
            if not dense and any(base<x<=base+1024 for x in loc):
                block=bytearray(ordinary)
                for x in loc:
                    if base<x<=base+1024:
                        p=(x-base-1)*WIDTH;block[p:p+WIDTH]=HIT
                f.write(block)
            else:f.write(ordinary)
    assert path.stat().st_size==n*WIDTH
    return loc

def measure(exe,args,stream=False):
    start=time.perf_counter();first=None;lines=[]
    with tempfile.TemporaryFile() as errors:
        p=subprocess.Popen([str(exe),*map(str,args)],stdout=subprocess.PIPE,stderr=errors)
        def collect():
            nonlocal first
            for line in p.stdout:
                if stream and first is None and b'"event":"row"' in line:first=time.perf_counter()-start
                lines.append(line)
        reader=threading.Thread(target=collect,daemon=True);reader.start()
        try:p.wait(timeout=480)
        except subprocess.TimeoutExpired:p.kill();p.wait();raise
        finally:reader.join(timeout=5)
        stop=time.perf_counter()
        if reader.is_alive():raise RuntimeError("output reader did not finish")
        errors.seek(0);err=errors.read()
        if p.returncode:raise RuntimeError((p.returncode,err[:500]))
        memory=peak(p)
    output=b"".join(lines)
    metric={"wall_seconds":round(stop-start,6),"child_peak_working_set_bytes":memory}
    if first is not None:metric["first_row_seconds"]=round(first,6)
    return ( [json.loads(x) for x in output.splitlines()] if stream else json.loads(output) ),metric

def summarize(metrics):
    sorted_seconds=sorted(v["wall_seconds"] for v in metrics)
    return {"trials":len(metrics),"median_seconds":statistics.median(sorted_seconds),"p95_seconds":sorted_seconds[(95*len(metrics)+99)//100-1],"maximum_peak_working_set_bytes":max(x["child_peak_working_set_bytes"] or 0 for x in metrics),"raw_trials":metrics}

def main():
    a=argparse.ArgumentParser()
    a.add_argument("exe",type=Path);a.add_argument("--work",type=Path,required=True)
    a.add_argument("--size",type=int,choices=[1,10,20],required=True)
    a.add_argument("--dense",action="store_true")
    a.add_argument("--baseline",type=Path)
    args=a.parse_args();exe=args.exe.resolve();size=args.size<<30;n=size//WIDTH
    if args.baseline and (args.size!=1 or args.dense):a.error("baseline comparison uses 1 GiB sparse fixture")
    if shutil.disk_usage(args.work).free<size+(2<<30):a.error("requires room for selected fixture plus 2 GiB headroom")
    with tempfile.TemporaryDirectory(dir=args.work) as d:
        path=Path(d)/"synthetic.log";loc=fixture(path,n,args.dense)
        hits=n if args.dense else len(loc);offset=n-5 if args.dense else 0
        expected=list(range(n-4,n+1)) if args.dense else list(loc)
        def stream_case():
            events,m=measure(exe,["scan",path,"TRACE_EXPECTED","--take",5,"--skip",offset,"--context",0],True)
            end=events[-1];rows=[x["row"] for x in events if x["event"]=="row" and x["row"]["page_hit"]]
            assert end["scan_complete"] and end["bytes_scanned"]==size and end["lines_scanned"]==n and end["total_hits"]==hits
            assert [(r["line"],r["byte_start"],r["byte_end"],r["match_byte_start"],r["match_byte_end"]) for r in rows]==[(v,(v-1)*WIDTH,v*WIDTH,(v-1)*WIDTH,(v-1)*WIDTH+len("TRACE_EXPECTED")) for v in expected]
            return m
        meta={"version":subprocess.check_output([str(exe),"--version"],text=True).strip(),"system":platform.system(),"arch":platform.machine(),"fixture_bytes":size,"rows":n,"row_bytes":WIDTH,"matches":hits,"page_offset":offset,"expected_page_lines":expected,"cache":"OS-managed after fixture generation; repeated trials are warm-style, not verified cold-cache measurements; no OS cache manipulation"}
        if args.baseline:
            baseline=args.baseline.resolve();meta["baseline_version"]=subprocess.check_output([str(baseline),"--version"],text=True).strip()
            schedule=["v0.1","rc-legacy","rc-stream"]*20;random.Random(12345).shuffle(schedule);samples={x:[] for x in ("v0.1","rc-legacy","rc-stream")}
            for label in schedule:
                if label=="rc-stream":m=stream_case()
                else:
                    tool=baseline if label=="v0.1" else exe
                    out,m=measure(tool,["search",path,"TRACE_EXPECTED","--limit",5,"--context",0])
                    assert out["scan_complete"] and out["matched_lines"]==hits and [(x["line"],x["byte_start"],x["byte_end"]) for x in out["rows"]]==[(v,(v-1)*WIDTH,v*WIDTH) for v in expected]
                samples[label].append(m)
            meta["comparison"]={k:summarize(v) for k,v in samples.items()}
            base=meta["comparison"]["v0.1"]["median_seconds"]
            meta["rc_legacy_median_ratio"]=meta["comparison"]["rc-legacy"]["median_seconds"]/base
            meta["rc_stream_median_ratio"]=meta["comparison"]["rc-stream"]["median_seconds"]/base
        else:meta["scan"]=stream_case()
        # Independent whole-source and exact raw hashes of disjoint ranges.
        a=n//2+1;b=n
        with path.open("rb") as f: whole=hashlib.file_digest(f,"sha256").hexdigest()
        with path.open("rb") as f:
            selected=[]
            for value in (a,b):
                f.seek((value-1)*WIDTH);selected.append(hashlib.sha256(f.read(WIDTH)).hexdigest())
        spec=f"{a},{b}";out=Path(d)/"receipt.json"
        review,m=measure(exe,["preview-ranges",path,spec]);meta["preview"]=m
        assert review["source_sha256"]==whole
        assert [x["range_sha256"] for x in review["ranges"]]==selected
        sealed,m=measure(exe,["seal",path,spec,review["preview_token"],out]);meta["seal"]=m;assert sealed["created"]
        r=json.loads(out.read_bytes());assert r["source_sha256"]==whole and [x["range_sha256"] for x in r["ranges"]]==selected and all("exact" not in x for x in r["ranges"])
        assert [(x["byte_start"],x["byte_end"]) for x in r["ranges"]]==[((v-1)*WIDTH,v*WIDTH) for v in (a,b)]
        checked,m=measure(exe,["check",path,out]);meta["verify"]=m;assert checked["verified"]
        meta["receipt_bytes"]=out.stat().st_size
        meta["oracle"]="all complete scans, page raw positions, full SHA-256, disjoint range SHA-256/coordinates and re-verification matched independent expectations"
        print(json.dumps(meta,indent=2))
if __name__=="__main__":main()
