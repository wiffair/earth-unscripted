"""Ground-sampled startup orientation for complete maps without motor roads.

This is a spawn/orientation reference, never OSM road geometry or a claim of a
safe navigable off-road course. Terrain coverage/nodata and physical placement
are independently validated before a vehicle can be committed.
"""
import math
import numpy as np


def orientation(model,start,heading,*,allow_offroad=False):
    coverage=model.get('mapDataCoverage',{})
    roads=sum(f.get('category')=='road' for f in model.get('features',[]))
    if coverage.get('boundedQueryComplete') is not True or coverage.get('mappedRoadFeatures')!=roads or (roads and not allow_offroad):
        raise ValueError('Terrain start requires a complete validated map and explicit off-road mode')
    nx,nz=model['nx'],model['nz'];grid=np.asarray(model['heights'],dtype=float)
    if nx<2 or nz<2 or grid.size!=nx*nz or not np.isfinite(grid).all():
        raise ValueError('Terrain start has invalid ground coverage')
    grid=grid.reshape(nz,nx);x,z=float(start['x']),float(start['z'])
    west,south,east,north=[float(model[k]) for k in ('minX','minZ','maxX','maxZ')]
    if not all(math.isfinite(v) for v in (x,z,west,south,east,north)) or east<=west or north<=south:
        raise ValueError('Terrain start has invalid coordinates')
    if not west<=x<=east or not south<=z<=north:raise ValueError('Terrain start is outside acquired ground')
    direction=np.asarray(heading,dtype=float)
    if direction.shape!=(2,) or not np.isfinite(direction).all():raise ValueError('Invalid terrain start heading')
    length=float(np.linalg.norm(direction));direction=direction/length if length>1.e-8 else np.array([0.,1.])
    def available(vector):
        distances=[]
        for value,low,high,d in zip((x,z),(west,south),(east,north),vector):
            if d>1.e-8:distances.append((high-value)/d)
            elif d< -1.e-8:distances.append((low-value)/d)
        return min(distances,default=0.)
    candidates=[direction,-direction,np.array([1.,0.]),np.array([-1.,0.]),np.array([0.,1.]),np.array([0.,-1.])]
    direction=next((v for v in candidates if available(v)>=64.),max(candidates,key=available))
    extent=min(64.,available(direction)*.9)
    if extent<16:raise ValueError('Insufficient acquired terrain for a supported start')
    def height(px,pz):
        gx=(px-west)/(east-west)*(nx-1);gz=(pz-south)/(north-south)*(nz-1)
        ix=min(nx-2,int(math.floor(gx)));iz=min(nz-2,int(math.floor(gz)));tx=gx-ix;tz=gz-iz
        return float((grid[iz,ix]*(1-tx)+grid[iz,ix+1]*tx)*(1-tz)+(grid[iz+1,ix]*(1-tx)+grid[iz+1,ix+1]*tx)*tz)
    points=[]
    for station in np.linspace(0.,extent,max(3,math.ceil(extent/8)+1)):
        px,pz=np.asarray([x,z])+direction*station
        points.append(dict(x=float(px),y=height(px,pz),z=float(pz)))
    return dict(name='Terrain start · off road' if roads else 'Terrain start · no mapped roads',points=points,terrainOnly=True,startReferenceOnly=True,
                speedLimits=[],speedLimitSources=[],sourceWays=[]),dict(nextX=points[-1]['x'],nextZ=points[-1]['z'],onA470=False,onM4=False)
