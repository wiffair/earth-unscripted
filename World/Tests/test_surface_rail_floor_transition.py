"""Floor labels on a continuous surface track must not invent stacked decks."""
import copy,json,unittest
from pathlib import Path
from source_topology import RailProfileNodes


class SurfaceRailFloorTransition(unittest.TestCase):
    def fixture(self):
        data=json.loads((Path(__file__).parent/'Fixtures/sydney-surface-rail-floor-transition.json').read_text())
        for f in data['features']:
            f['xy']=f['originalXY']
            f['sourceNodeIds']=['osm:'+str(n)for n in f['originalNodeIds']]
        return data['features'],data['node']

    def test_actual_surface_continuation_and_crossover_share_only_local_port(self):
        features,token=self.fixture();before=copy.deepcopy(features);ports=RailProfileNodes(features)
        incident=[f for f in features if token in f['sourceNodeIds']]
        keys=[ports.identity(f,f['sourceNodeIds'].index(token))for f in incident]
        self.assertEqual(len(set(keys)),1)
        self.assertEqual(keys[0][1],'mapped-rail-surface-transition')
        self.assertEqual(features,before)
        self.assertEqual(ports.bindings[('1210959190',token)]['mappedFloors'],['-1','0'])
        # This is not a whole-way floor alias.
        self.assertEqual(ports.identity(incident[0],0),incident[0]['sourceNodeIds'][0])

    def test_no_named_continuation_no_surface_transition(self):
        for mutation in ['ref','gauge','kind','tunnel','bridge','bend','interior','different-node']:
            with self.subTest(mutation=mutation):
                features,token=self.fixture();first=features[0];other=next(f for f in features if f['id']=='1242188202')
                if mutation=='ref':other['tags']['ref']='Other track'
                elif mutation=='gauge':other['tags']['gauge']='1000'
                elif mutation=='kind':other['kind']='tram'
                elif mutation in ('tunnel','bridge'):other[mutation]=True
                elif mutation=='bend':other['originalXY'][1]=[other['originalXY'][0][0]+50,other['originalXY'][0][1]]
                elif mutation=='interior':other['originalNodeIds'].insert(0,1);other['originalXY'].insert(0,[0,0]);other['sourceNodeIds'].insert(0,'osm:1')
                else:other['originalNodeIds'][0]=1;other['sourceNodeIds'][0]='osm:1'
                ports=RailProfileNodes(features);cross=features[1]
                if mutation=='different-node':self.assertNotIn(token,ports.transitions)
                else:
                    with self.assertRaisesRegex(ValueError,'Ambiguous railway approach floor'):
                        ports.identity(cross,0)

    def test_unproved_approaches_and_underground_tracks_remain_strict(self):
        for mutation in ['service','layer','level','gauge','kind','tunnel','bridge']:
            with self.subTest(mutation=mutation):
                features,token=self.fixture();cross=features[1]
                if mutation=='service':cross['tags'].pop('service')
                elif mutation=='layer':cross['tags']['layer']='-4'
                elif mutation=='level':cross['tags']['level']='-1;0'
                elif mutation=='gauge':cross['tags']['gauge']='1000'
                elif mutation=='kind':cross['kind']='tram'
                else:cross[mutation]=True
                ports=RailProfileNodes(features)
                with self.assertRaisesRegex(ValueError,'Ambiguous railway approach floor'):
                    ports.identity(cross,0)

    def test_third_floor_and_inconsistent_node_coordinates_are_not_collapsed(self):
        for mutation in ['third-floor','node-position']:
            features,token=self.fixture()
            if mutation=='third-floor':
                extra=copy.deepcopy(features[0]);extra['id']='third-floor';extra['tags']['level']='-2';extra['tags']['ref']='Other track';features.append(extra)
            else:features[0]['originalXY'][-1][0]+=.1
            ports=RailProfileNodes(features)
            with self.assertRaisesRegex(ValueError,'Ambiguous railway approach floor'):
                ports.identity(features[1],0)


if __name__=='__main__':unittest.main()
