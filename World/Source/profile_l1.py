"""Exact weighted L1 fit retaining physical constraints and solver cancellation."""
import numpy as np
from scipy.sparse import hstack


def weighted_profile_fit(matrix, limits, targets, weights, solver, *, lower=-1000., upper=10000., options=None):
    """Same physical LP/objective through target-centred positive deviations.

    solver is the CALLER'S linprog (possibly cancellable profile_solver.solve).
    Return x as [height,abs(height-target)] to preserve road_grades callers.
    Every physical row remains unchanged after reconstructing the height.
    """
    targets=np.asarray(targets,dtype=float);weights=np.asarray(weights,dtype=float)
    limits=np.asarray(limits,dtype=float);matrix=matrix.tocsr();n=len(targets)
    if matrix.shape!=(len(limits),n) or weights.shape!=(n,):raise ValueError('Profile LP dimensions do not match')
    if not np.isfinite(targets).all() or not np.isfinite(weights).all() or np.any(weights<0):raise ValueError('Profile target/weight is invalid')
    if not np.isfinite(lower) or not np.isfinite(upper) or lower>upper:raise ValueError('Profile height bounds are invalid')
    # General bounds also handle targets outside the legal height envelope.
    # Such a target forces exactly one signed deviation to have a positive lower
    # bound; the other sign has upper bound zero. No height/objective is clipped.
    u_lower=np.maximum(0.,lower-targets);u_upper=np.maximum(0.,upper-targets)
    v_lower=np.maximum(0.,targets-upper);v_upper=np.maximum(0.,targets-lower)
    bounds=np.column_stack((np.r_[u_lower,v_lower],np.r_[u_upper,v_upper]))
    transformed=hstack((matrix,-matrix),format='csr')
    result=solver(np.r_[weights,weights],A_ub=transformed,b_ub=limits-matrix@targets,
                  bounds=bounds,method='highs',options=options)
    if result.success:
        height=targets+result.x[:n]-result.x[n:]
        result.x=np.r_[height,np.abs(height-targets)]
        result.fun=float(weights@np.abs(height-targets))
        # Check reconstruction against EVERY original physical row and bound;
        # all source-sample/curvature validation still follows in the caller.
        tolerance=float((options or {}).get('primal_feasibility_tolerance',1.e-7))
        if not np.isfinite(height).all() or np.max(matrix@height-limits,initial=0.)>tolerance or np.any(height<lower-tolerance) or np.any(height>upper+tolerance):
            raise ValueError('Reconstructed road profile violates its original physical model')
    return result
