"""Preserve different physical floors at explicitly mapped OSM lift nodes.

Levels identify topology, never a metric height or vertical datum. A normal
shared source node remains a single height regardless of relative layer tags.
Only an actual elevator record can separate its approach floor identities.
"""
import hashlib
import json
import math
import re
import time
from urllib.parse import urlencode
from pyproj import Transformer
import osm_sources
import sampling_requirements as sampling

RECIPE='osm-elevator-floor-topology-v4'
API='https://www.openstreetmap.org/api/0.6/nodes.json'
MAXIMUM_NODES=2048
BATCH_SIZE=100
CACHE_SECONDS=24*3600
MAXIMUM_LEVELS=2048


def levels(raw):
    """Decode mapped lists and inclusive integer ranges, never metric heights.

    OSM level syntax permits -2-32 as well as semicolon lists. Signed range
    endpoints are distinct from ordinary negative or decimal floor labels.
    Bound expansion before allocating; malformed/noninteger forms retain their
    existing opaque-label semantics and cannot acquire guessed intermediate floors.
    """
    result=set()
    for token in str(raw or '').split(';'):
        token=token.strip()
        if not token:continue
        interval=re.fullmatch(r'([+-]?\d+)\s*-\s*([+-]?\d+)',token)
        if interval:
            first,last=map(int,interval.groups())
            if last<first:raise ValueError('Reversed mapped floor range')
            if last-first+1>MAXIMUM_LEVELS:raise ValueError('Mapped floor range exceeds bounded level budget')
            result.update(str(value) for value in range(first,last+1))
            if len(result)>MAXIMUM_LEVELS:raise ValueError('Mapped floors exceed bounded level budget')
            continue
        try:value=float(token)
        except ValueError:pass
        else:
            if not math.isfinite(value):raise ValueError('Nonfinite mapped floor')
            token=format(value,'.12g') if value else '0'
        result.add(token)
        if len(result)>MAXIMUM_LEVELS:raise ValueError('Mapped floors exceed bounded level budget')
    return result


def candidates(source):
    """Inspect node semantics only where mapped approach floors disagree."""
    uses={};coordinates={}
    for way in source.get('elements',[]):
        tags=way.get('tags',{})
        if way.get('type')!='way' or not (tags.get('highway') or tags.get('railway')):continue
        floors=levels(tags.get('level'))
        nodes=way.get('nodes',[]);geometry=way.get('geometry',[])
        if len(nodes)!=len(geometry):continue
        for node,point in zip(nodes,geometry):
            if not isinstance(node,int) or node<=0 or point is None:continue
            uses.setdefault(node,{})[way['id']]=floors
            coordinates.setdefault(node,(point['lon'],point['lat']))
    return {node:coordinates[node] for node,ways in uses.items()
            if len(ways)>1 and len(set.union(set(),*ways.values()))>1}


def _digest(data):return hashlib.sha256(data).hexdigest()


def interpret_served_floors(node,source):
    """Admit a malformed dotted list only with exact independent floor evidence.

    A decimal such as -2.1 remains one floor. A dot before another negative
    numeric label (-2.-1) cannot be a decimal. Interpret it as a separator
    only when the complete set equals the explicitly mapped incident floors.
    Keep the original record and publish the interpretation, never alter tags.
    """
    raw=str(node.get('tags',{}).get('level','')).strip()
    tokens=re.split(r'(?<=\d)\.(?=-\d)',raw)
    if len(tokens)<2:return node
    try:
        if any(not math.isfinite(float(token)) for token in tokens):return node
    except ValueError:return node
    corrected=levels(';'.join(tokens))
    mapped=set()
    from bridge_sources import category as transport_category
    for way in source.get('elements',[]):
        if way.get('type')!='way' or transport_category(way) is None or node['id'] not in way.get('nodes',[]):continue
        incident=levels(way.get('tags',{}).get('level'))
        if len(incident)==1:mapped.update(incident)
    if len(corrected)<2 or mapped!=corrected:return node
    return dict(node,servedFloorInterpretation=dict(originalLevel=raw,levels=sorted(corrected),
        quality='Malformed numeric list separator; exact incident mapped approach floors confirm interpretation',recipe=RECIPE))


def _validate(node,identity,coordinate,transform):
    if node.get('type')!='node' or node.get('id')!=identity or node.get('visible') is False:
        raise ValueError('Missing mapped vertical-connection source node '+str(identity))
    expected=transform.transform(*coordinate);actual=transform.transform(node['lon'],node['lat'])
    if math.dist(expected,actual)>.05:raise ValueError('Vertical-connection source node coordinate mismatch; refresh source snapshot')


def acquire(source,frame,maps,fetch,event):
    selected=candidates(source)
    if len(selected)>MAXIMUM_NODES:raise ValueError('Vertical-connection metadata exceeds bounded node budget')
    transform=Transformer.from_crs(4326,frame.world_projection,always_xy=True)
    known={row['id']:row for row in source.get('elements',[]) if row.get('type')=='node'}
    nodes={};receipts=[];missing=[];cache=maps/'VerticalNodes';cache.mkdir(exist_ok=True)
    for identity,coordinate in sorted(selected.items()):
        if identity in known:
            _validate(known[identity],identity,coordinate,transform);nodes[identity]=known[identity];continue
        path=cache/(str(identity)+'.json');receipt_path=path.with_suffix('.receipt.json')
        try:
            data=path.read_bytes();receipt=json.loads(receipt_path.read_text())
            if _digest(data)!=receipt['sha256'] or not 0<=time.time()-receipt['fetchedUTC']<CACHE_SECONDS:raise ValueError('Stale node metadata')
            node=json.loads(data);_validate(node,identity,coordinate,transform);nodes[identity]=node
            receipts.append(dict(receipt,file='VerticalNodes/'+path.name,cached=True))
        except (OSError,ValueError,KeyError,TypeError):missing.append(identity)
    for start in range(0,len(missing),BATCH_SIZE):
        batch=missing[start:start+BATCH_SIZE];encoded=','.join(map(str,batch))
        path=maps/('vertical-nodes-v1-'+_digest(encoded.encode())[:20]+'.json')
        url=API+'?'+urlencode(dict(nodes=encoded))
        try:receipt=fetch(path,url,event,download_timeout=12,max_bytes=1024*1024)
        except Exception as error:
            event('vertical-node-source-retry',provider='OpenStreetMap API',error=str(error))
            points=[selected[identity] for identity in batch]
            bounds=[min(p[1] for p in points)-.00001,min(p[0] for p in points)-.00001,max(p[1] for p in points)+.00001,max(p[0] for p in points)+.00001]
            bbox=','.join(map(str,bounds))
            query=f'[out:json][timeout:12];node(id:{encoded})({bbox});out body;'
            receipt=osm_sources.acquire(path,frame,query,fetch,event,bounds,download_timeout=12,max_bytes=1024*1024)
        rows={row['id']:row for row in json.loads(path.read_text())['elements'] if row.get('type')=='node'}
        if any(identity not in rows for identity in batch):raise ValueError('Incomplete vertical-connection node metadata')
        # Validate the entire batch before publishing any derived node cache.
        for identity in batch:_validate(rows[identity],identity,selected[identity],transform)
        receipts.append(receipt)
        fetched=json.loads(path.with_suffix(path.suffix+'.receipt.json').read_text()).get('fetchedUTC',time.time())
        for identity in batch:
            node=rows[identity];nodes[identity]=node
            data=json.dumps(node,sort_keys=True,separators=(',',':')).encode();target=cache/(str(identity)+'.json')
            derived=dict(url=receipt['url'],sha256=_digest(data),sourceSha256=receipt['sha256'],sourceFile=path.name,fetchedUTC=fetched,recipe=RECIPE)
            temporary=target.with_suffix('.partial');temporary.write_bytes(data);temporary.replace(target)
            meta=target.with_suffix('.receipt.json');temporary=meta.with_suffix('.partial');temporary.write_text(json.dumps(derived));temporary.replace(meta)
    connectors=[interpret_served_floors(node,source) for node in nodes.values() if node.get('tags',{}).get('highway')=='elevator']
    for node in connectors:
        if node.get('servedFloorInterpretation'):
            event('vertical-source-floor-interpreted',nodeId=node['id'],**node['servedFloorInterpretation'])
    result=dict(source,verticalConnections=dict(recipe=RECIPE,nodes=connectors,quality='Mapped floor topology; levels are not measured elevations',sourceReceipts=receipts))
    event('vertical-source-topology',inspectedNodes=len(selected),elevators=len(connectors),cachedNodes=len(selected)-len(missing))
    return result,receipts


def pedestrian_only(tags):
    """Only walking approaches may lose an unresolved lift connection.

    Explicit vehicle permission and all railway approaches retain the strict
    binder. A lift's unknown floor must never weld unrelated road heights.
    """
    if tags.get('railway') or tags.get('highway') not in ('footway','pedestrian','steps','corridor','path'):return False
    vehicle_keys={'vehicle','motor_vehicle','motorcar','motorcycle','hgv','goods','bus','psv','motorroad'}
    return not any(key.split(':',1)[0] in vehicle_keys and value not in ('no','false','0')
                   for key,value in tags.items())


def source_nodes(way,connectors,*,allow_unresolved_pedestrian=False):
    """Return stable floor-qualified identities plus the unchanged raw OSM IDs."""
    raw=way.get('nodes',[]);tags=way.get('tags',{});result=[];evidence=[]
    from bridge_sources import category as transport_category
    if transport_category(way) is None:return raw,[]
    for identity in raw:
        connector=connectors.get(identity)
        if connector is None:result.append(identity);continue
        try:
            floors=levels(tags.get('level'));quality='mapped approach level'
            category='rail' if tags.get('railway') else 'road'
            ground_layer=str(tags.get('layer','0')).strip() in ('0','0.0','-0','+0')
            if not floors and ground_layer and tags.get('bridge','no') in ('no','false','0') and not sampling.is_tunnel(tags,category) and tags.get('highway')!='steps':
                floors={'0'};quality='inferred ground-floor approach; not measured height'
            if len(floors)!=1:raise ValueError('Ambiguous elevator approach level for OSM way '+str(way.get('id')))
            floor=next(iter(floors));interpretation=connector.get('servedFloorInterpretation')
            served=set(interpretation['levels']) if interpretation else levels(connector.get('tags',{}).get('level'))
            if served and floor not in served:raise ValueError('Elevator approach level not served by mapped source node '+str(identity))
        except ValueError as error:
            if not allow_unresolved_pedestrian or not pedestrian_only(tags):raise
            # Keep the approach and every physical crossing check. Only the
            # unproved lift connection is unavailable; no served floor/height
            # is invented and another approach cannot share this identity.
            result.append(str(identity)+'@unresolved-pedestrian-way:'+str(way['id']))
            evidence.append(dict(nodeId=str(identity),wayId=str(way['id']),
                connectionResolved=False,availability='out-of-order',issueCode='pedestrian-lift-floor-unresolved',
                availabilityMeaning='Unavailable in the game; real-world lift condition unknown',
                approachLevelRaw=str(tags.get('level',''))[:256],
                liftServedLevelsRaw=str(connector.get('tags',{}).get('level',''))[:256],
                quality='Walking approach retained; lift connection unavailable; no inferred floor or metric height',
                sourceValidationIssue=str(error),recipe=RECIPE))
            continue
        result.append(str(identity)+'@floor:'+floor)
        row=dict(nodeId=str(identity),level=floor,quality=quality,recipe=RECIPE)
        if interpretation:row['servedFloorInterpretation']=interpretation
        evidence.append(row)
    return result,evidence
