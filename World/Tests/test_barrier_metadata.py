import unittest
from unittest.mock import patch
import numpy as np
from shapely.geometry import LineString
import barrier_metadata
class Identity:
 def transform(self,x,z):return x,z

def layer(tags):return int(tags.get('layer','0'))
def way(i,points,tags,nodes=None):return dict(type='way',id=i,nodes=nodes or [i*10+j for j in range(len(points))],geometry=[dict(lon=x,lat=z) for x,z in points],tags=tags)
def road(i=1,z=0,y=0,**kwargs):
 line=LineString([(-40,z),(40,z)])
 return dict(id=str(i),sourceId=str(i),category='road',line=line,xy=np.asarray(line.coords),stations=np.array([0.,80.]),heights=np.array([y,y]),width=6.,travelWidth=6.,layer=kwargs.pop('layer',0),bridge=kwargs.pop('bridge',False),tunnel=kwargs.pop('tunnel',False),tags={},sourceNodeIds=[],**kwargs)
class MappedBarriers(unittest.TestCase):
 def prepare(self,rows,roads=None,bounds=(-60,-60,60,60)):
  return barrier_metadata.derive(dict(elements=rows),roads if roads is not None else [road()],Identity(),np.zeros(2),bounds,layer)
 def test_material_dimensions_and_exact_source_openings(self):
  a=way(10,[(-20,4),(-2,4)],dict(barrier='jersey_barrier',material='plastic',height='1.25',width='.6'))
  b=way(11,[(2,4),(20,4)],dict(barrier='guard_rail'))
  rows=self.prepare([a,b,a]);self.assertEqual(len(rows),2)
  self.assertEqual(rows[0]['material'],'plastic');self.assertEqual(rows[0]['height'],1.25)
  self.assertEqual(rows[0]['points'][-1]['x'],-2);self.assertEqual(rows[1]['points'][0]['x'],2)
  self.assertEqual(rows[0]['startNodeId'],'osm:100');self.assertFalse(rows[0]['endClipped'])
 def test_crossing_road_clips_barrier_not_road_or_islands(self):
  rows=self.prepare([way(10,[(-20,4),(20,4)],dict(barrier='guard_rail'))],[road(),dict(road(2),line=LineString([(0,-30),(0,30)]))])
  self.assertEqual(len(rows),2)
  self.assertLess(rows[0]['points'][-1]['x'],-3);self.assertGreater(rows[1]['points'][0]['x'],3)
 def test_owned_clip_preserves_negative_coordinates_and_topology(self):
  row=way(10,[(-100,4),(100,4)],dict(barrier='guard_rail'))
  records=self.prepare([row],bounds=(-10,-10,10,10));self.assertEqual(len(records),1)
  self.assertEqual(records[0]['minX'],-10);self.assertEqual(records[0]['maxX'],10)
  self.assertTrue(records[0]['startClipped']);self.assertTrue(records[0]['endClipped'])
 def test_no_untagged_barrier_on_upper_or_ambiguous_lower_road(self):
  row=way(10,[(-20,4),(20,4)],dict(barrier='guard_rail'))
  upper=road(2,z=4,y=9,bridge=True,layer=1)
  self.assertFalse(self.prepare([row],[upper]));self.assertFalse(self.prepare([row],[road(),upper]))
 def test_mapped_elevated_level_uses_real_road_height_and_not_ground(self):
  row=way(10,[(-20,7),(20,7)],dict(barrier='guard_rail',bridge='yes',layer='1'))
  upper=road(2,z=3,y=9,bridge=True,layer=1)
  records=self.prepare([row],[road(),upper]);self.assertTrue(records)
  self.assertTrue(all(p['y']==9 for r in records for p in r['points']))
  self.assertEqual(records[0]['roadSourceId'],'2')
 def test_existing_bridge_edge_is_not_doubled(self):
  row=way(10,[(-20,3.16),(20,3.16)],dict(barrier='guard_rail',bridge='yes',layer='1'))
  self.assertFalse(self.prepare([row],[road(2,y=9,bridge=True,layer=1)]))
 def test_lane_profile_taper_does_not_have_maximum_width_everywhere(self):
  f=road();f['sourceStations']=np.array([0.,80.]);f['laneSections']=[dict(station=0,laneEdges=[-3,3],pavedLeft=-3,pavedRight=3),dict(station=80,laneEdges=[-3,7],pavedLeft=-3,pavedRight=7)]
  rows=self.prepare([way(10,[(-30,-4),(30,-4)],dict(barrier='guard_rail'))],[f]);self.assertTrue(rows)
  # Increasing right offset is negative world Z for this source direction.
  self.assertLess(rows[0]['maxX'],0)
 def test_source_opening_nodes_cut_only_connected_barrier(self):
  row=way(10,[(-20,4),(0,4),(20,4)],dict(barrier='guard_rail'),[100,101,102])
  node=dict(type='node',id=101,lon=0,lat=4,tags=dict(barrier='entrance',width='4'))
  records=self.prepare([row,node]);self.assertEqual(len(records),2)
  self.assertAlmostEqual(records[0]['maxX'],-2);self.assertAlmostEqual(records[1]['minX'],2)
  node['id']=999;self.assertEqual(len(self.prepare([row,node])),1)
 def test_source_post_station_phase_survives_different_owned_clips(self):
  row=way(10,[(-100,4),(100,4)],dict(barrier='guard_rail'))
  a=self.prepare([row],bounds=(-10,-10,10,10))[0]
  b=self.prepare([row],bounds=(-9,-10,9,10))[0]
  self.assertEqual(a['sourceStations'][0],90);self.assertEqual(b['sourceStations'][0],91)
  self.assertAlmostEqual(a['sourceStations'][-1],110);self.assertAlmostEqual(b['sourceStations'][-1],109)
 def test_indexed_association_matches_independent_all_roads_reference(self):
  roads=[road(i,z=i*30,y=0) for i in range(1,80)]
  roads.extend([road(),road(100,z=4,y=9,bridge=True,layer=1)])
  rows=[way(10,[(-20,4),(20,4)],dict(barrier='guard_rail')),way(11,[(-20,34),(20,34)],dict(barrier='guard_rail')),way(12,[(-20,8),(20,8)],dict(barrier='guard_rail',layer='1',bridge='yes'))]
  audit={};actual=barrier_metadata.derive(dict(elements=rows),roads,Identity(),np.zeros(2),(-60,-60,60,60),layer,audit)
  def brute(index,p):
   return [f for f in index.roads if f['line'].distance(p)<max(12.,max((s['pavedRight']-s['pavedLeft'] for s in f.get('laneSections',[])),default=f['width'])*.5+5)]
  with patch.object(barrier_metadata._RoadIndex,'near',brute):expected=self.prepare(rows,roads)
  self.assertEqual(actual,expected);self.assertGreater(audit['spatialQueries'],0)
  self.assertLess(audit['broadPhaseCandidates'],audit['spatialQueries']*len(roads))
 def test_malformed_geometry_and_invalid_massive_dimensions_are_omitted(self):
  row=way(10,[(-20,4),(20,4)],dict(barrier='guard_rail',height='100'))
  self.assertFalse(self.prepare([row]));row['tags']['height']='.8';row['geometry'][0]=None;self.assertFalse(self.prepare([row]))
if __name__=='__main__':unittest.main()
