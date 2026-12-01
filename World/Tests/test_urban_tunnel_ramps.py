"""Retained tunnel-fork regression and finite global game-profile contracts."""
import copy,json,unittest
from pathlib import Path
from unittest.mock import patch
import numpy as np
import profile_safety,tunnel_profiles
from test_road_fallback import decode
from test_optional_areas import road


def fixture():
    fs=decode(json.loads((Path(__file__).parent/'Fixtures/monaco-road-physical-conflict.json').read_text())['features'])
    for f in fs:
        for key in ['xy','originalXY','stations','sourceStations','heights','raw']:
            if key in f:f[key]=np.asarray(f[key])
    return fs


class UrbanTunnelRamps(unittest.TestCase):
    def test_original_short_fork_refused_under_old_grade_envelope(self):
        with patch.object(profile_safety,'game_tunnel_ramp',return_value=False):
            with self.assertRaises(profile_safety.ProfileFitInfeasible):
                profile_safety.road_grades(fixture(),[],{},.75)

    def test_actual_five_roads_join_with_full_roof_and_headroom(self):
        fs=fixture();before=copy.deepcopy(fs)
        fit=profile_safety.road_grades(fs,[],{},.75)
        self.assertEqual(5,len(fs));self.assertEqual([f['id']for f in before],[f['id']for f in fs])
        self.assertTrue(fit['inferredTunnelRampSourceIds'])
        self.assertEqual(profile_safety.TUNNEL_RAMP_RECIPE,fit['tunnelRampRecipe'])
        self.assertIn('not surveyed',fit['profileQuality'])
        for f,old in zip(fs,before):
            self.assertEqual(old['tags'],f['tags'])
            for key in ['xy','originalXY','sourceStations','raw']:
                np.testing.assert_array_equal(old[key],f[key])
            self.assertEqual(old['tunnelClearance'],f['tunnelClearance'])
            self.assertLessEqual(float(np.max(np.abs(np.diff(f['heights'])/np.diff(f['stations'])))),profile_safety.grade_limit(f)+1.e-6)
        covers=tunnel_profiles.constraints(fs);self.assertTrue(covers)
        for cover in covers:
            self.assertGreaterEqual(tunnel_profiles.minimum_gap(cover),cover['lower']['tunnelClearance']+tunnel_profiles.ROOF_COVER_METRES-1.e-5)
        # Shared source-node heights remain one solver variable.
        from source_topology import sample_identity
        joins={}
        for f in fs:
            for i,h in enumerate(f['heights']):
                token=sample_identity(f,i)
                if token in joins:self.assertAlmostEqual(joins[token],float(h),places=6)
                joins[token]=float(h)

    def test_approximation_does_not_accept_impossible_clearance(self):
        fs=fixture()
        for f in fs:
            if f['tunnel']:f['tunnelClearance']=1000.
        with self.assertRaises(profile_safety.ProfileFitInfeasible):
            profile_safety.road_grades(fs,[],{},.75)

    def test_layer_changing_source_join_has_no_vertical_kink(self):
        fs=fixture();profile_safety.road_grades(fs,[],{},.75)
        incoming=next(f for f in fs if str(f['sourceId'])=='1327492344')
        outgoing=next(f for f in fs if str(f['sourceId'])=='80377817')
        from source_topology import sample_identity
        self.assertEqual(sample_identity(incoming,-1),sample_identity(outgoing,0))
        self.assertNotEqual(incoming['layer'],outgoing['layer'])
        a=float(incoming['stations'][-1]-incoming['stations'][-2])
        b=float(outgoing['stations'][1]-outgoing['stations'][0])
        before=float((incoming['heights'][-1]-incoming['heights'][-2])/a)
        after=float((outgoing['heights'][1]-outgoing['heights'][0])/b)
        self.assertLessEqual(abs(after-before)/((a+b)*.5),min(profile_safety.curvature_limit(incoming),profile_safety.curvature_limit(outgoing))+1.e-6)

    def test_protected_categories_and_explicit_source_numbers_keep_limits(self):
        f=road('ramp',[(0,0),(0,30)],nodes=[1,2]);f.update(kind='secondary',tunnel=True,bridge=False,roundabout=False,tags={})
        self.assertEqual(.35,profile_safety.grade_limit(f));self.assertEqual(.04,profile_safety.curvature_limit(f))
        for changes in [dict(category='rail'),dict(category='path'),dict(roundabout=True),dict(bridge=True),dict(kind='motorway'),dict(kind='trunk_link'),dict(kind='track'),dict(tags={'incline':'7 %'}),dict(tags={'ele':'22'})]:
            g=copy.deepcopy(f);g.update(changes);self.assertFalse(profile_safety.game_tunnel_ramp(g))
        f['tags']={'incline':'7 %'};self.assertEqual(.18,profile_safety.grade_limit(f));self.assertEqual(.0025,profile_safety.curvature_limit(f))

    def test_slow_access_curve_is_speed_scaled_and_bounded(self):
        f=road('link',[(0,0),(0,30)],nodes=[1,2]);f.update(kind='primary_link',tunnel=False,roundabout=False,tags={'highway':'primary_link','maxspeed':'50'})
        self.assertAlmostEqual(.004,profile_safety.curvature_limit(f))
        f['tags']['maxspeed']='30';self.assertAlmostEqual(.008,profile_safety.curvature_limit(f))
        f['tags']['maxspeed']='70';self.assertAlmostEqual(.0015,profile_safety.curvature_limit(f))

    def test_valid_targets_do_not_move_just_because_envelope_is_wider(self):
        f=road('valid',[(0,0),(0,40)],nodes=[1,2]);f.update(kind='secondary',tunnel=True,bridge=False,roundabout=False,tags={});before=f['heights'].copy()
        profile_safety.road_grades([f],[],{},.75)
        np.testing.assert_allclose(before,f['heights'],atol=1.e-8)


if __name__=='__main__':unittest.main()
