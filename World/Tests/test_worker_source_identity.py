import importlib.util,json,tempfile,unittest
from pathlib import Path
spec=importlib.util.spec_from_file_location('worker_identity_tool',Path(__file__).resolve().parents[2]/'Tools/refresh_worker_identity.py')
tool=importlib.util.module_from_spec(spec);spec.loader.exec_module(tool)
class WorkerIdentity(unittest.TestCase):
 def test_extension_and_new_helper_changes_invalidate_worker_but_local_outputs_do_not(self):
  with tempfile.TemporaryDirectory() as directory:
   root=Path(directory);source=root/'World/Source';extension=source/'WorldData';extension.mkdir(parents=True)
   (source/'entry.py').write_text('value=1\n');(extension/'acquisition.py').write_text('cached=False\n');(root/'World/source-pins.json').write_text('{}')
   # The reviewed worker also requires its pinned projection/catalogue resources.
   for name in ('OSData/OSTN15-license.txt','OSData/OSTN15-proj-metadata.json','OSData/OSTN15-source.json','OSData/uk_os_OSTN15_NTv2_OSGBtoETRS.tif','Sources/uk-countries-2024.geojson'):
    resource=source/name;resource.parent.mkdir(parents=True,exist_ok=True);resource.write_bytes(b'identity fixture')
   initial=tool.refresh(root);self.assertEqual(initial,tool.refresh(root))
   (extension/'acquisition.py').write_text('cached=True\n');changed=tool.refresh(root);self.assertNotEqual(initial,changed)
   (source/'new_geometry_helper.py').write_text('value=2\n');helper=tool.refresh(root);self.assertNotEqual(changed,helper)
   (source/'local-output.log').write_text('diagnostic only');self.assertEqual(helper,tool.refresh(root))
   package=json.loads((root/'World/source-pins.json').read_text());self.assertIn('WorldData/acquisition.py',package);self.assertIn('new_geometry_helper.py',package);self.assertNotIn('local-output.log',package)
