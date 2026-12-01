import unittest
import numpy as np
from shapely.geometry import LineString, Polygon, Point
import canopy
import road_layout
import test_railway_furniture as railway_tests


def profiled(x=0,left=0,right=6.8):
    xy=np.asarray([(x,-40.),(x,40.)]);line=LineString(xy)
    return dict(id='profiled road',sourceId='profiled',category='road',line=line,xy=xy,
                sourceStations=np.asarray([0.,80.]),stations=np.asarray([0.,80.]),heights=np.zeros(2),
                width=2*max(abs(left),abs(right)),travelWidth=right-left,
                laneSections=[dict(station=at,laneEdges=[left,(left+right)*.5,right],pavedLeft=left,pavedRight=right,source='mapped fixture') for at in (0.,80.)])


class LaneProfileSceneryTests(unittest.TestCase):
    def test_real_tree_selection_keeps_opposite_verge_without_entering_pavement(self):
        class Elevation:
            def sample(self,xy,kind='dtm'):return np.full(len(xy),12. if kind=='dsm' else 0.)
            def measured_at(self,xy,kind='dtm'):return np.ones(len(xy),dtype=bool)
        f=profiled();trees,_=canopy.derive(Elevation(),(-24,-24,24,24),[f],[])
        self.assertTrue(any(-9.5<t['x']<-3.5 and abs(t['z'])<20 for t in trees),'Opposite verge must not use the conservative symmetric query width')
        footprint=road_layout.paved_footprint(f,2.99)
        self.assertTrue(all(not footprint.covers(Point(t['x'],t['z'])) for t in trees))

    def test_actual_platform_clipping_keeps_opposite_side_and_excludes_exact_profile(self):
        helper=railway_tests.RailwayFurniture();r=railway_tests.way(1,[1,2],[(-40,0),(40,0)],dict(railway='rail'));f=profiled(15,0,6)
        _,platforms,_=helper.prepare([r,helper.platform()],[railway_tests.rail(r),f])
        self.assertAlmostEqual(sum(railway_tests.triangle_area(p['triangles']) for p in platforms),94.)
        footprint=road_layout.paved_footprint(f,.249)
        for platform in platforms:
            points=platform['triangles']
            for i in range(0,len(points),3):
                shape=Polygon([(p['x'],p['z']) for p in points[i:i+3]])
                self.assertLess(shape.intersection(footprint).area,1.e-7)
