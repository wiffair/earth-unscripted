"""Local source-connected pavement mouths at exposed bridge approaches.

The numeric junction conformance graph is the authority. Merely adjacent roads
cannot make an opening, and a later disconnected crossing remains a clearance.
"""
import heapq
import numpy as np
import source_topology
import road_layout
from shapely.geometry import Point


def shared_width_mouths(upper,lower,crossing):
    """Width/angle extent of a genuine shared-source fork or merge.

    A shallow merge can overlap for many metres beyond its shared node. A
    fixed small join circle misclassifies that same continuous pavement as an
    underpass. The half-width intersection length follows the crossing angle;
    independent nodes and later crossings outside that mouth retain clearance.
    """
    if upper['category']!=lower['category'] or upper['category'] not in ('road','path','rail'):return []
    if not upper.get('originalNodeIds') or not lower.get('originalNodeIds'):return []
    if upper['tags'].get('level','0')!=lower['tags'].get('level','0'):return []
    tangents=[];stations=[]
    for feature in (upper,lower):
        line=feature['line'];at=line.project(crossing);stations.append(at)
        a=np.array(line.interpolate(max(0,at-1.)).coords[0]);b=np.array(line.interpolate(min(line.length,at+1.)).coords[0])
        tangent=b-a;length=np.linalg.norm(tangent)
        if length<1e-8:return []
        tangents.append(tangent/length)
    sine=abs(tangents[0][0]*tangents[1][1]-tangents[0][1]*tangents[1][0])
    half_width_sum=(road_layout.paved_width(upper)+road_layout.paved_width(lower))*.5
    radius=max(max(road_layout.paved_width(upper),road_layout.paved_width(lower))*.5+1.5,
               min(80.,half_width_sum/max(.001,sine)+1.5))
    result=[]
    for coordinate in source_topology.shared_coordinates(upper,lower):
        point=Point(coordinate)
        distances=[abs(feature['line'].project(point)-at) for feature,at in zip((upper,lower),stations)]
        if max(distances)<=radius:result.append((coordinate,radius))
    return result


class BridgeApproachMouths:
    def __init__(self,features,connections):
        self.by_node={};self.edges={};self.cache={}
        self.path_uses={};self.path_graphs={}
        # A footbridge landing may have a tiny, separately mapped connector.
        # Follow original source nodes on the same walking floor only. This
        # does not turn nearby paths or a later underpass into a landing.
        for path in features:
            if path['category']!='path' or path['bridge'] or path['tunnel']:continue
            floor=path['tags'].get('level','0')
            graph=self.path_graphs.setdefault(floor,{})
            for index in range(len(path['originalXY'])):
                token=source_topology.original_identity(path,index)
                if not isinstance(token,str) or not token.startswith('osm:'):continue
                self.path_uses.setdefault((floor,token),set()).add(path['id'])
                if not index:continue
                previous=source_topology.original_identity(path,index-1)
                length=float(np.linalg.norm(path['originalXY'][index]-path['originalXY'][index-1]))
                if not isinstance(previous,str) or not previous.startswith('osm:') or length>4.:continue
                graph.setdefault(token,{})[previous]=min(length,graph.get(token,{}).get(previous,float('inf')))
                graph.setdefault(previous,{})[token]=min(length,graph.get(previous,{}).get(token,float('inf')))
        roads={f['id']:f for f in features if f['category']=='road' and not f['bridge'] and not f['tunnel']}
        for road in roads.values():
            for index in range(len(road['originalXY'])):
                token=source_topology.original_identity(road,index)
                if isinstance(token,str) and token.startswith('osm:'):self.by_node.setdefault(token,set()).add(road['id'])
        for approach,owner,point,radius in connections:
            if approach['id'] not in roads or owner['id'] not in roads:continue
            for a,b in ((approach,owner),(owner,approach)):
                self.edges.setdefault(a['id'],[]).append((b['id'],point,radius))

    def windows(self,bridge,road):
        key=bridge['id'],road['id']
        if key in self.cache:return self.cache[key]
        result=[]
        if bridge['category']=='road' and road['category']=='road' and not road['bridge'] and not road['tunnel']:
            for end in (0,-1):
                token=source_topology.original_identity(bridge,end)
                endpoint=bridge['originalXY'][end]
                seen=set(self.by_node.get(token,()));pending=list(seen);radii=[]
                while pending:
                    at=pending.pop()
                    for other,point,radius in self.edges.get(at,[]):
                        if np.linalg.norm(point-endpoint)>radius:continue
                        radii.append(radius)
                        if other not in seen:seen.add(other);pending.append(other)
                # No extra opening without an actual conformed junction.
                if radii and road['id'] in seen:result.append((endpoint,max(radii)))
        if bridge['category']=='path' and road['category']=='path' and not road['bridge'] and not road['tunnel']:
            floor=bridge['tags'].get('level','0')
            if floor==road['tags'].get('level','0'):
                radius=max(road_layout.paved_width(bridge),road_layout.paved_width(road))*.5+1.5
                limit=min(4.,radius);graph=self.path_graphs.get(floor,{})
                for end in (0,-1):
                    token=source_topology.original_identity(bridge,end)
                    if not isinstance(token,str) or not token.startswith('osm:'):continue
                    pending=[(0.,token)];best={token:0.}
                    while pending:
                        distance,node=heapq.heappop(pending)
                        if distance!=best[node]:continue
                        if road['id'] in self.path_uses.get((floor,node),()):
                            result.append((bridge['originalXY'][end],radius+distance));break
                        for other,length in graph.get(node,{}).items():
                            total=distance+length
                            if total<=limit and total<best.get(other,float('inf')):
                                best[other]=total;heapq.heappush(pending,(total,other))
        self.cache[key]=result
        return result
