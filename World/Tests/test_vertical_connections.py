import copy,json,unittest,hashlib,time
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch
import numpy as np
from shapely import wkt
import vertical_connections as vc
import source_topology,profile_safety
from region_frame import RegionFrame


class VerticalConnections(unittest.TestCase):
    def setUp(self):
        self.node=dict(type='node',id=123,lon=8.54,lat=47.36,tags=dict(highway='elevator',level='-1;0;1'))

    def test_lift_preserves_distinct_floors_and_raw_source_ids(self):
        aliases=[]
        for level in ('-1','0','1','1.0'):
            way=dict(id=1,nodes=[122,123],tags=dict(highway='footway',level=level))
            nodes,evidence=vc.source_nodes(way,{123:self.node});aliases.append(nodes[-1]);self.assertEqual([122,123],way['nodes']);self.assertEqual('123',evidence[0]['nodeId'])
        self.assertEqual(3,len(set(aliases)));self.assertEqual(aliases[2],aliases[3])

    def test_level_or_layer_alone_never_splits_an_ordinary_node(self):
        for level in ('-1','1'):
            way=dict(id=1,nodes=[122,123],tags=dict(highway='footway',level=level,layer=level))
            self.assertEqual(([122,123],[]),vc.source_nodes(way,{}))

    def test_ambiguous_or_unserved_lift_approach_is_a_hard_error(self):
        for level in ('-1;1','2'):
            with self.assertRaises(ValueError):vc.source_nodes(dict(id=1,nodes=[123],tags=dict(highway='footway',level=level)),{123:self.node})

    def test_retained_singapore_range_serves_actual_incident_floors(self):
        fixture=json.loads((Path(__file__).parent/'Fixtures/singapore-elevator-floor-range.json').read_text())
        node=fixture['node'];original=copy.deepcopy(fixture);aliases=[]
        def previous_levels(raw):
            return {format(float(t),'.12g') if re_numeric(t) else t.strip() for t in str(raw or '').split(';') if t.strip()}
        def re_numeric(token):
            try:float(token);return True
            except ValueError:return False
        with patch.object(vc,'levels',previous_levels):
            with self.assertRaisesRegex(ValueError,'not served'):vc.source_nodes(fixture['ways'][0],{node['id']:node})
        for way in fixture['ways']:
            nodes,evidence=vc.source_nodes(way,{node['id']:node});aliases.append(nodes[way['nodes'].index(node['id'])])
            self.assertEqual(way['tags']['level'],evidence[0]['level'])
        self.assertEqual(3,len(set(aliases)));self.assertEqual(original,fixture)
        self.assertEqual({'-1'}|{str(i) for i in range(21)},vc.levels(node['tags']['level']))

    def test_documented_signed_floor_ranges_and_lists(self):
        for raw,expected in [('-2-2',{'-2','-1','0','1','2'}),('-3--1',{'-3','-2','-1'}),
                             ('+1-+3;5;2',{'1','2','3','5'}),('0-0',{'0'}),(' -1 ; 0 - 2 ',{'-1','0','1','2'})]:
            with self.subTest(raw=raw):self.assertEqual(expected,vc.levels(raw))

    def test_decimal_and_opaque_labels_do_not_gain_invented_floors(self):
        for raw in ('-2.1','0.5','B1','Parking-2','0.5-2.5','1--2-x'):
            with self.subTest(raw=raw):self.assertEqual({raw},vc.levels(raw))

    def test_floor_ranges_cannot_bypass_unserved_or_ambiguous_approaches(self):
        node=dict(self.node,tags=dict(highway='elevator',level='-1;0-20'))
        for raw in ('-2','21','0-2','0;2'):
            with self.subTest(raw=raw),self.assertRaises(ValueError):
                vc.source_nodes(dict(id=1,nodes=[123],tags=dict(highway='footway',level=raw)),{123:node})

    def test_floor_expansion_is_bounded_and_reversed_ranges_refused(self):
        for raw in ('20-0','2--3','0-99999999999999999999','0-2047;2048','nan','inf'):
            with self.subTest(raw=raw),self.assertRaises(ValueError):vc.levels(raw)

    def test_missing_floor_on_buried_path_is_not_assigned_ground(self):
        with self.assertRaisesRegex(ValueError,'Ambiguous'):
            vc.source_nodes(dict(id=1,nodes=[123],tags=dict(highway='footway',tunnel='yes')),{123:self.node})

    def test_optional_walking_lift_issue_keeps_way_and_separates_unknown_landings(self):
        for raw in ('-5','0;1',''):
            original=dict(id=77,nodes=[122,123],tags=dict(highway='footway',tunnel='yes',level=raw))
            way=copy.deepcopy(original)
            ids,evidence=vc.source_nodes(way,{123:self.node},allow_unresolved_pedestrian=True)
            self.assertEqual(original,way)
            self.assertEqual(122,ids[0]);self.assertEqual('123@unresolved-pedestrian-way:77',ids[1])
            self.assertFalse(evidence[0]['connectionResolved'])
            self.assertEqual('out-of-order',evidence[0]['availability'])
            self.assertIn('real-world lift condition unknown',evidence[0]['availabilityMeaning'])
            self.assertNotIn('level',evidence[0])
            other=dict(way,id=78)
            self.assertNotEqual(ids[1],vc.source_nodes(other,{123:self.node},allow_unresolved_pedestrian=True)[0][1])

    def test_optional_lift_policy_does_not_weaken_motor_or_rail_connections(self):
        for tags in [dict(highway='service'),dict(railway='rail'),dict(highway='footway',motor_vehicle='yes'),
                     dict(highway='path',vehicle='permissive'),dict(highway='pedestrian',motorcar='destination'),
                     {'highway':'footway','motor_vehicle:conditional':'yes @ (Mo-Fr)'},
                     {'highway':'path','psv':'yes'}]:
            with self.subTest(tags=tags),self.assertRaises(ValueError):
                vc.source_nodes(dict(id=77,nodes=[123],tags=dict(tags,level='-5')),{123:self.node},allow_unresolved_pedestrian=True)

    def test_optional_lift_policy_keeps_proven_floor_binding(self):
        way=dict(id=77,nodes=[123],tags=dict(highway='footway',level='1'))
        self.assertEqual(vc.source_nodes(way,{123:self.node}),
                         vc.source_nodes(way,{123:self.node},allow_unresolved_pedestrian=True))

    def test_non_ground_layer_without_floor_cannot_be_assigned_a_ground_landing(self):
        # Monaco approach class: layer is drawing order, not the served floor.
        way=dict(id=77,nodes=[123],tags=dict(highway='footway',layer='1'))
        with self.assertRaisesRegex(ValueError,'Ambiguous'):
            vc.source_nodes(way,{123:self.node})
        ids,issues=vc.source_nodes(way,{123:self.node},allow_unresolved_pedestrian=True)
        self.assertEqual(['123@unresolved-pedestrian-way:77'],ids)
        self.assertEqual('out-of-order',issues[0]['availability'])
        self.assertNotIn('level',issues[0])

    def test_retained_sydney_lift_mismatch_is_reported_as_unavailable_without_losing_approach(self):
        fixture=json.loads((Path(__file__).parent/'Fixtures/sydney-lift-11629229984.json').read_text())
        way=fixture['ways'][0];node=fixture['node'];before=copy.deepcopy(way)
        with self.assertRaisesRegex(ValueError,'not served'):
            vc.source_nodes(way,{node['id']:node})
        identities,issues=vc.source_nodes(way,{node['id']:node},allow_unresolved_pedestrian=True)
        self.assertEqual(before,way);self.assertEqual(len(way['nodes']),len(identities))
        self.assertEqual('out-of-order',issues[0]['availability'])
        self.assertEqual('-5',issues[0]['approachLevelRaw'])
        self.assertEqual('-2;-3',issues[0]['liftServedLevelsRaw'])
        self.assertNotIn('level',issues[0])

    def test_ground_floor_inference_is_explicitly_labelled(self):
        ids,evidence=vc.source_nodes(dict(id=1,nodes=[123],tags=dict(highway='footway',bridge='no')),{123:self.node})
        self.assertEqual(['123@floor:0'],ids);self.assertIn('inferred ground',evidence[0]['quality'])

    def test_actual_node_fetch_cache_reuse_and_coordinate_validation(self):
        frame=RegionFrame.legacy_map('metadata','Node metadata test',47.36,8.54,0,3857,'coarse')
        source=dict(elements=[dict(type='way',id=i,nodes=[123,124+i],geometry=[dict(lon=8.54,lat=47.36),dict(lon=8.541,lat=47.361)],tags=dict(highway='footway',level=level)) for i,level in enumerate(('-1','1'),1)])
        calls=[]
        def fetch(path,url,event,**kwargs):
            calls.append(url);data=json.dumps(dict(elements=[self.node])).encode();path.write_bytes(data)
            receipt=dict(url=url,sha256=hashlib.sha256(data).hexdigest(),fetchedUTC=time.time())
            path.with_suffix(path.suffix+'.receipt.json').write_text(json.dumps(receipt))
            return dict(receipt,file=path.name,cached=False)
        with TemporaryDirectory() as tmp:
            maps=Path(tmp);result,_=vc.acquire(source,frame,maps,fetch,lambda *a,**k:None)
            self.assertEqual([123],[n['id'] for n in result['verticalConnections']['nodes']])
            again,_=vc.acquire(source,frame,maps,lambda *a,**k:self.fail('Valid node cache must not fetch'),lambda *a,**k:None)
            self.assertEqual(1,len(calls));self.assertEqual(result['verticalConnections']['nodes'],again['verticalConnections']['nodes'])
        bad=dict(self.node,lon=8.55)
        with self.assertRaisesRegex(ValueError,'coordinate mismatch'):vc._validate(bad,123,(8.54,47.36),__import__('pyproj').Transformer.from_crs(4326,frame.world_projection,always_xy=True))

    def test_unrendered_lift_way_retains_raw_source_without_a_floor_guess(self):
        way=dict(id=1,nodes=[123],tags=dict(highway='elevator',level='-1;0;1'))
        self.assertEqual(([123],[]),vc.source_nodes(way,{123:self.node}))

    def test_retained_malformed_floor_list_requires_exact_incident_evidence(self):
        fixture=json.loads((Path(__file__).parent/'Fixtures/amsterdam-elevator-5799323084.json').read_text())
        node=fixture['node'];source=dict(elements=fixture['ways'])
        # The formerly shipped parser refuses the actual -2.-1 source tag.
        with self.assertRaisesRegex(ValueError,'not served'):
            vc.source_nodes(fixture['ways'][0],{node['id']:node})
        interpreted=vc.interpret_served_floors(node,source)
        self.assertEqual('-2.-1',interpreted['tags']['level'])
        self.assertEqual(['-1','-2'],interpreted['servedFloorInterpretation']['levels'])
        frame=RegionFrame.legacy_map('floor-list','Mapped floor evidence',node['lat'],node['lon'],0,3857,'coarse')
        events=[]
        with TemporaryDirectory() as tmp:
            acquired,_=vc.acquire(dict(elements=fixture['ways']+[node]),frame,Path(tmp),
                lambda *a,**k:self.fail('Existing full node record must not fetch'),lambda name,**values:events.append(name))
        self.assertEqual(interpreted,acquired['verticalConnections']['nodes'][0])
        self.assertIn('vertical-source-floor-interpreted',events)
        for way in fixture['ways']:
            ids,evidence=vc.source_nodes(way,{node['id']:interpreted})
            self.assertIn(str(node['id'])+'@floor:'+way['tags']['level'],ids)
            self.assertEqual('-2.-1',evidence[0]['servedFloorInterpretation']['originalLevel'])
        # Ordinary decimals, unknown/named forms, missing approach evidence,
        # and an additional conflicting mapped floor must never be repaired.
        for raw in ('-2.1','-2.foo','-2.-1;-3'):
            candidate=dict(node,tags=dict(node['tags'],level=raw))
            self.assertNotIn('servedFloorInterpretation',vc.interpret_served_floors(candidate,source))
        self.assertNotIn('servedFloorInterpretation',vc.interpret_served_floors(node,dict(elements=fixture['ways'][:1])))
        extra=dict(fixture['ways'][0],id=999,tags=dict(highway='footway',level='0'))
        self.assertNotIn('servedFloorInterpretation',vc.interpret_served_floors(node,dict(elements=fixture['ways']+[extra])))

    def test_retained_zurich_numeric_failure_requires_lift_floor_separation(self):
        fixture=json.loads((Path(__file__).parent/'Fixtures/zurich-elevator-1352778030.json').read_text())
        def decode(v):
            if isinstance(v,dict) and '__wkt__' in v:return wkt.loads(v['__wkt__'])
            if isinstance(v,dict):return {k:decode(x) for k,x in v.items()}
            if isinstance(v,list):return [decode(x) for x in v]
            return v
        original=decode(fixture['features'])
        for f in original:
            for key in ('xy','originalXY','stations','heights','raw','sourceStations'):
                if key in f:f[key]=np.array(f[key])
        footprints={(r['upper'],r['lower']):r['stations'] for r in fixture['footprints']}
        with self.assertRaises(profile_safety.ProfileFitInfeasible):
            profile_safety.road_grades(copy.deepcopy(original),fixture['crossings'],footprints,fixture['depth'])
        features=copy.deepcopy(original);node=fixture['elevator']
        for f in features:
            way=dict(id=f['sourceId'],nodes=f['originalNodeIds'],tags=f['tags'])
            physical,evidence=vc.source_nodes(way,{node['id']:node})
            f['originalOsmNodeIds']=f['originalNodeIds'];f['originalNodeIds']=physical
            f['sourceNodeIds']=source_topology.point_identities(f['sourceId'],f['originalXY'],physical,f['xy'])
        result=profile_safety.road_grades(features,fixture['crossings'],footprints,fixture['depth'])
        self.assertGreaterEqual(result['constrainedPaths'],5)
        self.assertLessEqual(result['maximumCurvatureRatio'],1.000001)


if __name__=='__main__':unittest.main()
