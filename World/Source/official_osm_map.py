"""Small official OSM map-API fallback for complete bounded area queries.

The public editing API is a last resort, not a bulk global data service. Limit
area, bytes, objects and request rate; retain raw XML and its real attribution.
Map API relation membership is NOT complete by definition: required mapped
area relations must resolve every member locally or this adapter refuses them.
Ways selected by the bbox have full node lists, matching Overpass bbox rules.
"""
from pathlib import Path
import hashlib,json,math,re,threading,time
from urllib.parse import urlencode
import xml.etree.ElementTree as ET

RECIPE='official-osm-map-bounded-v1'
MAX_AGE=30*86400
_lock=threading.Lock()
_last_request=0.

def eligible(query,bounds):
    if not query.startswith('[out:json][timeout:25];(way[highway](') or 'way[railway]('not in query or not query.endswith(');out body geom;'):return False
    if len(bounds)!=4 or not all(math.isfinite(v)for v in bounds):return False
    s,w,n,e=bounds
    return -90<=s<n<=90 and -180<=w<e<=180 and (e-w)*(n-s)<=.02

def required_relation(tags):
    return bool(tags.get('building')or tags.get('amenity')=='parking'or tags.get('railway')=='platform'or tags.get('public_transport')=='platform'or tags.get('natural')in('water','wood')or tags.get('landuse')=='forest'or tags.get('waterway')=='riverbank')

def convert(data,url,bounds,fetched):
    if len(data)>8*1024**2 or b'<!DOCTYPE'in data.upper():raise ValueError('Invalid official map XML envelope')
    root=ET.fromstring(data)
    if root.tag!='osm'or root.get('version')!='0.6'or not root.get('generator')or not root.get('copyright')or not root.get('license'):raise ValueError('Invalid official OSM response metadata')
    nodes={};ways={};relations={};elements=[]
    for element in root:
        if element.tag not in('node','way','relation'):continue
        kind=element.tag;identity=int(element.attrib['id']);target={'node':nodes,'way':ways,'relation':relations}[kind]
        if identity<=0 or identity in target or element.get('visible')=='false':raise ValueError('Invalid/duplicate official OSM object')
        row=dict(type=kind,id=identity,tags={t.attrib['k']:t.attrib['v']for t in element.findall('tag')})
        for name in('version','timestamp','changeset'):
            if name in element.attrib:row[name]=int(element.get(name))if name!='timestamp'else element.get(name)
        if kind=='node':
            row.update(lat=float(element.attrib['lat']),lon=float(element.attrib['lon']))
            if not math.isfinite(row['lat'])or not math.isfinite(row['lon'])or abs(row['lat'])>90 or abs(row['lon'])>180:raise ValueError('Invalid official OSM coordinate')
        elif kind=='way':row['nodes']=[int(n.attrib['ref'])for n in element.findall('nd')]
        else:row['members']=[dict(type=m.attrib['type'],ref=int(m.attrib['ref']),role=m.get('role',''))for m in element.findall('member')]
        target[identity]=row;elements.append(row)
    if len(nodes)>10000 or len(ways)>1000 or len(relations)>200:raise ValueError('Official OSM fallback object budget exceeded')
    for way in ways.values():
        if len(way['nodes'])<2 or any(n not in nodes for n in way['nodes']):raise ValueError('Incomplete official OSM way')
        way['geometry']=[dict(lat=nodes[n]['lat'],lon=nodes[n]['lon'])for n in way['nodes']]
    for relation in relations.values():
        if not required_relation(relation['tags']):continue
        for member in relation['members']:
            if member['type']=='way'and member['ref']in ways:member['geometry']=ways[member['ref']]['geometry']
            elif member['type']=='node'and member['ref']in nodes:member.update(lat=nodes[member['ref']]['lat'],lon=nodes[member['ref']]['lon'])
            else:raise ValueError('Incomplete required official OSM relation '+str(relation['id']))
    return dict(version=.6,generator='EarthUnscripted official OSM map adapter',copyright=root.get('copyright'),attribution=root.get('attribution'),license=root.get('license'),elements=elements,
        officialMapSource=dict(recipe=RECIPE,url=url,bounds=bounds,sourceSHA256=hashlib.sha256(data).hexdigest(),fetchedUTC=fetched,completeGeometry=True,timestampKind='acquisition-time; no database snapshot timestamp supplied'))

def validate_empty(document):
    source=document.get('officialMapSource',{})
    bounds=source.get('bounds',[])
    if document.get('version')!=.6 or document.get('generator')!='EarthUnscripted official OSM map adapter'or source.get('recipe')!=RECIPE or not source.get('url','').startswith('https://api.openstreetmap.org/api/0.6/map?bbox=')or not re.fullmatch('[0-9a-f]{64}',source.get('sourceSHA256',''))or source.get('completeGeometry')is not True or len(bounds)!=4 or not all(math.isfinite(x)for x in bounds)or not isinstance(source.get('fetchedUTC'),(float,int)) or not math.isfinite(source['fetchedUTC']) or not (-90<=bounds[0]<bounds[2]<=90 and -180<=bounds[1]<bounds[3]<=180):raise ValueError('Empty official map lacks complete bounded acquisition proof')

def acquire(path,query,bounds,fetch,event,cache_only=False):
    global _last_request
    if not eligible(query,bounds):raise ValueError('Official map fallback outside small full-area scope')
    s,w,n,e=bounds;url='https://api.openstreetmap.org/api/0.6/map?'+urlencode({'bbox':','.join(f'{v:.10f}'for v in[w,s,e,n])});query_pin=hashlib.sha256(query.encode()).hexdigest();receipt_path=path.with_suffix(path.suffix+'.receipt.json')
    with _lock:
        if path.is_file()and receipt_path.is_file():
            previous=json.loads(receipt_path.read_text());source=previous.get('officialMapSource',{});raw=path.parent/source.get('rawFile','invalid')
            if source.get('recipe')==RECIPE and source.get('querySHA256')==query_pin and source.get('bounds')==bounds and raw.name==source.get('rawFile')and raw.suffix=='.osm'and raw.is_file()and time.time()-previous['fetchedUTC']<MAX_AGE and hashlib.sha256(path.read_bytes()).hexdigest()==previous['sha256']:
                raw_receipt=json.loads(raw.with_suffix('.osm.receipt.json').read_text());data=raw.read_bytes()
                if raw_receipt['url']==url and raw_receipt['sha256']==hashlib.sha256(data).hexdigest()==source.get('sourceSHA256')and time.time()-raw_receipt['fetchedUTC']<MAX_AGE:
                    expected=convert(data,url,bounds,raw_receipt['fetchedUTC']);body=json.dumps(expected,separators=(',',':')).encode()
                    if hashlib.sha256(body).hexdigest()==previous['sha256']:
                        result=dict(previous,file=path.name,bytes=path.stat().st_size,cached=True,seconds=0);event('map-provider-selected',provider='official-osm-map',transport='verified-cache',cached=True);return result
        if cache_only:raise FileNotFoundError('No exact complete official map cache')
        # Keep old raw snapshots; a new freshness window never overwrites them.
        key=hashlib.sha256((url+'|'+str(int(time.time()//MAX_AGE))).encode()).hexdigest()[:20];raw=path.with_name('official-map-'+key+'.osm')
        delay=max(0,1-(time.monotonic()-_last_request))
        if delay:time.sleep(delay)
        _last_request=time.monotonic()
        fetch(raw,url,event,max_bytes=8*1024**2,download_timeout=12)
        raw_receipt=json.loads(raw.with_suffix('.osm.receipt.json').read_text());data=raw.read_bytes()
        if raw_receipt['url']!=url or raw_receipt['sha256']!=hashlib.sha256(data).hexdigest()or time.time()-raw_receipt['fetchedUTC']>=MAX_AGE:raise ValueError('Official map raw source identity/freshness mismatch')
        document=convert(data,url,bounds,raw_receipt['fetchedUTC']);body=json.dumps(document,separators=(',',':')).encode();source=dict(document['officialMapSource'],rawFile=raw.name,querySHA256=query_pin)
        temporary=path.with_suffix('.json.official-partial');temporary.write_bytes(body);temporary.replace(path)
        receipt=dict(url=url,sha256=hashlib.sha256(body).hexdigest(),fetchedUTC=raw_receipt['fetchedUTC'],requestBodySha256=None,officialMapSource=source,derived=True)
        temporary=receipt_path.with_suffix('.json.official-partial');temporary.write_text(json.dumps(receipt,separators=(',',':')));temporary.replace(receipt_path)
        result=dict(receipt,file=path.name,bytes=len(body),cached=False,seconds=0);event('map-provider-selected',provider='official-osm-map',transport='GET',cached=False,sourceSHA256=source['sourceSHA256'],bounds=bounds);return result
