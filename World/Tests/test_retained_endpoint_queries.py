"""Real mixed-epoch endpoint snapshots retain exact query/node validation."""
import copy,hashlib,json,unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from urllib.parse import parse_qs,urlsplit
import numpy as np
from pyproj import Transformer
import bridge_sources
from region_frame import RegionFrame


class RetainedEndpointQueries(unittest.TestCase):
    def setUp(self):
        self.data=json.loads((Path(__file__).parent/'Fixtures/rio-retained-endpoint-query.json').read_text())
        self.frame=RegionFrame(**self.data['frame']);self.calls=[];self.events=[]

    def validate(self,document):
        transform=Transformer.from_crs(4326,self.frame.world_projection,always_xy=True)
        known=np.asarray(transform.transform(self.data['knownCoordinate']['lon'],self.data['knownCoordinate']['lat']))
        for way in document['elements']:
            if way.get('type')!='way' or self.data['node'] not in way.get('nodes',[]):continue
            for node,point in zip(way['nodes'],way['geometry']):
                if node==self.data['sharedNode']:
                    actual=np.asarray(transform.transform(point['lon'],point['lat']))
                    if np.linalg.norm(actual-known)>.05:raise ValueError('Shared source coordinate mismatch')

    def save(self,root,row,suffix):
        path=root/(self.frame.identifier+'-'+suffix+'-node-'+str(self.data['node'])+'-v1.json')
        path.write_text(json.dumps(row['document']))
        receipt=copy.deepcopy(row['receipt']);receipt['sha256']=hashlib.sha256(path.read_bytes()).hexdigest()
        path.with_suffix('.json.receipt.json').write_text(json.dumps(receipt));return path

    def fetch(self,path,url,event,body,**options):
        self.assertTrue(options['cache_only']);self.calls.append(path.name)
        receipt=json.loads(path.with_suffix('.json.receipt.json').read_text())
        if hashlib.sha256(path.read_bytes()).hexdigest()!=receipt['sha256']:raise ValueError('Hash mismatch')
        return dict(file=path.name,sha256=receipt['sha256'],cached=True)

    def acquire(self,root):
        return bridge_sources.retained_endpoint_query(root,self.frame,self.data['node'],self.data['query'],self.fetch,
            lambda name,**values:self.events.append((name,values)),[-23,-44,-22,-43],self.validate)

    def test_actual_rio_retained_query_matches_without_altering_stale_snapshot(self):
        stale,current=self.data['snapshots']
        with self.assertRaisesRegex(ValueError,'coordinate mismatch'):self.validate(stale['document'])
        self.validate(current['document'])
        with TemporaryDirectory() as directory:
            root=Path(directory);old=self.save(root,stale,'old-bridge');good=self.save(root,current,'other-area-bridge')
            before={p:p.read_bytes() for p in root.iterdir()}
            document,receipt=self.acquire(root)
            self.assertEqual(current['document'],document);self.assertEqual(good.name,receipt['file'])
            self.assertEqual([good.name],self.calls)
            self.assertTrue(all(p.read_bytes()==raw for p,raw in before.items()))
            self.assertTrue(old.exists());self.assertTrue(any(n=='retained-endpoint-query-reused' for n,_ in self.events))

    def test_exact_query_with_displaced_shared_node_is_rejected_before_compatible_reuse(self):
        stale,current=copy.deepcopy(self.data['snapshots'])
        # Negative control: even a valid exact-query receipt cannot authorize
        # the real older geometry's 0.482 m shared-node displacement.
        stale['receipt']=dict(current['receipt'],fetchedUTC=current['receipt']['fetchedUTC']+1)
        with TemporaryDirectory() as directory:
            root=Path(directory);old=self.save(root,stale,'newer-but-conflicting-bridge');good=self.save(root,current,'coherent-bridge')
            document,_=self.acquire(root)
            self.assertEqual(current['document'],document);self.assertEqual([old.name,good.name],self.calls)
            self.assertTrue(any(n=='retained-endpoint-query-rejected' for n,_ in self.events))

    def test_wrong_query_missing_query_proof_and_failed_hash_cannot_be_reused(self):
        for case in ('wrong-query','regional-without-query-proof','failed-hash'):
            with self.subTest(case=case),TemporaryDirectory() as directory:
                row=copy.deepcopy(self.data['snapshots'][1])
                if case=='wrong-query':row['receipt']['url']=row['receipt']['url'].replace('timeout%3A25','timeout%3A26')
                elif case=='regional-without-query-proof':row['receipt']=self.data['snapshots'][0]['receipt']
                root=Path(directory);path=self.save(root,row,'bridge')
                if case=='failed-hash':path.write_text(path.read_text()+' ')
                self.assertIsNone(self.acquire(root))


if __name__=='__main__':unittest.main()
