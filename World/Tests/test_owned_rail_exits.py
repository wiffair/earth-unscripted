"""A diagonal admission must preserve the real exit of an owned rail profile."""
import copy
import json
from pathlib import Path
import unittest

import numpy as np
from shapely.geometry import LineString, Point, box

from area_pipeline import fit_neighbour_profiles, railway_context_anchors
from profile_safety import ProfileFitInfeasible, road_grades


class OwnedRailExits(unittest.TestCase):
    def fixture(self):
        data = json.loads((Path(__file__).parent / 'Fixtures' /
                           'san-francisco-muni-owned-exit.json').read_text())
        xy = np.array(data['xy'])
        feature = dict(id=data['wayId'], sourceId=data['wayId'], category='rail',
                       xy=xy, line=LineString(xy), sourceNodeIds=data['sourceNodeIds'],
                       stations=np.r_[0., np.cumsum(np.linalg.norm(np.diff(xy, axis=0), axis=1))])
        return feature, data['old'], data['newCore']

    def test_diagonal_fragment_outside_new_core_keeps_its_owned_context(self):
        feature, old, model = self.fixture()
        self.assertLess(feature['line'].bounds[2], model['coreMinX'])
        anchors = railway_context_anchors([feature], [old], model)
        self.assertTrue(anchors, 'The connected planning halo cannot forget an owned rail fragment')
        for _, station, _ in anchors:
            point = feature['line'].interpolate(station)
            self.assertLessEqual(point.x, old['coreMaxX'] + 1.e-7)
            self.assertLessEqual(point.y, old['coreMaxZ'] + 1.e-7)

    def test_actual_non_grid_exit_is_pinned_to_delivered_profile(self):
        feature, old, model = self.fixture()
        point = feature['line'].intersection(LineString([[-1000., 0.], [1000., 0.]]))
        station = feature['line'].project(point)
        self.assertGreater(abs(station / 32. - round(station / 32.)), .01)
        matches = [height for _, at, height in railway_context_anchors([feature], [old], model)
                   if abs(at - station) < 1.e-7]
        self.assertEqual(len(matches), 1)
        previous = old['features'][0]['points']
        xy = np.array([[p['x'], p['z']] for p in previous])
        distances = np.r_[0., np.cumsum(np.linalg.norm(np.diff(xy, axis=0), axis=1))]
        expected = np.interp(LineString(xy).project(Point(point)), distances, [p['y'] for p in previous])
        self.assertAlmostEqual(matches[0], expected, places=9)

    def test_impossible_owned_rail_context_cannot_be_dropped_to_obtain_pass(self):
        feature, old, model = self.fixture()
        def fit(anchors):
            if anchors:
                raise ProfileFitInfeasible('Owned track profile conflicts with new physical model')
            return {'unjustifiedPass': True}
        with self.assertRaises(ProfileFitInfeasible):
            fit_neighbour_profiles([feature], [old], model, fit, {(-1, -1)})

    def test_actual_bart_owned_shape_survives_the_neighbour_planning_fit(self):
        data = json.loads((Path(__file__).parent / 'Fixtures' /
                           'san-francisco-bart-owned-profile.json').read_text())
        feature, old, model = data['feature'], data['old'], data['newCore']
        before = copy.deepcopy(old)
        for key in ('xy', 'originalXY', 'stations', 'raw', 'heights'):
            feature[key] = np.array(feature[key])
        feature['line'] = feature['surfaceLine'] = LineString(feature['xy'])
        result, _, _, _ = fit_neighbour_profiles(
            [feature], [old], model,
            lambda fixed: road_grades([feature], [], {}, .75, fixed), {(-1, -1)})
        previous = old['features'][0]['points']
        xy = np.array([[p['x'], p['z']] for p in previous])
        line = LineString(xy)
        stations = np.r_[0., np.cumsum(np.linalg.norm(np.diff(xy, axis=0), axis=1))]
        core = box(old['coreMinX'], old['coreMinZ'], old['coreMaxX'], old['coreMaxZ'])
        errors = [abs(height - np.interp(line.project(Point(point)), stations,
                                        [p['y'] for p in previous]))
                  for point, height in zip(feature['xy'], feature['heights'])
                  if core.covers(Point(point)) and line.distance(Point(point)) < .015]
        self.assertGreater(len(errors), 100)
        # Preserve the existing1mm fit tolerance at actual profile vertices.
        # Sparse planning previously changed this owned shape by16mm.
        self.assertLessEqual(max(errors), .00101)
        self.assertLessEqual(result['maximumCurvatureRatio'], 1.002)
        self.assertEqual(old, before)


if __name__ == '__main__':
    unittest.main()
