"""A returning tunnel ramp cannot inherit its remote exit junction height."""
import json
from pathlib import Path
import unittest
import numpy as np
from shapely import wkt
import profile_safety,tunnel_profiles

def retained_roads():
    def unpack(value):
        if isinstance(value,dict):
            if '_geometryWKT' in value:return wkt.loads(value['_geometryWKT'])
            return {k:unpack(v) for k,v in value.items()}
        if isinstance(value,list):return [unpack(v) for v in value]
        return value
    fixture=json.loads((Path(__file__).parent/'Fixtures/singapore-returning-tunnel-mouth.json').read_text())
    roads=unpack(fixture['roads'])
    for road in roads:
        for key in ('xy','originalXY','stations','sourceStations','heights','raw'):road[key]=np.asarray(road[key])
    return roads

class ReturningJunctionMouth(unittest.TestCase):
    def test_actual_retained_tunnel_ramp_fits_with_full_cover_and_grade_validation(self):
        roads=retained_roads()
        report=profile_safety.road_grades(roads,[],{},.75)
        self.assertGreater(report['tunnelCoverSamples'],100)
        self.assertLessEqual(report['maximumCurvatureRatio'],1.000001)
        for cover in tunnel_profiles.constraints(roads):
            upper,lower=cover['upper'],cover['lower']
            us,ls=tunnel_profiles.constraint_stations(cover)
            gaps=np.interp(us,upper['stations'],upper['heights'])-np.interp(ls,lower['stations'],lower['heights'])
            self.assertGreaterEqual(float(np.min(gaps)),lower['tunnelClearance']+tunnel_profiles.ROOF_COVER_METRES-1.e-6)
        ramp=next(r for r in roads if r['id']=='1294681858')
        join=next(j for j in ramp['junctions'] if j['ownerId']=='1294681852')
        self.assertTrue(join['stationBounded'])
        self.assertGreater(join['stationMin'],20.)
        self.assertLessEqual(join['stationMax'],ramp['sourceStations'][-1]+1.e-8)
        self.assertGreater(abs(ramp['heights'][0]-ramp['heights'][-1]),4.)

    def test_bounds_use_original_source_station_offset_after_clipping(self):
        road=dict(xy=np.array([[0.,0.],[10.,0.],[20.,0.]]),stations=np.array([0.,10.,20.]),sourceStations=np.array([300.,310.,320.]))
        self.assertEqual(profile_safety.junction_station_window(road,2,8.),(312.,320.))

if __name__=='__main__':unittest.main()
