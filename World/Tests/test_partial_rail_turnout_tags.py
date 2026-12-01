"""Shared rail height ports and tunnel roofs must agree despite partial tags."""
import copy,json
from pathlib import Path
import unittest
import numpy as np
from shapely.geometry import LineString,Point
import profile_safety,source_topology,tunnel_profiles


class PartialRailTurnoutTags(unittest.TestCase):
    def fixture(self):
        data=json.loads((Path(__file__).parent/'Fixtures/tokyo-rail-turnout-tags.json').read_text())
        for f in data['features']:
            for key in ['xy','originalXY','stations','sourceStations','heights','raw']:
                if key in f:f[key]=np.asarray(f[key])
            f['line']=f['surfaceLine']=LineString(f['xy'])
        return data['features']

    def test_actual_partial_gauge_and_floor_tags_do_not_create_turnout_roof(self):
        features=self.fixture();before=copy.deepcopy([f['tags']for f in features])
        junctions=source_topology.UndergroundRailJunctions(features)
        self.assertTrue(junctions.connected_at(*features,Point(1340.,1493.)))
        self.assertEqual(tunnel_profiles.constraints(features),[])
        result=profile_safety.road_grades(features,[],{},.75)
        self.assertLessEqual(result['maximumCurvatureRatio'],1.002)
        self.assertEqual(before,[f['tags']for f in features])

    def test_same_geometry_without_source_connection_retains_full_roof(self):
        features=self.fixture();siding=next(f for f in features if f['sourceId']=='94329278')
        siding['originalNodeIds']=[900000001,900000002]
        siding['sourceNodeIds']=source_topology.point_identities(siding['id'],siding['originalXY'],siding['originalNodeIds'],siding['xy'])
        self.assertTrue(tunnel_profiles.constraints(features))

    def test_explicitly_different_floors_remain_separate_at_the_raw_node(self):
        features=self.fixture();main=next(f for f in features if f['sourceId']=='664282379');main['tags']['level']='-2'
        junctions=source_topology.UndergroundRailJunctions(features)
        self.assertFalse(junctions.connected_at(*features,Point(1340.,1493.)))
        self.assertTrue(tunnel_profiles.constraints(features))

    def test_matching_gauge_does_not_restore_a_different_floor_connection(self):
        features=self.fixture();main=next(f for f in features if f['sourceId']=='664282379');main['tags']['level']='-2'
        next(f for f in features if f is not main)['tags']['gauge']='1435'
        self.assertFalse(source_topology.UndergroundRailJunctions(features).connected_at(*features,Point(1340.,1493.)))


if __name__=='__main__':unittest.main()
