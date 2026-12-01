import hashlib,json,tempfile,time,unittest,urllib.parse
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock,patch
import map_transport

class BarrierCacheSchema(unittest.TestCase):
 def test_barrier_query_does_not_reuse_pre_barrier_regional_response(self):
  query='[out:json];(way[highway](51,-3,52,-2);way[railway](51,-3,52,-2);way[barrier~"guard_rail"](51,-3,52,-2););out body geom;'
  with tempfile.TemporaryDirectory() as folder:
   directory=Path(folder)/'OpenStreetMap';directory.mkdir();path=directory/'area.json';path.write_text('{"elements":[]}')
   digest=hashlib.sha256(path.read_bytes()).hexdigest();receipt=dict(url='https://download.geofabrik.de/test.osm.pbf',sha256=digest,fetchedUTC=time.time(),railwayFurnitureSchema=1,regional=True)
   path.with_suffix('.json.receipt.json').write_text(json.dumps(receipt))
   original=Mock(side_effect=AssertionError('No network permitted'))
   pipeline=SimpleNamespace(fetch=original,OSM_MAX_AGE_SECONDS=30*86400,sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest(),incomplete_osm_geometry=lambda *a:[])
   map_transport.install(pipeline)
   with patch.object(map_transport,'regional',return_value={'newBarrierSource':True}) as refresh:
    result=pipeline.fetch(path,'https://overpass.atownsend.org.uk/api/interpreter',lambda *a,**k:None,body=urllib.parse.urlencode(dict(data=query)).encode())
   self.assertTrue(result['newBarrierSource']);refresh.assert_called_once();original.assert_not_called()
