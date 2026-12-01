"""Actual Tokyo contradiction keeps all vehicle roads and raw walking evidence."""
import copy,json,unittest
from pathlib import Path
import numpy as np
from scipy.sparse import csr_matrix
from scipy.optimize import linprog
import optional_areas as policy


class OptionalWalkingCrossings(unittest.TestCase):
    def data(self):
        d=json.loads((Path(__file__).parent/'Fixtures/tokyo-walking-crossing-conflict.json').read_text())
        a=csr_matrix((d['values'],d['indices'],d['indptr']),shape=d['shape'])
        return d,a,{k:np.asarray(v,dtype=int) for k,v in d['featureNodes'].items()}

    def test_exact_actual_contradiction_selects_only_two_walking_sources(self):
        d,a,nodes=self.data();audit={}
        selected,count=policy.implicated_walking_sources(d['features'],a,d['limits'],d['targets'],d['weights'],nodes,audit)
        self.assertEqual(['662873130','662873132'],selected);self.assertGreater(count,0)
        self.assertEqual({'pedestrian-crossing'},set(audit['selectedComponentKinds'].values()))
        self.assertFalse(set(selected)&{f['sourceId'] for f in d['features'] if f['category']=='road'})

    def test_real_remaining_necessary_subsystem_is_feasible_with_every_motor_road_row_kept(self):
        d,a,nodes=self.data();mask=np.zeros(a.shape[1]);mask[np.concatenate([nodes[i] for i in ('662873130','662873132')])]=1
        incidence=a.copy();incidence.data=np.ones(a.nnz);keep=np.asarray(incidence@mask).ravel()==0
        result=linprog(np.zeros(a.shape[1]),A_ub=a[keep],b_ub=np.asarray(d['limits'])[keep],bounds=(-1000.,10000.),method='highs')
        self.assertTrue(result.success)
        # Necessary subset proves local repair only; full production rebuild
        # and native startup remain separate acceptance requirements.

    def test_ordinary_paths_vehicle_permission_structures_and_long_routes_are_protected(self):
        for case in ('vehicle','tunnel','ordinary-path','long','long-bridge'):
            d,a,nodes=self.data()
            for f in d['features']:
                if f['category']!='path':continue
                if case=='vehicle':f['tags']['motor_vehicle']='yes'
                elif case=='tunnel':f[case]=True
                elif case=='long-bridge':f['bridge']=True;f['originalXY']=[[0,0],[201,0]]
                elif case=='ordinary-path':f['tags'].pop('footway',None)
                else:f['originalXY']=[[0,0],[100,0]]
            with self.subTest(case=case):
                self.assertEqual(([],0),policy.implicated_walking_sources(d['features'],a,d['limits'],d['targets'],d['weights'],nodes))

    def test_unrelated_public_conflict_does_not_close_nearby_walking_crossing(self):
        crossing=dict(id='walk',sourceId='walk',category='path',kind='footway',bridge=False,tunnel=False,
            tags={'highway':'footway','footway':'crossing'},originalXY=[[0,0],[0,10]])
        public=dict(id='road',sourceId='road',category='road')
        a=csr_matrix([[1.,0.],[-1.,0.]])
        selected,count=policy.implicated_walking_sources([public,crossing],a,[-1.,0.],np.zeros(2),np.ones(2),
            {'road':np.array([0]),'walk':np.array([1])})
        self.assertEqual([],selected);self.assertGreater(count,0)


if __name__=='__main__':unittest.main()
