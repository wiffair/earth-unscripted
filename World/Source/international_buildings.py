"""Bounded official Dutch BAG footprints, with conservative OSM fallback.

Per-feature preference only: a provider bbox is NOT a national coverage mask.
No roads/terrain changes, missing-height invention, clipping or topology repair.
"""
from pathlib import Path
import hashlib,json,math,re,ssl,time,urllib.parse,urllib.request,uuid
import certifi
from shapely.geometry import Polygon,box,shape
from shapely.ops import transform as shape_transform
from shapely.strtree import STRtree
from pyproj import Transformer
from os_openmap_buildings import _osm_polygon

RECIPE='PDOKBAGBuildings1'
BASE='https://api.pdok.nl/kadaster/bag/ogc/v2'
COLLECTION=BASE+'/collections/pand'
ITEMS=COLLECTION+'/items'
CRS84='http://www.opengis.net/def/crs/OGC/1.3/CRS84'
LICENCE='https://creativecommons.org/publicdomain/mark/1.0/deed.nl'
ATTRIBUTION='Kadaster / PDOK Basisregistratie Adressen en Gebouwen (Public Domain Mark 1.0)'
TTL=86400
MAX_PAGES=16
PAGE_LIMIT=1000
MAX_FEATURES=16000
MAX_POINTS=400000
MAX_PAGE_BYTES=3*1024*1024
MAX_TOTAL_BYTES=24*1024*1024
MAX_CACHE=128*1024*1024
MAX_SECONDS=35
MAX_OSM_ELEMENTS=200000
MAX_OSM_BUILDINGS=12000
MAX_OSM_POINTS=400000
MAX_OSM_OBJECT_POINTS=20000
MAX_OSM_RELATION_MEMBERS=256
PRESENT={'pand in gebruik','pand in gebruik (niet ingemeten)','verbouwing pand','pand buiten gebruik','sloopvergunning verleend'}
ABSENT={'pand gesloopt','niet gerealiseerd pand','pand ten onrechte opgevoerd','bouwvergunning verleend','bouw gestart'}

class Unavailable(ValueError):pass

def _encode(data):return json.dumps(data,sort_keys=True,separators=(',',':'),allow_nan=False).encode()
def _digest(data):return hashlib.sha256(data).hexdigest()
def _json(data):
    def unique(pairs):
        result={}
        for k,v in pairs:
            if k in result:raise Unavailable('Duplicate JSON key')
            result[k]=v
        return result
    return json.loads(data,object_pairs_hook=unique,parse_constant=lambda _:(_ for _ in ()).throw(Unavailable('Nonfinite JSON')))

def _allowed(url,bounds=None):
    try:
        u=urllib.parse.urlsplit(url)
        if u.scheme!='https' or u.hostname!='api.pdok.nl' or u.port not in (None,443) or u.username or u.password or u.fragment:return False
        if u.path not in (urllib.parse.urlsplit(BASE).path,urllib.parse.urlsplit(COLLECTION).path,urllib.parse.urlsplit(ITEMS).path):return False
        pairs=urllib.parse.parse_qsl(u.query,keep_blank_values=True,strict_parsing=True);q=dict(pairs)
        if len(q)!=len(pairs) or q.get('f')!='json':return False
        if u.path!=urllib.parse.urlsplit(ITEMS).path:return set(q)=={'f'}
        if set(q)-{'f','bbox','limit','cursor','crs'} or q.get('limit')!=str(PAGE_LIMIT) or q.get('crs',CRS84)!=CRS84:return False
        if len(url)>8192 or len(q.get('cursor',''))>4096:return False
        b=tuple(float(v) for v in q.get('bbox','').split(','))
        return bounds is not None and len(b)==4 and b==tuple(bounds) and all(math.isfinite(v) for v in b)
    except (ValueError,TypeError):return False

class _NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self,*args,**kwargs):raise Unavailable('PDOK redirect refused before contacting destination')

def _root(cache):
    root=Path(cache)/'PDOKBAG';absolute=root.absolute()
    for p in (absolute,*absolute.parents):
        if p.is_symlink() and not(str(p) in ('/tmp','/var') and p.resolve()==Path('/private'+str(p))):raise Unavailable('Linked Dutch source cache refused')
    root.mkdir(parents=True,exist_ok=True);return root

def _safe(path):
    for p in (path.absolute(),*path.absolute().parents):
        if p.is_symlink() and not(str(p) in ('/tmp','/var') and p.resolve()==Path('/private'+str(p))):raise Unavailable('Linked Dutch cache member refused')
    return path

def _atomic(path,data):
    _safe(path)
    path.parent.mkdir(parents=True,exist_ok=True);temp=path.with_name(path.name+'.partial-'+uuid.uuid4().hex)
    try:
        with temp.open('xb') as f:f.write(data);f.flush()
        temp.replace(path)
    finally:
        if temp.exists():temp.unlink()

def _budget(root,extra):
    files=list(root.rglob('*'))
    if len(files)>8192 or any(p.is_symlink() for p in files):raise Unavailable('Dutch cache member/link budget')
    if sum(p.stat().st_size for p in files if p.is_file())+extra>MAX_CACHE:raise Unavailable('Dutch source cache full; retained without eviction, OSM fallback')

def _read_object(root,receipt):
    digest=receipt.get('sha256','')
    if not re.fullmatch('[0-9a-f]{64}',digest):raise Unavailable('Invalid Dutch cached digest')
    path=_safe(root/'objects'/(digest+'.json'))
    if path.is_symlink() or not path.is_file() or path.stat().st_size>MAX_PAGE_BYTES:raise Unavailable('Missing/oversized Dutch cached object')
    data=path.read_bytes()
    if _digest(data)!=digest or len(data)!=receipt.get('bytes'):raise Unavailable('Dutch cached object changed')
    return _json(data)

def _load(url,root,deadline,bounds,stats,metadata=False):
    if not _allowed(url,bounds):raise Unavailable('Unapproved Dutch source URL or query')
    key=_digest(url.encode());pointer=_safe(root/(key+'.metadata.json'))
    if metadata and pointer.exists():
        if pointer.is_symlink() or pointer.stat().st_size>8192:raise Unavailable('Invalid Dutch metadata pointer')
        memo=_json(pointer.read_bytes())
        if time.time()-memo.get('acquiredUTC',0)<TTL and memo.get('url')==url:
            result=_read_object(root,memo);memo=dict(memo,cacheHit=True);stats['cacheHits']+=1;return result,memo
    if time.monotonic()>=deadline:raise Unavailable('Dutch source acquisition deadline')
    opener=urllib.request.build_opener(_NoRedirect(),urllib.request.HTTPSHandler(context=ssl.create_default_context(cafile=certifi.where())))
    req=urllib.request.Request(url,headers={'User-Agent':'EarthUnscripted-public-footprints/1','Accept':'application/geo+json, application/json'})
    chunks=[];length=0
    with opener.open(req,timeout=min(8,max(.1,deadline-time.monotonic()))) as response:
        if response.geturl()!=url or response.status!=200:raise Unavailable('Unexpected Dutch source response')
        declared=response.headers.get('Content-Crs')
        if declared and declared.strip('<> ')!=CRS84:raise Unavailable('Dutch source response CRS is not CRS84')
        if response.headers.get_content_type() not in ('application/json','application/geo+json'):raise Unavailable('Unexpected Dutch JSON content type')
        while True:
            if time.monotonic()>deadline:raise Unavailable('Dutch source acquisition deadline')
            data=response.read(65536)
            if not data:break
            length+=len(data);stats['downloadBytes']+=len(data)
            if length>MAX_PAGE_BYTES or stats['downloadBytes']>MAX_TOTAL_BYTES:raise Unavailable('Dutch source byte budget')
            chunks.append(data)
    data=b''.join(chunks);parsed=_json(data);digest=_digest(data)
    receipt=dict(url=url,sha256=digest,bytes=length,acquiredUTC=time.time(),provider='Kadaster / PDOK BAG',recipe=RECIPE,cacheHit=False,licence='Public Domain Mark 1.0',licenceUrl=LICENCE,attribution=ATTRIBUTION,horizontalCRS=CRS84,verticalDatum='none: 2D footprint only')
    target=root/'objects'/(digest+'.json');_budget(root,length+8192)
    if not target.exists():_atomic(target,data)
    if metadata:_atomic(pointer,_encode(receipt))
    stats['cacheMisses']+=1;return parsed,receipt

def _metadata(landing,collection):
    licences=[l.get('href') for l in landing.get('links',[]) if l.get('rel')=='license']
    if LICENCE not in licences:raise Unavailable('Official BAG Public Domain Mark notice missing/changed')
    if collection.get('id')!='pand' or CRS84 not in collection.get('crs',[]):raise Unavailable('Unsupported BAG collection/CRS')
    updated=collection.get('updated','')
    if not re.fullmatch(r'20\d\d-\d\d-\d\dT\d\d:\d\d:\d\dZ',updated):raise Unavailable('Missing BAG dataset update identity')
    return updated

def _polygons(feature,points):
    if feature.get('type')!='Feature':raise Unavailable('Invalid BAG feature')
    p=feature.get('properties',{});identity=p.get('identificatie','')
    if not isinstance(identity,str) or not re.fullmatch(r'\d{16}',identity):raise Unavailable('Missing stable BAG identifier')
    status=p.get('status','')
    if not isinstance(status,str):raise Unavailable('Invalid BAG status')
    status=status.casefold().strip()
    if status not in PRESENT:return identity,status,[]
    geometry=feature.get('geometry',{})
    if geometry.get('type') not in ('Polygon','MultiPolygon') or geometry.get('crs'):raise Unavailable('Unsupported BAG footprint geometry')
    polygons=geometry.get('coordinates',[]) if geometry['type']=='MultiPolygon' else [geometry.get('coordinates',[])]
    if not 1<=len(polygons)<=256:raise Unavailable('BAG part budget')
    out=[]
    for rings in polygons:
        if not isinstance(rings,list) or not 1<=len(rings)<=256:raise Unavailable('BAG ring budget')
        for ring in rings:
            if not isinstance(ring,list) or not 4<=len(ring)<=50000 or ring[0]!=ring[-1]:raise Unavailable('Open or oversized BAG ring')
            points[0]+=len(ring)
            if points[0]>MAX_POINTS:raise Unavailable('BAG total vertex budget')
            if any(not isinstance(q,list) or len(q)!=2 or any(isinstance(v,bool) or not isinstance(v,(int,float)) or not math.isfinite(v) for v in q) or not (2.5<=q[0]<=7.5 and 50<=q[1]<=54) for q in ring):raise Unavailable('BAG coordinates not supported Netherlands CRS84 geography')
        polygon=Polygon(rings[0],rings[1:])
        if not polygon.is_valid or polygon.area<=0:raise Unavailable('Invalid BAG topology; no repair/infill')
        out.append(polygon)
    return identity,status,out

def collect_pages(first,bounds,load):
    """All pages must validate before caller can change a single input footprint."""
    url=first;seen=set();identities={};features=[];receipts=[];point_count=[0];count=0;total_bytes=0
    for page in range(MAX_PAGES):
        if url in seen or not _allowed(url,bounds):raise Unavailable('Repeated/unsafe BAG pagination')
        seen.add(url);data,receipt=load(url);receipts.append(receipt)
        size=receipt.get('bytes')
        if not isinstance(size,int) or not 0<size<=MAX_PAGE_BYTES:raise Unavailable('BAG source receipt byte budget')
        total_bytes+=size
        if total_bytes>MAX_TOTAL_BYTES:raise Unavailable('BAG total page byte budget')
        if data.get('type')!='FeatureCollection' or data.get('crs'):raise Unavailable('Unsupported BAG page/CRS')
        rows=data.get('features')
        if not isinstance(rows,list) or len(rows)>PAGE_LIMIT or data.get('numberReturned')!=len(rows):raise Unavailable('BAG page count incomplete')
        count+=len(rows)
        if count>MAX_FEATURES:raise Unavailable('BAG feature budget')
        for row in rows:
            identity,status,parts=_polygons(row,point_count);signature=_digest(_encode(row))
            if parts and not any(p.intersects(box(*bounds)) for p in parts):raise Unavailable('BAG feature outside requested footprint window')
            if identity in identities:raise Unavailable('Repeated BAG identity across pages; no partial result')
            identities[identity]=signature
            features.append(dict(id=identity,status=status,parts=parts))
        following=[link for link in data.get('links',[]) if link.get('rel')=='next']
        if len(following)>1:raise Unavailable('Ambiguous BAG pagination')
        if not following:
            matched=data.get('numberMatched')
            if matched is not None and (not isinstance(matched,int) or matched!=count):raise Unavailable('BAG source result count incomplete')
            return features,receipts,count
        if not rows:raise Unavailable('Empty BAG page with continuation')
        url=following[0].get('href','')
    raise Unavailable('BAG pagination exceeds budget; whole window retains OSM')

def _osm_vertex_cost(element,remaining,deadline):
    """Bound raw source work BEFORE entering GEOS polygon/union construction."""
    count=0
    def add(ring):
        nonlocal count
        if time.monotonic()>deadline:raise Unavailable('Dutch OSM comparison deadline')
        if not isinstance(ring,list):raise Unavailable('Invalid OSM footprint ring')
        count+=len(ring)
        if count>MAX_OSM_OBJECT_POINTS or count>remaining:raise Unavailable('Dutch OSM vertex budget')
    add(element.get('geometry') or [])
    holes=element.get('_holes') or []
    if not isinstance(holes,list) or len(holes)>256:raise Unavailable('Dutch OSM hole budget')
    for ring in holes:add(ring)
    if element.get('type')=='relation':
        members=element.get('members') or []
        if not isinstance(members,list) or len(members)>MAX_OSM_RELATION_MEMBERS:raise Unavailable('Dutch OSM relation-member budget')
        for member in members:
            if time.monotonic()>deadline:raise Unavailable('Dutch OSM comparison deadline')
            if member.get('type')=='way':add(member.get('geometry') or [])
    return count

def _project_shapes(polygons,transform,deadline):
    result=[]
    for polygon in polygons:
        if time.monotonic()>deadline:raise Unavailable('Dutch geometry projection deadline')
        result.append(shape_transform(transform,polygon))
        if time.monotonic()>deadline:raise Unavailable('Dutch geometry projection deadline')
    return result

def prefer(combined,frame,world_bounds,cache,event=None,loader=None):
    """Select official positive footprints only; unmatched OSM always survives."""
    if frame.country_code!='NL':return combined,[]
    receipts=[];started=time.monotonic();stats=dict(cacheHits=0,cacheMisses=0,downloadBytes=0)
    def emit(name,**values):
        if event:event(name,**values)
    def fail(error):
        result=dict(combined);result['internationalBuildingSource']=dict(provider='PDOK BAG',recipe=RECIPE,status='fallback',reason=str(error),retryAfterSeconds=300,**stats)
        emit('building-source-fallback',**result['internationalBuildingSource']);return result,receipts
    try:
        root=_root(cache);deadline=started+MAX_SECONDS
        # Densify all four edges; four-corner bounds can under-query projected arcs.
        a,b,c,d=world_bounds
        if not all(math.isfinite(v) for v in world_bounds) or a>=c or b>=d or max(c-a,d-b)>5000:raise Unavailable('Dutch source window budget')
        transform=Transformer.from_crs(frame.world_projection,4326,always_xy=True);ox,oz=frame.world_origin;geographic=[]
        for i in range(33):
            t=i/32
            geographic.extend(transform.transform(x+ox,y+oz) for x,y in ((a+(c-a)*t,b),(a+(c-a)*t,d),(a,b+(d-b)*t),(c,b+(d-b)*t)))
        bounds=tuple(round(v,8) for v in (min(p[0] for p in geographic)-.000001,min(p[1] for p in geographic)-.000001,max(p[0] for p in geographic)+.000001,max(p[1] for p in geographic)+.000001))
        if not all(math.isfinite(v) for v in bounds) or bounds[0]<2.5 or bounds[2]>7.5 or bounds[1]<50 or bounds[3]>54:raise Unavailable('Outside supported Dutch footprint query geography')
        def load(url,metadata=False):
            if not _allowed(url,bounds):raise Unavailable('Unapproved Dutch source URL')
            return loader(url) if loader else _load(url,root,deadline,bounds,stats,metadata)
        landing,receipt=load(BASE+'?f=json',True);receipts.append(receipt)
        collection,receipt=load(COLLECTION+'?f=json',True);receipts.append(receipt);release=_metadata(landing,collection)
        first=ITEMS+'?'+urllib.parse.urlencode(dict(f='json',bbox=','.join(map(str,bounds)),limit=PAGE_LIMIT))
        bundle=_safe(root/(_digest(_encode(dict(recipe=RECIPE,bounds=bounds,release=release)))+'.bundle.json'))
        loaded=None
        if not loader and bundle.exists():
            if bundle.is_symlink() or bundle.stat().st_size>262144:raise Unavailable('Invalid Dutch cache bundle')
            memo=_json(bundle.read_bytes())
            if memo.get('recipe')==RECIPE and memo.get('release')==release and memo.get('bounds')==list(bounds) and time.time()-memo.get('acquiredUTC',0)<TTL:
                pages=memo.get('pages',[])
                if not 1<=len(pages)<=MAX_PAGES or len({r.get('url') for r in pages})!=len(pages):raise Unavailable('Dutch cache page budget')
                by_url={r['url']:r for r in pages}
                def cached(url):
                    if url not in by_url:raise Unavailable('Incomplete Dutch cached pagination')
                    r=dict(by_url[url],cacheHit=True);stats['cacheHits']+=1;return _read_object(root,r),r
                loaded=collect_pages(first,bounds,cached)
        features,pages,count=loaded or collect_pages(first,bounds,lambda url:load(url));receipts.extend(pages)
        for r in receipts:r.update(release=release,recipe=RECIPE,licence='Public Domain Mark 1.0',licenceUrl=LICENCE,attribution=ATTRIBUTION)
        if not loader and loaded is None:
            value=_encode(dict(recipe=RECIPE,release=release,bounds=list(bounds),acquiredUTC=time.time(),pages=pages));_budget(root,len(value));_atomic(bundle,value)
        elements=combined.get('elements',[]);candidates=[];protected=[];all_building_shapes=[];osm_points=0
        if not isinstance(elements,list) or len(elements)>MAX_OSM_ELEMENTS:raise Unavailable('Dutch OSM element budget')
        for item in elements:
            if time.monotonic()>deadline:raise Unavailable('Dutch OSM comparison deadline')
            tags=item.get('tags',{})
            if not tags.get('building'):continue
            if len(candidates)>=MAX_OSM_BUILDINGS:raise Unavailable('Dutch OSM building budget')
            osm_points+=_osm_vertex_cost(item,MAX_OSM_POINTS-osm_points,deadline)
            polygon=_osm_polygon(item)
            if time.monotonic()>deadline:raise Unavailable('Dutch OSM comparison deadline')
            if polygon is None:raise Unavailable('Existing building footprint cannot be compared safely')
            private=item.get('private') or tags.get('earthunscripted:private') or not isinstance(item.get('id'),int) or any(tags.get(k) for k in ('highway','railway','waterway'))
            all_building_shapes.append(polygon);candidates.append(item);protected.append(bool(private))
        # IoU in local metric coordinates; no degree-area calibration claim.
        metric=Transformer.from_crs(4326,28992,always_xy=True)
        shapes=_project_shapes(all_building_shapes,metric.transform,deadline);tree=STRtree(shapes) if shapes else None
        all_parts=_project_shapes((p for f in features for p in f['parts']),metric.transform,deadline)
        official_tree=STRtree(all_parts) if all_parts else None
        part_owners=[f['id'] for f in features for p in f['parts']];conflicting_official=set()
        for i,p in enumerate(all_parts):
            if time.monotonic()>deadline:raise Unavailable('Dutch geometry comparison deadline')
            if p.area>2000000 or max(p.bounds[2]-p.bounds[0],p.bounds[3]-p.bounds[1])>2500:raise Unavailable('Dutch whole-building size budget')
            for k in official_tree.query(p):
                if time.monotonic()>deadline:raise Unavailable('Dutch geometry comparison deadline')
                k=int(k)
                if k>i and p.intersection(all_parts[k]).area>.05:
                    conflicting_official.update((part_owners[i],part_owners[k]))
        additions=[];removed=set();skipped_conflicts=0;status_counts={}
        for feature in sorted(features,key=lambda f:f['id']):
            if time.monotonic()>deadline:raise Unavailable('Dutch footprint selection deadline')
            status=feature['status'];status_counts[status]=status_counts.get(status,0)+1
            # Ambiguous 2D source overlaps do not invalidate unrelated buildings.
            # Keep any existing OSM at those footprints; never clip/repair or
            # choose a duplicate solid based on an unsupported height guess.
            if not feature['parts'] or feature['id'] in conflicting_official:continue
            pending=[];matches=set();reject=False
            for index,polygon in enumerate(feature['parts']):
                projected=shape_transform(metric.transform,polygon);hits=[]
                for k in tree.query(projected) if tree is not None else []:
                    if time.monotonic()>deadline:raise Unavailable('Dutch OSM overlap deadline')
                    k=int(k);overlap=shapes[k].intersection(projected).area
                    if overlap>.05:hits.append((k,overlap/shapes[k].union(projected).area))
                # Ambiguous generalized groups or private overlap retain existing
                # footprints; never add a second conflicting solid building.
                if hits and (len(hits)!=1 or protected[hits[0][0]] or hits[0][1]<.80):reject=True;break
                match=hits[0][0] if hits else None
                if match is not None and (match in removed or match in matches):reject=True;break
                if match is not None:matches.add(match)
                tags={'building':'yes','source':'Kadaster / PDOK BAG','source:version':release,'source:attribution':ATTRIBUTION,'source:bag:status':status}
                if match is not None:
                    old=candidates[match];tags.update({k:v for k,v in old.get('tags',{}).items() if k in ('height','building:levels','roof:shape','roof:height','min_height')});tags['building']=old['tags']['building'];tags['source:attributes']='OpenStreetMap/'+str(old.get('type'))+'/'+str(old.get('id'))
                pending.append(dict(type='way',id='pdok-bag/'+feature['id']+'/'+str(index),geometry=[dict(lon=x,lat=y) for x,y in polygon.exterior.coords],_holes=[[dict(lon=x,lat=y) for x,y in ring.coords] for ring in polygon.interiors],tags=tags))
            if reject:skipped_conflicts+=1;continue
            removed.update(matches);additions.extend(pending)
        removed_objects={id(candidates[i]) for i in removed}
        kept=[item for item in elements if id(item) not in removed_objects]
        result=dict(combined);result['elements']=kept+additions
        result['internationalBuildingSource']=dict(provider='Kadaster / PDOK BAG',recipe=RECIPE,status='selected' if additions else 'no-selected-footprints',release=release,queryBoundsCRS84=list(bounds),sourceFeatures=count,osmComparedBuildings=len(candidates),osmInputVertices=osm_points,conflictingOfficialFeaturesSkipped=len(conflicting_official),selectedWholeParts=len(additions),strongMatchesReplaced=len(removed),ambiguousGroupsRetained=skipped_conflicts,statusCounts=status_counts,licence='Public Domain Mark 1.0',attribution=ATTRIBUTION,heightPolicy='2D official footprints; generic existing height unless strong OSM attribute match, not measured BAG height',coveragePolicy='Positive per-feature preference only; unmatched OSM retained, including empty/border areas. Collection extent is not a national coverage mask.',seconds=time.monotonic()-started,**stats)
        emit('building-source-selected',**result['internationalBuildingSource']);return result,receipts
    except Exception as error:return fail(error)

def retry_due(manifest,now=None):
    status=manifest.get('internationalBuildingSource')
    if not status:return False
    return (time.time() if now is None else now)-manifest.get('createdUTC',0)>=(300 if status.get('status')=='fallback' else TTL)
