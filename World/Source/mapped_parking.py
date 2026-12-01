"""Mapped ground-level parking. No inferred footprint, access road or deck.

An unspecified surface uses the explicit generic paved/asphalt assumption;
known unpaved surfaces remain natural terrain. Heights use the final terrain
field and nearby fitted at-grade road edges, not a level slab over a hill.
"""
import math
from functools import lru_cache
import road_layout
import numpy as np
from shapely import constrained_delaunay_triangles,STRtree,get_coordinates,get_num_coordinates
from shapely.geometry import Polygon,LineString,Point,box
from shapely.ops import unary_union

STEP=4.
MAX_CELLS=4096
MAX_RING_VERTICES=8192
MAX_TRIANGLE_VERTICES=196608
PAVED={'asphalt','concrete','concrete:plates','concrete:lanes','paved','paving_stones','sett','cobblestone','chipseal'}

def ground(tags):
    if tags.get('amenity')!='parking':return False
    if tags.get('parking','surface') not in ('surface','open_air'):return False
    if tags.get('location') in ('underground','roof','rooftop','overground'):return False
    if any(str(tags.get(k,'no')).lower() not in ('no','false','0','') for k in ('bridge','tunnel','covered')):return False
    if str(tags.get('layer','0')).strip() not in ('0','0.0',''):return False
    if str(tags.get('level','0')).strip() not in ('0','0.0',''):return False
    if tags.get('building'):return False
    return not tags.get('surface') or tags['surface'] in PAVED

def derive(records,features,buildings,water,terrain,gx,gz):
    out=[];report={'recipe':'mapped-surface-parking1','accepted':0,'omitted':[],'surfaceAssumption':'Missing surface uses generic asphalt, not measured paving. Known unpaved and non-ground parking not paved.'}
    # build_map's production elevation sampler returns one flat value per
    # meshgrid point. Preserve that ordering; helper callers may already supply
    # the same 2D grid. Never reshape a mismatching 2D grid or invent heights.
    gx=np.asarray(gx);gz=np.asarray(gz);terrain=np.asarray(terrain)
    if gx.ndim!=2 or gx.shape!=gz.shape or min(gx.shape)<2:
        raise ValueError('Parking terrain coordinate grid must be a matching 2D meshgrid')
    if terrain.ndim==1 and terrain.size==gx.size:terrain=terrain.reshape(gx.shape)
    elif terrain.ndim!=2 or terrain.shape!=gx.shape:
        raise ValueError('Parking terrain samples do not match the coordinate grid')
    if not np.all(np.isfinite(terrain)) or not np.all(np.isfinite(gx)) or not np.all(np.isfinite(gz)):
        raise ValueError('Parking terrain grid must contain finite source heights and coordinates')
    x0,z0=float(gx[0,0]),float(gz[0,0]);stepx=float(gx[0,1]-x0);stepz=float(gz[1,0]-z0)
    if stepx<=0 or stepz<=0:raise ValueError('Parking terrain grid needs positive coordinate spacing')
    height_candidates=0
    @lru_cache(maxsize=65536)
    def height(x,z):
        nonlocal height_candidates
        fx=np.clip((x-x0)/stepx,0,terrain.shape[1]-1);fz=np.clip((z-z0)/stepz,0,terrain.shape[0]-1)
        ix=min(int(fx),terrain.shape[1]-2);iz=min(int(fz),terrain.shape[0]-2);tx,tz=fx-ix,fz-iz
        y=float((1-tz)*((1-tx)*terrain[iz,ix]+tx*terrain[iz,ix+1])+tz*((1-tx)*terrain[iz+1,ix]+tx*terrain[iz+1,ix+1]))+.03
        best=3.;bound=None
        point=Point(x,z)
        candidates=sorted(road_tree.query(box(x-3,z-3,x+3,z+3))) if road_tree is not None else []
        for candidate in candidates:
            height_candidates+=1
            f,line,paved=roads[int(candidate)]
            distance=paved.distance(point)
            if -.1<=distance<best:
                station=line.project(point);road_y=float(np.interp(station,f['stations'],f['heights']))
                # Large disagreement cannot authorize a hidden elevation/deck jump.
                if abs(road_y-y)<1.5:best=max(0.,distance);bound=road_y
        return y if bound is None else bound+(y-bound)*min(1.,best/3.)
    roads=[];road_shapes=[]
    for f in features:
        if f['category']!='road' or f.get('bridge') or f.get('tunnel') or f.get('layer',0)!=0:continue
        line=f.get('line',LineString(f['xy']))
        footprint=dict(f,line=line,surfaceLine=road_layout.surface_line(dict(f,line=line)))
        paved=road_layout.paved_footprint(footprint)
        roads.append((f,line,paved));road_shapes.append(paved)
    road_tree=STRtree(road_shapes) if road_shapes else None
    obstacles=list(water)+road_shapes
    for b in buildings:
        if b.get('underground') or b.get('layer',0)!=0 or b.get('minHeight',0)>0:continue
        p=Polygon([(p['x'],p['z']) for p in b['points']], [[(p['x'],p['z']) for p in ring['points']] for ring in b.get('holes',[])])
        if p.is_valid:obstacles.append(p)
    obstacle_tree=STRtree(obstacles) if obstacles else None
    # Keep per-park exclusions local; no country-wide polygon union.
    claimed=[]
    for identity,name,tags,polygon in sorted(records,key=lambda r:str(r[0])):
        if not ground(tags):report['omitted'].append({'id':str(identity),'reason':'Not admitted paved ground-level surface'});continue
        if get_num_coordinates(polygon)>MAX_RING_VERTICES:
            report['omitted'].append({'id':str(identity),'reason':'Input-ring vertex budget exceeded'});continue
        if polygon.is_empty or polygon.geom_type not in ('Polygon','MultiPolygon') or not np.all(np.isfinite(get_coordinates(polygon))) or not polygon.is_valid:report['omitted'].append({'id':str(identity),'reason':'Invalid polygon'});continue
        minx,minz,maxx,maxz=polygon.bounds;ix0=math.floor(minx/STEP);iz0=math.floor(minz/STEP);ix1=math.ceil(maxx/STEP);iz1=math.ceil(maxz/STEP)
        if (ix1-ix0)*(iz1-iz0)>MAX_CELLS:report['omitted'].append({'id':str(identity),'reason':'Bounded tessellation cell budget exceeded'});continue
        local=[obstacles[int(i)] for i in sorted(obstacle_tree.query(polygon,predicate='intersects'))] if obstacle_tree is not None else []
        local.extend(p for p in claimed if p.intersects(polygon))
        usable=polygon.difference(unary_union(local)) if local else polygon
        vertices=[];cell_triangles=[];over_budget=False
        for iz in range(iz0,iz1):
            for ix in range(ix0,ix1):
                cell_triangles.extend([len(vertices),0]);cell_begin=len(vertices)
                piece=usable.intersection(box(ix*STEP,iz*STEP,(ix+1)*STEP,(iz+1)*STEP))
                parts=[piece] if piece.geom_type=='Polygon' else getattr(piece,'geoms',[])
                for part in parts:
                    if part.geom_type!='Polygon' or part.area<1e-8:continue
                    for tri in constrained_delaunay_triangles(part).geoms:
                        if tri.area<1e-8:continue
                        if len(vertices)+3>MAX_TRIANGLE_VERTICES:over_budget=True;break
                        for x,z in list(tri.exterior.coords)[:3]:
                            y=height(x,z)
                            if not math.isfinite(y):raise ValueError('Nonfinite mapped parking height')
                            vertices.append(dict(x=float(x),y=y,z=float(z)))
                    if over_budget:break
                if over_budget:break
                cell_triangles[-1]=len(vertices)-cell_begin
            if over_budget:break
        if over_budget:
            report['omitted'].append({'id':str(identity),'reason':'Triangle vertex budget exceeded; whole park omitted'});continue
        if not vertices:report['omitted'].append({'id':str(identity),'reason':'No exposed surface after mapped exclusions'});continue
        # The original polygon/hole boundary remains metadata; rendered triangles
        # additionally exclude road ribbons, water, buildings and duplicate parks.
        source_parts=[polygon] if polygon.geom_type=='Polygon' else list(polygon.geoms)
        outline=[dict(x=x,y=height(x,z),z=z) for x,z in source_parts[0].exterior.coords]
        source_holes=[ring for part in source_parts for ring in part.interiors]
        out.append(dict(id=str(identity),sourceId=str(identity),name=name,surface=tags.get('surface','asphalt'),surfaceSource='mapped' if tags.get('surface') else 'generic-paved-assumption',access=tags.get('access',''),minX=minx,minZ=minz,maxX=maxx,maxZ=maxz,outline=outline,holes=[dict(points=[dict(x=x,y=height(x,z),z=z) for x,z in ring.coords]) for ring in source_holes],vertices=vertices,levelSource='final-terrain-and-nearby-fitted-ground-road',layer=0,cellMinX=ix0,cellMinZ=iz0,cellNx=ix1-ix0,cellNz=iz1-iz0,cellTriangles=cell_triangles))
        claimed.append(usable);report['accepted']+=1
    stats=height.cache_info();report.update(heightSamples=stats.misses,heightCacheHits=stats.hits,heightRoadCandidates=height_candidates,heightMemoCapacity=65536)
    return out,report
