"""Acquire source-connected bridges and tunnel portals beyond the map halo.

Individual complete OSM ways need not be complete bridges. Additional ways
are planning context only; their real node identities and source receipts are
retained. No nearby road or terrain sample becomes a surveyed deck anchor.
"""
import json
import hashlib
from urllib.parse import parse_qs,urlsplit,urlencode
import numpy as np
from pyproj import Transformer
from shapely.geometry import LineString, Point, box
import osm_sources
import sampling_requirements as sampling

MAXIMUM_WAYS = 2048
MAXIMUM_COMPONENT_WAYS = 256
MAXIMUM_ROUNDS = 64
MAXIMUM_EXTENSION_METRES = 20000.
APPROACH_RADIUS = sampling.PORTAL_WINDOW_RADIUS
MAXIMUM_RETAINED_ENDPOINT_QUERIES = 64


def retained_endpoint_query(maps,frame,node,query,fetch,event,bounds,validate):
    """Reuse an exact, coherent endpoint query from another area in this frame.

    Old area-specific cache keys can retain different map epochs. A receipt
    must prove this exact query, then the ordinary cache-only transport checks
    age/hash/completeness and the caller checks every incident source node.
    Conflicting snapshots remain intact and never authorize coordinate snaps.
    """
    candidates=[]
    for path in sorted(maps.glob(frame.identifier+'*-node-'+str(node)+'-v1.json'))[:MAXIMUM_RETAINED_ENDPOINT_QUERIES]:
        receipt_path=path.with_suffix(path.suffix+'.receipt.json')
        try:
            if not path.is_file() or not 0<receipt_path.stat().st_size<=32768:continue
            receipt=json.loads(receipt_path.read_text());url=receipt['url']
            body=None
            if parse_qs(urlsplit(url).query).get('data')!=[query]:
                body=urlencode({'data':query}).encode()
                if receipt.get('requestBodySha256')!=hashlib.sha256(body).hexdigest():continue
            candidates.append((float(receipt['fetchedUTC']),path,url,body))
        except (OSError,ValueError,KeyError,TypeError):continue
    for _,path,url,body in sorted(candidates,key=lambda row:(-row[0],str(row[1]))):
        try:
            receipt=fetch(path,url,event,body,geographic_bounds=bounds,city_hint=frame.name,cache_only=True)
            if not receipt.get('cached'):raise ValueError('Retained endpoint query requires cache-only evidence')
            document=json.loads(path.read_text());validate(document)
        except (OSError,ValueError,KeyError,TypeError,RuntimeError) as error:
            event('retained-endpoint-query-rejected',file=path.name,error=str(error));continue
        event('retained-endpoint-query-reused',file=path.name,node=node,exactQuery=True,sourceCoordinatesUnchanged=True)
        return document,receipt
    return None


def category(way):
    tags=way.get('tags',{})
    if tags.get('area')=='yes':return None
    if tags.get('railway') in ('rail','light_rail','subway','tram','narrow_gauge'):return 'rail'
    if tags.get('highway') in ('footway','path','cycleway','steps','pedestrian','bridleway'):return 'path'
    if tags.get('highway') in ('primary','secondary','tertiary','residential','service','unclassified','track','primary_link','secondary_link','trunk','trunk_link','motorway','motorway_link','living_street'):return 'road'


def bridge(way):
    return category(way) is not None and way.get('tags',{}).get('bridge','no') not in ('no','false','0')


def unanchored_nodes(elements, selected, verified_ends):
    """Only expand components that the existing endpoint recovery cannot solve.

    Surveyed decks may later supply additional anchors. This topology preflight
    avoids downloading continuations for the many already supported spans.
    A shared parallel-way end has degree two and is not a false abutment.
    """
    neighbours={};owners={};approaches=set()
    for way in elements.values():
        kind=category(way)
        if kind is not None and not bridge(way):approaches.update((kind,n) for n in way.get('nodes',[]))
    for key in selected:
        way=elements[key];nodes=[(category(way),n) for n in way['nodes']]
        for node in nodes:owners.setdefault(node,set()).add(key)
        for a,b in zip(nodes,nodes[1:]):
            if a==b:continue
            neighbours.setdefault(a,set()).add(b);neighbours.setdefault(b,set()).add(a)
    needed=set();seen=set()
    for seed in owners:
        if seed in seen:continue
        component={seed};pending=[seed];seen.add(seed)
        while pending:
            for other in neighbours.get(pending.pop(),()):
                if other not in seen:seen.add(other);component.add(other);pending.append(other)
        anchors=component.intersection(approaches)|{n for n in component if n in verified_ends and len(neighbours.get(n,()))==1}
        if len(anchors)<2:
            ways={key for node in component for key in owners[node]}
            if len(ways)>MAXIMUM_COMPONENT_WAYS:raise ValueError('Unanchored bridge component exceeds way budget')
            needed.update(component)
    return needed


def acquire(source, context, frame, maps, prefix, fetch, event):
    """Walk real external bridge ends until mapped approaches are available.

    Small endpoint windows reuse the normal verified regional/mirror path.
    Only ways sharing the exact queried OSM node enter the planning document.
    Bounds and budgets fail explicitly instead of truncating the component.
    """
    transform=Transformer.from_crs(4326,frame.world_projection,always_xy=True)
    inverse=Transformer.from_crs(frame.world_projection,4326,always_xy=True)
    envelope=box(*context)
    elements={(row['type'],row['id']):row for row in source['elements']}
    selected=set();queried=set();portal_nodes=set();receipts=[];windows=[]
    known_coordinates={}
    for way in elements.values():
        geometry=way.get('geometry',[])
        if category(way) is not None and len(way.get('nodes',[]))==len(geometry):
            for node,point in zip(way['nodes'],geometry):
                if point is not None:known_coordinates.setdefault(node,(point['lon'],point['lat']))
    def xy(way):
        geometry=way.get('geometry',[])
        if len(geometry)<2 or any(p is None for p in geometry):return None
        if len(way.get('nodes',[]))!=len(geometry):raise ValueError('Bridge context lacks complete source node identities')
        return np.array([transform.transform(p['lon'],p['lat']) for p in geometry])-frame.world_origin
    for key,way in elements.items():
        if bridge(way) and (points:=xy(way)) is not None and (LineString(points).intersects(envelope) or way.get('_bridgePlanningContext')):selected.add(key)
    for iteration in range(MAXIMUM_ROUNDS):
        if len(selected)>MAXIMUM_WAYS:raise ValueError('Bridge source component exceeds way budget')
        # Close over already acquired source ways before opening another query.
        while True:
            nodes={node for key in selected for node in elements[key]['nodes']}
            extra={key for key,way in elements.items() if bridge(way) and key not in selected and nodes.intersection(way.get('nodes',[]))}
            if not extra:break
            selected.update(extra)
            if len(selected)>MAXIMUM_WAYS:raise ValueError('Bridge source component exceeds way budget')
        verified_ends=set(queried)
        for key in selected:
            way=elements[key];points=xy(way)
            if points is None:raise ValueError('Incomplete connected bridge source geometry')
            verified_ends.update((category(way),node) for node,point in zip(way['nodes'],points) if envelope.covers(Point(point)))
        needed=unanchored_nodes(elements,selected,verified_ends)
        approaches={}
        for way in elements.values():
            kind=category(way)
            if kind is None or bridge(way):continue
            for node in way.get('nodes',[]):approaches.setdefault((kind,node),[]).append(way)
        pending={}
        for key in sorted(selected):
            way=elements[key];points=xy(way)
            if points is None:raise ValueError('Incomplete connected bridge source geometry')
            way=dict(way,_bridgePlanningContext=True);elements[key]=way
            if any(envelope.distance(Point(p))>MAXIMUM_EXTENSION_METRES for p in points):raise ValueError('Bridge source component exceeds acquisition distance budget')
            for end in (0,-1):
                node=way['nodes'][end];point=points[end];kind=category(way)
                if envelope.covers(Point(point)):continue
                window=sampling.expand([*point,*point],APPROACH_RADIUS)
                # Retain a short profile of actual source-connected approaches,
                # including where the join is inside a longer approach way.
                for approach in approaches.get((kind,node),[]):
                    akey=('way',approach['id']);old=elements[akey]
                    bounds=old.get('_bridgeApproachWindows',[])
                    if window not in bounds:elements[akey]=dict(old,_bridgeApproachWindows=bounds+[window]);windows.append(window)
                if (kind,node) in needed and (kind,node) not in queried and not approaches.get((kind,node)):pending[(kind,node)]=point
        # Complete tunnel geometry can end outside the ordinary map halo.
        # Elevation windows alone cannot establish whether that real endpoint
        # is an open portal: acquire its exact incident source ways as well.
        # Otherwise one area sees a bridge approach while its neighbour seals
        # the same source node under terrain, contradicting committed heights.
        incidence={}
        for key,way in elements.items():
            kind=category(way)
            if kind is not None:
                for node in way.get('nodes',[]):incidence.setdefault((kind,node),[]).append(key)
        expanded=False
        for key,way in list(elements.items()):
            kind=category(way)
            if kind is None or not sampling.is_tunnel(way.get('tags',{}),kind):continue
            points=xy(way)
            if points is None:continue
            if sampling.selected_profile(LineString(points),envelope,way).is_empty and not way.get('_bridgePlanningContext'):continue
            for end in (0,-1):
                point=points[end];node=way['nodes'][end]
                if envelope.covers(Point(point)):continue
                if envelope.distance(Point(point))>MAXIMUM_EXTENSION_METRES:
                    raise ValueError('Tunnel portal source context exceeds acquisition distance budget')
                port=(kind,node);portal_nodes.add(port)
                if port not in queried:pending[port]=point
                window=sampling.expand([*point,*point],APPROACH_RADIUS)
                for other_key in incidence.get(port,[]):
                    other=elements[other_key]
                    if sampling.is_tunnel(other.get('tags',{}),kind):continue
                    if bridge(other):
                        if other_key not in selected:selected.add(other_key);expanded=True
                    else:
                        bounds=other.get('_bridgeApproachWindows',[])
                        if window not in bounds:
                            elements[other_key]=dict(other,_bridgeApproachWindows=bounds+[window]);windows.append(window)
        # Newly exposed bridge tracks need the same bounded source closure and
        # endpoint support as bridges intersecting the original map envelope.
        if expanded:continue
        if not pending:
            result=dict(source,elements=list(elements.values()))
            event('bridge-source-context',ways=len(selected),endpointQueries=len(queried),approachWindows=len(windows))
            event('tunnel-portal-source-context',verifiedEndpoints=len(portal_nodes & queried),sourceConnectedOnly=True)
            return result,receipts,windows
        for (kind,node),point in sorted(pending.items()):
            if len(queried)>=MAXIMUM_WAYS*2:raise ValueError('Bridge endpoint acquisition exceeds query budget')
            queried.add((kind,node))
            window=sampling.expand([*point,*point],APPROACH_RADIUS)
            # All transformed window corners define the geographic request.
            corners=[inverse.transform(x+frame.world_origin[0],z+frame.world_origin[1]) for x in (window[0],window[2]) for z in (window[1],window[3])]
            bounds=[min(p[1] for p in corners),min(p[0] for p in corners),max(p[1] for p in corners),max(p[0] for p in corners)]
            bbox=','.join(map(str,bounds))
            query=f'[out:json][timeout:25];(way[highway]({bbox});way[railway]({bbox}););out body geom;'
            # Portal incidence is shared between areas in the same source frame.
            # Retain the existing bridge cache names and all raw snapshots.
            path=maps/((frame.identifier+'-portal-node-' if (kind,node) in portal_nodes else prefix+'-bridge-node-')+str(node)+'-v1.json')
            def validate(document):
                for candidate in document['elements']:
                    if candidate.get('type')!='way' or category(candidate)!=kind or node not in candidate.get('nodes',[]):continue
                    points=xy(candidate)
                    if points is None:raise ValueError('Incomplete bridge continuation source')
                    at=candidate['nodes'].index(node)
                    if np.linalg.norm(points[at]-point)>.05:raise ValueError('Bridge continuation source node coordinate mismatch; refresh source snapshot')
                    for other,coordinate in zip(candidate['nodes'],points):
                        if other in known_coordinates:
                            previous=np.asarray(transform.transform(*known_coordinates[other]))-frame.world_origin
                            if np.linalg.norm(previous-coordinate)>.05:raise ValueError('Bridge continuation source node coordinate mismatch; refresh source snapshot')
            retained=retained_endpoint_query(maps,frame,node,query,fetch,event,bounds,validate)
            if retained is None:
                receipt=osm_sources.acquire(path,frame,query,fetch,event,bounds)
                document=json.loads(path.read_text());validate(document)
            else:document,receipt=retained
            receipts.append(receipt)
            for candidate in document['elements']:
                if candidate.get('type')!='way' or category(candidate)!=kind or node not in candidate.get('nodes',[]):continue
                key=('way',candidate['id'])
                if key in elements:continue
                elements[key]=candidate
                known_coordinates.update((n,(p['lon'],p['lat'])) for n,p in zip(candidate['nodes'],candidate['geometry']))
                if bridge(candidate):selected.add(key)
        if len(selected)>MAXIMUM_WAYS:raise ValueError('Bridge source component exceeds way budget')
    raise ValueError('Bridge source component exceeds acquisition round budget')
