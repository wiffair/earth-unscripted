"""Final physically plausible road grades and terrain-constrained waterways.

Coordinates/stations/heights are metres. The road fit minimizes weighted
absolute changes to inferred elevations while enforcing shared source nodes,
class-specific grades, and the existing full-width bridge constraints. Water
has no vehicle clearance requirement and never lifts a road.
"""
import numpy as np
from scipy.ndimage import minimum_filter1d, gaussian_filter1d
from scipy.optimize import linprog
from scipy.sparse import coo_matrix
from shapely.geometry import Point, LineString
import road_layout
import source_topology
import tunnel_profiles


class ProfileFitInfeasible(ValueError):
    """The exact physical constraints have no common solution."""


# These are surface ownership rules, not traffic right of way. A ring owns its
# mouths; other ties are stable across tile order and source-way enumeration.
ROAD_PRIORITY = dict(motorway=0, trunk=1, primary=2, secondary=3, tertiary=4,
                     unclassified=5, residential=6, living_street=7, service=8, track=9)
JUNCTION_HEIGHT_TOLERANCE_METRES = .015
JUNCTION_BLEND_METRES = 8.


class FiniteJunctionOwner:
    """The native junction query's local, finite paved centre segments.

    Open source ends have flat caps. Choosing the next interior segment after
    rejecting a nearest end cap creates a fictitious round extension instead.
    Select the closest local segment first, then check its original end cap.
    No grade, curvature, clearance, source node or floor rule changes here.
    """
    def __init__(self, owner, junction, radius):
        points=owner['xy']
        if owner.get('laneSections'):
            source=owner['sourceStations'];low,high=float(source[0]),float(source[-1])
            knots=np.unique(np.r_[source,[s['station'] for s in owner['laneSections'] if low<s['station']<high]])
            knots=knots[np.r_[True,np.diff(knots)>1.e-6]]
            local=np.interp(knots,source,owner['stations'])
            points=np.asarray([owner['line'].interpolate(float(at)).coords[0] for at in local])
            delta=np.diff(points,axis=0);sides=np.c_[delta[:,1],-delta[:,0]]/np.maximum(np.linalg.norm(delta,axis=1),1.e-8)[:,None]
            joins=np.empty_like(points);joins[0]=sides[0];joins[-1]=sides[-1]
            for index in range(1,len(points)-1):
                combined=sides[index-1]+sides[index]
                if np.dot(combined,combined)<.01:joins[index]=sides[index]
                else:
                    normal=combined/np.linalg.norm(combined);joins[index]=normal/max(.7,float(np.dot(normal,sides[index])))
            profiles=[road_layout.profile_at(owner,float(at)) for at in knots]
            centres=np.asarray([(s['pavedLeft']+s['pavedRight'])*.5 for s in profiles])
            points=points+joins*centres[:,None]
        else:
            points=np.asarray(owner.get('surfaceLine',owner['line']).coords)
        delta=np.diff(points,axis=0);squared=np.maximum(.0001,np.sum(delta*delta,axis=1))
        fractions=np.clip(np.sum((junction-points[:-1])*delta,axis=1)/squared,0.,1.)
        gaps=np.linalg.norm(points[:-1]+delta*fractions[:,None]-junction,axis=1)
        selected=gaps<=radius+owner['width']+JUNCTION_BLEND_METRES
        self.starts=points[:-1][selected];self.delta=delta[selected];self.squared=squared[selected]
        indices=np.flatnonzero(selected);self.first=indices==0;self.last=indices==len(delta)-1
        self.closed=np.sum((owner['xy'][0]-owner['xy'][-1])**2)<.0001

    def contains_projection(self, point):
        if not len(self.starts):return False
        fractions=np.sum((point-self.starts)*self.delta,axis=1)/self.squared
        projected=self.starts+self.delta*np.clip(fractions,0.,1.)[:,None]
        index=int(np.argmin(np.sum((projected-point)**2,axis=1)))
        return bool(self.closed or not (self.first[index] and fractions[index]<-.001 or
                                       self.last[index] and fractions[index]>1.001))


def surface_priority(road):
    rank = -1 if road['roundabout'] else (100 if road['kind'].endswith('_link') else ROAD_PRIORITY.get(road['kind'], 20))
    return rank, -float(road_layout.paved_width(road)), str(road['sourceId']), str(road['id'])


def junction_station_window(feature,index,radius):
    """A source junction owns a local interval, not a nearby returning loop.

    Serialized bounds use the immutable source stations consumed by rendering.
    Numeric fitting uses the same interval through its local station mapping.
    """
    local=feature.get('stations')
    if local is None:local=np.r_[0.,np.cumsum(np.linalg.norm(np.diff(feature['xy'],axis=0),axis=1))]
    source=feature.get('sourceStations',local)
    return (float(np.interp(local[index]-radius,local,source)),
            float(np.interp(local[index]+radius,local,source)))


def junction_connections(features):
    """Find local, same-level source junctions with one stable surface owner.

    Crossing X/Z geometry alone never creates a connection. Nearly straight
    end-to-end source fragments are continuations rather than overlapping
    junction mouths. The result is also serialized for the mesh generator, so
    numeric profiles, asphalt and paint use exactly the same authority.
    """
    roads = sorted((f for f in features if f['category'] == 'road'), key=surface_priority)
    by_node = {}
    for order, road in enumerate(roads):
        road['surfacePriority'] = order
        road['junctions'] = []
        for index in range(len(road['xy'])):
            identity = source_topology.sample_identity(road, index)
            if isinstance(identity, str) and identity.startswith('osm:'):
                by_node.setdefault(identity, []).append((road, index))
    connections = []
    seen = set()
    for entries in by_node.values():
        for approach, index in entries:
            # A multi-way junction has ONE physical surface owner per floor.
            # Conforming the same mouth to every higher-priority continuation
            # also clamps it to the ends of neighbouring fragments. Those
            # competing flat/slope targets can contradict vertical curvature.
            eligible = [(owner, owner_index) for owner, owner_index in entries
                        if owner['layer'] == approach['layer'] and
                        owner['tags'].get('level', '0') == approach['tags'].get('level', '0')]
            owner, owner_index = min(eligible, key=lambda item: (surface_priority(item[0]), item[1]))
            key = approach['id'], owner['id'], index
            if key in seen or surface_priority(owner) >= surface_priority(approach):
                continue
            seen.add(key)
            ends = []
            for feature, vertex in ((approach, index), (owner, owner_index)):
                if vertex not in (0, len(feature['xy']) - 1):
                    break
                direction = feature['xy'][1 if vertex == 0 else -2] - feature['xy'][vertex]
                ends.append(direction / max(1.e-8, np.linalg.norm(direction)))
            if len(ends) == 2 and np.dot(*ends) < -np.cos(np.radians(35)):
                continue
            point = approach['xy'][index]
            radius = min(80., max(24., owner['width'] + approach['width'] + 4.))
            low,high=junction_station_window(approach,index,radius)
            approach['junctions'].append(dict(ownerId=owner['id'], x=float(point[0]), z=float(point[1]), radius=radius,
                                             stationBounded=True,stationMin=low,stationMax=high))
            connections.append((approach, owner, point, radius))
    import surface_portals
    return surface_portals.connect(features,connections)


VERTICAL_CURVE_RECIPE='road-category-vertical-curve-v5'
TUNNEL_RAMP_RECIPE='inferred-urban-tunnel-ramps-v2'


def game_tunnel_ramp(road):
    """Finite game envelope for an unmeasured urban tunnel road profile.

    Terrain elevation is not a tunnel's road-deck elevation. Short connected
    bores can diverge steeply while their shared source junctions stay fixed.
    Roundabouts, railway, bridge decks and high-speed mainlines keep their
    existing rules. Explicit source slope/height information is not replaced.
    """
    return (road['category']=='road' and road.get('tunnel',False) and
            not road.get('bridge',False) and not road['roundabout'] and
            road['kind'].replace('_link','') not in ('motorway','trunk','track') and
            not any(k=='ele' or k.startswith('incline') for k in road.get('tags',{})))


def low_speed_access_link(road):
    """A slow mapped/estimated access link is not a high-speed mainline.

    Use the same speed interpretation as routing (including mph and mapped
    national limits). These are game envelopes, never road-design evidence.
    Faster links, through roads and roundabouts retain their own limits.
    """
    if (road['category']!='road' or road['roundabout'] or
            road['kind'] not in ('motorway_link','trunk_link','primary_link')):
        return False
    # Local import keeps the shared speed authority without an import cycle
    # during build_map's initial module loading.
    from build_map import speed_limit
    speed,_=speed_limit(road['tags'],'road',road['width'])
    return np.isfinite(speed) and 0.<speed<=50./3.6


def grade_limit(road):
    if road['category']=='rail':return .04
    if road['category']=='path':return .8 if road['kind']=='steps' else .5
    if road['roundabout']:return .02
    if game_tunnel_ramp(road):return .35
    if low_speed_access_link(road):return .18
    if road['kind'] in ('residential','service','unclassified','living_street'):return .25
    if road['kind']=='track':return .35
    return .10 if road['kind'].replace('_link','') in ('motorway','trunk','primary') else .18


def curvature_limit(road):
    """Maximum change of grade per metre (gameplay vertical-curve envelope)."""
    if road['category']=='rail':return .0005
    if road['category']=='path':return .02
    # A finite25m radius allows short urban ramps to ease into their joined
    # bore instead of acquiring an unconstrained kink at a layer transition.
    # The road-deck inference is a game approximation, not a design standard.
    if game_tunnel_ramp(road):return .04
    if low_speed_access_link(road):
        # Preserve the former50km/h envelope and scale only genuinely slower
        # links, with a finite125m vertical radius at the slow end.
        from build_map import speed_limit
        speed,_=speed_limit(road['tags'],'road',road['width'])
        return min(.008,max(.004,.004*((50./3.6)/speed)**2))
    kind=road['kind'].replace('_link','')
    if road['roundabout']:return .0025
    if kind in ('motorway','trunk'):return .001
    if kind=='primary':return .0015
    if kind in ('secondary','tertiary'):return .0025
    if kind=='track':return .012
    # Service ramps run much slower than through roads. The former common
    # .004 comfort curve made short, source-connected access ramps impossible
    # even when full vehicle headroom and the unchanged maximum grade fit.
    # Keep a finite 125 m vertical radius, independently checked below. This is
    # a game driving envelope, never evidence of a surveyed road profile.
    if kind=='service':return .008
    return .004


def road_grades(features, crossings, footprints, deck_depth, fixed_samples=()):
    connections = junction_connections(features)
    # Ordinary paths are fitted to pavement afterwards. Paths participating
    # in a physical crossing must be adjustable rather than fixed obstacles.
    by_id = {feature['id']:feature for feature in features}
    covers=tunnel_profiles.constraints(features)
    constrained_paths={identity for crossing in crossings for identity in (crossing['upper'],crossing['lower']) if by_id[identity]['category']=='path'}
    constrained_paths.update(feature['id'] for cover in covers for feature in (cover['upper'],cover['lower']) if feature['category']=='path')
    roads = [feature for feature in features if feature['category'] in ('road','rail') or feature['id'] in constrained_paths]
    nodes, feature_nodes, targets, weights = {}, {}, [], []
    rail_nodes=source_topology.RailProfileNodes(roads)
    for road in roads:
        indices = []
        priority = 8. if road['kind'] in ('motorway', 'trunk', 'primary') else 2.
        for index, height in enumerate(road['heights']):
            key = (road['category'], rail_nodes.identity(road, index))
            if key not in nodes:
                nodes[key] = len(targets)
                targets.append(float(height))
                weights.append(priority)
            else:
                node = nodes[key]
                targets[node] = (targets[node] * weights[node] + float(height) * priority) / (weights[node] + priority)
                weights[node] += priority
            indices.append(nodes[key])
        feature_nodes[road['id']] = np.asarray(indices)
    count = len(targets)
    if not count:
        # No mapped transport variables is a valid empty optimisation problem.
        # Terrain acquisition, masks, interpolation and physical publication
        # still run independently; this creates no road or replacement height.
        return dict(verticalCurveRecipe=VERTICAL_CURVE_RECIPE,serviceRoadMaximumVerticalCurvature=.008,
            profileQuality='No constrained transport geometry; terrain validation remains independent',
            railApproachFloorBindings=[],curvatureSamples=0,maximumCurvature=0.,maximumCurvatureRatio=0.,
            nodes=0,constrainedPaths=0,constrainedPathIds=[],constraints=0,legacyFormulationConstraints=0,
            junctionMouthSamples=0,tunnelCoverSamples=0,maximumCorrectionMetres=0.,
            requestedRoofFitGuardMetres=0.,appliedRoofFitGuardMetres=0.,physicalRoofAllowanceMetres=tunnel_profiles.ROOF_COVER_METRES,
            emptyTransport=True)
    rows, columns, values, limits = [], [], [], []

    def constraint(coefficients, maximum):
        row = len(limits)
        for node, coefficient in coefficients:
            rows.append(row); columns.append(int(node)); values.append(float(coefficient))
        limits.append(float(maximum))

    for road in roads:
        indices = feature_nodes[road['id']]
        grade = grade_limit(road)
        for index, length in enumerate(np.diff(road['stations'])):
            a, b = indices[index:index + 2]
            constraint(((a, 1), (b, -1)), grade * length)
            constraint(((a, -1), (b, 1)), grade * length)
    # Limit vertical curvature after every clearance/junction/anchor fit.
    # Scale the nonuniform finite difference rather than dividing by tiny
    # retained source-node intervals. This is |g_out-g_in| / mean arc length.
    curve_rows=[];seen_curves=set()
    def curve(a,b,c,first,last,maximum):
        if min(first,last)<.001 or len({int(a),int(b),int(c)})<3:return
        identity=(min(int(a),int(c)),int(b),max(int(a),int(c)))
        if identity in seen_curves:return
        seen_curves.add(identity)
        scale=first+last
        coefficients=((a,last/scale),(b,-1.),(c,first/scale))
        bound=maximum*first*last*.5
        constraint(coefficients,bound)
        constraint([(node,-value) for node,value in coefficients],bound)
        curve_rows.append((int(a),int(b),int(c),first,last,maximum))
    endpoints={}
    for road in roads:
        indices=feature_nodes[road['id']];lengths=np.diff(road['stations'])
        maximum=curvature_limit(road)
        for i in range(1,len(indices)-1):
            curve(*indices[i-1:i+2],float(lengths[i-1]),float(lengths[i]),maximum)
        for end in (0,-1):
            endpoints.setdefault((road['category'],source_topology.sample_identity(road,end)),[]).append((road,end))
    for entries in endpoints.values():
        for i,(first,end) in enumerate(entries):
            for second,other_end in entries[i+1:]:
                if first is second and end==other_end:continue
                if first['tags'].get('level','0')!=second['tags'].get('level','0'):continue
                # An ordinal layer change does not sever a mapped tunnel-ramp
                # continuation. Heights alone can join while leaving a sharp
                # break of grade that grounds the car at the common endpoint.
                # Rail floors and unrelated bridge/surface layers retain their
                # original separation; this group already shares a source node.
                if first['layer']!=second['layer'] and not (first['category']=='road' and first['tunnel'] and second['tunnel']):continue
                a=1 if end==0 else len(first['xy'])-2
                c=1 if other_end==0 else len(second['xy'])-2
                da=first['xy'][a]-first['xy'][end];dc=second['xy'][c]-second['xy'][other_end]
                if np.dot(da,dc)>-np.cos(np.radians(35))*np.linalg.norm(da)*np.linalg.norm(dc):continue
                la=abs(first['stations'][a]-first['stations'][end]);lc=abs(second['stations'][c]-second['stations'][other_end])
                curve(feature_nodes[first['id']][a],feature_nodes[first['id']][end],feature_nodes[second['id']][c],float(la),float(lc),min(curvature_limit(first),curvature_limit(second)))
    by_id = {feature['id']: feature for feature in features}

    def interpolation(feature, station, sign):
        index = min(len(feature['stations']) - 2, max(0, np.searchsorted(feature['stations'], station) - 1))
        fraction = (station - feature['stations'][index]) / max(.00001, feature['stations'][index + 1] - feature['stations'][index])
        indices = feature_nodes.get(feature['id'])
        if indices is None:
            return [], sign * float(np.interp(station, feature['stations'], feature['heights']))
        return [(indices[index], sign * (1 - fraction)), (indices[index + 1], sign * fraction)], 0.

    # The final grade/junction fit must retain roof cover too. A later
    # surface adjustment otherwise undoes the earlier hidden-floor fit.
    tunnel_samples = 0
    roof_guard_rows=[]
    requested_roof_guard=.02
    for cover in covers:
        upper, lower = cover['upper'], cover['lower']
        required = lower['tunnelClearance'] + tunnel_profiles.ROOF_COVER_METRES + requested_roof_guard
        for upper_station, lower_station in zip(*tunnel_profiles.constraint_stations(cover)):
            upper_coefficients, upper_fixed = interpolation(upper, upper_station, -1)
            lower_coefficients, lower_fixed = interpolation(lower, lower_station, 1)
            roof_guard_rows.append(len(limits))
            constraint(upper_coefficients + lower_coefficients, -required - upper_fixed - lower_fixed)
            tunnel_samples += 1

    # A shared centre node is insufficient: a wide, sloping through road
    # crosses an entire approach ribbon. Keep the approach centre profile on
    # that surface through the complete local mouth. Rendering fits its edges
    # to the same owner, preserving crossfall without a vertical overlap step.
    mouth_samples = 0
    for approach, owner, junction, radius in connections:
        finite_owner=FiniteJunctionOwner(owner,junction,radius)
        index=int(np.argmin(np.linalg.norm(approach['xy']-junction,axis=1)))
        low,high=junction_station_window(approach,index,radius)
        source_stations=approach.get('sourceStations',approach['stations'])
        for station, source_station, point in zip(approach['stations'],source_stations,approach['xy']):
            if source_station<low-1.e-8 or source_station>high+1.e-8:
                continue
            if np.linalg.norm(point - junction) > radius:
                continue
            location = Point(point)
            if owner.get('laneSections'):
                outside=road_layout.paved_footprint(owner).distance(location) > road_layout.paved_width(approach)*.5+1.4
            else:
                outside=owner['surfaceLine'].distance(location) > (owner['width']+approach['width'])*.5+1.4
            if outside:
                continue
            if not finite_owner.contains_projection(point):
                continue
            owner_station = owner['line'].project(location)
            left, left_fixed = interpolation(approach, station, 1)
            right, right_fixed = interpolation(owner, owner_station, -1)
            coefficients = left + right
            fixed = left_fixed + right_fixed
            constraint(coefficients, JUNCTION_HEIGHT_TOLERANCE_METRES - fixed)
            constraint([(node, -value) for node, value in coefficients], JUNCTION_HEIGHT_TOLERANCE_METRES + fixed)
            mouth_samples += 1
    # Adjustable crossing paths still meet their actual same-floor road
    # nodes. A vertical offset is pavement thickness, never another deck.
    road_nodes={}
    for road in roads:
        if road['category']!='road':continue
        for index in range(len(road['xy'])):
            token=source_topology.sample_identity(road,index)
            if isinstance(token,str) and token.startswith('osm:'):road_nodes.setdefault(token,[]).append((road,index))
    for path in roads:
        if path['category']!='path':continue
        for index in range(len(path['xy'])):
            for road,vertex in road_nodes.get(source_topology.sample_identity(path,index),[]):
                if road['tags'].get('level','0')!=path['tags'].get('level','0'):continue
                a,b=feature_nodes[path['id']][index],feature_nodes[road['id']][vertex]
                constraint(((a,1),(b,-1)),.06);constraint(((a,-1),(b,1)),0.)
    # Neighbour publication is an authority boundary. Refit newly generated
    # approaches after anchoring, but never move an already published seam.
    for identity, station, height in fixed_samples:
        feature = by_id.get(identity)
        if feature is None or feature['id'] not in feature_nodes:
            continue
        coefficients, fixed = interpolation(feature, station, 1)
        constraint(coefficients, height + .001 - fixed)
        constraint([(node, -value) for node, value in coefficients], -height + .001 + fixed)

    for crossing in crossings:
        upper, lower = by_id[crossing['upper']], by_id[crossing['lower']]
        if upper['id'] not in feature_nodes and lower['id'] not in feature_nodes:
            continue
        samples = footprints.get((upper['id'], lower['id']))
        if samples is None:
            samples = ([crossing['upperStation']], [crossing['lowerStation']])
        for upper_station, lower_station in zip(*samples):
            upper_coefficients, upper_fixed = interpolation(upper, upper_station, -1)
            lower_coefficients, lower_fixed = interpolation(lower, lower_station, 1)
            constraint(upper_coefficients + lower_coefficients,
                       -crossing['required'] - deck_depth - .04 - upper_fixed - lower_fixed)
    # Hidden railway floors must leave a solid roof below the terrain even
    # when no road happens to cross the bore. Only real surface portals open.
    from shapely.geometry import LineString
    for feature in roads:
        if feature['category']!='rail' or not feature['tunnel']:continue
        complete=LineString(feature['originalXY'])
        portal_flags=feature.get('surfacePortals',[False,False])
        for index,point in enumerate(feature['xy']):
            at=complete.project(Point(point))
            if portal_flags[0] and at<35 or portal_flags[1] and complete.length-at<35:continue
            coefficients,fixed=interpolation(feature,feature['stations'][index],1)
            constraint(coefficients,float(feature['raw'][index])-feature['tunnelClearance']-tunnel_profiles.ROOF_COVER_METRES-fixed)
    # Target-centred signed deviations remove the two absolute-value rows per
    # node without changing the objective, physical rows or legal height bounds.
    # Keep the caller's linprog callback so cancellation/process ownership stays intact.
    from profile_l1 import weighted_profile_fit
    matrix = coo_matrix((values, (rows, columns)), shape=(len(limits), count)).tocsr()
    solver_options={'time_limit': 180,'primal_feasibility_tolerance':1.e-9,'dual_feasibility_tolerance':1.e-9}
    result = weighted_profile_fit(matrix, limits, targets, weights, linprog, options=solver_options)
    applied_roof_guard=requested_roof_guard
    if not result.success and result.status==2 and roof_guard_rows:
        # The extra fit buffer is not part of the declared physical envelope.
        # A tightly connected ramp can fit the entire vehicle height + .35m
        # roof while the optional additional .02m is algebraically impossible.
        # Retry ONLY that buffer, retaining every row, node, grade, curvature,
        # bridge depth, published seam and full-width physical roof allowance.
        # Timeouts and source failures never trigger this retry. Any shortfall
        # against the full declared envelope remains infeasible, not accepted
        # merely because the independent .10m publication check is looser.
        for row in roof_guard_rows:limits[row]+=requested_roof_guard
        result=weighted_profile_fit(matrix,limits,targets,weights,linprog,options=solver_options)
        applied_roof_guard=0.
    if not result.success:
        error=ProfileFitInfeasible if result.status==2 else ValueError
        failure=error('Connected road grade/clearance fit refused: ' + result.message)
        if result.status==2:
            import optional_areas
            certificate={}
            sources,witness_rows=optional_areas.implicated_parking_sources(roads,matrix,limits,targets,weights,feature_nodes,certificate)
            if not sources:
                sources,witness_rows=optional_areas.implicated_walking_sources(roads,matrix,limits,targets,weights,feature_nodes,certificate)
            if not sources:
                import road_fallback
                sources,witness_rows=road_fallback.implicated_sources(roads,matrix,limits,targets,weights,feature_nodes,certificate)
            failure.optional_source_ids=sources
            failure.witness_rows=witness_rows
            failure.map_issue_certificate=certificate
        raise failure
    maximum_curve=0.;maximum_curve_ratio=0.
    for a,b,c,first,last,maximum in curve_rows:
        actual=abs((result.x[c]-result.x[b])/last-(result.x[b]-result.x[a])/first)/((first+last)*.5)
        maximum_curve=max(maximum_curve,actual);maximum_curve_ratio=max(maximum_curve_ratio,actual/maximum)
    if maximum_curve_ratio>1.002:raise ValueError('Road curvature fit exceeded its bound')
    maximum_change = 0.
    for road in roads:
        fitted = result.x[feature_nodes[road['id']]]
        maximum_change = max(maximum_change, float(np.max(abs(fitted - road['heights']))))
        road['heights'] = fitted
    return dict(verticalCurveRecipe=VERTICAL_CURVE_RECIPE,tunnelRampRecipe=TUNNEL_RAMP_RECIPE,
                inferredTunnelRampSourceIds=sorted({str(f['sourceId']) for f in roads if game_tunnel_ramp(f)}),
                inferredTunnelMaximumGrade=.35,inferredTunnelMaximumVerticalCurvature=.04,
                lowSpeedAccessCurveRecipe='speed-scaled-access-links-v1',
                serviceRoadMaximumVerticalCurvature=.008,profileQuality='Inferred driving envelope; not surveyed road-deck elevation',railApproachFloorBindings=[rail_nodes.bindings[key] for key in sorted(rail_nodes.bindings)],curvatureSamples=len(curve_rows),maximumCurvature=maximum_curve,maximumCurvatureRatio=maximum_curve_ratio,nodes=count, constrainedPaths=len(constrained_paths), constrainedPathIds=sorted(constrained_paths), constraints=len(limits), legacyFormulationConstraints=len(limits)+count*2, junctionMouthSamples=mouth_samples, tunnelCoverSamples=tunnel_samples, maximumCorrectionMetres=maximum_change,requestedRoofFitGuardMetres=requested_roof_guard,appliedRoofFitGuardMetres=applied_roof_guard,physicalRoofAllowanceMetres=tunnel_profiles.ROOF_COVER_METRES)


def waterways(features, elevation):
    """Use low channel samples; mask bridge/road embankments along waterways.

    The declared OSM flow direction supplies only topology, not a strict
    monotonic assumption. Streams may be culverted; only explicitly mapped
    fords allow water at carriageway level. No road/rail profile is modified.
    """
    roads = [feature for feature in features if feature['category'] in ('road','rail')]
    adjusted = 0
    for water in (feature for feature in features if feature['category'] == 'water'):
        points, stations = water['xy'], water['stations']
        tangent = np.gradient(points, axis=0)
        tangent /= np.maximum(1.e-8, np.linalg.norm(tangent, axis=1))[:, None]
        side = np.c_[-tangent[:, 1], tangent[:, 0]]
        from sampling_requirements import water_offsets
        offsets = water_offsets(water['width'])
        channel = np.min([elevation.sample(points + side * offset) for offset in offsets], axis=0) - .12
        terrain_cap = channel.copy()
        visible = np.ones(len(points), dtype=bool)
        crossing_caps = []
        for road in roads:
            if road['tags'].get('ford') in ('yes', 'stepping_stones'):
                continue
            if road['line'].distance(water['line']) > road['width'] * .5 + water['width'] * .5 + 2:
                continue
            for index, point in enumerate(points):
                location = Point(point)
                if road['line'].distance(location) < road['width'] * .5 + 4:
                    visible[index] = False
                    height = float(np.interp(road['line'].project(location), road['stations'], road['heights']))
                    crossing_caps.append((index, height - .65))
        if visible.sum() >= 2:
            channel[~visible] = np.interp(stations[~visible], stations[visible], channel[visible])
        regular = np.arange(0, stations[-1] + 2, 2.)
        low_channel = minimum_filter1d(np.interp(regular, stations, channel), size=11, mode='nearest')
        filtered = gaussian_filter1d(low_channel, sigma=2, mode='nearest')
        water['heights'] = np.minimum(terrain_cap, np.minimum(channel, np.interp(stations, regular, filtered)))
        for index, maximum in crossing_caps:
            water['heights'][index] = min(water['heights'][index], maximum)
        adjusted += 1
    return dict(waterways=adjusted)
