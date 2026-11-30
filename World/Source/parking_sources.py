"""Acquire explicitly mapped parking entrances separately from road geometry.

Way geometry does not contain the tags of its incident nodes. A bounded node
query fills that gap without replacing retained way/building downloads. Only
an exact source-node match, checked in metres, can label a garage component.
"""
import json
from pyproj import Transformer
import osm_sources
import sampling_requirements as sampling
import vertical_connections

RECIPE='osm-parking-entrance-topology-v1'
MAXIMUM_NODES=4096


def for_way(way,metadata):
    nodes=set(way.get('nodes',[]))
    return [dict(nodeId=str(row['id']),tags=row['tags'],recipe=RECIPE,
                 quality='Mapped parking entrance identity; not surveyed clearance or floor height')
            for row in metadata.get('nodes',[]) if row['id'] in nodes]


def acquire(source,frame,maps,prefix,bounds,fetch,event):
    candidates={}
    buried=False
    for way in source.get('elements',[]):
        tags=way.get('tags',{})
        if way.get('type')!='way' or tags.get('highway')!='service':continue
        if sampling.is_tunnel(tags,'road'):buried=True
        nodes=way.get('nodes',[]);geometry=way.get('geometry',[])
        if len(nodes)!=len(geometry):continue
        for node,point in zip(nodes,geometry):
            if isinstance(node,int) and node>0 and point is not None:
                candidates.setdefault(node,(point['lon'],point['lat']))
    if not buried:return source,[]
    bbox=','.join(map(str,bounds))
    query=f'[out:json][timeout:12];node[amenity=parking_entrance]({bbox});out body;'
    path=maps/(prefix+'-parking-entrances-v1.json')
    try:
        receipt=osm_sources.acquire(path,frame,query,fetch,event,bounds,download_timeout=12,max_bytes=2*1024*1024,allow_empty_osm=True)
        rows=json.loads(path.read_text())['elements']
        if not isinstance(rows,list) or len(rows)>MAXIMUM_NODES:raise ValueError('Parking entrance source exceeds bounded node budget')
    except (OSError,ValueError,KeyError,RuntimeError) as error:
        # Optional metadata loss grants no containment permission. The ordinary
        # complete road/terrain/physical checks still run and may refuse a fit.
        event('parking-entrances-unavailable',error=str(error),recipe=RECIPE)
        return dict(source,parkingEntrances=dict(recipe=RECIPE,status='unavailable',nodes=[])),[]
    transform=Transformer.from_crs(4326,frame.world_projection,always_xy=True)
    selected={}
    for node in rows:
        if node.get('type')!='node' or node.get('tags',{}).get('amenity')!='parking_entrance':continue
        identity=node.get('id')
        if identity not in candidates:continue
        vertical_connections._validate(node,identity,candidates[identity],transform)
        selected[identity]={key:node[key] for key in ('type','id','lon','lat','tags')}
    metadata=dict(recipe=RECIPE,status='mapped-nodes-acquired',nodes=[selected[key] for key in sorted(selected)],
                  sourceReceipts=[receipt],quality='Mapped parking entrance topology; not survey elevation or clearance')
    event('parking-entrances-acquired',matchedNodes=len(selected),cached=receipt.get('cached',False),recipe=RECIPE)
    return dict(source,parkingEntrances=metadata),[receipt]
