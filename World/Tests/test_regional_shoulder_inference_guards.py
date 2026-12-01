"""Inference-only GB/FR safety gates; unknown is not a shoulder termination."""
import unittest
import road_layout


class RegionalShoulderInferenceGuardTests(unittest.TestCase):
    def layout(self, country, extra=None, reverse=False):
        tags=dict(highway='motorway',lanes='2',oneway='-1' if reverse else 'yes')
        tags.update(extra or {})
        return road_layout.layout(tags,6.8,'left' if country=='GB' else 'right',reverse,country)

    def test_ordinary_policy_and_normalized_reversal_are_preserved(self):
        for country in ('GB','FR'):
            for reverse in (False,True):
                result=self.layout(country,reverse=reverse)
                outside='Left' if country=='GB' else 'Right'
                self.assertEqual(result['shoulder'+outside],3.)
                self.assertIn('motorway convention',result['shoulderSource'])
                self.assertEqual(result['travelWidth'],6.8)
        self.assertEqual(self.layout('FR',{'lanes':'1'})['shoulderRight'],0.)
        self.assertEqual(self.layout('GB',{'lanes':'1'})['shoulderLeft'],3.)

    def test_exceptional_contexts_refuse_only_estimate_preserve_unknown(self):
        cases=[{'bridge':'yes'},{'bridge':'viaduct'},{'bridge:structure':'beam'},
               {'tunnel':'yes'},{'tunnel:construction':'yes'},{'covered':'yes'},
               {'elevated':'yes'},{'indoor':'yes'},{'ford':'yes'},
               {'layer':'1'},{'location':'underground'},{'man_made':'bridge'},
               {'constrained':'yes'},{'narrow':'yes'},{'surface':'gravel'},
               {'shoulder_running':'yes'},{'hard_shoulder_running':'yes'},
               {'lane_control':'unknown'},{'active_traffic_management':'yes'},
               {'oneway:conditional':'yes @ (night)'},
               {'access:conditional':'no @ (night)'},
               {'motor_vehicle:lanes:conditional':'yes @ (night)'},
               {'access:lanes':'yes|variable'}]
        for country in ('GB','FR'):
            for extra in cases:
                with self.subTest(country=country,extra=extra):
                    result=self.layout(country,extra)
                    self.assertEqual((result['shoulderLeft'],result['shoulderRight']),(0.,0.))
                    self.assertFalse(result['shoulderLeftKnown'])
                    self.assertFalse(result['shoulderRightKnown'])
                    self.assertEqual(result['shoulderSource'],'unmapped')
                    for reverse in (False,True):
                        mapped=self.layout(country,dict(extra,shoulder='both',**{'shoulder:both:width':'2'}),reverse)
                        self.assertEqual((mapped['shoulderLeft'],mapped['shoulderRight']),(2.,2.))
                        self.assertIn('mapped width',mapped['shoulderSource'])
                        self.assertNotIn('inferred',mapped['shoulderSource'])

    def test_total_width_conflict_refuses_estimate_using_all_known_dimensions(self):
        cases=[{'width':'7','width:effective':'6.8'},
               {'width:carriageway':'7','width:lanes':'3.4|3.4'},
               {'width':'10','width:carriageway':'7','width:effective':'6.8'},
               {'width':'9','width:effective':'6','width:lanes':'3.4|3.4'},
               {'width':'7'}]
        for country in ('GB','FR'):
            for extra in cases:
                with self.subTest(country=country,extra=extra):
                    result=self.layout(country,extra)
                    self.assertEqual((result['shoulderLeft'],result['shoulderRight']),(0.,0.))
                    self.assertFalse(result['shoulderLeftKnown'])
                    self.assertFalse(result['shoulderRightKnown'])
            fit=self.layout(country,{'width':'9.8','width:effective':'6.8'})
            self.assertAlmostEqual(fit['width'],9.8)
            self.assertAlmostEqual(fit['travelWidth'],6.8)
            mapped=self.layout(country,{'width':'7','width:effective':'6.8','shoulder':'both','shoulder:both:width':'2'})
            self.assertEqual((mapped['shoulderLeft'],mapped['shoulderRight']),(2.,2.))

    def test_explicit_absence_unknown_and_partial_mapping_remain_authoritative(self):
        for country in ('GB','FR'):
            absent=self.layout(country,{'shoulder':'no','shoulder:left:width':'4'})
            self.assertEqual(absent['shoulderSource'],'mapped absence')
            self.assertEqual((absent['shoulderLeft'],absent['shoulderRight']),(0.,0.))
            unknown=self.layout(country,{'shoulder':'unknown'})
            self.assertFalse(unknown['shoulderLeftKnown'])
            self.assertFalse(unknown['shoulderRightKnown'])
            partial=self.layout(country,{'bridge':'yes','shoulder:left:width':'2.5'},True)
            self.assertEqual((partial['shoulderLeft'],partial['shoulderRight']),(0.,2.5))
            self.assertFalse(partial['shoulderLeftKnown'])
            self.assertTrue(partial['shoulderRightKnown'])

    def test_negative_structure_flags_and_unrelated_speed_condition_allow_estimate(self):
        for country in ('GB','FR'):
            result=self.layout(country,{'bridge':'no','tunnel':'false','layer':'0','maxspeed:conditional':'60 @ (wet)'})
            self.assertEqual(result['width'],9.8)


if __name__=='__main__':unittest.main()
