"""Cross-platform end-to-end oracle for the actual CLI, using only generated data."""
from pathlib import Path
import argparse, hashlib, json, os, subprocess, tempfile

def main():
    ap=argparse.ArgumentParser()
    ap.add_argument("exe",type=Path)
    ap.add_argument("--work",type=Path)
    args=ap.parse_args()
    exe=str(args.exe.resolve())
    passed=[]
    with tempfile.TemporaryDirectory(dir=args.work) as d:
        root=Path(d); source=root/"示例 with space & dash.log"; out=root/"receipt.json"
        def run(*args,ok=True,data=None):
            p=subprocess.run([exe,*map(str,args)],input=data,capture_output=True,timeout=20)
            assert (p.returncode==0)==ok,(p.returncode,p.stdout[:300],p.stderr[:300])
            return json.loads(p.stdout) if ok else p.stderr.decode("utf-8",errors="replace")
        def check(name,x):
            assert x,name
            passed.append(name)
        raw=b"\xef\xbb\xbfzero\r\n"+ "é🪶\n".encode()+"needle\tX\r\n".encode()+b"needle2\nlast"
        original=raw
        source.write_bytes(raw)
        s=run("search",source,"needle","--context",1,"--limit",10)
        check("deduplicated context", [r["line"] for r in s["rows"]]==[2,3,4,5])
        check("two exact matches", [r["line"] for r in s["rows"] if r["matched"]]==[3,4])
        check("UTF-8 multibyte raw offsets",s["rows"][1]["byte_start"]==len(b"\xef\xbb\xbfzero\r\n"+"é🪶\n".encode()))
        check("no trailing newline",s["rows"][-1]["byte_end"]==len(raw) and s["scan_complete"])
        check("stdin literal identical output",run("search-stdin",source,"--context",1,"--limit",10,data=b"needle")==s)
        check("no implicit search writes",list(root.iterdir())==[source])
        check("first-line BOM ignored in preview",run("view",source,1,1)["rows"][0]["preview"]=="zero")
        check("early-stop explicitly partial",not run("search",source,"needle","--limit",1,"--context",0)["scan_complete"])
        prefix,selected=raw.split(b"needle",1)[0],b"needle\tX\r\nneedle2\n"
        expected=hashlib.sha256(selected).hexdigest()
        v=run("view",source,3,4)
        check("range preview independent digest",v["range_sha256"]==expected and v["byte_start"]==len(prefix) and v["byte_end"]==len(prefix)+len(selected))
        check("wrong preview hash refused without creating file","differ" in run("export",source,3,4,"0"*64,out,ok=False) and not out.exists())
        run("export",source,3,4,expected,out)
        rc=json.loads(out.read_text("utf-8"))
        check("default excludes path/literal/text", "selected_utf8" not in rc and b"needle" not in out.read_bytes() and str(root) not in out.read_text("utf-8"))
        check("whole-file oracle",rc["source_sha256"]==hashlib.sha256(raw).hexdigest() and rc["source_bytes"]==len(raw))
        check("receipt independently verifies",run("verify",source,out)["verified"])
        before=out.read_bytes()
        run("export",source,3,4,expected,out,ok=False)
        check("no overwrite",before==out.read_bytes())
        run("export",source,3,4,expected,source,ok=False)
        check("no source overwrite",source.read_bytes()==original)
        source.write_bytes(raw.replace(b"last",b"past"));run("verify",source,out,ok=False)
        check("unselected same-size edit detected",True)
        source.write_bytes(raw.replace(b"needle\t",b"noodle\t"));run("verify",source,out,ok=False)
        check("selected edit detected",True)
        source.write_bytes(raw)
        other=root/"renamed";other.write_bytes(raw)
        check("relocated identical copy verifies",run("verify",other,out)["verified"])
        withtext=root/"selected.json";run("export",source,3,4,expected,withtext,"--include-text")
        incl=json.loads(withtext.read_text("utf-8"))
        check("opt-in exact text/line endings",incl["selected_utf8"].encode()==selected and run("verify",source,withtext)["text_included"])
        for k,value in [("byte_start",0),("byte_end",999),("source_bytes",2),("selected_utf8","rewritten"),("schema","other"),("last_line",3),("unexpected_field",7)]:
            withtext.write_text(json.dumps(dict(incl,**{k:value})),encoding="utf-8")
            run("verify",source,withtext,ok=False);check("reject tampered "+k,True)
        for invalid,msg in [(b"\xff\xfeX\0","UTF-16"),(b"x\0y","NUL"),(b"\x80","invalid UTF-8"),(b"x"*(1048576+1),"1 MiB")]:
            other.write_bytes(invalid)
            check("reject "+msg,msg in run("search",other,"x",ok=False))
        other.write_bytes(b"z"*1048575+b"\n")
        check("1 MiB exact raw line accepted/clipped",run("search",other,"z")["rows"][0]["preview_clipped"])
        run("view",other,1,1,ok=False);check("256 KiB range cap",True)
        other.write_bytes(b"")
        check("empty file search",run("search",other,"x")["scan_complete"] and not run("search",other,"x")["rows"])
        run("view",other,1,1,ok=False);check("EOF range rejected",True)
        run("view",source,1,129,ok=False);check("line-range count cap",True)
        run("search",source,"","--limit",1,ok=False);check("empty query rejected",True)
        run("search",source,"needle","--context",6,ok=False);check("context cap",True)
        run("search",source,"needle","--limit",101,ok=False);check("match cap",True)
        withtext.write_bytes(b" "*(2*1024**2+1))
        run("verify",source,withtext,ok=False);check("oversized receipt",True)
        run("search",root,"x",ok=False);check("non-file refused",True)
        other.write_bytes("x\u202ey\x1b[31m\n".encode())
        proc=subprocess.run([exe,"search",str(other),"x"],capture_output=True,check=True)
        check("terminal escape characters encoded",b"\x1b" not in proc.stdout and b"\\u202e" in proc.stdout and json.loads(proc.stdout)["rows"][0]["preview"]=="x\u202ey\x1b[31m")
        check("no source mutation at completion",original==source.read_bytes())
    print(json.dumps({"checks_passed":len(passed),"checks":passed},indent=2))
if __name__=="__main__":main()
