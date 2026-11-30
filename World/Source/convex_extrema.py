"""Conservative2D extrema for affine source-profile constraints.

The monotone chain uses an exact orientation fallback for uncertain floating
point signs. Collinear samples retain their endpoints; near-collinear samples
retain every actual convex-hull vertex. No perturbation or geometric tolerance
is applied to a physical clearance inequality.
"""
import math
import sys
from fractions import Fraction


def _turn(a, b, c):
    left=(a[0]-c[0])*(b[1]-c[1]);right=(a[1]-c[1])*(b[0]-c[0]);det=left-right
    error=(abs(left)+abs(right))*8*sys.float_info.epsilon
    if abs(det)>error:return 1 if det>0 else -1
    # A floating near-zero determinant must not flatten a real protruding
    # sample. Exact rational arithmetic represents the original doubles.
    ax,ay,bx,by,cx,cy=(Fraction.from_float(float(value)) for value in (a[0],a[1],b[0],b[1],c[0],c[1]))
    exact=(ax-cx)*(by-cy)-(ay-cy)*(bx-cx)
    return 1 if exact>0 else -1 if exact<0 else 0


def hull_vertex_indices(points):
    values=[]
    for i,p in enumerate(points):
        x,y=float(p[0]),float(p[1])
        if not math.isfinite(x) or not math.isfinite(y):raise ValueError('Non-finite profile constraint station')
        values.append((x,y,i))
    values.sort();unique=[]
    for value in values:
        if not unique or value[:2]!=unique[-1][:2]:unique.append(value)
    if len(unique)<=2:return [value[2] for value in unique]
    def chain(values):
        result=[]
        for value in values:
            while len(result)>=2 and _turn(result[-2],result[-1],value)<=0:result.pop()
            result.append(value)
        return result
    lower=chain(unique);upper=chain(reversed(unique))
    return [value[2] for value in lower[:-1]+upper[:-1]]
