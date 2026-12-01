"""Actual unmapped areas are distinct from failed sources or missing terrain."""
import io,json,tempfile,unittest
from pathlib import Path
from unittest.mock import patch
import area_pipeline,osm_sources,profile_safety


class CompleteEmptyWorld(unittest.TestCase):
    def document(self):
        return json.loads((Path(__file__).parent/'Fixtures/complete-empty-overpass.json').read_text())

    def test_actual_complete_empty_map_download_and_verified_reuse(self):
        raw=json.dumps(self.document()).encode()
        with tempfile.TemporaryDirectory() as folder:
            path=Path(folder)/'empty.json'
            def acquire():return area_pipeline.fetch(path,'https://example.test/api/interpreter',lambda *a,**k:None,
                body=b'data=bounded-world-query',geographic_bounds=[-80.01,19.9,-79.99,20.1],allow_empty_osm=True,require_empty_osm_metadata=True)
            with patch.object(area_pipeline.urllib.request,'urlopen',return_value=io.BytesIO(raw)):
                receipt=acquire();self.assertFalse(receipt['cached'])
            with patch.object(area_pipeline.urllib.request,'urlopen',side_effect=AssertionError('Cached empty map must not download again')):
                self.assertTrue(acquire()['cached'])
            self.assertEqual([],json.loads(path.read_text())['elements'])

    def test_error_shaped_empty_responses_and_invalid_timestamps_stay_refused(self):
        valid=self.document()
        for invalid in ({'elements':[]},dict(valid,remark='runtime error: query timed out'),
                dict(valid,osm3s={'timestamp_osm_base':'2026-99-99T00:00:00Z'}),dict(valid,generator='')):
            with self.subTest(document=invalid),self.assertRaises(ValueError):osm_sources.validate_complete_empty(invalid)

    def test_empty_metadata_does_not_convert_timeout_into_valid_download(self):
        with tempfile.TemporaryDirectory() as folder:
            path=Path(folder)/'empty.json';document=dict(self.document(),remark='Query ran out of memory')
            with patch.object(area_pipeline.urllib.request,'urlopen',return_value=io.BytesIO(json.dumps(document).encode())):
                with self.assertRaises(ValueError):area_pipeline.fetch(path,'https://example.test/api/interpreter',lambda *a,**k:None,allow_empty_osm=True,require_empty_osm_metadata=True)
            self.assertFalse(path.exists())

    def test_empty_transport_is_zero_variable_problem_without_synthetic_roads(self):
        features=[]
        with patch.object(profile_safety,'linprog',side_effect=AssertionError('No optimisation variables exist')):
            report=profile_safety.road_grades(features,[],{},.75)
        self.assertEqual([],features);self.assertTrue(report['emptyTransport'])
        self.assertEqual(0,report['nodes']);self.assertEqual(0,report['constraints'])
        self.assertIn('terrain validation remains independent',report['profileQuality'])


if __name__=='__main__':unittest.main()
