"""A short real approach cannot turn its connected surface road into a roof."""
import copy,json
from pathlib import Path
import unittest
import numpy as np
from shapely.geometry import LineString
import profile_safety,source_topology,tunnel_profiles


class SplitSurfacePortal(unittest.TestCase):
    def fixture(self):
        data=json.loads((Path(__file__).parent/'Fixtures/singapore-split-portal-approach.json').read_text())
        for f in data['features']:
            for key in ['xy','originalXY','stations','sourceStations','heights','raw']:
                if key in f:f[key]=np.asarray(f[key])
            f['line']=f['surfaceLine']=LineString(f['xy'])
        return data['features']

    def false_roof(self,features):
        return [c for c in tunnel_profiles.constraints(features)if c['upper']['sourceId']=='464207635' and c['lower']['sourceId']=='829970085']

    def test_actual_split_approach_retains_all_public_roads_and_strict_fit(self):
        features=self.fixture();tags=copy.deepcopy([f['tags']for f in features])
        self.assertFalse(self.false_roof(features))
        tunnel=next(f for f in features if f['sourceId']=='829970085')
        join=next(j for j in tunnel['junctions']if j['ownerId']=='464207635')
        self.assertAlmostEqual(join['portalSourceDistanceMetres'],1.9225716023200847)
        self.assertEqual(join['portalSourceWays'],['1219289318'])
        self.assertEqual(join['portalSourcePath'],['osm:7746366198','osm:7746366197'])
        fit=profile_safety.road_grades(features,[],{},.75)
        self.assertLessEqual(fit['maximumCurvatureRatio'],1.002)
        self.assertTrue(all(c['passes']for c in tunnel_profiles.cover_report(features)))
        self.assertEqual(tags,[f['tags']for f in features]);self.assertEqual(len(features),3)

    def test_nearby_pavement_without_actual_node_path_retains_roof(self):
        features=self.fixture();approach=next(f for f in features if f['sourceId']=='1219289318')
        approach['originalNodeIds'][0]=900000001
        approach['sourceNodeIds']=source_topology.point_identities(approach['id'],approach['originalXY'],approach['originalNodeIds'],approach['xy'])
        self.assertTrue(self.false_roof(features))

    def test_different_explicit_floor_and_bridge_approach_retain_roof(self):
        for change in ['floor','bridge']:
            with self.subTest(change=change):
                features=self.fixture()
                if change=='floor':next(f for f in features if f['sourceId']=='464207635')['tags']['level']='1'
                else:next(f for f in features if f['sourceId']=='1219289318')['bridge']=True
                self.assertTrue(self.false_roof(features))

    def test_nearby_returning_road_with_long_source_path_cannot_open_portal(self):
        features=self.fixture();approach=next(f for f in features if f['sourceId']=='1219289318');a,b=approach['originalXY']
        approach['originalXY']=np.array([a,a+[20.,0.],b+[20.,0.],b])
        approach['originalNodeIds']=[7746366197,900000001,900000002,7746366198]
        approach['sourceNodeIds']=source_topology.point_identities(approach['id'],approach['originalXY'],approach['originalNodeIds'],approach['xy'])
        self.assertTrue(self.false_roof(features))


if __name__=='__main__':unittest.main()
