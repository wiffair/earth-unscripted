"""Synthetic retained-source checks: geometry assertions, no network/Unity runs."""
import sys
from pathlib import Path
import unittest
from unittest.mock import patch
import numpy as np
from shapely.geometry import LineString, Polygon, box
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'Source'))
import median_barriers as median

class Transform:
    def transform(self, x, y): return x, y

def road(identity, z, reverse=False, **changes):
    xy = np.array([(0., z), (240., z)])
    if reverse: xy = xy[::-1].copy()
    sections = [dict(station=s, laneEdges=[-3., 3.], pavedLeft=-4., pavedRight=4.) for s in (0., 240.)]
    f = dict(id=identity, sourceId=identity, category='road', kind='motorway',
        tags=dict(highway='motorway', ref='M1', oneway='yes'), oneway=True,
        xy=xy, line=LineString(xy), stations=np.array([0., 240.]),
        sourceStations=np.array([0., 240.]), sourceLength=240., heights=np.array([0., 0.]),
        width=8., laneSections=sections, laneCount=2, layer=0, level='0', bridge=False, tunnel=False)
    f.update(changes)
    return f

class MedianTests(unittest.TestCase):
    def derive(self, roads=None, **kwargs):
        return median.derive(kwargs.pop('source', {}), roads or [road('1', 12.), road('2', 0., True)],
            Transform(), np.array([0.,0.]), kwargs.pop('bounds', (-10.,-30.,250.,40.)), **kwargs)

    def test_left_and_right_traffic_inner_edge(self):
        left = self.derive(); self.assertTrue(left)
        self.assertTrue(all(abs(p['z']-6.) < 1.e-6 for p in left[0]['points']))
        self.assertTrue(self.derive([road('1',0.),road('2',12.,True)], traffic_side='right'))
        self.assertEqual([], self.derive(traffic_side='right'))

    def test_wide_level_height_bridge_service_and_missing_metadata(self):
        for a,b in [(road('1',20.),road('2',0.,True)),
                    (road('1',12.),road('2',0.,True,level='1')),
                    (road('1',12.),road('2',0.,True,layer=1)),
                    (road('1',12.),road('2',0.,True,heights=np.array([2.,2.]))),
                    (road('1',12.,bridge=True),road('2',0.,True,bridge=True)),
                    (road('1',12.,kind='service'),road('2',0.,True,kind='service')),
                    (road('1',12.,laneSections=[]),road('2',0.,True))]:
            self.assertEqual([], self.derive([a,b]))
        a=road('1',12.); del a['sourceStations']
        self.assertEqual([],self.derive([a,road('2',0.,True)]))

    def test_final_scalar_shoulders_without_transition_profile(self):
        roads=[road('1',12.,laneSections=[],travelWidth=6.,shoulderLeft=1.,shoulderRight=1.),
               road('2',0.,True,laneSections=[],travelWidth=6.,shoulderLeft=1.,shoulderRight=1.)]
        self.assertTrue(self.derive(roads))

    def test_unrelated_lane_diagnostic_does_not_replace_valid_physical_layout(self):
        clean=self.derive()
        diagnostic=['ambiguous continuing lane alignment', 'unresolved shoulder end context']
        self.assertEqual(clean, self.derive([road('1',12.,laneTransitionUnresolved=diagnostic),
            road('2',0.,True,laneTransitionUnresolved=diagnostic)]))
        invalids=[road('1',12.,laneSections=[]),
                  road('1',12.,sourceStations=np.array([240.,0.])),
                  road('1',12.,laneSections=[dict(station=0.,laneEdges=[-3.,3.],pavedLeft=4.,pavedRight=-4.)]),
                  road('1',12.,laneSections=[],travelWidth=6.,shoulderLeft=-1.,shoulderRight=1.)]
        for invalid in invalids:
            invalid['laneTransitionUnresolved']=diagnostic
            self.assertEqual([],self.derive([invalid,road('2',0.,True)]))
        self.assertEqual([],self.derive([road('1',12.,laneTransitionUnresolved=diagnostic),
            road('2',0.,True),road('3',-1.,True)]))

    def test_grade_follows_final_heights(self):
        out=self.derive([road('1',12.,heights=np.array([0.,12.])),road('2',0.,True,heights=np.array([12.,0.]))])
        self.assertTrue(out)
        self.assertGreater(out[0]['points'][-1]['y'], out[0]['points'][0]['y'])

    def test_same_name_ref_topology_and_ambiguous_pair(self):
        self.assertEqual([], self.derive([road('1',12.),road('2',0.,True,tags=dict(ref='M2'))]))
        self.assertEqual([],self.derive([road('1',12.),road('2',0.,True),road('3',-1.,True)]))
        self.assertEqual([],self.derive([road('1',12.),road('2',0.)]))

    def test_profile_taper_never_on_emitted_pavement(self):
        a=road('1',12.)
        a['laneSections']=[dict(station=0.,laneEdges=[-3.,3.],pavedLeft=-4.,pavedRight=4.),
                           dict(station=240.,laneEdges=[-3.,10.],pavedLeft=-4.,pavedRight=11.)]
        out=self.derive([a,road('2',0.,True)])
        self.assertTrue(out)
        import road_layout
        paved=road_layout.paved_footprint(a)
        for row in out:
            self.assertFalse(LineString([(p['x'],p['z']) for p in row['points']]).intersects(paved))

    def test_junction_opening_and_island(self):
        crossing=road('3',0.,kind='service',xy=np.array([(120.,-30.),(120.,30.)]),
            line=LineString([(120.,-30.),(120.,30.)]), laneSections=[],width=8.)
        island=box(50.,4.,65.,8.)
        out=self.derive([road('1',12.),road('2',0.,True),crossing],exclusion_shapes=[island])
        self.assertTrue(out)
        for row in out:
            line=LineString([(p['x'],p['z']) for p in row['points']])
            self.assertFalse(line.intersects(island))
            self.assertFalse(line.intersects(box(116.,-10.,124.,20.)))

    def test_mapped_inventory_and_raw_mapped_gaps_override(self):
        mapped=[dict(points=[dict(x=80.,y=0.,z=6.),dict(x=100.,y=0.,z=6.)])]
        self.assertEqual([],self.derive(mapped_barriers=mapped))
        source=dict(elements=[dict(type='way',id=99,tags=dict(barrier='guard_rail'),
            geometry=[dict(lon=80.,lat=6.),dict(lon=100.,lat=6.)])])
        self.assertEqual([],self.derive(source=source))

    def test_raw_source_junction_and_island(self):
        source=dict(elements=[dict(type='way',id=1,tags=dict(highway='motorway'),nodes=[1,2,3],
            geometry=[dict(lon=0.,lat=12.),dict(lon=120.,lat=12.),dict(lon=240.,lat=12.)]),
            dict(type='way',id=3,tags=dict(highway='service'),nodes=[2,4],
            geometry=[dict(lon=120.,lat=12.),dict(lon=120.,lat=6.)]),
            dict(type='way',id=4,tags={'area:highway':'traffic_island'},
            geometry=[dict(lon=x,lat=z) for x,z in [(50.,4.),(65.,4.),(65.,8.),(50.,8.),(50.,4.)]])])
        out=self.derive(source=source)
        for row in out:
            line=LineString([(p['x'],p['z']) for p in row['points']])
            self.assertFalse(line.intersects(box(115.,5.,125.,7.)))
            self.assertFalse(line.intersects(box(50.,4.,65.,8.)))

    def test_indexed_matches_independent_all_candidate_enumeration(self):
        # Independent brute broad phase returns every shape, with no tree or
        # bounds predicate. Production exact identity/distance/intersection
        # checks must produce precisely the same records.
        class BruteIndex:
            def __init__(self, shapes): self.shapes=list(shapes)
            def query(self, shape, padding=0.): return list(range(len(self.shapes)))
        roads=[road('1',12.),road('2',0.,True)]
        roads += [road(str(100+i),500.+i*100.,i%2 == 1) for i in range(12)]
        exclusions=[box(100.,4.,110.,8.),box(1000.,4.,1010.,8.)]
        mapped=[dict(points=[dict(x=1000.,y=0.,z=6.),dict(x=1100.,y=0.,z=6.)])]
        indexed=self.derive(roads, exclusion_shapes=exclusions,mapped_barriers=mapped)
        with patch.object(median, '_SpatialIndex', BruteIndex):
            brute=self.derive(roads, exclusion_shapes=exclusions,mapped_barriers=mapped)
        self.assertEqual(indexed, brute)
        index=median._SpatialIndex([r['line'] for r in roads])
        self.assertEqual([0,1],index.query(roads[0]['line'],60.))
        with patch.object(median,'_SpatialIndex',side_effect=AssertionError('early return')):
            self.assertEqual([], self.derive([road('1',12.,oneway=False)]))

    def test_degree_two_crossing_and_signal_nodes_preserve_openings(self):
        for highway in ('crossing','traffic_signals'):
            source=dict(elements=[dict(type='way',id=1,tags=dict(highway='motorway'),nodes=[1,2,3],
                geometry=[dict(lon=0.,lat=12.),dict(lon=120.,lat=12.),dict(lon=240.,lat=12.)]),
                dict(type='node',id=2,lon=120.,lat=12.,tags=dict(highway=highway))])
            output=self.derive(source=source)
            self.assertTrue(output)
            for record in output:
                line=LineString([(p['x'],p['z']) for p in record['points']])
                self.assertFalse(line.intersects(box(115.,5.,125.,7.)))

    def test_core_clipping_keeps_identity_and_phase(self):
        full=self.derive(); clipped=self.derive(bounds=(81.,-30.,159.,40.))
        for record in full+clipped:
            self.assertEqual(len(record['points']),len(record['sourceStations']))
            self.assertEqual([p['x'] for p in record['points']],record['sourceStations'])
        self.assertTrue(set(r['id'] for r in clipped).issubset(set(r['id'] for r in full)))
        self.assertTrue(any(r['startClipped'] for r in clipped));self.assertTrue(any(r['endClipped'] for r in clipped))
        self.assertEqual(81.,min(p['x'] for r in clipped for p in r['points']))
        self.assertEqual(full,self.derive([road('2',0.,True),road('1',12.)]))
        halo=[]
        for identity,z,reverse in [('1',12.,False),('2',0.,True)]:
            xy=np.array([(40.,z),(200.,z)])
            if reverse: xy=xy[::-1].copy()
            halo.append(road(identity,z,reverse,xy=xy,line=LineString(xy),
                stations=np.array([0.,160.]),sourceStations=np.array([40.,200.])))
        self.assertEqual(clipped,self.derive(halo,bounds=(81.,-30.,159.,40.)))

if __name__ == '__main__': unittest.main()
