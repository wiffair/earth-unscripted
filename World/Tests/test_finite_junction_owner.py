"""Source endpoint paving must agree with native finite junction queries."""
import json
from pathlib import Path
import unittest
import numpy as np
from shapely.geometry import LineString
from shapely import wkt
import profile_safety


def owner(points):
    xy=np.asarray(points,dtype=float)
    return dict(xy=xy,line=LineString(xy),surfaceLine=LineString(xy),width=4.)


class FiniteJunctionOwnerTests(unittest.TestCase):
    def test_flat_open_caps_do_not_become_round_after_resampling(self):
        for points in ([[0,0],[0,10],[10,10]],[[0,0],[0,2],[0,4],[0,10],[10,10]]):
            query=profile_safety.FiniteJunctionOwner(owner(points),np.array([0.,0.]),24.)
            self.assertFalse(query.contains_projection(np.array([2.,-1.])))
            self.assertTrue(query.contains_projection(np.array([2.,0.])))
            self.assertTrue(query.contains_projection(np.array([2.,1.])))
        query=profile_safety.FiniteJunctionOwner(owner([[10,10],[0,10],[0,0]]),np.array([0.,0.]),24.)
        self.assertFalse(query.contains_projection(np.array([2.,-1.])))

    def test_internal_bend_wedge_and_closed_source_keep_paving(self):
        query=profile_safety.FiniteJunctionOwner(owner([[0,0],[0,10],[10,10]]),np.array([0.,10.]),24.)
        self.assertTrue(query.contains_projection(np.array([-1.,11.])))
        query=profile_safety.FiniteJunctionOwner(owner([[0,0],[0,10],[10,10],[10,0],[0,0]]),np.array([0.,0.]),24.)
        self.assertTrue(query.contains_projection(np.array([-1.,-1.])))

    def test_remote_segments_do_not_supply_a_junction_projection(self):
        query=profile_safety.FiniteJunctionOwner(owner([[100,100],[100,110]]),np.array([0.,0.]),24.)
        self.assertFalse(query.contains_projection(np.array([100.,105.])))

    def test_profile_centre_and_source_knots_match_finite_native_query(self):
        road=owner([[0,0],[0,10],[10,10]])
        road.update(stations=np.array([0.,10.,20.]),sourceStations=np.array([100.,110.,120.]),laneSections=[
            dict(station=100.,pavedLeft=1.,pavedRight=5.,laneEdges=[1.,5.]),
            dict(station=105.,pavedLeft=1.,pavedRight=5.,laneEdges=[1.,5.]),
            dict(station=120.,pavedLeft=1.,pavedRight=5.,laneEdges=[1.,5.])])
        query=profile_safety.FiniteJunctionOwner(road,np.array([0.,0.]),24.)
        self.assertFalse(query.contains_projection(np.array([3.,-1.])))
        self.assertTrue(query.contains_projection(np.array([3.,0.])))
        self.assertTrue(query.contains_projection(np.array([3.,1.])))

    def test_actual_san_francisco_approach_has_no_owner_past_tunnel_end(self):
        def unpack(value):
            if isinstance(value,dict):
                if '_geometryWKT' in value:return wkt.loads(value['_geometryWKT'])
                return {k:unpack(v) for k,v in value.items()}
            if isinstance(value,list):return [unpack(v) for v in value]
            return value
        fixture=json.loads((Path(__file__).parent/'Fixtures/san-francisco-finite-mouth.json').read_text())
        roads=unpack(fixture['roads'])
        for road in roads:
            for name in ('xy','originalXY','stations','sourceStations','heights','raw'):road[name]=np.asarray(road[name])
        by_id={r['id']:r for r in roads};tunnel=by_id['619590703'];approach=by_id['776401709']
        query=profile_safety.FiniteJunctionOwner(tunnel,tunnel['xy'][0],24.)
        for station in fixture['reportedApproachStations']:
            location=approach['line'].interpolate(station);point=np.asarray(location.coords[0])
            # The former distance-only target admitted both samples, clamping
            # them to a tunnel endpoint whose paving does not extend here.
            self.assertLess(tunnel['surfaceLine'].distance(location),(tunnel['width']+approach['width'])*.5+1.4)
            self.assertEqual(tunnel['line'].project(location),0.)
            self.assertFalse(query.contains_projection(point))
        self.assertTrue(query.contains_projection(tunnel['xy'][0]))


if __name__=='__main__':unittest.main()
