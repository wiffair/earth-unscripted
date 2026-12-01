"""Reviewed public vehicle restrictions supplement unmeasured road envelopes.

These are source facts, not surveyed ceiling or road-deck elevations. Exact OSM
identities and original geographic geometry bind each fact to its reviewed bore.
No raw tags are changed and no height is propagated to adjacent source ways.
"""
from copy import deepcopy
from datetime import date
from functools import lru_cache
import json
import math
from pathlib import Path
import road_layout


@lru_cache(maxsize=1)
def catalogue():
    data=json.loads(Path(__file__).with_name('clearance-evidence.json').read_text())
    if data.get('schema')!=1:raise ValueError('Unsupported published clearance evidence')
    rows={str(row['wayId']):row for row in data['records']}
    if len(rows)!=len(data['records']):raise ValueError('Duplicate published clearance way')
    return rows


def for_way(way,records=None,today=None):
    record=(catalogue() if records is None else records).get(str(way.get('id')))
    if record is None:return None
    tags=way.get('tags',{})
    if tags.get('highway')!='service' or tags.get('tunnel')!='yes':
        raise ValueError('Published clearance bore semantics changed; review source evidence')
    if way.get('nodes')!=record['nodeIds'] or len(way.get('geometry',[]))!=len(record['geometryWGS84']):
        raise ValueError('Published clearance bore topology changed; review source evidence')
    for actual,expected in zip(way['geometry'],record['geometryWGS84']):
        if actual is None:raise ValueError('Published clearance bore geometry incomplete')
        dx=math.radians(actual['lon']-expected['lon'])*6378137*math.cos(math.radians(expected['lat']))
        dz=math.radians(actual['lat']-expected['lat'])*6378137
        if not math.isfinite(dx+dz) or math.hypot(dx,dz)>.05:
            raise ValueError('Published clearance bore geometry changed; review source evidence')
    limit=record['vehicleLimitMetres']
    if (record.get('verticalUnits')!='metres' or not isinstance(limit,(int,float))
            or not math.isfinite(limit) or not 0<limit<20
            or not math.isclose(road_layout.metres(record['value']) or 0.,limit,abs_tol=1e-9)):
        raise ValueError('Published vehicle height restriction units/value invalid')
    current=today or date.today()
    if not date.fromisoformat(record['checkedDateUTC'])<=current<date.fromisoformat(record['reviewBeforeUTC']):
        raise ValueError('Published clearance evidence needs source review')
    return deepcopy(record)


def resolve(tags,category,default,evidence=None):
    value,source=road_layout.clearance(tags,category,default)
    if evidence is None:return value,source,None
    result=deepcopy(evidence)
    # Explicit mapped physical/signed values retain their existing precedence.
    # Preserve the supplement in provenance even when it was not applied.
    applied=category=='road' and source.startswith('estimated ')
    result['applied']=applied
    if applied:
        value=evidence['vehicleLimitMetres']+.10
        source='published operator vehicle limit + 0.10 m game allowance; not measured ceiling; '+evidence['id']+'; '+evidence['officialURL']
        result.update(modelAllowanceMetres=.10,modelledClearanceMetres=value,measuredCeilingHeight=False)
    return value,source,result
