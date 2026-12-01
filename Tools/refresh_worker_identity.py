"""Pin reviewed local worker sources before rebuilding; never publish artifacts."""
from pathlib import Path
import hashlib,json

def digest(path):return hashlib.sha256(path.read_bytes()).hexdigest()
def identity(pins):return hashlib.sha256(json.dumps(pins,sort_keys=True,separators=(',',':')).encode()).hexdigest()
def refresh(root):
    root=Path(root);source=root/'World/Source';worlddata=source/'WorldData'
    # Bind the root-worker recipe to every packaged WorldData source/resource,
    # so an acquisition/cache change cannot retain its former worker identity.
    extension={str(p.relative_to(source)):digest(p) for p in sorted(worlddata.rglob('*')) if p.is_file() and '__pycache__' not in p.parts and p.suffix!='.pyc'}
    (source/'worlddata_identity.py').write_text("IDENTITY = '"+identity(extension)+"'\n")
    pins={p.name:digest(p) for p in sorted(source.glob('*.py'))}
    for name in ('OSData/OSTN15-license.txt','OSData/OSTN15-proj-metadata.json','OSData/OSTN15-source.json','OSData/uk_os_OSTN15_NTv2_OSGBtoETRS.tif','Sources/uk-countries-2024.geojson'):
        pins[name]=digest(source/name)
    worker=dict(protocol=1,workerIdentity=identity(pins),sourcePins=pins)
    (source/'worker-code-identity.json').write_text(json.dumps(worker,indent=2)+'\n')
    previous=json.loads((root/'World/source-pins.json').read_text())
    names=set(previous)|{str(p.relative_to(source)) for p in source.rglob('*.py') if '__pycache__' not in p.parts}|set(extension)
    # Preserve the explicit package-resource boundary; never sweep source/cache
    # directories into the published recipe because a local file appeared there.
    package={name:digest(source/name) for name in sorted(names)}
    (root/'World/source-pins.json').write_text(json.dumps(package,indent=2)+'\n')
    return worker['workerIdentity']
if __name__=='__main__':print(refresh(Path(__file__).resolve().parents[1]))
