"""Physical shoulders remain outside running lanes, with regional provenance."""
import unittest
import numpy as np
from shapely.geometry import LineString, Point
import road_layout
import lane_transitions

class MotorwayShoulderTests(unittest.TestCase):
    def motorway(self,tags=None,side='left',reverse=False,country='GB',width=10.):
        return road_layout.layout(dict({'highway':'motorway','lanes':'3'},**(tags or {})),width,side,reverse,country_code=country)

    def test_documented_uk_default_is_labelled_estimate(self):
        result=self.motorway()
        self.assertEqual((result['shoulderLeft'],result['shoulderRight']),(3.,0.))
        self.assertIn('UK motorway convention',result['shoulderSource'])
        self.assertIn('estimated 3 m',result['shoulderSource'])
        self.assertEqual((result['travelWidth'],result['width'],result['laneCount']),(10.,13.,3))

    def test_french_regional_classification_with_right_emergency_shoulder(self):
        for reverse in (False,True):
            result=self.motorway(side='right',reverse=reverse,country='FR')
            self.assertEqual((result['shoulderLeft'],result['shoulderRight']),(0.,3.))
            self.assertIn('FR motorway convention',result['shoulderSource'])
            self.assertIn('https://wiki.openstreetmap.org/',result['shoulderSource'])
        self.assertEqual(self.motorway({'lanes':'1'},side='right',country='FR')['width'],10.)
        self.assertEqual(self.motorway({'shoulder':'no'},side='right',country='FR')['width'],10.)
        self.assertEqual(self.motorway({'access:lanes':'yes|yes|variable'},side='right',country='FR')['width'],10.)

    def test_no_country_only_or_link_default(self):
        for country in ('','NL','US','CA','AU','NZ','JP','DE','AT','CH'):self.assertEqual(self.motorway(country=country)['width'],10.)
        self.assertEqual(road_layout.layout({'highway':'motorway_link'},4.,country_code='GB')['width'],4.)

    def test_explicit_absence_wins_even_over_conflicting_side_and_width(self):
        result=self.motorway({'shoulder':'no','shoulder:left':'yes','shoulder:left:width':'4'})
        self.assertEqual((result['width'],result['shoulderSource']),(10.,'mapped absence'))

    def test_unknown_or_smart_lane_metadata_does_not_gain_default(self):
        for tags in ({'shoulder':'unknown'},{'shoulder:left':'no'},{'shoulder:right':'no'},
                     {'access:lanes':'variable|yes|yes'},{'motor_vehicle:lanes':'variable|yes|yes'},
                     {'access:lanes:forward':'variable|yes|yes'},{'access:lanes:conditional':'yes @ (Mo-Fr 07:00-09:00)'},
                     {'active_traffic_management':'yes'},{'shoulder:conditional':'yes @ (night)'},
                     {'tunnel':'yes'},{'oneway':'no'}):
            with self.subTest(tags=tags):self.assertEqual(self.motorway(tags)['width'],10.)

    def test_explicit_separate_shoulder_beside_variable_lane(self):
        result=self.motorway({'shoulder':'right','access:lanes':'variable|yes|yes','shoulder:right:width':'2.5'})
        self.assertEqual((result['shoulderLeft'],result['shoulderRight'],result['laneCount']),(0.,2.5,3))
        self.assertTrue(result['hasVariableLane'])

    def test_variable_running_lane_is_not_duplicated(self):
        result=self.motorway({'shoulder':'no','access:lanes':'variable|yes|yes'})
        self.assertEqual((result['travelWidth'],result['width'],result['laneCount']),(10.,10.,3))

    def test_generic_yes_and_uk_default_follow_traffic_side_after_reversal(self):
        for side in ('left','right'):
            for reverse in (False,True):
                for tags in ({'shoulder':'yes'},{}):
                    result=self.motorway(tags,side,reverse)
                    self.assertEqual(result['shoulder'+side.title()],3.)
                    self.assertEqual(result['shoulder'+('Right' if side=='left' else 'Left')],0.)

    def test_explicit_side_widths_reverse_once(self):
        tags={'shoulder':'both','shoulder:left:width':'2.5','shoulder:right:width':'4'}
        for side in ('left','right'):
            result=self.motorway(tags,side,True)
            self.assertEqual((result['shoulderLeft'],result['shoulderRight'],result['roadCentreOffset']),(4.,2.5,-.75))

    def test_width_only_is_mapped_evidence_and_both_width_supported(self):
        result=self.motorway({'shoulder:left:width':'2.5'},country='')
        self.assertEqual((result['shoulderLeft'],result['shoulderRight']),(2.5,0.))
        result=self.motorway({'shoulder:width':'2.5'},country='')
        self.assertEqual((result['shoulderLeft'],result['shoulderRight']),(2.5,0.))
        result=self.motorway({'shoulder':'both','shoulder:both:width':'2.5'})
        self.assertEqual((result['shoulderLeft'],result['shoulderRight']),(2.5,2.5))

    def test_unpaved_shoulder_is_not_hard_asphalt(self):
        for surface in ('grass','gravel','unpaved','ground'):
            result=self.motorway({'shoulder':'yes','shoulder:surface':surface})
            self.assertEqual(result['width'],10.)
            self.assertIn('unpaved',result['shoulderSource'])

    def test_total_width_subtracts_shoulder_once(self):
        for key in ('width','width:carriageway'):
            result=self.motorway({key:'13','shoulder':'left','shoulder:width':'3'},width=13.)
            self.assertEqual((result['travelWidth'],result['width']),(10.,13.))

    def test_running_dimensions_do_not_shrink_for_estimated_shoulder(self):
        for tags in ({'width:effective':'10'},{'width:lanes':'3.5|3.5|3'}):
            result=self.motorway(dict(width='13',**tags),width=13.)
            self.assertEqual((result['travelWidth'],result['width']),(10.,13.))

    def test_two_way_yes_has_both_sides(self):
        for side in ('left','right'):
            result=self.motorway({'oneway':'no','shoulder':'yes'},side)
            self.assertEqual((result['shoulderLeft'],result['shoulderRight']),(3.,3.))

    def test_profile_and_footprint_separate_shoulders_from_guidance(self):
        for side in ('left','right'):
            for reverse in (False,True):
                for oneway in (False,True):
                    tags={'highway':'motorway','lanes':'3','oneway':('-1' if reverse else 'yes') if oneway else 'no','shoulder':'left','shoulder:width':'3'}
                    if not oneway:tags.update({'lanes:forward':'1','lanes:backward':'1','lanes:both_ways':'1'})
                    layout=road_layout.layout(tags,10.2,side,reverse)
                    xy=np.asarray([[0.,0.],[0.,500.]])
                    source=dict(sourceId='shoulder',originalXY=xy,originalNodeIds=[1,2],tags=tags,layout=layout,oneway=oneway,layer=0,bridge=False,tunnel=False,roundabout=False,speedMps=30.)
                    feature=dict(id='shoulder',sourceId='shoulder',category='road',xy=xy,line=LineString(xy),stations=np.asarray([0.,500.]),**layout)
                    narrow_tags=dict(tags,lanes='2');narrow_tags.pop('lanes:both_ways',None)
                    narrow=dict(source,sourceId='narrow',originalXY=np.asarray([[0.,-200.],[0.,0.]]),originalNodeIds=[0,1],tags=narrow_tags,layout=road_layout.layout(narrow_tags,6.8,side,reverse))
                    lane_transitions.apply_source_profiles([feature],[narrow,source],side)
                    self.assertIn('laneSections',feature)
                    section=road_layout.profile_at(feature,250.)
                    self.assertAlmostEqual(section['laneEdges'][-1]-section['laneEdges'][0],10.2)
                    self.assertAlmostEqual(section['pavedLeft'],section['laneEdges'][0]-layout['shoulderLeft'])
                    self.assertAlmostEqual(section['pavedRight'],section['laneEdges'][-1]+layout['shoulderRight'])
                    footprint=road_layout.paved_footprint(feature)
                    self.assertTrue(footprint.covers(Point(section['pavedLeft']+.1,250)))
                    self.assertFalse(footprint.covers(Point(section['pavedLeft']-.1,250)))

if __name__=='__main__':unittest.main()
