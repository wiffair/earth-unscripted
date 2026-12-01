"""Verified native terrain survives acquisition failure and provider cooldown."""
import hashlib,json,tempfile,time,unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock,patch
import numpy as np
import rasterio
from rasterio.transform import from_origin
from WorldData import public_terrain as terrain

class TerrainCacheAuthority(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.raw=Path(self.temp.name)
        self.frame=SimpleNamespace(provider='us-3dep-v1',epsg=3857,source_bounds=lambda bounds:bounds)
        self.coarse=patch('coarse_provider.acquire',return_value=([],[]));self.coarse.start()
        self.cooldown=patch.dict(terrain._COOLDOWN,{},clear=True);self.cooldown.start()
        self.fetch=Mock(side_effect=TimeoutError('bounded outage'));self.events=[]
    def tearDown(self):
        self.cooldown.stop();self.coarse.stop();self.temp.cleanup()
    def cached(self,x=1000,y=0,epsg=3857,offset=0,resolution=1):
        path=self.raw/f'us-3dep-v1-{x}-{y}-dtm.tif'
        with rasterio.open(path,'w',driver='GTiff',width=int(1000/resolution),height=int(1000/resolution),count=1,dtype='float32',crs=f'EPSG:{epsg}',transform=from_origin(x+offset,y+1000,resolution,resolution),compress='deflate') as ds:
            ds.write(np.full((int(1000/resolution),int(1000/resolution)),2.5,dtype='float32'),1)
        receipt=dict(url=list(terrain.requests('us-3dep-v1',x,y))[0][1],sha256=hashlib.sha256(path.read_bytes()).hexdigest(),requestBodySha256=None)
        proof=path.with_suffix('.tif.receipt.json');proof.write_text(json.dumps(receipt))
        return path,proof
    def acquire(self,bounds=(2,2,1998,998)):
        return terrain.acquire(bounds,self.frame,self.raw,self.fetch,lambda event,**kw:self.events.append((event,kw)))
    def test_cooldown_retains_cache_without_fetch_or_cache_mutation(self):
        path,proof=self.cached();before=[p.stat().st_mtime_ns for p in (path,proof)]
        terrain._COOLDOWN['terrain.us.3dep']=time.time()+300
        jobs,receipts=self.acquire();self.assertEqual([p for p,u in jobs],[path]);self.fetch.assert_not_called()
        self.assertEqual(before,[p.stat().st_mtime_ns for p in (path,proof)])
        self.assertTrue(receipts[0]['cached']);self.assertEqual(receipts[0]['role'],'ground')
        self.assertEqual(receipts[0]['verticalDatum'],terrain.BINDINGS['us-3dep-v1'][4])
        self.assertEqual(receipts[0]['quality'],'source-dependent')
    def test_first_missing_failure_retains_later_cached_cells(self):
        path,proof=self.cached();jobs,receipts=self.acquire()
        self.assertEqual([p for p,u in jobs],[path]);self.assertEqual(self.fetch.call_count,1)
        self.assertTrue(path.exists());self.assertEqual(receipts[0]['sha256'],hashlib.sha256(path.read_bytes()).hexdigest())
    def test_unverified_or_misplaced_cache_cannot_bypass_cooldown(self):
        for defect in ('hash','url','body','crs','bounds','spacing','corrupt','receipt-type'):
            with self.subTest(defect=defect):
                path,proof=self.cached(epsg=27700 if defect=='crs' else 3857,offset=5 if defect=='bounds' else 0,resolution=2 if defect=='spacing' else 1)
                rec=json.loads(proof.read_text())
                if defect in ('hash','url'):rec['sha256' if defect=='hash' else 'url']='wrong'
                if defect=='body':rec['requestBodySha256']='unexpected'
                if defect=='corrupt':path.write_bytes(b'invalid');rec['sha256']=hashlib.sha256(path.read_bytes()).hexdigest()
                if defect=='receipt-type':rec=[]
                proof.write_text(json.dumps(rec));terrain._COOLDOWN['terrain.us.3dep']=time.time()+300
                self.assertEqual(self.acquire()[0],[]);self.fetch.assert_not_called();self.assertTrue(path.exists())
    def test_unrequested_cell_or_wrong_product_is_not_promoted(self):
        path,proof=self.cached(x=3000)
        path2,proof2=self.cached();path2.rename(path2.with_name(path2.name.replace('-dtm.','-dsm.')))
        terrain._COOLDOWN['terrain.us.3dep']=time.time()+300
        self.assertEqual(self.acquire()[0],[]);self.fetch.assert_not_called()
    def test_missing_negative_coverage_skips_fetch(self):
        marker=self.raw/'us-3dep-v1-0-0-dtm.no-coverage.json'
        marker.write_text(json.dumps(dict(url=list(terrain.requests('us-3dep-v1',0,0))[0][1],checkedUtc=time.time())))
        self.assertEqual(self.acquire((2,2,998,998))[0],[]);self.fetch.assert_not_called()
    def test_verified_cache_precedes_stale_negative_marker(self):
        path,proof=self.cached(x=0);path.with_suffix('.no-coverage.json').write_text('{}')
        jobs,receipts=self.acquire((2,2,998,998));self.assertEqual([p for p,u in jobs],[path]);self.fetch.assert_not_called()
    def test_new_no_coverage_remains_coarse_fallback(self):
        def fetch(path,url,event,**kw):
            with rasterio.open(path,'w',driver='GTiff',width=1000,height=1000,count=1,dtype='float32',crs='EPSG:3857',transform=from_origin(0,1000,1,1),nodata=-999999,compress='deflate') as ds:ds.write(np.full((1000,1000),-999999,dtype='float32'),1)
            return dict(file=path.name,url=url)
        self.fetch.side_effect=fetch
        self.assertEqual(self.acquire((2,2,998,998))[0],[])
        self.assertTrue((self.raw/'us-3dep-v1-0-0-dtm.no-coverage.json').exists())

if __name__=='__main__':unittest.main()
