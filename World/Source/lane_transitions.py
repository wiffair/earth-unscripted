"""Evidence-labelled cross-section plans for connected lane-count changes.

This module does not move a source centreline, fit heights, or modify features.
Source planning attaches profiles before numeric fitting; Unity consumes the same
absolute source-station profile for geometry and guidance.
All offsets face right along normalized geometry; shoulders remain separate.
"""
from dataclasses import dataclass
import math
import re


@dataclass(frozen=True)
class Choice:
    side: str
    source: str
    centre_offset: float = 0.


def _count(tags, key):
    try:
        value = int(tags.get(key, '0'))
        return value if 0 <= value <= 12 else 0
    except (TypeError, ValueError):
        return 0


def placement_edges(tags, width, lanes, reversed_way=False):
    """Absolute running edges from a mapped one-way placement, or None.

    OSM lane numbers run left-to-right looking along the original way.
    Direction-specific two-way placement needs directional lane blocks first;
    treating it as whole-road placement would shift opposing traffic wrongly.
    """
    if lanes < 1 or width <= 0 or not math.isfinite(width):
        raise ValueError('Finite positive running width and lane count required')
    value = str(tags.get('placement', '')).strip()
    match = re.fullmatch(r'(left_of|middle_of|right_of):([1-9][0-9]*)', value)
    if not match:
        return None
    lane = int(match[2])
    if lane > lanes:
        return None
    unit = width / lanes
    reference = (lane - 1 + {'left_of': 0, 'middle_of': .5, 'right_of': 1}[match[1]]) * unit
    result = tuple(-reference + index * unit for index in range(lanes + 1))
    return tuple(-x for x in reversed(result)) if reversed_way else result


def infer_added_side(narrow, wide, narrow_tags, wide_tags, traffic_side='left', reversed_way=False):
    """Choose only from direct evidence or an explicitly labelled fallback.

    Caller must already prove unique connected continuation at the same source
    node/level. Closeness, road class alone or crossing projections do not prove
    continuity. Multiple branch candidates must be left unresolved.
    """
    a, b = int(narrow['laneCount']), int(wide['laneCount'])
    if b <= a:
        raise ValueError('Pass the narrower and wider lane-count sections')
    if traffic_side not in ('left', 'right'):
        raise ValueError('Known local traffic side required')
    oneway = bool(narrow.get('oneway')) and bool(wide.get('oneway'))
    if bool(narrow.get('oneway')) != bool(wide.get('oneway')):
        return Choice('unresolved', 'one-way/two-way boundary')
    extra = b - a
    if oneway:
        na = placement_edges(narrow_tags, narrow['travelWidth'], a, reversed_way)
        wb = placement_edges(wide_tags, wide['travelWidth'], b, reversed_way)
        if na is not None and wb is not None:
            centres = [(na[i] + na[i+1]) * .5 for i in range(a)]
            others = [(wb[i] + wb[i+1]) * .5 for i in range(b)]
            matches = [start for start in range(extra + 1)
                       if all(abs(centres[i] - others[start+i]) < .01 for i in range(a))]
            if matches == [extra]:
                return Choice('left', 'mapped placement keeps continuing lane centres', (na[0]+na[-1])*.5)
            if matches == [0]:
                return Choice('right', 'mapped placement keeps continuing lane centres', (na[0]+na[-1])*.5)
            return Choice('unresolved', 'mapped placement does not define one-sided continuing lanes')
        turn = str(wide_tags.get('turn:lanes', '')).split('|')
        if reversed_way:
            # turn:lanes normally describes travel direction even on oneway=-1;
            # explicit directional tags are handled by the export normalization.
            turn = str(wide_tags.get('turn:lanes:backward', wide_tags.get('turn:lanes', ''))).split('|')
        if len(turn) == b:
            def dedicated(value, side):
                tokens = set(value.split(';'))
                return bool(tokens) and tokens <= {side, 'slight_' + side, 'sharp_' + side}
            left = all(dedicated(value, 'left') for value in turn[:extra])
            right = all(dedicated(value, 'right') for value in turn[-extra:])
            if left != right:
                return Choice('left' if left else 'right', 'mapped dedicated edge turn lanes')
        change = str(wide_tags.get('turn:lanes', '')).split('|')
        if len(change) == b:
            left = all(value == 'merge_to_right' for value in change[:extra])
            right = all(value == 'merge_to_left' for value in change[-extra:])
            if left != right:
                return Choice('left' if left else 'right', 'mapped edge merge lanes')
        # In a divided road, preserve the median edge; new capacity defaults to
        # the outside. This is a game inference, never mapped fact.
        kind = wide_tags.get('highway', '')
        if kind in ('motorway', 'motorway_link', 'trunk', 'trunk_link'):
            return Choice(traffic_side, 'inferred divided-road outer-side addition')
        return Choice(traffic_side, 'inferred one-way nearside addition; unmeasured')
    centre_added = _count(wide_tags, 'lanes:both_ways') - _count(narrow_tags, 'lanes:both_ways')
    if centre_added == extra:
        return Choice('centre', 'mapped shared centre turn lane')
    forward = _count(wide_tags, 'lanes:forward') - _count(narrow_tags, 'lanes:forward')
    backward = _count(wide_tags, 'lanes:backward') - _count(narrow_tags, 'lanes:backward')
    if extra % 2 == 0 and forward == backward == extra // 2:
        return Choice('balanced', 'mapped equal directional additions')
    return Choice('unresolved', 'two-way added direction/centre ownership unknown')


@dataclass(frozen=True)
class Transition:
    narrow_width: float
    wide_width: float
    narrow_lanes: int
    wide_lanes: int
    side: str
    length: float
    source: str
    centre_offset: float = 0.
    narrow_edges: tuple = ()

    def sample(self, distance):
        """Running lane boundaries, with nascent lanes explicitly zero width.

        Smoothstep bounds lateral slope and has zero slope at each end. The
        unchanged one-sided through lane centres are exact for every station.
        Existing source heights remain untouched by this planar calculation.
        """
        if not math.isfinite(distance):
            raise ValueError('Finite station required')
        def shifted(edges):
            return tuple(value + self.centre_offset for value in edges)
        t = min(1., max(0., distance / self.length))
        t = t*t*(3 - 2*t)
        base = self.narrow_edges or tuple(-self.narrow_width*.5+self.narrow_width*i/self.narrow_lanes for i in range(self.narrow_lanes+1))
        extra = self.wide_lanes - self.narrow_lanes
        addition = (self.wide_width - self.narrow_width) * t
        if self.side == 'left':
            return shifted([base[0]-addition+addition*i/extra for i in range(extra)] + list(base))
        if self.side == 'right':
            return shifted(list(base) + [base[-1]+addition*i/extra for i in range(1,extra+1)])
        if self.side == 'centre':
            before=self.narrow_lanes//2
            edges=[v-addition*.5 for v in base[:before+1]]
            edges += [base[before]-addition*.5+addition*i/extra for i in range(1,extra+1)]
            edges += [v+addition*.5 for v in base[before+1:]]
            return shifted(edges)
        if self.side == 'balanced':
            side_count=extra//2
            edges=[base[0]-addition*.5+addition*.5*i/side_count for i in range(side_count)]
            edges += list(base)
            edges += [base[-1]+addition*.5*i/side_count for i in range(1,side_count+1)]
            return shifted(edges)
        raise ValueError('Unresolved transition cannot emit geometry')

    @property
    def through_lane_map(self):
        extra = self.wide_lanes - self.narrow_lanes
        shift = extra if self.side == 'left' else extra//2 if self.side == 'balanced' else 0
        if self.side == 'centre':
            return tuple((i, i if i < self.narrow_lanes//2 else i+extra) for i in range(self.narrow_lanes))
        return tuple((i, i+shift) for i in range(self.narrow_lanes))


def plan(narrow, wide, choice, speed_mps, available_length):
    """Build a plan only if complete taper fits; never truncate at a halo edge.

    Minimum length and lateral expansion slope are game geometry choices, not
    traffic-engineering or legal standards. Export source provenance with them.
    """
    nw, ww = float(narrow['travelWidth']), float(wide['travelWidth'])
    nl, wl = int(narrow['laneCount']), int(wide['laneCount'])
    if not all(math.isfinite(value) for value in (nw, ww, speed_mps, available_length)):
        raise ValueError('Finite transition dimensions required')
    if nw <= 0 or ww <= nw or nl <= 0 or wl <= nl:
        raise ValueError('A wider, higher-lane-count running surface is required')
    if choice.side == 'unresolved':
        raise ValueError(choice.source)
    if choice.side not in ('left', 'right', 'centre', 'balanced'):
        raise ValueError('Unknown transition side')
    if choice.side == 'balanced' and (wl-nl) % 2:
        raise ValueError('Balanced addition requires an even lane increment')
    if choice.side == 'centre' and nl % 2:
        raise ValueError('Directional blocks required for an asymmetric centre-lane addition')
    if not 2.4 <= nw/nl <= 5.5 or not 2.4 <= (ww-nw)/(wl-nl) <= 5.5:
        raise ValueError('Implausible lane widths need explicit per-lane dimensions')
    length = max(30., max(0., speed_mps)*3., (ww-nw)*15.)
    if available_length < length:
        raise ValueError('Insufficient continuous source length for the complete taper')
    return Transition(nw, ww, nl, wl, choice.side, length, choice.source, choice.centre_offset)



def lane_directions(layout, tags, traffic_side):
    """Per-lane normalized travel directions; zero is a shared centre lane."""
    count = int(layout['laneCount'])
    if layout.get('oneway'):
        return [1] * count
    centre = min(count, _count(tags, 'lanes:both_ways'))
    forward = _count(tags, 'lanes:forward')
    backward = _count(tags, 'lanes:backward')
    if forward + backward + centre != count:
        forward = (count - centre) // 2
        backward = count - centre - forward
    return ([1] * forward + [0] * centre + [-1] * backward if traffic_side == 'left'
            else [-1] * backward + [0] * centre + [1] * forward)


def uniform_lane_directions(layout, tags, traffic_side):
    """Only complete, fixed ordinary running-lane ownership for flat roads.

    Unlike transition planning's labelled fallback, this metadata may exclude a
    signal from an occupied lane. Never infer counts from width or turn tokens.
    Unprofiled running geometry is centred on the source; the scalar paved
    centre offset describes shoulders and is deliberately irrelevant here.
    """
    count = _count(tags, 'lanes')
    if (not count or count != layout['laneCount'] or
            traffic_side not in ('left', 'right') or
            layout.get('hasVariableLane') or layout.get('laneControl')):
        return None
    # Bicycle arrays and unknown centre-lane counts cannot establish complete
    # ordinary running bands. An explicit consistent centre count is direction 0.
    if any(key.startswith(('cycleway', 'bicycle:lanes')) or
           key.startswith('lanes:both_ways:') for key in tags):
        return None
    widths = str(tags.get('width:lanes', '')).split('|')
    if 'width:lanes' in tags:
        from road_layout import metres
        widths = [metres(value) for value in widths]
        if len(widths) != count or not all(widths) or max(widths)-min(widths) > .01:
            return None
    if any(key.startswith('width:lanes:') for key in tags):
        return None
    if 'oneway' in tags and str(tags['oneway']) not in ('yes', '1', 'true', '-1', 'no', '0', 'false'):
        return None
    if any(key.startswith('placement') or (key.startswith(('lanes', 'oneway')) and 'conditional' in key) for key in tags):
        return None
    for key in ('lanes:forward', 'lanes:backward', 'lanes:both_ways'):
        if key in tags and not re.fullmatch(r'(?:[0-9]|1[0-2])', str(tags[key])):
            return None
    forward, backward = _count(tags, 'lanes:forward'), _count(tags, 'lanes:backward')
    centre = _count(tags, 'lanes:both_ways')
    if layout.get('oneway'):
        if centre:
            return None
        # Geometry and ordinary car travel are normalized for oneway=-1.
        along, against = ('backward', 'forward') if tags.get('oneway') == '-1' else ('forward', 'backward')
        if ('lanes:'+along in tags and _count(tags, 'lanes:'+along) != count or
                'lanes:'+against in tags and _count(tags, 'lanes:'+against) != 0):
            return None
        return [1] * count
    if not forward or not backward or forward + backward + centre != count:
        return None
    return ([1] * forward + [0] * centre + [-1] * backward if traffic_side == 'left'
            else [-1] * backward + [0] * centre + [1] * forward)


def _shoulder_profiles(sources, owners, context_bounds, unresolved, lane_pairs, running_edges):
    """Return conservative endpoint shoulder tapers; never expand the smaller side.

    Lengths are explicitly game estimates, even when presence/width is mapped.
    Stations use full original planar source length, independent of halo clips.
    A bridge/tunnel boundary may cause the loss: a unique shared endpoint can
    prove a connected ground/structure boundary across OSM stacking layers.
    Explicit level semantics and running-lane topology remain unchanged.
    """
    import numpy as np
    from collections import defaultdict
    result = defaultdict(list)
    participants = set()
    def refuse(entries, reason):
        for source, _ in entries:
            unresolved[str(source['sourceId'])].add('shoulder taper: ' + reason)
    for identity, source in sources.items():
        if not any(source['_layout']['shoulder'+side]>0 for side in ('Left','Right')):continue
        if len(source.get('originalNodeIds',())) != len(source['originalXY']):
            unresolved[identity].add('shoulder taper: incomplete source node topology')
        if context_bounds is not None:
            west,south,east,north=context_bounds
            if any(not (west+1.e-4<float(p[0])<east-1.e-4 and south+1.e-4<float(p[1])<north-1.e-4) for p in (source['originalXY'][0],source['originalXY'][-1])):
                unresolved[identity].add('shoulder taper: source endpoint outside complete fetched coverage')
    for node, entries in owners.items():
        if len({str(s['sourceId']) for s, _ in entries}) < 2:
            continue
        if not any(s['_layout']['shoulderLeft']>0 or s['_layout']['shoulderRight']>0 for s,_ in entries):
            continue
        if len(entries) != 2:
            refuse(entries, 'ambiguous branched/interior source node ' + node); continue
        (a, ai), (b, bi) = entries
        sign=1 if (ai==0)!=(bi==0) else -1
        a_widths=(a['_layout']['shoulderLeft'],a['_layout']['shoulderRight'])
        b_widths=(b['_layout']['shoulderLeft'],b['_layout']['shoulderRight'])
        if sign<0:b_widths=b_widths[::-1]
        if all(abs(x-y)<.02 for x,y in zip(a_widths,b_widths)):continue
        if any(i not in (0, len(s['originalXY'])-1) for s, i in entries):
            refuse(entries, 'interior source join'); continue
        if any(not re.fullmatch(r'-?\d+(?:\.\d+)?',str(s['tags'].get(key,'0'))) for s,_ in entries for key in ('layer','level')):
            refuse(entries, 'unknown source level'); continue
        if np.linalg.norm(np.asarray(a['originalXY'][ai])-np.asarray(b['originalXY'][bi]))>1.e-4:
            refuse(entries, 'shared source node has inconsistent endpoint coordinates'); continue
        if str(a['tags'].get('level','0')) != str(b['tags'].get('level','0')):
            refuse(entries, 'different explicit source level'); continue
        if a['layer'] != b['layer']:
            # layer describes stacking, not a discontinuity at the end of a
            # bridge/tunnel. Only the exact unique common endpoint above proves
            # this continuation; crossing/nearby lines never enter this path.
            # Keep distinct indoor level semantics strict, and require the
            # structure's stacking direction to agree with bridge/tunnel tags.
            boundary=False
            for ground,structure in ((a,b),(b,a)):
                if ground['bridge'] or ground['tunnel']:continue
                if structure['bridge'] and not structure['tunnel'] and structure['layer']>ground['layer']:boundary=True
                if structure['tunnel'] and not structure['bridge'] and structure['layer']<ground['layer']:boundary=True
            if not boundary:
                refuse(entries, 'different source stacking layer without connected structure boundary'); continue
        if any(s.get('roundabout') or s['tags'].get('highway','').endswith('_link') for s, _ in entries) or a['tags'].get('highway') != b['tags'].get('highway'):
            refuse(entries, 'junction/link or different road class'); continue
        if a['oneway'] != b['oneway'] or a['oneway'] and (ai == 0) == (bi == 0):
            refuse(entries, 'incompatible source directions'); continue
        av=np.asarray(a['originalXY'][1 if ai==0 else -2])-a['originalXY'][ai]
        bv=np.asarray(b['originalXY'][1 if bi==0 else -2])-b['originalXY'][bi]
        if min(np.linalg.norm(av),np.linalg.norm(bv))<1.e-7 or np.dot(av,bv)>-math.cos(math.radians(25))*np.linalg.norm(av)*np.linalg.norm(bv):
            refuse(entries, 'sharp or degenerate source join'); continue
        if context_bounds is not None:
            west,south,east,north=context_bounds
            if any(not (west+1.e-4<float(p[0])<east-1.e-4 and south+1.e-4<float(p[1])<north-1.e-4) for s,_ in entries for p in (s['originalXY'][0],s['originalXY'][-1])):
                refuse(entries, 'source endpoint outside complete fetched coverage'); continue
        if a['_layout']['laneCount']==b['_layout']['laneCount']:
            ae=running_edges[str(a['sourceId'])];be=running_edges[str(b['sourceId'])]
            if sign<0:be=tuple(-v for v in reversed(be))
            if max(abs(x-y) for x,y in zip(ae,be))>=.02:
                refuse(entries, 'unaligned running widths'); continue
        elif frozenset((str(a['sourceId']),str(b['sourceId']))) not in lane_pairs:
            refuse(entries, 'unresolved running-lane transition'); continue
        sign=1 if (ai==0)!=(bi==0) else -1
        for side in ('Left','Right'):
            other=side if sign>0 else ('Right' if side=='Left' else 'Left')
            al,bl=a['_layout'],b['_layout']
            aw,bw=float(al['shoulder'+side]),float(bl['shoulder'+other])
            if abs(aw-bw)<.02:continue
            # Legacy layouts without explicit presence metadata cannot turn an
            # unknown zero into evidence of a physical shoulder termination.
            if not al.get('shoulder'+side+'Known', aw>0 or a['tags'].get('shoulder')=='no') or not bl.get('shoulder'+other+'Known', bw>0 or b['tags'].get('shoulder')=='no'):
                refuse(entries, 'unknown shoulder presence at connected source'); continue
            wide, wi, wide_side, large, small = (a,ai,side,aw,bw) if aw>bw else (b,bi,other,bw,aw)
            length=max(30., float(wide['speedMps'])*2., (large-small)*15.)
            if not math.isfinite(length) or wide['_length']<length:
                refuse(entries, 'insufficient continuous source length for complete taper'); continue
            identity=str(wide['sourceId'])
            provenance='estimated shoulder taper length %.1f m; %s' % (length,wide['_layout'].get('shoulderSource','unknown shoulder dimensions'))
            result[identity].append(dict(end=0 if wi==0 else -1,side=wide_side,length=length,large=large,small=small,source=provenance))
            participants.update(str(s['sourceId']) for s,_ in entries)
    # Opposing endpoint plans may not overlap on the same physical shoulder.
    for identity, entries in list(result.items()):
        if any(sum(e['length'] for e in entries if e['side']==side)>sources[identity]['_length'] for side in ('Left','Right')):
            unresolved[identity].add('shoulder taper: overlapping complete source tapers')
            del result[identity]
    return result, participants


def apply_source_profiles(features, sources, traffic_side='left', context_bounds=None):
    """Attach source-station profiles using unique complete-way continuations.

    Full source catalogues are collected before halo clipping. A shared source
    node with a branch, a nonendpoint join, unknown level, incompatible travel
    direction or a sharp turn cannot become a guessed taper. Offset constraints
    propagate along same-width continuations, preventing a second seam where a
    shifted wide way meets another unchanged-width OSM way. Inconsistent closed
    chains and overlapping tapers are retained as unresolved, never half-applied.
    """
    import numpy as np
    from dataclasses import replace
    from collections import defaultdict, deque
    from shapely.geometry import LineString, Point

    sources = {str(s['sourceId']): s for s in sources}
    owners = defaultdict(list)
    for source in sources.values():
        coordinates = np.asarray(source['originalXY'], dtype=float)
        source['_length'] = float(LineString(coordinates).length)
        source['_layout'] = dict(source['layout'], oneway=source['oneway'])
        for index, node in enumerate(source.get('originalNodeIds', ())):
            owners[str(node)].append((source, index))
    graph = defaultdict(list)
    same_links = defaultdict(list)
    transitions = []
    unresolved = defaultdict(set)

    def level(s):
        return (s['layer'], str(s['tags'].get('level', '0')), s['bridge'], s['tunnel'])

    for node, entries in owners.items():
        unique = {str(s['sourceId']) for s, _ in entries}
        if len(unique) < 2:
            continue
        if len(entries) != 2 or len(unique) != 2:
            for s, _ in entries:
                unresolved[str(s['sourceId'])].add('branched/interior source node ' + node)
            continue
        (a, ai), (b, bi) = entries
        if ai not in (0, len(a['originalXY']) - 1) or bi not in (0, len(b['originalXY']) - 1):
            continue
        if level(a) != level(b) or a.get('roundabout') or b.get('roundabout'):
            continue
        av = np.asarray(a['originalXY'][1 if ai == 0 else -2]) - a['originalXY'][ai]
        bv = np.asarray(b['originalXY'][1 if bi == 0 else -2]) - b['originalXY'][bi]
        if np.dot(av, bv) > -math.cos(math.radians(25)) * np.linalg.norm(av) * np.linalg.norm(bv):
            continue
        if a['oneway'] != b['oneway'] or a['oneway'] and (ai == 0) == (bi == 0):
            continue
        # Reflection between each source's right-facing normal at this join.
        sign = 1 if (ai == 0) != (bi == 0) else -1
        al, bl = a['_layout'], b['_layout']
        if al['laneCount'] == bl['laneCount']:
            if abs(al['travelWidth'] - bl['travelWidth']) < .02:
                graph[str(a['sourceId'])].append((str(b['sourceId']), sign, 0.))
                graph[str(b['sourceId'])].append((str(a['sourceId']), sign, 0.))
                same_links[str(a['sourceId'])].append((str(b['sourceId']),sign))
                same_links[str(b['sourceId'])].append((str(a['sourceId']),sign))
            continue
        narrow, wide, ni, wi = (a, b, ai, bi) if al['laneCount'] < bl['laneCount'] else (b, a, bi, ai)
        nl, wl = narrow['_layout'], wide['_layout']
        nt = dict(narrow['tags']); wt = dict(wide['tags'])
        # Bring explicit directional counts into the wider source's frame.
        if sign < 0 and not narrow['oneway']:
            nt['lanes:forward'], nt['lanes:backward'] = nt.get('lanes:backward', ''), nt.get('lanes:forward', '')
        # Resolve placement separately because two source ways can have opposite
        # original OSM directions even after one-way normalization.
        ne = placement_edges(nt, nl['travelWidth'], nl['laneCount'], nt.get('oneway') == '-1') if narrow['oneway'] else None
        we = placement_edges(wt, wl['travelWidth'], wl['laneCount'], wt.get('oneway') == '-1') if wide['oneway'] else None
        if ne is not None and sign < 0:
            ne = tuple(-v for v in reversed(ne))
        if ne is not None and we is not None:
            extra = wl['laneCount'] - nl['laneCount']
            centres = [(ne[i] + ne[i + 1]) * .5 for i in range(nl['laneCount'])]
            possible = [j for j in range(extra + 1) if all(abs(centres[i] - (we[i+j]+we[i+j+1])*.5) < .01 for i in range(nl['laneCount']))]
            choice = Choice('left' if possible == [extra] else 'right' if possible == [0] else 'unresolved', 'mapped placement')
        else:
            choice = infer_added_side(nl, wl, nt, wt, traffic_side, wt.get('oneway') == '-1')
        try:
            transition = plan(nl, wl, choice, float(wide['speedMps']), wide['_length'])
        except ValueError as error:
            unresolved[str(wide['sourceId'])].add(str(error)); continue
        shift = (transition.sample(transition.length)[0] + transition.sample(transition.length)[-1]) * .5 - transition.centre_offset
        n, w = str(narrow['sourceId']), str(wide['sourceId'])
        graph[n].append((w, sign, shift)); graph[w].append((n, sign, -sign * shift))
        transitions.append(dict(narrow=n, wide=w, end=0 if wi == 0 else -1, sign=sign, plan=transition))

    centres = {}; rejected = set(); components = []
    for start in sorted(sources, key=lambda k: (0 if sources[k]['oneway'] and placement_edges(sources[k]['tags'],sources[k]['_layout']['travelWidth'],sources[k]['_layout']['laneCount'],sources[k]['tags'].get('oneway')=='-1') else 1,sources[k]['_layout']['laneCount'],k)):
        if start in centres or start not in graph:
            continue
        component = []; queue = deque([start]); root = sources[start]
        mapped = placement_edges(root['tags'], root['_layout']['travelWidth'], root['_layout']['laneCount'], root['tags'].get('oneway') == '-1') if root['oneway'] else None
        centres[start] = (mapped[0] + mapped[-1]) * .5 if mapped else 0.
        inconsistent = False
        while queue:
            current = queue.popleft(); component.append(current)
            for neighbour, sign, offset in graph[current]:
                desired = sign * centres[current] + offset
                candidate = sources[neighbour]
                explicit = placement_edges(candidate['tags'], candidate['_layout']['travelWidth'], candidate['_layout']['laneCount'], candidate['tags'].get('oneway') == '-1') if candidate['oneway'] else None
                if explicit and abs((explicit[0]+explicit[-1])*.5-desired) > .01:
                    inconsistent = True
                if neighbour in centres:
                    if abs(centres[neighbour] - desired) > .01:
                        inconsistent = True
                else:
                    centres[neighbour] = desired; queue.append(neighbour)
        placement_inconsistent=inconsistent
        if context_bounds is not None:
            west,south,east,north=context_bounds
            for identity in component:
                coordinates=sources[identity]['originalXY']
                # Fetched source bounds, not the owned numeric core. A way's
                # remote original endpoint outside these bounds leaves its
                # continuation unknown, so no arbitrary truncated-chain root.
                if any(not (west+1.e-4<float(p[0])<east-1.e-4 and south+1.e-4<float(p[1])<north-1.e-4) for p in (coordinates[0],coordinates[-1])):
                    inconsistent=True
                    for member in component:unresolved[member].add('source chain endpoint outside complete fetched coverage')
        if inconsistent:
            rejected.update(component)
            if placement_inconsistent:
                for identity in component:unresolved[identity].add('inconsistent source-chain placement constraints')
        components.append(component)
    component_by_source={identity:component for component in components for identity in component}
    by_wide = defaultdict(list)
    for transition in transitions:
        by_wide[transition['wide']].append(transition)
    for identity, entries in by_wide.items():
        source = sources[identity]
        if len(entries) > 2 or len({e['end'] for e in entries}) != len(entries) or sum(e['plan'].length for e in entries) > source['_length']:
            rejected.update(component_by_source[identity])
            unresolved[identity].add('overlapping or repeated full-source tapers')

    # Preserve unequal but legitimate running-lane widths across later OSM
    # splits as well as lateral centres. A 2->3 default-width change commonly
    # adds3.2m to two3.4m lanes; redividing its next way would shift through lanes.
    shapes={identity:tuple(-source['_layout']['travelWidth']*.5+source['_layout']['travelWidth']*i/source['_layout']['laneCount']+centres.get(identity,0.) for i in range(source['_layout']['laneCount']+1)) for identity,source in sources.items()}
    assigned=set()
    def assign_shape(identity,edges):
        queue=deque([(identity,tuple(edges))]);conflict=False
        while queue:
            current,values=queue.popleft()
            if current in assigned:
                if max(abs(a-b) for a,b in zip(shapes[current],values))>.02:conflict=True
                continue
            shapes[current]=values;assigned.add(current)
            for other,sign in same_links[current]:
                queue.append((other,values if sign>0 else tuple(-v for v in reversed(values))))
        return conflict
    for entry in sorted(transitions,key=lambda e:(sources[e['narrow']]['_layout']['laneCount'],e['wide'],e['end'])):
        if entry['wide'] in rejected:continue
        edges=shapes[entry['narrow']]
        if entry['sign']<0:edges=tuple(-v for v in reversed(edges))
        transition=replace(entry['plan'],centre_offset=0.,narrow_edges=edges)
        entry['prepared']=transition
        if assign_shape(entry['wide'],transition.sample(transition.length)):
            component=component_by_source[entry['wide']]
            rejected.update(component)
            for identity in component:unresolved[identity].add('incompatible continuing lane widths/identities across source chain')
    active_sources=set()
    transition_wides={entry['wide'] for entry in transitions}
    for component in components:
        if any(identity in transition_wides for identity in component):active_sources.update(component)
    running_edges = {identity: shapes[identity] if identity in active_sources else (placement_edges(source['tags'],source['_layout']['travelWidth'],source['_layout']['laneCount'],source['tags'].get('oneway')=='-1') if source['oneway'] else None) or shapes[identity] for identity,source in sources.items()}
    shoulder_plans, shoulder_sources = _shoulder_profiles(sources, owners, context_bounds, unresolved, {frozenset((e['narrow'],e['wide'])) for e in transitions if e['wide'] not in rejected}, running_edges)
    profiles = {}
    for identity, source in sources.items():
        layout = source['_layout']; count = layout['laneCount']; width = layout['travelWidth']
        mapped = placement_edges(source['tags'], width, count, source['tags'].get('oneway') == '-1') if source['oneway'] else None
        entries = by_wide.get(identity, ()) if identity not in rejected else ()
        active = identity in active_sources and identity not in rejected
        shoulder_entries = shoulder_plans.get(identity, ()) if identity not in rejected else ()
        shoulder_active = identity in shoulder_sources and identity not in rejected
        if not active and mapped is None and not shoulder_active:
            continue
        centre = centres.get(identity, 0.) if active else (mapped[0]+mapped[-1])*.5 if mapped else 0.
        full = shapes[identity] if active or mapped is None else mapped
        through = list(range(count)); descriptions = ['mapped placement' if mapped else 'source-connected continuing lane alignment']
        prepared = []
        for entry in entries:
            n = sources[entry['narrow']]; sign = entry['sign']
            transition = entry['prepared']
            final = transition.sample(transition.length)
            if prepared and max(abs(a-b) for a,b in zip(full,final)) > .02:
                rejected.add(identity); unresolved[identity].add('incompatible continuing lane widths at both endpoints'); prepared=[];break
            full = final; through = [-1]*count
            for original, continuing in transition.through_lane_map:through[continuing]=original
            prepared.append((entry['end'], transition));descriptions.append(transition.source)
        if identity in rejected and mapped is None:continue
        knots = {0., source['_length']}
        for end, transition in prepared:
            for distance in np.r_[np.arange(0., transition.length, 2.), transition.length]:
                knots.add(float(distance if end == 0 else source['_length']-distance))
        for entry in shoulder_entries:
            descriptions.append(entry['source'])
            for distance in np.r_[np.arange(0., entry['length'], 2.), entry['length']]:
                knots.add(float(distance if entry['end']==0 else source['_length']-distance))
        sections=[]
        for station in sorted(knots):
            edges=full
            for end, transition in prepared:
                distance=station if end == 0 else source['_length']-station
                if distance <= transition.length + 1.e-7:edges=transition.sample(distance)
            shoulders = dict(Left=layout['shoulderLeft'], Right=layout['shoulderRight'])
            for entry in shoulder_entries:
                distance=station if entry['end']==0 else source['_length']-station
                if distance <= entry['length']:
                    t=max(0.,distance/entry['length']); t=t*t*(3.-2.*t)
                    shoulders[entry['side']]=entry['small']+(entry['large']-entry['small'])*t
            sections.append(dict(station=float(station),laneEdges=list(map(float,edges)),pavedLeft=float(edges[0]-shoulders['Left']),pavedRight=float(edges[-1]+shoulders['Right']),source='; '.join(dict.fromkeys(descriptions))))
        profiles[identity]=dict(laneSections=sections,laneDirections=lane_directions(layout,source['tags'],traffic_side),laneThroughMap=through)

    for feature in features:
        if feature['category'] != 'road':continue
        source=sources.get(str(feature['sourceId']))
        if source is None:continue
        line=LineString(source['originalXY'])
        feature['sourceStations']=np.asarray([line.project(Point(p)) for p in feature['xy']],dtype=float)
        feature['sourceLength']=source['_length']
        if str(feature['sourceId']) in profiles:
            feature.update(profiles[str(feature['sourceId'])])
            # Scalar width is broad-phase only. Enclose asymmetric mapped edges
            # about the unchanged source line, never shrink a clearance envelope.
            feature['width']=max(feature['width'],2*max(max(abs(s['pavedLeft']),abs(s['pavedRight'])) for s in feature['laneSections']))
            feature['roadCentreOffset']=0.
        else:
            directions = uniform_lane_directions(source['_layout'], source['tags'], traffic_side)
            if directions is not None:
                feature['laneDirections'] = directions
        if unresolved.get(str(feature['sourceId'])):
            feature['laneTransitionUnresolved']=sorted(unresolved[str(feature['sourceId'])])
    accepted=sum(entry['wide'] not in rejected for entry in transitions)
    return dict(profiledSources=len(profiles),emittedProfileFeatures=sum(bool(f.get('laneSections')) for f in features),shoulderTransitions=sum(len(v) for k,v in shoulder_plans.items() if k not in rejected),transitions=accepted,candidateTransitions=len(transitions),unresolvedSources=len(unresolved),rejectedSources=len(rejected))
