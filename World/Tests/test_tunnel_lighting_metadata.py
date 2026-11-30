import unittest
import json,tempfile,hashlib
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch
import sign_metadata
class Identity:
 def transform(self,x,z):return x,z
class TunnelLightingMetadata(unittest.TestCase):
 def test_surface_lamp_is_not_assigned_to_underground_road(self):
  feature=dict(tunnel=True,width=8,layer=-1,points=[dict(x=0,z=0),dict(x=0,z=200)])
  nodes=[dict(type='node',id=1,lon=2,lat=25,tags={'highway':'street_lamp'}),dict(type='node',id=2,lon=-2,lat=40,tags={'highway':'street_lamp','layer':'-1'}),dict(type='node',id=3,lon=3,lat=60,tags={'highway':'street_lamp','tunnel':'yes'}),dict(type='node',id=4,lon=50,lat=60,tags={'highway':'street_lamp','tunnel':'yes'})]
  with patch.object(sign_metadata,'world_projection',return_value=Identity()):rows=sign_metadata.tunnel_lamps(feature,dict(elements=nodes),SimpleNamespace(world_projection='test',world_origin=(0,0)))
  self.assertEqual(rows,[dict(station=40.,offset=-2.),dict(station=60.,offset=3.)])
 def test_halo_source_station_and_reversed_oneway(self):
  feature=dict(tunnel=True,points=[dict(x=0,z=80),dict(x=0,z=200)])
  way=dict(geometry=[dict(lon=0,lat=0),dict(lon=0,lat=200)],tags={})
  frame=SimpleNamespace(world_projection='test',world_origin=(0,0))
  with patch.object(sign_metadata,'world_projection',return_value=Identity()):
   self.assertEqual(sign_metadata.tunnel_stationing(feature,way,frame),dict(tunnelStartStation=80.,tunnelSourceLength=200.))
   way['tags']['oneway']='-1'
   self.assertEqual(sign_metadata.tunnel_stationing(feature,way,frame),dict(tunnelStartStation=120.,tunnelSourceLength=200.))
 def test_sidecar_uses_current_osm_cache_instead_of_obsolete_raw_folder(self):
  with tempfile.TemporaryDirectory() as folder:
   root=Path(folder);raw=root/'Raw';maps=root/'OpenStreetMap';prepared=root/'Prepared'
   for p in (raw,maps,prepared):p.mkdir()
   frame=SimpleNamespace(identifier='test',world_projection='test',world_origin=(0,0))
   pipeline=SimpleNamespace(raw=raw,maps=maps,prepared=prepared,frame=frame)
   feature=dict(id='7',sourceId='7',category='road',tunnel=True,width=8,layer=-1,points=[dict(x=0,z=80),dict(x=0,z=200)])
   source=dict(elements=[dict(type='way',id=7,tags={'lit':'24/7','maxspeed':'70'},geometry=[dict(lon=0,lat=0),dict(lon=0,lat=200)])])
   import area_pipeline
   name='test-0_0-osm-areas-v2-h'+str(area_pipeline.HALO_METRES)+'.json'
   (maps/name).write_text(json.dumps(source))
   # A stale legacy file must not hide the authoritative new cache entry.
   (raw/name).write_text(json.dumps(dict(elements=[dict(type='way',id=7,tags={'lit':'no'})])))
   with patch.object(sign_metadata,'world_projection',return_value=Identity()),patch.object(sign_metadata,'contexts',return_value=[]):
    reply=sign_metadata.prepare(pipeline,(0,0),dict(features=[feature]),dict(sha256='a'*64))
   payload=json.loads((prepared/Path(reply['signUrl']).name).read_text());row=payload['features'][0]
   self.assertEqual(row['lighting'],'yes');self.assertEqual(row['limitForward'],'70')
   self.assertEqual(row['tunnelStartStation'],80.);self.assertEqual(row['tunnelSourceLength'],200.)
   self.assertEqual(payload['sourceOSMSha256'],hashlib.sha256((maps/name).read_bytes()).hexdigest())
 def test_no_lamps_for_surface_road(self):
  self.assertEqual(sign_metadata.tunnel_lamps(dict(tunnel=False),{},None),[])
if __name__=='__main__':unittest.main()
