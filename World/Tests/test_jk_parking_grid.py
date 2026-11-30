import pathlib,sys,unittest
import numpy as np
from shapely.geometry import box
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parents[1]/'Source'))
import mapped_parking as parking
class ProductionTerrainGrid(unittest.TestCase):
 def setUp(self):
  self.gx,self.gz=np.meshgrid(np.arange(0,21,4.),np.arange(0,21,4.));self.heights=100+self.gx*.1+self.gz*.2;self.records=[(1,'Mapped parking',dict(amenity='parking'),box(4,4,12,12))]
 def derive(self,heights,gx=None,gz=None,records=None):return parking.derive(self.records if records is None else records,[],[],[],heights,self.gx if gx is None else gx,self.gz if gz is None else gz)
 def test_actual_production_flat_array_matches_existing_grid_exactly(self):
  flat,report=self.derive(self.heights.ravel());grid,other=self.derive(self.heights)
  self.assertEqual(flat,grid);self.assertEqual(report,other);self.assertEqual(report['accepted'],1);self.assertGreater(len(flat[0]['vertices']),0)
  for p in flat[0]['vertices']:self.assertAlmostEqual(p['y'],100+p['x']*.1+p['z']*.2+.03,places=6)
 def test_empty_area_accepts_actual_flat_input(self):self.assertEqual(self.derive(self.heights.ravel(),records=[])[0],[])
 def test_flat_count_mismatch_is_refused(self):
  with self.assertRaisesRegex(ValueError,'samples'):self.derive(self.heights.ravel()[:-1])
 def test_wrong_2d_shape_is_not_silently_reinterpreted(self):
  with self.assertRaisesRegex(ValueError,'samples'):self.derive(self.heights.reshape(2,18))
 def test_coordinate_grid_mismatch_is_refused(self):
  with self.assertRaisesRegex(ValueError,'coordinate'):self.derive(self.heights,gz=self.gz[:-1])
 def test_nonfinite_and_zero_spacing_are_refused(self):
  bad=self.heights.copy();bad[1,1]=np.nan
  with self.assertRaisesRegex(ValueError,'finite'):self.derive(bad)
  bad=self.gx.copy();bad[0,1]=bad[0,0]
  with self.assertRaisesRegex(ValueError,'positive'):self.derive(self.heights,gx=bad)
if __name__=='__main__':unittest.main()
