"""Acquisition must cover downstream probes, including their raster kernel."""
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch
import json
import unittest
import numpy as np
import rasterio
from pyproj import Transformer
from shapely.geometry import LineString, box
import area_pipeline
import build_map
import coarse_provider
from region_frame import RegionFrame, geographic_handoff
import sampling_requirements as sampling


class SamplingAcquisition(unittest.TestCase):
    def frame(self,lat=-33.86785,lon=151.20732,epsg=3857):
        return RegionFrame.legacy_map('test','Regression',lat,lon,-11,epsg,'coarse')

    def test_saved_bourke_road_edges_are_in_acquisition_envelope(self):
        fixture=json.loads((Path(__file__).parent/'Fixtures/sydney-bourke-224565707.json').read_text())
        frame=self.frame();transform=Transformer.from_crs(4326,frame.world_projection,always_xy=True)
        original=LineString([transform.transform(p['lon'],p['lat']) for p in fixture['way']['geometry']])
        line=original.intersection(box(*fixture['context']))
        _,xy=build_map.line_samples(line,original)
        tangent=np.gradient(xy,axis=0);tangent/=np.linalg.norm(tangent,axis=1)[:,None]
        side=np.c_[-tangent[:,1],tangent[:,0]]
        points=np.concatenate([xy+side*d for d in sampling.profile_offsets(6.8)])
        self.assertGreater(points[:,0].max(),fixture['context'][2])
        expanded=box(*sampling.expand(fixture['context'],sampling.CONTEXT_PROBE_RADIUS))
        self.assertTrue(all(expanded.covers(__import__('shapely').Point(p)) for p in points))
        self.assertTrue(all(expanded.covers(__import__('shapely').Point(p)) for p in fixture['missingSamples']))

    def test_widest_channel_probes_are_in_contract(self):
        self.assertGreaterEqual(sampling.CONTEXT_PROBE_RADIUS,max(abs(sampling.water_offsets(sampling.MAX_FEATURE_WIDTH))))
        self.assertGreaterEqual(sampling.CONTEXT_PROBE_RADIUS,max(abs(sampling.profile_offsets(sampling.MAX_FEATURE_WIDTH))))

    def test_implicit_underground_rail_portals_get_source_windows(self):
        frame=self.frame();inverse=Transformer.from_crs(frame.world_projection,4326,always_xy=True)
        xy=np.array([[-4000.,0.],[4000.,0.]])
        geometry=[dict(zip(('lon','lat'),inverse.transform(*p))) for p in xy]
        for tags in [dict(railway='subway',layer='-1'),dict(railway='rail',location='underground'),dict(highway='service',tunnel='building_passage')]:
            windows=area_pipeline.portal_contexts(dict(elements=[dict(tags=tags,geometry=geometry)]),[-100,-100,100,100],frame)
            self.assertEqual(len(windows),2,tags)
            for window,(end,adjacent) in zip(windows,((0,1),(-1,-2))):
                probes=sampling.portal_probes(xy,end,adjacent)
                self.assertTrue(np.all(probes.min(axis=0)>=np.asarray(window[:2])-1e-6))
                self.assertTrue(np.all(probes.max(axis=0)<=np.asarray(window[2:])+1e-6))

    def test_all_representative_frames_enclose_dense_projected_edges(self):
        for lat,lon,epsg in [(-33.86785,151.20732,3857),(-36.8485,174.7633,2193),(51.584,-2.987,27700),(51.4545,-2.5879,27700),(52.37,4.895,28992),(47.3769,8.5417,2056),(40.713,-74.006,3857),(37.775,-122.419,3857),(-22.907,-43.173,3857),(-33.925,18.424,3857),(35.676,139.65,3857),(1.290,103.852,3857),(27.717,85.324,3857)]:
            frame=self.frame(lat,lon,epsg);bounds=[-2304,-2304,768,768]
            source=frame.source_bounds(bounds);t=np.linspace(0,1,10001)
            x=np.r_[bounds[0]+(bounds[2]-bounds[0])*t,np.full_like(t,bounds[2]),bounds[2]-(bounds[2]-bounds[0])*t,np.full_like(t,bounds[0])]
            z=np.r_[np.full_like(t,bounds[1]),bounds[1]+(bounds[3]-bounds[1])*t,np.full_like(t,bounds[3]),bounds[3]-(bounds[3]-bounds[1])*t]
            a,b=geographic_handoff(frame.world_projection,epsg).transform(x,z)
            self.assertTrue(np.all(a>source[0]) and np.all(a<source[2]) and np.all(b>source[1]) and np.all(b<source[3]),(lat,lon))

    def test_coarse_raster_keeps_full_interpolation_pixel_after_projection(self):
        frame=self.frame();bounds=sampling.expand([-2304,-2304,768,768],sampling.CONTEXT_PROBE_RADIUS)
        class AnalyticTestTerrain:
            tiles={}
            def __init__(self,*args):pass
            def sample(self,x,z):return np.asarray(x)*.001+np.asarray(z)*.002
        with TemporaryDirectory() as root,patch.object(coarse_provider,'FarTerrain',AnalyticTestTerrain):
            jobs,_=coarse_provider.acquire(bounds,frame,Path(root),lambda *a,**k:None)
            expected=frame.source_bounds(bounds)
            with rasterio.open(jobs[0][0]) as r:
                self.assertLessEqual(r.bounds.left+r.res[0],expected[0])
                self.assertGreaterEqual(r.bounds.right-r.res[0],expected[2])
                self.assertLessEqual(r.bounds.bottom+r.res[1],expected[1])
                self.assertGreaterEqual(r.bounds.top-r.res[1],expected[3])

    def test_missing_coverage_remains_a_hard_failure(self):
        with patch.object(build_map,'ORIGIN',np.zeros(2)):
            e=build_map.Elevation.__new__(build_map.Elevation);e.to_source=None;e.progress_samples=0
            e.rasters={'dtm':[]};e.raster_indexes={'dtm':build_map.RasterCoverageIndex([])}
            with self.assertRaisesRegex(ValueError,'Missing elevation coverage'):e.sample([[769.418,-1993.09]])

    def test_actual_remote_rail_samples_require_and_receive_the_added_raster_corridor(self):
        fixture=json.loads((Path(__file__).parent/'Fixtures/new-york-remote-rail-approach.json').read_text())
        frame=RegionFrame(**fixture['frame'])
        source=np.asarray(fixture['outsideSourceCoordinates'])
        x,z=geographic_handoff(frame.epsg,frame.world_projection).transform(source[:,0],source[:,1])
        xy=np.c_[x,z]-frame.world_origin
        class AnalyticTestTerrain:
            # Synthetic elevations test raster coverage only, never game inputs.
            tiles={}
            def __init__(self,*args):pass
            def sample(self,x,z):return np.asarray(x)*.001+np.asarray(z)*.002
        with TemporaryDirectory() as root,patch.object(coarse_provider,'FarTerrain',AnalyticTestTerrain):
            root=Path(root);rasters=root/'Sources';rasters.mkdir()
            coarse_provider.acquire(sampling.expand(fixture['context'],sampling.CONTEXT_PROBE_RADIUS),frame,rasters,lambda *a,**k:None)
            with patch.multiple(build_map,ROOT=root,FRAME_CRS=frame.epsg,WORLD_CRS=frame.world_crs,ORIGIN=np.asarray(frame.world_origin),HEIGHT_ORIGIN=frame.height_origin):
                with self.assertRaisesRegex(ValueError,'Missing elevation coverage'):
                    build_map.Elevation().sample(xy,'dsm')
                windows=area_pipeline.complete_profile_contexts(dict(elements=[fixture['way']]),fixture['context'],frame)
                for bounds in windows:coarse_provider.acquire(bounds,frame,rasters,lambda *a,**k:None)
                self.assertTrue(np.isfinite(build_map.Elevation().sample(xy,'dsm')).all())

if __name__=='__main__':unittest.main()
