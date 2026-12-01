"""Finite source-connected paving ownership at exposed road tunnel mouths.

Drawing layers can change at a real portal or a short approach fragment.
Only an actual source-node path, matching floor and forward pavement overlap
establish its owner.
The local overlap determines the mouth extent, never a remote returning bore.
This is inferred game geometry, not measured deck or ceiling elevation.
"""
import numpy as np
from shapely.geometry import Point
import road_layout
import source_topology

RECIPE='source-connected-finite-surface-portal-v2'
MAX_SOURCE_APPROACH_METRES=8.


def source_candidates(surfaces,graphs,token,floor):
    """Trace only short, real surface-road edges; layer is not metric depth."""
    import heapq
    graph=graphs.get(floor,{})
    best={token:0.};paths={token:([token],[])};queue=[(0.,token)];result={}
    while queue:
        distance,node=heapq.heappop(queue)
        if distance!=best[node]:continue
        path,ways=paths[node]
        for road in surfaces.get(node,[]):
            if road['tags'].get('level','0')==floor and road['id'] not in result:
                result[road['id']]=(road,path,ways,distance)
        for neighbour,(length,source) in graph.get(node,{}).items():
            candidate=distance+length
            if candidate<=MAX_SOURCE_APPROACH_METRES and candidate<best.get(neighbour,float('inf')):
                best[neighbour]=candidate;paths[neighbour]=(path+[neighbour],ways+[source]);heapq.heappush(queue,(candidate,neighbour))
    return result.values()


def connect(features,connections):
    import profile_safety as safety
    surfaces={};footprints={};graphs={}
    for road in features:
        if road['category']!='road' or road['tunnel'] or road['bridge']:continue
        graph=graphs.setdefault(road['tags'].get('level','0'),{})
        for index in range(len(road['originalXY'])):
            token=source_topology.original_identity(road,index)
            if isinstance(token,str) and token.startswith('osm:'):
                surfaces.setdefault(token,[]).append(road)
                if index:
                    previous=source_topology.original_identity(road,index-1)
                    if not isinstance(previous,str) or not previous.startswith('osm:'):continue
                    length=float(np.linalg.norm(road['originalXY'][index]-road['originalXY'][index-1]))
                    if length<=0:continue
                    for a,b in [(previous,token),(token,previous)]:
                        edge=(length,str(road['sourceId']))
                        if edge<graph.setdefault(a,{}).get(b,(float('inf'),'')):graph[a][b]=edge
    def pavement(feature):
        if feature['id'] not in footprints:footprints[feature['id']]=road_layout.paved_footprint(feature)
        return footprints[feature['id']]
    for lower in features:
        if lower['category']!='road' or not lower['tunnel'] or lower['bridge']:continue
        for end in (0,-1):
            if not lower.get('surfacePortals',[False,False])[0 if end==0 else 1]:continue
            token=source_topology.original_identity(lower,end);point=lower['originalXY'][end]
            candidates=[]
            floor=lower['tags'].get('level','0')
            for upper,path,ways,source_distance in source_candidates(surfaces,graphs,token,floor):
                if upper['layer']==lower['layer']:continue
                if upper['tags'].get('level','0')!=lower['tags'].get('level','0'):continue
                maximum=min(80.,max(24.,upper['width']+lower['width']+4.))
                owner=safety.FiniteJunctionOwner(upper,point,maximum)
                station=lower['line'].project(Point(point));direction=1 if end==0 else -1
                probes=[lower['line'].interpolate(station+direction*distance) for distance in (.5,1.,2.,3.,5.)
                        if 0<=station+direction*distance<=lower['line'].length]
                overlap=sum(owner.contains_projection(np.asarray(probe.coords[0])) and pavement(upper).covers(probe) for probe in probes)
                if not overlap:continue
                common=pavement(upper).intersection(pavement(lower))
                polygons=[common] if common.geom_type=='Polygon' else [g for g in getattr(common,'geoms',[]) if g.geom_type=='Polygon']
                local=[polygon for polygon in polygons if polygon.distance(Point(point))<.01]
                if not local:continue
                extent=max(float(np.linalg.norm(np.asarray(vertex)-point)) for polygon in local for vertex in polygon.exterior.coords)
                radius=min(maximum,max((upper['width']+lower['width'])*.5+1.5,extent+1.5))
                candidates.append((-overlap,safety.surface_priority(upper),source_distance,upper,radius,path,ways))
            if not candidates:continue
            _,_,source_distance,upper,radius,path,ways=min(candidates,key=lambda row:row[:3])
            # One actual surface authority at this portal, with the same
            # immutable source-station bounds consumed by native geometry.
            connections=[row for row in connections if not (row[0] is lower and np.linalg.norm(row[2]-point)<.001)]
            lower['junctions']=[join for join in lower['junctions'] if np.linalg.norm([join['x']-point[0],join['z']-point[1]])>=.001]
            index=int(np.argmin(np.linalg.norm(lower['xy']-point,axis=1)))
            low,high=safety.junction_station_window(lower,index,radius)
            lower['junctions'].append(dict(ownerId=upper['id'],x=float(point[0]),z=float(point[1]),radius=radius,
                stationBounded=True,stationMin=low,stationMax=high,surfacePortal=True,
                portalSourceNode=token,portalSourcePath=path,portalSourceWays=ways,
                portalSourceDistanceMetres=source_distance,portalRecipe=RECIPE))
            connections.append((lower,upper,point,radius))
    return connections
