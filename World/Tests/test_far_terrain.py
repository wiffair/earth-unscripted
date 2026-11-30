"""Distant relief must survive valid deep-water cells in coastal source tiles."""
from pathlib import Path
import tempfile
import unittest
import io,json
from unittest.mock import patch
import numpy as np
from PIL import Image
from far_terrain import FarTerrain, ZOOM
import area_pipeline,osm_sources
from region_frame import RegionFrame

class CoastlineAcquisition(unittest.TestCase):
    def setUp(self):
        self.directory=tempfile.TemporaryDirectory();self.addCleanup(self.directory.cleanup)
        frame=RegionFrame.legacy_map('inland-fixture','Kathmandu fixture',27.733715,85.440942,1335.,3857,'coarse')
        self.terrain=FarTerrain(Path(self.directory.name),lambda *a,**k:None,frame)
        self.outages=patch.object(osm_sources,'_unavailable',{});self.outages.start();self.addCleanup(self.outages.stop)
        self.last=patch.object(osm_sources,'_last_success',None);self.last.start();self.addCleanup(self.last.stop)
    def test_empty_inland_response_is_valid_and_reused_without_network(self):
        with patch.object(area_pipeline.urllib.request,'urlopen',return_value=io.BytesIO(b'{"elements":[]}')) as network:
            result=self.terrain.prepare_coast(dict(x=0,z=0))
            self.assertEqual(network.call_count,1)
            self.assertNotIn('atownsend',network.call_args.args[0].full_url)
        self.assertFalse(result['coastlineFound']);self.assertEqual(result['sea'],[])
        with patch.object(area_pipeline.urllib.request,'urlopen',side_effect=AssertionError('Unexpected network')):
            self.assertEqual(self.terrain.prepare_coast(dict(x=0,z=0)),result)
    def test_remarked_empty_response_retries_instead_of_claiming_inland(self):
        replies=[io.BytesIO(b'{"elements":[],"remark":"runtime error: timeout"}'),io.BytesIO(b'{"elements":[]}')]
        with patch.object(area_pipeline.urllib.request,'urlopen',side_effect=replies) as network:
            self.assertFalse(self.terrain.prepare_coast(dict(x=0,z=0))['coastlineFound'])
            self.assertEqual(network.call_count,2)
    def test_all_provider_failures_remain_errors_and_do_not_cache_land(self):
        with patch.object(area_pipeline.urllib.request,'urlopen',side_effect=TimeoutError('outage')):
            with self.assertRaisesRegex(RuntimeError,'No complete OSM source'):self.terrain.prepare_coast(dict(x=0,z=0))
        self.assertFalse(any(self.terrain.root.glob('coast-*-v1.json')))
    def test_incomplete_coast_geometry_never_becomes_land(self):
        bad=dict(elements=[dict(type='way',id=1,tags=dict(natural='coastline'),geometry=[dict(lat=27.7,lon=85.4),None])])
        with patch.object(area_pipeline.urllib.request,'urlopen',side_effect=lambda *a,**k:io.BytesIO(json.dumps(bad).encode())):
            with self.assertRaisesRegex(RuntimeError,'No complete OSM source'):self.terrain.prepare_coast(dict(x=0,z=0))
        self.assertFalse(any(self.terrain.root.glob('coast-*-v1.json')))

class CoastalElevationTiles(unittest.TestCase):
    def setUp(self):
        self.directory=tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.terrain=FarTerrain(Path(self.directory.name),lambda *args,**kwargs:None)
    def tile(self,heights):
        encoded=np.round((np.asarray(heights)+32768)*256).astype(np.int64)
        rgb=np.stack(((encoded>>16)&255,(encoded>>8)&255,encoded&255),axis=-1).astype(np.uint8)
        Image.fromarray(rgb).save(self.terrain.raw/f'{ZOOM}_0_0.png')
        return self.terrain.tile((0,0))[1]
    def test_coastal_bathymetry_does_not_discard_visible_mountains(self):
        heights=np.full((256,256),1327.25)
        heights[0,0]=-919
        decoded=self.tile(heights)
        self.assertEqual(decoded[0,0],-919)
        self.assertEqual(decoded[128,128],1327.25)
    def test_deep_ocean_is_valid_earth_elevation(self):
        self.assertTrue(np.all(self.tile(np.full((256,256),-10984))==-10984))
    def test_nodata_sentinel_is_rejected(self):
        with self.assertRaisesRegex(ValueError,'Invalid coarse terrain'):
            self.tile(np.full((256,256),-32768))
    def test_corrupt_impossible_elevation_is_rejected(self):
        with self.assertRaisesRegex(ValueError,'Invalid coarse terrain'):
            self.tile(np.full((256,256),15000))

if __name__=='__main__':unittest.main()
