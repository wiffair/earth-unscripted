import hashlib,json,tempfile,time,unittest,urllib.parse
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock,patch
import numpy as np
from shapely.geometry import LineString
import map_transport
from transport_metadata import controls

class Identity:
 def transform(self,x,y):return x,y

def road(points=None,nodes=None,oneway=False,tags=None):
 points=points or [(0,-50),(0,-18),(0,-10),(0,0),(0,40)];nodes=nodes or [1,2,3,4,5]
 xy=np.asarray(points,dtype=float);stations=np.r_[0,np.cumsum(np.linalg.norm(np.diff(xy,axis=0),axis=1))]
 return dict(id='road',sourceId='osm:way:9',category='road',kind='primary',sourceNodeIds=['osm:'+str(n) for n in nodes],tags=tags or {},xy=xy,line=LineString(points),stations=stations,heights=10+stations*.1,oneway=oneway,roundabout=False,width=7,layer=0,bridge=False,tunnel=False)
def head(n=3,z=-10,**tags):return dict(type='node',id=n,lon=0,lat=z,tags={'highway':'traffic_signals','direction':'forward',**tags})
def paint(n=2,z=-18,**tags):return dict(type='node',id=n,lon=0,lat=z,tags={'road_marking':'stop_line','direction':'forward',**tags})
def run(f,elements):
 controls({'elements':elements},[f],Identity(),np.zeros(2))
 return [c for c in f['controls'] if c['kind']=='traffic_signals']

class MappedStops(unittest.TestCase):
 def test_node_overrides_stop_only_and_samples_fitted_profile(self):
  f=road();c=run(f,[head(),paint()])[0]
  self.assertTrue(c['signalStopMapped']);self.assertEqual(c['z'],-10)
  self.assertEqual(c['signalStopZ'],-18);self.assertAlmostEqual(c['signalStopY'],13.2)
  self.assertFalse(c['signalStopBounded'])
 def test_real_transverse_extent_is_narrower_than_road(self):
  f=road();mark=dict(type='way',id=88,nodes=[80,2,81],tags={'road_marking':'stop_line','direction':'forward'},geometry=[{'lon':-2,'lat':-18},{'lon':0,'lat':-18},{'lon':.5,'lat':-18}])
  c=run(f,[head(),mark])[0]
  self.assertTrue(c['signalStopBounded']);self.assertEqual(c['signalStopLeft'],-2);self.assertEqual(c['signalStopRight'],.5)
 def test_unrelated_xz_bridge_and_wrong_level_refused(self):
  for marking in [paint(90),paint(layer='1'),paint(bridge='yes')]:
   self.assertFalse(run(road(),[head(),marking])[0]['signalStopMapped'])
 def test_detached_or_wrong_level_head_cannot_claim_paint(self):
  for signal in (head(90),head(layer='1')):
   c=run(road(),[signal,paint()])[0]
   self.assertFalse(c['signalStopMapped']);self.assertEqual(c['signalStopSource'],'unsupported:head-topology-or-level')
 def test_unknown_and_opposing_direction_refused(self):
  for direction in ('','backward'):
   self.assertFalse(run(road(),[head(),paint(direction=direction)])[0]['signalStopMapped'])
 def test_reversed_oneway_follows_normalized_geometry(self):
  f=road(oneway=True,tags={'oneway':'-1'})
  c=run(f,[head(direction='backward'),paint(direction='backward')])[0]
  self.assertEqual(c['direction'],1);self.assertTrue(c['signalStopMapped'])
 def test_competing_lines_label_ambiguity(self):
  c=run(road(),[head(),paint(),paint(4,0)])[0]
  self.assertFalse(c['signalStopMapped']);self.assertEqual(c['signalStopSource'],'ambiguous:mapped-stop-lines')
 def test_close_independent_head_does_not_steal_line(self):
  cs=run(road(),[head(),head(5,40),paint(4,0)])
  self.assertTrue(cs[0]['signalStopMapped']);self.assertFalse(cs[1]['signalStopMapped'])
 def test_explicit_movement_preserves_raw_provenance(self):
  c=run(road(),[head(**{'traffic_signals:turn:motor_vehicle:forward':'left;through','traffic_signals:turn':'right'})])[0]
  self.assertEqual(c['signalMovements'],'left;through');self.assertIn('motor_vehicle:forward',c['signalApplicabilitySource'])
  c=run(road(),[head(**{'traffic_signals:turn':'left;unknown'})])[0]
  self.assertEqual(c['signalMovements'],'')
 def test_lane_arrows_do_not_invent_signal_applicability(self):
  c=run(road(tags={'turn:lanes':'left|through'}),[head()])[0]
  self.assertEqual(c['signalMovements'],'')

class PaintOwnership(unittest.TestCase):
 def marking_way(self,**tags):
  return dict(type='way',id=88,nodes=[80,2,81],tags={'road_marking':'stop_line','direction':'forward',**tags},geometry=[{'lon':-2,'lat':-18},{'lon':0,'lat':-18},{'lon':.5,'lat':-18}])
 def test_sign_or_gate_on_marking_itself_refused(self):
  for tags in ({'highway':'stop'},{'highway':'give_way'},{'railway':'level_crossing'}):
   for marking in (paint(**tags),self.marking_way(**tags)):
    self.assertFalse(run(road(),[head(),marking])[0]['signalStopMapped'])
 def test_sign_or_gate_on_shared_source_node_refused(self):
  for tags in ({'highway':'stop'},{'highway':'give_way'},{'railway':'level_crossing'}):
   node=dict(type='node',id=2,lon=0,lat=-18,tags=tags)
   self.assertFalse(run(road(),[head(),node,self.marking_way()])[0]['signalStopMapped'])
 def test_explicit_signal_owned_crossing_preserved(self):
  for tags in ({'highway':'traffic_signals','railway':'level_crossing'},{'highway':'crossing','crossing':'traffic_signals','railway':'level_crossing'}):
   node=dict(type='node',id=2,lon=0,lat=-18,tags={'direction':'forward',**tags})
   cs=run(road(),[node,self.marking_way()])
   self.assertEqual(len(cs),1);self.assertTrue(cs[0]['signalStopMapped'])

class ApproachSafety(unittest.TestCase):
 def cross(self,z,node):
  f=road([(-40,z),(0,z),(40,z)],[101,node,102]);f['id']='cross';f['sourceId']='osm:way:99';return f
 def test_different_explicit_head_lines_refuse_shared_approach_mapping(self):
  f=road();cross=self.cross(0,4)
  heads=[head(2,-18,road_marking='stop_line',**{'traffic_signals:turn':'left'}),head(3,-10,road_marking='stop_line',**{'traffic_signals:turn':'right'})]
  controls({'elements':heads},[f,cross],Identity(),np.zeros(2))
  cs=[c for c in f['controls'] if c['kind']=='traffic_signals']
  self.assertEqual(len({c['signalApproach'] for c in cs}),1)
  self.assertEqual({c['signalMovements'] for c in cs},{'left','right'})
  self.assertTrue(all(not c['signalStopMapped'] for c in cs))
  self.assertTrue(all(c['signalStopSource'] in ('unsupported:distinct-approach-stop-lines','ambiguous:mapped-stop-lines') for c in cs))
 def test_secondary_linked_line_serves_primary_without_moving_head(self):
  f=road();cross=self.cross(0,4)
  elements=[head(2,-18),head(3,-10,road_marking='stop_line')]
  controls({'elements':elements},[f,cross],Identity(),np.zeros(2))
  primary=next(c for c in f['controls'] if c['kind']=='traffic_signals' and not c['signalSecondary'])
  secondary=next(c for c in f['controls'] if c['kind']=='traffic_signals' and c['signalSecondary'])
  self.assertEqual(primary['signalApproach'],secondary['signalApproach'])
  self.assertTrue(primary['signalStopMapped']);self.assertEqual(primary['signalStopZ'],-10)
  self.assertEqual(primary['signalStopStation'],40);self.assertEqual(primary['station'],32)
  self.assertEqual(primary['z'],-18);self.assertEqual(primary['x'],0)
  self.assertAlmostEqual(primary['signalStopY'],14)
 def test_independent_crossing_secondary_cannot_share_line(self):
  f=road();cross=self.cross(0,4)
  elements=[head(2,-18),head(3,-10,road_marking='stop_line',crossing='traffic_signals')]
  controls({'elements':elements},[f,cross],Identity(),np.zeros(2))
  primary=next(c for c in f['controls'] if ':2:' in c['id'] and c['kind']=='traffic_signals')
  crossing=next(c for c in f['controls'] if ':3:' in c['id'] and c['kind']=='traffic_signals')
  self.assertNotEqual(primary['signalApproach'],crossing['signalApproach'])
  self.assertFalse(primary['signalStopMapped']);self.assertTrue(crossing['signalStopMapped'])
 def test_intervening_close_junction_refuses_paint(self):
  f=road();cross=self.cross(-10,3)
  controls({'elements':[head(4,0),paint()]},[f,cross],Identity(),np.zeros(2))
  c=next(c for c in f['controls'] if c['kind']=='traffic_signals')
  self.assertFalse(c['signalStopMapped'])
 def test_far_only_stop_uses_incoming_mapped_line_and_own_fitted_height(self):
  incoming=road([(0,-50),(0,-18),(0,0)],[1,2,4]);outgoing=road([(0,0),(0,12),(0,40)],[4,6,7]);outgoing['id']='outgoing';outgoing['sourceId']='osm:way:10'
  cross=self.cross(0,4);cross['heights'][:]=15;outgoing['heights']=15+outgoing['stations']*.1
  controls({'elements':[head(6,12,**{'traffic_signals:turn':'left'}),paint()]},[incoming,outgoing,cross],Identity(),np.zeros(2))
  c=next(c for c in incoming['controls'] if c.get('signalStopOnly'))
  self.assertTrue(c['signalStopMapped']);self.assertEqual(c['signalStopZ'],-18)
  self.assertAlmostEqual(c['signalStopY'],13.2);self.assertEqual(c['signalMovements'],'left')

class Acquisition(unittest.TestCase):
 def test_query_and_seam_height_are_scoped(self):
  text=(Path(__file__).parents[1]/'Source'/'area_pipeline.py').read_text()
  self.assertIn('controls-v2-h',text)
  self.assertIn('way[road_marking=stop_line]({bbox})',text)
  self.assertIn('node[road_marking=stop_line]({bbox})',text)
  self.assertIn('node[railway=level_crossing]({bbox})',text)
  self.assertIn("control['signalStopY']=float(np.interp(control['signalStopStation']",text)
 def test_old_controls_receipt_must_refresh(self):
  query='[out:json];(node[highway~"traffic_signals"](51,-3,52,-2);node[traffic_sign](51,-3,52,-2);way[road_marking=stop_line](51,-3,52,-2););out body geom;'
  with tempfile.TemporaryDirectory() as folder:
   directory=Path(folder)/'OpenStreetMap';directory.mkdir();path=directory/'controls.json';path.write_text('{"elements":[]}')
   receipt=dict(url='https://download.geofabrik.de/test.osm.pbf',sha256=hashlib.sha256(path.read_bytes()).hexdigest(),fetchedUTC=time.time(),railwayFurnitureSchema=1,regional=True)
   path.with_suffix('.json.receipt.json').write_text(json.dumps(receipt))
   pipeline=SimpleNamespace(fetch=Mock(side_effect=AssertionError('No network')),OSM_MAX_AGE_SECONDS=86400,sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest(),incomplete_osm_geometry=lambda *a:[])
   map_transport.install(pipeline)
   with patch.object(map_transport,'regional',return_value={'refreshed':True}) as refresh:
    result=pipeline.fetch(path,'https://overpass.atownsend.org.uk/api/interpreter',lambda *a,**k:None,body=urllib.parse.urlencode({'data':query}).encode())
   self.assertTrue(result['refreshed']);refresh.assert_called_once()
 def test_tiny_pbf_includes_node_and_way_markings_and_receipt(self):
  import osmium
  with tempfile.TemporaryDirectory() as folder:
   p=Path(folder)/'tiny.osm.pbf'
   with osmium.SimpleWriter(str(p)) as writer:
    for n,x,y,tags in [(1,-2.51,51.5,{'road_marking':'stop_line','direction':'forward'}),(2,-2.51002,51.5,{}),(3,-2.50998,51.5,{}),(4,-2.51,51.50001,{'railway':'level_crossing'})]:writer.add_node(osmium.osm.mutable.Node(id=n,location=(x,y),tags=tags))
    writer.add_way(osmium.osm.mutable.Way(id=10,nodes=[2,1,3],tags={'road_marking':'stop_line','direction':'forward'}))
   p.with_suffix('.pbf.receipt.json').write_text(json.dumps({'sha256':hashlib.sha256(p.read_bytes()).hexdigest(),'url':'https://example.test/tiny.pbf'}))
   data=map_transport.indexed_extract(p,(51.49,-2.52,51.51,-2.50),True)
   self.assertEqual({(e['type'],e['id']) for e in data['elements']},{('node',1),('node',4),('way',10)})
   row=json.loads(next(Path(folder).glob('*.sqlite.receipt.json')).read_text());self.assertEqual(row['mappedStopLineSchema'],1)
   self.assertEqual(map_transport.indexed_extract(p,(51.49,-2.52,51.51,-2.50),True),data)
   output=Path(folder)/'controls-v2.json'
   query='[out:json];(node[highway~"traffic_signals"](51.49,-2.52,51.51,-2.50);node[traffic_sign](51.49,-2.52,51.51,-2.50);way[road_marking=stop_line](51.49,-2.52,51.51,-2.50););out body geom;'
   source={'url':'https://example.test/tiny.pbf','sha256':hashlib.sha256(p.read_bytes()).hexdigest(),'fetchedUTC':time.time()}
   with patch('osm_prefetch.schedule'):
    result=map_transport.regional(output,(51.49,-2.52,51.51,-2.50),query,lambda *a,**k:None,cached_sources=([p],source))
   self.assertTrue(result['regional'])
   self.assertEqual(json.loads(output.read_text())['elements'],data['elements'])
   receipt=json.loads(output.with_suffix('.json.receipt.json').read_text())
   self.assertEqual(receipt['mappedStopLineSchema'],1);self.assertEqual(receipt['sha256'],hashlib.sha256(output.read_bytes()).hexdigest())


if __name__=='__main__':unittest.main()
