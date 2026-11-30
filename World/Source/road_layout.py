"""Interpret OSM lane/shoulder dimensions without inventing live lane states.

Lane count includes variable-access running lanes. An explicit shoulder=no is
not overridden by motorway defaults. Missing presence remains unknown outside
documented regional motorway conventions and bounded US Interstate design profiles; widths
for a mapped but unmeasured shoulder are explicit 3 m gameplay estimates.
"""
import math
import re

ESTIMATED_SHOULDER_METRES=3.


def one_way(tags):
    """Fixed direction for ordinary cars, with explicit tags taking priority.

    Motorways and roundabouts imply one-way operation. Untagged motorway
    links use a stated game inference; OSM recommends explicit link tags.
    See Research/oneway-model.md for the primary tag documentation.
    """
    value=str(tags.get('oneway','')).strip().lower()
    if value in ('yes','1','true','-1'):return True,'mapped oneway='+value
    if value in ('no','0','false'):return False,'mapped two-way'
    if value:return False,'mapped '+value+'; no fixed direction assumed'
    if tags.get('junction')=='roundabout':return True,'implied roundabout'
    if tags.get('highway')=='motorway':return True,'implied motorway'
    if tags.get('highway')=='motorway_link':return True,'unmapped motorway-link direction inferred'
    return False,'no one-way restriction mapped'


def metres(value):
    if value is None:return None
    text=str(value).strip().lower()
    match=re.fullmatch(r'(\d+(?:\.\d+)?)\s*(?:m|metres?|meters?)?',text)
    if match:result=float(match[1])
    else:
        match=re.fullmatch(r'''(\d+(?:\.\d+)?)\s*(?:ft|')\s*(\d+(?:\.\d+)?)?\s*(?:in|")?''',text)
        if not match:return None
        result=float(match[1])*.3048+float(match[2] or 0)*.0254
    return result if math.isfinite(result) and 0<result<10000 else None


def clearance(tags,category,default):
    physical=metres(tags.get('maxheight:physical'))
    if physical:return physical,'mapped physical height'
    signed=metres(tags.get('maxheight'))
    if signed and category=='road':return signed+.10,'mapped vehicle limit + 0.10 m game allowance'
    return default,'estimated '+category+' clearance'


# Regional default: https://wiki.openstreetmap.org/wiki/Roads_in_the_United_Kingdom
# Explicit tags/widths: https://wiki.openstreetmap.org/wiki/Key:shoulder
# Running shoulders: https://wiki.openstreetmap.org/wiki/Variable-access_lanes
_MOTORWAY_SHOULDER_CONVENTIONS={
    'GB':('UK motorway convention','https://wiki.openstreetmap.org/wiki/Roads_in_the_United_Kingdom'),
    'FR':('FR motorway convention','https://wiki.openstreetmap.org/wiki/Tag:highway%3Dmotorway#International_equivalence'),
}
_UNPAVED_SHOULDERS={'unpaved','gravel','fine_gravel','grass','ground','dirt','earth','sand','mud','compacted','grass_paver'}


# FHWA, Use of Freeway Shoulders for Travel, chapter 7, typical Interstate
# shoulder widths. This is an ordinary-design gameplay estimate, not a survey.
_US_INTERSTATE_AUTHORITY='https://ops.fhwa.dot.gov/publications/fhwahop15023/ch7.htm'
_US_INTERSTATE_PROFILE='US_Interstate_FHWA_HOP_15_023_ch7_typical'


def _us_interstate_profile(tags,traffic_side,reversed_way,variable,controls):
    """Select a bounded way-tag-only profile; road route relations are unavailable."""
    if traffic_side!='right' or tags.get('highway')!='motorway':return None
    fixed,_=one_way(tags)
    if not fixed or tags.get('junction') in ('roundabout','circular'):return None
    if any(key=='shoulder' or key.startswith('shoulder:') for key in tags):return None
    if variable or controls or tags.get('active_traffic_management','no')!='no':return None
    if any(tags.get(key,'no') not in ('no','false','0') for key in ('shoulder_running','hard_shoulder_running','lane_control','business','spur','interstate:business','interstate:spur')):return None
    # Refuse conditional direction/access too, including unrecognised controls.
    if any('conditional' in key or key.startswith('oneway:') or 'variable' in str(value).lower() for key,value in tags.items()):return None
    if any(key in tags and tags[key] not in ('yes','permissive','designated') for key in ('access','vehicle','motor_vehicle','motorcar')):return None
    if any(key.split(':')[0] in ('proposed','construction','disused','abandoned','demolished','razed','planned','future') for key in tags):return None
    if any(tags.get(key,'no') not in ('no','false','0') for key in ('bridge','tunnel','covered','elevated','indoor','ford','constrained','narrow')):return None
    if any(key.startswith(('bridge:','tunnel:')) for key in tags):return None
    if tags.get('location','surface')!='surface' or tags.get('layer','0') not in ('0',0):return None
    if tags.get('man_made')=='bridge' or tags.get('surface') in _UNPAVED_SHOULDERS:return None
    labels=' '.join(str(tags.get(key,'')) for key in ('name','ref','network','modifier','route','status','state','lifecycle','operational_status','interstate'))
    if re.search(r'(?i)\b(business|future|proposed|spur|construction|disused|abandoned)\b',labels):return None
    network=str(tags.get('network','')).strip()
    if 'network' in tags and network!='US:I':return None
    ref=str(tags.get('ref','')).strip()
    # All semicolon-separated tokens must be exact Interstate refs. Bare
    # numbers, mixed US/state refs, suffixes and future/business forms fail.
    strict_ref=bool(ref) and all(re.fullmatch(r'I(?: |-)[1-9][0-9]{0,2}',token.strip()) for token in ref.split(';'))
    if ref and not strict_ref:return None
    basis='way_network_US:I' if network=='US:I' else 'way_ref_estimate' if strict_ref else None
    if basis is None:return None
    count=str(tags.get('lanes',''))
    if not re.fullmatch(r'[1-9][0-9]*',count) or not 2<=int(count)<=12:return None
    lanes=int(count)
    # The fixed one-way lane count describes this directional carriageway.
    # Direction-specific evidence, if present, must agree rather than be added.
    backwards=str(tags.get('oneway','')).strip()=='-1'
    if backwards!=bool(reversed_way):return None
    for key,expected in (('lanes:backward',lanes if backwards else 0),('lanes:forward',0 if backwards else lanes),('lanes:both_ways',0)):
        if key in tags and str(tags[key])!=str(expected):return None
    return dict(outside=3.048,median=1.2192 if lanes==2 else 3.048,
                classification_basis=basis,lanes=lanes)


def _regional_estimate_allowed(tags,variable,controls):
    """Guard GB/FR convention estimates; mapped shoulders bypass this policy.

    A structure or running-shoulder control is not evidence of physical absence.
    Refusal leaves presence unknown, rather than manufacturing a shoulder loss.
    """
    if variable or controls or tags.get('active_traffic_management','no')!='no':return False
    if any(tags.get(key,'no') not in ('no','false','0') for key in ('shoulder_running','hard_shoulder_running','lane_control')):return False
    if any(key.startswith('oneway:') or (key.split(':')[0] in ('access','vehicle','motor_vehicle','motorcar') and 'conditional' in key) for key in tags):return False
    if any(tags.get(key,'no') not in ('no','false','0') for key in ('bridge','tunnel','covered','elevated','indoor','ford','constrained','narrow')):return False
    if any(key.startswith(('bridge:','tunnel:')) for key in tags):return False
    if tags.get('location','surface')!='surface' or tags.get('layer','0') not in ('0',0):return False
    if tags.get('man_made')=='bridge' or tags.get('surface') in _UNPAVED_SHOULDERS:return False
    return True


def _estimate_fits_total(tags,lanes,shoulder_width):
    """A regional estimate must fit total and known running dimensions."""
    totals=[value for value in (metres(tags.get('width')),metres(tags.get('width:carriageway'))) if value is not None]
    if not totals:return True
    total=min(totals)
    lane_widths=[metres(value) for value in tags.get('width:lanes','').split('|')]
    known_running=[value for value in (metres(tags.get('width:effective')),sum(lane_widths) if (not lanes or len(lane_widths)==lanes) and all(lane_widths) else None) if value is not None]
    running=max(known_running) if known_running else max(2.6,lanes*2.4)
    return total+1.e-9>=running+shoulder_width


def _us_profile_fits_total(tags,profile):
    """Total width must contain known running dimensions plus the estimate."""
    totals=[value for value in (metres(tags.get('width')),metres(tags.get('width:carriageway'))) if value is not None]
    if not totals:return True
    total=min(totals)
    lane_widths=[metres(value) for value in tags.get('width:lanes','').split('|')]
    known_running=[value for value in (metres(tags.get('width:effective')),sum(lane_widths) if len(lane_widths)==profile['lanes'] and all(lane_widths) else None) if value is not None]
    running=max(known_running) if known_running else max(2.6,profile['lanes']*2.4)
    return total+1.e-9>=running+profile['outside']+profile['median']


def structural_shoulder_refusals(sources):
    """Refuse regional guesses at exact unresolved structural endpoint joins.

    This is source eligibility, not a pavement/clearance exception. Only original
    node identities at both way endpoints count; coordinates and network reach
    never establish a join. Layer changes at real portals remain connected,
    while explicit level distinctions remain separate. No distance is inferred.
    A branch containing an unresolved structural endpoint is sufficient evidence
    that an ordinary cross-section guess is unsupported at that source boundary.
    Mapped shoulder evidence is still interpreted by layout without this policy.
    """
    endpoints={}
    for source in sources:
        nodes=source.get('originalNodeIds',())
        if len(nodes)!=len(source['originalXY']) or len(nodes)<2:continue
        for node in (nodes[0],nodes[-1]):
            if node is not None:endpoints.setdefault(str(node),[]).append(source)
    refusals={}
    for node,entries in endpoints.items():
        for candidate in entries:
            for neighbour in entries:
                if candidate['sourceId']==neighbour['sourceId']:continue
                tags=neighbour['tags']
                structural=(any(tags.get(key,'no') not in ('no','false','0') for key in
                    ('bridge','tunnel','covered','elevated','indoor','constrained','narrow'))
                    or any(key.startswith(('bridge:','tunnel:')) for key in tags)
                    or tags.get('man_made')=='bridge'
                    or tags.get('location','surface') in ('underground','underwater','overground'))
                if not structural:continue
                # A declared separate floor must not become a continuation.
                if str(candidate['tags'].get('level','0'))!=str(tags.get('level','0')):continue
                profile=neighbour['layout']
                if all(profile.get('shoulder'+side+'Known',False) for side in ('Left','Right')):continue
                reason=('regional shoulder estimate refused: exact source endpoint '+node+
                    ' joins unresolved structural shoulder profile on source '+str(neighbour['sourceId'])+
                    '; physical shoulder presence remains unknown')
                refusals.setdefault(candidate['sourceId'],set()).add(reason)
    return {identity:'; '.join(sorted(reasons)) for identity,reasons in refusals.items()}


def layout(tags,base_width,traffic_side='left',reversed_way=False,country_code='',regional_inference_refusal=None):
    """Separate running width from mapped or explicitly labelled estimated shoulders.

    Side suffixes use original OSM way direction; generic yes uses driving side.
    Regional motorway presence follows OSM convention, never traffic side alone.
    """
    raw=str(tags.get('shoulder','unknown')).strip().lower()
    sides={'left':None,'right':None};inferred=False
    convention=_MOTORWAY_SHOULDER_CONVENTIONS.get(country_code.upper())
    oneway,_=one_way(tags)
    original_outer=('right' if traffic_side=='left' else 'left') if reversed_way else traffic_side
    access='|'.join(v.strip() for v in tags.get('motor_vehicle:lanes',tags.get('access:lanes','')).split('|'))
    conditional=tags.get('motor_vehicle:lanes:conditional',tags.get('access:lanes:conditional',''))
    variable=any('variable' in str(value).split('|') for key,value in tags.items() if ':lanes' in key and key.split(':')[0] in ('access','vehicle','motor_vehicle','motorcar'))
    # Unknown explicit shoulder/control metadata is insufficient evidence for a
    # physical default. In particular do not duplicate a running hard shoulder.
    controls=any(':lanes' in key and 'conditional' in key for key in tags)
    count=str(tags.get('lanes',''))
    inference_lanes=int(count) if re.fullmatch(r'[1-9][0-9]*',count) else 0
    if (convention and tags.get('highway')=='motorway' and oneway
            and (country_code.upper()!='FR' or str(tags.get('lanes','')).isdigit() and int(tags['lanes'])>=2)
            and not any(key=='shoulder' or key.startswith('shoulder:') for key in tags)
            and _regional_estimate_allowed(tags,variable,controls)
            and _estimate_fits_total(tags,inference_lanes,ESTIMATED_SHOULDER_METRES)
            and tags.get('junction') not in ('roundabout','circular')):
        raw='yes';inferred=True
    us_profile=_us_interstate_profile(tags,traffic_side,reversed_way,variable,controls) if country_code.upper()=='US' else None
    if us_profile and not _us_profile_fits_total(tags,us_profile):us_profile=None
    refusal=None
    if regional_inference_refusal and (inferred or us_profile):
        # Withdraw only unsupported regional presence/dimensions. Never turn
        # unknown structural shoulder presence into mapped physical absence.
        raw='unknown';inferred=False;us_profile=None
        refusal=regional_inference_refusal
    if us_profile:sides={'left':True,'right':True}
    if raw=='no':sides={'left':False,'right':False}
    elif raw=='both':sides={'left':True,'right':True}
    elif raw in ('left','right'):sides={side:side==raw for side in sides}
    elif raw=='yes':sides={side:side==original_outer if oneway else True for side in sides}
    elif 'shoulder' not in tags and metres(tags.get('shoulder:width',tags.get('shoulder:both:width'))):
        sides={side:side==original_outer if oneway and 'shoulder:both:width' not in tags else True for side in sides}
    widths={};provenance=[refusal] if refusal else []
    for side in sides:
        specific=tags.get('shoulder:'+side,tags.get('shoulder:both'))
        if raw!='no' and specific in ('yes','no'):sides[side]=specific=='yes'
        measured=metres(tags.get('shoulder:'+side+':width',tags.get('shoulder:both:width',tags.get('shoulder:width'))))
        # A measured designated shoulder is positive evidence by itself, but
        # never overrides mapped absence on either the road or this side.
        if sides[side] is None and measured:sides[side]=True
        surface=tags.get('shoulder:'+side+':surface',tags.get('shoulder:both:surface',tags.get('shoulder:surface','')))
        unpaved=str(surface).strip().lower() in _UNPAVED_SHOULDERS
        widths[side]=(measured or ESTIMATED_SHOULDER_METRES) if sides[side] and not unpaved else 0.
        if us_profile:
            role='outside' if side==original_outer else 'median'
            widths[side]=us_profile[role]
            provenance.append(side+':regional_design_estimate; estimated=true; not surveyed; paved '+role+
                ' width='+str(widths[side])+' m; profile='+_US_INTERSTATE_PROFILE+
                '; authority='+_US_INTERSTATE_AUTHORITY+'; classification_basis='+us_profile['classification_basis']+
                '; classification_source=OSM way '+('network' if us_profile['classification_basis']=='way_network_US:I' else 'ref')+
                '; original_way_side='+side)
            continue
        if sides[side]:
            reason='mapped unpaved shoulder; paved width unknown' if unpaved else 'mapped width' if measured else 'estimated 3 m width'
            provenance.append(side+':'+('inferred '+convention[0]+' ('+convention[1]+'); ' if inferred else '')+reason)
    if reversed_way:
        widths={'left':widths['right'],'right':widths['left']}
        sides={'left':sides['right'],'right':sides['left']}
    try:lanes=max(1,min(12,int(tags.get('lanes','0')))) if int(tags.get('lanes','0'))>0 else 0
    except (ValueError,TypeError):lanes=0
    travel=base_width
    explicit=metres(tags.get('width',tags.get('width:carriageway')))
    if explicit and explicit-sum(widths.values())>=max(2.6,lanes*2.4):travel=explicit-sum(widths.values())
    effective=metres(tags.get('width:effective'))
    lane_widths=[metres(value) for value in tags.get('width:lanes','').split('|')]
    # These dimensions describe running lanes, so never subtract shoulders.
    if lane_widths and all(lane_widths) and (not lanes or len(lane_widths)==lanes):travel=sum(lane_widths)
    if effective:travel=effective
    return dict(travelWidth=travel,width=travel+sum(widths.values()),shoulderLeft=widths['left'],shoulderRight=widths['right'],shoulderLeftKnown=sides['left'] is not None,shoulderRightKnown=sides['right'] is not None,roadCentreOffset=(widths['right']-widths['left'])*.5,laneCount=lanes or max(1,round(travel/3.3)),shoulderSource=';'.join(provenance) if provenance else 'mapped absence' if all(p is False for p in sides.values()) else 'unmapped',laneAccess=access,laneAccessConditional=conditional,hasVariableLane=variable,laneControl=tags.get('active_traffic_management')=='yes' or variable,trafficSide=traffic_side)



def surface_line(feature):
    """Match Unity's bounded right-facing miter for the full paved centre."""
    import numpy as np
    from shapely.geometry import LineString
    offset=feature.get('roadCentreOffset',0)
    if not offset:return feature['line']
    points=feature['xy'];delta=np.diff(points,axis=0);length=np.linalg.norm(delta,axis=1)
    sides=np.c_[delta[:,1],-delta[:,0]]/np.maximum(length,1.e-8)[:,None]
    joins=np.empty_like(points);joins[0]=sides[0];joins[-1]=sides[-1]
    for index in range(1,len(points)-1):
        previous,next_side=sides[index-1],sides[index];combined=previous+next_side
        if np.dot(combined,combined)<.01:joins[index]=next_side
        else:
            normal=combined/np.linalg.norm(combined);joins[index]=normal/max(.7,float(np.dot(normal,next_side)))
    return LineString(points+joins*offset)



def profile_at(feature, source_station):
    """Interpolate the same absolute source-station edges exported to Unity."""
    import bisect
    sections = feature.get('laneSections')
    if not sections:
        travel = feature.get('travelWidth', feature['width'])
        return dict(laneEdges=[-travel*.5, travel*.5],
                    pavedLeft=-travel*.5-feature.get('shoulderLeft', 0.),
                    pavedRight=travel*.5+feature.get('shoulderRight', 0.))
    index = max(0, min(len(sections)-2, bisect.bisect_right([s['station'] for s in sections], source_station)-1))
    a, b = sections[index:index+2]
    fraction = max(0., min(1., (source_station-a['station'])/max(1.e-9,b['station']-a['station'])))
    return dict(laneEdges=[x+(y-x)*fraction for x,y in zip(a['laneEdges'],b['laneEdges'])],
                pavedLeft=a['pavedLeft']+(b['pavedLeft']-a['pavedLeft'])*fraction,
                pavedRight=a['pavedRight']+(b['pavedRight']-a['pavedRight'])*fraction)


def estimated_stair_width(tags, coordinates, width, provenance):
    """Keep an unmapped spiral-stair estimate inside its source turn.

    A class-wide ribbon can fill the stairwell centre and falsely project one
    flight's end beneath the next turn's start. Fit the complete source arc,
    before clipping, and retain an inner radius of at least a quarter of the
    walk-line radius. This is a geometric width estimate, never a survey or a
    clearance exception. Mapped dimensions and non-circular stairs are retained.
    """
    if tags.get('highway')!='steps' or any(k in tags for k in ('width','width:effective','width:carriageway')):
        return width,provenance
    import numpy as np
    points=np.asarray(coordinates,dtype=float)
    if points.ndim!=2 or points.shape[1]!=2 or len(points)<6 or not np.all(np.isfinite(points)):
        return width,provenance
    # Centring avoids cancellation at large national-grid coordinates.
    xy=points-points.mean(axis=0)
    fit,_,rank,_=np.linalg.lstsq(np.c_[2*xy,np.ones(len(xy))],np.sum(xy*xy,axis=1),rcond=None)
    if rank<3:return width,provenance
    centre=fit[:2];radii=np.linalg.norm(xy-centre,axis=1);radius=float(np.median(radii))
    if radius<.4 or radius>20 or np.max(abs(radii-radius))>max(.025,radius*.06):
        return width,provenance
    angles=np.unwrap(np.arctan2(xy[:,1]-centre[1],xy[:,0]-centre[0]));turns=np.diff(angles)
    total=float(angles[-1]-angles[0])
    if abs(total)<np.radians(120) or np.max(abs(turns))>np.radians(65) or np.any(turns*np.sign(total)<-1.e-5):
        return width,provenance
    limited=min(float(width),1.5*radius)
    if limited>=width-1.e-6:return width,provenance
    return limited,'estimated spiral-stair width from source turn radius; not surveyed'


def paved_footprint(feature, padding=0.):
    """Final lane-profile footprint with the emitted bounded miter convention.

    The legacy path is byte/geometry compatible for unprofiled roads. A profiled
    road samples every source knot and retained centreline vertex, so nascent
    lanes do not gain a full-width clearance polygon at their taper tip.
    """
    if not feature.get('laneSections'):
        return feature.get('surfaceLine',feature['line']).buffer(feature['width']*.5+padding,cap_style='flat')
    cache=feature.setdefault('_laneFootprintCache',{})
    key=(id(feature['xy']),id(feature['sourceStations']),id(feature['laneSections']),float(padding))
    if key in cache:return cache[key]
    import numpy as np
    from shapely.geometry import Polygon
    source = feature['sourceStations']
    lower, upper = float(source[0]), float(source[-1])
    knots = np.unique(np.r_[source,[s['station'] for s in feature['laneSections'] if lower < s['station'] < upper]])
    # Source projection and generated phase knots can differ by a few ULPs.
    # Coalesce coincident stations before normals; a zero-length segment must
    # not trigger the bounded sharp-corner miter allowance.
    knots = knots[np.r_[True,np.diff(knots)>1.e-6]]
    local = np.interp(knots,source,feature['stations'])
    points = np.asarray([feature['line'].interpolate(float(at)).coords[0] for at in local])
    delta=np.diff(points,axis=0);length=np.linalg.norm(delta,axis=1)
    sides=np.c_[delta[:,1],-delta[:,0]]/np.maximum(length,1.e-8)[:,None]
    joins=np.empty_like(points);joins[0]=sides[0];joins[-1]=sides[-1]
    for index in range(1,len(points)-1):
        combined=sides[index-1]+sides[index]
        if np.dot(combined,combined)<.01:joins[index]=sides[index]
        else:
            normal=combined/np.linalg.norm(combined);joins[index]=normal/max(.7,float(np.dot(normal,sides[index])))
    profiles=[profile_at(feature,float(at)) for at in knots]
    left=points+joins*np.asarray([s['pavedLeft']-padding for s in profiles])[:,None]
    right=points+joins*np.asarray([s['pavedRight']+padding for s in profiles])[:,None]
    polygon=Polygon(np.r_[left,right[::-1]])
    result=polygon if polygon.is_valid else polygon.buffer(0)
    if len(cache)>8:cache.clear()
    cache[key]=result
    return result


def paved_width(feature):
    """Actual maximum paved span, distinct from an off-centre query envelope."""
    sections=feature.get('laneSections')
    return max(s['pavedRight']-s['pavedLeft'] for s in sections) if sections else feature['width']
