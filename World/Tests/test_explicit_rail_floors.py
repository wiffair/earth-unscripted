"""A real shared OSM vertex cannot weld explicitly different railway floors."""
import copy
import json
from pathlib import Path
import unittest
import numpy as np
from shapely.geometry import LineString
import profile_safety
from source_topology import RailProfileNodes


class ExplicitRailFloors(unittest.TestCase):
    def fixture(self):
        data=json.loads((Path(__file__).parent/'Fixtures/san-francisco-explicit-rail-floors.json').read_text())
        for f in data['features']:
            for k in ['stations','xy','heights','raw','originalXY']:f[k]=np.array(f[k])
            f['line']=f['surfaceLine']=LineString(f['xy'])
        return data

    def test_actual_surface_tram_and_metro_do_not_merge(self):
        data=self.fixture();features=data['features'];raw=copy.deepcopy([f['sourceNodeIds'] for f in features])
        result=profile_safety.road_grades(features,[],{},.75)
        at=[]
        for f in features:
            i=f['sourceNodeIds'].index(data['node']);at.append(float(f['heights'][i]))
        self.assertGreater(at[0]-at[1],6.54)
        self.assertEqual(raw,[f['sourceNodeIds'] for f in features])
        self.assertLessEqual(result['maximumCurvatureRatio'],1.002)

    def test_same_explicit_floor_and_different_layers_still_connect(self):
        data=self.fixture();features=data['features'];features[1]['tags']['level']='0'
        nodes=RailProfileNodes(features)
        keys=[nodes.identity(f,f['sourceNodeIds'].index(data['node'])) for f in features]
        self.assertEqual(keys[0],keys[1])

    def test_unlabelled_portal_does_not_split_an_unambiguous_node(self):
        data=self.fixture();features=data['features'];features[1]['tags'].pop('level')
        nodes=RailProfileNodes(features)
        keys=[nodes.identity(f,f['sourceNodeIds'].index(data['node'])) for f in features]
        self.assertEqual(keys[0],keys[1])

    def test_unknown_approach_to_conflicting_explicit_floors_is_refused(self):
        data=self.fixture();features=data['features'];unknown=copy.deepcopy(features[1]);unknown['id']='unlabelled';unknown['tags'].pop('level');features.append(unknown)
        unknown['tags'].pop('layer')  # No explicit independent layer evidence.
        nodes=RailProfileNodes(features)
        with self.assertRaisesRegex(ValueError,'Ambiguous railway approach floor'):
            nodes.identity(unknown,unknown['sourceNodeIds'].index(data['node']))


class IncidentRailFloorBinding(unittest.TestCase):
    def fixture(self):
        data=json.loads((Path(__file__).parent/'Fixtures/new-york-rail-floor-approach.json').read_text())
        features=[]
        for way in data['ways']:
            tags=copy.deepcopy(way['tags'])
            features.append(dict(id=str(way['id']),category='rail',kind=tags['railway'],tags=tags,
                layer=int(tags['layer']),tunnel=True,bridge=False,xy=way['geometry'],
                sourceNodeIds=['osm:'+str(node) for node in way['nodes']]))
        return features,'osm:'+str(data['node'])

    def test_actual_unlabelled_loop_binds_only_lower_mapped_branch(self):
        features,token=self.fixture();before=copy.deepcopy(features);nodes=RailProfileNodes(features)
        identities=[nodes.identity(f,f['sourceNodeIds'].index(token)) for f in features]
        self.assertEqual(identities[0],identities[1]);self.assertNotEqual(identities[1],identities[2])
        self.assertEqual(features,before)
        self.assertEqual(nodes.bindings[('803456089',token)]['evidenceWays'],['797157458'])
        self.assertEqual(nodes.bindings[('803456089',token)]['floor'],'-2')

    def test_no_layer_guess_no_multi_floor_collapse_and_no_cross_structure_binding(self):
        for mutation in ['missing-layer','invalid-layer','multi-floor','gauge','kind','bridge','tunnel','wrong-layer']:
            with self.subTest(mutation=mutation):
                features,token=self.fixture();unknown=features[1]
                if mutation=='missing-layer':unknown['tags'].pop('layer')
                elif mutation=='invalid-layer':unknown['tags']['layer']='nan'
                elif mutation=='multi-floor':unknown['tags']['level']='-2;-1'
                elif mutation=='gauge':unknown['tags']['gauge']='1000'
                elif mutation=='kind':unknown['kind']='tram'
                elif mutation=='bridge':unknown['bridge']=True
                elif mutation=='tunnel':unknown['tunnel']=False
                else:unknown['tags']['layer']='-4'
                nodes=RailProfileNodes(features)
                with self.assertRaisesRegex(ValueError,'Ambiguous railway approach floor'):
                    nodes.identity(unknown,unknown['sourceNodeIds'].index(token))

    def test_two_incident_floors_on_same_layer_are_still_refused(self):
        features,token=self.fixture();features[2]['tags']['layer']='-2';features[2]['layer']=-2
        nodes=RailProfileNodes(features)
        with self.assertRaisesRegex(ValueError,'Ambiguous railway approach floor'):
            nodes.identity(features[1],features[1]['sourceNodeIds'].index(token))

    def test_floor_evidence_at_another_node_cannot_bind_this_port(self):
        features,token=self.fixture();features[0]['sourceNodeIds'][-1]='osm:another-node'
        # Preserve the conflicting known floors at this node on another type.
        extra=copy.deepcopy(features[0]);extra['id']='different-type';extra['kind']='tram';extra['sourceNodeIds'][-1]=token;features.append(extra)
        nodes=RailProfileNodes(features)
        with self.assertRaisesRegex(ValueError,'Ambiguous railway approach floor'):
            nodes.identity(features[1],features[1]['sourceNodeIds'].index(token))


if __name__=='__main__':unittest.main()
