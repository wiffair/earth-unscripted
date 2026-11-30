"""NSW stereo ground selection, exact numeric crops, masks and provenance.

Small synthetic rasters isolate provider contracts; official downloaded samples
and the complete acquisition adapter are exercised by the QA integration probe.
"""
import hashlib,json,tempfile,time,unittest
from pathlib import Path
from types import SimpleNamespace
from urllib.parse import urlsplit,parse_qs
from unittest.mock import Mock,patch
import numpy as np
import rasterio
from rasterio.transform import from_origin
from WorldData import public_terrain as terrain
from WorldData.catalogue import Catalogue
from area_pipeline import elevation_quality

BINDING='au-nsw-stereo5m-v1'
PROVIDER='terrain.au.nsw.stereo5m'

class NswElevation(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.raw=Path(self.temp.name)
        self.frame=SimpleNamespace(provider=BINDING,epsg=3857,source_bounds=lambda bounds:bounds)
        self.background=[(self.raw/'00-coarse-background.tif','https://example.org/coarse')]
        self.coarse=patch('coarse_provider.acquire',side_effect=lambda *args:(list(self.background),[]));self.coarse.start()
        self.cooldown=patch.dict(terrain._COOLDOWN,{},clear=True);self.cooldown.start()
        self.events=[];self.fetch=Mock(side_effect=self.download)
    def tearDown(self):
        self.cooldown.stop();self.coarse.stop();self.temp.cleanup()
    def event(self,name,**fields):self.events.append((name,fields))
    def download(self,path,url,event,**kw):
        bounds=list(map(float,parse_qs(urlsplit(url).query)['bbox'][0].split(',')))
        self.raster(path,bounds)
        receipt=dict(url=url,sha256=hashlib.sha256(path.read_bytes()).hexdigest(),fetchedUTC=1795910400.,requestBodySha256=None)
        path.with_suffix('.tif.receipt.json').write_text(json.dumps(receipt))
        # Match area_pipeline.fetch: the public transfer result has no fetchedUTC.
        return dict(file=path.name,url=url,sha256=receipt['sha256'],bytes=path.stat().st_size,cached=False,seconds=.01)
    def raster(self,path,bounds=(0,0,1000,1000),epsg=3857,res=5,masked=False,colour=False):
        w=round((bounds[2]-bounds[0])/res);h=round((bounds[3]-bounds[1])/res)
        values=np.full((h,w),-999999 if masked else 15.75,dtype='float32')
        if not masked:values[0,0]=-999999
        with rasterio.open(path,'w',driver='GTiff',width=w,height=h,count=3 if colour else 1,dtype='uint8' if colour else 'float32',crs=f'EPSG:{epsg}',transform=from_origin(bounds[0],bounds[3],res,res),nodata=0 if colour else -999999,compress='deflate') as out:
            for band in range(1,out.count+1):out.write(np.ones((h,w),dtype='uint8') if colour else values,band)
    def acquire(self,bounds=(10,10,990,990)):
        return terrain.acquire(bounds,self.frame,self.raw,self.fetch,self.event)
    def test_location_selection_and_capabilities(self):
        c=Catalogue();self.assertEqual(c.terrain_binding(151.20732,-33.86785,'AU'),(BINDING,3857,PROVIDER))
        for lon,lat,country in [(153,-27.4,'AU'),(174.76,-36.84,'NZ'),(151.2,-33.86,'US')]:
            self.assertNotEqual(c.terrain_binding(lon,lat,country)[0],BINDING)
        self.assertEqual(c.resolve(151.2,-33.86,'AU','terrain',unavailable=[PROVIDER])[0]['provider']['id'],'terrain.global')
        self.assertFalse(any(p['provider']['id']==PROVIDER for p in c.resolve(151.2,-33.86,'AU','surface')))
    def test_requests_native_five_metre_dtm_only(self):
        rows=list(terrain.requests(BINDING,1000,2000));self.assertEqual([r[0] for r in rows],['dtm'])
        q=parse_qs(urlsplit(rows[0][1]).query)
        self.assertEqual(q['size'],['200,200']);self.assertEqual(q['imageSR'],['3857']);self.assertEqual(q['pixelType'],['F32']);self.assertEqual(q['noData'],['-999999'])
        self.assertEqual(parse_qs(urlsplit(list(terrain.requests('us-3dep-v1',0,0))[0][1]).query)['size'],['1000,1000'])
        with self.assertRaises(ValueError):list(terrain.requests(BINDING,0,0,size=12))
    def test_fresh_then_cached_receipts_preserve_original_extraction_and_quality(self):
        jobs,receipts=self.acquire();self.assertEqual(len(jobs),2);self.assertEqual(self.fetch.call_count,1)
        record=receipts[0];self.assertEqual(record['quality'],'published');self.assertEqual(record['role'],'ground')
        self.assertEqual(record['acquisitionMethod'],'stereo photogrammetry');self.assertEqual(record['licence'],'CC-BY-3.0-AU')
        self.assertEqual(record['extractionDateUTC'],'2026-11-29');self.assertEqual(record['attribution'],'© Spatial Services 2026-11-29')
        self.assertEqual(record['validPixels'],39999);self.assertEqual(record['pixels'],40000)
        self.assertIn('NOT LiDAR',record['resolutionNote']);self.assertIn('unverified',record['verticalDatum']);self.assertIn('no datum offset',record['verticalAlignment'])
        terrain._COOLDOWN[PROVIDER]=time.time()+300;self.fetch.reset_mock()
        cached_jobs,cached=self.acquire();self.fetch.assert_not_called();self.assertEqual(cached_jobs,jobs)
        for key in ('fetchedUTC','extractionDateUTC','quality','sha256','verticalDatum'):self.assertEqual(cached[0][key],record[key])
        self.assertTrue(cached[0]['cached'])
    def test_missing_or_mismatched_extraction_receipt_is_not_admitted(self):
        original=self.download
        for fault in ('missing-time','wrong-hash','future-time'):
            with self.subTest(fault=fault):
                terrain._COOLDOWN.clear()
                def broken(path,url,event,**kw):
                    result=original(path,url,event,**kw);proof=path.with_suffix('.tif.receipt.json');r=json.loads(proof.read_text())
                    if fault=='missing-time':r.pop('fetchedUTC')
                    if fault=='wrong-hash':r['sha256']='wrong'
                    if fault=='future-time':r['fetchedUTC']=time.time()+10000
                    proof.write_text(json.dumps(r));return result
                self.fetch.side_effect=broken
                self.assertEqual(self.acquire()[0],self.background)
    def test_five_metre_interpolation_guard_crosses_neighbour_cell(self):
        jobs,receipts=self.acquire((1000,1000,1999,1999))
        requested=[parse_qs(urlsplit(call.args[1]).query)['bbox'][0] for call in self.fetch.call_args_list]
        self.assertEqual(len(requested),9)
        self.assertIn('2000,2000,3000,3000',requested);self.assertIn('0,0,1000,1000',requested)
    def test_native_mask_is_preserved_and_all_nodata_does_not_become_zero(self):
        def nodata(path,url,event,**kw):
            self.raster(path,masked=True);return dict(file=path.name,url=url)
        self.fetch.side_effect=nodata;jobs,receipts=self.acquire()
        self.assertEqual(jobs,self.background);self.assertEqual(receipts,[])
        marker=next(self.raw.glob('*.no-coverage.json'));self.assertEqual(json.loads(marker.read_text())['url'],self.fetch.call_args.args[1])
        self.fetch.reset_mock();self.acquire();self.fetch.assert_not_called()
    def test_negative_marker_requires_exact_request_and_fresh_time(self):
        marker=self.raw/f'{BINDING}-0-0-dtm.no-coverage.json';url=list(terrain.requests(BINDING,0,0))[0][1]
        for record in ({},{'url':url+'wrong','checkedUtc':time.time()},{'url':url,'checkedUtc':time.time()-86401},{'url':url,'checkedUtc':time.time()+10}):
            with self.subTest(record=record):
                for path in self.raw.glob('*.tif*'):path.unlink()
                marker.write_text(json.dumps(record));self.fetch.reset_mock();self.acquire();self.assertEqual(self.fetch.call_count,1)
    def test_invalid_raster_cannot_replace_approximate_background(self):
        for fault in ('colour','crs','bounds','spacing'):
            with self.subTest(fault=fault):
                terrain._COOLDOWN.clear()
                def broken(path,url,event,**kw):
                    self.raster(path,epsg=4326 if fault=='crs' else 3857,bounds=(5,0,1005,1000) if fault=='bounds' else (0,0,1000,1000),res=10 if fault=='spacing' else 5,colour=fault=='colour')
                    return dict(file=path.name,url=url)
                self.fetch.side_effect=broken;self.assertEqual(self.acquire()[0],self.background)
    def test_source_types_not_window_count_determine_quality_label(self):
        coarse=[(Path(f'00-coarse-{i}.tif'),'source') for i in range(5)]
        native=[(Path('au-nsw-stereo5m-dtm.tif'),'source')]
        self.assertEqual(elevation_quality(coarse),'approximate terrain')
        self.assertIn('approximate background',elevation_quality(coarse+native));self.assertIn('per source receipt',elevation_quality(native))
        self.assertEqual(elevation_quality([]),'unavailable elevation')

if __name__=='__main__':unittest.main()
