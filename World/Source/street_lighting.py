"""Mapped street-lamp nodes. Geometry/brightness defaults are explicit assumptions."""
import math
from road_layout import metres
import numpy as np
from shapely.geometry import Point,LineString
from shapely.strtree import STRtree

def derive(source,features,transform,origin,bounds,elevation):
    roads=[]
    for feature in features:
        if feature.get('category')=='road' and not feature.get('tunnel') and not feature.get('bridge'):
            roads.append((LineString(feature['xy']),float(feature['width'])*.5))
    tree=STRtree([r[0] for r in roads]) if roads else None
    max_half=max((r[1] for r in roads),default=0)
    output=[];seen=set()
    for node in source.get('elements',[]):
        tags=node.get('tags',{})
        if node.get('type')!='node' or tags.get('highway')!='street_lamp' or 'lon' not in node or 'lat' not in node:continue
        identity=str(node.get('id'))
        if identity in seen:continue
        seen.add(identity)
        if tags.get('location')=='underground' or tags.get('tunnel') not in (None,'no','false','0') or tags.get('layer','0') not in ('0',0):continue
        x,z=np.asarray(transform.transform(node['lon'],node['lat']))-origin
        if not(bounds[0]<=x<=bounds[2] and bounds[1]<=z<=bounds[3]):continue
        p=Point(float(x),float(z));nearest=None
        if tree is not None:
            if any(roads[int(i)][0].distance(p)<roads[int(i)][1]+.25 for i in tree.query(p.buffer(max_half+.25))):continue
            road=roads[int(tree.nearest(p))][0];nearest=(road.distance(p),road)
        dx,dz=0.,1.
        if nearest is not None:
            q=nearest[1].interpolate(nearest[1].project(p));dx,dz=q.x-x,q.y-z;length=math.hypot(dx,dz)
            if length>1e-6:dx/=length;dz/=length
        height=metres(tags.get('height'))
        height_source='mapped-height' if height is not None else 'assumed-7m'
        if height is None:height=7.
        if not math.isfinite(height) or not 2<=height<=18:height=7.;height_source='assumed-7m'
        y=float(elevation.sample([[x,z]])[0])
        if not math.isfinite(y):continue
        output.append(dict(id=identity,x=round(float(x),4),y=round(y,4),z=round(float(z),4),height=height,dx=float(dx),dz=float(dz),heightSource=height_source,positionSource='mapped-osm-node',lightSource='generic-warm-white-assumption'))
    return output
