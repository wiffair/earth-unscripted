import unittest,json
from pathlib import Path
import numpy as np
from shapely.geometry import Point,LineString
import build_map,profile_safety,source_topology
from structure_mouths import BridgeApproachMouths,shared_width_mouths


def road(identity,xy,nodes,bridge=False,layer=0):
    original=np.asarray(xy,dtype=float);line=LineString(original);stations,sampled=build_map.line_samples(line)
    return dict(id=identity,sourceId=identity,kind='service',category='road',width=4.,roundabout=False,bridge=bridge,tunnel=False,layer=layer,tags={},originalXY=original,originalNodeIds=nodes,xy=sampled,stations=stations,heights=np.zeros(len(sampled)),line=line,surfaceLine=line,sourceNodeIds=source_topology.point_identities(identity,original,nodes,sampled))


class BridgeMouths(unittest.TestCase):
    def fixture(self,shared=True,far=False,other_floor=False):
        distance=100 if far else 10
        bridge=road('bridge',[(0,0),(120,0)],[1,2],True,1)
        approach=road('approach',[(0,0),(-distance,-distance)],[1,3])
        lower=road('lower',[(-distance,-distance),(30,-distance)],[3 if shared else 33,4],layer=2 if other_floor else 0)
        features=[bridge,approach,lower]
        return bridge,lower,BridgeApproachMouths(features,profile_safety.junction_connections(features))

    def test_actual_surface_junction_at_bridge_approach_is_one_mouth(self):
        bridge,lower,index=self.fixture();windows=index.windows(bridge,lower)
        self.assertEqual(len(windows),1)
        self.assertLess(Point(windows[0][0]).distance(Point(3,-5)),windows[0][1])

    def test_later_span_crossing_stays_outside_connected_mouth(self):
        bridge,lower,index=self.fixture()
        self.assertTrue(all(Point(p).distance(Point(70,0))>radius for p,radius in index.windows(bridge,lower)))

    def test_coincident_but_different_source_nodes_have_no_opening(self):
        bridge,lower,index=self.fixture(shared=False);self.assertFalse(index.windows(bridge,lower))

    def test_remote_connected_junction_has_no_local_opening(self):
        bridge,lower,index=self.fixture(far=True);self.assertFalse(index.windows(bridge,lower))

    def test_another_source_floor_has_no_opening(self):
        bridge,lower,index=self.fixture(other_floor=True);self.assertFalse(index.windows(bridge,lower))


class SharedWidthMouths(unittest.TestCase):
    def fixture(self):
        data=json.loads((Path(__file__).parent/'Fixtures/shared-shallow-bridge-fork.json').read_text())
        for feature in data.values():
            feature['originalXY']=np.asarray(feature['originalXY']);feature['line']=LineString(feature['originalXY'])
        return data['upper'],data['lower']

    def test_retained_shallow_fork_is_join_but_later_underpass_is_not(self):
        upper,lower=self.fixture();crossings=list(upper['line'].intersection(lower['line']).geoms)
        nonshared=[p for p in crossings if p.distance(Point(lower['originalXY'][0]))>1.]
        nonshared.sort(key=lambda p:lower['line'].project(p))
        self.assertEqual(len(nonshared),2)
        mouths=shared_width_mouths(upper,lower,nonshared[0]);self.assertEqual(len(mouths),1)
        self.assertAlmostEqual(mouths[0][1],25.530452820070185,places=6)
        self.assertFalse(shared_width_mouths(upper,lower,nonshared[1]))
        self.assertGreater(nonshared[1].distance(Point(mouths[0][0])),mouths[0][1])

    def test_equal_coordinates_without_shared_source_ids_keep_both_crossings(self):
        upper,lower=self.fixture();lower['originalNodeIds']=[999999,999998]
        for point in upper['line'].intersection(lower['line']).geoms:
            if point.distance(Point(lower['originalXY'][0]))>1:self.assertFalse(shared_width_mouths(upper,lower,point))

    def test_explicit_different_level_never_becomes_same_floor_mouth(self):
        upper,lower=self.fixture();upper['tags']['level']='2';lower['tags']['level']='1'
        for point in upper['line'].intersection(lower['line']).geoms:self.assertFalse(shared_width_mouths(upper,lower,point))

if __name__=='__main__':unittest.main()
