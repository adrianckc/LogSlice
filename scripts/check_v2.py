"""Independent, cross-platform end-to-end oracle for the RC; synthetic files only."""
import argparse, hashlib, json, os, subprocess, sys, tempfile, time
from pathlib import Path

def main():
    ap=argparse.ArgumentParser()
    ap.add_argument("exe",type=Path);ap.add_argument("--work",type=Path)
    a=ap.parse_args(); exe=str(a.exe.resolve()); passed=[]; skipped=[]
    with tempfile.TemporaryDirectory(dir=a.work) as d:
        root=Path(d); src=root/"示例 source & spaces.log"; other=root/"renamed.log"
        receipt=root/"v2.json"; included=root/"exact.json"; bad=root/"bad.json"
        def proc(*args, q=None, ok=True):
            p=subprocess.run([exe,*map(str,args)],input=q,capture_output=True,timeout=45)
            assert (p.returncode==0)==ok,(p.returncode,p.stderr[:500],p.stdout[:300])
            return p
        def one(*args,ok=True):
            p=proc(*args,ok=ok)
            return json.loads(p.stdout) if ok else p.stderr.decode("utf-8",errors="replace")
        def events(*args,q=None,ok=True):
            p=proc(*args,q=q,ok=ok)
            x=[json.loads(line) for line in p.stdout.splitlines()]
            if ok: assert x[0]["event"]=="begin" and x[-1]["event"] in ("end","result"),x[-1]
            else: assert all(y["event"] not in ("end","result") for y in x)
            return x
        def check(name,truth=True):assert truth,name;passed.append(name)
        def sha(b):return hashlib.sha256(b).hexdigest()
        def independent(source,manifest,ok=True):
            out=subprocess.run([sys.executable,str(Path(__file__).with_name("verify_receipt.py")),str(source),str(manifest)],capture_output=True,timeout=30)
            assert (out.returncode==0)==ok,(out.stdout,out.stderr)
            return json.loads(out.stdout) if ok else None
        def write(obj):bad.write_text(json.dumps(obj,ensure_ascii=False),encoding="utf-8")
        # Three encodings with exact independently computed offsets, including BOM,
        # multibyte UTF-8, surrogate pairs, CRLF, LF and un-terminated final line.
        lines=["first\r\n","漢🪶 x NEEDLE\n","🪶"*250+"NEEDLE at end\r\n","needle mixed\n","last"]
        for name,enc,bom in [("utf8","utf-8",b"\xef\xbb\xbf"),("utf16le","utf-16le",b"\xff\xfe"),("utf16be","utf-16be",b"\xfe\xff")]:
            parts=[x.encode(enc) for x in lines];parts[0]=bom+parts[0]; raw=b"".join(parts);src.write_bytes(raw)
            positions=[0]
            for x in parts:positions.append(positions[-1]+len(x))
            stream=events("scan-stdin",src,"--take",1,"--skip",1,"--context",1,q=b"NEEDLE")
            rows=[e["row"] for e in stream if e["event"]=="row"]; hit=next(x for x in rows if x["page_hit"])
            check(name+" exact page count and total",stream[-1]["total_hits"]==2 and stream[-1]["page_hits"]==1 and not stream[-1]["has_more"])
            check(name+" context includes adjacent hits", [x["line"] for x in rows]==[2,3,4] and rows[0]["matched"] and not rows[0]["page_hit"])
            check(name+" true raw late-match offset",hit["match_byte_start"]==positions[2]+len(("🪶"*250).encode(enc)) and hit["match_byte_end"]==hit["match_byte_start"]+len("NEEDLE".encode(enc)))
            check(name+" hit-centered rather than prefix", "NEEDLE" in hit["preview"] and hit["clipped_left"] and hit["byte_start"]==positions[2] and hit["byte_end"]==positions[3])
            preview=one("preview-ranges",src,"1,3-4")
            check(name+" independently hashed whole source",preview["source_sha256"]==sha(raw))
            for (item,start,end) in zip(preview["ranges"],[0,positions[2]],[positions[1],positions[4]]):
                check(name+" exact range "+str(start),item["byte_start"]==start and item["byte_end"]==end and item["range_sha256"]==sha(raw[start:end]) and bytes.fromhex(item["exact"]["raw_hex"])==raw[start:end])
            out=root/(name+"-digest.json");one("seal",src,"1,3-4",preview["preview_token"],out)
            manifest=json.loads(out.read_bytes())
            check(name+" privacy default",set(manifest)=={"schema","encoding","source_bytes","source_sha256","ranges"} and all(set(r)=={"selection","byte_start","byte_end","range_sha256"} for r in manifest["ranges"]) and "NEEDLE" not in out.read_text("utf-8"))
            check(name+" full verification",one("check",src,out)["verified"] and independent(src,out)["verified"])
            txt=root/(name+"-exact.json");one("seal",src,"1,3-4",preview["preview_token"],txt,"--include-text")
            check(name+" included text exact",json.loads(txt.read_bytes())["ranges"][0]["exact"]["decoded_text"]=="\ufeff"+lines[0] and independent(src,txt)["verified"])
            check(name+" excerpt-only cannot certify origin",one("check-excerpt",txt)["verified"] is False and one("check-excerpt",txt)["status"]=="excerpt-self-consistent")
            check(name+" source unchanged",src.read_bytes()==raw)
        # UTF-16 raw newline around the reader's buffer boundary and surrogate pair.
        line="Q"*65534+"\r\n";raw=b"\xff\xfe"+line.encode("utf-16le")+"🪶needle".encode("utf-16le")
        src.write_bytes(raw);stream=events("scan",src,"needle","--context",0)
        row=[x["row"] for x in stream if x["event"]=="row"][0]
        check("UTF16 boundary+unterminated line",row["line"]==2 and row["byte_start"]==2+len(line.encode("utf-16le")) and row["match_byte_start"]==row["byte_start"]+4 and row["byte_end"]==len(raw))
        # Regex options and exact count. Unsupported malformed patterns are explicit.
        src.write_bytes(b"foo 12\nFOO 34\nx\nfoo abc\n")
        stream=events("scan",src,r"foo [0-9]+","--regex","--ignore-case","--take",1)
        check("regex ignore-case and full total",stream[-1]["total_hits"]==2 and stream[-1]["has_more"])
        stream=events("scan",src,r"(?=x)","--regex",ok=False);check("unsupported regex rejected",not stream)
        events("scan",src,"x","--take",201,ok=False);check("page cap")
        events("scan",src,"x","--skip",2**64-1,ok=False);check("page offset overflow")
        events("scan",src,"x","--context",6,ok=False);check("context cap")
        for raw in (b"\xff\xfeA",b"\xff\xfe\x00\xd8\n\x00",b"\xfe\xff\x00\x00",b"\x80",b"\xff\xfe\0\0",b"X"*1048577):
            src.write_bytes(raw);events("scan",src,"x",ok=False);check("malformed/oversized raw input "+raw[:6].hex())
        src.write_bytes(b"first\nsecond\nthird\nfourth\n")
        original=src.read_bytes();preview=one("preview-ranges",src,"1,3");check("source metadata stamp binds cache",one("source-info",src)["source_stamp"]==preview["source_stamp"])
        before=src.stat();stamp1=one("source-info",src)["source_stamp"]
        src.write_bytes(original.replace(b"second",b"SECOND"))
        os.utime(src,ns=(before.st_atime_ns,before.st_mtime_ns))
        check("same-size content edit with restored mtime invalidates cache stamp",src.stat().st_size==before.st_size and src.stat().st_mtime_ns==before.st_mtime_ns and one("source-info",src)["source_stamp"]!=stamp1)
        src.write_bytes(original);preview=one("preview-ranges",src,"1,3")
        one("seal",src,"1,3",preview["preview_token"],receipt)
        one("seal",src,"1,3",preview["preview_token"],included,"--include-text")
        other.write_bytes(original)
        check("relocated identical source",one("check",other,receipt)["verified"])
        one("check-excerpt",receipt,ok=False);check("digest-only excerpt cannot verify")
        src.write_bytes(original.replace(b"second",b"SECOND"));one("seal",src,"1,3",preview["preview_token"],root/"stale.json",ok=False)
        check("same-size unseen edit after review refuses",not (root/"stale.json").exists())
        check("range match vs full-source mismatch","source mismatch" in one("check",src,receipt,ok=False));independent(src,receipt,ok=False);check("independent verifier refuses changed source")
        src.write_bytes(original)
        for s in ["3-2","2,1","1-3,3-4","0","1-9999",",".join(str(n) for n in range(1,18)),"1-129"]:
            one("preview-ranges",src,s,ok=False);check("reject selection "+s[:30])
        p=one("preview-ranges",src,"1,3")
        one("seal",src,"1,3",p["preview_token"],receipt,ok=False);check("destination no overwrite")
        one("seal",src,"1,3",p["preview_token"],src,ok=False);check("source no overwrite",src.read_bytes()==original)
        # Concurrent same destination: one complete winner, no clobber, no staged residues.
        race=root/"race.json";cmd=[exe,"seal",str(src),"1,3",p["preview_token"],str(race)]
        children=[subprocess.Popen(cmd,stdout=subprocess.PIPE,stderr=subprocess.PIPE) for _ in range(2)]
        for child in children:child.communicate(timeout=30)
        check("atomic same-destination race",[c.returncode for c in children].count(0)==1 and one("check",src,race)["verified"])
        check("ordinary completion no staging leftovers",not list(root.glob(".logslice-*.tmp")))
        # v1 backward compatibility, including legacy export hardened no-replace.
        v1=root/"legacy.json";v=one("view",src,1,1)
        one("export",src,1,1,v["range_sha256"],v1)
        check("v1 backward verification",one("check",src,v1)["schema"]=="logslice.receipt.v1" and one("verify",src,v1)["verified"] and independent(src,v1)["verified"])
        manifest=json.loads(included.read_bytes())
        cases=[]
        for f,val in [("schema","unknown"),("source_sha256","0"*64),("source_bytes",1),("encoding","utf16")]:
            cases.append(("root "+f,dict(manifest,**{f:val})))
        for f,val in [("byte_start",1),("byte_end",2),("range_sha256","0"*64),("selection",{"first_line":3,"last_line":1})]:
            obj=json.loads(json.dumps(manifest));obj["ranges"][0][f]=val;cases.append(("range "+f,obj))
        obj=json.loads(json.dumps(manifest));obj["ranges"][0]["exact"]["raw_hex"]="00";cases.append(("raw hex tamper",obj))
        obj=json.loads(json.dumps(manifest));obj["ranges"][0]["exact"]["decoded_text"]="wrong";cases.append(("text tamper",obj))
        obj=json.loads(json.dumps(manifest));obj["ranges"][0]["unexpected"]=True;cases.append(("unknown field",obj))
        for name,obj in cases:write(obj);one("check",src,bad,ok=False);check("reject "+name)
        obj=json.loads(json.dumps(manifest));obj["ranges"][0]["exact"]["raw_hex"]="00";write(obj)
        one("check-excerpt",bad,ok=False);check("excerpt tamper rejected")
        bad.write_text('{"schema":"logslice.receipt.v2","schema":"logslice.receipt.v2"}',encoding="utf-8");one("check",src,bad,ok=False);check("duplicate JSON rejected")
        bad.write_bytes(b" "*((2<<20)+1));one("check",src,bad,ok=False);check("manifest cap")
        src.write_bytes(b"Z"*(256*1024+1));one("preview-ranges",src,1,ok=False);check("selection raw cap")
        src.write_bytes(original)
        # Link creation may be blocked by Windows sandbox/privilege. Report that as
        # a skip, not a pass; Linux CI exercises real symlink/hardlink paths.
        link=root/"symlink.log"
        try:os.symlink(src,link)
        except OSError:
            if os.name!="nt":raise
            skipped.append("symlink creation denied by host")
        else:
            events("scan",link,"first",ok=False);check("symlink source refused")
            parent=root/"folder";parent.mkdir(); alias=root/"alias";os.symlink(parent,alias,target_is_directory=True)
            fresh=one("preview-ranges",src,"1,3");reason=one("seal",src,"1,3",fresh["preview_token"],alias/"should-not.json",ok=False);check("symlink parent refused",not (parent/"should-not.json").exists() and ("symbolic link" in reason or "reparse" in reason))
        alias=root/"hard.log"
        try:os.link(src,alias)
        except OSError:
            if os.name!="nt":raise
            skipped.append("hardlink creation denied by host")
        else:
            fresh=one("preview-ranges",src,"1,3")
            one("seal",src,"1,3",fresh["preview_token"],alias,ok=False)
            check("hardlink output alias refused",src.read_bytes()==original and alias.read_bytes()==original)
        if os.name=="nt":
            fresh=one("preview-ranges",src,"1,3")
            events("scan",str(src)+":alt","first",ok=False);check("ADS input refused before opening")
            one("seal",src,"1,3",fresh["preview_token"],str(src)+":alt",ok=False);check("ADS output refused")
            # Deliberately syntactic and non-resolving: never contact a real server.
            check("UNC rejected at path guard","UNC/device" in proc("scan",r"\\example.invalid\share\fixture.log","first",ok=False).stderr.decode("utf-8",errors="replace"))
            events("scan",r"\\.\NUL","first",ok=False);check("device namespace refused")
            skipped.append("actual mapped remote drive not mounted/tested")
        # A cancellable child real scan: pipe and kill after first result, no final
        # complete event accepted. Fixture is small enough for CI.
        big=root/"cancel.log"
        with big.open("wb") as f:
            block=(b"x HIT "+b"z"*1017+b"\n")*1024
            for _ in range(64):f.write(block)
        child=subprocess.Popen([exe,"scan",str(big),"HIT","--take","200","--context","0"],stdout=subprocess.PIPE,stderr=subprocess.PIPE)
        first=False
        try:
            while True:
                line=child.stdout.readline()
                if not line:break
                event=json.loads(line)
                if event["event"]=="row":first=True;break
            assert first,"no first real scan result"
            t=time.perf_counter();child.kill();out,_=child.communicate(timeout=10);latency=time.perf_counter()-t
            check("real child cancelled without completed scan",child.returncode!=0 and not any(json.loads(x).get("event")=="end" for x in out.splitlines(keepends=True) if x.startswith(b"{") and x.endswith(b"\n")))
            check("local cancel completes within 500ms",latency<=.5)
        finally:
            if child.poll() is None:child.kill();child.communicate()
    print(json.dumps({"checks_passed":len(passed),"checks":passed,"explicit_skips":skipped,"cancel_child_seconds":round(latency,6)},indent=2))
if __name__=="__main__":main()
