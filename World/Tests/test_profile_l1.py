import unittest
import numpy as np
from scipy.optimize import linprog
from scipy.sparse import eye,hstack,vstack,csr_matrix
from profile_l1 import weighted_profile_fit

class ExactL1Fit(unittest.TestCase):
 def compare(self,P,b,t,w):
  n=len(t);M=vstack([hstack([csr_matrix(P),csr_matrix((len(b),n))]),hstack([eye(n),-eye(n)]),hstack([-eye(n),-eye(n)])],format='csr');limits=np.r_[b,t,-np.asarray(t)]
  a=linprog(np.r_[np.zeros(n),w],A_ub=M,b_ub=limits,bounds=[(-10,10)]*n+[(0,None)]*n,method='highs',options={'primal_feasibility_tolerance':1.e-9,'dual_feasibility_tolerance':1.e-9})
  d=weighted_profile_fit(csr_matrix(P),b,t,w,linprog,lower=-10,upper=10,options={'primal_feasibility_tolerance':1.e-9,'dual_feasibility_tolerance':1.e-9})
  self.assertEqual(a.success,d.success)
  if a.success:
   self.assertAlmostEqual(a.fun,d.fun,places=7);self.assertLessEqual(float(np.max(M@d.x-limits)),1.e-9);self.assertTrue(np.all(d.x[:n]>=-10-1.e-9));self.assertTrue(np.all(d.x[:n]<=10+1.e-9))
  else:self.assertEqual(a.status,d.status)
 def test_arbitrary_physical_LPs(self):
  rng=np.random.default_rng(2748)
  for _ in range(20):
   n=8;t=rng.uniform(-7,8,n);w=rng.uniform(.1,20,n);P=rng.normal(size=(25,n));feasible=rng.uniform(-9,9,n);b=P@feasible+rng.uniform(0,3,25);self.compare(P,b,t,w)
 def test_targets_outside_bounds(self):self.compare(np.array([[1.,1.],[-1.,2.]]),[3.,1.],np.array([-40.,100.]),np.array([2.,3.]))
 def test_zero_weight_preserves_feasibility_and_objective(self):self.compare(np.array([[1.,1.],[-1.,2.]]),[3.,1.],np.array([-40.,100.]),np.array([0.,3.]))
 def test_infeasible_rows_remain_infeasible(self):self.compare(np.array([[1.],[-1.]]),[-2.,-2.],np.array([0.]),np.array([1.]))
 def test_negative_weight_refused(self):
  with self.assertRaises(ValueError):weighted_profile_fit(csr_matrix([[1.]]),[1.],[0.],[-1.],linprog)
 def test_caller_solver_is_used(self):
  calls=[]
  def wrapped(*a,**k):calls.append(k);return linprog(*a,**k)
  result=weighted_profile_fit(csr_matrix([[1.]]),[1.],[2.],[1.],wrapped)
  self.assertTrue(result.success);self.assertEqual(len(calls),1);self.assertEqual(calls[0]['method'],'highs')
if __name__=='__main__':unittest.main()

class ReconstructionGuard(unittest.TestCase):
 def test_solver_success_cannot_hide_an_original_constraint_violation(self):
  from types import SimpleNamespace
  def invalid(*a,**k):return SimpleNamespace(success=True,x=np.array([10.,0.]))
  with self.assertRaisesRegex(ValueError,'original physical model'):
   weighted_profile_fit(csr_matrix([[1.]]),[1.],[0.],[1.],invalid,lower=-10,upper=10,options={'primal_feasibility_tolerance':1.e-9})
