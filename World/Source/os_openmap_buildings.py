"""Official OS OpenMap Local building input for the existing numeric world worker.

Only building source records are replaced. Road/terrain/topology derivation is
untouched. Unavailable/corrupt/unsupported source squares retain OSM records;
verified empty source coverage is not confused with an acquisition failure.
"""
from pathlib import Path, PurePosixPath
from functools import lru_cache
from collections import OrderedDict
from contextlib import contextmanager
import os, sqlite3, threading, uuid, zlib
from shapely.prepared import prep
import hashlib, io, json, math, re, ssl, struct, time, urllib.parse, urllib.request, zipfile
import certifi
from pyproj import Transformer
from shapely.geometry import Polygon, box, shape
from shapely import make_valid
from shapely.ops import transform as shape_transform, unary_union
from shapely.strtree import STRtree

RECIPE='OSOpenMapLocalBuildings1'
PRODUCT='https://api.os.uk/downloads/v1/products/OpenMapLocal'
MAX_METADATA=2*1024*1024
MAX_ARCHIVE=128*1024*1024
MAX_EXPANDED=512*1024*1024
MAX_RECORDS=1000000
MAX_RECORD_BYTES=8*1024*1024
MAX_PARTS=4096
MAX_POINTS=200000
MAX_SELECTED_POINTS=400000
MAX_SELECTED_BUILDINGS=12000
MAX_SQUARES=4
MAX_CACHE=512*1024*1024
GRID_NAME='uk_os_OSTN15_NTv2_OSGBtoETRS.tif'
GRID_SHA='5d6ed64d2119952c4c559fa1fccbc594b6520fc3ec3ef2fc10be13202c4384fa'
COVERAGE_SHA='2a17c007a604e61038114929c8b82a6e25c59780e4b3d675f6df28fb7e18ee80'
TIMEOUT=18
METADATA_TTL=24*60*60
ATTRIBUTION='Contains Ordnance Survey data © Crown copyright and database right {year}'

class Unavailable(ValueError): pass

def _sha(path):
    h=hashlib.sha256()
    with Path(path).open('rb') as f:
        for b in iter(lambda:f.read(65536),b''):h.update(b)
    return h.hexdigest()

def _owned(path,root):
    root=Path(root).absolute();p=Path(path).absolute()
    if root!=p and root not in p.parents:raise Unavailable('OS source cache path escapes owned cache')
    for q in (p,*p.parents):
        if q.is_symlink() and not (str(q) in ('/tmp','/var') and q.resolve()==Path('/private'+str(q))):raise Unavailable('Linked OS source cache path refused')
    return p

def _atomic(path,data):
    path.parent.mkdir(parents=True,exist_ok=True);temp=path.with_name(path.name+'.partial')
    if temp.exists():temp.rename(temp.with_name(temp.name+'.interrupted-'+str(time.time_ns())))
    try:
        with temp.open('xb') as f:f.write(data);f.flush()
        temp.replace(path)
    finally:
        if temp.exists():temp.unlink()

def _api_source_url(url):
    try:
        p=urllib.parse.urlsplit(url)
        return (p.scheme=='https' and p.hostname=='api.os.uk' and p.port in (None,443)
                and not p.username and not p.password and not p.fragment
                and p.path in ('/downloads/v1/products/OpenMapLocal','/downloads/v1/products/OpenMapLocal/downloads'))
    except ValueError:return False

class _OSRedirectGuard(urllib.request.HTTPRedirectHandler):
    """Validate every redirect BEFORE urllib contacts its destination.

    The public API's307 is authoritative for a short-lived signed object URL.
    Only the observed official OS account and exact expected archive path are
    admitted; arbitrary Azure/S3/OS-subdomain redirects are not trusted.
    """
    max_repeats=1
    max_redirections=2
    def __init__(self,archive_path=None):super().__init__();self.archive_path=archive_path
    def allowed(self,url):
        if _api_source_url(url):return True
        try:
            p=urllib.parse.urlsplit(url)
            return (self.archive_path is not None and p.scheme=='https'
                    and p.hostname=='omseprd1stdstordownload.blob.core.windows.net'
                    and p.port in (None,443) and not p.username and not p.password and not p.fragment
                    and urllib.parse.unquote(p.path)==self.archive_path)
        except ValueError:return False
    def redirect_request(self,req,fp,code,msg,headers,newurl):
        if not self.allowed(newurl):raise Unavailable('Unexpected OS archive redirect')
        return super().redirect_request(req,fp,code,msg,headers,newurl)

def _download(url,path,maximum,expected_size=None,expected_md5=None,archive_path=None):
    if not _api_source_url(url):raise Unavailable('Unapproved OS source URL')
    # Archive redirects need the independently declared byte and digest checks.
    if archive_path is not None and (expected_size is None or expected_md5 is None):raise Unavailable('OS archive redirect requires official integrity metadata')
    guard=_OSRedirectGuard(archive_path)
    opener=urllib.request.build_opener(urllib.request.HTTPSHandler(context=ssl.create_default_context(cafile=certifi.where())),guard)
    path.parent.mkdir(parents=True,exist_ok=True);temporary=path.with_name(path.name+'.partial');total=0;md5=hashlib.md5();started=time.monotonic()
    if temporary.exists():temporary.rename(temporary.with_name(temporary.name+'.interrupted-'+str(time.time_ns())))
    try:
        request=urllib.request.Request(url,headers={'User-Agent':'EarthUnscripted-open-building-source/1'})
        with opener.open(request,timeout=TIMEOUT) as source,temporary.open('xb') as output:
            if not guard.allowed(source.geturl()):raise Unavailable('Unexpected OS archive redirect')
            while True:
                if time.monotonic()-started>35:raise Unavailable('OS source transfer exceeded35s')
                data=source.read(65536)
                if not data:break
                total+=len(data)
                if total>maximum:raise Unavailable('OS source transfer exceeds declared byte budget')
                output.write(data);md5.update(data)
        if expected_size is not None and total!=expected_size:raise Unavailable('OS official archive size mismatch')
        if expected_md5 is not None and md5.hexdigest()!=expected_md5:raise Unavailable('OS official archive MD5 mismatch')
        temporary.replace(path)
    finally:
        if temporary.exists():temporary.unlink()

def _json_cache(root,name,url):
    p=_owned(root/name,root)
    if not p.exists() or time.time()-p.stat().st_mtime>METADATA_TTL:
        try:_download(url,p,MAX_METADATA)
        except Exception:
            if not p.exists():raise  # A pinned retained release is usable offline.
    if p.stat().st_size>MAX_METADATA:raise Unavailable('OS metadata exceeds byte budget')
    return json.loads(p.read_text(encoding='utf-8'))

def square_for(east,north):
    e=math.floor(east/100000);n=math.floor(north/100000)
    if not 0<=e<=6 or not 0<=n<=12:raise Unavailable('Outside British National Grid coverage')
    a=(19-n)-(19-n)%5+(e+10)//5;b=((19-n)*5)%25+e%5
    if a>7:a+=1
    if b>7:b+=1
    return chr(a+65)+chr(b+65)

def _archive(root,row,release,stats=None):
    area=row.get('area');size=row.get('size');md5=row.get('md5')
    if not re.fullmatch(r'[A-HJ-Z]{2}',area or '') or not isinstance(size,int) or not 100<size<=MAX_ARCHIVE or not re.fullmatch('[0-9a-f]{32}',md5 or ''):raise Unavailable('Unsupported OS square metadata/budget')
    filename='opmplc_essh_'+area.lower()+'.zip'
    if row.get('fileName',filename)!=filename or not re.fullmatch(r'20[0-9]{2}-(?:0[1-9]|1[0-2])',release):raise Unavailable('Unexpected OS release/archive filename')
    archive_path='/downloads/OpenMapLocal/'+release+'/100kmSquares/ESRI Shapefile/'+filename
    name=f'{area}-{release}-{md5}.zip';p=_owned(root/name,root);raw_cached=p.exists()
    if not p.exists():
        if sum(q.stat().st_size for q in root.rglob('*') if q.is_file())+size>MAX_CACHE:raise Unavailable('Bounded OS source cache full; source retained without eviction, OSM fallback')
        _download(row['url'],p,MAX_ARCHIVE,size,md5,archive_path)
    verification_started=time.monotonic();verified,memo=_verified_identity(p,size,md5)
    if stats is not None:stats.setdefault('archiveVerification',[]).append(dict(area=area,rawArchiveCached=raw_cached,processMemo=memo,seconds=time.monotonic()-verification_started))
    receipt=dict(url=row['url'],sha256=verified['sha256'],bytes=size,provider='OS OpenMap Local',release=release,area=area,officialMD5=md5,cacheFile=name,recipe=RECIPE)
    with zipfile.ZipFile(p) as archive:
        notices=[n for n in archive.namelist() if n.endswith('/licence.txt')]
        if len(notices)!=1 or archive.getinfo(notices[0]).file_size>16384:raise Unavailable('OS source attribution notice missing or ambiguous')
        notice=archive.read(notices[0]);notice.decode('utf-8',errors='strict');receipt['noticeSHA256']=hashlib.sha256(notice).hexdigest();receipt['noticeMember']=notices[0]
    if _file_token(p)!=verified['token']:raise Unavailable('OS archive changed after official verification')
    _atomic(p.with_suffix('.receipt.json'),json.dumps(receipt,separators=(',',':')).encode())
    return p,receipt

def _read_exact(source,n):
    b=source.read(n)
    if len(b)!=n:raise Unavailable('Truncated OS shapefile/DBF')
    return b

def _fields(source):
    header=_read_exact(source,32);count=struct.unpack_from('<I',header,4)[0];length,row=struct.unpack_from('<HH',header,8)
    if not 0<=count<=MAX_RECORDS or not 33<=length<=8192 or not 2<=row<=4096:raise Unavailable('OS DBF dimensions exceed budget')
    descriptors=_read_exact(source,length-32);fields=[];offset=1
    for at in range(0,len(descriptors),32):
        if descriptors[at]==13:break
        d=descriptors[at:at+32]
        if len(d)!=32:raise Unavailable('Invalid DBF field descriptor')
        name=d[:11].split(b'\0')[0].decode('ascii');size=d[16];fields.append((name,offset,size));offset+=size
    if offset!=row:raise Unavailable('DBF field sizes differ from record size')
    return count,row,fields

def _polygon(record):
    if len(record)<44 or struct.unpack_from('<I',record)[0]!=5:raise Unavailable('OS building shape is not Polygon')
    count,points=struct.unpack_from('<II',record,36)
    if not 1<=count<=MAX_PARTS or not 4<=points<=MAX_POINTS or len(record)!=44+4*count+16*points:raise Unavailable('OS polygon parts/point record budget mismatch')
    starts=list(struct.unpack_from('<'+'I'*count,record,44))+[points]
    if starts[0]!=0 or any(b<=a or b>points for a,b in zip(starts,starts[1:])):raise Unavailable('Invalid OS polygon part offsets')
    xy=list(struct.iter_unpack('<dd',record[44+4*count:]));rings=[]
    for a,b in zip(starts,starts[1:]):
        ring=xy[a:b]
        if len(ring)<4 or ring[0]!=ring[-1] or any(not math.isfinite(v) for p in ring for v in p):raise Unavailable('OS polygon has open/nonfinite ring')
        polygon=Polygon(ring)
        if not polygon.is_valid or polygon.area<=0:raise Unavailable('Invalid OS polygon ring; no buffer/infill repair')
        rings.append(polygon)
    # ESRI multipart polygon orientation is retained by containment parity; holes
    # become holes, not an invented filled building. Nested islands remain separate.
    depth=[sum(other.contains(p.representative_point()) and other.area>p.area for other in rings) for p in rings]
    out=[]
    for i,p in enumerate(rings):
        if depth[i]%2:continue
        holes=[list(q.exterior.coords) for j,q in enumerate(rings) if depth[j]==depth[i]+1 and p.contains(q.representative_point())]
        made=Polygon(p.exterior.coords,holes)
        if not made.is_valid or made.area<=0:raise Unavailable('OS polygon topology invalid; source retained')
        out.append(made)
    return out

def _query_archive_stream(path,area,bng_window):
    """Stream selected SHP/DBF records. All source rings including holes survive."""
    selected=[];seen=set();point_total=0
    with zipfile.ZipFile(path) as z:
        names=z.namelist()
        if len(names)>256 or len(set(names))!=len(names) or sum(i.file_size for i in z.infolist())>MAX_EXPANDED:raise Unavailable('OS archive expanded/member budget')
        if any(PurePosixPath(n).is_absolute() or '..' in PurePosixPath(n).parts or '\\' in n for n in names):raise Unavailable('Unsafe OS archive member')
        for layer in ('Building','ImportantBuilding'):
            suffix=f'{area}_{layer}.shp';matches=[n for n in names if n.endswith('/'+suffix)]
            if len(matches)!=1:raise Unavailable('Missing/ambiguous required OS building layer')
            shp_name=matches[0];dbf_name=shp_name[:-4]+'.dbf';prj_name=shp_name[:-4]+'.prj'
            if dbf_name not in names or prj_name not in names:raise Unavailable('Incomplete OS shape component set')
            prj=z.read(prj_name).decode('ascii')
            if not ('British_National_Grid' in prj and 'OSGB_1936' in prj):raise Unavailable('Unexpected OS building CRS')
            with z.open(shp_name) as shp,z.open(dbf_name) as dbf:
                header=_read_exact(shp,100);count,row_size,fields=_fields(dbf)
                if struct.unpack_from('>I',header)[0]!=9994 or struct.unpack_from('<I',header,32)[0]!=5:raise Unavailable('Invalid OS Polygon shapefile header')
                total=0
                while True:
                    rh=shp.read(8)
                    if not rh:break
                    if len(rh)!=8:raise Unavailable('Truncated OS shape record header')
                    number,words=struct.unpack('>II',rh);length=words*2
                    if number!=total+1 or not 4<=length<=MAX_RECORD_BYTES:raise Unavailable('OS shape record identity/budget')
                    record=_read_exact(shp,length);attributes=_read_exact(dbf,row_size);total+=1
                    if attributes[0]!=32:raise Unavailable('Deleted OS building record prevents complete coverage claim')
                    if struct.unpack_from('<I',record)[0]==0:raise Unavailable('Null OS building geometry prevents complete coverage claim')
                    if len(record)<36:raise Unavailable('Truncated OS building bbox')
                    west,south,east,north=struct.unpack_from('<dddd',record,4)
                    if not all(math.isfinite(v) for v in (west,south,east,north)) or west>east or south>north:raise Unavailable('Invalid OS source bbox')
                    if not box(west,south,east,north).intersects(bng_window):continue
                    values={name:attributes[at:at+size].decode('cp1252').strip() for name,at,size in fields};identity=values.get('ID','')
                    if not re.fullmatch('[A-Za-z0-9-]{1,60}',identity):raise Unavailable('Missing OS source building identity')
                    for part,polygon in enumerate(_polygon(record)):
                        if not polygon.intersects(bng_window):continue
                        key=f'{identity}/{part}'
                        if key in seen:raise Unavailable('Duplicate OS building source key')
                        seen.add(key);point_total+=len(polygon.exterior.coords)+sum(len(r.coords) for r in polygon.interiors)
                        if len(selected)>=MAX_SELECTED_BUILDINGS or point_total>MAX_SELECTED_POINTS:raise Unavailable('Complete OS selected window exceeds building/point budget; retain OSM')
                        selected.append(dict(id=identity,part=part,important=layer=='ImportantBuilding',polygon=polygon,attributes=values))
                if total!=count:raise Unavailable('OS SHP/DBF record counts differ')
    return selected

# Derived query acceleration only. Raw source bytes and geometric predicates are
# unchanged. Each process independently authenticates the archive and verifies a
# retained index against its complete original source records before memo reuse.
INDEX_RECIPE='os-openmap-local-source-record-index-v1'
MAX_INDEX_BYTES=512*1024*1024
MAX_INDEX_CACHE=768*1024*1024
_verified_files=OrderedDict()
_verified_indexes=OrderedDict()
_index_thread_lock=threading.RLock()


def _token(stat):
    return (stat.st_dev,stat.st_ino,stat.st_size,stat.st_mtime_ns,stat.st_ctime_ns)


def _file_token(path):
    p=Path(path)
    if p.is_symlink() or not p.is_file():raise Unavailable('Non-regular or linked OS source/index file')
    return _token(p.stat())


def _verified_identity(path,expected_size=None,expected_md5=None):
    """No durable stat-only trust: every process hashes each new file identity.

    The before/after descriptor AND pathname guards catch replacement/mutation.
    Unchanged files may reuse a bounded process-local verified digest thereafter.
    """
    p=Path(path);token=_file_token(p);key=str(p.absolute());old=_verified_files.get(key)
    if old is not None and old['token']==token:
        result=old;memo=True;_verified_files.move_to_end(key)
    else:
        md5=hashlib.md5();sha=hashlib.sha256()
        with p.open('rb') as f:
            if _token(os.fstat(f.fileno()))!=token:raise Unavailable('OS file changed before verification')
            for data in iter(lambda:f.read(1024*1024),b''):md5.update(data);sha.update(data)
            if _token(os.fstat(f.fileno()))!=token:raise Unavailable('OS file changed during verification')
        if _file_token(p)!=token:raise Unavailable('OS file replaced during verification')
        result=dict(token=token,md5=md5.hexdigest(),sha256=sha.hexdigest());memo=False
        _verified_files[key]=result;_verified_files.move_to_end(key)
        while len(_verified_files)>64:_verified_files.popitem(last=False)
    if expected_size is not None and token[2]!=expected_size or expected_md5 is not None and result['md5']!=expected_md5:
        raise Unavailable('Cached OS archive no longer matches official metadata; retained for investigation')
    return result,memo


@contextmanager
def _index_lock(path):
    # Per-process serialization plus a per-key OS lock permits safe atomic reuse
    # across requests/processes. Only the owned derived-index lock is touched.
    with _index_thread_lock:
        descriptor=os.open(path,os.O_RDWR|os.O_CREAT|getattr(os,'O_NOFOLLOW',0),0o600)
        with os.fdopen(descriptor,'a+b') as lock:
            if _token(os.fstat(lock.fileno()))!=_file_token(path):raise Unavailable('OS index lock changed during open')
            if os.name=='nt':
                import msvcrt
                if lock.tell()==0:lock.write(b'\0');lock.flush()
                lock.seek(0);msvcrt.locking(lock.fileno(),msvcrt.LK_LOCK,1)
                try:yield
                finally:lock.seek(0);msvcrt.locking(lock.fileno(),msvcrt.LK_UNLCK,1)
            else:
                import fcntl
                fcntl.flock(lock.fileno(),fcntl.LOCK_EX)
                try:yield
                finally:fcntl.flock(lock.fileno(),fcntl.LOCK_UN)


def _source_records(path,area,layers,stats):
    """The original ALL-record structural checks; selected topology stays later.

    This deliberately does not call _polygon for an unselected source record.
    Record geometry that the original query skipped must not become a global
    coverage failure merely because it is present in an acceleration index.
    """
    before=_file_token(path);uid=0
    with zipfile.ZipFile(path) as z:
        if _token(os.fstat(z.fp.fileno()))!=before:raise Unavailable('OS archive replaced before scan')
        names=z.namelist()
        if len(names)>256 or len(set(names))!=len(names) or sum(i.file_size for i in z.infolist())>MAX_EXPANDED:raise Unavailable('OS archive expanded/member budget')
        if any(PurePosixPath(n).is_absolute() or '..' in PurePosixPath(n).parts or '\\' in n for n in names):raise Unavailable('Unsafe OS archive member')
        for layer_index,layer in enumerate(('Building','ImportantBuilding')):
            matches=[n for n in names if n.endswith('/'+f'{area}_{layer}.shp')]
            if len(matches)!=1:raise Unavailable('Missing/ambiguous required OS building layer')
            shp_name=matches[0];dbf_name=shp_name[:-4]+'.dbf';prj_name=shp_name[:-4]+'.prj'
            if dbf_name not in names or prj_name not in names:raise Unavailable('Incomplete OS shape component set')
            prj=z.read(prj_name).decode('ascii')
            if not ('British_National_Grid' in prj and 'OSGB_1936' in prj):raise Unavailable('Unexpected OS building CRS')
            with z.open(shp_name) as shp,z.open(dbf_name) as dbf:
                header=_read_exact(shp,100);count,row_size,fields=_fields(dbf)
                if struct.unpack_from('>I',header)[0]!=9994 or struct.unpack_from('<I',header,32)[0]!=5:raise Unavailable('Invalid OS Polygon shapefile header')
                layers.append(dict(layer=layer,count=count,rowSize=row_size,fields=[list(f) for f in fields]))
                total=0
                while True:
                    rh=shp.read(8)
                    if not rh:break
                    if len(rh)!=8:raise Unavailable('Truncated OS shape record header')
                    number,words=struct.unpack('>II',rh);length=words*2
                    if number!=total+1 or not 4<=length<=MAX_RECORD_BYTES:raise Unavailable('OS shape record identity/budget')
                    record=_read_exact(shp,length);attributes=_read_exact(dbf,row_size);total+=1;uid+=1
                    stats['sourceRecordsValidated']=stats.get('sourceRecordsValidated',0)+1
                    if attributes[0]!=32:raise Unavailable('Deleted OS building record prevents complete coverage claim')
                    if struct.unpack_from('<I',record)[0]==0:raise Unavailable('Null OS building geometry prevents complete coverage claim')
                    if len(record)<36:raise Unavailable('Truncated OS building bbox')
                    west,south,east,north=struct.unpack_from('<dddd',record,4)
                    if not all(math.isfinite(v) for v in (west,south,east,north)) or west>east or south>north:raise Unavailable('Invalid OS source bbox')
                    yield (uid,layer_index,total,west,south,east,north,record,attributes)
                if total!=count:raise Unavailable('OS SHP/DBF record counts differ')
        if _token(os.fstat(z.fp.fileno()))!=before:raise Unavailable('OS archive changed during source scan')
    if _file_token(path)!=before:raise Unavailable('OS archive replaced during source scan')


@contextmanager
def _index_read(path):
    connection=sqlite3.connect('file:'+urllib.parse.quote(str(path.absolute()))+'?mode=ro&immutable=1',uri=True)
    try:
        connection.execute('PRAGMA query_only=ON');connection.execute('PRAGMA trusted_schema=OFF')
        yield connection
    finally:connection.close()


def _index_metadata(path,area,identity,layers,records):
    return dict(schema=1,recipe=INDEX_RECIPE,archiveSHA256=identity['sha256'],archiveBytes=identity['token'][2],area=area,
                rawCRS='OSGB_1936/British_National_Grid metres',recordEncoding='zlib1-exact-source-bytes',projectionGridSHA256=GRID_SHA,
                layers=layers,records=records,indexSHA256=_verified_identity(path)[0]['sha256'],indexBytes=path.stat().st_size)


def _inflate_record(data,maximum):
    decoder=zlib.decompressobj();raw=decoder.decompress(data,maximum+1)
    if len(raw)>maximum or not decoder.eof or decoder.unused_data or decoder.unconsumed_tail:raise Unavailable('Corrupt/budget-exceeding OS indexed record')
    return raw


def _build_index(source,area,identity,database,manifest,root,stats):
    used=sum(p.stat().st_size for p in root.rglob('*') if p.is_file() and not p.is_symlink())
    available=min(MAX_INDEX_BYTES,MAX_INDEX_CACHE-used)
    if available<1024*1024:raise Unavailable('Bounded OS derived index cache full; original source query retained')
    temporary=_owned(root/(database.name+'.partial-'+uuid.uuid4().hex),root);connection=None;created=False;layers=[];total=0;started=time.monotonic()
    try:
        with temporary.open('xb'):pass
        created=True
        connection=sqlite3.connect(str(temporary));connection.execute('PRAGMA page_size=4096');connection.execute('PRAGMA journal_mode=OFF');connection.execute('PRAGMA synchronous=OFF');connection.execute('PRAGMA max_page_count='+str(available//4096));connection.execute('PRAGMA temp_store=MEMORY')
        connection.execute('CREATE TABLE records(id INTEGER PRIMARY KEY,layer INTEGER NOT NULL,ordinal INTEGER NOT NULL,west REAL NOT NULL,south REAL NOT NULL,east REAL NOT NULL,north REAL NOT NULL,shape BLOB NOT NULL,attrs BLOB NOT NULL)')
        connection.execute('CREATE VIRTUAL TABLE spatial USING rtree(id,west,east,south,north)')
        with connection:
            for row in _source_records(source,area,layers,stats):
                connection.execute('INSERT INTO records VALUES(?,?,?,?,?,?,?,?,?)',row[:7]+(zlib.compress(row[7],1),zlib.compress(row[8],1)))
                connection.execute('INSERT INTO spatial VALUES(?,?,?,?,?)',(row[0],row[3],row[5],row[4],row[6]));total+=1
        if connection.execute("SELECT rtreecheck('spatial')").fetchone()[0]!='ok':raise Unavailable('OS RTree construction validation failed')
        connection.close();connection=None
        if _file_token(source)!=identity['token']:raise Unavailable('OS source changed during index construction')
        metadata=_index_metadata(temporary,area,identity,layers,total)
        temporary.replace(database)
        _atomic(manifest,json.dumps(metadata,separators=(',',':')).encode())
        stats.update(indexBuilt=True,indexBuildSeconds=time.monotonic()-started,indexBytes=metadata['indexBytes'])
        return metadata
    finally:
        if connection is not None:connection.close()
        if created and temporary.exists():temporary.unlink()  # Only this invocation's unpublished temporary.


def _validate_index(source,area,identity,database,manifest,stats):
    # A self-declared file checksum is not sufficient persistent trust. Verify
    # every retained raw record against the independently verified source ZIP,
    # then prove RTree coverage and structural integrity. This occurs ONCE per
    # new process/file identity; warm queries reuse the guarded validation.
    if manifest.stat().st_size>65536:raise Unavailable('OS index manifest budget')
    metadata=json.loads(manifest.read_text())
    if metadata.get('schema')!=1 or metadata.get('recordEncoding')!='zlib1-exact-source-bytes' or metadata.get('recipe')!=INDEX_RECIPE or metadata.get('area')!=area or metadata.get('archiveSHA256')!=identity['sha256'] or metadata.get('archiveBytes')!=identity['token'][2] or metadata.get('projectionGridSHA256')!=GRID_SHA:raise Unavailable('Stale OS query index identity')
    if not 0<metadata.get('indexBytes',0)<=MAX_INDEX_BYTES or database.stat().st_size!=metadata['indexBytes'] or _verified_identity(database)[0]['sha256']!=metadata.get('indexSHA256'):raise Unavailable('Corrupt OS query index payload')
    before=_file_token(database);layers=[];total=0
    with _index_read(database) as connection:
        if connection.execute('PRAGMA quick_check').fetchone()[0]!='ok' or connection.execute("SELECT rtreecheck('spatial')").fetchone()[0]!='ok':raise Unavailable('Corrupt OS query index structure')
        rows=iter(connection.execute('SELECT id,layer,ordinal,west,south,east,north,shape,attrs FROM records ORDER BY id'))
        for expected in _source_records(source,area,layers,stats):
            actual=next(rows,None)
            if actual is not None:actual=actual[:7]+(_inflate_record(actual[7],MAX_RECORD_BYTES),_inflate_record(actual[8],4096))
            if actual!=expected:raise Unavailable('OS index record differs from verified original source')
            total+=1
        if next(rows,None) is not None or total!=metadata.get('records') or layers!=metadata.get('layers'):raise Unavailable('OS index source/header/order/count mismatch')
        # SQLite documents outward float32 rounding for overlap queries. Check
        # that every original double rectangle is conservatively represented.
        bad=connection.execute('SELECT count(*) FROM records r LEFT JOIN spatial s ON s.id=r.id WHERE s.id IS NULL OR NOT(s.west<=r.west AND s.east>=r.east AND s.south<=r.south AND s.north>=r.north)').fetchone()[0]
        if bad or connection.execute('SELECT count(*) FROM spatial').fetchone()[0]!=total:raise Unavailable('OS spatial index does not conservatively cover every source record')
    if _file_token(database)!=before or _file_token(source)!=identity['token']:raise Unavailable('OS source/index changed during validation')
    return metadata


def query_archive(path,area,bng_window,index_root=None,stats=None,expected_source_sha=None):
    """Exact original selection over a validated source-order candidate index.

    Standalone callers without an explicitly owned derived-index root retain
    the original streaming path; no index is written beside their input ZIP.
    """
    if index_root is None:return _query_archive_stream(path,area,bng_window)
    stats={} if stats is None else stats;started=time.monotonic()
    source=_owned(path,Path(path).parent);identity,archive_memo=_verified_identity(source)
    if expected_source_sha is not None and identity['sha256']!=expected_source_sha:raise Unavailable('OS archive changed after official source receipt')
    stats['queryArchiveVerifiedMemo']=archive_memo
    try:
        root=Path(index_root);_owned(root,root);root.mkdir(parents=True,exist_ok=True);_owned(root,root)
        key=hashlib.sha256((INDEX_RECIPE+'|'+identity['sha256']+'|'+area+'|'+GRID_SHA).encode()).hexdigest();database=_owned(root/(key+'.sqlite'),root);manifest=_owned(root/(key+'.json'),root);lock=_owned(root/(key+'.lock'),root)
        with _index_lock(lock):
            token=(_file_token(database),_file_token(manifest)) if database.exists() and manifest.exists() else None
            memo=_verified_indexes.get(str(database))
            if memo is not None and memo['source']==identity['token'] and memo['files']==token:
                metadata=memo['metadata'];stats['indexProcessMemo']=True;_verified_indexes.move_to_end(str(database))
            else:
                stats['indexProcessMemo']=False;verification_started=time.monotonic()
                if token is not None:
                    try:metadata=_validate_index(source,area,identity,database,manifest,stats);stats['persistentIndexReused']=True
                    except (Unavailable,OSError,ValueError,zlib.error,sqlite3.DatabaseError):
                        for p in (database,manifest):
                            if p.exists():p.rename(p.with_name(p.name+'.invalid-'+str(time.time_ns())))
                        metadata=_build_index(source,area,identity,database,manifest,root,stats)
                else:
                    for p in (database,manifest):
                        if p.exists():p.rename(p.with_name(p.name+'.incomplete-'+str(time.time_ns())))
                    metadata=_build_index(source,area,identity,database,manifest,root,stats)
                # Newly built records came directly from the original iterator;
                # ensure the same conservative RTree relationship before reuse.
                with _index_read(database) as check:
                    bad=check.execute('SELECT count(*) FROM records r LEFT JOIN spatial s ON s.id=r.id WHERE s.id IS NULL OR NOT(s.west<=r.west AND s.east>=r.east AND s.south<=r.south AND s.north>=r.north)').fetchone()[0]
                    if bad:raise Unavailable('OS source bounds cannot be conservatively indexed')
                token=(_file_token(database),_file_token(manifest));_verified_indexes[str(database)]=dict(source=identity['token'],files=token,metadata=metadata)
                _verified_indexes.move_to_end(str(database))
                while len(_verified_indexes)>4:_verified_indexes.popitem(last=False)
                stats['indexValidationSeconds']=time.monotonic()-verification_started
        selected=[];seen=set();points=0;query_started=time.monotonic();west,south,east,north=bng_window.bounds
        with _index_read(database) as connection:
            cursor=connection.execute('SELECT r.id,r.layer FROM spatial s JOIN records r ON r.id=s.id WHERE s.west<=? AND s.east>=? AND s.south<=? AND s.north>=? ORDER BY r.id',(east,west,north,south))
            for record_id,layer in cursor:
                record,attributes=connection.execute('SELECT shape,attrs FROM records WHERE id=?',(record_id,)).fetchone()
                stats['candidateRecords']=stats.get('candidateRecords',0)+1
                record=_inflate_record(record,MAX_RECORD_BYTES);attributes=_inflate_record(attributes,4096)
                bounds=struct.unpack_from('<dddd',record,4)
                if not box(*bounds).intersects(bng_window):continue  # Literal original double predicate.
                fields=metadata['layers'][layer]['fields'];values={name:attributes[at:at+size].decode('cp1252').strip() for name,at,size in fields};identity_value=values.get('ID','')
                if not re.fullmatch('[A-Za-z0-9-]{1,60}',identity_value):raise Unavailable('Missing OS source building identity')
                stats['selectedRecordsDecoded']=stats.get('selectedRecordsDecoded',0)+1
                for part,polygon in enumerate(_polygon(record)):
                    if not polygon.intersects(bng_window):continue
                    source_key=f'{identity_value}/{part}'
                    if source_key in seen:raise Unavailable('Duplicate OS building source key')
                    seen.add(source_key);points+=len(polygon.exterior.coords)+sum(len(r.coords) for r in polygon.interiors)
                    if len(selected)>=MAX_SELECTED_BUILDINGS or points>MAX_SELECTED_POINTS:raise Unavailable('Complete OS selected window exceeds building/point budget; retain OSM')
                    selected.append(dict(id=identity_value,part=part,important=layer==1,polygon=polygon,attributes=values))
        if (_file_token(database),_file_token(manifest))!=token or _file_token(source)!=identity['token']:raise Unavailable('OS source/index changed during query')
        stats.update(indexCandidateQuerySeconds=time.monotonic()-query_started,indexTotalSeconds=time.monotonic()-started,selectedBuildingParts=len(selected))
        return selected
    except (OSError,ValueError,zlib.error,sqlite3.DatabaseError) as error:
        stats.update(indexFallback=True,indexFailure=str(error),indexTotalSeconds=time.monotonic()-started)
        # Infrastructure corruption/unavailability cannot remove source features.
        # The preserved original reader remains authoritative and may itself
        # reject malformed source data exactly as before.
        if _file_token(source)!=identity['token']:raise Unavailable('OS archive changed before original-query fallback')
        fallback=_query_archive_stream(path,area,bng_window)
        if _file_token(source)!=identity['token']:raise Unavailable('OS archive changed during original-query fallback')
        return fallback


def _transforms(frame):
    world=frame.world_projection;origin=frame.world_origin
    if not frame.world_crs and frame.epsg==27700:
        return (lambda x,y:(x+origin[0],y+origin[1])),(lambda x,y:(x-origin[0],y-origin[1])),dict(kind='identity OSGB36 BNG metres',accuracyMetres=0,verticalTransformation=False)
    # No global PROJ data-path/network changes: road and terrain transforms remain
    # exactly as before. A missing best grid is explicit OSM fallback, not a
    # silent lower-accuracy Helmert/ballpark alignment.
    grid=Path(__file__).parent/'OSData'/GRID_NAME
    if not grid.is_file() or grid.is_symlink() or _sha(grid)!=GRID_SHA:raise Unavailable('Pinned OSTN15 grid unavailable or changed; OSM retained')
    outward=Transformer.from_pipeline('+proj=pipeline +step +inv +proj=tmerc +lat_0=49 +lon_0=-2 +k=0.9996012717 +x_0=400000 +y_0=-100000 +ellps=airy +step +proj=hgridshift +grids="'+str(grid)+'" +step +proj=unitconvert +xy_in=rad +xy_out=deg')
    etrs_to_wgs=Transformer.from_crs(4258,4326,always_xy=True,allow_ballpark=False)
    wgs_to_etrs=Transformer.from_crs(4326,4258,always_xy=True,allow_ballpark=False)
    to_geo=Transformer.from_crs(world,4326,always_xy=True);from_geo=Transformer.from_crs(4326,world,always_xy=True)
    def to_bng(x,y):
        lon,lat=to_geo.transform(x+origin[0],y+origin[1]);lon,lat=wgs_to_etrs.transform(lon,lat);return outward.transform(lon,lat,direction='INVERSE',errcheck=True)
    def to_world(x,y):
        lon,lat=outward.transform(x,y,errcheck=True);lon,lat=etrs_to_wgs.transform(lon,lat);xx,yy=from_geo.transform(lon,lat);return xx-origin[0],yy-origin[1]
    return to_bng,to_world,dict(kind='Explicit OS OSTN15 horizontal pipeline',gridSha256=GRID_SHA,targetReference='ETRS89',gameGeographicReference='WGS84 ensemble',ensembleOperationAccuracyMetres=etrs_to_wgs.accuracy,verticalTransformation=False)

def _osm_polygon(element):
    if element.get('type')=='relation' and element.get('tags',{}).get('building'):
        try:
            import osm_areas
            parts=[_osm_polygon(part) for part in osm_areas.expanded([element]) if part.get('type')=='way']
            if not parts or any(part is None for part in parts):return None
            merged=unary_union(parts)
            return merged if merged.is_valid and merged.area>0 else None
        except (ValueError,KeyError,TypeError):return None
    geometry=element.get('geometry') or []
    if len(geometry)<4 or any(p is None for p in geometry):return None
    try:
        p=Polygon([(q['lon'],q['lat']) for q in geometry], [[(q['lon'],q['lat']) for q in ring] for ring in element.get('_holes',[])])
        return p if p.is_valid and p.area>0 else None
    except (ValueError,KeyError,TypeError):return None

@lru_cache(maxsize=1)
def _gb_coverage():
    # Already-bundled country supply has invalid coastal components. Normalize
    # ONLY this administrative mask, never a building/road source polygon, and
    # take a conservative inward margin. Coastal uncertainty stays on OSM.
    path=Path(__file__).parent/'Sources/uk-countries-2024.geojson'
    if not path.is_file() or _sha(path)!=COVERAGE_SHA:raise Unavailable('Pinned GB coverage boundary unavailable or changed')
    data=json.loads(path.read_text());parts=[];countries=set()
    if data.get('crs',{}).get('properties',{}).get('name')!='EPSG:4326':raise Unavailable('Unsupported country coverage CRS')
    for feature in data['features']:
        country=feature['properties'].get('CTRY24NM')
        if country not in ('England','Scotland','Wales'):continue
        countries.add(country);pending=[make_valid(shape(feature['geometry']))]
        while pending:
            part=pending.pop()
            if part.geom_type=='Polygon':parts.append(part)
            elif hasattr(part,'geoms'):pending.extend(part.geoms)
    if countries!={'England','Scotland','Wales'}:raise Unavailable('GB coverage country set incomplete')
    merc=Transformer.from_crs(4326,3857,always_xy=True);geo=Transformer.from_crs(3857,4326,always_xy=True)
    # 300 projected metres is roughly 140-200 ground metres in GB: deliberately
    # conservative, not an asserted surveyed coastline or a building clipping.
    inland=shape_transform(merc.transform,unary_union(parts)).buffer(-300)
    return shape_transform(geo.transform,inland)

@lru_cache(maxsize=1)
def _prepared_gb_coverage():
    # GEOS acceleration of the identical immutable mask; no buffer/simplify,
    # geometry repair, coordinate or boundary predicate change.
    return prep(_gb_coverage())

def prefer(combined,frame,world_bounds,cache,event,metadata=None,archive_resolver=None,transforms=None):
    """Return detached building-source input and source receipts; never mutate input.

    Injected metadata/archive/transform seams support offline real-source tests.
    Normal runtime uses only official public OS metadata and owned Raw cache.
    """
    receipts=[];fallback=[];timing_started=time.monotonic();timings=dict(recipe=INDEX_RECIPE,queryArchives=[])
    def emit(name,**kw):
        if event:event(name,**kw)
    def failed(reason,details=None):
        emit('os-building-preference-timing',**dict(timings,totalSeconds=time.monotonic()-timing_started,outcome='fallback'));result=dict(combined);result['osOpenMapBuildingSource']=dict(recipe=RECIPE,status='fallback',reason=reason,details=details or [],retryAfterSeconds=300);emit('building-source-fallback',provider='OpenStreetMap',reason=reason,details=details or []);return result,receipts
    if frame.country_code not in ('','GB') or not (frame.country_code=='GB' or frame.epsg==27700 or frame.provider in ('britain','welsh','england')):
        emit('building-source-fallback',reason='Outside GB source frame',provider='OpenStreetMap');return combined,receipts
    root=Path(cache)/'OSOpenMapLocal';root.mkdir(parents=True,exist_ok=True);_owned(root,root)
    try:
        to_bng,to_world,projection=transforms or _transforms(frame)
        gb_coverage=_gb_coverage();gb_predicate=_prepared_gb_coverage()
        if not gb_predicate.intersects(box(*frame.geographic_bounds(world_bounds))):return failed('Outside verified conservative Great Britain building coverage; OSM retained')
        # Densified projected perimeter avoids four-corner undercoverage.
        a,b,c,d=world_bounds;edge=[]
        for i in range(33):
            t=i/32;edge.extend([(a+(c-a)*t,b),(a+(c-a)*t,d),(a,b+(d-b)*t),(c,b+(d-b)*t)])
        bng_points=[to_bng(x,y) for x,y in edge]
        query=box(min(p[0] for p in bng_points),min(p[1] for p in bng_points),max(p[0] for p in bng_points),max(p[1] for p in bng_points))
        if metadata is None:
            product=_json_cache(root,'product.json',PRODUCT);downloads=_json_cache(root,'downloads.json',PRODUCT+'/downloads')
        else:product,downloads=metadata
        release=product.get('version','')
        if not re.fullmatch(r'20\d\d-(0[1-9]|1[0-2])',release):raise Unavailable('Invalid OS product release')
        wanted={square_for(x,y) for x,y in bng_points};
        if len(wanted)>MAX_SQUARES:raise Unavailable('OS source square/window budget exceeded')
        rows=[r for r in downloads if r.get('area') in wanted and r.get('format')=='ESRI® Shapefile'];by_area={}
        for row in rows:
            if row['area'] in by_area:raise Unavailable('Ambiguous official OS square/version metadata')
            by_area[row['area']]=row
        records=[];coverage=[];archive_started=time.monotonic()
        # Derived records are separate from Raw/OSOpenMapLocal source archives.
        cache_path=Path(cache);index_root=_owned((cache_path.parent if cache_path.name=='Raw' else cache_path)/'OSOpenMapLocalIndex',cache_path.parent if cache_path.name=='Raw' else cache_path)
        for area in sorted(wanted):
            try:
                if area not in by_area:raise Unavailable('OS product has no coverage for this square')
                path,receipt=(archive_resolver(root,by_area[area],release) if archive_resolver else _archive(root,by_area[area],release,timings))
                query_stats=dict(area=area);selected=query_archive(path,area,query,index_root,query_stats,receipt.get('sha256'));timings['queryArchives'].append(query_stats)
                for r in selected:r['area']=area
                records.extend(selected);receipts.append(receipt)
                points=[p for p in bng_points if square_for(*p)==area]
                # Grid square bounds, not source feature extents, define successful
                # geographic coverage. A fully verified zero-result window is valid.
                sample=points[0];x=math.floor(sample[0]/100000)*100000;y=math.floor(sample[1]/100000)*100000
                coverage.append(box(x,y,x+100000,y+100000))
            except Exception as error:fallback.append(dict(area=area,reason=str(error)))
        if not coverage:
            return failed('No usable OS source square',fallback)
        timings['archiveAndQuerySeconds']=time.monotonic()-archive_started
        cover=unary_union(coverage);to_geo=Transformer.from_crs(frame.world_projection,4326,always_xy=True);origin=frame.world_origin
        geo_world=Transformer.from_crs(4326,frame.world_projection,always_xy=True)
        def geographic_to_bng(lon,lat):
            x,y=geo_world.transform(lon,lat);return to_bng(x-origin[0],y-origin[1])
        osm_candidates=[];osm_by_object={};osm_started=time.monotonic()
        for source in combined.get('elements',[]):
            if not source.get('private') and not source.get('tags',{}).get('earthunscripted:private') and source.get('tags',{}).get('building') and isinstance(source.get('id'),int):
                polygon=_osm_polygon(source)
                projected=shape_transform(geographic_to_bng,polygon) if polygon is not None else None
                osm_by_object[id(source)]=(polygon,projected)
                if polygon is not None:osm_candidates.append((source,projected))
        osm_shapes=[q[1] for q in osm_candidates];osm_tree=STRtree(osm_shapes) if osm_shapes else None
        timings['osmProjectionSeconds']=time.monotonic()-osm_started;timings['osmProjectedCandidates']=len(osm_candidates)
        os_elements=[];identities={};selection_started=time.monotonic()
        for record in records:
            polygon=shape_transform(to_world,record['polygon']);coords=list(polygon.exterior.coords)
            if not polygon.is_valid:raise Unavailable('Projected OS footprint invalid; retain OSM')
            identity=f"os-openmap-local/{release}/{record['id']}/{record['part']}";digest=hashlib.sha256(record['polygon'].wkb).hexdigest()
            if identity in identities:
                if identities[identity]!=digest:raise Unavailable('Conflicting repeated OS source footprint')
                continue
            identities[identity]=digest
            geometry=[dict(zip(('lon','lat'),to_geo.transform(x+origin[0],y+origin[1]))) for x,y in coords]
            holes=[[dict(zip(('lon','lat'),to_geo.transform(x+origin[0],y+origin[1]))) for x,y in ring.coords] for ring in polygon.interiors]
            if not gb_predicate.covers(Polygon([(q['lon'],q['lat']) for q in geometry], [[(q['lon'],q['lat']) for q in ring] for ring in holes])):continue
            # Generalised OS geometry has no observed building height/type. Existing
            # geometry extraction supplies its explicit generic height assumption;
            # no nearest-house/OEM/type inference is manufactured here.
            tags={'building':'important_building' if record['important'] else 'building','source':'OS OpenMap Local','source:version':release,'source:attribution':ATTRIBUTION.format(year=release[:4])}
            matches=[]
            if osm_tree is not None:
                for index in osm_tree.query(record['polygon']):
                    item,shape=osm_candidates[int(index)]
                    if shape.intersects(record['polygon']) and shape.intersection(record['polygon']).area/shape.union(record['polygon']).area>=.80:matches.append(item)
            if len(matches)==1:
                # Attribute enrichment only for one strongly matching footprint; no nearest-house guess.
                source=matches[0];tags.update({k:v for k,v in source.get('tags',{}).items() if k in ('height','building:levels','roof:shape','roof:height','min_height')});tags['source:attributes']='OpenStreetMap/'+str(source.get('type'))+'/'+str(source.get('id'))
                if not record['important']:tags['building']=source['tags'].get('building','building')
            os_elements.append(dict(type='way',id=identity,geometry=geometry,_holes=holes,tags=tags))
        timings['osProjectionEnrichmentSeconds']=time.monotonic()-selection_started
        kept=[];removed=0;removal_started=time.monotonic()
        for element in combined.get('elements',[]):
            tags=element.get('tags',{});eligible=not element.get('private') and not tags.get('earthunscripted:private') and tags.get('building') and isinstance(element.get('id'),int) and element.get('type') in ('way','relation') and not any(tags.get(k) for k in ('highway','railway','waterway'))
            polygon,projected=osm_by_object.get(id(element),(None,None)) if eligible else (None,None)
            if polygon is not None:
                # Whole source footprint replacement only. Crossing an unavailable
                # square, unknown geometry or private/synthetic ID keeps OSM intact.
                if cover.covers(projected) and gb_predicate.covers(polygon):removed+=1;continue
            kept.append(element)
        result=dict(combined);result['elements']=kept+os_elements
        result['osOpenMapBuildingSource']=dict(recipe=RECIPE,status='os-covered-empty' if not os_elements else 'os-selected',release=release,coverageSquares=[r['area'] for r in receipts],fallback=fallback,osmRemoved=removed,osWholeParts=len(os_elements),projection=projection,coverageBoundarySHA256=COVERAGE_SHA,coastalFallback='300m inward WebMercator margin on normalized GB-only country mask; roughly140-200m ground; NI/Republic/sea excluded',scope='Building footprints only; roads/terrain/private records retained; unsupported/unavailable squares retain OSM')
        timings['osmReplacementSeconds']=time.monotonic()-removal_started
        emit('os-building-preference-timing',**dict(timings,totalSeconds=time.monotonic()-timing_started,outcome=result['osOpenMapBuildingSource']['status']))
        emit('building-source-selected',provider='OS OpenMap Local',**result['osOpenMapBuildingSource']);return result,receipts
    except Exception as error:
        return failed(str(error))


def retry_due(manifest,now=None):
    status=manifest.get('osOpenMapBuildingSource')
    if not status:return False
    age=(time.time() if now is None else now)-manifest.get('createdUTC',0)
    return age>=(300 if status.get('status')=='fallback' or status.get('fallback') else METADATA_TTL)
