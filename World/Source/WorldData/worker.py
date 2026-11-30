"""Add provenance to the existing terrain pipeline without changing geometry.

The selected provider binding is used by session_config. Finished-source metadata
is observed into a separate bounded cache; old prepared JSON/numeric identities
remain valid. No new external service is requested by this observer.
"""
import time
from .catalogue import Catalogue
from .cache import Store
from . import adapters
from .model import QUALITIES

def install(pipeline_module):
    original=pipeline_module.Pipeline._prepare_locked
    if getattr(original,'world_data_observer',False):return
    def prepare(self,tile):
        result=original(self,tile);_,manifest,_=result
        if not hasattr(self,'world_data_store'):self.world_data_store=Store(self.cache/'WorldDataReceipts',16*1024*1024)
        for source in manifest.get('sourceReceipts',[]):
            name=source.get('file','');path=self.raw/name
            if path.parent!=self.raw or path.suffix.lower() not in ('.tif','.tiff') or not path.exists():continue
            coarse=name.startswith('00-coarse-')
            provider=source.get('provider') or ('terrain.global' if coarse else 'terrain.ch' if self.frame.provider in ('switzerland','swiss-or-coarse') else __import__('WorldData.public_terrain',fromlist=['BINDINGS']).BINDINGS.get(self.frame.provider,('terrain.gb',))[0])
            source_quality=source.get('quality')
            # A source-dependent mosaic is not upgraded to measured merely
            # because it is a non-coarse TIFF. Retain the original label too;
            # the canonical contract deliberately has a smaller vocabulary.
            if isinstance(source_quality,str) and source_quality in QUALITIES:quality=source_quality
            elif coarse:quality='estimated'
            elif source_quality is not None or provider=='terrain.us.3dep':quality='unknown'
            else:quality='measured' # Existing explicit national survey bindings.
            role=source.get('role') or ('surface' if '-dsm' in name and not coarse else 'ground')
            key=self.world_data_store.key(provider,source.get('sha256',''),'native-raster@2','explicit-native-datum-v1',source.get('sha256',''))
            if self.world_data_store.get(key,time.time()) is not None:continue
            try:
                data=adapters.raster(path,role=role,provider=provider,received=time.time(),quality=quality,declared_units='m',vertical_datum=source.get('verticalDatum',self.frame.vertical_datum),
                    attribution=next((p['attribution'] for p in Catalogue().providers if p['id']==provider),provider))
                data.update(sourceHash=source.get('sha256',''),datasetVersion=source.get('sha256','unknown'))
                if source_quality is not None:
                    data['sourceQuality']=source_quality
                    for record in data['records']:record['sourceQuality']=source_quality
                if source.get('resolutionNote'):data['sourceResolutionNote']=source['resolutionNote']
                self.world_data_store.put(key,data)
                self.event('world-data-normalised',provider=provider,family=data['family'],quality=quality,role=role,sourceHash=source.get('sha256',''))
            except Exception as error:
                # Metadata failure cannot discard a previously validated world.
                self.event('world-data-metadata-unavailable',provider=provider,errorType=type(error).__name__)
        return result
    prepare.world_data_observer=True;pipeline_module.Pipeline._prepare_locked=prepare
