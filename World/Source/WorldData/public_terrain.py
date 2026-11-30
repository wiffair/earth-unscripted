"""Account-free numeric height crops. Imagery/relief tiles are never elevation.

Coarse background is followed by valid native survey pixels. Negative coverage
is cached separately; outages trigger a bounded provider cooldown, not a loop.
Only these versioned bindings affect the numeric generator identity.
"""
import hashlib,json,math,time
from urllib.parse import urlencode
from pathlib import Path
import numpy as np
import rasterio

BINDINGS={'nl-ahn-v1':('terrain.nl.ahn',28992,.5,('dtm','dsm'),'NAP'),
          'ca-hrdem-v1':('terrain.ca.hrdem',3979,1.,('dtm','dsm'),'Native HRDEM source datum; no vertical conversion'),
          'us-3dep-v1':('terrain.us.3dep',3857,1.,('dtm',),'NAVD88 / source-specific; no vertical conversion'),
          'au-nsw-stereo5m-v1':('terrain.au.nsw.stereo5m',3857,5.,('dtm',),'Orthometric metres per NSW service; specific height datum unverified; no vertical conversion')}
EXPORT_SERVICES={
    'us-3dep-v1':'https://elevation.nationalmap.gov/arcgis/rest/services/3DEPElevation/ImageServer',
    'au-nsw-stereo5m-v1':'https://maps.six.nsw.gov.au/arcgis/rest/services/public/NSW_5M_Elevation/ImageServer',
}
NSW_RESOLUTION_NOTE=('5m projected grid from stereo photogrammetry, NOT LiDAR or measured road-deck elevation. '
    'Product documentation permits interpolated/filled source gaps; capture epoch unverified. '
    'No measured DSM channel is provided. Coarse fallback has separate provenance and unverified vertical alignment.')
_COOLDOWN={}

def requests(binding,x,y,size=1000):
    provider,epsg,res,kinds,datum=BINDINGS[binding]
    for kind in kinds:
        if binding.startswith('nl-'):
            args=[('service','WCS'),('version','2.0.1'),('request','GetCoverage'),('coverageId',kind+'_05m'),('format','image/tiff'),('subset',f'x({x},{x+size})'),('subset',f'y({y},{y+size})')]
            url='https://service.pdok.nl/rws/actueel-hoogtebestand-nederland/wcs/v1_0?'+urlencode(args)
        elif binding.startswith('ca-'):
            args=dict(service='WCS',version='1.1.1',request='GetCoverage',identifier=kind,format='image/geotiff',boundingbox=f'{x},{y},{x+size},{y+size},urn:ogc:def:crs:EPSG::3979',GridBaseCRS='urn:ogc:def:crs:EPSG::3979',GridOffsets='1,-1')
            url='https://datacube.services.geo.ca/ows/elevation?'+urlencode(args)
        else:
            pixels=int(round(size/res))
            if pixels<1 or not math.isclose(pixels*res,size,abs_tol=1e-6):raise ValueError('Crop size must contain whole provider pixels')
            args=dict(f='image',bbox=f'{x},{y},{x+size},{y+size}',bboxSR=epsg,imageSR=epsg,size=f'{pixels},{pixels}',format='tiff',pixelType='F32',noData=-999999,interpolation='RSP_NearestNeighbor')
            url=EXPORT_SERVICES[binding]+'/exportImage?'+urlencode(args)
        yield kind,url

def inspect(path,epsg,bounds=None,resolution=None):
    with rasterio.open(path) as raster:
        if raster.count!=1 or raster.crs is None or raster.crs.to_epsg()!=epsg or raster.width*raster.height>5000000 or raster.dtypes[0] not in ('float32','float64','int16','int32'):
            raise ValueError('Not a bounded single-band numeric elevation crop')
        if bounds is not None and (not np.allclose(tuple(raster.bounds),bounds,rtol=0,atol=1e-6)
                or raster.transform.b!=0 or raster.transform.d!=0 or raster.transform.a<=0 or raster.transform.e>=0):
            raise ValueError('Numeric crop does not match requested native cell')
        if resolution is not None and not np.allclose(raster.res,(resolution,resolution),rtol=0,atol=1e-6):
            raise ValueError('Numeric crop does not match requested grid spacing')
        values=raster.read(1,masked=True).astype("float32");valid=np.asarray(~np.ma.getmaskarray(values))&np.isfinite(values.filled(np.nan))
        valid &= (values.filled(-999999)>-500)&(values.filled(999999)<9000)
        if not valid.any():return None
        return dict(gridSpacingMetres=[abs(raster.res[0]),abs(raster.res[1])],validPixels=int(valid.sum()),pixels=int(values.size))

def acquire(bounds,frame,raw,fetch,event):
    import coarse_provider
    jobs,receipts=coarse_provider.acquire(bounds,frame,raw,event)
    binding=frame.provider;provider,epsg,res,kinds,datum=BINDINGS[binding]
    if frame.epsg!=epsg:raise ValueError('Provider native frame mismatch')
    west,south,east,north=frame.source_bounds(bounds)
    # Projection guards alone do not cover the raster interpolation kernel.
    # Retain a native pixel on every side, independent of provider resolution.
    west-=res;south-=res;east+=res;north+=res
    cells=[(x,y) for x in range(math.floor(west/1000)*1000,math.ceil(east/1000)*1000,1000) for y in range(math.floor(south/1000)*1000,math.ceil(north/1000)*1000,1000)]
    if len(cells)>64:raise ValueError('Survey crop count exceeds bound')

    def accepted(path,url,kind,receipt,metadata):
        receipt=dict(receipt,provider=provider,role='ground' if kind=='dtm' else 'surface',verticalDatum=datum,quality='measured',**metadata)
        if provider=='terrain.us.3dep':
            receipt['quality']='source-dependent'
            receipt['resolutionNote']='1m output grid; source survey resolution varies. Not a guaranteed 1m LiDAR survey.'
        elif binding=='au-nsw-stereo5m-v1':
            # fetch() returns public transfer evidence; its committed sidecar
            # owns the original acquisition time. Cache access is not extraction.
            fetched=receipt.get('fetchedUTC')
            if fetched is None:
                committed=json.loads(path.with_suffix('.tif.receipt.json').read_text())
                if committed.get('url')!=url or committed.get('sha256')!=receipt.get('sha256'):
                    raise ValueError('NSW extraction receipt does not match raster')
                fetched=committed.get('fetchedUTC')
            if not isinstance(fetched,(int,float)) or not math.isfinite(fetched) or not 0<fetched<=time.time()+300:
                raise ValueError('NSW extraction time is unverified')
            extraction=time.strftime('%Y-%m-%d',time.gmtime(fetched))
            receipt['fetchedUTC']=fetched
            receipt.update(quality='published',acquisitionMethod='stereo photogrammetry',resolutionNote=NSW_RESOLUTION_NOTE,
                datasetVersion='NSW_5M_Elevation; service copyright DFSI2019; capture epoch unverified',
                licence='CC-BY-3.0-AU',attribution='© Spatial Services '+extraction,
                extractionDateUTC=extraction,verticalAlignment='Unverified against approximate fallback; no datum offset applied')
        receipts.append(receipt);jobs.append((path,url))
        event('survey-numeric-validated',provider=provider,role=kind,verticalDatum=datum,**metadata)

    # A failure/cooldown affects remote misses only. Collect every verified
    # requested native cell first, including cells ordered after a failed miss.
    # Exact versioned request URLs bind cached bytes to cell, CRS and product;
    # inspect checks their native placement before they can replace background.
    pending=[]
    for x,y in cells:
        for kind,url in requests(binding,x,y):
            path=raw/f'{binding}-{x}-{y}-{kind}.tif'
            native=(x,y,x+1000,y+1000)
            try:
                previous=json.loads(path.with_suffix('.tif.receipt.json').read_text())
                if not isinstance(previous,dict):raise ValueError('Invalid native crop receipt')
                if (previous.get('url')!=url or previous.get('requestBodySha256') is not None
                        or path.stat().st_size>32*1024*1024
                        or previous.get('sha256')!=hashlib.sha256(path.read_bytes()).hexdigest()):
                    raise ValueError('Unverified native crop cache')
                metadata=inspect(path,epsg,native,res)
                if metadata is None:raise ValueError('Cached native crop has no usable pixels')
                receipt=dict(previous,file=path.name,bytes=path.stat().st_size,cached=True,seconds=0)
                accepted(path,url,kind,receipt,metadata)
                event('source',**receipts[-1])
            except (OSError,ValueError,TypeError,KeyError):
                pending.append((path,url,kind,x,y,native))
    if pending and _COOLDOWN.get(provider,0)>time.time():
        event('survey-fallback',provider=provider,reason='provider cooldown',quality='estimated');return jobs,receipts
    for path,url,kind,x,y,native in pending:
        negative=path.with_suffix('.no-coverage.json')
        try:
            absence=json.loads(negative.read_text())
            if absence.get('url')==url and 0<=time.time()-absence['checkedUtc']<86400:continue
        except (OSError,ValueError,TypeError,KeyError):pass
        try:
            receipt=fetch(path,url,event,max_bytes=32*1024*1024)
            metadata=inspect(path,epsg,native,res)
            if metadata is None:
                negative.write_text(json.dumps(dict(url=url,checkedUtc=time.time())))
                path.unlink(missing_ok=True);path.with_suffix('.tif.receipt.json').unlink(missing_ok=True)
                event('survey-no-coverage',provider=provider,cell=[x,y],role=kind);continue
            accepted(path,url,kind,receipt,metadata)
        except Exception as error:
            # Invalid XML / colour tiles must never become a trusted raster.
            path.unlink(missing_ok=True);path.with_suffix('.tif.receipt.json').unlink(missing_ok=True)
            _COOLDOWN[provider]=time.time()+300
            event('survey-fallback',provider=provider,reason=type(error).__name__,quality='estimated')
            return jobs,receipts
    return jobs,receipts

def install(pipeline):
    import elevation_provider
    import profile_safety
    previous_fit=profile_safety.road_grades
    if not getattr(previous_fit,'empty_safe',False):
        def road_grades(features,crossings,footprints,deck_depth,fixed_samples=()):
            if not any(f['category'] in ('road','rail') for f in features):
                return dict(curvatureSamples=0,maximumCurvature=0.,maximumCurvatureRatio=0.,nodes=0,constraints=0,junctionMouthSamples=0,tunnelCoverSamples=0,maximumCorrectionMetres=0.)
            return previous_fit(features,crossings,footprints,deck_depth,fixed_samples)
        road_grades.empty_safe=True;profile_safety.road_grades=road_grades
    original=elevation_provider.acquire
    if getattr(original,'public_surveys',False):return
    def dispatch(bounds,frame,raw,fetch,event):
        if frame.provider in BINDINGS:return acquire(bounds,frame,raw,fetch,event)
        return original(bounds,frame,raw,fetch,event)
    dispatch.public_surveys=True;elevation_provider.acquire=dispatch
    previous=pipeline.generator_identity
    def identity(frame=None,*args,**kwargs):
        base=previous(frame,*args,**kwargs)
        if frame is not None and frame.provider in BINDINGS:
            return hashlib.sha256((base+hashlib.sha256(Path(__file__).read_bytes()).hexdigest()).encode()).hexdigest()
        return base
    pipeline.generator_identity=identity
