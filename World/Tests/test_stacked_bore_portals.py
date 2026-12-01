"""An untagged lower-bore exit cannot become an upper-bore roof by default."""
import json
from pathlib import Path
import unittest
import numpy as np
from shapely.geometry import LineString
import profile_safety,source_topology,tunnel_profiles
from test_tunnel_surface_mouth import road


class StackedBorePortals(unittest.TestCase):
    def fixture(self):
        data=json.loads((Path(__file__).parent/'Fixtures/san-francisco-stacked-bore-portal.json').read_text())
        for f in data['features']:
            for k in ['stations','xy','heights','raw','originalXY']:f[k]=np.asarray(f[k])
            f['line']=f['surfaceLine']=LineString(f['xy'])
        return data['features']

    def test_actual_lower_exit_does_not_roof_upper_bore(self):
        features=self.fixture();covers=tunnel_profiles.constraints(features)
        self.assertFalse(any(c['lower']['id']=='11415208' and c['upper']['id']=='52527662' for c in covers))
        self.assertTrue(any(c['lower']['id']=='50691047' and c['upper']['id']=='11415208' for c in covers))
        result=profile_safety.road_grades(features,[],{},.75)
        self.assertLessEqual(result['maximumCurvatureRatio'],1.002)
        self.assertTrue(all(r['passes'] for r in tunnel_profiles.cover_report(features)))

    def test_identical_geometry_without_actual_node_connection_keeps_roof(self):
        features=self.fixture();f=next(f for f in features if f['id']=='52527662')
        f['originalNodeIds']=[999000+i for i in range(len(f['originalXY']))]
        f['sourceNodeIds']=source_topology.point_identities(f['id'],f['originalXY'],f['originalNodeIds'],f['xy'])
        self.assertTrue(any(c['lower']['id']=='11415208' and c['upper']['id']=='52527662' for c in tunnel_profiles.constraints(features)))

    def test_explicit_surface_layer_is_not_replaced_by_inferred_portal_order(self):
        for key in ('layer','level'):
            with self.subTest(explicit=key):
                features=self.fixture();f=next(f for f in features if f['id']=='52527662');f['tags'][key]='0'
                self.assertTrue(any(c['lower']['id']=='11415208' and c['upper']['id']=='52527662' for c in tunnel_profiles.constraints(features)))

    def test_explicit_bridge_exit_keeps_full_roof(self):
        features=self.fixture();f=next(f for f in features if f['id']=='52527662');f['bridge']=True;f['tags']['bridge']='yes'
        self.assertTrue(any(c['lower']['id']=='11415208' and c['upper']['id']=='52527662' for c in tunnel_profiles.constraints(features)))

    def test_real_remote_crossing_keeps_full_roof(self):
        lower=road('lower',[(0,0),(0,120)],[1,2],'motorway',True)
        lower['layer']=-2;lower['tags']['layer']='-2'
        upper=road('upper',[(3,0),(3,100)],[3,4],'motorway',True)
        upper['layer']=-1;upper['tags']['layer']='-1'
        exit=road('exit',[(0,0),(0,-20),(20,-20),(20,65),(-20,65)],[1,5,6,7,8],'motorway')
        covers=tunnel_profiles.constraints([lower,upper,exit])
        crossing=[c for c in covers if c['lower']['id']=='upper' and c['upper']['id']=='exit']
        self.assertTrue(crossing)
        self.assertGreater(min(c['lowerStations'].min() for c in crossing),40.)

if __name__=='__main__':unittest.main()
