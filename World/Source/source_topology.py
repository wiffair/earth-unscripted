"""Preserve OSM node identity alongside resampled local-metre profiles.

Two roads at different levels may have equal horizontal coordinates. Only a
shared OSM node establishes a source junction. Interpolated samples belong to
their own source way; they cannot create junctions with a different way.
"""


def point_identities(source_way,original_xy,original_nodes,sampled_xy):
    """Return one stable string per sample, without merging coincident nodes."""
    original={}
    if len(original_xy)==len(original_nodes):
        for point,node in zip(original_xy,original_nodes):
            key=tuple(round(float(value),3) for value in point)
            original.setdefault(key,set()).add(str(node))
    result=[]
    for point in sampled_xy:
        key=tuple(round(float(value),3) for value in point)
        candidates=original.get(key,set())
        if len(candidates)==1:
            result.append('osm:'+next(iter(candidates)))
        else:
            result.append(f'sample:{source_way}:{key[0]:.3f}:{key[1]:.3f}')
    return result


def sample_identity(feature,index):
    """Identify a resampled vertex; retain compatibility with older fixtures."""
    identities=feature.get('sourceNodeIds')
    if identities is not None:return identities[index]
    return tuple(round(float(value),3) for value in feature['xy'][index])


def original_identity(feature,index):
    """Identify a complete source-way vertex, including an out-of-core portal."""
    identities=feature.get('originalNodeIds')
    if identities is not None:return 'osm:'+str(identities[index])
    return tuple(round(float(value),3) for value in feature['originalXY'][index])


def shared_coordinates(first,second):
    """Return only genuinely shared original source-node coordinates."""
    coordinates={original_identity(first,index):point for index,point in enumerate(first['originalXY'])}
    return [coordinates[identity] for index in range(len(second['originalXY'])) if (identity:=original_identity(second,index)) in coordinates]


class RailProfileNodes:
    """Separate a shared raw vertex only when mapped rail floors conflict.

    A common OSM node is normally a connection, including ramp/portal and
    drawing-layer transitions. Explicitly different railway floors cannot
    share one height variable without evidence of a surface continuation.
    A named, straight, same-gauge surface track may change floor labels at
    its shared end node; this does not alias either way's other vertices.
    An unlabelled approach can bind to a uniquely
    corroborated incident floor on its explicit drawing layer, with matching
    rail type, gauge and structure state. Layer selects topology here; it is
    never converted into metric height. Keep raw identities and tags intact.
    """
    def __init__(self,features):
        from vertical_connections import levels
        self.floors={};self.by_feature={};self.ports={};self.bindings={}
        for feature in features:
            if feature.get('category')!='rail':continue
            parsed=levels(feature.get('tags',{}).get('level'))
            floor=next(iter(parsed)) if len(parsed)==1 else None
            self.by_feature[feature['id']]=floor
            for index in range(len(feature['xy'])):
                token=sample_identity(feature,index)
                if isinstance(token,str) and token.startswith('osm:'):
                    self.ports.setdefault(token,{})[feature['id']]=feature
                    if floor is not None:self.floors.setdefault(token,set()).add(floor)
        self.transitions={}
        for token,ports in self.ports.items():
            if len(self.floors.get(token,()))<2:continue
            pairs=[]
            for first in ports.values():
                for second in ports.values():
                    if str(first['id'])>=str(second['id']):continue
                    a=self.by_feature[first['id']];b=self.by_feature[second['id']]
                    if a is None or b is None or a==b:continue
                    if self.surface_continuation(first,second,token):pairs.append((first,second))
            # A single evidenced continuation can explain a floor-label
            # transition. More complicated multi-floor junctions stay strict.
            if len(pairs)==1:
                first,second=pairs[0]
                floors={self.by_feature[f['id']] for f in (first,second)}
                if floors==self.floors[token]:
                    self.transitions[token]=(tuple(sorted(floors)),first,second)

    @staticmethod
    def surface_continuation(first,second,token):
        """Two ends of the same named surface track, never stacked platforms.

        Original node identity, matching explicit track reference/gauge and
        opposing end tangents establish a local continuation. A floor label
        transition is not converted to metres or applied elsewhere on a way.
        """
        import math
        if any(f.get('tunnel') or f.get('bridge') for f in (first,second)):return False
        tags=first.get('tags',{});other=second.get('tags',{})
        if not tags.get('ref') or not tags.get('gauge'):return False
        if first.get('kind')!=second.get('kind') or any(tags.get(k)!=other.get(k) for k in ('ref','gauge')):return False
        vectors=[];positions=[]
        for feature in (first,second):
            xy=feature.get('originalXY');nodes=feature.get('originalNodeIds')
            if xy is None or nodes is None or len(xy)!=len(nodes) or len(nodes)<2:return False
            matches=[i for i in (0,len(nodes)-1) if original_identity(feature,i)==token]
            if len(matches)!=1:return False
            i=matches[0];j=1 if i==0 else i-1
            positions.append(xy[i])
            dx=float(xy[j][0]-xy[i][0]);dz=float(xy[j][1]-xy[i][1]);length=math.hypot(dx,dz)
            if not math.isfinite(length) or length<.01:return False
            vectors.append((dx/length,dz/length))
        if math.hypot(*(float(a-b)for a,b in zip(*positions)))>.01:return False
        return sum(a*b for a,b in zip(*vectors))<=-math.cos(math.radians(15.))

    @staticmethod
    def approach_key(feature):
        import math
        tags=feature.get('tags',{})
        # An omitted layer is not independent evidence for a default floor.
        try:layer=float(tags['layer'])
        except (KeyError,ValueError,TypeError):return None
        if not math.isfinite(layer):return None
        return (feature.get('kind'),tags.get('gauge',''),layer,
                bool(feature.get('tunnel')),bool(feature.get('bridge')))

    def identity(self,feature,index):
        token=sample_identity(feature,index)
        if feature.get('category')!='rail' or len(self.floors.get(token,()))<2:return token
        floor=self.by_feature[feature['id']]
        transition=self.transitions.get(token)
        if transition is not None:
            floors,first,second=transition
            tags=feature.get('tags',{})
            compatible=(not feature.get('tunnel') and not feature.get('bridge') and
                        feature.get('kind')==first.get('kind') and tags.get('gauge')==first['tags']['gauge'])
            crossover=(floor is None and not tags.get('level') and not feature.get('tunnel') and
                       not feature.get('bridge') and tags.get('service')=='crossover' and
                       'layer' not in tags and compatible)
            if (floor in floors and compatible) or crossover:
                self.bindings[(str(feature['id']),token)]=dict(way=str(feature['id']),node=token,
                    mappedFloors=list(floors),evidenceWays=sorted([str(first['id']),str(second['id'])]),
                    quality='Local original-node surface track continuation across floor labels; not measured elevation')
                return token,'mapped-rail-surface-transition',floors
        if floor is None:
            from vertical_connections import levels
            key=self.approach_key(feature)
            if key is not None and not levels(feature.get('tags',{}).get('level')):
                matches=[other for other in self.ports.get(token,{}).values()
                         if self.approach_key(other)==key and self.by_feature[other['id']] is not None]
                floors={self.by_feature[other['id']] for other in matches}
                if len(floors)==1:
                    floor=next(iter(floors))
                    self.bindings[(str(feature['id']),token)]=dict(way=str(feature['id']),node=token,floor=floor,
                        evidenceWays=sorted(str(other['id']) for other in matches),
                        quality='Incident explicit floor on matching mapped rail layer/type/gauge/structure; topology only, not measured elevation')
            if floor is None:raise ValueError('Ambiguous railway approach floor at source node '+str(token))
        return token, 'mapped-rail-floor', floor


class RoadNode(tuple):
    """A two-coordinate graph key whose equality also requires source identity.

    Keeping two numeric coordinates preserves distance/vector operations in
    routing and forecasting. Hash/equality/order include the separate token so
    a coincident upper deck cannot overwrite a lower road's graph vertex.
    """
    def __new__(cls,x,z,identity):
        value=super().__new__(cls,(x,z))
        value.identity=identity
        return value

    def __hash__(self):
        return hash((tuple(self),self.identity))

    def __eq__(self,other):
        return isinstance(other,RoadNode) and tuple.__eq__(self,other) and self.identity==other.identity

    def __ne__(self,other):
        return not self.__eq__(other)

    def __lt__(self,other):
        return (tuple(self),self.identity)<(tuple(other),getattr(other,'identity','legacy'))

class UndergroundRailJunctions:
    """Recognise local, explicitly same-floor track connections despite layer changes.

    Layer is relative drawing order, not a physical floor/depth. Shared OSM
    rail nodes/crossovers on one explicit level can therefore cross a layer
    boundary without becoming an overpass. Only short actual network paths
    qualify; a distant loop connection cannot suppress a real tunnel crossing.
    """
    MAXIMUM_PATH_METRES = 120.
    MAXIMUM_PATCH_METRES = 30.

    @staticmethod
    def floor_key(feature):
        import math
        if feature.get('category')!='rail' or not feature.get('tunnel'):return None
        tags=feature.get('tags',{})
        try:level=float(tags.get('level',''))
        except (ValueError,TypeError):
            # Without an explicit floor, equal mapped drawing layers are a
            # candidate for adjacent tracks. A real centreline crossing still
            # needs a short connected rail path before it can be a junction.
            floor=('layer',feature.get('layer',-1))
        else:
            if not math.isfinite(level):return None
            floor=('level',level)
        return feature.get('kind'),tags.get('gauge',''),floor

    def __init__(self,features):
        import numpy as np
        self.graphs={};self.ways={}
        # Roof classification must use the SAME floor ports as the height
        # solver. An omitted gauge is not an overhead deck: a real turnout
        # still connects to its line at the shared source node. Conversely,
        # explicitly different floors at that node remain separate ports.
        # Use complete original nodes for this bounded source-path graph,
        # including joins outside a clipped/resampled core.
        originals=[]
        for feature in features:
            nodes=feature.get('originalNodeIds');xy=feature.get('originalXY')
            if self.floor_key(feature) is None or nodes is None or len(nodes)!=len(xy):continue
            originals.append(dict(feature,xy=xy,sourceNodeIds=['osm:'+str(node) for node in nodes]))
        ports=RailProfileNodes(originals)
        for feature in originals:
            key=(feature.get('kind'),);xy=feature['originalXY']
            stations=np.r_[0.,np.cumsum(np.linalg.norm(np.diff(xy,axis=0),axis=1))]
            # Uniform string keys also keep equal-distance heap entries
            # ordered when explicit floor ports use tuple identities.
            nodes=[repr(ports.identity(feature,i)) for i in range(len(xy))]
            self.ways[feature['id']]=(key,nodes,xy,stations)
            graph=self.graphs.setdefault(key,{})
            for i in range(1,len(nodes)):
                length=float(stations[i]-stations[i-1])
                if length<=0:continue
                graph.setdefault(nodes[i-1],{})[nodes[i]]=min(length,graph.get(nodes[i-1],{}).get(nodes[i],float('inf')))
                graph.setdefault(nodes[i],{})[nodes[i-1]]=min(length,graph.get(nodes[i],{}).get(nodes[i-1],float('inf')))

    def connected_at(self,first,second,point,maximum_path=None):
        import heapq
        from shapely.geometry import LineString
        a=self.ways.get(first['id']);b=self.ways.get(second['id'])
        if a is None or b is None or a[0]!=b[0]:return False
        limit=self.MAXIMUM_PATH_METRES if maximum_path is None else maximum_path;graph=self.graphs[a[0]]
        aline,bline=LineString(a[2]),LineString(b[2])
        if aline.distance(point)>first.get('width',4.2)*.5+1 or bline.distance(point)>second.get('width',4.2)*.5+1:return False
        at=aline.project(point);bt=bline.project(point)
        targets={node:abs(float(station)-bt) for node,station in zip(b[1],b[3]) if abs(station-bt)<=limit}
        if not targets:return False
        best={};queue=[]
        for node,station in zip(a[1],a[3]):
            distance=abs(float(station)-at)
            if distance<=limit and distance<best.get(node,float('inf')):best[node]=distance;heapq.heappush(queue,(distance,node))
        while queue:
            distance,node=heapq.heappop(queue)
            if distance!=best[node]:continue
            if distance+targets.get(node,float('inf'))<=limit:return True
            for next_node,length in graph.get(node,{}).items():
                candidate=distance+length
                if candidate<=limit and candidate<best.get(next_node,float('inf')):best[next_node]=candidate;heapq.heappush(queue,(candidate,next_node))
        return False

    def same_floor_patch(self,first,second,polygon):
        import math
        from shapely.geometry import Point
        if self.floor_key(first) is None or self.floor_key(second) is None:return False
        # On one explicit floor, neighbouring trackbeds can overlap through
        # width/safety padding. That is not a roof: retain vertical clearance
        # only for an actual centreline crossing/coincident track component.
        crossing=first['line'].intersection(second['line'])
        if self.floor_key(first)==self.floor_key(second) and (crossing.is_empty or not polygon.intersects(crossing)):return True
        west,south,east,north=polygon.bounds
        if math.hypot(east-west,north-south)>self.MAXIMUM_PATCH_METRES:return False
        # A whole small overlap must be within a real local rail connection.
        # Large/remote overlap components retain the full clearance envelope.
        return all(self.connected_at(first,second,Point(p)) for p in polygon.exterior.coords)
