"""Shared horizontal sampling contract, in game metres.

Acquisition encloses probes, not just clipped centre lines. Native providers
must additionally retain their interpolation pixel support after projection.
Changing these limits changes the numeric generator identity.
"""
import numpy as np

MAX_FEATURE_WIDTH = 25.
PROFILE_WIDTH_FRACTION = .24
PROFILE_WIDTH_LIMIT = 6.
WATER_CHANNEL_FRACTION = .45
PORTAL_DISTANCES = np.arange(6., 33., 2.)
PORTAL_WINDOW_RADIUS = 48.
# All current consumers: road/rail/path cross profiles, water channel widths,
# terrain grid boundary vertices, and in-envelope building/scenery probes.
CONTEXT_PROBE_RADIUS = max(PROFILE_WIDTH_FRACTION * PROFILE_WIDTH_LIMIT,
                           WATER_CHANNEL_FRACTION * MAX_FEATURE_WIDTH)


def expand(bounds, radius):
    west, south, east, north = bounds
    return [west-radius, south-radius, east+radius, north+radius]


def profile_offsets(width):
    return np.array([-1., 0., 1.]) * PROFILE_WIDTH_FRACTION * min(width, PROFILE_WIDTH_LIMIT)


def water_offsets(width):
    return np.linspace(-WATER_CHANNEL_FRACTION, WATER_CHANNEL_FRACTION, 5) * width


def is_tunnel(tags, category):
    return (tags.get('tunnel', 'no') not in ('no', 'false', '0') or
            category == 'rail' and (tags.get('location') == 'underground' or
            tags.get('railway') == 'subway' and tags.get('tunnel') != 'no' and
            negative_layer(tags)))


def negative_layer(tags):
    # The builder resolves imperfect/multivalue OSM layers; importing lazily
    # preserves exactly that rule without a module initialization cycle.
    from build_map import osm_layer
    return osm_layer(tags) < 0


def portal_probes(coordinates, end, adjacent):
    outward = coordinates[end] - coordinates[adjacent]
    outward = outward / max(1.e-8, np.linalg.norm(outward))
    return coordinates[end] + PORTAL_DISTANCES[:, None] * outward


def complete_source_profile(tags, category):
    """Rail and bridge planning keeps complete source ways before publication.

    Clipping rails to an area halo can hide a real stacked crossing just beyond
    that halo while the fit commits connected tracks inside the core. Sampling
    acquisition and numeric extraction must retain the same complete corridors.
    Terrain/building/scenery grids remain bounded to the regular area context.
    """
    return category == 'rail' or (category in ('road','path') and
        tags.get('bridge', 'no') not in ('no', 'false', '0'))


def selected_profile(source_line, envelope, way):
    """Use the same admission geometry for acquisition and numeric extraction.

    A source-connected bridge approach can be outside the regular halo. If
    that admitted approach is a complete rail/bridge profile, its entire
    sampling corridor is needed, not just the short connection window.
    """
    from shapely.geometry import box
    clipped=source_line.intersection(envelope)
    for window in way.get('_bridgeApproachWindows',[]):
        clipped=clipped.union(source_line.intersection(box(*window)))
    return clipped
