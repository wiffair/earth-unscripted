import io
from pathlib import Path
import unittest
import numpy as np
from PIL import Image
import land_cover

FIXTURES=Path(__file__).parent/'Fixtures/land-cover'

class LandCoverTests(unittest.TestCase):
    def test_actual_official_samples_distinguish_barren_and_permanent_snow(self):
        for name,code in [('desert',16),('antarctica',15)]:
            values=land_cover.decode((FIXTURES/(name+'.png')).read_bytes())
            self.assertEqual(values.shape,(128,128));self.assertTrue(np.all(values==code))

    def png(self,rgba):
        buffer=io.BytesIO();Image.fromarray(rgba.astype(np.uint8)).save(buffer,format='PNG');return buffer.getvalue()

    def test_white_snow_is_not_transparent_nodata_and_unknown_palette_is_refused(self):
        pixels=np.full((128,128,4),255,dtype=np.uint8);pixels[0,0]=[0,0,0,0];pixels[0,1]=[255,255,255,127]
        codes=land_cover.decode(self.png(pixels));self.assertEqual(codes[1,1],15);self.assertEqual(codes[0,0],255);self.assertEqual(codes[0,1],255)
        pixels[0,2]=[254,255,255,255]
        with self.assertRaisesRegex(ValueError,'palette'):land_cover.decode(self.png(pixels))

    def test_geographic_sampling_uses_north_up_nearest_class_without_edge_extrapolation(self):
        codes=np.full((128,128),16,dtype=np.uint8);codes[0,:]=15;codes[-1,:]=17
        result=land_cover.sample_classes(codes,[19,-80.2,21,-79.8],[20,20,20,22],[-79.8,-80.2,-80,-80])
        np.testing.assert_array_equal(result,[15,17,16,255])

    def test_error_document_and_wrong_dimensions_are_not_a_ground_class(self):
        with self.assertRaises(Exception):land_cover.decode(b'<ServiceException>unavailable</ServiceException>')
        with self.assertRaisesRegex(ValueError,'raster'):land_cover.decode(self.png(np.zeros((1,1,4))))

if __name__=='__main__':unittest.main()
