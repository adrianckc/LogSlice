"""Verify-only session protocol adversarial tests on local synthetic files."""
import json,os,pathlib,subprocess,sys,tempfile
exe=pathlib.Path(sys.argv[1]).resolve()
checks=[]
def demand(name,ok):
    assert ok,name
    checks.append(name)
def decode(buf):return [json.loads(x) for x in buf.splitlines()]
with tempfile.TemporaryDirectory(dir=sys.argv[2]) as tmp:
    src=pathlib.Path(tmp)/'verify.log'
    content=b'HIT one\nHIT two\nnone\n'
    src.write_bytes(content)
    def start():
        p=subprocess.Popen([str(exe),'scan-session-stdin',str(src),'--take','1'],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE)
        p.stdin.write(b'{"query":"HIT"}\n');p.stdin.flush()
        es=[]
        while True:
            e=json.loads(p.stdout.readline());es.append(e)
            if e['event']=='end':break
        return p,es
    def request(p,s):
        p.stdin.write(s+b'\n');p.stdin.flush()
    def close(p):
        p.stdin.close();out=p.stdout.read();err=p.stderr.read();return p.wait(timeout=10),out,err
    p,es=start();stamp=es[-1]['source_stamp']
    request(p,b'{"verify":true}');response=json.loads(p.stdout.readline())
    demand('verify-only exact stamp and event',response=={'event':'verified','source_stamp':stamp})
    expected=json.loads(subprocess.check_output([str(exe),'source-info',str(src)]))
    demand('source-info exact identity parity',response['source_stamp']==expected['source_stamp'])
    request(p,b'{"skip":1}');ev=[]
    while True:
        e=json.loads(p.stdout.readline());ev.append(e)
        if e['event']=='end':break
    ordinary=decode(subprocess.run([str(exe),'scan-stdin',str(src),'--take','1','--skip','1'],input=b'HIT',capture_output=True,check=True).stdout)
    demand('verify leaves page semantics exact',ev==ordinary)
    demand('clean close after verify/page',close(p)[0]==0)
    for name,b in [('false',b'{"verify":false}'),('null',b'{"verify":null}'),('both',b'{"skip":1,"verify":true}'),('duplicate',b'{"verify":true,"verify":true}'),('unknown',b'{"verify":true,"unknown":0}'),('string',b'{"verify":"true"}'),('empty',b'{}'),('oversize',b'{"verify":true,"x":"'+b'x'*33000+b'"}')]:
        p,es=start();request(p,b);code,out,_=close(p)
        demand('reject '+name,code!=0 and not out)
    for which in ('mtime','replace','delete'):
        src.write_bytes(content);p,es=start();st=src.stat()
        if which=='mtime':src.write_bytes(b'HIT Xne\nHIT two\nnone\n');os.utime(src,ns=(st.st_atime_ns,st.st_mtime_ns))
        elif which=='replace':
            alt=src.with_name('replacement');alt.write_bytes(content);os.replace(alt,src);os.utime(src,ns=(st.st_atime_ns,st.st_mtime_ns))
        else:src.unlink()
        request(p,b'{"verify":true}');code,out,_=close(p)
        demand('reject cached source '+which,code!=0 and not out)
    src.write_bytes(content)
    demand('source fixture readback',src.read_bytes()==content)
print(json.dumps({'passed':len(checks),'checks':checks},indent=2))
