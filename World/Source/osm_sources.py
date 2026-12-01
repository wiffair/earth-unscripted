"""Bounded OSM mirrors with geographic scope, transport and outage state.

All mirrors provide OSM topology, not independent survey evidence. Responses
still pass area_pipeline.fetch's complete-geometry and remark validation.
"""
import json
import time
import re
from datetime import datetime
from urllib.parse import urlencode

GLOBAL_SOURCES=(
    ('private-coffee','https://overpass.private.coffee/api/interpreter','POST'),
    ('overpass-de','https://overpass-api.de/api/interpreter','POST'),
    ('vk-maps','https://maps.mail.ru/osm/tools/overpass/api/interpreter','GET'),
)
COOLDOWN_SECONDS=300.
_unavailable={}
_last_success=None


def validate_complete_empty(document):
    """An empty bounded map is data, but an error-shaped empty body is not."""
    if document.get('elements')!=[]:return
    if 'officialMapSource'in document:
        import official_osm_map
        official_osm_map.validate_empty(document);return
    metadata=document.get('osm3s',{})
    if (document.get('version')!=.6 or not isinstance(document.get('generator'),str)
            or not document['generator'].strip() or not isinstance(metadata,dict)
            or not re.fullmatch(r'\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z',str(metadata.get('timestamp_osm_base','')))
            or document.get('remark')):
        raise ValueError('Empty map lacks complete Overpass response metadata')
    try:datetime.strptime(metadata['timestamp_osm_base'],'%Y-%m-%dT%H:%M:%SZ')
    except ValueError as error:raise ValueError('Empty map has invalid source timestamp') from error


def requests(frame, query):
    sources=list(GLOBAL_SOURCES)
    if frame.provider in ('britain','welsh','england'):
        sources.insert(0,('britain-ireland','https://overpass.atownsend.org.uk/api/interpreter','POST'))
    elif frame.provider in ('switzerland','swiss-or-coarse'):
        sources.insert(0,('switzerland','https://overpass.osm.ch/api/interpreter','POST'))
    body=urlencode({'data':query}).encode()
    return [(name,url+'?'+body.decode() if method=='GET' else url,None if method=='GET' else body)
            for name,url,method in sources]


def acquire(path, frame, query, fetch, event, geographic_bounds, **fetch_options):
    global _last_success
    import official_osm_map
    official=official_osm_map.eligible(query,geographic_bounds)
    if official:
        try:return official_osm_map.acquire(path,query,geographic_bounds,fetch,event,cache_only=True)
        except (OSError,ValueError,KeyError,TypeError):pass
    candidates=requests(frame,query)
    # A verified cache may belong to an otherwise unavailable mirror. Let the
    # existing fetch validate it first; a cooldown affects remote misses only.
    previous=None
    try:previous=json.loads(path.with_suffix(path.suffix+'.receipt.json').read_text()).get('url')
    except (OSError,ValueError,AttributeError):pass
    candidates.sort(key=lambda row:(row[1]!=previous,row[0]!=_last_success))
    if previous and path.is_file() and all(url!=previous for _,url,_ in candidates):
        # Regional extracts and live-discovered mirrors keep their real source
        # URL in the receipt. An optional-query outage must not make that
        # verified local map unreachable. The transport's cache-only path
        # enforces freshness/hash/query/geometry checks and forbids networking.
        for name,url,body in sorted(candidates,key=lambda row:row[2] is None):
            try:
                receipt=fetch(path,url,event,body,geographic_bounds=geographic_bounds,
                              city_hint=frame.name,cache_only=True,**fetch_options)
                if not receipt.get('cached'):raise ValueError('Cache-only map probe did not return cached evidence')
                event('map-provider-selected',provider='verified-retained-source',transport='cache',cached=True)
                return receipt
            except (OSError,ValueError,KeyError,TypeError):pass
    errors=[]
    for name,url,body in candidates:
        if _unavailable.get(name,0)>time.time() and url!=previous:
            event('map-provider-cooldown',provider=name);continue
        try:
            receipt=fetch(path,url,event,body,geographic_bounds=geographic_bounds,city_hint=frame.name,**fetch_options)
            _last_success=name;_unavailable.pop(name,None)
            event('map-provider-selected',provider=name,transport='GET' if body is None else 'POST',cached=receipt['cached'])
            return receipt
        except Exception as error:
            _unavailable[name]=time.time()+COOLDOWN_SECONDS
            errors.append(name+': '+str(error));event('source-retry',provider=name,error=str(error))
    # Optional metadata queries can cool every HTTP mirror while a complete
    # local regional extract remains usable for a NEW area query. Its transport
    # normally runs behind those mirrors, so skipping them must not hide it.
    # Keep exact-query cache behaviour above unchanged. This capability may
    # derive a new bounded query from verified retained files, never network.
    retained=getattr(fetch,'retained_map',None)
    if official and callable(retained) and not fetch_options.get('cache_only',False):
        try:
            receipt=retained(path,query,geographic_bounds,event,city_hint=frame.name)
            if not receipt.get('regional') or not receipt.get('derivedFromRetainedSources'):
                raise ValueError('Retained map probe lacks local source proof')
            event('map-provider-selected',provider='retained-regional-source',transport='local-extraction',cached=receipt['cached'])
            return receipt
        except (OSError,ValueError,KeyError,TypeError,RuntimeError) as error:
            event('retained-map-source-unavailable',error=str(error))
    if official and _unavailable.get('official-osm-map',0)<=time.time():
        try:return official_osm_map.acquire(path,query,geographic_bounds,fetch,event)
        except Exception as error:
            _unavailable['official-osm-map']=time.time()+COOLDOWN_SECONDS
            errors.append('official-osm-map: '+str(error));event('source-retry',provider='official-osm-map',error=str(error))
    raise RuntimeError('No complete OSM source available: '+str(errors or ['all mirrors in bounded cooldown']))
