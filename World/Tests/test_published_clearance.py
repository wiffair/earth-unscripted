"""A public signed vehicle limit must not become invented measured geometry."""
from copy import deepcopy
from datetime import date
import json
from pathlib import Path
import unittest
from WorldData import clearances


class PublishedClearanceTests(unittest.TestCase):
    def setUp(self):
        self.way=json.loads((Path(__file__).parent/'Fixtures/san-francisco-published-clearance-way.json').read_text())
        self.records=deepcopy(clearances.catalogue())

    def evidence(self,way=None,records=None):
        return clearances.for_way(way or self.way,self.records if records is None else records,date(2026,11,29))

    def test_actual_source_gets_attributed_signed_limit_without_tag_mutation(self):
        original=deepcopy(self.way)
        e=self.evidence();value,source,result=clearances.resolve(self.way['tags'],'road',5.1,e)
        self.assertAlmostEqual(value,2.132)
        self.assertTrue(result['applied']);self.assertFalse(result['measuredCeilingHeight'])
        self.assertIn('not measured ceiling',source)
        self.assertEqual(result['officialURL'],'https://platinumparking.com/facilities/one-bush-garage/')
        self.assertEqual(self.way,original)

    def test_neighbouring_bore_and_unreviewed_roads_keep_default(self):
        w=deepcopy(self.way);w['id']=619590704
        self.assertIsNone(self.evidence(w))
        self.assertEqual(clearances.resolve(w['tags'],'road',5.1,None),(5.1,'estimated road clearance',None))

    def test_explicit_physical_and_signed_osm_values_keep_precedence(self):
        for tags,expected in [({'maxheight:physical':'2.7'},2.7),({'maxheight':'2.4'},2.5)]:
            value,source,result=clearances.resolve(tags,'road',5.1,self.evidence())
            self.assertAlmostEqual(value,expected);self.assertFalse(result['applied'])

    def test_geometry_topology_and_semantic_changes_require_review(self):
        variants=[]
        w=deepcopy(self.way);w['geometry'][0]['lon']+=.00001;variants.append(w)
        w=deepcopy(self.way);w['nodes'][0]+=1;variants.append(w)
        w=deepcopy(self.way);w['tags']['tunnel']='no';variants.append(w)
        for w in variants:
            with self.assertRaises(ValueError):self.evidence(w)

    def test_units_values_and_source_review_dates_are_validated(self):
        for field,value in [('verticalUnits','feet'),('vehicleLimitMetres',float('nan')),('value','6m'),('reviewBeforeUTC','2026-11-29')]:
            rows=deepcopy(self.records);rows[str(self.way['id'])][field]=value
            with self.assertRaises(ValueError):self.evidence(records=rows)

    def test_evidence_does_not_change_rail_or_path_envelopes(self):
        for category in ('rail','path'):
            value,source,result=clearances.resolve({},category,5.1,self.evidence())
            self.assertEqual(value,5.1);self.assertFalse(result['applied'])


if __name__=='__main__':unittest.main()
