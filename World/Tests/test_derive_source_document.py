"""Keep the combined OSM document alive through the real derivation consumers."""
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import numpy as np

import build_map


class _IdentityTransform:
    def transform(self, x, z):
        return x, z


class _FlatElevation:
    def sample(self, points, kind='dtm'):
        return np.zeros(len(points), dtype=float)


def _way(identity, nodes, points, **tags):
    return dict(type='way', id=identity, nodes=nodes, tags=tags,
                geometry=[dict(lon=x, lat=z) for x, z in points])


class DeriveSourceDocument(unittest.TestCase):
    def test_lane_source_loop_preserves_document_for_controls_and_furniture(self):
        # An ordinary road is enough to enter the structural-shoulder source
        # loop. Its record must never replace the complete source document.
        rows = [
            _way(100, [1, 2, 3, 4, 5],
                 [(-40, 0), (-20, 0), (0, 0), (20, 0), (40, 0)],
                 highway='residential'),
            dict(type='node', id=2, lon=-20, lat=0,
                 tags={'highway': 'traffic_signals',
                       'traffic_signals:direction': 'forward'}),
            dict(type='node', id=3, lon=0, lat=0,
                 tags={'highway': 'stop', 'stop:direction': 'forward'}),
            dict(type='node', id=4, lon=20, lat=0,
                 tags={'highway': 'crossing', 'crossing': 'uncontrolled'}),
            _way(200, [21, 22], [(-30, 20), (30, 20)], railway='rail'),
            dict(type='node', id=21, lon=-30, lat=20,
                 tags={'railway': 'buffer_stop'}),
            _way(300, [31, 32], [(-20, 4), (20, 4)], barrier='guard_rail'),
        ]
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            (root / 'Sources').mkdir()
            (root / 'Sources/osm-area-complete.json').write_text(
                json.dumps(dict(elements=rows)), encoding='utf-8')
            # Flat numeric heights and an identity projection keep this a small
            # source-document integration test. Bypass the unrelated LP and
            # external canopy/raster acquisition; all three consumers are real.
            with patch.multiple(build_map, ROOT=root, ORIGIN=np.zeros(2),
                                BOUNDS=(-60., -40., 60., 40.), GRID_STEP=20.,
                                ROUTE_PLAN={'name': 'fixture', 'edges': []},
                                PROGRESS=None,
                                _last_progress=build_map._last_progress,
                                _progress_stage=build_map._progress_stage,
                                _progress_completed=build_map._progress_completed,
                                _progress_total=build_map._progress_total), \
                    patch.object(build_map, 'Elevation', _FlatElevation), \
                    patch.object(build_map.Transformer, 'from_crs',
                                 return_value=_IdentityTransform()), \
                    patch.object(build_map.profile_safety, 'road_grades',
                                 return_value={'testFixture': 'flat; LP omitted'}), \
                    patch.object(build_map.canopy, 'derive', return_value=([], {})):
                model, _, _ = build_map.derive()

        road = next(f for f in model['features'] if f['sourceId'] == '100')
        controls = {c['id']: c for c in road['controls']}
        self.assertEqual(set(controls), {
            '100:2:1:traffic_signals', '100:3:1:stop',
            '100:4:1:crossing', '100:4:-1:crossing'})
        signal = controls['100:2:1:traffic_signals']
        self.assertEqual(signal['group'], '2')
        self.assertEqual(signal['signalApproach'], signal['id'])
        self.assertFalse(signal['signalSecondary'])
        self.assertFalse(signal['signalStopOnly'])
        self.assertEqual(controls['100:3:1:stop']['kind'], 'stop')
        self.assertEqual(controls['100:4:1:crossing']['kind'], 'crossing')

        mapped_buffer = next(b for b in model['railwayBuffers']
                             if b['id'] == 'buffer:21')
        self.assertTrue(mapped_buffer['mapped'])
        self.assertEqual(mapped_buffer['x'], -30.)
        self.assertTrue(model['mappedBarriers'])
        self.assertTrue(any(b['sourceWay'] == '300' and b['mapped']
                            and b['roadSourceId'] == '100'
                            for b in model['mappedBarriers']))


if __name__ == '__main__':
    unittest.main()
