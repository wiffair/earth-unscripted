import sys,unittest,tempfile,json
from pathlib import Path
import numpy as np
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'Source'))
import gradient_planning as gp,elevation_provider as ep

def deck(identity,x,heights,mask,ids=None,original=None):
 xy=np.c_[np.asarray(x,dtype=float),np.zeros(len(x))];return dict(id=identity,sourceId=identity,category='road',bridge=True,tunnel=False,layer=1,xy=xy,originalXY=xy.copy() if original is None else np.asarray(original,dtype=float),stations=np.asarray(x,dtype=float)-x[0],heights=np.asarray(heights,dtype=float),_deckMeasured=np.asarray(mask,dtype=bool),sourceNodeIds=ids or [identity+':'+str(i) for i in range(len(x))])
class DeckTests(unittest.TestCase):
 def test_wholly_missing_deck_is_endpoint_line_not_riverbed(self):
  f=deck('span',[0,25,50,75,100],[20,-4,-5,-4,30],[False]*5);report=gp.recover_unmeasured_decks([f]);np.testing.assert_allclose(f['heights'],[20,22.5,25,27.5,30]);self.assertEqual(5,report[0]['inferredNodes']);self.assertIn('not LiDAR',f['bridgeDeckEvidence']['quality'])
 def test_measured_curve_preserved_and_partial_gap_interpolated(self):
  f=deck('span',[0,25,50,75,100],[20,26,-5,27,22],[True,True,False,True,True]);gp.recover_unmeasured_decks([f]);np.testing.assert_allclose(f['heights'],[20,26,26.5,27,22])
 def test_split_bridge_has_one_continuous_line(self):
  a=deck('a',[0,25,50],[20,-4,-4],[False]*3,['left','a-mid','join']);b=deck('b',[50,75,100],[-4,-4,30],[False]*3,['join','b-mid','right']);gp.recover_unmeasured_decks([a,b]);np.testing.assert_allclose(a['heights'],[20,22.5,25]);np.testing.assert_allclose(b['heights'],[25,27.5,30])
 def test_different_layers_do_not_join(self):
  a=deck('a',[0,50,100],[10,-4,20],[False]*3,['left','mid','right']);b=deck('b',[0,50,100],[50,-4,60],[False]*3,['left','mid','right']);b['layer']=2;gp.recover_unmeasured_decks([a,b]);self.assertAlmostEqual(15,a['heights'][1]);self.assertAlmostEqual(55,b['heights'][1])
 def test_real_shared_osm_endpoint_connects_a_layer_transition(self):
  a=deck('a',[0,25,50],[20,-4,-4],[False]*3,['osm:1','a-mid','osm:2']);b=deck('b',[50,75,100],[-4,-4,30],[False]*3,['osm:2','b-mid','osm:3']);b['layer']=3
  gp.recover_unmeasured_decks([a,b]);np.testing.assert_allclose(a['heights'],[20,22.5,25]);np.testing.assert_allclose(b['heights'],[25,27.5,30])
 def test_coincident_different_source_nodes_do_not_join_across_layers(self):
  a=deck('a',[0,25,50],[20,-4,-4],[False]*3,['osm:1','a-mid','osm:2'],original=[[0,0],[100,0]]);b=deck('b',[50,75,100],[-4,-4,30],[False]*3,['osm:20','b-mid','osm:3'],original=[[0,0],[100,0]]);b['layer']=3
  with self.assertRaisesRegex(ValueError,'two supported'):gp.recover_unmeasured_decks([a,b])
 def test_halo_clip_is_not_a_supported_endpoint(self):
  f=deck('clipped',[25,50,75],[-4,-4,-4],[False]*3,original=[[0,0],[100,0]])
  with self.assertRaisesRegex(ValueError,'two supported'):gp.recover_unmeasured_decks([f])
 def test_measured_deck_not_changed(self):
  f=deck('span',[0,25,50,75,100],[20,27,32,28,30],[True]*5);before=f['heights'].copy();self.assertEqual([],gp.recover_unmeasured_decks([f]));np.testing.assert_array_equal(before,f['heights'])
 def test_actual_source_node_inside_approach_is_a_supported_anchor(self):
  span=deck('span',[25,50,75],[-4,-4,-4],[False]*3,['osm:1','span-mid','osm:3'],original=[[0,0],[100,0]])
  left=deck('left',[0,25,50],[19,20,21],[False]*3,['osm:5','osm:1','osm:6']);left['bridge']=False
  right=deck('right',[50,75,100],[29,30,31],[False]*3,['osm:7','osm:3','osm:8']);right['bridge']=False
  gp.recover_unmeasured_decks([span,left,right]);np.testing.assert_allclose(span['heights'],[20,25,30])
 def test_coincident_interior_point_without_shared_node_is_not_an_anchor(self):
  span=deck('span',[25,50,75],[-4,-4,-4],[False]*3,['osm:1','span-mid','osm:3'],original=[[0,0],[100,0]])
  left=deck('left',[0,25,50],[19,20,21],[False]*3,['osm:5','osm:10','osm:6']);left['bridge']=False
  with self.assertRaisesRegex(ValueError,'two supported'):gp.recover_unmeasured_decks([span,left])
 def test_actual_official_catalogue_endpoint(self):self.assertEqual('https://environment.data.gov.uk/tiles/collections/survey/search',ep.EA_TILE_SEARCH_URL)
if __name__=='__main__':unittest.main()
