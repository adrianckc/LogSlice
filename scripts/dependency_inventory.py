"""Generate CycloneDX lockfile inventory (not an installed binary audit)."""
import argparse,json,tomllib
from pathlib import Path

def main():
    ap=argparse.ArgumentParser();ap.add_argument("--out",type=Path,required=True);a=ap.parse_args()
    root=Path(__file__).resolve().parent.parent
    pkgs=tomllib.loads((root/"Cargo.lock").read_text("utf-8"))["package"]
    project=next(p for p in pkgs if p["name"]=="logslice" and "source" not in p)
    def ref(p):return f'pkg:cargo/{p["name"]}@{p["version"]}'
    def find(dep):
        words=dep.split();result=[p for p in pkgs if p["name"]==words[0] and (len(words)==1 or p["version"]==words[1])]
        if len(result)!=1:raise ValueError("ambiguous lock dependency")
        return ref(result[0])
    components=[]
    for p in pkgs:
        if p is project:continue
        item={"type":"library","name":p["name"],"version":p["version"],"purl":ref(p),"bom-ref":ref(p)}
        if "checksum" in p:item["hashes"]=[{"alg":"SHA-256","content":p["checksum"]}]
        components.append(item)
    bom={"bomFormat":"CycloneDX","specVersion":"1.6","version":1,"metadata":{"component":{"type":"application","name":"LogSlice","version":project["version"],"purl":ref(project),"bom-ref":ref(project)},"properties":[{"name":"logslice:scope","value":"Cargo.lock inventory including target-specific and build-time crates; hashes are published crate archive checksums, not installed binary attestation"}]},"components":components,"dependencies":[{"ref":ref(p),"dependsOn":[find(d) for d in p.get("dependencies",[])]} for p in pkgs]}
    a.out.write_text(json.dumps(bom,indent=2)+"\n",encoding="utf-8")
if __name__=="__main__":main()
