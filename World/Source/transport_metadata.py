"""Source-bound transport controls and explicitly approximate rail envelopes.

Vehicle examples are not national loading gauges. Route values take precedence;
unknown routes retain a conservative labelled fallback, never certified clearance.
"""
import math
import json
import re
import numpy as np
from shapely.geometry import Point
import road_layout

VEHICLES={
 'GB':(2.72,3.915,'TfW Class231 vehicle-change notice, 2022'),
 'CH':(2.88,4.260,'Stadler BLS FLIRT FBLS0822e, 2022'),
}

def motorcar_routing(tags):
    """Specific car permission overrides broader vehicle/access restrictions.

    This controls navigation only. Restricted streets keep their source and
    geometry; bus permission alone does not permit an ordinary private car.
    Conditional access remains source evidence, without inventing a permit.
    """
    for key in ('motorcar','motor_vehicle','vehicle','access'):
        value=str(tags.get(key,'')).strip().lower()
        if value in ('no','private'):
            return dict(motorcarRoutingForbidden=True,motorcarAccessSource=key+'='+value)
        if value in ('yes','designated','permissive','official','destination','customers','delivery'):
            return dict(motorcarRoutingForbidden=False,motorcarAccessSource=key+'='+value)
    return dict(motorcarRoutingForbidden=False,motorcarAccessSource='No unconditional motorcar prohibition mapped')

def railway(tags,country):
    country=country.upper().replace('UK','GB').split('-')[0]
    width,height,source=VEHICLES.get(country,(3.4,4.8,'unknown-country game estimate'))
    electrified=tags.get('electrified','unknown')
    overhead='contact_line' in electrified.split(';')
    # Network Rail South Wales electrification FAQ specifies 4.7m contact wire.
    # Movement/structural margins below are game approximations, not standards.
    wire=4.7 if country=='GB' else max(5.3,height+.5)
    mapped_wire=road_layout.metres(tags.get('contact_line:height'))
    if mapped_wire:wire=mapped_wire
    clearance=max(height+.5,wire+.9 if overhead else 0.,5.6 if country=='GB' else 6.)
    mapped=road_layout.metres(tags.get('maxheight:physical'))
    if mapped:clearance=mapped
    return dict(electrified=electrified,voltage=tags.get('voltage',''),frequency=tags.get('frequency',''),
        contactLineType=tags.get('electrified:contact_line',''),gauge=tags.get('gauge',''),
        loadingGauge=tags.get('loading_gauge',''),railClearanceHeight=clearance,
        railClearanceWidth=max(width+.8,4.2),
        railClearanceSource=('mapped physical clearance' if mapped else source+'; route gauge unavailable, estimated margins/fallback'))



def national_speed(tags,direction=1):
    """UK NSL identity, distinct from an equal numeric local restriction.

    An explicit directional numeric limit overrides a way-wide NSL source.
    Direction follows normalized geometry, including reversed oneway=-1 ways.
    """
    suffix='forward' if direction==1 else 'backward'
    if tags.get('oneway')=='-1':suffix='backward' if suffix=='forward' else 'forward'
    directed='maxspeed:'+suffix
    raw=str(tags.get(directed,tags.get('maxspeed',''))).strip().lower()
    markers={'gb:nsl','gb:nsl_single','gb:nsl_dual'}
    if raw in markers:return True
    source=tags.get('source:maxspeed:'+suffix,tags.get('maxspeed:type:'+suffix,''))
    if directed in tags and not source:return False
    marker=str(source or tags.get('maxspeed:type','') or tags.get('source:maxspeed','')).strip().lower()
    if marker not in markers:return False
    try:mph=float(raw.replace('mph','').strip())
    except ValueError:return False
    return mph==(70 if marker=='gb:nsl_dual' else 60) if marker!='gb:nsl' else mph in (60,70)

def controls(source,features,transform,origin):
    roads=[f for f in features if f['category']=='road']
    for f in roads:
        tags=f['tags'];f['controls']=[]
        f['turnLanes']=tags.get('turn:lanes:forward',tags.get('turn:lanes',''))
        f['turnLanesBackward']=tags.get('turn:lanes:backward','')
        if tags.get('oneway')=='-1':
            f['turnLanes']=tags.get('turn:lanes:backward',tags.get('turn:lanes',''))
            f['turnLanesBackward']=tags.get('turn:lanes:forward','')
    signal_tags={}
    def add(f,identity,kind,station,direction,value='',crossing=''):
        station=float(np.clip(station,0,f['stations'][-1]));p=f['line'].interpolate(station)
        a=f['line'].interpolate(max(0,station-1));b=f['line'].interpolate(min(f['line'].length,station+1))
        dx,dz=b.x-a.x,b.y-a.y;length=max(.0001,math.hypot(dx,dz))
        group=identity
        f['controls'].append(dict(id=f['sourceId']+':'+str(identity)+':'+str(direction)+':'+kind,kind=kind,group=str(group),
            station=station,direction=direction,value=str(value),crossing=crossing,
            _signalSourceTags=signal_tags.get(str(identity),{}),
            _signalSourceAttached='osm:'+str(identity) in f.get('sourceNodeIds',[]),
            _signalCrossing=kind=='traffic_signals' and crossing not in ('','unknown','no','unmarked'),
            x=p.x,y=float(np.interp(station,f['stations'],f['heights'])),z=p.y,dx=dx/length*direction,dz=dz/length*direction))
    for element in source.get('elements',[]):
        if element.get('type')!='node':continue
        tags=element.get('tags',{});kind=tags.get('highway','');sign=tags.get('traffic_sign','')
        if kind not in ('traffic_signals','stop','give_way','crossing') and not sign:continue
        if tags.get('traffic_signals') in ('blinker','stop'):kind='stop'
        if tags.get('crossing')=='no':continue
        signal_tags[str(element['id'])]=tags
        xy=np.asarray(transform.transform(element['lon'],element['lat']))-origin;p=Point(xy)
        candidates=[f for f in roads if 'osm:'+str(element['id']) in f.get('sourceNodeIds',[])]
        if not candidates:
            candidates=sorted(roads,key=lambda f:f['line'].distance(p))[:1]
            if not candidates or candidates[0]['line'].distance(p)>12:continue
        # Shared intersection nodes apply to every connected approach, never to
        # a grade-separated road selected merely by nearest horizontal distance.
        for f in candidates:
            station=f['line'].project(p)
            direction=tags.get('traffic_signals:direction',tags.get('stop:direction',tags.get('direction','')))
            dirs=[1] if f['oneway'] else [1,-1]
            # Geometry was reversed for oneway=-1; explicit node direction must follow it.
            if f['tags'].get('oneway')=='-1':direction={'forward':'backward','backward':'forward'}.get(direction,direction)
            if direction in ('forward','backward'):dirs=[1 if direction=='forward' else -1]
            elif kind in ('give_way','stop') and len(candidates)==1:dirs=[-1 if station<f['line'].length*.5 else 1]
            if f['oneway']:dirs=[d for d in dirs if d==1]
            for d in dirs:
                if kind in ('traffic_signals','stop','give_way') and ((d==1 and station<.01) or (d==-1 and station>f['line'].length-.01)):continue
                if kind in ('traffic_signals','stop','give_way','crossing'):
                    crossing=tags.get('crossing:markings',tags.get('crossing_ref',tags.get('crossing','unknown')))
                    add(f,element['id'],kind,station,d,crossing=crossing)
                    if kind=='crossing' and (tags.get('crossing')=='traffic_signals' or tags.get('crossing:signals')=='yes'):add(f,element['id'],'traffic_signals',station,d,crossing=crossing)
                # Named international signs; numeric national codes remain source data
                # until an explicit national catalogue entry exists.
                elif sign in ('stop','give_way','no_entry'):add(f,element['id'],sign,station,d)
    for f in roads:
        t=f['tags']
        for d in ([1] if f['oneway'] else [1,-1]):
            key='maxspeed:forward' if d==1 else 'maxspeed:backward'
            if t.get('oneway')=='-1':key='maxspeed:backward' if d==1 else 'maxspeed:forward'
            value=t.get(key,t.get('maxspeed',''))
            if value and value not in ('signals','variable','none'):add(f,f['sourceId']+':speed:'+str(d),'speed',0 if d==1 else f['line'].length,d,'national' if national_speed(t,d) else value)
        if f['oneway'] and not f['roundabout']:
            add(f,f['sourceId']+':oneway','oneway',min(12,f['line'].length*.25),1)
            add(f,f['sourceId']+':entry','no_entry',f['line'].length,-1)

    _resolve_signal_approaches(roads)
    _mapped_signal_stops(source,roads,transform,origin,signal_tags)


def _resolve_signal_approaches(roads):
    """Bind heads only through a shared source junction and incoming arm.

    Proximity bounds the search along a connected way; it is never sufficient
    to merge controllers. Split-only nodes, unknown topology and separate
    pedestrian crossings retain independent stopping semantics.
    """
    nodes={}
    for road in roads:
        for i,node in enumerate(road.get('sourceNodeIds',[])):
            if str(node).startswith('osm:'):
                nodes.setdefault(node,[]).append((road,i))
    junctions={}
    for node,items in nodes.items():
        for road,index in items:
            height=float(road['heights'][index]);arms=[];directions=[]
            for other,j in items:
                if abs(float(other['heights'][j])-height)>1.5:continue
                for sign in (-1,1):
                    k=j+sign
                    if k<0 or k>=len(other['xy']):continue
                    vector=np.asarray(other['xy'][k])-np.asarray(other['xy'][j]);length=float(np.linalg.norm(vector))
                    if length<.001:continue
                    vector=vector/length
                    arms.append((other,j,sign,vector))
                    if not any(float(np.dot(vector,d))>.94 for d in directions):directions.append(vector)
            if len(directions)>=3:junctions.setdefault(id(road),[]).append((node,index,arms))
    buckets={}
    for road in roads:
        for c in road['controls']:
            if c['kind']!='traffic_signals':continue
            c['signalSecondary']=False;c['signalStopOnly']=False
            c['signalApproach']=c['id'];c['phaseDx']=c['dx'];c['phaseDz']=c['dz']
            if c.get('_signalCrossing'):continue
            forward=np.array([c['dx'],c['dz']]);best=None
            for node,index,arms in junctions.get(id(road),[]):
                station=float(road['stations'][index]);distance=abs(c['station']-station)
                if distance>45:continue
                incoming=max(arms,key=lambda arm:-float(np.dot(arm[3],forward)))
                alignment=-float(np.dot(incoming[3],forward))
                if alignment<.7:continue
                score=(distance,-alignment,str(node))
                if best is None or score<best[0]:best=(score,node,incoming,arms)
            if best is None:continue
            _,node,arm,arms=best;owner,index,away,vector=arm;direction=-away
            crossing_widths=[float(other.get('width',7)) for other,_,_,outgoing in arms if abs(float(np.dot(vector,outgoing)))<.7]
            c['_signalEntryOffset']=max(3.,max(crossing_widths,default=float(owner.get('width',7)))*.5+1.)
            approach=str(node)+':'+owner['sourceId']+':'+str(direction)
            c['group']=str(node);c['signalApproach']=approach
            c['phaseDx']=-float(vector[0]);c['phaseDz']=-float(vector[1])
            buckets.setdefault(approach,[]).append((road,c,owner,index,direction))
    for approach,heads in buckets.items():
        owner,index,direction=heads[0][2:]
        junction_station=float(owner['stations'][index])
        upstream=[(road,c) for road,c,_,_,_ in heads if road is owner and (c['station']-junction_station)*direction<=.01]
        for _,c,_,_,_ in heads:c['signalSecondary']=True
        if upstream:
            _,primary=min(upstream,key=lambda item:item[1]['station']*direction)
            primary['signalSecondary']=False
        else:
            # Far-side heads retain their mapped positions. A separate line-only
            # control belongs to the incoming way, so AI can stop before entering.
            offset=max(float(c.get('_signalEntryOffset',4.5)) for _,c,_,_,_ in heads)
            station=float(np.clip(junction_station-direction*offset,0,owner['stations'][-1]))
            if abs(station-junction_station)<.5:
                # A clipped incoming arm cannot safely invent a remote stop.
                # Keep the mapped controls independent until complete topology.
                for _,c,_,_,_ in heads:c['signalSecondary']=False
                continue
            p=owner['line'].interpolate(station);primary=dict(heads[0][1])
            a=owner['line'].interpolate(max(0,station-1));b=owner['line'].interpolate(min(owner['line'].length,station+1))
            dx,dz=b.x-a.x,b.y-a.y;length=max(.0001,math.hypot(dx,dz))
            primary.update(id='signal-stop:'+approach,station=station,direction=direction,
                x=p.x,y=float(np.interp(station,owner['stations'],owner['heights'])),z=p.y,
                dx=dx/length*direction,dz=dz/length*direction,signalSecondary=False,signalStopOnly=True)
            owner['controls'].append(primary)
    for road in roads:
        for c in road['controls']:
            c.pop('_signalCrossing',None);c.pop('_signalEntryOffset',None)



def _signal_movements(tags,road,direction):
    """Explicit per-head applicability; lane arrows never imply a head's scope."""
    suffix='forward' if direction==1 else 'backward'
    if road['tags'].get('oneway')=='-1':suffix='backward' if suffix=='forward' else 'forward'
    raw={k:str(v) for k,v in tags.items() if k=='traffic_signals:turn' or k.startswith('traffic_signals:turn:')}
    keys=['traffic_signals:turn:'+mode+':'+suffix for mode in ('motor_vehicle','vehicle')]
    keys += ['traffic_signals:turn:'+suffix+':'+mode for mode in ('motor_vehicle','vehicle')]
    keys += ['traffic_signals:turn:'+suffix,'traffic_signals:turn:motor_vehicle','traffic_signals:turn:vehicle','traffic_signals:turn']
    value=next((raw[k] for k in keys if k in raw),'')
    tokens=set(re.split(r'[;|]',value.strip().lower()))
    recognized={'left','through','right','reverse'}
    # A mixed/unrecognized value cannot safely narrow a generic controller.
    movements=';'.join(x for x in ('left','through','right','reverse') if x in tokens) if tokens and tokens<=recognized else ''
    return movements,json.dumps(raw,sort_keys=True,separators=(',',':')) if raw else ''


def _mapped_signal_stops(source,roads,transform,origin,signal_tags):
    """Bind mapped paint through shared source nodes, never nearest XZ roads.

    Unknown/bidirectional paint and competing lines remain labelled fallbacks.
    Offsets use normalized source-way left-negative/right-positive coordinates.
    """
    elements=source.get('elements',[]);node_tags={str(e['id']):e.get('tags',{}) for e in elements if e.get('type')=='node'}
    records={id(f):[] for f in roads}
    membership={}
    for f in roads:
        for node in f.get('sourceNodeIds',[]):membership.setdefault(str(node),[]).append(f)
    junction_nodes={node for node,fs in membership.items() if len({f['sourceId'] for f in fs})>1}
    def level_ok(tags,f):
        rt=f.get('tags',{})
        return all(k not in tags or str(tags[k])==str(rt.get(k,{'layer':'0','bridge':'no','tunnel':'no'}[k])) for k in ('layer','bridge','tunnel'))
    def signal_owned(tags):
        return tags.get('highway')=='traffic_signals' or (tags.get('highway')=='crossing' and (tags.get('crossing')=='traffic_signals' or tags.get('crossing:signals')=='yes'))
    for e in elements:
        t=e.get('tags',{})
        if t.get('road_marking')!='stop_line' or e.get('type') not in ('node','way'):continue
        refs=['osm:'+str(e['id'])] if e['type']=='node' else ['osm:'+str(n) for n in e.get('nodes',[])]
        owners={id(f):f for n in refs for f in membership.get(n,[]) if level_ok(t,f)}
        # Shared intersection paint cannot choose among multiple source roads.
        if len({f['sourceId'] for f in owners.values()})!=1:continue
        for f in owners.values():
            shared=set(refs)&set(f.get('sourceNodeIds',[]))
            if not shared:continue
            if e['type']=='node':coords=[np.asarray(transform.transform(e['lon'],e['lat']))-origin]
            else:coords=[np.asarray(transform.transform(p['lon'],p['lat']))-origin for p in e.get('geometry',[])]
            if not coords:continue
            # Use the actual source intersection, not a projected remote endpoint.
            indexes=[i for i,n in enumerate(f['sourceNodeIds']) if n in shared]
            if len(indexes)!=1:continue
            station=float(f['stations'][indexes[0]])
            direction=t.get('direction','')
            linked=[node_tags.get(n.removeprefix('osm:'),{}) for n in shared]
            ownership=[t]+linked
            # Paint explicitly belonging to signs or railway gates is not a
            # nearby traffic signal's stop. Explicit signal-owned crossings
            # remain eligible rather than excluding all crossing paint.
            if any(nt.get('highway') in ('stop','give_way') or nt.get('traffic_sign') in ('stop','give_way') for nt in ownership):continue
            if any(nt.get('railway')=='level_crossing' for nt in ownership) and not any(signal_owned(nt) for nt in ownership):continue
            if direction not in ('forward','backward'):
                ds={nt.get('traffic_signals:direction',nt.get('direction','')) for nt in linked if signal_owned(nt)}
                if len(ds)==1:direction=next(iter(ds))
            if f['tags'].get('oneway')=='-1':direction={'forward':'backward','backward':'forward'}.get(direction,direction)
            d=1 if direction=='forward' else -1 if direction=='backward' else 1 if f['oneway'] else 0
            if not d or (f['oneway'] and d!=1):continue
            bounded=False;left=right=0.
            if len(coords)>=2:
                p=f['line'].interpolate(station);a=f['line'].interpolate(max(0,station-.5));b=f['line'].interpolate(min(f['line'].length,station+.5))
                tangent=np.array([b.x-a.x,b.y-a.y]);length=float(np.linalg.norm(tangent))
                if length<.001:continue
                tangent/=length;normal=np.array([tangent[1],-tangent[0]])
                offsets=[float(np.dot(q-np.array([p.x,p.y]),normal)) for q in coords]
                longitudinal=[abs(float(np.dot(q-np.array([p.x,p.y]),tangent))) for q in coords]
                if max(longitudinal)>2. or max(offsets)-min(offsets)<.25:continue
                left=min(offsets);right=max(offsets);bounded=True
            records[id(f)].append(dict(station=station,direction=d,source='osm:'+e['type']+':'+str(e['id']),bounded=bounded,left=left,right=right,shared=shared))
    for f in roads:
        signals=[c for c in f['controls'] if c['kind']=='traffic_signals']
        for c in signals:
            tags=c.pop('_signalSourceTags',{})
            c['signalMovements'],c['signalApplicabilitySource']=_signal_movements(tags,f,c['direction'])
            c.update(signalStopMapped=False,signalStopX=c['x'],signalStopY=c['y'],signalStopZ=c['z'],signalStopStation=c['station'],signalStopSource='fallback:head-or-inferred',signalStopBounded=False,signalStopLeft=0.,signalStopRight=0.)
            attached=c.pop('_signalSourceAttached',False)
            if not attached or not level_ok(tags,f):
                c['signalStopSource']='unsupported:head-topology-or-level'
                continue
            candidates=[]
            for r in records[id(f)]:
                if r['direction']!=c['direction'] or abs(r['station']-c['station'])>35:continue
                # Crossing a source junction to reach paint would merge close intersections.
                if any(n in junction_nodes and min(r['station'],c['station'])+.01<float(f['stations'][i])<max(r['station'],c['station'])-.01 for i,n in enumerate(f.get('sourceNodeIds',[]))):continue
                # A repeater's explicitly shared line may serve the existing
                # primary only within exactly the same source/direction/approach.
                linked_heads={n.removeprefix('osm:') for n in r['shared'] if signal_owned(node_tags.get(n.removeprefix('osm:'),{}))}
                if linked_heads and not any(':'+n+':' in c['id'] for n in linked_heads):
                    linked_controls=[other for other in signals if other['direction']==c['direction'] and any(':'+n+':' in other['id'] for n in linked_heads)]
                    approach=c.get('signalApproach')
                    if not approach or not linked_controls or any(other.get('signalApproach')!=approach for other in linked_controls):continue
                # Independent heads on the same source way retain separate lines.
                competitors=[other for other in signals if other is not c and other['direction']==c['direction'] and other.get('signalApproach')!=c.get('signalApproach') and abs(other['station']-r['station'])<=abs(c['station']-r['station'])+.01]
                if competitors:continue
                candidates.append(r)
            if len(candidates)!=1:
                if candidates:c['signalStopSource']='ambiguous:mapped-stop-lines'
                continue
            r=candidates[0];station=r['station'];p=f['line'].interpolate(station)
            c.update(signalStopMapped=True,signalStopX=p.x,signalStopY=float(np.interp(station,f['stations'],f['heights'])),signalStopZ=p.y,signalStopStation=station,signalStopSource=r['source'],signalStopBounded=r['bounded'],signalStopLeft=r['left'],signalStopRight=r['right'])

    for f in roads:
        for c in f['controls']:
            c.pop('_signalSourceTags',None);c.pop('_signalSourceAttached',None)
    # Runtime owns one effective stop per approach. Differing explicit lane/head
    # lines cannot be collapsed onto that owner's station or unioned over islands.
    approaches={}
    for f in roads:
        for c in f['controls']:
            if c['kind']=='traffic_signals' and c.get('signalApproach'):
                approaches.setdefault(c['signalApproach'],[]).append(c)
    for heads in approaches.values():
        mapped=[c for c in heads if c.get('signalStopMapped')]
        if len(mapped)<2:continue
        first=mapped[0]
        differing=any(abs(c['signalStopX']-first['signalStopX'])>.1 or abs(c['signalStopY']-first['signalStopY'])>.1 or abs(c['signalStopZ']-first['signalStopZ'])>.1 or c['signalStopBounded']!=first['signalStopBounded'] or abs(c['signalStopLeft']-first['signalStopLeft'])>.1 or abs(c['signalStopRight']-first['signalStopRight'])>.1 for c in mapped[1:])
        if differing:
            for c in heads:c.update(signalStopMapped=False,signalStopBounded=False,signalStopSource='unsupported:distinct-approach-stop-lines')
