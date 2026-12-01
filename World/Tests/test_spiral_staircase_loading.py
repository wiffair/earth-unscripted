"""Exact native spiral-stair regression; numeric tests are not native passes."""
import json
from pathlib import Path
import unittest
import numpy as np
from shapely.geometry import LineString,Point
import profile_safety,road_layout


class SpiralStaircaseLoading(unittest.TestCase):
    def fixture(self):
        data=json.loads((Path(__file__).parent/'Fixtures/auckland-exchange-lane-spiral.json').read_text())
        for road in data['roads']:
            for name in ('xy','originalXY','stations','heights','raw'):
                road[name]=np.asarray(road[name],dtype=float)
            road['line']=road['surfaceLine']=LineString(road['xy'])
        return data

    def test_retained_class_width_reproduces_exact_infeasibility(self):
        data=self.fixture()
        footprints={(r['upper'],r['lower']):(np.asarray(r['upperStations']),np.asarray(r['lowerStations'])) for r in data['footprints']}
        with self.assertRaises(profile_safety.ProfileFitInfeasible):
            profile_safety.road_grades(data['roads'],data['crossings'],footprints,data['deckDepth'])

    def test_estimated_width_fits_all_retained_crossings_and_full_widths(self):
        data=self.fixture();by_id={r['id']:r for r in data['roads']};footprints={}
        for road in data['roads']:
            road['width'],road['widthSource']=road_layout.estimated_stair_width(road['tags'],road['originalXY'],road['width'],road['widthSource'])
            self.assertGreater(road['width'],1.1);self.assertLess(road['width'],1.4)
            self.assertIn('not surveyed',road['widthSource'])
        self.assertEqual(len(data['crossings']),4)
        for crossing in data['crossings']:
            upper,lower=by_id[crossing['upper']],by_id[crossing['lower']]
            overlap=road_layout.paved_footprint(upper).intersection(road_layout.paved_footprint(lower))
            polygons=[overlap] if overlap.geom_type=='Polygon' else list(overlap.geoms)
            points=[Point(p) for polygon in polygons for p in polygon.exterior.coords]
            west,south,east,north=overlap.bounds
            # Finer independent sampling than the production half-metre grid.
            for x in np.arange(west,east+.1,.1):
                for z in np.arange(south,north+.1,.1):
                    p=Point(x,z)
                    if overlap.covers(p):points.append(p)
            footprints[(upper['id'],lower['id'])]=tuple(np.array([road['line'].project(p) for p in points]) for road in (upper,lower))
        report=profile_safety.road_grades(data['roads'],data['crossings'],footprints,data['deckDepth'])
        self.assertGreater(report['constraints'],0)
        for crossing in data['crossings']:
            upper,lower=by_id[crossing['upper']],by_id[crossing['lower']]
            us,ls=footprints[(upper['id'],lower['id'])]
            gap=np.interp(us,upper['stations'],upper['heights'])-np.interp(ls,lower['stations'],lower['heights'])-data['deckDepth']
            self.assertGreaterEqual(float(gap.min()),crossing['required']+.039)

    def test_mapped_dimensions_are_never_narrowed(self):
        road=self.fixture()['roads'][0]
        for key in ('width','width:effective','width:carriageway'):
            self.assertEqual(road_layout.estimated_stair_width(dict(road['tags'],**{key:'1.8'}),road['originalXY'],1.8,'mapped width'),(1.8,'mapped width'))

    def test_roads_and_non_circular_stairs_retain_estimates(self):
        road=self.fixture()['roads'][0]
        self.assertEqual(road_layout.estimated_stair_width({'highway':'service'},road['originalXY'],1.8,'estimate'),(1.8,'estimate'))
        for points in (np.c_[np.arange(8.),np.zeros(8)],np.array([[0,0],[1,0],[1,1],[2,1],[2,2],[3,2]])):
            self.assertEqual(road_layout.estimated_stair_width({'highway':'steps'},points,1.8,'estimate'),(1.8,'estimate'))

    def test_complete_source_arc_keeps_clipped_profiles_consistent(self):
        road=self.fixture()['roads'][1]
        width,label=road_layout.estimated_stair_width(road['tags'],road['originalXY'],1.8,'estimate')
        shifted=road['originalXY']+[600000.,5500000.]
        other,other_label=road_layout.estimated_stair_width(road['tags'],shifted,1.8,'estimate')
        self.assertAlmostEqual(width,other,places=8);self.assertEqual(label,other_label)


if __name__=='__main__':unittest.main()
