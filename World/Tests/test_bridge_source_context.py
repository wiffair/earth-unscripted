import json
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch
import unittest
import shutil
import numpy as np
from pyproj import Transformer
from shapely.geometry import Point, box
import bridge_sources as bs
import area_pipeline
from region_frame import RegionFrame


class BridgeSourceContext(unittest.TestCase):
    def setUp(self):
        self.frame=RegionFrame.legacy_map('context','Bridge regression',40.712,-74.005,0,3857,'coarse')
        self.inverse=Transformer.from_crs(self.frame.world_projection,4326,always_xy=True)
        self.calls=[]

    def way(self,identity,x,nodes,bridge=True):
        geometry=[dict(zip(('lon','lat'),self.inverse.transform(a+self.frame.world_origin[0],b+self.frame.world_origin[1]))) for a,b in x]
        return dict(type='way',id=identity,nodes=nodes,geometry=geometry,tags=dict(highway='primary',**({'bridge':'yes'} if bridge else {})))

    def run_acquisition(self,base,replies,context=None):
        def acquire(path,frame,query,fetch,event,bounds):
            node=int(path.stem.split('-node-')[1].split('-v1')[0]);self.calls.append(node)
            path.write_text(json.dumps(dict(elements=replies.get(node,[]))))
            return dict(file=path.name,sha256='test',cached=False)
        with TemporaryDirectory() as tmp,patch.object(bs.osm_sources,'acquire',side_effect=acquire):
            return bs.acquire(dict(elements=base),context or [-100,-100,100,100],self.frame,Path(tmp),'area',None,lambda *a,**k:None)

    def test_retained_williamsburg_failure_acquires_connected_missing_way(self):
        fixture=json.loads((Path(__file__).parent/'Fixtures/new-york-williamsburg-bridge-context.json').read_text())
        self.frame=RegionFrame(**fixture['frame'])
        result,receipts,windows=self.run_acquisition(fixture['initial'],{int(k):v for k,v in fixture['replies'].items()},fixture['context'])
        actual=sorted(w['id'] for w in result['elements'] if w.get('_bridgePlanningContext'))
        self.assertEqual(fixture['expectedBridgeWays'],actual)
        self.assertEqual([486849239,9968376551],self.calls)
        self.assertEqual(2,len(receipts));self.assertTrue(windows)
        self.assertNotIn(46359926,[w['id'] for w in fixture['initial']])

    def test_parallel_ways_require_real_continuation_outside_halo(self):
        # The reported Williamsburg shape: two parallel spans share endpoints.
        a=self.way(1,[(0,0),(150,-2),(300,0)],[10,11,20]);b=self.way(2,[(0,0),(150,2),(300,0)],[10,12,20])
        start=self.way(5,[(-100,0),(0,0)],[9,10],False)
        c=self.way(3,[(300,0),(500,0)],[20,30]);d=self.way(4,[(500,0),(600,0)],[30,40],False)
        result,receipts,windows=self.run_acquisition([a,b,start],{20:[a,b,c],30:[c,d]})
        self.assertEqual([20,30],self.calls)
        ways={w['id']:w for w in result['elements']}
        self.assertTrue(ways[3]['_bridgePlanningContext'])
        self.assertEqual([30,40],ways[4]['nodes'])
        self.assertTrue(ways[4]['_bridgeApproachWindows'])
        corridors=area_pipeline.complete_profile_contexts(result,[-100,-100,100,100],self.frame)
        self.assertTrue(any(box(*bounds).covers(Point(500,0)) for bounds in corridors))
        self.assertEqual(2,len(receipts));self.assertEqual(1,len(windows))
        self.assertNotIn('_bridgePlanningContext',a)  # retained snapshot unchanged

    def test_nearby_but_unconnected_way_is_not_imported(self):
        a=self.way(1,[(0,0),(300,0)],[10,20]);near=self.way(2,[(300,0),(500,0)],[200,300])
        result,_,_=self.run_acquisition([a],{20:[near]})
        self.assertEqual([1],[w['id'] for w in result['elements']]);self.assertEqual([20],self.calls)

    def test_existing_real_approach_interior_node_needs_no_download(self):
        a=self.way(1,[(0,0),(300,0)],[10,20]);approach=self.way(2,[(200,0),(300,0),(400,0)],[21,20,22],False)
        result,_,windows=self.run_acquisition([a,approach],{})
        self.assertEqual([],self.calls);self.assertEqual(1,len(windows))
        self.assertTrue(next(w for w in result['elements'] if w['id']==2)['_bridgeApproachWindows'])

    def test_existing_connected_span_outside_halo_is_retained(self):
        a=self.way(1,[(0,0),(300,0)],[10,20]);b=self.way(2,[(300,0),(500,0)],[20,30]);road=self.way(3,[(500,0),(600,0)],[30,40],False)
        result,_,_=self.run_acquisition([a,b,road],{})
        self.assertTrue(next(w for w in result['elements'] if w['id']==2)['_bridgePlanningContext'])

    def test_changed_shared_node_coordinates_reject_mixed_snapshots(self):
        a=self.way(1,[(0,0),(300,0)],[10,20]);b=self.way(2,[(301,0),(500,0)],[20,30])
        with self.assertRaisesRegex(ValueError,'coordinate mismatch'):self.run_acquisition([a],{20:[b]})

    def test_distance_budget_is_error_not_truncation(self):
        a=self.way(1,[(0,0),(30000,0)],[10,20])
        with self.assertRaisesRegex(ValueError,'distance budget'):self.run_acquisition([a],{})

    def test_way_budget_is_error_not_truncation(self):
        a=self.way(1,[(0,0),(300,0)],[10,20]);b=self.way(2,[(300,0),(500,0)],[20,30])
        with patch.object(bs,'MAXIMUM_WAYS',1),self.assertRaisesRegex(ValueError,'way budget'):self.run_acquisition([a,b],{})

    def test_bridge_acquisition_changes_invalidate_prepared_cache_recipe(self):
        source=area_pipeline.ROOT
        with TemporaryDirectory() as tmp:
            root=Path(tmp)
            for name in set(json.loads((source.parent/'source-pins.json').read_text()))|{p.name for p in source.glob('*.py')}:
                original=source/name
                target=root/name;target.parent.mkdir(parents=True,exist_ok=True)
                target.symlink_to(original)
            helper=root/'bridge_sources.py'
            if helper.is_symlink():helper.unlink()
            shutil.copy2(source/'bridge_sources.py',helper)
            with patch.object(area_pipeline,'ROOT',root):
                before=area_pipeline.generator_identity(self.frame)
                helper.write_text(helper.read_text()+'\n# changed acquisition recipe\n')
                self.assertNotEqual(before,area_pipeline.generator_identity(self.frame))


if __name__=='__main__':unittest.main()
