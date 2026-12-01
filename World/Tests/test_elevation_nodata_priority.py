"""Actual native Amsterdam spike plus bounded source-quality refusal cases."""
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch
import base64,json,unittest
import numpy as np
import rasterio
from rasterio.transform import from_bounds
import build_map


class ElevationNodataPriority(unittest.TestCase):
    def setUp(self):
        self.tmp=TemporaryDirectory();self.addCleanup(self.tmp.cleanup)
        self.root=Path(self.tmp.name);(self.root/'Sources').mkdir()
        for name,value in dict(ROOT=self.root,ORIGIN=np.zeros(2),WORLD_CRS=None,FRAME_CRS=28992,HEIGHT_ORIGIN=-8.).items():
            p=patch.object(build_map,name,value);p.start();self.addCleanup(p.stop)

    def raster(self,name,data,bounds):
        data=np.array(data,dtype='float32');data[~np.isfinite(data)]=-999999
        # Surface duplicate is only a synthetic companion required by the
        # sampler constructor; no claim that this ground fixture is a DSM.
        for kind in ('dtm','dsm'):
            with rasterio.open(self.root/'Sources'/f'{name}-{kind}.tif','w',driver='GTiff',width=data.shape[1],height=data.shape[0],count=1,dtype='float32',crs='EPSG:28992',transform=from_bounds(*bounds,data.shape[1],data.shape[0]),nodata=-999999) as ds:ds.write(data,1)

    def test_actual_ahn_single_pixel_void_beats_coarse_surface_without_becoming_measured(self):
        f=json.loads((Path(__file__).parent/'Fixtures/amsterdam-ahn-nodata-spike.json').read_text())
        for r in f['rasters']:self.raster('00-coarse-fixture' if r['file'].startswith('00-coarse-') else 'ahn-fixture',r['values'],r['bounds'])
        e=build_map.Elevation();height=e.sample([f['point']])[0]
        self.assertGreater(f['oldPreparedHeight']-height,4.)
        self.assertGreater(height,8.);self.assertLess(height,11.)
        self.assertEqual(int(e.last_sample_quality[0]),2)
        self.assertFalse(e.measured_at([f['point']])[0])
        self.assertEqual(e.rasters['dtm'][1][3].sum(),sum(v is not None for row in f['rasters'][1]['values'] for v in row))

    def test_measured_other_source_wins_over_local_reconstruction(self):
        self.raster('00-coarse',np.full((9,9),70.),(0,0,9,9))
        a=np.full((9,9),2.);a[4,4]=np.nan;self.raster('a-survey',a,(0,0,9,9))
        self.raster('z-survey',np.full((9,9),3.),(0,0,9,9))
        e=build_map.Elevation();self.assertEqual(e.sample([[4.5,4.5]])[0],11.)
        self.assertEqual(e.last_sample_quality[0],3);self.assertTrue(e.measured_at([[4.5,4.5]])[0])

    def test_broad_void_keeps_labelled_global_fallback(self):
        self.raster('00-coarse',np.full((11,11),70.),(0,0,11,11))
        a=np.full((11,11),2.);a[2:9,2:9]=np.nan;self.raster('survey',a,(0,0,11,11))
        e=build_map.Elevation();self.assertEqual(e.sample([[5.5,5.5]])[0],78.)
        self.assertEqual(e.last_sample_quality[0],1);self.assertFalse(e.measured_at([[5.5,5.5]])[0])

    def test_unsupported_nodata_and_outside_coverage_still_refuse(self):
        a=np.full((11,11),2.);a[2:9,2:9]=np.nan;self.raster('survey',a,(0,0,11,11))
        e=build_map.Elevation()
        for point in ([5.5,5.5],[12.,5.5]):
            with self.assertRaisesRegex(ValueError,'Missing elevation coverage'):e.sample([point])

    def test_reconstruction_cap_is_physical_metres_not_coarse_pixels(self):
        a=np.full((9,9),2.);a[4,4]=np.nan;self.raster('survey',a,(0,0,90,90))
        e=build_map.Elevation()
        with self.assertRaisesRegex(ValueError,'Missing elevation coverage'):e.sample([[45.,45.]])

    def test_quality_grid_keeps_per_vertex_codes_and_counts(self):
        q=build_map.terrain_quality_grid(np.array([1,2,3,3,2,3]),3,2)
        self.assertEqual(q['counts'],{'1':1,'2':2,'3':3})
        self.assertEqual(list(base64.b64decode(q['values'])),[1,2,3,3,2,3])
        self.assertIn('not measured',q['codes']['2'])


if __name__=='__main__':unittest.main()
