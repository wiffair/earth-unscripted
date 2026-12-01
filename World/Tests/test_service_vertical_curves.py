"""Actual public access ramps need headroom and finite low-speed curves."""
import copy,json,unittest
from pathlib import Path
from unittest.mock import patch
import numpy as np
from shapely import wkt
import profile_safety
import tunnel_profiles


def fixture():
    def decode(value):
        if isinstance(value,dict)and '__wkt__'in value:return wkt.loads(value['__wkt__'])
        if isinstance(value,dict):return {k:decode(v)for k,v in value.items()}
        if isinstance(value,list):return [decode(v)for v in value]
        return value
    rows=decode(json.loads((Path(__file__).parent/'Fixtures/cape-town-service-vertical-curve.json').read_text()))['features']
    for row in rows:
        for key in ['xy','originalXY','stations','sourceStations','heights','raw']:
            if key in row:row[key]=np.asarray(row[key])
    return rows


class ServiceVerticalCurves(unittest.TestCase):
    def test_actual_nine_public_roads_reproduce_old_comfort_refusal(self):
        original=profile_safety.curvature_limit
        with patch.object(profile_safety,'curvature_limit',side_effect=lambda f:.004 if f['category']=='road'and f['kind']=='service'else original(f)):
            with self.assertRaises(profile_safety.ProfileFitInfeasible):
                profile_safety.road_grades(fixture(),[],{},.75)

    def test_actual_roads_fit_without_dropping_roads_or_lowering_headroom(self):
        roads=fixture();before={f['id']for f in roads}
        result=profile_safety.road_grades(roads,[],{},.75)
        self.assertEqual(before,{f['id']for f in roads})
        self.assertEqual(9,len(roads))
        self.assertLessEqual(result['maximumCurvatureRatio'],1.002)
        self.assertLess(result['maximumCorrectionMetres'],4.1)
        self.assertEqual(profile_safety.VERTICAL_CURVE_RECIPE,result['verticalCurveRecipe'])
        self.assertIn('not surveyed',result['profileQuality'])
        for road in roads:
            self.assertLessEqual(float(np.max(np.abs(np.diff(road['heights'])/np.diff(road['stations'])))),profile_safety.grade_limit(road)+1.e-6)
        covers=tunnel_profiles.constraints(roads);self.assertTrue(covers)
        for cover in covers:
            self.assertGreaterEqual(tunnel_profiles.minimum_gap(cover),cover['lower']['tunnelClearance']+tunnel_profiles.ROOF_COVER_METRES-1.e-5)

    def test_service_envelope_does_not_make_impossible_headroom_pass(self):
        roads=fixture()
        for road in roads:
            if road['tunnel']:road['tunnelClearance']=50.
        with self.assertRaises(profile_safety.ProfileFitInfeasible):
            profile_safety.road_grades(roads,[],{},.75)

    def test_through_roads_rail_and_roundabouts_keep_their_envelopes(self):
        def limit(category,kind,roundabout=False):
            return profile_safety.curvature_limit(dict(category=category,kind=kind,roundabout=roundabout))
        self.assertEqual(.001,limit('road','motorway'))
        self.assertEqual(.0015,limit('road','primary'))
        self.assertEqual(.0025,limit('road','tertiary'))
        self.assertEqual(.0025,limit('road','service',True))
        self.assertEqual(.0005,limit('rail','rail'))
        self.assertEqual(.004,limit('road','residential'))


if __name__=='__main__':unittest.main()
