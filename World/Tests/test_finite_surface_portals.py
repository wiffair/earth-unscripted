"""Exact source portal forks retain cover beyond their finite exposed paving."""
import copy,json,unittest
from pathlib import Path
from unittest.mock import patch
import numpy as np
from shapely import wkt
import profile_safety,surface_portals,tunnel_profiles


def fixture():
    def decode(value):
        if isinstance(value,dict) and '__wkt__' in value:return wkt.loads(value['__wkt__'])
        if isinstance(value,dict):return {k:decode(v) for k,v in value.items()}
        if isinstance(value,list):return [decode(v) for v in value]
        return value
    features=decode(json.loads((Path(__file__).parent/'Fixtures/singapore-finite-surface-portal.json').read_text()))['features']
    for feature in features:
        for key in ('xy','originalXY','stations','sourceStations','heights','raw'):
            if key in feature:feature[key]=np.asarray(feature[key])
    return features


class FiniteSurfacePortals(unittest.TestCase):
    def test_actual_five_roads_reproduce_missing_cross_layer_surface_owner(self):
        with patch.object(surface_portals,'connect',side_effect=lambda features,connections:connections):
            with self.assertRaises(profile_safety.ProfileFitInfeasible):profile_safety.road_grades(fixture(),[],{},.75)

    def test_actual_roads_fit_with_full_underground_cover_grade_and_curvature(self):
        features=fixture();before={f['id'] for f in features}
        report=profile_safety.road_grades(features,[],{},.75)
        self.assertEqual(before,{f['id'] for f in features});self.assertEqual(5,len(features))
        self.assertLessEqual(report['maximumCurvatureRatio'],1.002)
        for feature in features:
            self.assertLessEqual(float(np.max(np.abs(np.diff(feature['heights'])/np.diff(feature['stations'])))),.250001)
        covers=tunnel_profiles.constraints(features)
        self.assertTrue(any(c['lower']['id']=='1312987526' for c in covers))
        for cover in covers:
            self.assertGreaterEqual(tunnel_profiles.minimum_gap(cover),cover['lower']['tunnelClearance']+tunnel_profiles.ROOF_COVER_METRES-1.e-5)
        portal=next(f for f in features if f['id']=='1413217011');join=next(j for j in portal['junctions'] if j.get('surfacePortal'))
        self.assertEqual('741167071',join['ownerId']);self.assertEqual('osm:5865064826',join['portalSourceNode'])
        self.assertTrue(join['stationBounded']);self.assertEqual(0.,join['stationMin'])
        self.assertLess(join['radius'],13.);self.assertLess(join['stationMax'],portal['sourceStations'][-1]-8.)

    def test_original_large_junction_radius_cannot_conform_whole_short_ramp(self):
        original=surface_portals.connect
        def oversized(features,connections):
            rows=original(features,connections);result=[]
            for lower,upper,point,radius in rows:
                if lower['id']=='1413217011' and upper['id']=='741167071':
                    radius=24.
                    for join in lower['junctions']:
                        if join.get('surfacePortal'):
                            join.update(radius=radius,stationMax=float(lower['sourceStations'][-1]))
                result.append((lower,upper,point,radius))
            return result
        with patch.object(surface_portals,'connect',side_effect=oversized):
            with self.assertRaises(profile_safety.ProfileFitInfeasible):profile_safety.road_grades(fixture(),[],{},.75)

    def test_independent_nodes_other_floors_and_bridge_decks_grant_no_owner(self):
        for case in ('independent-node','other-floor','bridge','buried-end'):
            with self.subTest(case=case):
                features=fixture();portal=next(f for f in features if f['id']=='1413217011');owner=next(f for f in features if f['id']=='741167071')
                if case=='independent-node':owner['originalNodeIds']=[str(n)+'-independent' for n in owner['originalNodeIds']]
                elif case=='other-floor':portal['tags']['level']='-2'
                elif case=='bridge':owner['bridge']=True
                else:portal['surfacePortals']=[False,False]
                profile_safety.junction_connections(features)
                self.assertFalse(any(j.get('surfacePortal') for j in portal['junctions']))

    def test_terminal_fragment_behind_portal_is_not_forward_paving_owner(self):
        features=[f for f in fixture() if f['id']!='741167071']
        profile_safety.junction_connections(features)
        portal=next(f for f in features if f['id']=='1413217011')
        self.assertFalse(any(j.get('surfacePortal') for j in portal['junctions']))


if __name__=='__main__':unittest.main()
