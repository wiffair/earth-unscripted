"""Last-resort bounded map API inputs must remain complete and cache-verifiable."""
from pathlib import Path
from tempfile import TemporaryDirectory
from types import SimpleNamespace
from unittest.mock import patch
import hashlib,io,json,time,unittest
import official_osm_map as official
import area_pipeline,osm_sources

XML=b'<osm version="0.6" generator="official fixture" copyright="OpenStreetMap contributors" license="https://opendatacommons.org/licenses/odbl/1-0/"><bounds minlat="1" minlon="2" maxlat="1.01" maxlon="2.01"/><node id="1" lat="1.001" lon="2.001"/><node id="2" lat="1.02" lon="2.02"/><way id="3"><nd ref="1"/><nd ref="2"/><tag k="highway" v="residential"/></way></osm>'
BOUNDS=[1.,2.,1.01,2.01]
QUERY='[out:json][timeout:25];(way[highway](1,2,1.01,2.01);way[railway](1,2,1.01,2.01););out body geom;'
class OfficialMapFallback(unittest.TestCase):
    def setUp(self):
        p=patch.object(official,'_last_request',0.);p.start();self.addCleanup(p.stop)
    def test_full_way_nodes_outside_request_are_retained(self):
        doc=official.convert(XML,'source',BOUNDS,time.time());way=doc['elements'][-1]
        self.assertEqual(way['nodes'],[1,2]);self.assertEqual(way['geometry'][-1],dict(lat=1.02,lon=2.02))
        self.assertEqual(doc['officialMapSource']['sourceSHA256'],hashlib.sha256(XML).hexdigest())
        self.assertIn('no database snapshot',doc['officialMapSource']['timestampKind'])
    def test_incomplete_way_or_required_relation_is_rejected(self):
        bad=[XML.replace(b'<node id="2" lat="1.02" lon="2.02"/>',b''),XML.replace(b'</osm>',b'<relation id="4"><member type="way" ref="99" role="outer"/><tag k="building" v="yes"/></relation></osm>')]
        for data in bad:
            with self.subTest(data=data),self.assertRaisesRegex(ValueError,'Incomplete'):official.convert(data,'source',BOUNDS,time.time())
    def test_complete_required_relation_gets_actual_member_geometry(self):
        data=XML.replace(b'</osm>',b'<relation id="4"><member type="way" ref="3" role="outer"/><tag k="building" v="yes"/></relation></osm>')
        doc=official.convert(data,'source',BOUNDS,time.time());self.assertEqual(doc['elements'][-1]['members'][0]['geometry'],doc['elements'][-2]['geometry'])
    def test_true_empty_has_explicit_acquisition_metadata(self):
        data=XML[:XML.index(b'<bounds')]+b'</osm>'
        doc=official.convert(data,'https://api.openstreetmap.org/api/0.6/map?bbox=2,1,2.01,1.01',BOUNDS,time.time())
        osm_sources.validate_complete_empty(doc)
        for key in ('sourceSHA256','completeGeometry','fetchedUTC'):
            broken=json.loads(json.dumps(doc));del broken['officialMapSource'][key]
            with self.assertRaises(ValueError):osm_sources.validate_complete_empty(broken)
    def test_refuses_large_or_non_area_queries_and_xml_entities(self):
        self.assertTrue(official.eligible(QUERY,BOUNDS))
        self.assertFalse(official.eligible(QUERY,[1,2,2,3]));self.assertFalse(official.eligible('[out:json];node[highway];out;',BOUNDS))
        with self.assertRaises(ValueError):official.convert(b'<!DOCTYPE osm>'+XML,'source',BOUNDS,time.time())
    def acquire(self,path,cache_only=False):
        return official.acquire(path,QUERY,BOUNDS,area_pipeline.fetch,lambda *a,**kw:None,cache_only)
    def test_cache_rechecks_both_raw_and_converted_bytes_and_never_downloads(self):
        for damage in (None,'raw','converted','query','stale'):
            with self.subTest(damage=damage),TemporaryDirectory()as folder:
                path=Path(folder)/'map.json'
                with patch.object(area_pipeline.urllib.request,'urlopen',return_value=io.BytesIO(XML)):self.acquire(path)
                receipt=path.with_suffix('.json.receipt.json');meta=json.loads(receipt.read_text())
                if damage=='raw':(path.parent/meta['officialMapSource']['rawFile']).write_bytes(XML+b' ')
                if damage=='converted':path.write_bytes(path.read_bytes()+b' ')
                if damage=='query':meta['officialMapSource']['querySHA256']='0'*64;receipt.write_text(json.dumps(meta))
                if damage=='stale':meta['fetchedUTC']-=31*86400;receipt.write_text(json.dumps(meta))
                with patch.object(area_pipeline.urllib.request,'urlopen',side_effect=AssertionError('Cache must not download')):
                    if damage:
                        with self.assertRaises(FileNotFoundError):self.acquire(path,True)
                    else:self.assertTrue(self.acquire(path,True)['cached'])
    def test_all_mirror_cooldowns_reach_real_converter_and_reuse_its_cache(self):
        frame=SimpleNamespace(provider='coarse',name='fixture');cooldown={name:time.time()+300 for name,_,_ in osm_sources.requests(frame,QUERY)}
        with TemporaryDirectory()as folder,patch.object(osm_sources,'_unavailable',cooldown):
            path=Path(folder)/'map.json'
            with patch.object(area_pipeline.urllib.request,'urlopen',return_value=io.BytesIO(XML))as network:
                first=osm_sources.acquire(path,frame,QUERY,area_pipeline.fetch,lambda *a,**kw:None,BOUNDS)
                self.assertEqual(network.call_count,1);self.assertTrue(first['derived'])
            with patch.object(area_pipeline.urllib.request,'urlopen',side_effect=AssertionError('Unexpected network')):
                second=osm_sources.acquire(path,frame,QUERY,area_pipeline.fetch,lambda *a,**kw:None,BOUNDS)
                self.assertTrue(second['cached']);self.assertEqual(first['sha256'],second['sha256'])
if __name__=='__main__':unittest.main()
