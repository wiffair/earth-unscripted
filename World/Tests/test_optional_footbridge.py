"""A proved pedestrian-bridge conflict cannot stop the entire driving map."""
import json,unittest
from pathlib import Path
import numpy as np
from scipy.sparse import csr_matrix
from scipy.optimize import linprog
import optional_areas as policy


class OptionalFootbridge(unittest.TestCase):
    def fixture(self):
        d=json.loads((Path(__file__).parent/'Fixtures/tokyo-footbridge-conflict.json').read_text())
        return d,csr_matrix((d['values'],d['indices'],d['indptr']),shape=d['shape']),{k:np.array(v)for k,v in d['featureNodes'].items()}

    def test_actual_necessary_witness_selects_bridge_and_retains_ground_sidewalk(self):
        d,a,nodes=self.fixture();audit={}
        selected,count=policy.implicated_walking_sources(d['features'],a,d['limits'],d['targets'],d['weights'],nodes,audit)
        self.assertEqual(['146719289'],selected);self.assertGreater(count,0)
        self.assertEqual({'146719289':'pedestrian-bridge'},audit['selectedComponentKinds'])
        mask=np.zeros(a.shape[1]);mask[nodes[selected[0]]]=1
        incidence=a.copy();incidence.data=np.ones(a.nnz);keep=np.asarray(incidence@mask).ravel()==0
        result=linprog(np.zeros(a.shape[1]),A_ub=a[keep],b_ub=np.array(d['limits'])[keep],bounds=(-1000.,10000.),method='highs')
        self.assertTrue(result.success)

    def test_vehicle_permission_tunnel_and_long_bridge_never_qualify(self):
        for case in ('motorcar','tunnel','long'):
            d,a,nodes=self.fixture();bridge=next(f for f in d['features']if f['bridge'])
            if case=='motorcar':bridge['tags']['motor_vehicle']='yes'
            elif case=='tunnel':bridge['tunnel']=True
            else:bridge['originalXY']=[[0.,0.],[201.,0.]]
            with self.subTest(case=case):self.assertEqual(([],0),policy.implicated_walking_sources(d['features'],a,d['limits'],d['targets'],d['weights'],nodes))

    def test_unavailable_walking_bridge_places_no_vehicle_barrier(self):
        self.assertEqual([],policy.entrance_barriers([dict(reason='pedestrian-bridge-physical-fit')],[]))


if __name__=='__main__':unittest.main()
