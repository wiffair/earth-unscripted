"""Slow access ramps keep finite driving envelopes and full tunnel headroom."""
import copy,json,unittest
from pathlib import Path
from unittest.mock import patch
import numpy as np
from shapely import wkt
import profile_safety as safety
import tunnel_profiles


def fixture():
    def decode(v):
        if isinstance(v,dict) and '__wkt__' in v:return wkt.loads(v['__wkt__'])
        if isinstance(v,dict):return {k:decode(x) for k,x in v.items()}
        if isinstance(v,list):return [decode(x) for x in v]
        return v
    roads=decode(json.loads((Path(__file__).parent/'Fixtures/sydney-access-link-envelope.json').read_text()))['features']
    for f in roads:
        for key in ['xy','originalXY','stations','sourceStations','heights','raw']:
            if key in f:f[key]=np.asarray(f[key])
    return roads


class AccessLinkEnvelopes(unittest.TestCase):
    def test_actual_five_roads_refuse_mainline_envelope(self):
        with patch.object(safety,'low_speed_access_link',return_value=False):
            with self.assertRaises(safety.ProfileFitInfeasible):
                safety.road_grades(fixture(),[],{},.75)

    def test_actual_links_fit_with_every_road_tag_and_roof_retained(self):
        roads=fixture();tags=copy.deepcopy([f['tags'] for f in roads]);before=tunnel_profiles.constraints(roads)
        result=safety.road_grades(roads,[],{},.75)
        self.assertEqual(tags,[f['tags'] for f in roads]);self.assertEqual(5,len(roads))
        self.assertLessEqual(result['maximumCurvatureRatio'],1.002)
        after=tunnel_profiles.constraints(roads)
        self.assertEqual([(c['upper']['id'],c['lower']['id'],len(c['upperStations'])) for c in before],
                         [(c['upper']['id'],c['lower']['id'],len(c['upperStations'])) for c in after])
        self.assertTrue(after)
        for c in after:
            self.assertGreaterEqual(tunnel_profiles.minimum_gap(c),c['lower']['tunnelClearance']+tunnel_profiles.ROOF_COVER_METRES-1.e-5)
        for f in roads:
            grade=float(np.max(np.abs(np.diff(f['heights'])/np.diff(f['stations']))))
            self.assertLessEqual(grade,safety.grade_limit(f)+1.e-5)

    def test_speed_units_and_fast_links_mainlines_and_roundabouts(self):
        def road(kind='motorway_link',speed='',**other):
            return dict(category='road',kind=kind,roundabout=False,width=6.8,
                        tags=dict(highway=kind,maxspeed=speed),**other)
        for value in ('40','50','30 mph',''):
            f=road(speed=value);self.assertEqual(.18,safety.grade_limit(f));self.assertEqual(.004,safety.curvature_limit(f))
        for value in ('51','40 mph','GB:motorway','GB:nsl_single'):
            f=road(speed=value);self.assertEqual(.10,safety.grade_limit(f));self.assertEqual(.001,safety.curvature_limit(f))
        for kind in ('motorway','trunk','primary'):
            f=road(kind,'30');self.assertEqual(.10,safety.grade_limit(f));self.assertLess(safety.curvature_limit(f),.004)
        f=road(speed='30');f['roundabout']=True
        self.assertEqual(.02,safety.grade_limit(f));self.assertEqual(.0025,safety.curvature_limit(f))
        f=road(speed='0');self.assertFalse(safety.low_speed_access_link(f))

    def test_impossible_clearance_is_still_refused(self):
        roads=fixture()
        for f in roads:
            if f['tunnel']:f['tunnelClearance']=100.
        with self.assertRaises(safety.ProfileFitInfeasible):safety.road_grades(roads,[],{},.75)


if __name__=='__main__':unittest.main()
