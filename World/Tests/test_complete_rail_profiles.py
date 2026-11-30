"""Real rail roofs beyond a halo must be planned before core publication."""
import copy,json
from pathlib import Path
import unittest
import numpy as np
from pyproj import Transformer
from shapely.geometry import Point,box,LineString
import area_pipeline,build_map
from region_frame import RegionFrame
import test_osm_layers as osm_fixture
import sampling_requirements as sampling


class CompleteRailProfiles(unittest.TestCase):
    def test_real_derive_retains_remote_roof_and_strict_fit(self):
        # Synthetic zero-height input is confined to this parser/LP fixture;
        # no elevation validation or physical fit is bypassed.
        model,report,features=osm_fixture.OsmLayers().derive([
            osm_fixture.way(10,[(-20,50),(-20,-140)],dict(railway='subway',tunnel='yes',layer='-2')),
            osm_fixture.way(11,[(20,50),(-30,-140)],dict(railway='subway',tunnel='yes',layer='-1'))])
        checks=[x for x in report['tunnelCoverChecks'] if x['lower']=='10' and x['upper']=='11']
        self.assertTrue(checks)
        self.assertTrue(all(x['passes'] for x in checks))
        self.assertTrue(all(min(f['xy'][:,1])<-139.9 for f in features))
        # The terrain grid remains the original80m context, not full rail bounds.
        self.assertEqual((model['minX'],model['minZ'],model['maxX'],model['maxZ']),(-80.,-80.,80.,80.))
        self.assertTrue(np.isfinite(model['heights']).all())

    def test_ordinary_road_profile_remains_bounded(self):
        _,_,features=osm_fixture.OsmLayers().derive([osm_fixture.way(20,[(60,-140),(60,140)],dict(highway='residential'))])
        self.assertGreaterEqual(min(features[0]['xy'][:,1]),-80.)
        self.assertLessEqual(max(features[0]['xy'][:,1]),80.)

    def test_actual_bart_initial_window_acquires_omitted_roof_and_all_edge_probes(self):
        fixture=json.loads((Path(__file__).parent/'Fixtures/san-francisco-rail-planning-window.json').read_text())
        frame=RegionFrame(**fixture['frame']);raw=copy.deepcopy(fixture['elements']);context=fixture['context'];point=Point(fixture['remoteRoofPoint'])
        self.assertFalse(box(*context).covers(point))
        windows=area_pipeline.complete_profile_contexts(dict(elements=raw),context,frame)
        self.assertTrue(any(box(*bounds).covers(point) for bounds in windows))
        transform=Transformer.from_crs(4326,frame.world_projection,always_xy=True)
        for element in raw:
            for vertex in element['geometry']:
                xy=np.array(transform.transform(vertex['lon'],vertex['lat']))-frame.world_origin
                for offset in ((-1.44,0),(1.44,0),(0,-1.44),(0,1.44)):
                    probe=Point(xy+offset)
                    self.assertTrue(box(*context).covers(probe) or any(box(*b).covers(probe) for b in windows))
        self.assertEqual(raw,fixture['elements'])

    def test_nonintersecting_remote_rail_does_not_expand_acquisition(self):
        fixture=json.loads((Path(__file__).parent/'Fixtures/san-francisco-rail-planning-window.json').read_text())
        windows=area_pipeline.complete_profile_contexts(dict(elements=fixture['elements']),[1e6,1e6,1e6+100,1e6+100],RegionFrame(**fixture['frame']))
        self.assertEqual(windows,[])

    def test_actual_outside_halo_bridge_approach_acquires_full_rail_profile(self):
        fixture=json.loads((Path(__file__).parent/'Fixtures/new-york-remote-rail-approach.json').read_text())
        frame=RegionFrame(**fixture['frame']);way=copy.deepcopy(fixture['way'])
        transform=Transformer.from_crs(4326,frame.world_projection,always_xy=True)
        points=np.asarray([transform.transform(p['lon'],p['lat']) for p in way['geometry']])-frame.world_origin
        line=LineString(points)
        envelope=box(*fixture['context'])
        self.assertFalse(line.intersects(envelope))
        self.assertFalse(sampling.selected_profile(line,envelope,way).is_empty)
        windows=area_pipeline.complete_profile_contexts(dict(elements=[way]),fixture['context'],frame)
        self.assertTrue(windows)
        for point in points:
            for offset in ((-1.44,0),(1.44,0),(0,-1.44),(0,1.44)):
                self.assertTrue(any(box(*bounds).covers(Point(point+offset)) for bounds in windows))
        self.assertEqual(way,fixture['way'])

    def test_approach_window_must_actually_intersect_the_rail(self):
        fixture=json.loads((Path(__file__).parent/'Fixtures/new-york-remote-rail-approach.json').read_text())
        way=copy.deepcopy(fixture['way']);way['_bridgeApproachWindows']=[[1e6,1e6,1e6+10,1e6+10]]
        self.assertEqual(area_pipeline.complete_profile_contexts(dict(elements=[way]),fixture['context'],RegionFrame(**fixture['frame'])),[])

    def test_parser_admits_complete_approach_without_expanding_terrain_grid(self):
        way=osm_fixture.way(30,[(250,-120),(250,150)],dict(railway='subway',tunnel='yes',layer='-1'))
        way['_bridgeApproachWindows']=[[240,-10,260,10]]
        model,_,features=osm_fixture.OsmLayers().derive([way])
        self.assertEqual(len(features),1)
        self.assertLess(min(features[0]['xy'][:,1]),-119.)
        self.assertGreater(max(features[0]['xy'][:,1]),149.)
        self.assertEqual((model['minX'],model['minZ'],model['maxX'],model['maxZ']),(-80.,-80.,80.,80.))

if __name__=='__main__':unittest.main()
