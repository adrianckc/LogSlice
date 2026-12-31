"""Independent standard-library verifier for v1/v2. Read-only, stable local copies.

This deliberately does not invoke LogSlice or trust receipt byte offsets as line
positions. It scans to the selected line numbers and hashes the whole source.
No source provenance, authorship or acquisition time is certified.
"""
import argparse, hashlib, json, os, re, stat, sys
from pathlib import Path

LIMIT=1<<20
SELECTED=256<<10

def fail(msg):
    raise ValueError(msg)

def require(ok,msg):
    if not ok: fail(msg)

def distinct(pairs):
    out={}
    for k,v in pairs:
        require(k not in out,"duplicate JSON member")
        out[k]=v
    return out

def shape(obj,required,optional=()):
    require(type(obj) is dict and set(required)<=set(obj)<=set(required)|set(optional),"unexpected or missing receipt fields")

def digest(x):
    require(type(x) is str and re.fullmatch("[a-f0-9]{64}",x) is not None,"invalid digest")
    return x

def number(x,low=0,high=(1<<64)-1):
    require(type(x) is int and low<=x<=high,"invalid integer")
    return x

def signature(s):
    return (s.st_dev,s.st_ino,s.st_size,s.st_mtime_ns,s.st_ctime_ns)

def sha(data):return hashlib.sha256(data).hexdigest()

def decoder(data,enc):
    pyenc={"utf8":"utf-8","utf8-bom":"utf-8","utf16-le":"utf-16le","utf16-be":"utf-16be"}[enc]
    value=data.decode(pyenc,errors="strict")
    require("\0" not in value,"NUL/binary content in parsed range")
    return value

def raw_lines(f,encoding):
    if not encoding.startswith("utf16"):
        while True:
            data=f.readline(LIMIT+1)
            if not data:return
            require(len(data)<=LIMIT,"oversized raw line")
            yield data
    else:
        term=b"\x0a\x00" if encoding=="utf16-le" else b"\x00\x0a"
        carry=bytearray()
        # Blocks begin on an even raw offset (regular-file reads), and all
        # recognized line boundaries consume a whole 16-bit code unit.
        while True:
            block=f.read(128<<10)
            if not block:
                if carry:
                    require(len(carry)<=LIMIT and len(carry)%2==0,"oversized/truncated UTF-16 line")
                    yield bytes(carry)
                return
            data=bytes(carry)+block;start=0
            while True:
                i=data.find(term,start)
                while i>=0 and i%2:i=data.find(term,i+1)
                if i<0:break
                end=i+2;require(end-start<=LIMIT,"oversized raw line")
                yield data[start:end];start=end
            carry=bytearray(data[start:]);require(len(carry)<=LIMIT,"oversized raw line")

def regular(path):
    if os.name=="nt":
        text=str(path)
        require(not text.startswith(("\\","//")),"UNC/device input unsupported")
        require(":" not in text[2:] if len(text)>1 and text[1]==":" else ":" not in text,"alternate streams unsupported")
    require(not path.is_symlink() and path.is_file(),"expected regular local file, not symbolic link")
def verify(source,receipt):
    regular(source);regular(receipt)
    with receipt.open("rb") as f: b=f.read((2<<20)+1)
    require(len(b)<=2<<20,"manifest exceeds 2 MiB")
    r=json.loads(b,object_pairs_hook=distinct)
    require(type(r) is dict,"expected receipt object")
    schema=r.get("schema");v1=schema=="logslice.receipt.v1"
    if v1:
        shape(r,["schema","source_bytes","source_sha256","first_line","last_line","byte_start","byte_end","range_sha256"],["selected_utf8"])
        sel=[(r["first_line"],r["last_line"],r)]
    else:
        require(schema=="logslice.receipt.v2","unsupported schema")
        shape(r,["schema","encoding","source_bytes","source_sha256","ranges"])
        require(type(r["ranges"]) is list and 1<=len(r["ranges"])<=16,"invalid range list")
        sel=[]
        for x in r["ranges"]:
            shape(x,["selection","byte_start","byte_end","range_sha256"],["exact"])
            shape(x["selection"],["first_line","last_line"])
            sel.append((x["selection"]["first_line"],x["selection"]["last_line"],x))
    number(r["source_bytes"]);digest(r["source_sha256"])
    total_lines=total_bytes=prior_line=prior_byte=0;exact_kind=None
    for a,b,x in sel:
        number(a,1);number(b,a);number(x["byte_start"],prior_byte);number(x["byte_end"],x["byte_start"]+1,r["source_bytes"])
        digest(x["range_sha256"]);require(a>prior_line,"unsorted/overlapping ranges")
        total_lines+=b-a+1;total_bytes+=x["byte_end"]-x["byte_start"]
        prior_line=b;prior_byte=x["byte_end"]
        require(total_lines<=128 and total_bytes<=SELECTED,"selection exceeds limits")
        if not v1:
            this="exact" in x
            if exact_kind is not None:require(this==exact_kind,"mixed excerpt modes")
            exact_kind=this
            if this:
                shape(x["exact"],["raw_hex","decoded_text"])
                require(type(x["exact"]["raw_hex"]) is str and type(x["exact"]["decoded_text"]) is str,"invalid exact excerpt")
    with source.open("rb") as f:
        before=os.fstat(f.fileno());require(stat.S_ISREG(before.st_mode),"not a regular file")
        require(before.st_size==r["source_bytes"],"source size mismatch")
        magic=f.read(4);f.seek(0)
        if magic.startswith((b"\xff\xfe\0\0",b"\0\0\xfe\xff")):fail("UTF-32 unsupported")
        enc="utf16-le" if magic.startswith(b"\xff\xfe") else "utf16-be" if magic.startswith(b"\xfe\xff") else "utf8-bom" if magic.startswith(b"\xef\xbb\xbf") else "utf8"
        if v1:require(enc in ("utf8","utf8-bom"),"v1 expects UTF-8")
        else:require(r["encoding"]==enc,"encoding mismatch")
        # Independent whole-source byte digest.
        h=hashlib.sha256()
        while chunk:=f.read(1<<20):h.update(chunk)
        require(h.hexdigest()==r["source_sha256"],"whole-source SHA-256 mismatch")
        f.seek(0);pos=0;idx=0;selected=bytearray();start=None
        for line,data in enumerate(raw_lines(f,enc),1):
            decoded=decoder(data,enc);a,b,x=sel[idx]
            if line>=a:
                if line==a:start=pos
                selected.extend(data);require(len(selected)<=SELECTED,"selected range exceeds limit")
                if line==b:
                    require(start==x["byte_start"] and pos+len(data)==x["byte_end"],"raw coordinate mismatch")
                    require(sha(selected)==x["range_sha256"],"range SHA-256 mismatch")
                    if v1 and "selected_utf8" in x:
                        require(x["selected_utf8"]==selected.decode("utf-8"),"v1 exact text mismatch")
                    if not v1 and "exact" in x:
                        require(x["exact"]["raw_hex"]==selected.hex() and x["exact"]["decoded_text"]==decoder(selected,enc),"v2 exact byte/text mismatch")
                    selected.clear();idx+=1
                    if idx==len(sel):break
            pos+=len(data)
        require(idx==len(sel),"selection not found")
        require(signature(before)==signature(os.fstat(f.fileno())),"opened source changed during read")
        observed=signature(source.stat());expected=signature(before)
        require((observed[:4]==expected[:4] if os.name=="nt" else observed==expected),"named source changed during read")
    return {"verified":True,"scope":"whole source and independently derived exact ranges","schema":schema,"ranges":len(sel),"source_bytes":r["source_bytes"]}

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument("source",type=Path);p.add_argument("receipt",type=Path);a=p.parse_args()
    try:print(json.dumps(verify(a.source,a.receipt)))
    except (OSError,ValueError,KeyError,TypeError,RecursionError) as e:
        print("Receipt not verified: "+type(e).__name__+((": "+str(e)) if isinstance(e,ValueError) and not isinstance(e,UnicodeError) else ""),file=sys.stderr);return 2
    return 0
if __name__=="__main__":raise SystemExit(main())
