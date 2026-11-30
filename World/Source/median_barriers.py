"""Conservative missing-median GAME inference, never a surveyed restraint inventory.

Authority context (not algorithm/design specifications): the UK Highway Code
rule 136 defines a dual carriageway by its central reservation, not a barrier.
National Highways RRRAP requires site/scheme assessment of restraint need:
https://nationalhighways.co.uk/work-with-us/suppliers/design-standards-and-specifications/road-restraint-risk-assessment-process-rrrap/
TII DN-REQ-03034 illustrates differing central-reserve systems and working widths:
https://cdn.tii.ie/publications/DN-REQ-03034-01.pdf

All numbers below are conservative game modelling choices. No barrier type,
containment rating, construction compliance, or survey accuracy is implied.
Call only after final lane transitions and road heights. Missing station/final-layout
metadata fails closed; explicit scalar lane/shoulder layouts remain supported. Source halo must contain complete paired-road context;
core bounds clip output only, and never create pairing or sampling endpoints.
"""
import math
from collections import Counter
import numpy as np
from shapely.geometry import Point, LineString, Polygon, box
import road_layout
from shapely.ops import substring
from shapely.strtree import STRtree
from numbers import Integral

STEP = 4.0
MIN_RUN = 40.0
MIN_GAP = 1.2
MAX_GAP = 8.0
END_CLEARANCE = 12.0
WIDTH = .3
HEIGHT = .8


class _SpatialIndex:
    """Deterministic envelope broad phase; callers retain exact predicates.

    No fixed nearest-neighbour count silently discards ambiguous candidates.
    Each query is bounded by geometry envelopes, rather than all source roads.
    """
    def __init__(self, shapes):
        self.shapes = list(shapes)
        self.tree = STRtree(self.shapes) if self.shapes else None
        self.identities = {id(shape): index for index, shape in enumerate(self.shapes)}

    def query(self, shape, padding=0.):
        if self.tree is None:
            return []
        minx, minz, maxx, maxz = shape.bounds
        envelope = box(minx-padding, minz-padding, maxx+padding, maxz+padding)
        found = self.tree.query(envelope)
        return sorted(set(int(item) if isinstance(item, Integral) else self.identities[id(item)] for item in found))


def _level(f):
    return (f.get('layer', 0), str(f.get('level', '0')), bool(f.get('bridge')), bool(f.get('tunnel')))


def _valid_layout(f):
    """Validate emitted physical layout, independently of lane diagnostics."""
    try:
        source = np.asarray(f['sourceStations'], dtype=float)
        if (len(source) < 2 or not np.all(np.isfinite(source)) or
                not np.all(np.diff(source) > 0) or
                not math.isfinite(float(f['sourceLength'])) or source[0] < 0 or
                source[-1] > float(f['sourceLength'])+1.e-6):
            return False
        sections = f.get('laneSections')
        if not sections:
            return (math.isfinite(float(f['travelWidth'])) and f['travelWidth'] > 0 and
                    all(math.isfinite(float(f[k])) and f[k] >= 0 for k in ('shoulderLeft', 'shoulderRight')))
        stations = [float(s['station']) for s in sections]
        if len(stations) < 2 or not np.all(np.isfinite(stations)) or not np.all(np.diff(stations) > 0):
            return False
        for section in sections:
            edges = section['laneEdges']; left = float(section['pavedLeft']); right = float(section['pavedRight'])
            if (len(edges) < 2 or not np.all(np.isfinite([left, right, *edges])) or
                    not np.all(np.diff(edges) >= 0) or not left < right or
                    left > edges[0] or right < edges[-1]):
                return False
        return len({len(s['laneEdges']) for s in sections}) == 1
    except (KeyError, TypeError, ValueError):
        return False


def _eligible(f):
    tags = f.get('tags', {})
    kind = f.get('kind', tags.get('highway'))
    return (f.get('category') == 'road' and f.get('oneway') and
            kind in ('motorway', 'trunk', 'primary', 'secondary') and
            not f.get('roundabout') and not f.get('tunnel') and
            not f.get('bridge') and _valid_layout(f) and
            len(f.get('sourceStations', [])) == len(f.get('xy', [])) >= 2 and
            (bool(f.get('laneSections')) or all(k in f for k in ('travelWidth', 'shoulderLeft', 'shoulderRight'))) and 'sourceLength' in f and
            (kind == 'motorway' or tags.get('dual_carriageway') == 'yes' or
             tags.get('divided') == 'yes' or
             bool(tags.get('ref') and f.get('laneCount', 0) >= 2)))


def _identity(a, b):
    if str(a['sourceId']) == str(b['sourceId']) or a.get('kind') != b.get('kind') or _level(a) != _level(b):
        return False
    ta, tb = a.get('tags', {}), b.get('tags', {})
    # Equal class alone is insufficient, even on motorways.
    return bool((ta.get('ref') and ta.get('ref') == tb.get('ref')) or
                (ta.get('name') and ta.get('name') == tb.get('name')))


def _sample(f, local):
    line = f['line']; p = line.interpolate(local)
    lo = line.interpolate(max(0., local-.5)); hi = line.interpolate(min(line.length, local+.5))
    direction = np.array([hi.x-lo.x, hi.y-lo.y]); length = np.linalg.norm(direction)
    if length < 1.e-8:
        return None
    direction /= length
    source = float(np.interp(local, f['stations'], f['sourceStations']))
    profile = road_layout.profile_at(f, source)
    right = np.array([direction[1], -direction[0]])
    return np.array(p.coords[0]), direction, right, profile, source


def _pair_at(a, b, local, traffic_side):
    sa = _sample(a, local)
    if sa is None:
        return None
    pa, da, ra, ea, source = sa
    at = b['line'].project(Point(pa)); sb = _sample(b, at)
    if sb is None:
        return None
    pb, db, rb, eb, _ = sb
    if np.dot(da, db) > -.985 or abs(np.dot(pb-pa, da)) > 1.0:
        return None
    inner = 1 if traffic_side == 'left' else -1
    if np.dot(pb-pa, ra)*inner <= 0 or np.dot(pa-pb, rb)*inner <= 0:
        return None
    edge_a = pa+ra*ea['pavedRight' if inner > 0 else 'pavedLeft']
    edge_b = pb+rb*eb['pavedRight' if inner > 0 else 'pavedLeft']
    gap = float(np.dot(edge_b-edge_a, ra)*inner)
    if not MIN_GAP <= gap <= MAX_GAP:
        return None
    ya = float(np.interp(local, a['stations'], a['heights']))
    yb = float(np.interp(at, b['stations'], b['heights']))
    if abs(ya-yb) > 1.0:
        return None
    return (edge_a+edge_b)*.5, (ya+yb)*.5, source, at


def _parts(geometry):
    if geometry.geom_type == 'LineString':
        return [geometry]
    return [p for p in getattr(geometry, 'geoms', ()) if p.geom_type == 'LineString']


def _phase_parts(segment, original, samples):
    """Stable 40m absolute-source ownership; clipping never resets phase."""
    along = [original.project(Point(s[0])) for s in samples]
    source = [s[2] for s in samples]
    low = float(np.interp(original.project(Point(segment.coords[0])), along, source))
    high = float(np.interp(original.project(Point(segment.coords[-1])), along, source))
    cuts = [0.]
    for station in np.arange((math.floor(low/MIN_RUN)+1)*MIN_RUN, high-1.e-6, MIN_RUN):
        p = original.interpolate(float(np.interp(station, source, along)))
        cuts.append(segment.project(p))
    cuts.append(segment.length)
    for begin, end in zip(cuts, cuts[1:]):
        part = substring(segment, begin, end)
        if part.geom_type == 'LineString' and part.length > 1.e-6:
            yield part


def derive(source, features, transform, origin, bounds, mapped_barriers=(),
           traffic_side='left', exclusion_shapes=()):
    """Return roadBarrier schema records. Inputs use final projected feature metres.

    ``bounds`` is output core (minX,minZ,maxX,maxZ). ``features`` and ``source``
    must retain a halo; ``sourceStations`` are absolute normalized source metres.
    ``exclusion_shapes`` may supply additional finalized island/structure polygons.
    Mapped median evidence suppresses the entire paired source section, including
    its intentional gaps, rather than filling unmapped holes in that evidence.
    """
    if traffic_side not in ('left', 'right'):
        return []
    roads = [f for f in features if f.get('category') == 'road']
    eligible = sorted([f for f in roads if _eligible(f) and f.get('trafficSide', traffic_side) == traffic_side], key=lambda f: (str(f['sourceId']), str(f.get('id', ''))))
    if not eligible:
        return []
    core = box(*bounds); result = []
    road_index = _SpatialIndex([f['line'] for f in eligible])
    partner_graph = {id(a): [eligible[i] for i in road_index.query(a['line'], 60.)
        if _identity(a, eligible[i]) and a['line'].distance(eligible[i]['line']) < 60.] for a in eligible}
    footprints = {id(f): road_layout.paved_footprint({k:v for k,v in f.items() if k != '_laneFootprintCache' and (k != 'laneSections' or _valid_layout(f))}, WIDTH*.5+.15) for f in roads}
    footprint_roads = list(roads)
    footprint_index = _SpatialIndex([footprints[id(f)] for f in footprint_roads])
    mapped = []
    obstacles = [shape.buffer(WIDTH*.5+.15) for shape in exclusion_shapes]
    for item in mapped_barriers:
        points = item.get('points', [])
        if len(points) >= 2:
            mapped.append(LineString([(p['x'], p['z']) for p in points]))
    # Source graph junctions preserve openings independently of way clipping.
    degree = Counter(); node_positions = {}
    for row in source.get('elements', []):
        if not row.get('tags', {}).get('highway') or row.get('type') != 'way':
            continue
        nodes = row.get('nodes', []); geometry = row.get('geometry', [])
        for first, second in zip(nodes, nodes[1:]):
            degree[first] += 1; degree[second] += 1
        if len(nodes) == len(geometry):
            for identity, point in zip(nodes, geometry):
                if point is not None:
                    node_positions[identity] = np.asarray(transform.transform(point['lon'], point['lat']))-origin
    # Only ground roads are inferred; at-grade source graph nodes are sufficient
    # for conservative exclusion even when retained road geometry is incomplete.
    for identity, position in node_positions.items():
        if degree[identity] > 2:
            obstacles.append(Point(position).buffer(END_CLEARANCE))
    # Retained raw mapped barriers remain authoritative even if association failed.
    for row in source.get('elements', []):
        tags = row.get('tags', {}); geometry = row.get('geometry', [])
        if row.get('type') == 'node' and (tags.get('highway') in ('crossing', 'traffic_signals') or tags.get('crossing') not in (None, 'no')) and 'lon' in row and 'lat' in row:
            position = np.asarray(transform.transform(row['lon'], row['lat']))-origin
            obstacles.append(Point(position).buffer(END_CLEARANCE))
        barrier = tags.get('barrier') in ('guard_rail', 'jersey_barrier', 'cable_barrier')
        island = (tags.get('area:highway') == 'traffic_island' or
                  tags.get('traffic_calming') == 'island' or tags.get('building') or
                  tags.get('man_made') in ('bridge_pier', 'tower'))
        if not (barrier or island) or len(geometry) < 2 or any(p is None for p in geometry):
            continue
        points = [np.asarray(transform.transform(p['lon'], p['lat']))-origin for p in geometry]
        if barrier:
            mapped.append(LineString(points))
        elif len(points) >= 4 and np.linalg.norm(points[0]-points[-1]) < .01:
            shape = Polygon(points)
            if shape.is_valid:
                obstacles.append(shape.buffer(.5))
        else:
            obstacles.append(LineString(points).buffer(2.))
    obstacle_index = _SpatialIndex(obstacles)
    mapped_index = _SpatialIndex(mapped)
    for a in eligible:
        partners = partner_graph[id(a)]
        runs = []; run = []; owner = None
        start = float(a['sourceStations'][0]); end = float(a['sourceStations'][-1])
        original_length = float(a.get('sourceLength', end))
        for source_at in np.arange(math.ceil(start/STEP)*STEP, end+1.e-6, STEP):
            local = float(np.interp(source_at, a['sourceStations'], a['stations']))
            found = [(b, _pair_at(a, b, local, traffic_side)) for b in partners]
            found = [(b, sample) for b, sample in found if sample is not None]
            if source_at < END_CLEARANCE or source_at > original_length-END_CLEARANCE:
                found = []
            if len(found) != 1:
                found = []
            if len(found) == 1:
                b, sample = found[0]
                # Mutual uniqueness rejects three parallel same-identity roads.
                reverse = [c for c in partner_graph[id(b)] if _pair_at(b, c, sample[3], traffic_side) is not None]
                if len(reverse) != 1 or reverse[0] is not a or str(a['sourceId']) >= str(b['sourceId']):
                    found = []
            if not found or (owner is not None and owner is not b):
                if len(run) > 1:
                    runs.append((owner, run))
                run = []; owner = None
            if found:
                owner = b; run.append(sample)
        if len(run) > 1:
            runs.append((owner, run))
        for b, samples in runs:
            if samples[-1][2]-samples[0][2] < MIN_RUN:
                continue
            line = LineString([sample[0] for sample in samples])
            # Authoritative mapped fragments/ends/gaps replace inference for pair.
            if any(line.distance(mapped[i]) < MAX_GAP*.5+1 for i in mapped_index.query(line, MAX_GAP*.5+1)):
                continue
            blocked = [obstacles[i] for i in obstacle_index.query(line) if obstacles[i].intersects(line)]
            for i in footprint_index.query(line):
                road = footprint_roads[i]
                if _level(road) == _level(a) and footprints[id(road)].intersects(line):
                    blocked.append(footprints[id(road)])
            valid = line
            for shape in blocked:
                if valid.is_empty:
                    break
                valid = valid.difference(shape)
            # A short surviving opening does not establish sustained separation.
            for segment in _parts(valid):
                if segment.length < MIN_RUN:
                    continue
                for owned in _phase_parts(segment, line, samples):
                    for clipped in _parts(owned.intersection(core)):
                        if clipped.length < 1:
                            continue
                        coords = list(clipped.coords); points = []; source_stations = []
                        along = np.array([line.project(Point(s[0])) for s in samples])
                        for x, z in coords:
                            distance = line.project(Point(x, z))
                            source_stations.append(round(float(np.interp(distance, along, [s[2] for s in samples])), 6))
                            points.append(dict(x=round(float(x), 6), y=round(float(np.interp(distance, along, [s[1] for s in samples])), 6), z=round(float(z), 6)))
                        # Identity is source-run based, independent of core clipping.
                        segment_station = float(np.interp(line.project(Point(owned.coords[0])), along, [s[2] for s in samples]))
                        identity = 'median:%s:%s:%d' % (a['sourceId'], b['sourceId'], round(segment_station*1000))
                        minx, minz, maxx, maxz = clipped.bounds
                        result.append(dict(id=identity, sourceWay=str(a['sourceId']), roadSourceId=str(a['sourceId']),
                            kind='guard_rail', material='metal', height=HEIGHT, width=WIDTH,
                            heightSource='game estimate', association='inferred opposing carriageway median',
                            provenance='game inference: unique mutual same-road pair; final paved gap 1.2–8m; >=40m overlap; not surveyed',
                            layer=int(a.get('layer', 0)), mapped=False, points=points, sourceStations=source_stations, sourceNodeIds=[],
                            startNodeId='', endNodeId='', startClipped=not Point(coords[0]).equals(Point(owned.coords[0])),
                            endClipped=not Point(coords[-1]).equals(Point(owned.coords[-1])),
                            minX=float(minx), minZ=float(minz), maxX=float(maxx), maxZ=float(maxz)))
    return sorted(result, key=lambda r: (r['id'], r['minX'], r['minZ']))
