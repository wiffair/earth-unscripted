"""Unanchored walking structures report unavailable; roads and rail stay strict."""
import json,unittest
from pathlib import Path
import numpy as np
from shapely import wkt
from pyproj import Transformer
import gradient_planning,optional_areas


def fixture():
    def decode(value):
        if isinstance(value,dict) and '__wkt__' in value:return wkt.loads(value['__wkt__'])
        if isinstance(value,dict):return {k:decode(v) for k,v in value.items()}
        if isinstance(value,list):return [decode(v) for v in value]
        return value
    result=decode(json.loads((Path(__file__).parent/'Fixtures/singapore-unanchored-pedestrian-skyway.json').read_text()))
    for feature in result['features']:
        for key in ('xy','originalXY','stations','sourceStations','heights','raw','_deckMeasured'):
            if key in feature:feature[key]=np.asarray(feature[key])
    return result


class OptionalPedestrianBridge(unittest.TestCase):
    def failure(self,features):
        with self.assertRaises(gradient_planning.MissingBridgeDeckEvidence) as raised:gradient_planning.recover_unmeasured_decks(features)
        return raised.exception

    def test_actual_skyway_carries_exact_source_witness_without_invented_deck(self):
        features=fixture()['features'];before=[f['heights'].copy() for f in features]
        error=self.failure(features)
        self.assertTrue(error.pedestrian_only);self.assertEqual(['687915906','741171247'],error.source_ids)
        self.assertEqual(1,error.anchor_count)
        for feature,heights in zip(features,before):np.testing.assert_array_equal(feature['heights'],heights)

    def test_vehicle_rail_and_vehicle_permitted_walking_structures_are_never_optional(self):
        for category,permission in [('road',None),('rail',None),('path','yes')]:
            with self.subTest(category=category,permission=permission):
                features=fixture()['features']
                for feature in features:
                    feature['category']=category
                    if permission:feature['tags']['motorcar']=permission
                self.assertFalse(self.failure(features).pedestrian_only)

    def test_unavailable_records_preserve_raw_topology_height_tags_and_geometry(self):
        data=fixture();ways=data['rawWays'];before=json.dumps(ways,sort_keys=True)
        rows=optional_areas.unavailable_records(dict(elements=ways),{'687915906','741171247'},Transformer.from_crs(4326,3857,always_xy=True),np.array([0.,0.]))
        self.assertEqual(2,len(rows));self.assertEqual(before,json.dumps(ways,sort_keys=True))
        for row,way in zip(rows,ways):
            self.assertEqual('pedestrian-bridge-deck-unresolved',row['reason']);self.assertEqual(way['nodes'],row['nodes']);self.assertEqual(way['tags'],row['tags']);self.assertEqual(len(way['geometry']),len(row['points']))
        self.assertEqual([],optional_areas.entrance_barriers(rows,[]))


if __name__=='__main__':unittest.main()
