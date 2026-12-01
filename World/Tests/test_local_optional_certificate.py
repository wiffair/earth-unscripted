"""Large-city optional failures require proof, including when budgets expire."""
import hashlib,json,unittest
from pathlib import Path
from unittest.mock import patch
import numpy as np
from scipy.sparse import csr_matrix
import optional_areas
from test_optional_areas import road


class LocalOptionalCertificate(unittest.TestCase):
    def test_actual_singapore_subsystem_proves_only_the_mapped_garage_unavailable(self):
        root=Path(__file__).parent/'Fixtures'
        metadata=json.loads((root/'singapore-parking-necessary-subsystem.json').read_text())
        path=root/'singapore-parking-necessary-subsystem.npz'
        self.assertEqual(metadata['arraysSHA256'],hashlib.sha256(path.read_bytes()).hexdigest())
        with np.load(path,allow_pickle=False) as data:
            matrix=csr_matrix((data['data'],data['indices'],data['indptr']),shape=tuple(data['shape']))
            limits=data['limits'];targets=data['targets'];weights=data['weights']
        before=matrix.copy();old_limits=limits.copy()
        roads=metadata['features'];identities=[f['id'] for f in roads]
        nodes={k:np.asarray(v) for k,v in metadata['featureNodes'].items()};audit={}
        selected,count=optional_areas.implicated_parking_sources(roads,matrix,limits,targets,weights,nodes,audit)
        self.assertEqual(metadata['expectedOptionalSources'],selected)
        self.assertGreater(count,0);self.assertEqual('exact-local-subsystem',audit['certificateMethod'])
        self.assertIn('463085907',audit['conflictingSourceIds']) # Real subway crossing remains part of the proof.
        self.assertEqual(58,len(roads));self.assertEqual(identities,[f['id'] for f in roads])
        np.testing.assert_array_equal(before.data,matrix.data)
        np.testing.assert_array_equal(before.indices,matrix.indices)
        np.testing.assert_array_equal(before.indptr,matrix.indptr)
        np.testing.assert_array_equal(old_limits,limits)

    def test_exhausted_certificate_budget_cannot_close_a_garage(self):
        garage=road('garage',[(0,0),(0,10)],'parking_aisle')
        with patch.object(optional_areas,'_dual_rows',return_value=np.array([],dtype=int)):
            selected,count=optional_areas.implicated_parking_sources([garage],csr_matrix([[1.,0.],[-1.,0.]]),[-1.,0.],np.zeros(2),np.ones(2),{'garage':np.array([0,1])},{})
        self.assertEqual([],selected);self.assertEqual(0,count)

    def test_feasible_external_coupling_is_not_cut_into_a_false_local_conflict(self):
        garage=road('garage',[(0,0),(0,10)],'parking_aisle',nodes=[1,2])
        public=road('public',[(50,0),(60,0)],nodes=[3,4]);public['tags']={'highway':'residential'}
        # x-y <= -1 is feasible. Removing y's coefficient would incorrectly
        # conflict with x >= 0. Local extraction must omit the WHOLE cross row.
        matrix=csr_matrix([[1.,0.,-1.,0.],[-1.,0.,0.,0.]])
        selected,count=optional_areas.implicated_parking_sources([garage,public],matrix,[-1.,0.],np.zeros(4),np.ones(4),{'garage':np.array([0,1]),'public':np.array([2,3])},{})
        self.assertEqual([],selected);self.assertEqual(0,count)


if __name__=='__main__':unittest.main()
