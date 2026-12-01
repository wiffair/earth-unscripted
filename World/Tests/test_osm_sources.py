"""Mirror outages must retain complete source validation and cached inputs."""
from pathlib import Path
from tempfile import TemporaryDirectory
from types import SimpleNamespace
from unittest.mock import patch
import io,json,time,unittest,hashlib
import area_pipeline
import osm_sources
import map_transport
from region_frame import RegionFrame


class OSMSourceFallback(unittest.TestCase):
    def setUp(self):
        self.outages=patch.object(osm_sources,'_unavailable',{});self.outages.start()
        self.last=patch.object(osm_sources,'_last_success',None);self.last.start()
        self.addCleanup(self.outages.stop);self.addCleanup(self.last.stop)
        self.frame=SimpleNamespace(provider='coarse',name='Acquisition fixture')
        self.query='[out:json];way(around:100,-36.8433,174.7687)[highway];out body geom;'
        self.bounds=[-36.845,174.767,-36.842,174.770]
        self.valid=dict(elements=[dict(type='way',id=1,nodes=[10,11],tags=dict(highway='residential'),geometry=[dict(lat=-36.8433,lon=174.7687),dict(lat=-36.8434,lon=174.7688)])])

    def acquire(self,path):
        return osm_sources.acquire(path,self.frame,self.query,area_pipeline.fetch,lambda *a,**k:None,self.bounds)

    def test_actual_download_validation_retries_outage_and_incomplete_geometry(self):
        incomplete=json.loads(json.dumps(self.valid));incomplete['elements'][0]['geometry'][1]=None
        replies=[TimeoutError('provider outage'),io.BytesIO(json.dumps(incomplete).encode()),io.BytesIO(json.dumps(self.valid).encode())]
        with TemporaryDirectory() as directory,patch.object(area_pipeline.urllib.request,'urlopen',side_effect=replies) as network:
            path=Path(directory)/'map.json';receipt=self.acquire(path)
            self.assertFalse(receipt['cached']);self.assertEqual(json.loads(path.read_text()),self.valid)
            request=network.call_args.args[0]
            self.assertEqual(request.get_method(),'GET');self.assertIn('maps.mail.ru/',request.full_url)
            self.assertIn('data=',request.full_url);self.assertEqual(network.call_count,3)

    def test_verified_cached_source_is_used_even_during_all_mirror_cooldowns(self):
        with TemporaryDirectory() as directory:
            path=Path(directory)/'map.json'
            with patch.object(area_pipeline.urllib.request,'urlopen',return_value=io.BytesIO(json.dumps(self.valid).encode())):
                first=self.acquire(path)
            osm_sources._unavailable.update({name:time.time()+300 for name,_,_ in osm_sources.requests(self.frame,self.query)})
            with patch.object(area_pipeline.urllib.request,'urlopen',side_effect=AssertionError('Unexpected network')):
                second=self.acquire(path)
            self.assertTrue(second['cached']);self.assertEqual(first['sha256'],second['sha256'])

    def test_empty_or_remarked_payload_never_becomes_a_successful_map(self):
        bad=[dict(elements=[]),dict(self.valid,remark='runtime error: incomplete'),dict(elements=[])]
        with TemporaryDirectory() as directory,patch.object(area_pipeline.urllib.request,'urlopen',side_effect=[io.BytesIO(json.dumps(p).encode()) for p in bad]):
            path=Path(directory)/'map.json'
            with self.assertRaisesRegex(RuntimeError,'No complete OSM source'):self.acquire(path)
            self.assertFalse(path.exists())

    def retained_regional(self,path,query,damage=None):
        data=json.dumps(self.valid).encode();path.write_bytes(data)
        row=dict(url='https://download.bbbike.org/osm/bbbike/CapeTown/CapeTown.osm.pbf',
                 regional=True,railwayFurnitureSchema=1,mappedParkingSchema=1,mappedBarrierSchema=1,
                 sha256=hashlib.sha256(data).hexdigest(),fetchedUTC=time.time())
        if damage=='stale':row['fetchedUTC']-=31*86400
        if damage=='hash':row['sha256']='0'*64
        if damage=='geometry':
            invalid=json.loads(data);invalid['elements'][0]['geometry'][1]=None
            path.write_text(json.dumps(invalid));row['sha256']=hashlib.sha256(path.read_bytes()).hexdigest()
        path.with_suffix('.json.receipt.json').write_text(json.dumps(row))
        transport=SimpleNamespace(fetch=area_pipeline.fetch,OSM_MAX_AGE_SECONDS=area_pipeline.OSM_MAX_AGE_SECONDS,
                                  sha=area_pipeline.sha,incomplete_osm_geometry=area_pipeline.incomplete_osm_geometry)
        map_transport.install(transport)
        osm_sources._unavailable.update({name:time.time()+300 for name,_,_ in osm_sources.requests(self.frame,query)})
        with patch.object(area_pipeline.urllib.request,'urlopen',side_effect=AssertionError('Cache probe must never contact a server')):
            return osm_sources.acquire(path,self.frame,query,transport.fetch,lambda *a,**k:None,self.bounds)

    def test_regional_provider_receipt_remains_usable_during_all_mirror_cooldowns(self):
        query='[out:json];(way[highway](-36.845,174.767,-36.842,174.770);way[railway](-36.845,174.767,-36.842,174.770););out body geom;'
        with TemporaryDirectory()as directory:
            receipt=self.retained_regional(Path(directory)/'map.json',query)
        self.assertTrue(receipt['cached']);self.assertTrue(receipt['regional'])
        self.assertIn('bbbike.org',receipt['url'])

    def test_stale_corrupt_or_incomplete_regional_cache_cannot_bypass_cooldown(self):
        query='[out:json];(way[highway](-36.845,174.767,-36.842,174.770);way[railway](-36.845,174.767,-36.842,174.770););out body geom;'
        for damage in('stale','hash','geometry'):
            with self.subTest(damage=damage),TemporaryDirectory()as directory:
                with self.assertRaisesRegex(RuntimeError,'No complete OSM source'):
                    self.retained_regional(Path(directory)/'map.json',query,damage)

    def test_regional_roads_cannot_be_reused_for_parking_node_query(self):
        query='[out:json];node[amenity=parking_entrance](-36.845,174.767,-36.842,174.770);out body;'
        with TemporaryDirectory()as directory:
            with self.assertRaisesRegex(RuntimeError,'No complete OSM source'):
                self.retained_regional(Path(directory)/'map.json',query)

    def test_regional_extract_is_only_selected_for_its_region(self):
        self.assertFalse(any('atownsend' in url or 'osm.ch' in url for _,url,_ in osm_sources.requests(self.frame,self.query)))
        self.assertIn('atownsend',osm_sources.requests(SimpleNamespace(provider='britain'),self.query)[0][1])
        self.assertIn('osm.ch',osm_sources.requests(SimpleNamespace(provider='swiss-or-coarse'),self.query)[0][1])

    def test_pipeline_reaches_derivation_after_main_and_empty_control_acquisition(self):
        class ReachedDerivation(Exception):pass
        with TemporaryDirectory() as directory:
            frame=RegionFrame.legacy_map('control-flow','Acquisition fixture',-36.8433,174.7687,0.,3857,'coarse')
            pipeline=area_pipeline.Pipeline(Path(directory),lambda *a,**k:None,frame)
            def derive():raise ReachedDerivation()
            pipeline.builder.derive=derive
            responses=[io.BytesIO(json.dumps(self.valid).encode()),io.BytesIO(b'{"elements":[]}')]
            with patch.object(area_pipeline.elevation_provider,'acquire',return_value=([],[])),patch.object(area_pipeline.urllib.request,'urlopen',side_effect=responses) as network:
                with self.assertRaises(ReachedDerivation):pipeline.prepare((0,0))
            self.assertEqual(network.call_count,2)
            controls=[p for p in pipeline.maps.glob('*controls*.json') if not p.name.endswith('.receipt.json')];self.assertEqual(len(controls),1)
            self.assertEqual(json.loads(controls[0].read_text()),dict(elements=[]))

if __name__=='__main__':unittest.main()
