"""Contain proven failures in optional access and marked walking crossings.

Raw sources remain intact. A strict infeasibility certificate selects a bounded
optional component; successful components retain their ordinary geometry. Closed
components are preserved as unavailable source records and entrance barriers.
Floor labels are topology evidence, not physical stops or metric elevations.
"""
import math
import time
import numpy as np
from scipy.sparse import hstack
from shapely.geometry import LineString, Point
from shapely.ops import unary_union
import road_layout
import road_fallback

RECIPE='optional-map-areas-v5'
MAX_COMPONENT_WAYS=256
MAX_COMPONENT_LENGTH=2000.
MAX_RETRIES=8


def component_kind(rows):
    if any(f['tags'].get('service')=='parking_aisle' or f['tags'].get('amenity')=='parking' or f.get('parkingEntranceNodes') for f in rows):
        return 'car-park'
    # Private access is independent evidence, not an inferred parking label.
    # A generic service road, public driveway or a surface-only private road
    # does not qualify. The certificate must also implicate a private anchor.
    if (any(f['tags'].get('access')=='private' for f in rows) and
        any(f.get('tunnel') for f in rows) and
        all(f['tags'].get('service')=='driveway' and f['tags'].get('access') not in ('yes','public','permissive') for f in rows)):
        return 'private-underground-access'
    return None


def parking_components(features):
    eligible={}
    for f in features:
        tags=f['tags']
        if f['category']!='road' or tags.get('highway')!='service' or f['bridge']:continue
        mapped_entrance=bool(f.get('parkingEntranceNodes'))
        restricted_bore=f.get('tunnel') and tags.get('access') in ('private','destination','customers','permit')
        if tags.get('service') not in ('parking_aisle','driveway') and tags.get('amenity')!='parking' and not mapped_entrance and not restricted_bore:continue
        eligible[f['id']]=f
    at_node={}
    for f in eligible.values():
        for node in f.get('originalOsmNodeIds',f.get('originalNodeIds',[])):
            at_node.setdefault(str(node),set()).add(f['id'])
    seen=set();result=[]
    for identity in sorted(eligible):
        if identity in seen:continue
        queue=[identity];group=set()
        while queue:
            current=queue.pop()
            if current in group:continue
            group.add(current);f=eligible[current]
            for node in f.get('originalOsmNodeIds',f.get('originalNodeIds',[])):
                queue.extend(at_node.get(str(node),set())-group)
        seen.update(group)
        rows=[eligible[i] for i in sorted(group)]
        if component_kind(rows) is None:continue
        if len(rows)>MAX_COMPONENT_WAYS or sum(LineString(f['originalXY']).length for f in rows)>MAX_COMPONENT_LENGTH:continue
        result.append(rows)
    return result


def _dual_rows(matrix,limits,targets,weights,seconds):
    """Return an infeasible subsystem's row witness, never a proposed fit."""
    from scipy.optimize._highspy import _core as highs
    a=matrix.tocsr();m,n=a.shape;t=np.asarray(targets);w=np.asarray(weights)
    signed=hstack((a,-a),format='csr')
    lp=highs.HighsLp();lp.num_col_=n*2;lp.num_row_=m;lp.col_cost_=np.r_[w,w]
    lp.col_lower_=np.r_[np.maximum(0.,-1000.-t),np.maximum(0.,t-10000.)]
    lp.col_upper_=np.r_[np.maximum(0.,10000.-t),np.maximum(0.,t+1000.)]
    lp.row_lower_=np.full(m,-np.inf);lp.row_upper_=np.asarray(limits)-a@t
    lp.a_matrix_.format_=highs.MatrixFormat.kRowwise
    lp.a_matrix_.start_=signed.indptr.astype(np.int32);lp.a_matrix_.index_=signed.indices.astype(np.int32);lp.a_matrix_.value_=signed.data
    # Reuse HiGHS' already initialised scheduler in direct/test callers.
    # Changing its thread count after scipy.linprog makes run() refuse work.
    h=highs._Highs();h.setOptionValue('output_flag',False);h.setOptionValue('parallel','off');h.setOptionValue('time_limit',seconds)
    h.passModel(lp);h.run()
    if h.getModelStatus()!=highs.HighsModelStatus.kInfeasible:return np.array([],dtype=int)
    _,exists,ray=h.getDualRay()
    return np.flatnonzero(np.abs(ray)>1.e-9) if exists else np.array([],dtype=int)


def implicated_parking_sources(roads,matrix,limits,targets,weights,feature_nodes,audit=None):
    """Prove optional conflicts using exact necessary subsets, then the full LP.

    Large urban fits can exhaust the certificate budget before identifying a
    small garage conflict. A subset is evidence ONLY when it is infeasible:
    every retained row, coefficient and height bound is unchanged. A feasible
    subset authorises nothing. The eventual remaining world still undergoes
    the full original physical fit after any explicitly mapped closure.
    """
    groups=parking_components(roads)
    if not groups:return [],0
    a=matrix.tocsr();limits=np.asarray(limits);targets=np.asarray(targets);weights=np.asarray(weights)
    def select(rows,method):
        if not len(rows) or len(rows)>4096:return [],len(rows)
        nodes=set(int(i) for i in a[rows].indices)
        implicated={f['id'] for f in roads if nodes.intersection(int(i) for i in feature_nodes[f['id']])}
        if audit is not None:audit.update(witnessRows=len(rows),conflictingSourceIds=sorted({str(f['sourceId']) for f in roads if f['id'] in implicated}),certificateMethod=method)
        selected=set();kinds={}
        for group in groups:
            if not implicated.intersection(f['id'] for f in group):continue
            kind=component_kind(group)
            if kind=='private-underground-access' and not any(f['id'] in implicated and f['tags'].get('access')=='private' for f in group):continue
            for f in group:
                identity=str(f['sourceId']);selected.add(identity);kinds[identity]=kind
        if audit is not None:audit['selectedComponentKinds']=kinds
        return sorted(selected),len(rows)
    # Expand by exact constraint incidence and whole source profiles. Never
    # slice coefficients off a row at the neighbourhood boundary.
    incidence=a.copy();incidence.data=np.ones(a.nnz,dtype=np.int32)
    column_incidence=a.tocsc();row_counts=np.diff(a.indptr)
    deadline=time.monotonic()+20.;attempts=0
    ordered=sorted(groups,key=lambda group:(not any(f.get('tunnel') for f in group),len(group),min(str(f['sourceId']) for f in group)))
    for group in ordered:
        nodes=np.unique(np.concatenate([feature_nodes[f['id']] for f in group]))
        for depth in range(3):
            if len(nodes)>20000 or attempts>=32 or time.monotonic()>=deadline:break
            mask=np.zeros(a.shape[1],dtype=bool);mask[nodes]=True
            counts=np.asarray(incidence@mask.astype(np.int32)).ravel()
            rows=np.flatnonzero((counts==row_counts)&(counts>0))
            if len(rows)>100000:break
            attempts+=1
            witness=_dual_rows(a[rows][:,nodes],limits[rows],targets[nodes],weights[nodes],max(.01,min(2.,deadline-time.monotonic())))
            if 0<len(witness)<=4096:return select(rows[witness],'exact-local-subsystem')
            if depth==2:break
            adjacent=np.unique(column_incidence[:,nodes].indices)
            coupled=np.unique(a[adjacent].indices)
            mask[:]=False;mask[coupled]=True
            touching=[feature_nodes[f['id']] for f in roads if np.any(mask[feature_nodes[f['id']]])]
            if not touching:break
            expanded=np.unique(np.concatenate(touching))
            if len(expanded)==len(nodes):break
            nodes=expanded
        if attempts>=32 or time.monotonic()>=deadline:break
    return select(_dual_rows(a,limits,targets,weights,20.),'full-physical-model')


def implicated_walking_sources(roads,matrix,limits,targets,weights,feature_nodes,audit=None):
    """Retain proven, unavailable walking crossings without losing motor roads.

    Only short, mapped pedestrian-only crossings or footbridges qualify. An exact infeasible
    subsystem must involve their own variables; nearby paths confer no
    permission. Tunnels, vehicle permissions and long walking routes
    retain their ordinary validation. Remaining geometry is always rebuilt and
    fitted in full by the pipeline before anything can be published.
    """
    from vertical_connections import pedestrian_only
    candidates=[f for f in roads if f['category']=='path' and pedestrian_only(f['tags']) and not f['tunnel']
        and ((f['bridge'] and LineString(f['originalXY']).length<=200.) or
             (f['tags'].get('footway')=='crossing' and not f['bridge'] and LineString(f['originalXY']).length<=80.))]
    if not candidates or len(candidates)>64:return [],0
    rows=_dual_rows(matrix,limits,targets,weights,45.)
    if not len(rows) or len(rows)>4096:return [],len(rows)
    nodes=set(int(n) for n in matrix[rows].indices)
    selected=sorted({str(f['sourceId']) for f in candidates if nodes.intersection(int(n) for n in feature_nodes[f['id']])})
    if selected and audit is not None:
        audit.update(witnessRows=len(rows),certificateMethod='exact-walking-crossing-subsystem',
            conflictingSourceIds=sorted({str(f['sourceId']) for f in roads if nodes.intersection(int(n) for n in feature_nodes[f['id']])}),
            selectedComponentKinds={str(f['sourceId']):'pedestrian-bridge' if f['bridge'] else 'pedestrian-crossing' for f in candidates if str(f['sourceId']) in selected})
    return selected,len(rows)


def unavailable_records(source,identities,transform,origin,reasons=None):
    import parking_sources
    rows=[]
    for way in source.get('elements',[]):
        if way.get('type')!='way' or str(way['id']) not in identities:continue
        geometry=way.get('geometry',[])
        if len(geometry)<2 or any(p is None for p in geometry):raise ValueError('Unavailable optional source has incomplete geometry')
        xy=np.asarray([transform.transform(p['lon'],p['lat']) for p in geometry])-origin
        from vertical_connections import pedestrian_only
        tags=way.get('tags',{})
        walking_bridge=pedestrian_only(tags) and tags.get('bridge','no') not in ('no','false','0')
        reason=(reasons or {}).get(str(way['id']),'pedestrian-bridge-deck-unresolved' if walking_bridge else 'car-park-physical-fit')
        rows.append(dict(sourceId=str(way['id']),nodes=way.get('nodes',[]),tags=tags,
            points=[dict(x=float(x),z=float(z)) for x,z in xy],status='unavailable',reason=reason,
            recipe=road_fallback.RECIPE if reason=='road-physical-fit' else RECIPE,
            availabilityMeaning='Unavailable in the game; real-world condition unknown',
            parkingEntranceNodes=parking_sources.for_way(way,source.get('parkingEntrances',{}))))
    return rows


def entrance_barriers(unavailable,features,model=None):
    """Close actual source-node entrances, using the retained fitted road floor.

    The closure sits outside its public road's finite paved footprint. Different
    unrelated decks cannot acquire a barrier from X/Z proximity alone.
    """
    roads=[f for f in features if f['category']=='road'];by_node={}
    if not unavailable:return []
    from shapely.strtree import STRtree
    pavements=[road_layout.paved_footprint(f).buffer(.4) for f in roads]
    pavement_index=STRtree(pavements)
    def ground_at(point,fallback):
        if model is None:return fallback
        x,z=point;step=model['gridStep'];fx=(x-model['minX'])/step;fz=(z-model['minZ'])/step
        if not (0<=fx<=model['nx']-1 and 0<=fz<=model['nz']-1):return fallback
        ix=min(model['nx']-2,int(fx));iz=min(model['nz']-2,int(fz));u=fx-ix;v=fz-iz
        grid=np.asarray(model['heights']).reshape(model['nz'],model['nx'])
        return float((1-v)*((1-u)*grid[iz,ix]+u*grid[iz,ix+1])+v*((1-u)*grid[iz+1,ix]+u*grid[iz+1,ix+1]))
    for f in roads:
        for node in f.get('originalOsmNodeIds',f.get('originalNodeIds',[])):
            by_node.setdefault(str(node),[]).append(f)
    result=[];seen=set()
    for row in unavailable:
        if row.get('reason') in ('pedestrian-bridge-deck-unresolved','pedestrian-bridge-physical-fit','pedestrian-crossing-physical-fit'):continue
        public_closure=row.get('reason')=='road-physical-fit'
        xy=np.asarray([[p['x'],p['z']] for p in row['points']]);line=LineString(xy)
        tags=row['tags'];width=road_layout.metres(tags.get('width')) or (3.8 if tags.get('lanes')=='1' or tags.get('oneway') in ('yes','1') else 6.)
        width=min(20.,max(2.5,width))
        if public_closure:
            from build_map import widths
            width,_=widths(tags,'road')
        # An unavailable short service edge may have no separate physical
        # ribbon: the source-connected surviving roads already pave all of it.
        # Its graph edge is still excluded/reported, but fencing that shared
        # space would close valid roads. Unrelated overlapping decks do not
        # authorise this case, nor do long or partly uncovered access ways.
        if (public_closure and tags.get('highway')=='service' and
                line.length<=road_fallback.MAX_SERVICE_CONNECTOR_METRES and
                row['nodes'] and str(row['nodes'][0])in by_node and
                str(row['nodes'][-1])in by_node):
            peers={f['id']:f for node in row['nodes'] for f in by_node.get(str(node),[])}
            retained=unary_union([road_layout.paved_footprint(f)for f in peers.values()])
            ribbon=line.buffer(width*.5,cap_style=2,join_style=2)
            if ribbon.difference(retained).area<=.01:
                row.update(closurePlacement='no-exclusive-pavement',closureBarrierGenerated=False,
                    closureDetail='Source connection unavailable for routing; its entire ribbon is paved by source-connected surviving roads. No barrier spans their usable lanes.')
                continue
        for index,node in enumerate(row['nodes']):
            peers=by_node.get(str(node),[])
            if not peers or index>=len(xy):continue
            junction=Point(xy[index]);station=line.project(junction)
            for sign in (-1,1):
                if station+sign*.5<0 or station+sign*.5>line.length:continue
                # Retain the same finite public pavement authority used by the
                # geometry; do not span a live running lane with the closure.
                peer=min(peers,key=lambda f:f['line'].distance(junction))
                point=None;side=None
                for distance in np.arange(.5,32.01,.5):
                    at=station+sign*distance
                    if not 0<=at<=line.length:break
                    candidate=line.interpolate(at);near=line.interpolate(max(0.,min(line.length,at+sign*.1)))
                    tangent=np.asarray(near.coords[0])-np.asarray(candidate.coords[0]);length=np.linalg.norm(tangent)
                    if length<1.e-6:continue
                    normal=np.array([tangent[1],-tangent[0]])/length
                    centre=np.asarray(candidate.coords[0]);cross=LineString([centre-normal*width*.5,centre+normal*width*.5])
                    if len(pavement_index.query(cross.buffer(.3),predicate='intersects')):continue
                    point=centre;side=normal;break
                height=float(np.interp(peer['line'].project(junction),peer['stations'],peer['heights']))
                placement='entrance-cross-section'
                if point is not None:
                    paths=[[point-side*(width*.5+.3),point+side*(width*.5+.3)]]
                else:
                    # A short diagonal driveway may stay beside the street for
                    # its entire source way. Its closed side can still be fenced
                    # along the existing pavement edge, without spanning a live
                    # lane or guessing an underground floor. Use only this real
                    # source-connected entrance's finite access ribbon.
                    private=line.buffer(width*.5+.3,cap_style=2,join_style=2).intersection(junction.buffer(32.))
                    indices=pavement_index.query(private.buffer(.1),predicate='intersects')
                    public=unary_union([pavements[int(i)] for i in indices])
                    frontier=private.intersection(public.boundary)
                    parts=[frontier] if frontier.geom_type=='LineString' else list(getattr(frontier,'geoms',[]))
                    paths=[np.asarray(part.coords) for part in parts if part.geom_type=='LineString' and part.length>=.25]
                    if not paths:raise ValueError('Cannot safely close unresolved car-park entrance '+row['sourceId'])
                    placement='retained-pavement-edge'
                for part_index,ends in enumerate(paths):
                    key=(str(node),placement,tuple(np.round(np.asarray(ends).ravel(),2)))
                    if key in seen:continue
                    seen.add(key)
                    grounds=[ground_at(p,height) for p in ends]
                    base=height-.2 if public_closure else min(height,*grounds)-.2
                    top=height+1.2 if public_closure else max(height,*grounds)+1.2
                    result.append(dict(id='unavailable-parking-'+row['sourceId']+'-'+str(node)+'-'+str(sign)+'-'+str(part_index),
                        sourceWay=row['sourceId'],roadSourceId=peer['sourceId'],kind='jersey_barrier',material='plastic',
                        points=[dict(x=float(p[0]),y=base,z=float(p[1])) for p in ends],height=top-base,width=.4,
                        minX=float(min(p[0] for p in ends)),maxX=float(max(p[0] for p in ends)),
                        minZ=float(min(p[1] for p in ends)),maxZ=float(max(p[1] for p in ends)),
                        layer=peer['layer'],mapped=False,association='actual source-node optional-access entrance',closurePlacement=placement,
                        heightSource='Game closure on fitted surviving-road floor; not a surveyed barrier' if public_closure else 'Game closure spans published terrain and fitted entrance-road floor; not a surveyed barrier',
                        provenance=road_fallback.RECIPE if public_closure else RECIPE,closure=True,
                        label='Road temporarily unavailable' if public_closure else 'Private access temporarily unavailable' if row.get('reason')=='private-underground-access-physical-fit' else 'Car park temporarily unavailable'))
    return result
