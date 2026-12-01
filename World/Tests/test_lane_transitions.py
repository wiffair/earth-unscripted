import math
import unittest
from lane_transitions import Choice, infer_added_side, placement_edges, plan


def section(lanes, oneway=True):
    return dict(laneCount=lanes, travelWidth=lanes*3.4, oneway=oneway)


class LaneTransitionPlanTests(unittest.TestCase):
    def test_one_sided_through_centres_stay_exact_for_every_station(self):
        for side in ('left', 'right'):
            for extra in (1, 2):
                p=plan(section(2),section(2+extra),Choice(side,'test'),30,1000)
                for tick in range(101):
                    edges=p.sample(p.length*tick/100)
                    self.assertEqual(len(edges),p.wide_lanes+1)
                    self.assertTrue(all(b>=a for a,b in zip(edges,edges[1:])))
                    for original,continuing in p.through_lane_map:
                        centre=(edges[continuing]+edges[continuing+1])*.5
                        self.assertAlmostEqual(centre,-3.4+(original+.5)*3.4)

    def test_addition_and_drop_share_the_same_complete_profile(self):
        p=plan(section(2),section(3),Choice('left','test'),30,1000)
        outbound=[p.sample(p.length*t/20) for t in range(21)]
        inbound=[p.sample(p.length*(20-t)/20) for t in range(21)]
        self.assertEqual(outbound,list(reversed(inbound)))
        self.assertAlmostEqual(outbound[0][-1]-outbound[0][0],6.8)
        self.assertAlmostEqual(outbound[-1][-1]-outbound[-1][0],10.2)

    def test_divided_road_fallback_preserves_local_median(self):
        for kind in ('motorway','motorway_link','trunk'):
            for side in ('left','right'):
                c=infer_added_side(section(2),section(3),{},dict(highway=kind),side)
                self.assertEqual(c.side,side)
                self.assertIn('inferred',c.source)

    def test_turn_lane_evidence_overrides_traffic_side(self):
        for side,turn in [('left','left|through|through'),('right','through|through|right')]:
            c=infer_added_side(section(2),section(3),{}, {'turn:lanes':turn},'right' if side=='left' else 'left')
            self.assertEqual(c.side,side)
            self.assertIn('mapped',c.source)

    def test_merge_lane_evidence_identifies_dropped_edge(self):
        for side,turn in [('left','merge_to_right|through|through'),('right','through|through|merge_to_left')]:
            self.assertEqual(infer_added_side(section(2),section(3),{}, {'turn:lanes':turn}).side,side)

    def test_mapped_placement_anchors_absolute_lane_centres(self):
        a={'placement':'right_of:1'};b={'placement':'right_of:2'}
        c=infer_added_side(section(2),section(3),a,b)
        self.assertEqual(c.side,'left')
        p=plan(section(2),section(3),c,20,1000)
        for d in (0,p.length*.5,p.length):
            edges=p.sample(d)
            for original,continuing in p.through_lane_map:
                self.assertAlmostEqual((edges[continuing]+edges[continuing+1])*.5,(-1.7,1.7)[original])

    def test_off_centre_mapped_reference_is_preserved(self):
        c=infer_added_side(section(2),section(3),{'placement':'left_of:1'},{'placement':'left_of:1'})
        self.assertEqual(c.side,'right')
        p=plan(section(2),section(3),c,20,1000)
        for d in (0,p.length*.5,p.length):
            edges=p.sample(d)
            self.assertAlmostEqual(edges[0],0)
            self.assertAlmostEqual((edges[0]+edges[1])*.5,1.7)
            self.assertAlmostEqual((edges[1]+edges[2])*.5,5.1)

    def test_reversed_source_placement_flips_geometric_edge(self):
        a={'placement':'right_of:1'};b={'placement':'right_of:2'}
        self.assertEqual(infer_added_side(section(2),section(3),a,b,reversed_way=True).side,'right')
        edges=placement_edges({'placement':'left_of:1'},10.2,3,True)
        self.assertEqual(edges,tuple(-v for v in reversed(placement_edges({'placement':'left_of:1'},10.2,3))))

    def test_invalid_or_transition_placement_is_not_invented(self):
        for value in ('transition','middle_of:7','left_of:0','garbage'):
            self.assertIsNone(placement_edges({'placement':value},6.8,2))

    def test_conflicting_mapped_placement_is_unresolved(self):
        c=infer_added_side(section(2),section(3),{'placement':'middle_of:1'},{'placement':'right_of:2'})
        self.assertEqual(c.side,'unresolved')
        with self.assertRaises(ValueError):plan(section(2),section(3),c,20,1000)

    def test_true_centre_turn_lane_expands_only_between_directions(self):
        c=infer_added_side(section(2,False),section(3,False),{}, {'lanes:both_ways':'1'})
        self.assertEqual(c.side,'centre')
        p=plan(section(2,False),section(3,False),c,20,1000)
        initial=p.sample(0);final=p.sample(p.length)
        self.assertAlmostEqual(initial[1],initial[2])
        self.assertAlmostEqual(final[2]-final[1],3.4)
        self.assertEqual(p.through_lane_map,((0,0),(1,2)))
        for edge in (0,2):self.assertAlmostEqual(final[edge+1]-final[edge],3.4)

    def test_balanced_mapped_directional_additions_keep_inner_lanes(self):
        c=infer_added_side(section(2,False),section(4,False),{'lanes:forward':'1','lanes:backward':'1'},{'lanes:forward':'2','lanes:backward':'2'})
        self.assertEqual(c.side,'balanced');p=plan(section(2,False),section(4,False),c,20,1000)
        for d in (0,p.length*.25,p.length):
            edges=p.sample(d)
            self.assertAlmostEqual((edges[1]+edges[2])*.5,-1.7)
            self.assertAlmostEqual((edges[2]+edges[3])*.5,1.7)

    def test_unknown_two_way_odd_change_does_not_choose_arbitrary_edge(self):
        c=infer_added_side(section(2,False),section(3,False),{}, {})
        self.assertEqual(c.side,'unresolved')

    def test_insufficient_length_or_nonfinite_input_is_refused(self):
        for length in (0,10,30):
            with self.assertRaises(ValueError):plan(section(2),section(3),Choice('left','test'),30,length)
        for value in (math.nan,math.inf):
            with self.assertRaises(ValueError):plan(section(2),section(3),Choice('left','test'),value,1000)
        p=plan(section(2),section(3),Choice('left','test'),20,1000)
        with self.assertRaises(ValueError):p.sample(math.nan)

    def test_taper_slopes_start_and_end_smoothly(self):
        p=plan(section(2),section(3),Choice('left','test'),30,1000)
        epsilon=.001
        self.assertLess(abs(p.sample(epsilon)[0]-p.sample(0)[0])/epsilon,.00001)
        self.assertLess(abs(p.sample(p.length)[0]-p.sample(p.length-epsilon)[0])/epsilon,.00001)

    def test_narrow_lane_or_opposite_direction_boundary_is_refused(self):
        wide=section(3);wide['travelWidth']=8
        with self.assertRaises(ValueError):plan(section(2),wide,Choice('left','test'),20,1000)
        self.assertEqual(infer_added_side(section(2),section(3,False),{},{}).side,'unresolved')
