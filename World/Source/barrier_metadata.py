"""Mapped vehicle barriers: authoritative source lines, openings and physical levels.

OSM guard_rail includes crash barriers; jersey_barrier material may be plastic.
https://wiki.openstreetmap.org/wiki/Tag:barrier%3Dguard_rail
https://wiki.openstreetmap.org/wiki/Tag:barrier%3Djersey_barrier
https://wiki.openstreetmap.org/wiki/Tag:barrier%3Dcable_barrier
Missing dimensions below are labelled GAME ESTIMATES, not surveyed standards.
No inferred median, terminal extension, island removal or source-way joining.
"""
import math
from collections import Counter
import numpy as np
from shapely.geometry import Point, LineString, box
from shapely.strtree import STRtree
import road_layout

KINDS={'guard_rail','jersey_barrier','cable_barrier','crash_barrier'}
_FALSE={'','no','false','0'}
OPENINGS={'entrance','gate','lift_gate','swing_gate','sliding_gate'}

def _flag(tags,key):return str(tags.get(key,'no')).lower() not in _FALSE

def _height(feature,point):
    return float(np.interp(feature['line'].project(point),feature['stations'],feature['heights']))

def _running(feature):
    """Running-lane safety envelope from final variable source-station profile."""
    profile=feature.get('laneSections')
    if profile:
        running=dict(feature,laneSections=[dict(s,pavedLeft=min(s['laneEdges']),pavedRight=max(s['laneEdges'])) for s in profile])
        running.pop('_laneFootprintCache',None)
        return road_layout.paved_footprint(running)
    return feature['line'].buffer(feature.get('travelWidth',feature['width'])*.5,cap_style='flat')

def _source_stations(original,points):
    values=[]
    for point in points:
        at=float(original.project(Point(point['x'],point['z'])))
        # A closed-way terminal projects to station zero; retain its absolute
        # terminal distance, so source-phased posts cover the final segment.
        if values and at<values[-1]-.001:
            previous=points[len(values)-1]
            at=values[-1]+math.hypot(point['x']-previous['x'],point['z']-previous['z'])
        values.append(at)
    return values

def _parts(geometry):
    if geometry.geom_type=='LineString':return [geometry]
    return [p for p in getattr(geometry,'geoms',[]) if p.geom_type=='LineString']

class _RoadIndex:
    """Immutable broad-phase envelopes; exact predicates follow each query."""
    def __init__(self,roads,stats):
        self.roads=roads;self.stats=stats
        self.widths={id(f):road_layout.paved_width(f) for f in roads}
        self.radii=[max(12.,self.widths[id(f)]*.5+5) for f in roads]
        envelopes=[]
        for f,radius in zip(roads,self.radii):
            x,z,xx,zz=f['line'].bounds;envelopes.append(box(x-radius,z-radius,xx+radius,zz+radius))
        self.tree=STRtree(envelopes)
    def near(self,point):
        indices=sorted(int(i) for i in self.tree.query(point))
        self.stats['spatialQueries']+=1;self.stats['broadPhaseCandidates']+=len(indices)
        result=[self.roads[i] for i in indices if self.roads[i]['line'].distance(point)<self.radii[i]]
        self.stats['exactCandidates']+=len(result)
        return result

def derive(source,features,transform,origin,bounds,layer,audit=None):
    """Return serializable barriers after final road profiles/physical heights exist.

    Ground association requires a ground road and no competing elevated deck at
    that location. Raised/underground association needs mapped structure/layer
    evidence or actual shared source nodes, never XZ proximity alone. Ambiguous
    physical heights are omitted. Mapped ways remain separate, including gaps.
    """
    stats=Counter()
    mapped_rows=[r for r in source.get('elements',[]) if r.get('type')=='way' and r.get('tags',{}).get('barrier') in KINDS]
    if not mapped_rows:
        if audit is not None:audit.update(sourceWays=0,emittedWays=0,emittedPieces=0,spatialQueries=0,broadPhaseCandidates=0)
        return []
    roads=[f for f in features if f['category']=='road']
    if not roads:return []
    road_index=_RoadIndex(roads,stats)
    envelopes={}
    envelope=box(*bounds);output=[];seen=set()
    opening_nodes={str(row['id']):row for row in source.get('elements',[]) if row.get('type')=='node' and row.get('tags',{}).get('barrier') in OPENINGS}
    for row in mapped_rows:
        tags=row.get('tags',{});kind=tags.get('barrier')
        if row.get('type')!='way' or kind not in KINDS or row.get('id') in seen:continue
        seen.add(row['id']);stats['sourceWays']+=1;geometry=row.get('geometry',[])
        if len(geometry)<2 or any(not p or 'lon' not in p or 'lat' not in p for p in geometry):stats['invalidGeometryWays']+=1;continue
        coordinates=[tuple(np.asarray(transform.transform(p['lon'],p['lat']),float)-origin) for p in geometry]
        if any(not all(math.isfinite(v) for v in p) for p in coordinates):continue
        original=LineString(coordinates)
        if original.length<.05:continue
        nodes=['osm:'+str(n) for n in row.get('nodes',[])]
        mapped_height=road_layout.metres(tags.get('height'));height=mapped_height or (.85 if kind=='jersey_barrier' else .75)
        mapped_width=road_layout.metres(tags.get('width'));width=mapped_width or (.55 if kind=='jersey_barrier' else .15)
        # Reject malformed massive objects rather than silently scaling them.
        if not .15<=height<=3 or not .03<=width<=2:stats['invalidDimensionWays']+=1;continue
        material=tags.get('material','concrete' if kind=='jersey_barrier' else 'steel')
        pieces=[];opened=original
        for node in row.get('nodes',[]):
            opening=opening_nodes.get(str(node))
            if opening is None:continue
            # The shared OSM node is positive opening topology. Keep gates and
            # refuge entrances passable; never remove nearby islands/asphalt.
            position=Point(np.asarray(transform.transform(opening['lon'],opening['lat']),float)-origin)
            gap=road_layout.metres(opening.get('tags',{}).get('width')) or 3.
            opened=opened.difference(position.buffer(min(20.,gap)*.5))
        for clipped in _parts(opened.intersection(envelope)):
            # Original vertices plus metre-spaced samples bound height/road
            # association and footprint decisions along curved source geometry.
            stations=sorted(set([0.,clipped.length]+[clipped.project(Point(p)) for p in clipped.coords]+list(np.arange(0.,clipped.length,1.))))
            for sa,sb in zip(stations,stations[1:]):
                if sb-sa<.001:continue
                a=clipped.interpolate(sa);b=clipped.interpolate(sb);p=clipped.interpolate((sa+sb)*.5)
                near=road_index.near(p)
                candidates=[]
                for f in near:
                    ft=f.get('tags',{});shared=bool(set(nodes)&set(f.get('sourceNodeIds',[])))
                    if 'layer' in tags and layer(tags)!=f.get('layer',0):continue
                    if 'level' in tags and tags['level']!=ft.get('level',''):continue
                    if 'bridge' in tags and _flag(tags,'bridge')!=bool(f.get('bridge')):continue
                    if 'tunnel' in tags and _flag(tags,'tunnel')!=bool(f.get('tunnel')):continue
                    raised=bool(f.get('bridge') or f.get('tunnel') or f.get('layer',0)!=0)
                    evidence=shared or ('layer' in tags and layer(tags)==f.get('layer',0)) or (_flag(tags,'bridge') and f.get('bridge')) or (_flag(tags,'tunnel') and f.get('tunnel'))
                    if raised and not evidence:continue
                    if not raised and (_flag(tags,'bridge') or _flag(tags,'tunnel') or layer(tags)!=0):continue
                    if not evidence and any((other.get('bridge') or other.get('tunnel') or other.get('layer',0)!=0) and other['line'].distance(p)<road_index.widths[id(other)]*.5+2 for other in near):continue
                    candidates.append((f,'source topology' if shared else 'mapped level/structure' if evidence else 'unambiguous ground road'))
                def score(item):
                    line=item[0]['line'];at=line.project(p)
                    lo=line.interpolate(max(0.,at-1));hi=line.interpolate(min(line.length,at+1))
                    dx,dz=hi.x-lo.x,hi.y-lo.y;bx,bz=b.x-a.x,b.y-a.y
                    alignment=abs(dx*bx+dz*bz)/max(1.e-9,math.hypot(dx,dz)*math.hypot(bx,bz))
                    return (line.distance(p)+10*(1-alignment),str(item[0]['id']))
                candidates.sort(key=score)
                if not candidates:stats['unassociatedMetreSegments']+=1;continue
                f,association=candidates[0];y=_height(f,p)
                if any(abs(_height(other,p)-y)>1 for other,_ in candidates if other['line'].distance(p)<f['line'].distance(p)+1):stats['ambiguousHeightMetreSegments']+=1;continue
                segment=LineString([a,b]);safe=segment
                # Preserve islands and legal junction/refuge openings by clipping
                # only the barrier itself out of actual same-level running lanes.
                for other in near:
                    if abs(_height(other,p)-y)<1:
                        if id(other) not in envelopes:envelopes[id(other)]=_running(other)
                        safe=safe.difference(envelopes[id(other)].buffer(width*.5+.08))
                # Existing generated bridge edge protects this same line. Leave
                # its established bridge/deck safeguards and collider ownership.
                if f.get('bridge'):
                    edge=road_layout.paved_footprint(f).boundary
                    if edge.distance(p)<.45 and not any(other is not f and road_layout.paved_footprint(other,.6).covers(p) and abs(_height(other,p)-y)<.75 for other in near):stats['existingBridgeEdgeMetreSegments']+=1;continue
                if safe.length<segment.length-.001:stats['runningLaneClippedMetreSegments']+=1
                for part in _parts(safe):
                    if part.length<.02:continue
                    points=[dict(x=float(x),y=_height(f,Point(x,z)),z=float(z)) for x,z in part.coords]
                    if pieces and pieces[-1][0] is f and math.dist((pieces[-1][2][-1]['x'],pieces[-1][2][-1]['z']),(points[0]['x'],points[0]['z']))<1.e-5:
                        pieces[-1][2].extend(points[1:])
                    else:pieces.append((f,association,points))
        for index,(f,association,points) in enumerate(pieces):
            xs=[p['x'] for p in points];zs=[p['z'] for p in points]
            first=(points[0]['x'],points[0]['z']);last=(points[-1]['x'],points[-1]['z'])
            output.append(dict(id='barrier:'+str(row['id'])+':'+str(index),sourceWay=str(row['id']),roadSourceId=str(f['sourceId']),kind=kind,material=material,heightSource='mapped height' if mapped_height else 'estimated game height',association=association,provenance='mapped OSM barrier='+kind,mapped=True,height=float(height),width=float(width),layer=int(f.get('layer',0)),points=points,sourceStations=_source_stations(original,points),sourceNodeIds=nodes,startNodeId=nodes[0] if nodes else '',endNodeId=nodes[-1] if nodes else '',startClipped=math.dist(first,coordinates[0])>.01,endClipped=math.dist(last,coordinates[-1])>.01,minX=min(xs),maxX=max(xs),minZ=min(zs),maxZ=max(zs)))
    stats['emittedPieces']=len(output);stats['emittedWays']=len({item['sourceWay'] for item in output})
    if audit is not None:audit.update(stats)
    return output
