"""Independent exact-arithmetic acceptance for physical constraint reduction."""
from fractions import Fraction
import math
import unittest

from convex_extrema import hull_vertex_indices


def exact_turn(a, b, c):
    ax, ay, bx, by, cx, cy = map(Fraction.from_float, (*a, *b, *c))
    return (bx - ax) * (cy - ay) - (by - ay) * (cx - ax)


class ConvexExtremaExactness(unittest.TestCase):
    def assert_encloses_every_input(self, points):
        chosen = hull_vertex_indices(points)
        self.assertEqual(len(chosen), len(set(chosen)))
        hull = [points[i] for i in chosen]
        if len(hull) >= 3:
            for a, b in zip(hull, hull[1:] + hull[:1]):
                for point in points:
                    self.assertGreaterEqual(exact_turn(a, b, point), 0)
        return chosen

    def test_empty_single_and_duplicate_points(self):
        self.assertEqual(hull_vertex_indices([]), [])
        self.assertEqual(hull_vertex_indices([(3., 4.)]), [0])
        self.assertEqual(hull_vertex_indices([(3., 4.)] * 20), [0])

    def test_collinear_unsorted_duplicates_keep_extreme_original_indices(self):
        points = [(2., 5.), (0., 1.), (1., 3.), (3., 7.), (0., 1.)]
        self.assertEqual(set(hull_vertex_indices(points)), {1, 3})

    def test_overflowing_determinants_retain_full_hull(self):
        scale = 1.e300
        points = [(-scale, -scale), (scale, -scale), (scale, scale),
                  (-scale, scale), (0., 0.), (0., scale)]
        self.assertEqual(set(self.assert_encloses_every_input(points)), {0, 1, 2, 3})

    def test_underflowing_determinants_retain_full_hull(self):
        scale = 1.e-300
        points = [(0., 0.), (scale, 0.), (scale, scale),
                  (0., scale), (scale / 2, scale / 2)]
        self.assertEqual(set(self.assert_encloses_every_input(points)), {0, 1, 2, 3})

    def test_single_ulp_protrusions_remain_binding(self):
        points = [(0., 0.), (1., 1.), (2., math.nextafter(2., math.inf)),
                  (3., 3.), (4., 4.), (2., math.nextafter(2., -math.inf))]
        self.assertEqual(set(self.assert_encloses_every_input(points)), {0, 2, 4, 5})

    def test_nonfinite_physical_stations_are_refused(self):
        for invalid in (math.inf, -math.inf, math.nan):
            for point in ((invalid, 0.), (0., invalid)):
                with self.assertRaisesRegex(ValueError, 'Non-finite'):
                    hull_vertex_indices([(0., 0.), point])


if __name__ == '__main__':
    unittest.main()
