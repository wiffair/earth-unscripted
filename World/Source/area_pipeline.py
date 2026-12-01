"""Prepare one reusable 1,536 m core with a 256 m source/context halo.

The worker owns all mutations. Public input files are immutable cache entries;
prepared JSON is committed atomically only after finite-data/clearance/seam
checks. BNG X/Z metres share the first prototype's origin (321000,197000).
This module never starts the game or reads/writes careers/preferences.
"""
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
import hashlib
import io
import heapq
import importlib.util
import json
import math
import ssl
import time
import urllib.parse
import urllib.request
import zipfile
import certifi
import os
import shutil
import errno
if os.name == 'nt':
    import msvcrt
else:
    import fcntl
import numpy as np
from pyproj import Transformer
from shapely.geometry import LineString, Point, box
from region_frame import RegionFrame,british_grid_tile
import elevation_provider
import os_openmap_buildings
import international_buildings
import sampling_requirements as sampling
import osm_sources

ROOT=Path(__file__).resolve().parent
CORE_METRES=1536
HALO_METRES=768
ORIGIN=np.array([321000.,197000.])
DOWNLOAD_LIMIT=32*1024*1024
CACHE_FORMAT='LiveWorldArea1'
OSM_MAX_AGE_SECONDS=30*24*60*60
PREPARED_CACHE_LIMIT_BYTES=512*1024*1024
RAW_CACHE_LIMIT_BYTES=1024*1024*1024


def link_cached_source(target, source):
    """Reference public cache inputs without Windows symlink privileges.

    Work and Raw share a cache volume. NTFS hard links need no elevation;
    copying is a fallback for other filesystems. Work references are released
    in prepare's finally block, so they cannot evade the raw-cache disk budget.
    """
    if os.name == 'nt':
        try:
            os.link(source, target)
        except OSError:
            shutil.copy2(source, target)
    else:
        target.symlink_to(source.resolve())


def clear_work_sources(directory):
    if directory.exists():
        for reference in directory.iterdir():
            if reference.is_file() or reference.is_symlink():
                reference.unlink()


def acquire_cache_lease(lease):
    """Hold an OS-released cross-process lease on Mac or Windows.

    Windows locks the first byte; ensure it exists before retrying contention.
    Closing the owning file releases either platform's lock, including crashes.
    """
    if os.name != 'nt':
        fcntl.flock(lease.fileno(), fcntl.LOCK_EX)
        return
    lease.seek(0, 2)
    if lease.tell() == 0:
        lease.write(b'\0')
        lease.flush()
    while True:
        lease.seek(0)
        try:
            msvcrt.locking(lease.fileno(), msvcrt.LK_NBLCK, 1)
            return
        except OSError as error:
            if error.errno not in (errno.EACCES, errno.EAGAIN, errno.EDEADLK):
                raise
            time.sleep(.1)


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def atomic_json(path,value):
    temporary=path.with_suffix(path.suffix+'.partial')
    temporary.write_text(json.dumps(value,separators=(',',':')))
    temporary.replace(path)


def generator_identity(frame=None,os_buildings=False):
    digest=hashlib.sha256()
    for name in ['area_pipeline.py','osm_sources.py','bridge_sources.py','vertical_connections.py','parking_sources.py','optional_areas.py','os_openmap_buildings.py','international_buildings.py','build_map.py','canopy.py','gradient_planning.py','profile_safety.py','profile_l1.py','tunnel_profiles.py','convex_extrema.py','lane_transitions.py','road_layout.py','barrier_metadata.py','median_barriers.py','railway_furniture.py','source_topology.py','transport_metadata.py','elevation_provider.py','coarse_provider.py','sampling_requirements.py','structure_mouths.py','surface_portals.py','region_frame.py','osm_areas.py','mapped_parking.py','street_lighting.py','Sources/welsh-lidar-catalogue-bbox.geojson','WorldData/clearances.py','WorldData/clearance-evidence.json']:
        digest.update((ROOT/name).read_bytes())
    digest.update((ROOT/'official_osm_map.py').read_bytes())
    # Missing optional source support has its own identity and explicit OSM
    # fallback; it must not prevent the unchanged road worker from starting.
    for name in ['OSData/uk_os_OSTN15_NTv2_OSGBtoETRS.tif','OSData/OSTN15-source.json','Sources/uk-countries-2024.geojson']:
        path=ROOT/name
        digest.update(path.read_bytes() if path.is_file() else ('missing:'+name).encode())
    digest.update(json.dumps((frame or RegionFrame.load()).identity(),sort_keys=True).encode())
    digest.update(b"|os-buildings:on" if os_buildings else b"|os-buildings:off")
    return digest.hexdigest()


def incomplete_osm_geometry(parsed,geographic_bounds=None):
    """Reject missing in-region nodes; ignore demonstrably remote extract ways.

    Some regional extracts return incomplete ways wholly outside the requested
    box. Their complete published bounds prove they cannot affect this core.
    A missing/overlapping bound does not establish safety and triggers fallback.
    Bounds use Overpass order: south, west, north, east, in degrees.
    """
    failures=[]
    for element in parsed.get('elements',[]):
        if not any(point is None for point in element.get('geometry',[])):continue
        tags=element.get('tags',{})
        if not (tags.get('highway') or tags.get('railway')) and (tags.get('amenity')=='parking' or tags.get('landuse')=='forest' or tags.get('natural') in ('wood','water')):continue
        bounds=element.get('bounds')
        if bounds and geographic_bounds:
            south,west,north,east=geographic_bounds
            if bounds['maxlat']<south or bounds['minlat']>north or bounds['maxlon']<west or bounds['minlon']>east:continue
        failures.append(element.get('id'))
    return failures


def fetch(path,url,event,body=None,geographic_bounds=None,max_bytes=DOWNLOAD_LIMIT,content_type=None,allow_empty_osm=False,download_timeout=35,city_hint=None,cache_only=False,require_empty_osm_metadata=False):
    """Bounded TLS download; cache hits never open a network connection."""
    started=time.perf_counter()
    receipt_path=path.with_suffix(path.suffix+'.receipt.json')
    body_identity=hashlib.sha256(body).hexdigest() if body is not None else None
    cached=path.exists() and receipt_path.exists()
    if cached:
        previous=json.loads(receipt_path.read_text())
        cached=previous['url']==url and previous['sha256']==sha(path) and previous.get('requestBodySha256')==body_identity
        if path.suffix in ('.json','.geojson') and time.time()-previous['fetchedUTC']>OSM_MAX_AGE_SECONDS:
            cached=False
        if cached and path.suffix=='.json':
            # Regional extracts can retain a way whose geometry contains null
            # nodes outside the extract. Never feed those incomplete polylines
            # into the topology/profile builder, including from an old cache.
            parsed=json.loads(path.read_bytes())
            cached=not incomplete_osm_geometry(parsed,geographic_bounds)
            if require_empty_osm_metadata:
                try:osm_sources.validate_complete_empty(parsed)
                except ValueError:cached=False
        if cached and path.suffix=='.zip':
            cached=zipfile.is_zipfile(path)
    if not cached and cache_only:
        raise FileNotFoundError('No verified cached source for requested identity')
    if not cached:
        headers={'User-Agent':'EarthUnscripted-private-live-area-proof/1.0'}
        if content_type:headers['Content-Type']=content_type
        request=urllib.request.Request(url,data=body,headers=headers)
        with urllib.request.urlopen(request,timeout=download_timeout,context=ssl.create_default_context(cafile=certifi.where())) as response:
            data=response.read(max_bytes+1)
        if len(data)>max_bytes:
            raise ValueError('Source exceeds configured bounded response size')
        if path.suffix=='.zip' and not zipfile.is_zipfile(io.BytesIO(data)):
            raise ValueError('Elevation service returned an incomplete ZIP archive')
        if path.suffix=='.geojson':
            parsed=json.loads(data)
            if parsed.get('type')!='FeatureCollection' or not isinstance(parsed.get('features'),list):raise ValueError('Invalid geographic source response')
        if path.suffix=='.tif' and data[:4] not in (b'II*\x00',b'MM\x00*',b'II+\x00',b'MM\x00+'):
            raise ValueError('Elevation service did not return a TIFF')
        if path.suffix=='.json':
            parsed=json.loads(data)
            if not isinstance(parsed.get('elements'),list) or (not parsed['elements'] and not allow_empty_osm) or parsed.get('remark'):
                raise ValueError('Incomplete OSM response: '+str(parsed.get('remark')))
            if require_empty_osm_metadata:osm_sources.validate_complete_empty(parsed)
            incomplete=incomplete_osm_geometry(parsed,geographic_bounds)
            if incomplete:raise ValueError('Incomplete OSM geometry; retry another endpoint: '+str(incomplete[:8]))
        temporary=path.with_suffix(path.suffix+'.partial')
        temporary.write_bytes(data)
        temporary.replace(path)
        atomic_json(receipt_path,dict(url=url,sha256=sha(path),fetchedUTC=time.time(),requestBodySha256=body_identity))
    path.touch();receipt_path.touch()
    result=dict(file=path.name,url=url,requestBodySha256=body_identity,bytes=path.stat().st_size,sha256=sha(path),cached=cached,seconds=time.perf_counter()-started)
    event('source',**result)
    return result


def elevation_quality(jobs):
    """Describe actual input kinds, not the number of acquisition windows."""
    approximate=any(path.name.startswith('00-coarse-') for path,url in jobs)
    native=any(not path.name.startswith('00-coarse-') for path,url in jobs)
    if native and approximate:return 'Provider elevation with approximate background where coverage is missing'
    if native:return 'Provider elevation; quality and height datum per source receipt'
    return 'approximate terrain' if approximate else 'unavailable elevation'


def core_bounds(tile):
    x,z=tile
    return [x*CORE_METRES,z*CORE_METRES,(x+1)*CORE_METRES,(z+1)*CORE_METRES]


def portal_contexts(source,context,frame):
    """Request small measured windows around real, out-of-core tunnel portals.

    A clipped tunnel edge is inside the hill. Sampling that edge as a portal
    gives a false steep ascent. Complete OSM way geometry supplies the real
    endpoints; only their 48 m approach windows need extra measured rasters.
    These windows are numeric planning context, not prebuilt route/world cores.
    """
    transform=Transformer.from_crs(4326,frame.world_projection,always_xy=True)
    envelope=box(*context);result=[];seen=set()
    for element in source.get('elements',[]):
        tags=element.get('tags',{});geometry=element.get('geometry',[])
        category='rail' if tags.get('railway') in ('rail','light_rail','subway','tram','narrow_gauge') else 'road'
        if not sampling.is_tunnel(tags,category) or not (tags.get('highway') or tags.get('railway')):continue
        if len(geometry)<2 or any(point is None for point in geometry):continue
        points=np.array([transform.transform(point['lon'],point['lat']) for point in geometry])-frame.world_origin
        if not LineString(points).intersects(envelope):continue
        for point in points[[0,-1]]:
            window=box(*sampling.expand([*point,*point],sampling.PORTAL_WINDOW_RADIUS))
            if envelope.covers(window):continue
            key=tuple(np.round(point,3))
            if key in seen:continue
            seen.add(key);result.append(list(window.bounds))
    return result


def complete_profile_contexts(source,context,frame):
    """Acquire complete intersecting rail/bridge profiles and their real endpoints.

    A halo clip cannot anchor an unmeasured deck. Fetch the source span's
    sampling corridor separately; do not enlarge the regular terrain grid or
    turn a clipped point into a fabricated bridge support.
    """
    from bridge_sources import category
    transform=Transformer.from_crs(4326,frame.world_projection,always_xy=True)
    envelope=box(*context);result=[]
    for element in source.get('elements',[]):
        tags=element.get('tags',{});geometry=element.get('geometry',[])
        if not sampling.complete_source_profile(tags,category(element)):continue
        if len(geometry)<2 or any(point is None for point in geometry):continue
        points=np.array([transform.transform(point['lon'],point['lat']) for point in geometry])-frame.world_origin
        line=LineString(points)
        if sampling.selected_profile(line,envelope,element).is_empty and not element.get('_bridgePlanningContext'):continue
        window=sampling.expand(line.bounds,sampling.CONTEXT_PROBE_RADIUS)
        if not envelope.covers(box(*window)):result.append(window)
    return result


def anchor_neighbours(model,neighbours):
    """Preserve committed boundary profiles; fade corrections over 96 m.

    All categories use the same spatial weight. Interpolation uses a matching
    source-way identity, never a nearby separate carriageway or crossing route.
    Old context extends past its core, supplying an independent height anchor
    on both sides of the seam. Terrain raw heights use the same global grid.
    """
    corrections=0
    references={}
    for old in neighbours:
        old_core=box(old['coreMinX'],old['coreMinZ'],old['coreMaxX'],old['coreMaxZ'])
        for feature in old['features']:
            points=np.array([[p['x'],p['z']] for p in feature['points']])
            line=LineString(points)
            stations=np.r_[0.,np.cumsum(np.linalg.norm(np.diff(points,axis=0),axis=1))]
            heights=np.array([p['y'] for p in feature['points']])
            references.setdefault(feature['sourceId'],[]).append((old_core,line,stations,heights))
    for feature in model['features']:
        candidates=references.get(feature['sourceId'],[])
        if not candidates:continue
        for point in feature['points']:
            location=Point(point['x'],point['z']);anchors=[]
            for old_core,line,stations,heights in candidates:
                distance=old_core.distance(location)
                if distance>=96 or line.distance(location)>.01:continue
                target=float(np.interp(line.project(location),stations,heights))
                anchors.append((distance,target))
            if not anchors:continue
            minimum=min(row[0] for row in anchors)
            exact=[target for distance,target in anchors if distance<.0001]
            if exact:target=float(np.median(exact));strength=1.
            else:
                weights=[1/max(.001,distance)**4 for distance,target in anchors]
                target=sum(weight*row[1] for weight,row in zip(weights,anchors))/sum(weights)
                strength=.5+.5*math.cos(math.pi*minimum/96)
            point['y']=round(point['y']+(target-point['y'])*strength,4)
            corrections+=1
    return corrections


def published_road_anchors(features, neighbours, model):
    """Pin interpolated shared edges during the final fit.

    The 96 m neighbour blend is only an initial guess. It must not be allowed
    to introduce a new steep ramp or tear apart a junction after grade fitting.
    Only the new core is published. Its old-core halo remains planning
    context, so pinning that entire halo would overconstrain a fresh fit.
    """
    anchors = []
    new_core = box(model['coreMinX'], model['coreMinZ'], model['coreMaxX'], model['coreMaxZ'])
    for old in neighbours:
        core = box(old['coreMinX'], old['coreMinZ'], old['coreMaxX'], old['coreMaxZ'])
        edge = new_core.boundary.intersection(core.boundary)
        references = {}
        for previous in old['features']:
            if previous['category'] not in ('road','rail','path','water'):
                continue
            xy = np.array([[p['x'], p['z']] for p in previous['points']])
            stations = np.r_[0., np.cumsum(np.linalg.norm(np.diff(xy, axis=0), axis=1))]
            references.setdefault(previous['sourceId'], []).append((LineString(xy), stations, [p['y'] for p in previous['points']]))
        for feature in features:
            if feature['category'] not in ('road','rail','path','water'):
                continue
            samples = []
            intersection = feature['line'].intersection(edge)
            locations = [intersection] if intersection.geom_type == 'Point' else [p for p in getattr(intersection, 'geoms', []) if p.geom_type == 'Point']
            samples += [(feature['line'].project(point), point) for point in locations]
            for station, point in samples:
                for line, old_stations, heights in references.get(feature['sourceId'], []):
                    if line.distance(point) < .015:
                        anchors.append((feature['id'], station, float(np.interp(line.project(point), old_stations, heights))))
    return anchors


def railway_context_anchors(features, neighbours, model):
    """Plan connected rails against owned neighbour profiles before publishing.

    A connected track can enter the new core through other source fragments.
    Keep owned profiles for every retained rail fragment in the planning halo,
    including every source-aligned profile knot and exact old-core exit.
    A separate regular grid misses short source-node intervals and can change
    an owned curve between anchors, leaving incompatible future neighbours.
    An old halo is never treated as surveyed or committed geometry.
    """
    anchors=[]
    for old in neighbours:
        core=box(old['coreMinX'],old['coreMinZ'],old['coreMaxX'],old['coreMaxZ'])
        references={}
        for previous in old['features']:
            if previous['category']!='rail':continue
            xy=np.array([[p['x'],p['z']] for p in previous['points']])
            references.setdefault(previous['sourceId'],[]).append((LineString(xy),np.r_[0.,np.cumsum(np.linalg.norm(np.diff(xy,axis=0),axis=1))],[p['y'] for p in previous['points']]))
        for feature in features:
            if feature['category']!='rail':continue
            stations=list(feature['stations'])
            crossing=feature['line'].intersection(core.boundary)
            points=[crossing] if crossing.geom_type=='Point' else [point for point in getattr(crossing,'geoms',[]) if point.geom_type=='Point']
            stations.extend(feature['line'].project(point) for point in points)
            for station in stations:
                point=feature['line'].interpolate(float(station))
                if not core.covers(point):continue
                for line,old_stations,heights in references.get(feature['sourceId'],[]):
                    if line.distance(point)<.015:
                        anchors.append((feature['id'],float(station),float(np.interp(line.project(point),old_stations,heights))))
    return anchors



def road_context_anchors(features, neighbours, model):
    """Carry an owned road profile through a diagonal neighbour's planning halo.

    Two cores can touch only at a corner while the road passes through a short
    third core between them. Shared-edge pins alone allow incompatible heights
    to become immutable on opposite sides of that as-yet-unbuilt short span.
    """
    anchors=[];new_core=box(model['coreMinX'],model['coreMinZ'],model['coreMaxX'],model['coreMaxZ'])
    for old in neighbours:
        core=box(old['coreMinX'],old['coreMinZ'],old['coreMaxX'],old['coreMaxZ']);references={}
        for previous in old['features']:
            if previous['category']!='road':continue
            xy=np.array([[p['x'],p['z']] for p in previous['points']])
            references.setdefault(previous['sourceId'],[]).append((LineString(xy),np.r_[0.,np.cumsum(np.linalg.norm(np.diff(xy,axis=0),axis=1))],[p['y'] for p in previous['points']]))
        for feature in features:
            if feature['category']!='road' or not feature['line'].intersects(new_core):continue
            stations=list(np.arange(feature['stations'][0],feature['stations'][-1]+.001,32.))
            crossing=feature['line'].intersection(core.boundary)
            points=[crossing] if crossing.geom_type=='Point' else [point for point in getattr(crossing,'geoms',[]) if point.geom_type=='Point']
            stations.extend(feature['line'].project(point) for point in points)
            for station in stations:
                point=feature['line'].interpolate(float(station))
                if not core.covers(point):continue
                for line,old_stations,heights in references.get(feature['sourceId'],[]):
                    if line.distance(point)<.015:anchors.append((feature['id'],float(station),float(np.interp(line.project(point),old_stations,heights))))
    return anchors


def fit_neighbour_profiles(features, neighbours, model, fit, protected_tiles=None):
    """Reconcile reusable proposals without moving a delivered area's seam.

    Cached profiles that have never been delivered to this player are reusable
    proposals, not additional immutable boundaries. If their combined heights
    are impossible, refit against the delivered areas and retire incompatible
    proposals only after independent final validation. Unknown ownership is
    conservative: no cached boundary may be discarded.
    """
    from profile_safety import ProfileFitInfeasible
    def attempt(references):
        edges=published_road_anchors(features,references,model)
        road_planning=road_context_anchors(features,references,model)
        planning=railway_context_anchors(features,references,model)
        # Owned road and rail continuations are mandatory, even when their
        # source fragments only occupy the planning halo. Dropping them would
        # publish incompatible edges around a future intermediate core.
        return fit(edges+road_planning+planning),edges
    try:
        result,anchors=attempt(neighbours)
        return result,anchors,neighbours,[]
    except ProfileFitInfeasible:
        if protected_tiles is None:raise
        committed=[old for old in neighbours if (old['tileX'],old['tileZ']) in protected_tiles]
        proposals=[old for old in neighbours if (old['tileX'],old['tileZ']) not in protected_tiles]
        if not proposals:raise
        result,anchors=attempt(committed)
        return result,anchors,committed,proposals


def anchor_unfitted_profiles(features, anchors, solved_paths=()):
    """Retain committed water/path edges after their final independent fit.

    Road/rail and jointly constrained path profiles are owned by road_grades;
    do not post-adjust their accepted physical solution. Waterways are fitted later
    from local low-channel samples, which otherwise overwrite neighbour anchors.
    Smooth compact corrections preserve the exact interpolated edge height;
    changing the seam tolerance would only hide the resulting visible step.
    """
    by_id={feature['id']:feature for feature in features};solved_paths=set(solved_paths)
    grouped={}
    for identity,station,height in anchors:
        feature=by_id.get(identity)
        if feature is not None and feature['category'] in ('water','path') and identity not in solved_paths:
            grouped.setdefault(identity,[]).append((float(station),float(height)))
    for identity,rows in grouped.items():
        feature=by_id[identity];stations=np.asarray(feature['stations']);heights=np.asarray(feature['heights'])
        # Adjacent old cores can report the same shared corner. Keep one
        # authority per station, rejecting conflicting previously admitted data.
        unique={}
        for station,height in rows:
            key=round(station,4)
            if key in unique and abs(unique[key][1]-height)>.025:
                raise ValueError('Conflicting committed water/path seam anchors')
            unique[key]=(station,height)
        rows=list(unique.values());centres=np.array([row[0] for row in rows])
        basis=.5+.5*np.cos(np.pi*np.minimum(1,np.abs(stations[:,None]-centres[None,:])/96.))
        matrix=np.array([[np.interp(station,stations,basis[:,column]) for column in range(len(rows))] for station,_ in rows])
        delta=np.array([height-np.interp(station,stations,heights) for station,height in rows])
        coefficients=np.linalg.lstsq(matrix,delta,rcond=None)[0]
        fitted=heights+basis@coefficients
        if max(abs(np.interp(station,stations,fitted)-height) for station,height in rows)>.002:
            raise ValueError('Water/path seam constraints could not be reconciled')
        feature['heights']=fitted
    return len(grouped)


def check_seams(model,neighbours):
    """Independently intersect each shared core edge and compare profile heights."""
    maximum=0.;samples=0
    new_core=box(model['coreMinX'],model['coreMinZ'],model['coreMaxX'],model['coreMaxZ'])
    for old in neighbours:
        old_core=box(old['coreMinX'],old['coreMinZ'],old['coreMaxX'],old['coreMaxZ'])
        edge=new_core.boundary.intersection(old_core.boundary)
        if edge.is_empty or edge.length<1:continue
        old_features={}
        for feature in old['features']:
            old_features.setdefault(feature['sourceId'],[]).append(feature)
        for feature in model['features']:
            points=np.array([[p['x'],p['z']] for p in feature['points']]);line=LineString(points)
            intersection=line.intersection(edge)
            locations=[intersection] if intersection.geom_type=='Point' else [p for p in getattr(intersection,'geoms',[]) if p.geom_type=='Point']
            stations=np.r_[0.,np.cumsum(np.linalg.norm(np.diff(points,axis=0),axis=1))]
            for location in locations:
                for previous in old_features.get(feature['sourceId'],[]):
                    old_points=np.array([[p['x'],p['z']] for p in previous['points']]);old_line=LineString(old_points)
                    if old_line.distance(location)>.01:continue
                    old_stations=np.r_[0.,np.cumsum(np.linalg.norm(np.diff(old_points,axis=0),axis=1))]
                    before=float(np.interp(old_line.project(location),old_stations,[p['y'] for p in previous['points']]))
                    after=float(np.interp(line.project(location),stations,[p['y'] for p in feature['points']]))
                    maximum=max(maximum,abs(before-after));samples+=1
    if maximum>.025:
        raise ValueError(f'Area seam mismatch {maximum:.4f} m')
    return dict(samples=samples,maximumHeightGapMetres=maximum)




class Pipeline:
    def __init__(self,cache,event,frame=None,os_buildings=False):
        self.cache=cache;self.event=event;self.frame=frame or RegionFrame.load()
        self.protected_tiles=None  # area_server supplies delivered/resident ownership
        if type(os_buildings) is not bool:raise ValueError("OS buildings option must be boolean")
        self.os_buildings=os_buildings
        self.version=generator_identity(self.frame,self.os_buildings)
        self.raw=cache/'Raw';self.maps=cache/'OpenStreetMap';self.prepared=cache/'Prepared'/self.frame.identifier/self.version[:16];self.work=cache/'Work'/self.frame.identifier/self.version[:16]
        for folder in [self.raw,self.maps,self.prepared,self.work]:folder.mkdir(parents=True,exist_ok=True)
        compatibility=json.loads((ROOT/'compatible-generators.json').read_text())
        self.full_detail_version=generator_identity(self.frame,True)
        self.full_detail_prepared=cache/'Prepared'/self.frame.identifier/self.full_detail_version[:16]
        self.compatible={self.version,self.full_detail_version}
        from legacy_success_cache import parent_versions
        self.parent_versions=parent_versions(ROOT,self.frame,self.os_buildings)
        self.parent_prepared=[(version,cache/'Prepared'/self.frame.identifier/version[:16]) for version in self.parent_versions]
        self.compatible.update(self.parent_versions)
        catalogue=json.loads((ROOT/'Sources/welsh-lidar-catalogue-bbox.geojson').read_text())
        self.catalogue={row['properties']['british_gr']:row['properties'] for row in catalogue['features']}
        specification=importlib.util.spec_from_file_location('live_numeric_builder',ROOT/'build_map.py')
        self.builder=importlib.util.module_from_spec(specification);specification.loader.exec_module(self.builder)
        # JSON may encode whole-metre origins as integers. Keep source-frame
        # arithmetic floating point so NumPy integer scalars cannot leak into
        # the committed JSON model (the regional integer-origin preflight
        # exposed this even though the Welsh default used float literals).
        self.builder.PROGRESS=lambda stage,completed,total:self.event('preparation-progress',stage=stage,completed=completed,total=total)
        self.builder.ORIGIN=np.asarray(self.frame.world_origin,dtype=float)
        self.builder.HEIGHT_ORIGIN=self.frame.height_origin
        self.builder.FRAME_CRS=self.frame.epsg
        self.builder.WORLD_CRS=self.frame.world_crs
        self.builder.TRAFFIC_SIDE=self.frame.traffic_side
        self.builder.COUNTRY_CODE=self.frame.country_code or ('GB' if self.frame.provider in ('britain','welsh') else 'CH' if self.frame.provider in ('switzerland','swiss-or-coarse') else '')

    def prepare(self,tile):
        # Separate test/worker processes may share this persistent cache. Hold
        # an OS-released lease through acquisition, derivation and pruning so
        # another worker cannot evict rasters still being sampled. A process
        # crash releases the lease automatically; prepared hits use it too.
        with (self.cache/'prepare.lock').open('a+b') as lease:
            acquire_cache_lease(lease)
            import osm_cache
            osm_cache.migrate(self.raw,self.maps,self.event)
            try:
                import optional_areas
                import road_fallback
                self.unavailable_source_ids=set();self.optional_area_issues=[]
                with osm_cache.activity(self.maps):
                    for attempt in range(optional_areas.MAX_RETRIES+1):
                        try:return self._prepare_locked(tile)
                        except self.builder.gradient_planning.MissingBridgeDeckEvidence as error:
                            selected=set(error.source_ids)-self.unavailable_source_ids
                            if not error.pedestrian_only or not selected or len(selected)>256 or attempt==optional_areas.MAX_RETRIES:raise
                            self.unavailable_source_ids.update(selected)
                            issue=dict(issueCode='pedestrian-bridge-deck-unresolved',stage='numeric-preparation',
                                scope='pedestrian-structure',disposition='section-unavailable',sourceIds=sorted(selected),
                                anchors=error.anchor_count,recipe=optional_areas.RECIPE,
                                availabilityMeaning='Unavailable in the game; real-world structure condition unknown',
                                detail='Walking structure lacks enough deck evidence. Source geometry/tags retained as unavailable records; no deck elevation invented. Vehicle roads and railways retain strict validation.')
                            self.optional_area_issues.append(issue)
                            self.event('map-section-unavailable',tile=list(tile),**issue)
                        except self.builder.profile_safety.ProfileFitInfeasible as error:
                            selected=set(getattr(error,'optional_source_ids',()))-self.unavailable_source_ids
                            if not selected or attempt==optional_areas.MAX_RETRIES:raise
                            self.unavailable_source_ids.update(selected)
                            kinds=getattr(error,'map_issue_certificate',{}).get('selectedComponentKinds',{})
                            private=any(kinds.get(identity)=='private-underground-access' for identity in selected)
                            public_road=any(kinds.get(identity)=='unresolved-road' for identity in selected)
                            walking=all(kinds.get(identity) in ('pedestrian-crossing','pedestrian-bridge') for identity in selected)
                            footbridge=walking and any(kinds.get(identity)=='pedestrian-bridge' for identity in selected)
                            issue=dict(issueCode='road-physical-fit' if public_road else 'pedestrian-bridge-physical-fit' if footbridge else 'pedestrian-crossing-physical-fit' if walking else 'private-underground-access-physical-fit' if private else 'car-park-physical-fit',stage='numeric-preparation',
                                scope='road-section' if public_road else 'pedestrian-structure' if walking else 'optional-service-access-component',disposition='section-unavailable',
                                sourceIds=sorted(selected),witnessRows=getattr(error,'witness_rows',0),
                                componentKinds={identity:kinds.get(identity,'car-park') for identity in sorted(selected)},
                                recipe=road_fallback.RECIPE if public_road else optional_areas.RECIPE,
                                availabilityMeaning='Temporarily unavailable in the game; real-world road condition unknown',
                                certificate=getattr(error,'map_issue_certificate',{}),
                                detail='A bounded set of source roads has a proved physical-fit conflict and is temporarily closed in the game. Source geometry/tags retained; every surviving road is rebuilt and validated.' if public_road else 'Strict physical fit refused; implicated bounded pedestrian-only crossing or bridge unavailable. Source retained; every vehicle road retains the complete physical fit.' if walking else 'Strict physical fit refused; bounded mapped parking or private underground access closed. Source records retained; remaining roads retain the complete physical fit.')
                            self.optional_area_issues.append(issue)
                            self.event('map-section-unavailable',tile=list(tile),**issue)
            finally:
                clear_work_sources(self.work / f"{tile[0]}_{tile[1]}" / "Sources")
                osm_cache.prune(self.maps,self.event)

    def _neighbour_models(self,bounds,allowed=None):
        neighbours=[];seen=set()
        folders=[(None,self.prepared)]+self.parent_prepared
        for expected,folder in folders:
            for previous_path in sorted(folder.glob('*.manifest.json')):
                previous=json.loads(previous_path.read_text())
                tile=tuple(previous['tile'])
                if tile in seen or allowed is not None and tile not in allowed:continue
                if box(*bounds).distance(box(*core_bounds(tile)))>=.01:continue
                if previous['generator'] not in self.compatible or expected is not None and previous['generator']!=expected:continue
                if Path(previous['file']).name!=previous['file']:continue
                old_file=folder/previous['file']
                if not old_file.exists() or sha(old_file)!=previous['sha256']:continue
                neighbours.append(json.loads(old_file.read_text()));seen.add(tile)
        return neighbours

    def _prepare_locked(self,tile):
        started=time.perf_counter();name=f'{tile[0]}_{tile[1]}'
        self.event('preparation-progress',stage='Checking prepared cache',completed=0,total=0)
        output=self.prepared/(name+'.json');manifest_path=self.prepared/(name+'.manifest.json')
        # Successful parent data remains immutable and correctly attributed.
        # Only the reviewed recipe is admitted; older pre-bridge generations
        # cannot enter through a directory-name or manifest relabelling trick.
        if not output.exists() and not manifest_path.exists():
            for expected,folder in self.parent_prepared:
                source=folder/(name+'.json');receipt=folder/(name+'.manifest.json')
                if not source.is_file() or not receipt.is_file():continue
                try:
                    candidate=json.loads(receipt.read_text())
                    if candidate['generator']!=expected or candidate['file']!=name+'.json' or candidate['sha256']!=sha(source):continue
                    if time.time()-candidate['createdUTC']>=OSM_MAX_AGE_SECONDS or os_openmap_buildings.retry_due(candidate) or international_buildings.retry_due(candidate):continue
                    model=json.loads(source.read_text())
                    check_seams(model,self._neighbour_models(core_bounds(tile),self.protected_tiles))
                    temporary=output.with_suffix('.json.parent-partial')
                    try:os.link(source,temporary)
                    except OSError:shutil.copyfile(source,temporary)
                    temporary.replace(output);atomic_json(manifest_path,candidate)
                    self.event('prepared-cache-hit',tile=name,sha256=candidate['sha256'],compatibleParentGenerator=expected,originalGeneratorPreserved=True)
                    return model,candidate,True
                except (OSError,ValueError,KeyError,TypeError):
                    self.event('parent-cache-declined',tile=name,reason='Invalid, stale or incompatible parent cache entry')
        # Realtime preferences never filter a complete offline-produced area.
        # Adopt verified bytes into the served namespace; retain their true
        # generator/source identity and leave the original offline entry intact.
        if not self.os_buildings and self.full_detail_prepared!=self.prepared:
            full_output=self.full_detail_prepared/(name+'.json')
            full_manifest=self.full_detail_prepared/(name+'.manifest.json')
            if full_output.is_file() and full_manifest.is_file():
                try:
                    candidate=json.loads(full_manifest.read_text())
                    valid=(candidate['generator']==self.full_detail_version and candidate['sha256']==sha(full_output)
                           and time.time()-candidate['createdUTC']<OSM_MAX_AGE_SECONDS
                           and candidate.get('osOpenMapBuildingSource',{}).get('status') in ('os-selected','os-covered-empty')
                           and not os_openmap_buildings.retry_due(candidate) and not international_buildings.retry_due(candidate))
                    if valid:
                        model=json.loads(full_output.read_text())
                        if self.protected_tiles is not None:check_seams(model,self._neighbour_models(core_bounds(tile),self.protected_tiles))
                        temporary=output.with_suffix('.json.partial')
                        temporary.write_bytes(full_output.read_bytes());temporary.replace(output)
                        atomic_json(manifest_path,candidate)
                        self.event('prepared-cache-hit',tile=name,sha256=candidate['sha256'],offlineFullDetailPreserved=True)
                        return model,candidate,True
                except (OSError,ValueError,KeyError,TypeError):
                    self.event('offline-detail-cache-declined',tile=name,reason='Incompatible, incomplete or invalid cache entry')
        if output.exists() and manifest_path.exists():
            manifest=json.loads(manifest_path.read_text())
            if manifest['generator'] in self.compatible and manifest['sha256']==sha(output) and time.time()-manifest['createdUTC']<OSM_MAX_AGE_SECONDS and not os_openmap_buildings.retry_due(manifest) and not international_buildings.retry_due(manifest):
                model=json.loads(output.read_text())
                try:
                    if self.protected_tiles is not None:
                        check_seams(model,self._neighbour_models(core_bounds(tile),self.protected_tiles))
                except ValueError:
                    self.event('prepared-cache-seam-rebuild',tile=name)
                else:
                    output.touch()
                    self.event('prepared-cache-hit',tile=name,sha256=manifest['sha256'])
                    return model,manifest,True
        self.event('preparation-progress',stage='Fetching map and elevation sources',completed=0,total=0)
        bounds=core_bounds(tile);context=[bounds[0]-HALO_METRES,bounds[1]-HALO_METRES,bounds[2]+HALO_METRES,bounds[3]+HALO_METRES]
        absolute=np.asarray(context)+np.tile(self.frame.world_origin,2)
        inverse=Transformer.from_crs(self.frame.world_projection,4326,always_xy=True)
        corners=[inverse.transform(x,z) for x in [absolute[0]-10,absolute[2]+10] for z in [absolute[1]-10,absolute[3]+10]]
        bbox=','.join(str(value) for value in [min(p[1] for p in corners),min(p[0] for p in corners),max(p[1] for p in corners),max(p[0] for p in corners)])
        query='[out:json][timeout:25];('+''.join(f'way[{tag}]({bbox});' for tag in ['highway','railway','public_transport=platform','amenity=parking','waterway','building','landuse=forest','natural=wood','natural=water','barrier~"^(guard_rail|jersey_barrier|crash_barrier|cable_barrier)$"'])+''.join(f'relation[{tag}]({bbox});' for tag in ['building','amenity=parking','railway=platform','public_transport=platform','natural=water','waterway=riverbank','natural=wood','landuse=forest'])+f'node[railway~"^(buffer_stop|station|halt)$"]({bbox});node[place~"^(city|town|village|hamlet|suburb|neighbourhood)$"]({bbox});node[highway=street_lamp]({bbox});node[barrier~"^(entrance|gate|lift_gate|swing_gate|sliding_gate)$"]({bbox}););out body geom;'
        osm=self.maps/(self.frame.identifier+'-'+name+f'-osm-areas-v3-parking-h{HALO_METRES}.json')
        osm_receipt=osm_sources.acquire(osm,self.frame,query,fetch,self.event,[float(value) for value in bbox.split(',')],allow_empty_osm=True,require_empty_osm_metadata=True)
        source_document=json.loads(osm.read_text())
        import bridge_sources
        source_document,bridge_receipts,approach_windows=bridge_sources.acquire(
            source_document,context,self.frame,self.maps,self.frame.identifier+'-'+name,fetch,self.event)
        import vertical_connections
        source_document,vertical_receipts=vertical_connections.acquire(source_document,self.frame,self.maps,fetch,self.event)
        import parking_sources
        source_document,parking_receipts=parking_sources.acquire(source_document,self.frame,self.maps,self.frame.identifier+'-'+name,
            [float(value) for value in bbox.split(',')],fetch,self.event)
        contexts=([sampling.expand(context,sampling.CONTEXT_PROBE_RADIUS)]+
                  portal_contexts(source_document,context,self.frame)+complete_profile_contexts(source_document,context,self.frame)+
                  [sampling.expand(window,sampling.CONTEXT_PROBE_RADIUS) for window in approach_windows])
        for window in approach_windows:contexts.extend(portal_contexts(source_document,window,self.frame))
        if self.frame.provider=='welsh':
            jobs=[]
            cells=set()
            for source_context in contexts:
                source_absolute=self.frame.source_bounds(source_context)
                cells.update((east,north) for east in range(math.floor(source_absolute[0]/1000),math.floor(source_absolute[2]/1000)+1) for north in range(math.floor(source_absolute[1]/1000),math.floor(source_absolute[3]/1000)+1))
            for east,north in sorted(cells):
                identity=british_grid_tile(east,north)
                if identity not in self.catalogue:
                    parameters=dict(service='WFS',version='2.0.0',request='GetFeature',typeNames='geonode:welsh_government_lidar_tile_catalogue_2020_2023',outputFormat='application/json',srsName='EPSG:27700',bbox=f'{east*1000+499},{north*1000+499},{east*1000+501},{north*1000+501},urn:ogc:def:crs:EPSG::27700')
                    catalogue_path=self.raw/(identity+'.catalogue.geojson')
                    fetch(catalogue_path,'https://datamap.gov.wales/geoserver/wfs?'+urllib.parse.urlencode(parameters),self.event)
                    rows=json.loads(catalogue_path.read_text())['features']
                    matches=[row['properties'] for row in rows if row['properties']['british_gr']==identity]
                    if len(matches)!=1:raise ValueError('No unique Welsh LiDAR tile for '+identity)
                    self.catalogue[identity]=matches[0]
                for kind in ['dtm','dsm']:
                    path=self.raw/(identity+'-'+kind+'.tif')
                    jobs.append((path,'https://'+self.catalogue[identity][kind+'_link']))
            with ThreadPoolExecutor(max_workers=4) as pool:
                receipts=list(pool.map(lambda job:fetch(*job,self.event),jobs))
        else:
            jobs=[];receipts=[]
            for source_context in contexts:
                if self.frame.provider=='britain':
                    new_jobs,new_receipts=elevation_provider.acquire_britain(source_context,self.frame,self.raw,fetch,self.event,self.catalogue)
                else:
                    new_jobs,new_receipts=elevation_provider.acquire(source_context,self.frame,self.raw,fetch,self.event)
                jobs.extend(new_jobs);receipts.extend(new_receipts)
            jobs=list({str(path):(path,url) for path,url in jobs}.values())
            receipts=list({row['file']:row for row in receipts}.values())
        receipts.extend(bridge_receipts)
        receipts.extend(vertical_receipts)
        receipts.extend(parking_receipts)
        # Supplement controls separately: existing large OSM way downloads and
        # terrain rasters remain reusable when adding traffic-control support.
        control_path=self.maps/(self.frame.identifier+'-'+name+f'-controls-v2-h{HALO_METRES}.json')
        control_query=f'[out:json][timeout:10];(node[highway~"^(traffic_signals|stop|give_way|crossing)$"]({bbox});node[traffic_sign]({bbox});node[railway=level_crossing]({bbox});node[road_marking=stop_line]({bbox});way[road_marking=stop_line]({bbox}););out body geom;'
        control_data={'elements':[]};control_receipts=[];control_available=False
        try:
            receipt=osm_sources.acquire(control_path,self.frame,control_query,fetch,self.event,
                [float(value) for value in bbox.split(',')],allow_empty_osm=True,download_timeout=12,max_bytes=4*1024*1024)
            control_data=json.loads(control_path.read_text());control_receipts=[receipt];control_available=True
        except Exception as exception:self.event('traffic-control-source-retry',tile=name,error=str(exception))
        if not control_available:self.event('traffic-controls-unavailable',tile=name,scope='Roads/terrain remain usable; mapped controls unavailable')
        acquired=time.perf_counter()
        job_root=self.work/name;source=job_root/'Sources';source.mkdir(parents=True,exist_ok=True)
        osm_link=source/'osm-area-complete.json'
        if osm_link.is_symlink():osm_link.unlink()
        if osm_link.exists():osm_link.unlink()
        combined=source_document;known={(row['type'],row['id']) for row in combined['elements']}
        combined['elements'].extend(row for row in control_data['elements'] if (row['type'],row['id']) not in known)
        # Building source preference runs in this leased background worker, never
        # in Unity/render admission. Every non-building input stays unchanged.
        if self.os_buildings:
            combined,building_receipts=os_openmap_buildings.prefer(combined,self.frame,context,self.raw,self.event)
        else:
            building_receipts=[]
            combined=dict(combined,osOpenMapBuildingSource=dict(recipe=os_openmap_buildings.RECIPE,status="osm-selected",provider="OpenStreetMap",coverageSquares=[],fallback=False,experimentalOsBuildingsEnabled=False))
            self.event("building-source-selected",provider="OpenStreetMap",status="osm-selected",experimentalOsBuildingsEnabled=False)
        receipts.extend(building_receipts)
        combined,international_receipts=international_buildings.prefer(combined,self.frame,context,self.raw,self.event)
        receipts.extend(international_receipts)
        international_source=combined.get('internationalBuildingSource')
        building_source=combined.get('osOpenMapBuildingSource')
        acquired=time.perf_counter()
        osm_link.write_text(json.dumps(combined,separators=(',',':')))
        for path,url in jobs:
            link=source/path.name
            if link.is_symlink():link.unlink()
            if not link.exists():link_cached_source(link,path)
        self.builder.ROOT=job_root;self.builder.BOUNDS=tuple(context)
        self.builder.UNAVAILABLE_SOURCE_IDS=self.unavailable_source_ids
        self.builder.UNAVAILABLE_SOURCE_REASONS={identity:{'car-park':'car-park-physical-fit',
            'private-underground-access':'private-underground-access-physical-fit',
            'pedestrian-crossing':'pedestrian-crossing-physical-fit',
            'unresolved-road':'road-physical-fit',
            'pedestrian-bridge':'pedestrian-bridge-physical-fit'}.get(issue.get('componentKinds',{}).get(identity),issue['issueCode'])
            for issue in self.optional_area_issues for identity in issue['sourceIds']}
        self.builder.ROUTE_PLAN=dict(name='Runtime area',edges=[])
        model,report,features=self.builder.derive()
        recovery=False
        if not all(row['passes'] for row in report['clearances']):
            failures=sum(not row['passes'] for row in report['clearances'])
            self.event('automatic-recovery-started',tile=name,failedCrossings=failures,strategy='Bridge-priority joins and same-level approach exclusions')
            model,report,features=self.builder.derive(bridge_recovery=True)
            recovery=True
            if not all(row['passes'] for row in report['clearances']):
                raise ValueError('Bridge clearance remains unresolved after automatic topology recovery')
            self.event('automatic-recovery-passed',tile=name,crossings=len(report['clearances']))
        if not all(row['passes'] for row in report['tunnelCoverChecks']):
            raise ValueError('Tunnel roof cover remains unresolved after connected-approach fitting')
        model.setdefault('mapIssues',[]).extend(self.optional_area_issues)
        # Only core terrain is retained. Profiles keep the context halo for
        # cuttings, exact source joins and neighbour anchoring, but duplicating
        # the full halo terrain would inflate every prepared cache entry.
        grid=np.asarray(model['heights']).reshape(model['nz'],model['nx'])
        offset=int(HALO_METRES/model['gridStep']);count=int(CORE_METRES/model['gridStep'])+1
        model['heights']=grid[offset:offset+count,offset:offset+count].ravel().tolist()
        if 'terrainSampleQuality' in model:
            import base64
            support=model['terrainSampleQuality']
            quality=np.frombuffer(base64.b64decode(support['values']),dtype='uint8').reshape(support['nz'],support['nx'])
            model['terrainSampleQuality']=self.builder.terrain_quality_grid(quality[offset:offset+count,offset:offset+count],count,count)
        model.update(minX=bounds[0],minZ=bounds[1],maxX=bounds[2],maxZ=bounds[3],nx=count,nz=count)
        # Visual canopy keeps the already sampled 768 m context halo. It can
        # appear on distant terrain before a core's drivable meshes are needed.
        # Consumers deduplicate the deterministic global 8 m cells. Terrain,
        # colliders and query authority still belong exclusively to the core.
        model.update(frame=self.frame.identity(),format='LiveWorldNumeric1',coreMinX=bounds[0],coreMinZ=bounds[1],coreMaxX=bounds[2],coreMaxZ=bounds[3],tileX=tile[0],tileZ=tile[1])
        estimated=any(path.name.startswith('00-coarse-') for path,url in jobs)
        model['elevationQuality']=elevation_quality(jobs)
        support=model.get('terrainSampleQuality')
        if support and support['counts'].get('2',0):
            model['elevationQuality']+='; local native nodata reconstruction is labelled separately and is not measured'
        notices={'welsh':'Welsh Government / NRW LiDAR (OGL)',
                 'england':'Environment Agency 2022 LiDAR (OGL)',
                 'switzerland':'swisstopo measured terrain/surface data',
                 'britain':'Welsh Government / NRW and Environment Agency surveys; Mapzen terrain background',
                 'swiss-or-coarse':'swisstopo surveys; Mapzen terrain background',
                 'coarse':'Mapzen Terrarium terrain estimate'}
        if self.frame.provider=='au-nsw-stereo5m-v1':
            extraction_dates=sorted({row['extractionDateUTC'] for row in receipts if row.get('provider')=='terrain.au.nsw.stereo5m' and row.get('extractionDateUTC')})
            notices[self.frame.provider]=('© Spatial Services '+','.join(extraction_dates)+
                '; NSW5m photogrammetric ground elevation (NOT LiDAR); CC-BY-3.0-AU; native height datum unverified; Mapzen approximate background where native coverage is missing') if extraction_dates else 'Mapzen terrain estimate; no validated NSW numeric coverage for this area'
        if building_source:model['osOpenMapBuildingSource']=building_source
        if international_source:model['internationalBuildingSource']=international_source
        model['trafficControlsAvailable']=control_available
        model['attribution']='© OpenStreetMap contributors (ODbL); '+notices.get(self.frame.provider,self.frame.provider)
        if urllib.parse.urlsplit(osm_receipt.get('url','')).hostname=='download.bbbike.org':model['attribution']+='; city extract by BBBike.org'
        if building_source and building_source.get('coverageSquares'):model['attribution']+='; '+os_openmap_buildings.ATTRIBUTION.format(year=building_source['release'][:4])
        if international_source and international_source.get('selectedWholeParts'):model['attribution']+='; '+international_buildings.ATTRIBUTION
        neighbours=self._neighbour_models(bounds)
        # A lake is one plane across streamed tile boundaries. Keep the first
        # admitted local-source level rather than refitting it per clipped core.
        water_levels={water.get('sourceId',water['id']):(water['level'],water.get('levelSource','neighbour')) for old in neighbours for water in old.get('waterAreas',[])}
        for water in model.get('waterAreas',[]):
            if water.get('sourceId',water['id']) not in water_levels:continue
            level,source=water_levels[water.get('sourceId',water['id'])];delta=level-water['level'];water['level']=level;water['levelSource']=source
            for point in water['vertices']+water['outline']:point['y']=level
            for ring in water.get('holes',[]):
                for point in ring['points']:point['y']=level
        self.event('preparation-progress',stage='Joining neighbouring areas',completed=0,total=0)
        correction_count=anchor_neighbours(model,neighbours)
        crossings, footprints = features.profile_constraints
        anchors=[];proposals=[]
        if neighbours:
            for feature,serialized in zip(features,model['features']):
                feature['heights']=np.array([point['y'] for point in serialized['points']])
            final_fit,anchors,neighbours,proposals=fit_neighbour_profiles(
                features,neighbours,model,
                lambda fixed:self.builder.profile_safety.road_grades(features,crossings,footprints,self.builder.DECK_DEPTH,fixed),
                self.protected_tiles)
            self.builder.profile_safety.waterways(features, self.builder.Elevation())
        else:
            # Nothing has changed the just-validated high-precision profiles.
            # Keep them for the independent census instead of rounding and
            # solving the identical city-wide problem a second time.
            final_fit = report['finalRoadFit']
        anchor_unfitted_profiles(features, anchors, final_fit.get('constrainedPathIds',()))
        # Validate the final published profiles, not the pre-anchor proposal.
        by_id = {feature['id']: feature for feature in features}
        for crossing in crossings:
            upper, lower = by_id[crossing['upper']], by_id[crossing['lower']]
            upper_stations, lower_stations = footprints.get((upper['id'], lower['id']), ([crossing['upperStation']], [crossing['lowerStation']]))
            gap = np.interp(upper_stations, upper['stations'], upper['heights']) - self.builder.DECK_DEPTH - np.interp(lower_stations, lower['stations'], lower['heights'])
            if np.min(gap) < crossing['required'] - .03:
                raise ValueError('Final anchored bridge clearance is unresolved')
        for feature, serialized in zip(features, model['features']):
            for point, height in zip(serialized['points'], feature['heights']):
                point['y'] = round(float(height), 6)
            for control in serialized.get('controls',[]):
                control['y']=float(np.interp(control['station'],feature['stations'],feature['heights']))
                if control.get('signalStopMapped'):control['signalStopY']=float(np.interp(control['signalStopStation'],feature['stations'],feature['heights']))
        seams=check_seams(model,neighbours)
        if model.get('unavailableFeatures'):
            import optional_areas
            model['mappedBarriers']=[b for b in model.get('mappedBarriers',[]) if not b.get('closure')]
            model['mappedBarriers'].extend(optional_areas.entrance_barriers(model['unavailableFeatures'],features,model))
        tunnel_checks=self.builder.tunnel_profiles.cover_report(features)
        if not all(row['passes'] for row in tunnel_checks):
            raise ValueError('Anchored tunnel roof cover is unresolved')
        # Commit only after the full grade/clearance/cover/seam census. A
        # retired proposal keeps its raw sources and numeric JSON; removing its
        # admission manifest forces automatic regeneration on the next request.
        # Delivered areas are never retired or changed by this recovery.
        retired=[]
        for old in proposals:
            try:check_seams(model,[old])
            except ValueError:
                old_tile=(old['tileX'],old['tileZ'])
                if self.protected_tiles is None or old_tile in self.protected_tiles:
                    raise ValueError('Refusing to retire a delivered area')
                old_manifest=self.prepared/f'{old_tile[0]}_{old_tile[1]}.manifest.json'
                old_manifest.unlink(missing_ok=True);retired.append(list(old_tile))
        if retired:self.event('prepared-cache-proposals-retired',tile=name,retired=retired)
        model['mapDataCoverage']=dict(status='no-mapped-features-in-complete-query' if not source_document.get('elements') else 'mapped-features-acquired',
            boundedQueryComplete=True,queryBoundsWGS84=[float(value) for value in bbox.split(',')],
            sourceURL=osm_receipt['url'],sourceSHA256=osm_receipt['sha256'],
            mappedRoadFeatures=sum(f['category']=='road' for f in model['features']),
            quality='Mapped feature absence is not terrain absence; terrain coverage and nodata remain independently validated')
        # Preserve the inferred profile policy alongside the geometry, not only
        # in an external preparation log. Future detailed source profiles can
        # distinguish these game estimates from measured road-deck elevations.
        model['roadProfileInference']={key:final_fit[key] for key in (
            'profileQuality','verticalCurveRecipe','tunnelRampRecipe',
            'inferredTunnelRampSourceIds','inferredTunnelMaximumGrade',
            'inferredTunnelMaximumVerticalCurvature','lowSpeedAccessCurveRecipe',
            'maximumCorrectionMetres') if key in final_fit}
        self.event('preparation-progress',stage='Saving prepared area',completed=0,total=0)
        atomic_json(output,model)
        manifest=dict(automaticRecovery=recovery,format=CACHE_FORMAT,generator=self.version,tile=list(tile),file=output.name,sha256=sha(output),bytes=output.stat().st_size,sourceReceipts=[osm_receipt]+control_receipts+receipts,trafficControlsAvailable=control_available,seconds=time.perf_counter()-started,acquisitionSeconds=acquired-started,preparationSeconds=time.perf_counter()-acquired,seams=seams,anchoredPoints=correction_count,bridgeChecks=len(report['clearances']),tunnelCoverChecks=tunnel_checks,createdUTC=time.time(),neighbours=[dict(tile=[old['tileX'],old['tileZ']]) for old in neighbours])
        if building_source:manifest['osOpenMapBuildingSource']=building_source
        if international_source:manifest['internationalBuildingSource']=international_source
        if source_document.get('parkingEntrances'):manifest['parkingEntranceSource']=source_document['parkingEntrances']
        manifest['dataIdentity']=hashlib.sha256(json.dumps([(row['url'],row['sha256']) for row in manifest['sourceReceipts']],sort_keys=True).encode()).hexdigest()
        manifest['finalRoadFit']=final_fit
        if 'terrainSampleQuality' in model:
            manifest['terrainSampleQuality']={key:value for key,value in model['terrainSampleQuality'].items() if key!='values'}
        manifest['inferredBridgeDeckSpans']=report.get('inferredBridgeDeckSpans',[])
        manifest['stackedDeckRecoveries']=report['stackedDeckRecoveries']
        manifest['stackedBridgeCrossings']=report['stackedBridgeCrossings']
        manifest['atGradePathFits']=report['atGradePathFits']
        manifest['roadJunctionFits']=report['roadJunctionFits']
        manifest['pathRoadJunctionFits']=report['pathRoadJunctionFits']
        atomic_json(manifest_path,manifest)
        self.event('prepared',tile=name,**{key:manifest[key] for key in ['sha256','bytes','seconds','acquisitionSeconds','preparationSeconds','seams','anchoredPoints']})
        self.prune()
        return model,manifest,False

    def prune(self):
        """Bound all regions/generators together; evict data with its receipt.

        Preparation holds the shared OS lease. Current outputs are the newest
        entries, and loaded Player/worker models remain owned in memory. ZIPs
        with a verified extracted raster are expendable before raster inputs;
        the raster receipt retains the original archive digest and source URL.
        """
        prepared_root=self.cache/'Prepared'
        prepared=[]
        for path in prepared_root.rglob('*.json'):
            if path.name.endswith('.manifest.json'):continue
            manifest=path.with_suffix('.manifest.json')
            prepared.append((path,[path]+([manifest] if manifest.exists() else []),1))
        for manifest in prepared_root.rglob('*.manifest.json'):
            model=manifest.with_name(manifest.name.removesuffix('.manifest.json')+'.json')
            if not model.exists():
                manifest.unlink();self.event('cache-evicted',file=str(manifest.relative_to(self.cache)))
        self._prune_groups(prepared,PREPARED_CACHE_LIMIT_BYTES)

        raw=[]
        for path in self.raw.iterdir():
            if not path.is_file() or path.name.endswith('.receipt.json'):continue
            receipt=path.with_suffix(path.suffix+'.receipt.json')
            priority=0 if path.suffix=='.zip' and path.with_suffix('.tif').exists() else 1
            raw.append((path,[path]+([receipt] if receipt.exists() else []),priority))
        for receipt in self.raw.glob('*.receipt.json'):
            original=receipt.with_name(receipt.name.removesuffix('.receipt.json'))
            if not original.exists():
                receipt.unlink();self.event('cache-evicted',file=str(receipt.relative_to(self.cache)))
        self._prune_groups(raw,RAW_CACHE_LIMIT_BYTES)

    def _prune_groups(self,groups,limit):
        """Evict complete cache entries in priority/LRU order, counting metadata."""
        total=sum(path.stat().st_size for _,paths,_ in groups for path in paths)
        for primary,paths,priority in sorted(groups,key=lambda group:(group[2],group[0].stat().st_mtime)):
            if total<=limit:break
            for path in paths:
                total-=path.stat().st_size;path.unlink()
                self.event('cache-evicted',file=str(path.relative_to(self.cache)))
