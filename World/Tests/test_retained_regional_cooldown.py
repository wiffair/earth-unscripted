"""A mirror cooldown must not hide complete retained coverage for a new area."""
from pathlib import Path
from tempfile import TemporaryDirectory
from types import SimpleNamespace
from unittest.mock import Mock,patch
import time,unittest
import area_pipeline,map_transport,osm_sources


class RetainedRegionalCooldown(unittest.TestCase):
    def setUp(self):
        self.frame=SimpleNamespace(provider='coarse',name='Fixture')
        self.bounds=[1.29,103.84,1.31,103.86]
        self.query='[out:json][timeout:25];(way[highway](1.29,103.84,1.31,103.86);way[railway](1.29,103.84,1.31,103.86););out body geom;'
        self.events=[]
        self.event=lambda kind,**row:self.events.append((kind,row))
        unavailable={name:time.time()+300 for name,_,_ in osm_sources.requests(self.frame,self.query)}
        unavailable['official-osm-map']=time.time()+300
        p=patch.object(osm_sources,'_unavailable',unavailable);p.start();self.addCleanup(p.stop)

    def test_new_area_uses_local_derivation_when_every_http_source_is_cooling(self):
        fetch=Mock(side_effect=AssertionError('Unexpected remote fetch'))
        fetch.retained_map=Mock(return_value=dict(regional=True,derivedFromRetainedSources=True,cached=False))
        with TemporaryDirectory()as directory:
            result=osm_sources.acquire(Path(directory)/'new.json',self.frame,self.query,fetch,self.event,self.bounds)
        self.assertTrue(result['derivedFromRetainedSources']);fetch.assert_not_called()
        fetch.retained_map.assert_called_once()
        self.assertIn(('map-provider-selected',dict(provider='retained-regional-source',transport='local-extraction',cached=False)),self.events)

    def test_missing_or_unproved_local_source_still_refuses_map(self):
        for reply in [dict(regional=True,cached=False),FileNotFoundError('No retained coverage')]:
            with self.subTest(reply=reply),TemporaryDirectory()as directory:
                fetch=Mock(side_effect=AssertionError('Unexpected remote fetch'))
                fetch.retained_map=Mock(**({'side_effect':reply}if isinstance(reply,Exception)else{'return_value':reply}))
                with self.assertRaisesRegex(RuntimeError,'No complete OSM source'):
                    osm_sources.acquire(Path(directory)/'new.json',self.frame,self.query,fetch,self.event,self.bounds)
                fetch.assert_not_called()

    def test_auxiliary_query_and_strict_cache_probe_never_derive_new_map(self):
        for query,options in [('node[amenity=parking_entrance];out body;',{}),(self.query,dict(cache_only=True))]:
            with self.subTest(query=query,options=options),TemporaryDirectory()as directory:
                fetch=Mock(side_effect=AssertionError('Unexpected remote fetch'));fetch.retained_map=Mock()
                with self.assertRaisesRegex(RuntimeError,'No complete OSM source'):
                    osm_sources.acquire(Path(directory)/'new.json',self.frame,query,fetch,self.event,self.bounds,**options)
                fetch.retained_map.assert_not_called();fetch.assert_not_called()

    def test_transport_passes_verified_local_files_without_download_or_prefetch(self):
        transport=SimpleNamespace(fetch=area_pipeline.fetch,OSM_MAX_AGE_SECONDS=area_pipeline.OSM_MAX_AGE_SECONDS,sha=area_pipeline.sha,incomplete_osm_geometry=area_pipeline.incomplete_osm_geometry)
        map_transport.install(transport)
        local=([Path('/retained/region.osm.pbf')],dict(url='https://download.geofabrik.de/test.osm.pbf',sha256='a'*64,fetchedUTC=time.time()))
        with TemporaryDirectory()as directory,patch.object(map_transport,'cached_composite',return_value=local),patch.object(map_transport,'regional',return_value=dict(regional=True,cached=False))as regional,patch.object(map_transport,'_download',side_effect=AssertionError('Unexpected download')):
            result=transport.fetch.retained_map(Path(directory)/'new.json',self.query,self.bounds,self.event,city_hint='Fixture')
        self.assertTrue(result['derivedFromRetainedSources'])
        self.assertEqual(regional.call_args.kwargs['cached_sources'],local)
        self.assertFalse(regional.call_args.kwargs['schedule_nearby'])

    def test_transport_no_coverage_never_starts_catalogue_download(self):
        transport=SimpleNamespace(fetch=area_pipeline.fetch,OSM_MAX_AGE_SECONDS=area_pipeline.OSM_MAX_AGE_SECONDS,sha=area_pipeline.sha,incomplete_osm_geometry=area_pipeline.incomplete_osm_geometry)
        map_transport.install(transport)
        with TemporaryDirectory()as directory,patch.object(map_transport,'cached_composite',return_value=None),patch('city_extract.fetch_city',side_effect=FileNotFoundError('No coverage'))as city,patch.object(map_transport,'regional')as regional:
            with self.assertRaises(FileNotFoundError):transport.fetch.retained_map(Path(directory)/'new.json',self.query,self.bounds,self.event)
        self.assertTrue(city.call_args.kwargs['cached_only']);regional.assert_not_called()


if __name__=='__main__':unittest.main()
