"""Refresh runtime source identity after a reviewed source change; geometry keeps its own identity."""
from pathlib import Path
import hashlib,json,re
ROOT=Path(__file__).resolve().parents[1];unity=ROOT/'Unity'
version=re.search(r'Version = "([^"]+)"',(unity/'Assets/EarthUnscripted/Runtime/ProductIdentity.cs').read_text())[1]
identity=json.loads((ROOT/'SOURCE_IDENTITY.json').read_text())
# Finished geometry must never reuse meshes produced by an older world
# generator. UI, audio and vehicle changes retain their existing geometry cache.
geometry_files=sorted((unity/'Assets/AutomaticWorldRuntime').glob('*.cs'))
geometry_files.append(unity/'Assets/EarthUnscripted/Runtime/Geometry.cs')
geometry_files.append(unity/'Assets/EarthUnscripted/Runtime/LaneProfile.cs')
geometry_files.extend(sorted((unity/'Assets/EarthUnscripted/GenerationCore').glob('*.cs')))
geometry_pins={str(p.relative_to(unity)):hashlib.sha256(p.read_bytes()).hexdigest() for p in geometry_files}
geometry_recipe_pins=dict(geometry_pins)
compat=json.loads((ROOT/'Tools/runtime_geometry_compatibility.json').read_text())
for entry in compat['entries']:
 text=(unity/entry['file']).read_text()
 fragment=entry.get('runtimeOnlyAddition')
 if fragment:
  assert text.count(fragment)==1,'Runtime-only hook changed'
  text=text.replace(fragment,'')
 for replacement in entry.get('runtimeOnlyReplacements',[]):
  assert text.count(replacement['current'])==1,'Runtime-only replacement changed'
  text=text.replace(replacement['current'],replacement['parent'])
 canonical=hashlib.sha256(text.encode()).hexdigest()
 assert canonical==entry['parentFileSha256'],'Additional generator edits require a new geometry identity: '+entry['file']
 geometry_recipe_pins[entry['file']]=canonical
geometry='earth-geometry3-'+hashlib.sha256(json.dumps(geometry_recipe_pins,sort_keys=True,separators=(',',':')).encode()).hexdigest()
(unity/'Assets/EarthUnscripted/Runtime/GeometryCacheVersion.cs').write_text('namespace EarthUnscripted { public static class GeometryCacheVersion { public const string Identity="'+geometry+'"; } }\n')
worker=json.loads((ROOT/'World/Source/worker-code-identity.json').read_text())
(unity/'Assets/EarthUnscripted/Runtime/WorkerRecipeVersion.cs').write_text('namespace EarthUnscripted { public static class WorkerRecipeVersion { public const string Identity="'+worker['workerIdentity']+'"; } }\n')
identity.update(workerIdentity=worker['workerIdentity'],geometryIdentity=geometry,geometrySourcePins=geometry_pins,geometryRecipePins=geometry_recipe_pins,runtimePropCompatibility=compat)
pins={str(p.relative_to(unity)):hashlib.sha256(p.read_bytes()).hexdigest() for p in sorted((unity/'Assets').rglob('*.cs')) if '/Editor/' not in str(p)}
shared=hashlib.sha256(json.dumps(pins,sort_keys=True).encode()).hexdigest();identity.update(version=version,sharedSource=shared,sourcePins=pins)
(ROOT/'SOURCE_IDENTITY.json').write_text(json.dumps(identity,indent=2)+'\n')
p=ROOT/'Launcher/Windows/GraphicsLauncher.c';text=p.read_text()
text,n=re.subn(r'static const char \*source="[a-f0-9]{64}";',f'static const char *source="{shared}";',text);assert n==1
text,n=re.subn(r'static const char \*version="[^"]+";',f'static const char *version="{version}";',text);assert n==1
p.write_text(text)
print(version,shared)
