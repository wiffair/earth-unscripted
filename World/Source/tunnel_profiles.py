"""Infer hidden tunnel floors from visible portal approaches, in local metres.

Surface LiDAR above a tunnel measures the hill, not the carriageway. Connected
non-tunnel source ways provide a short visible approach fit at each portal.
The interior interpolates those endpoint heights; clearance is a game envelope.
"""
import numpy as np
import road_layout
import source_topology


def plan(features):
    endpoints={}
    for feature in features:
        if feature['tunnel']:continue
        # Portals may join an interior original node of an unsplit surface
        # way. Endpoint-only indexing falsely labels those mouths as buried.
        for index in range(len(feature['xy'])):
            token=source_topology.sample_identity(feature,index)
            if isinstance(token,str) and token.startswith('osm:') or index in (0,len(feature['xy'])-1):
                endpoints.setdefault((feature['category'],token),[]).append((feature,index))
    for feature in features:
        if not feature['tunnel']:continue
        portals=[]
        surface_portals=[]
        for end in (0,-1):
            observations=[]
            key=(feature['category'],source_topology.original_identity(feature,end))
            outward=feature['originalXY'][end]-feature['originalXY'][1 if end==0 else -2]
            for neighbour,entry in endpoints.get(key,[]):
                distance=np.abs(neighbour['stations']-neighbour['stations'][entry])
                visible=(distance>=6)&(distance<=32)&((neighbour['xy']-feature['originalXY'][end])@outward>0)
                if visible.sum()<3:continue
                x=distance[visible];y=neighbour['raw'][visible]
                fit=np.polyfit(x,y,1);residual=abs(y-np.polyval(fit,x))
                keep=residual<=max(.3,float(np.median(residual))*2.5)
                if keep.sum()>=3:fit=np.polyfit(x[keep],y[keep],1)
                observations.append(float(fit[1]))
            surface_portals.append(bool(endpoints.get(key)))
            portals.append(float(np.median(observations)) if observations else feature.get('portalHeights',[float(feature['raw'][0]),float(feature['raw'][-1])])[0 if end==0 else 1])
        feature['surfacePortals']=surface_portals
        offset=.45 if feature['category']=='rail' else .06 if feature['category']=='path' else -.35 if feature['category']=='water' else .03
        # Interpolate at the position along the complete source tunnel. Core
        # clipping must not invent a portal on the hillside at the core edge.
        from shapely.geometry import LineString,Point
        complete=LineString(feature['originalXY'])
        fraction=feature['stations']/max(.001,feature['stations'][-1]) if feature['category']=='water' else np.array([complete.project(Point(point)) for point in feature['xy']])/max(.001,complete.length)
        feature['heights']=portals[0]*(1-fraction)+portals[1]*fraction+offset
        # layer indicates ordering, never metres. Explicit metric depth is usable;
        # ele needs datum conversion and is retained as evidence until verified.
        import road_layout
        depth=road_layout.metres(feature['tags'].get('depth'))
        feature['depthSource']='inferred portal profile'
        if depth and depth>0:
            from scipy.ndimage import gaussian_filter1d
            buried=gaussian_filter1d(feature['raw']-depth, max(1,25/max(.1,np.mean(np.diff(feature['stations'])))))
            feature['heights']=np.minimum(feature['heights'],buried)
            feature['depthSource']='mapped depth in metres; smoothed terrain-relative profile'
        feature['mappedElevation']=feature['tags'].get('ele','')


# The target roof allowance is generous; final acceptance retains at least a
# 0.10 m cover margin after profile anchoring/rounding between numeric cores.
ROOF_COVER_METRES=.35
MINIMUM_COVER_METRES=.10


class SurfacePortalConnections:
    """Short source-connected surface approaches beside an open tunnel mouth.

    An OSM approach can be split again before its first driveway junction.
    Only actual node paths within the existing mouth radius qualify; nearby
    unconnected roads and bridge decks cannot erase real roof constraints.
    """
    def __init__(self, roads, include_bridges=False):
        self.include_bridges=include_bridges
        self.graphs={}
        for road in roads:
            if road['tunnel'] or road['bridge'] and not include_bridges:continue
            floor=(road['category'],road['layer'],road['tags'].get('level','0'))
            graph=self.graphs.setdefault(floor,{})
            xy=road['originalXY']
            for index in range(1,len(xy)):
                a=source_topology.original_identity(road,index-1)
                b=source_topology.original_identity(road,index)
                length=float(np.linalg.norm(xy[index]-xy[index-1]))
                graph.setdefault(a,{})[b]=min(length,graph.get(a,{}).get(b,float('inf')))
                graph.setdefault(b,{})[a]=min(length,graph.get(b,{}).get(a,float('inf')))

    def mouths(self,lower,upper,radius):
        if lower['category']!='road' or upper['category']!='road' or upper['tunnel'] or upper['bridge'] and not self.include_bridges:return []
        import heapq
        graph=self.graphs.get((upper['category'],upper['layer'],upper['tags'].get('level','0')), {})
        targets={source_topology.original_identity(upper,i) for i in range(len(upper['originalXY']))}
        result=[]
        for end in (0,-1):
            node=source_topology.original_identity(lower,end)
            if node not in graph:continue
            queue=[(0.,node)];best={node:0.}
            while queue:
                distance,node=heapq.heappop(queue)
                if distance!=best[node]:continue
                if node in targets:
                    result.append(lower['originalXY'][end]);break
                for neighbour,length in graph.get(node,{}).items():
                    candidate=distance+length
                    if candidate<=radius and candidate<best.get(neighbour,float('inf')):
                        best[neighbour]=candidate;heapq.heappush(queue,(candidate,neighbour))
        return result


class TunnelPortalConnections:
    """Trace short, same-floor covered approaches to a real surface portal.

    A ramp can branch just inside a portal. Its already conformed junction
    mouth remains one pavement even when the surface continuation belongs to
    another source way. Only original source nodes connect the network.
    """
    def __init__(self, features):
        self.graphs={}
        for road in features:
            if road['category']!='road' or not road['tunnel']:continue
            key=(road['layer'],road['tags'].get('level','0'))
            graph=self.graphs.setdefault(key,{})
            for i in range(1,len(road['originalXY'])):
                a=source_topology.original_identity(road,i-1)
                b=source_topology.original_identity(road,i)
                if not all(isinstance(n,str) and n.startswith('osm:') for n in (a,b)):continue
                length=float(np.linalg.norm(road['originalXY'][i]-road['originalXY'][i-1]))
                graph.setdefault(a,{})[b]=min(length,graph.get(a,{}).get(b,float('inf')))
                graph.setdefault(b,{})[a]=min(length,graph.get(b,{}).get(a,float('inf')))

    def reaches_surface(self, lower, node, upper, radius):
        if upper['tunnel'] or upper['bridge'] or upper['category']!='road':return False
        if upper['tags'].get('level','0')!=lower['tags'].get('level','0'):return False
        import heapq
        graph=self.graphs.get((lower['layer'],lower['tags'].get('level','0')), {})
        targets={source_topology.original_identity(upper,i) for i in range(len(upper['originalXY']))}
        best={node:0.};queue=[(0.,node)]
        while queue:
            distance,current=heapq.heappop(queue)
            if distance!=best[current]:continue
            if current in targets:return True
            for neighbour,length in graph.get(current,{}).items():
                candidate=distance+length
                if candidate<=radius and candidate<best.get(neighbour,float('inf')):
                    best[neighbour]=candidate;heapq.heappush(queue,(candidate,neighbour))
        return False


def constraints(features):
    """Find covered widths from topology, never from a guessed floor height.

    A tunnel can initially inherit the surface road's LiDAR elevation. Using
    positive measured separation to select crossings would miss that exact
    failure. Explicit layers and shared source joins determine ordering instead.
    """
    cached=getattr(features,"_tunnel_cover_constraints",None)
    if cached is not None:return cached
    from shapely.geometry import Point
    result=[]
    # Numeric mouth conformance and roof classification must agree on the
    # same physical surface. A real source-node connection to a surface way
    # (including an interior node) cannot simultaneously be an overhead road
    # inside the exact mouth that the profile solver conforms to that way.
    # Reuse the actual owner-selected junctions; proximity alone adds nothing.
    from profile_safety import junction_connections
    surface_mouths={};surface_junctions={};covered_junctions={}
    for approach,owner,point,radius in junction_connections(features):
        index=int(np.argmin(np.linalg.norm(approach['xy']-point,axis=1)))
        token=source_topology.sample_identity(approach,index)
        if not isinstance(token,str) or not token.startswith('osm:'):continue
        if approach['tunnel'] and owner['tunnel']:
            for covered in (approach,owner):
                covered_junctions.setdefault(covered['id'],[]).append((token,point,radius))
        # A portal can also enter a shared bridge mouth whose layer tag
        # changes at the exact source node. Include its same-floor surface
        # peers, which the numeric solver already conforms to that mouth.
        for surface in (approach,owner):
            if not surface['tunnel']:
                surface_mouths.setdefault((surface['id'],token),[]).append((point,radius))
                surface_junctions.setdefault(surface['id'],[]).append((point,radius))
    rail_junctions=source_topology.UndergroundRailJunctions(features)
    # A surface footway beside a portal is often drawn across the entrance
    # without a shared node. Its padded ribbon must not become a second roof.
    # Rail bores retain terrain cover; actual footbridges have bridge constraints.
    roads=[feature for feature in features if feature['category'] in ('road','rail')]
    surface_connections=SurfacePortalConnections(roads)
    connected_surfaces=SurfacePortalConnections(roads,include_bridges=True)
    covered_connections=TunnelPortalConnections(roads)
    footprints={feature['id']:road_layout.paved_footprint(feature,.8) for feature in roads}
    # Adjacent equal-level tunnel bores have open portal mouths. The surface
    # continuation of one bore cannot act as a roof over the neighbouring bore
    # solely through widened, overlapping endpoint ribbons.
    portal_nodes={}
    for tunnel in roads:
        if not tunnel['tunnel']:continue
        for end in (0,-1):
            key=source_topology.original_identity(tunnel,end)
            direction=tunnel['originalXY'][1 if end==0 else -2]-tunnel['originalXY'][end]
            length=np.linalg.norm(direction)
            if length>.001:portal_nodes.setdefault(key,[]).append((tunnel,tunnel['originalXY'][end],direction/length))
    mouths={}
    for road in roads:
        if road['tunnel']:continue
        entries=[]
        for index in range(len(road['originalXY'])):entries.extend(portal_nodes.get(source_topology.original_identity(road,index),[]))
        mouths[road['id']]=entries
    for lower in features:
        if not lower['tunnel'] or lower['category']=='water':continue
        footprint=road_layout.paved_footprint(lower,.8)
        for upper in roads:
            if upper is lower:continue
            # Separate underground roads can cross too. Their explicit layer
            # ordering is as binding as the ordering of stacked bridge decks.
            if upper['tunnel'] and upper['layer']<=lower['layer']:continue
            if lower['tags'].get('tunnel')=='building_passage' and upper['layer']<=lower['layer']:
                # A courtyard passage lies under a building, not necessarily
                # under the adjacent same-floor parking aisle. Width overlap
                # alone does not establish an overhead road in this case.
                intersection=lower['line'].intersection(upper['line'])
                shared=source_topology.shared_coordinates(lower,upper)
                for coordinate in shared:
                    intersection=intersection.difference(Point(coordinate).buffer(max(road_layout.paved_width(lower),road_layout.paved_width(upper))*.5+2.3))
                if intersection.is_empty:continue
            # Indoor/interchange level tags distinguish a pedestrian floor
            # above lower roads but below the upper carriageway.
            lower_level=lower['tags'].get('level');upper_level=upper['tags'].get('level')
            if lower_level is not None and upper_level is not None:
                try:
                    if float(upper_level)<float(lower_level):continue
                except ValueError:
                    if upper['layer']<lower['layer']:continue
            elif 'layer' in lower['tags'] and 'layer' in upper['tags'] and upper['layer']<=lower['layer']:
                # Explicit equal layers can describe a driveway entering an
                # open-sided gallery. It is a same-floor connection, not an
                # overhead road demanding another complete tunnel envelope.
                continue
            elif upper['layer']<lower['layer']:continue
            overlap=footprint.intersection(footprints[upper['id']])
            if overlap.is_empty:continue
            shared=source_topology.shared_coordinates(lower,upper)
            join_radius=max(road_layout.paved_width(lower),road_layout.paved_width(upper))*.5+2.3
            for coordinate in shared:overlap=overlap.difference(Point(coordinate).buffer(join_radius))
            # At an exposed railway portal, a neighbouring ground-road edge
            # can barely touch the first tunnel sample without crossing the
            # railway at all. The relative tunnel layer starts here; it does
            # not put that adjacent road above the exposed rail bridge. Keep
            # every actual centreline crossing and all explicit upper bridges.
            if lower['category']=='rail' and not upper['bridge'] and not upper['tunnel']:
                actual_crossing=lower['line'].intersection(upper['line'])
                for end,exposed in zip((0,-1),lower.get('surfacePortals',[False,False])):
                    mouth=Point(lower['originalXY'][end]).buffer(join_radius)
                    if exposed and actual_crossing.intersection(mouth).is_empty:
                        overlap=overlap.difference(mouth)
            portal_mouths=[mouth for end in (0,-1) for mouth in surface_mouths.get((upper['id'],source_topology.original_identity(lower,end)),[])]
            for coordinate,radius in surface_junctions.get(upper['id'],[]):
                # A source way can split again a few metres outside the portal,
                # including on an exposed bridge approach. Only an actual
                # same-floor source-node path to this conformed junction counts;
                # an unrelated nearby bridge cannot create an opening.
                portals=connected_surfaces.mouths(lower,upper,radius)
                if any(np.linalg.norm(portal-coordinate)<=radius for portal in portals):portal_mouths.append((coordinate,radius))
            for coordinate,radius in portal_mouths:overlap=overlap.difference(Point(coordinate).buffer(radius))
            for node,coordinate,radius in covered_junctions.get(lower['id'],[]):
                if covered_connections.reaches_surface(lower,node,upper,radius):
                    overlap=overlap.difference(Point(coordinate).buffer(radius))
            for coordinate in surface_connections.mouths(lower,upper,join_radius):
                overlap=overlap.difference(Point(coordinate).buffer(join_radius))
            if overlap.is_empty:continue
            if not upper['tunnel'] and not upper['bridge']:
                for neighbour,portal,direction in mouths.get(upper['id'],[]):
                    if neighbour is lower:continue
                    same_layer=neighbour['layer']==lower['layer']
                    # At stacked tunnel mouths an untagged exposed exit still
                    # continues its actual source-connected bore. Default layer0
                    # cannot put a lower-bore exit above the upper bore. Apply
                    # this ordering only to the existing finite parallel mouth;
                    # explicit exit layer/floor tags and remote crossings keep
                    # their original roof classification and full envelope.
                    lower_bore_exit=(neighbour['layer']<lower['layer'] and
                        'layer' in neighbour['tags'] and 'layer' in lower['tags'] and
                        'layer' not in upper['tags'] and 'level' not in upper['tags'])
                    if not (same_layer or lower_bore_exit):continue
                    if neighbour['tags'].get('level','0')!=lower['tags'].get('level','0'):continue
                    end=min((0,-1),key=lambda index:np.linalg.norm(lower['originalXY'][index]-portal))
                    if np.linalg.norm(lower['originalXY'][end]-portal)>max(road_layout.paved_width(upper),road_layout.paved_width(lower),road_layout.paved_width(neighbour))+2.3:continue
                    tangent=lower['originalXY'][1 if end==0 else -2]-lower['originalXY'][end]
                    length=np.linalg.norm(tangent)
                    if length>.001 and abs(np.dot(tangent/length,direction))>np.cos(np.radians(35)):
                        overlap=overlap.difference(Point(portal).buffer(join_radius))
            if overlap.is_empty:continue
            # A same-level entrance beside a road is not an underpass merely
            # because its inferred width/padding touches that road's edge.
            # Retain all explicitly ordered decks/levels. For otherwise unknown
            # ordering require the tunnel centreline to lie under real pavement,
            # outside genuine shared-node portal mouths.
            # A layer orders actual crossings; it does not turn the gap
            # between nearby padded road ribbons into an overhead road.
            explicit_order=upper['bridge']
            if lower_level is not None and upper_level is not None:
                try:explicit_order=explicit_order or float(upper_level)>float(lower_level)
                except ValueError:pass
            # Ballast skirts on adjacent tracks overlap at a change of layer
            # tag. They do not form a roof over the neighbouring track centre.
            # Stacked/coincident bores and actual crossings retain full widths.
            if not explicit_order or lower['category']=='rail' and upper['category']=='rail':
                covered=lower['line'].intersection(road_layout.paved_footprint(upper))
                for coordinate in shared:covered=covered.difference(Point(coordinate).buffer(join_radius))
                for coordinate,radius in portal_mouths:
                    covered=covered.difference(Point(coordinate).buffer(radius))
                if covered.is_empty:continue
                # Eligibility is local. A real crossing farther along a pair
                # of ways must not turn their entire, almost parallel padded
                # ribbon overlap into a roof. Retain the full lower width
                # around the part of its centreline actually beneath pavement.
                # Explicit upper bridges/ordered floors keep the complete
                # overlap; coincident/stacked bores remain covered throughout.
                overlap=overlap.intersection(covered.buffer(road_layout.paved_width(lower)*.5+.8))
                if overlap.is_empty:continue
            polygons=[overlap] if overlap.geom_type=='Polygon' else [p for p in getattr(overlap,'geoms',[]) if p.geom_type=='Polygon']
            polygons=[polygon for polygon in polygons if not rail_junctions.same_floor_patch(upper,lower,polygon)]
            if not polygons:continue
            from shapely.ops import unary_union
            overlap=unary_union(polygons)
            samples=[]
            for polygon in polygons:samples.extend(Point(p) for p in polygon.exterior.coords)
            west,south,east,north=overlap.bounds
            for x in np.arange(west,east+1,1):
                for z in np.arange(south,north+1,1):
                    point=Point(x,z)
                    if overlap.covers(point):samples.append(point)
            if lower['category']=='rail' and upper['category']=='rail':
                # A real local track connection may change layer/level tags at
                # an OSM-way boundary. Its padded throat is not an overhead
                # bore; retain roof clearance at remote, unconnected crossings.
                required_separation=lower['tunnelClearance']+ROOF_COVER_METRES+.02
                # Match both grade and gentle vertical-curve limits; a short
                # connected transition cannot simultaneously be a full roof.
                minimum_separation_path=max(required_separation/.04,np.sqrt(4*required_separation/.0005))
                samples=[point for point in samples
                    if upper['line'].distance(lower['line'].interpolate(lower['line'].project(point)))<=upper['width']*.5
                    and lower['line'].distance(upper['line'].interpolate(upper['line'].project(point)))<=lower['width']*.5
                    and not rail_junctions.connected_at(upper,lower,point,minimum_separation_path)]
            if shared and lower['category']=='road' and upper['category']=='road' and upper['tunnel'] and lower.get('originalNodeIds') and upper.get('originalNodeIds'):
                # A covered street can join a descending garage ramp despite a
                # change of drawing layer. Their padded throat is one connected
                # road, not a full-height roof immediately beyond the OSM node.
                # Bound the exception by distance ALONG both complete ways: a
                # later crossing in a loop still needs its clearance envelope.
                from profile_safety import curvature_limit
                from shapely.geometry import LineString
                upper_line=LineString(upper['originalXY']);lower_line=LineString(lower['originalXY'])
                joins=[(upper_line.project(Point(p)),lower_line.project(Point(p))) for p in shared]
                required=lower['tunnelClearance']+ROOF_COVER_METRES+.02
                transition=max(required/.25,np.sqrt(4*required/min(curvature_limit(upper),curvature_limit(lower))))
                samples=[point for point in samples if min(abs(upper_line.project(point)-a)+abs(lower_line.project(point)-b) for a,b in joins)>=transition]
            if samples:
                result.append(dict(lower=lower,upper=upper,lowerStations=np.array([lower['line'].project(p) for p in samples]),upperStations=np.array([upper['line'].project(p) for p in samples])))
    if hasattr(features,"__dict__"):features._tunnel_cover_constraints=result
    return result


def constraint_stations(cover):
    """Exact extrema for the existing sampled, piecewise-linear gap model.

    Within each pair of source segments, gap is affine in the two stations.
    Interior samples cannot be stricter than the convex-hull vertices. Final
    clearance validation still uses every original sample independently.
    """
    cached=cover.get('_constraintStations')
    if cached is not None:return cached
    from convex_extrema import hull_vertex_indices
    lower,upper=cover['lowerStations'],cover['upperStations']
    a=np.clip(np.searchsorted(cover['lower']['stations'],lower,side='left')-1,0,len(cover['lower']['stations'])-2)
    b=np.clip(np.searchsorted(cover['upper']['stations'],upper,side='left')-1,0,len(cover['upper']['stations'])-2)
    groups={}
    for i,key in enumerate(zip(a,b)):groups.setdefault(key,[]).append(i)
    retained=[]
    for indices in groups.values():
        pairs=np.c_[lower[indices],upper[indices]]
        unique=np.unique(pairs,axis=0,return_index=True)[1];pairs=pairs[unique]
        chosen=hull_vertex_indices(pairs) if len(pairs)>2 else range(len(pairs))
        retained.extend(indices[int(unique[index])] for index in chosen)
    retained=np.asarray(sorted(retained),dtype=int)
    result=upper[retained],lower[retained];cover['_constraintStations']=result
    return result


def minimum_gap(constraint):
    lower,upper=constraint['lower'],constraint['upper']
    return float(np.min(np.interp(constraint['upperStations'],upper['stations'],upper['heights'])-np.interp(constraint['lowerStations'],lower['stations'],lower['heights'])))


def fit_cover(features,crossings):
    """Lower hidden floors and connected approaches beneath crossing roads."""
    import gradient_planning
    deficits={}
    for crossing in crossings:
        lower=crossing['lower'];deficit=lower['tunnelClearance']+ROOF_COVER_METRES-minimum_gap(crossing)
        deficits[lower['id']]=max(deficits.get(lower['id'],0),deficit)
    changed=False
    for feature in features:
        deficit=deficits.get(feature['id'],0)
        if deficit>.005:
            gradient_planning.lift_with_approaches(feature,-deficit-.03,features);changed=True
    return changed


def cover_report(features,crossings=None):
    if crossings is None:crossings=constraints(features)
    result=[]
    for crossing in crossings:
        lower,upper=crossing['lower'],crossing['upper'];gap=minimum_gap(crossing)
        result.append(dict(lower=lower['id'],upper=upper['id'],minimumAcrossWidths=gap,clearance=lower['tunnelClearance'],roofCover=gap-lower['tunnelClearance'],passes=gap>=lower['tunnelClearance']+MINIMUM_COVER_METRES))
    return result
