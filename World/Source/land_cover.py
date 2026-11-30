"""Optional, categorical ground appearance; never an elevation or road source.

NASA GIBS' 2024 MODIS IGBP browse palette is decoded exactly, including its
transparent nodata. Native product resolution is 500 m; reprojection does not
make it finer. Barren includes soil, sand and rock: its tan material is an
approximation, not proof of sand grain or measured tyre grip. Class15 combines
permanent snow and ice, independently of the current weather.
"""
from pathlib import Path
import hashlib
import io
import json
import threading
import urllib.parse
import numpy as np
from PIL import Image
from pyproj import Transformer

RECIPE='gibs-igbp-2024-nearest-v1'
YEAR='2024-01-01'
LAYER='MODIS_Combined_L3_IGBP_Land_Cover_Type_Annual'
ENDPOINT='https://gibs.earthdata.nasa.gov/wms/epsg4326/best/wms.cgi'
ATTRIBUTION="NASA MODIS Terra+Aqua / NASA Global Imagery Browse Services (GIBS), ESDIS; annual IGBP2024, approximate500m land cover"
PALETTE={(33,138,33):1,(49,204,49):2,(152,204,49):3,(150,250,150):4,
 (141,186,141):5,(186,141,141):6,(245,222,179):7,(218,235,157):8,
 (255,213,0):9,(240,185,103):10,(71,131,181):11,(250,239,115):12,
 (255,0,0):13,(153,147,86):14,(255,255,255):15,(191,191,189):16,
 (134,202,227):17,(100,100,100):255}

def decode(data):
    if len(data)>2*1024*1024:raise ValueError('Land-cover image exceeds budget')
    with Image.open(io.BytesIO(data)) as image:
        if image.format!='PNG' or image.size!=(128,128):raise ValueError('Unexpected land-cover raster')
        rgba=np.asarray(image.convert('RGBA'))
    result=np.full((128,128),255,dtype=np.uint8)
    valid=rgba[:,:,3]==255
    for colour in np.unique(rgba[valid,:3],axis=0):
        key=tuple(map(int,colour))
        if key not in PALETTE:raise ValueError('Unknown land-cover palette; refusing guessed classes')
        result[valid & np.all(rgba[:,:,:3]==colour,axis=2)]=PALETTE[key]
    # Partially transparent/transparent pixels remain explicitly unknown.
    return result

def sample_classes(codes,bounds,longitude,latitude):
    west,south,east,north=bounds
    lon=np.asarray(longitude);lat=np.asarray(latitude)
    valid=(lon>=west)&(lon<=east)&(lat>=south)&(lat<=north)
    x=np.clip(np.floor((lon-west)/(east-west)*128).astype(int),0,127)
    y=np.clip(np.floor((north-lat)/(north-south)*128).astype(int),0,127)
    return np.where(valid,codes[y,x],255).astype(np.uint8)

class LandCover:
    def __init__(self,cache,event,frame):
        self.root=Path(cache)/'LandCover'/frame.identifier;self.root.mkdir(parents=True,exist_ok=True)
        self.frame=frame;self.event=event;self.lock=threading.Lock()
        self.transform=Transformer.from_crs(frame.world_projection,4326,always_xy=True)

    def prepare(self,request):
        from area_pipeline import fetch
        with self.lock:
            cx=round(float(request['x'])/8192)*8192;cz=round(float(request['z'])/8192)*8192
            axis=np.arange(-16384,16384+1,512,dtype=float);gx,gz=np.meshgrid(axis+cx,axis+cz)
            ox,oz=self.frame.world_origin;lon,lat=self.transform.transform(gx+ox,gz+oz)
            bounds=[float(lon.min())-.00001,float(lat.min())-.00001,float(lon.max())+.00001,float(lat.max())+.00001]
            if not np.all(np.isfinite(bounds)) or bounds[2]-bounds[0]>180 or bounds[1]<-90 or bounds[3]>90:raise ValueError('Unsupported land-cover geographic window')
            params=dict(SERVICE='WMS',VERSION='1.1.1',REQUEST='GetMap',LAYERS=LAYER,STYLES='default',SRS='EPSG:4326',BBOX=','.join(f'{x:.10f}'for x in bounds),WIDTH=128,HEIGHT=128,FORMAT='image/png',TRANSPARENT='TRUE',TIME=YEAR)
            url=ENDPOINT+'?'+urllib.parse.urlencode(params)
            # Query identity includes geographic bounds, year, palette and dimensions.
            key=hashlib.sha256((RECIPE+'|'+url).encode()).hexdigest()
            path=self.root/(key+'.png')
            fetch(path,url,self.event,max_bytes=2*1024*1024,download_timeout=8)
            data=path.read_bytes();codes=decode(data);values=sample_classes(codes,bounds,lon,lat)
            receipt=json.loads(path.with_suffix(path.suffix+'.receipt.json').read_text())
            if receipt['url']!=url or receipt['sha256']!=hashlib.sha256(data).hexdigest():raise ValueError('Land-cover source identity mismatch')
            result=dict(recipe=RECIPE,minX=float(gx[0,0]),minZ=float(gz[0,0]),step=512,nx=65,nz=65,values=values.ravel().tolist(),unknownClass=255,
                year=YEAR,layer=LAYER,sourceURL=url,sourceSHA256=receipt['sha256'],fetchedUTC=receipt['fetchedUTC'],geographicBounds=bounds,horizontalCRS='EPSG:4326',worldCRS=str(self.frame.world_projection),horizontalUnits='local metres; source degrees',nativeResolutionMetres=500,
                attribution=ATTRIBUTION,quality='Categorical browse appearance only; nearest class, explicit nodata; barren does not distinguish sand/soil/rock; permanent snow/ice not current snow depth. No elevation, vertical datum, collider or tyre coefficient replacement.')
            self.event('land-cover-ready',recipe=RECIPE,sourceSHA256=receipt['sha256'],classes=np.unique(values).tolist(),unknownSamples=int(np.sum(values==255)))
            return result
