"""Compare equivalent sparse, case-sensitive ASCII matching-line tasks locally.
No installation/cache manipulation, real logs or large workload. Uses published binary.
Python 3.11+; Windows for findstr/peak working set. Run with existing local work dir.
"""
from pathlib import Path
import argparse, hashlib, json, os, platform, random, re, shutil, statistics, subprocess, tempfile, time
from benchmark import peak
from benchmark_rc import fixture

TOKEN = "TRACE_EXPECTED"
WIDTH = 1024

def invoke(cmd, timeout=120):
    start = time.perf_counter()
    p = subprocess.Popen(list(map(str,cmd)), stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    try:
        out, err = p.communicate(timeout=timeout)
    except subprocess.TimeoutExpired:
        p.kill(); p.communicate(); raise
    elapsed = time.perf_counter() - start
    if p.returncode:
        raise RuntimeError(f"command failed: exit {p.returncode}: {err[:400]!r}")
    return out, {"seconds": round(elapsed,6), "peak_working_set_bytes": peak(p)}

def summary(xs):
    ordered = sorted(x["seconds"] for x in xs)
    return {"trials": len(xs), "median_seconds": statistics.median(ordered),
            "min_seconds": ordered[0], "max_seconds": ordered[-1],
            "max_child_peak_working_set_bytes": max((x["peak_working_set_bytes"] or 0 for x in xs)),
            "raw_trials": xs}

def main():
    a=argparse.ArgumentParser()
    a.add_argument("exe",type=Path)
    a.add_argument("--work",type=Path,required=True)
    a.add_argument("--mib",type=int,choices=(128,256,384),default=128)
    a.add_argument("--trials",type=int,choices=(5,7,10),default=7)
    a.add_argument("--pwsh",type=Path)
    a.add_argument("--rg",type=Path)
    a.add_argument("--asset-sha256",default=None,type=lambda x: x.lower())
    args=a.parse_args()
    exe=args.exe.resolve(strict=True); size=args.mib<<20; n=size//WIDTH
    if args.asset_sha256 and not re.fullmatch("[0-9a-f]{64}",args.asset_sha256):a.error("invalid asset SHA-256")
    if shutil.disk_usage(args.work).free < size+(1<<30):a.error("not enough fixture headroom")
    powershell=args.pwsh or shutil.which("pwsh")
    findstr=shutil.which("findstr")
    rg=args.rg or shutil.which("rg")
    with tempfile.TemporaryDirectory(prefix="logslice-compare-",dir=args.work) as tmp:
        d=Path(tmp); src=d/"synthetic.log"
        expected=list(fixture(src,n,False))
        assert src.stat().st_size==size
        ps=d/"search.ps1"
        ps.write_text("param([string]$LogPath,[string]$Needle)\n$ErrorActionPreference='Stop'\nSelect-String -LiteralPath $LogPath -Pattern $Needle -SimpleMatch -CaseSensitive -Encoding utf8 | ForEach-Object { [Console]::WriteLine($_.LineNumber.ToString() + ':' + $_.Line) }\n", encoding="utf-8")
        commands={"LogSlice": [exe,"scan",src,TOKEN,"--take","5","--skip","0","--context","0"]}
        versions={"LogSlice": subprocess.check_output([exe,"--version"],text=True).strip()}
        def read_lines(data):
            rows=[]
            for line in data.splitlines():
                num, raw=line.split(b":",1)
                assert raw==TOKEN.encode()+b" "+b"."*(WIDTH-16)
                rows.append(int(num))
            return rows
        if findstr:
            commands["Windows findstr"]=[findstr,"/L","/N",f"/C:{TOKEN}",src]
            versions["Windows findstr"]="Windows system findstr; OS build "+platform.version()
        if powershell:
            commands["PowerShell Select-String"]=[powershell,"-NoProfile","-NonInteractive","-File",ps,src,TOKEN]
            versions["PowerShell Select-String"]=subprocess.check_output([powershell,"-NoProfile","-NonInteractive","-Command","$PSVersionTable.PSVersion.ToString()"],text=True).strip()
        if rg:
            commands["ripgrep"]=[rg,"--no-config","--fixed-strings","--case-sensitive","--line-number","--byte-offset","--color","never","--no-filename","--text",TOKEN,src]
            versions["ripgrep"]=subprocess.check_output([rg,"--version"],text=True).splitlines()[0]
        def case(label):
            data, metric=invoke(commands[label]); metric["stdout_bytes"]=len(data)
            if label=="LogSlice":
                events=[json.loads(x) for x in data.splitlines()]
                end=events[-1]
                rows=[e["row"] for e in events if e["event"]=="row" and e["row"]["page_hit"]]
                assert end["scan_complete"] and end["lines_scanned"]==n and end["bytes_scanned"]==size and end["total_hits"]==len(expected)
                assert [(x["line"],x["byte_start"],x["byte_end"],x["match_byte_start"],x["match_byte_end"]) for x in rows]==[(v,(v-1)*WIDTH,v*WIDTH,(v-1)*WIDTH,(v-1)*WIDTH+len(TOKEN)) for v in expected]
                lines=[r["line"] for r in rows]
            elif label=="ripgrep":
                lines=[]
                for l in data.splitlines():
                    i,o,raw=l.split(b":",2)
                    assert int(o)==(int(i)-1)*WIDTH and raw==TOKEN.encode()+b" "+b"."*(WIDTH-16)
                    lines.append(int(i))
            else:
                lines=read_lines(data)
            assert lines==expected, (label,lines,expected)
            return metric
        # One untimed preflight per tool, then independently verified randomized repetitions.
        for name in commands:case(name)
        order=list(commands)*args.trials; random.Random(20261231).shuffle(order)
        runs={k:[] for k in commands}
        for name in order:runs[name].append(case(name))
        # Distinct workflow, not compared against search-only competitors.
        with src.open("rb") as f: whole=hashlib.file_digest(f,"sha256").hexdigest()
        specs=(expected[0],expected[-1]); spec=",".join(map(str,specs))
        out=d/"minimal.receipt.json"
        raw,preview=invoke([exe,"preview-ranges",src,spec]); py=json.loads(raw)
        assert py["source_sha256"]==whole
        raw,seal=invoke([exe,"seal",src,spec,py["preview_token"],out]); assert json.loads(raw)["created"]
        receipt=json.loads(out.read_bytes())
        assert receipt["source_sha256"]==whole and receipt["source_bytes"]==size
        with src.open("rb") as f:
            for line,r in zip(specs,receipt["ranges"],strict=True):
                f.seek((line-1)*WIDTH);exact=f.read(WIDTH)
                assert r["byte_start"]==(line-1)*WIDTH and r["byte_end"]==line*WIDTH
                assert r["range_sha256"]==hashlib.sha256(exact).hexdigest()
                assert "exact" not in r
        raw,check=invoke([exe,"check",src,out]); assert json.loads(raw)["verified"]
        raw,ind=invoke([os.sys.executable,Path(__file__).with_name("verify_receipt.py"),src,out]); independent=json.loads(raw); assert independent["verified"]
        assert TOKEN not in out.read_text("utf-8") and src.name not in out.read_text("utf-8")
        print(json.dumps({
            "binary_asset_sha256_supplied":args.asset_sha256,"binary_sha256":hashlib.sha256(exe.read_bytes()).hexdigest(),
            "system":platform.system(),"arch":platform.machine(),"system_version":platform.version(),
            "fixture_bytes":size,"lines":n,"row_bytes":WIDTH,"expected_matching_lines":expected,
            "mode":"full file, ASCII case-sensitive literal, all 3 matching line numbers; no context",
            "fairness":"One matching line per occurrence; process startup, input scan and stdout included. LogSlice adds NDJSON/clipped preview/full scan metadata, exact byte coordinates and strict decoding; findstr and Select-String emit full matching lines. This is comparable user task, not identical parser/output or isolated engine throughput.",
            "cache":"just generated file, one preflight each, then seeded shuffled warm-style repetitions; OS-managed, cold not tested",
            "tools":versions,"search":{k:summary(v) for k,v in runs.items()},
            "scan_order":order,"receipt":{"range_lines":specs,"bytes":out.stat().st_size,
               "source_sha256":whole,"preview":preview,"seal":seal,"check":check,"independent_python_check":ind},
            "validation":"Every matching-line comparison checked; LogSlice additionally checked complete counts, exact byte offsets, full SHA-256 and disjoint range SHA-256 with independent Python; receipt no original text or source filename; no GUI/pilot timing."
        },indent=2))
if __name__=="__main__":main()
