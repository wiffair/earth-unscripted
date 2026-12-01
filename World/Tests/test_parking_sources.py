import copy,json,hashlib,unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch
import numpy as np
from shapely import wkt
from shapely.geometry import LineString
from pyproj import Transformer
import road_layout
import parking_sources,optional_areas,profile_safety
from region_frame import RegionFrame


class ParkingSources(unittest.TestCase):
    def setUp(self):
        state=patch.dict(parking_sources.osm_sources._unavailable,{},clear=True);state.start();self.addCleanup(state.stop)
        self.fixture=json.loads((Path(__file__).parent/'Fixtures/zurich-parking-entrance-physical-conflict.json').read_text())
        self.source=dict(elements=self.fixture['ways'])
        self.frame=RegionFrame(**self.fixture['sourceFrame'])

    def acquired(self,node=None):
        def fetch(path,url,event,body=None,**kwargs):
            self.assertTrue(kwargs['allow_empty_osm'])
            self.assertIn('node%5Bamenity%3Dparking_entrance%5D',body.decode() if body else url)
            data=json.dumps(dict(elements=[node or self.fixture['entrance']])).encode();path.write_bytes(data)
            return dict(file=path.name,url=url,sha256=hashlib.sha256(data).hexdigest(),cached=False)
        with TemporaryDirectory()as tmp:
            return parking_sources.acquire(self.source,self.frame,Path(tmp),'test',[47.34,8.50,47.38,8.55],fetch,lambda *a,**k:None)

    def test_actual_private_underground_entrance_is_acquired_without_changing_ways(self):
        before=copy.deepcopy(self.source);source,receipts=self.acquired()
        self.assertEqual(before['elements'],source['elements']);self.assertNotIn('parkingEntrances',self.source)
        self.assertEqual(1,len(receipts));metadata=source['parkingEntrances'];self.assertEqual('mapped-nodes-acquired',metadata['status'])
        row=metadata['nodes'][0];self.assertEqual(7669124982,row['id']);self.assertEqual('underground',row['tags']['parking'])
        self.assertNotIn('uid',row);self.assertNotIn('user',row)
        self.assertEqual([],parking_sources.for_way(dict(nodes=[999]),metadata))

    def test_same_node_with_mismatched_coordinates_is_refused(self):
        bad=dict(self.fixture['entrance'],lon=self.fixture['entrance']['lon']+.001)
        with self.assertRaisesRegex(ValueError,'coordinate mismatch'):self.acquired(bad)

    def test_valid_empty_catalogue_grants_no_parking_permission(self):
        def fetch(path,url,event,body=None,**kwargs):
            self.assertTrue(kwargs['allow_empty_osm'])
            data=b'{"elements":[]}';path.write_bytes(data)
            return dict(file=path.name,url=url,sha256=hashlib.sha256(data).hexdigest(),cached=False)
        with TemporaryDirectory()as tmp:
            source,receipts=parking_sources.acquire(self.source,self.frame,Path(tmp),'test',[47.34,8.50,47.38,8.55],fetch,lambda *a,**k:None)
        self.assertEqual(1,len(receipts))
        self.assertEqual('mapped-nodes-acquired',source['parkingEntrances']['status'])
        self.assertEqual([],source['parkingEntrances']['nodes'])

    def test_ordinary_surface_roads_do_not_download_optional_entrances(self):
        surface=dict(elements=[dict(type='way',id=1,nodes=[1,2],tags=dict(highway='residential'))])
        with TemporaryDirectory()as tmp:
            self.assertEqual((surface,[]),parking_sources.acquire(surface,self.frame,Path(tmp),'test',[],lambda *a,**k:self.fail('No acquisition needed'),lambda *a,**k:None))

    def test_metadata_outage_grants_no_parking_permission(self):
        def fail(*a,**k):raise OSError('Source unavailable')
        with TemporaryDirectory()as tmp:
            source,receipts=parking_sources.acquire(self.source,self.frame,Path(tmp),'test',[47.34,8.50,47.38,8.55],fail,lambda *a,**k:None)
        self.assertEqual(self.source['elements'],source['elements']);self.assertEqual([],receipts)
        self.assertEqual('unavailable',source['parkingEntrances']['status']);self.assertEqual([],source['parkingEntrances']['nodes'])

    def test_actual_short_zurich_entrance_closes_along_edge_without_blocking_public_pavement(self):
        def decode(v):
            if isinstance(v,dict)and '__wkt__'in v:return wkt.loads(v['__wkt__'])
            if isinstance(v,dict):return {k:decode(x)for k,x in v.items()}
            if isinstance(v,list):return [decode(x)for x in v]
            return v
        peers=decode(self.fixture['closurePeers'])
        for f in peers:
            for key in ['xy','originalXY','stations','heights','raw','sourceStations']:
                if key in f:f[key]=np.asarray(f[key])
        transform=Transformer.from_crs(4326,self.frame.world_projection,always_xy=True)
        unavailable=optional_areas.unavailable_records(self.source,{'821373086'},transform,np.asarray(self.frame.world_origin))
        barriers=optional_areas.entrance_barriers(unavailable,peers)
        self.assertTrue(barriers);self.assertTrue(all(b['closurePlacement']=='retained-pavement-edge'for b in barriers))
        for barrier in barriers:
            shape=LineString([(p['x'],p['z'])for p in barrier['points']]).buffer(barrier['width']*.5,cap_style=2,join_style=2)
            self.assertTrue(all(not shape.intersects(road_layout.paved_footprint(f))for f in peers))

    def test_retained_zurich_conservative_curve_failure_selects_only_the_labelled_garage_not_public_roads(self):
        # Reproduce the prior finite service-curve recipe. The newer service
        # ramp envelope can fit this garage, but the metadata-containment
        # branch must remain selective when a strict fit is still impossible.
        original_curve=profile_safety.curvature_limit
        with patch.object(profile_safety,'curvature_limit',side_effect=lambda f:.004 if f['category']=='road'and f['kind']=='service'else original_curve(f)):
            def decode(value):
                if isinstance(value,dict)and '__wkt__'in value:return wkt.loads(value['__wkt__'])
                if isinstance(value,dict):return {k:decode(v)for k,v in value.items()}
                if isinstance(value,list):return [decode(v)for v in value]
                return value
            features=decode(self.fixture['features'])
            for feature in features:
                for key in ['xy','originalXY','stations','heights','raw','sourceStations']:
                    if key in feature:feature[key]=np.asarray(feature[key])
            with self.assertRaises(profile_safety.ProfileFitInfeasible)as original:
                profile_safety.road_grades(copy.deepcopy(features),[],{},.75)
            self.assertEqual([],original.exception.optional_source_ids)
            source,_=self.acquired();ways={str(w['id']):w for w in source['elements']}
            for feature in features:feature['parkingEntranceNodes']=parking_sources.for_way(ways[feature['sourceId']],source['parkingEntrances'])
            with self.assertRaises(profile_safety.ProfileFitInfeasible)as labelled:
                profile_safety.road_grades(features,[],{},.75)
            expected={'821373081','821373086','821373087','821373088','821373089'}
            self.assertEqual(expected,set(labelled.exception.optional_source_ids))
            retained=[f for f in features if f['sourceId']not in expected]
            self.assertEqual({'23619702','278709578','504724852','1064381342'},{f['sourceId']for f in retained})
            self.assertGreater(profile_safety.road_grades(retained,[],{},.75)['nodes'],0)


if __name__=='__main__':unittest.main()
