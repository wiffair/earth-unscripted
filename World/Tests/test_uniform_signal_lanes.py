"""Light source metadata/flat geometry regressions; no scene or build required."""
import copy
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'Source'))
import numpy as np
from shapely.geometry import LineString, Point
import lane_transitions
import road_layout


def fixture(tags, side='left', count_override=None):
    tags=dict({'highway':'primary', 'shoulder':'no'}, **tags)
    reverse=tags.get('oneway')=='-1'
    layout=road_layout.layout(tags,6.8,side,reverse)
    if count_override is not None:layout['laneCount']=count_override
    xy=np.asarray([[0.,100.],[0.,60.],[0.,0.]]) if reverse else np.asarray([[0.,0.],[0.,40.],[0.,100.]])
    line=LineString(xy)
    source=dict(sourceId='uniform',originalXY=xy.copy(),originalNodeIds=[1,2,3],tags=tags,layout=layout,
                oneway=road_layout.one_way(tags)[0],layer=0,bridge=False,tunnel=False,roundabout=False,speedMps=12.)
    feature=dict(id='flat',sourceId='uniform',category='road',xy=xy.copy(),line=line,stations=np.asarray([0.,40.,100.]),
                 heights=np.asarray([8.,8.5,10.]),sourceNodeIds=['1','2','3'],**layout)
    feature['surfaceLine']=road_layout.surface_line(feature)
    return source,feature


class UniformSignalLanes(unittest.TestCase):
    def apply(self,tags,side='left',count_override=None):
        source,feature=fixture(tags,side,count_override)
        base=copy.deepcopy(feature)
        # Flat unconnected source: expected station provenance is derived from
        # the input polyline, independent of the implementation under test.
        line = LineString(source['originalXY'])
        base['sourceStations'] = np.asarray([line.project(Point(p)) for p in base['xy']], dtype=float)
        base['sourceLength'] = float(line.length)
        before_xy=source['originalXY'].copy()
        result=lane_transitions.apply_source_profiles([feature],[source],side)
        self.assertEqual(result['profiledSources'],0)
        self.assertNotIn('laneSections',feature)
        self.assertNotIn('laneThroughMap',feature)
        # All baseline feature state remains equal except optional new metadata.
        self.assertEqual(set(feature)-{'laneDirections'},set(base))
        for key in base:
            if isinstance(base[key],np.ndarray):np.testing.assert_array_equal(feature[key],base[key])
            elif hasattr(base[key],'equals_exact'):self.assertTrue(feature[key].equals_exact(base[key],0),key)
            else:self.assertEqual(feature[key],base[key],key)
        np.testing.assert_array_equal(source['originalXY'],before_xy)
        self.assertTrue(road_layout.paved_footprint(feature).equals_exact(road_layout.paved_footprint(base),0))
        self.assertTrue(road_layout.surface_line(feature).equals_exact(road_layout.surface_line(base),0))
        self.assertEqual(road_layout.profile_at(feature,50),road_layout.profile_at(base,50))
        return feature

    def test_uniform_oneway_asymmetric_paved_shoulder_geometry_unchanged(self):
        # Mathern-like: source running +/-3.4; paved centre offset -1.5.
        f=self.apply({'lanes':'2','oneway':'yes','shoulder':'left','shoulder:left:width':'3','turn:lanes':'left|through'})
        self.assertEqual(f['laneDirections'],[1,1])
        self.assertAlmostEqual(f['travelWidth'],6.8)
        self.assertAlmostEqual(f['width'],9.8)
        self.assertAlmostEqual(f['roadCentreOffset'],-1.5)
        self.assertEqual(road_layout.profile_at(f,50)['laneEdges'],[-3.4,3.4])

    def test_uniform_directional_blocks_lht_and_rht(self):
        for side,expected in [('left',[1,1,-1]),('right',[-1,1,1])]:
            f=self.apply({'lanes':'3','oneway':'no','lanes:forward':'2','lanes:backward':'1',
                          'turn:lanes:forward':'left|through','turn:lanes:backward':'right'},side)
            self.assertEqual(f['laneDirections'],expected)

    def test_negative_oneway_is_normalized_without_reversing_travel_lane_tokens(self):
        f=self.apply({'lanes':'2','oneway':'-1','lanes:backward':'2','lanes:forward':'0','turn:lanes:backward':'left|through'})
        self.assertEqual(f['laneDirections'],[1,1])

    def test_unknown_inconsistent_and_shared_lane_counts_do_not_emit(self):
        cases=[{'oneway':'yes'}, {'lanes':'2','oneway':'no'},
               {'lanes':'2','oneway':'reversible','lanes:forward':'1','lanes:backward':'1'},
               {'lanes':'3','oneway':'no','lanes:forward':'1','lanes:backward':'1'},
               {'lanes':'2','oneway':'yes','lanes:backward':'1'},
               {'lanes':'2','oneway':'-1','lanes:forward':'2'},
               {'lanes':'2','oneway':'yes','lanes:backward':'unknown'},
               {'lanes':'3','oneway':'no','lanes:both_ways':'1'},
               {'lanes':'3','oneway':'no','lanes:forward':'1','lanes:backward':'1','lanes:both_ways':'unknown'},
               {'lanes':'3','oneway':'no','lanes:forward':'1','lanes:backward':'1','lanes:both_ways':'2'},
               {'lanes':'3','oneway':'yes','lanes:both_ways':'1'},
               {'lanes':'2','oneway':'yes','cycleway:lanes':'lane|no'},
               {'lanes':'2','oneway':'yes','width:lanes':'2.5|4.3'},
               {'lanes':'2','oneway':'yes','width:lanes:forward':'3|3'},
               {'lanes':'2','oneway':'yes','placement':'unknown'},
               {'lanes':'2','oneway':'yes','oneway:conditional':'no @ (night)'},
               {'lanes':'2','oneway':'yes','access:lanes':'variable|yes'}]
        for tags in cases:
            with self.subTest(tags=tags):self.assertNotIn('laneDirections',self.apply(tags))
        self.assertNotIn('laneDirections',self.apply({'lanes':'2','oneway':'yes'},count_override=3))

    def test_explicit_shared_centre_preserves_geometry_and_known_direction_blocks(self):
        for side,expected in [('left',[1,0,-1]),('right',[-1,0,1])]:
            f=self.apply({'lanes':'3','oneway':'no','width':'9','lanes:forward':'1',
                          'lanes:backward':'1','lanes:both_ways':'1',
                          'turn:lanes:forward':'left','turn:lanes:backward':'right'},side)
            self.assertEqual(f['laneDirections'],expected)
            self.assertEqual(f['laneCount'],3)

    def test_mapped_placement_keeps_real_profile(self):
        source,feature=fixture({'lanes':'2','oneway':'yes','placement':'left_of:1'})
        lane_transitions.apply_source_profiles([feature],[source])
        self.assertIn('laneSections',feature)
        self.assertEqual(feature['laneDirections'],[1,1])
        self.assertEqual(feature['laneSections'][0]['laneEdges'],[0.,3.4,6.8])


if __name__=='__main__':unittest.main()
