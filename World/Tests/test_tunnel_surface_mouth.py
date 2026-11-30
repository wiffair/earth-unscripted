"""Same source-node portal mouth cannot be both pavement and a stacked roof."""
import unittest
import numpy as np
from shapely.geometry import LineString
import build_map
import source_topology
import tunnel_profiles
import profile_safety


def road(identity,xy,nodes,kind,tunnel=False):
    original=np.array(xy,dtype=float);line=LineString(original);stations,points=build_map.line_samples(line)
    tags=dict(highway=kind,name='Source mouth fixture')
    if tunnel:tags['tunnel']='yes'
    return dict(id=identity,sourceId=identity,category='road',kind=kind,tags=tags,layer=0,tunnel=tunnel,bridge=False,roundabout=False,width=5.2 if tunnel else 4.,tunnelClearance=5.1,originalXY=original,originalNodeIds=nodes,xy=points,stations=stations,heights=np.zeros(len(stations)),raw=np.zeros(len(stations)),line=line,surfaceLine=line,sourceNodeIds=source_topology.point_identities(identity,original,nodes,points))


class TunnelSurfaceMouth(unittest.TestCase):
    def features(self,shared=True):
        # The covered way ends at an interior node on a curving surface way.
        # Their parallel width overlap extends beyond the old tiny join circle.
        return [road('covered',[(0,-66),(-2,-37),(-10,0)],[1,2,3],'motorway_link',True),
                road('surface',[(-13,-16),(-10,0),(-14,27)],[4,3 if shared else 30,5],'service')]

    def test_interior_source_node_is_a_surface_portal(self):
        features=self.features();tunnel_profiles.plan(features)
        self.assertEqual(features[0]['surfacePortals'],[False,True])

    def test_exact_numeric_mouth_has_no_contradictory_roof(self):
        features=self.features();connections=profile_safety.junction_connections(features)
        self.assertEqual(len(connections),1)
        covers=tunnel_profiles.constraints(features)
        self.assertFalse(covers)
        fitted=profile_safety.road_grades(features,[],{},.75)
        self.assertGreater(fitted['junctionMouthSamples'],0)

    def test_same_coordinates_without_source_connection_keep_roof(self):
        self.assertTrue(tunnel_profiles.constraints(self.features(False)))

    def test_real_later_crossing_outside_connected_mouth_keeps_roof(self):
        covered=road('covered',[(0,-100),(0,0)],[1,3],'motorway_link',True)
        surface=road('surface',[(0,0),(50,0),(50,-80),(-20,-80)],[3,4,5,6],'service')
        covers=tunnel_profiles.constraints([covered,surface]);self.assertTrue(covers)
        self.assertTrue(any(np.any(c['lowerStations']<40) for c in covers))

    def bridge_portal(self,shared=True):
        tunnel=road('tunnel',[(0,0),(32,-115)],[10,11],'service',True)
        main=road('main',[(-15,43),(-1.5,4.1),(0,0)],[12,13,10],'service')
        branch=road('branch',[(-1.5,4.1),(6.5,2.0),(18.,2.5)],[13 if shared else 130,14,15],'service')
        for feature in (main,branch):feature.update(bridge=True,layer=1)
        return [tunnel,main,branch]

    def test_portal_join_split_again_on_bridge_uses_actual_junction_mouth(self):
        features=self.bridge_portal();covers=tunnel_profiles.constraints(features)
        self.assertFalse(any(c['lower']['id']=='tunnel' and c['upper']['id']=='branch' for c in covers))
        self.assertGreater(profile_safety.road_grades(features,[],{},.75)['junctionMouthSamples'],0)

    def test_nearby_bridge_without_actual_source_join_still_has_roof(self):
        covers=tunnel_profiles.constraints(self.bridge_portal(False))
        self.assertTrue(any(c['lower']['id']=='tunnel' and c['upper']['id']=='branch' for c in covers))

    def rail_portal(self,exposed=True,crossing=False,bridge=False):
        rail=road('rail',[(0,0),(-100,0)],[1,2],'service',True)
        rail.update(category='rail',kind='rail',layer=-1,width=4.2,surfacePortals=[exposed,False])
        rail['tags'].update(railway='rail',layer='-1')
        upper=road('upper',[(1,-10),(-1,10)] if crossing else [(-.2,-1.8),(20,-1.8)],[10,11],'service')
        if bridge:upper.update(bridge=True,layer=1)
        return [rail,upper]

    def test_adjacent_pavement_lip_is_not_a_roof_over_exposed_rail_portal(self):
        self.assertFalse(tunnel_profiles.constraints(self.rail_portal()))

    def test_real_road_centreline_crossing_at_rail_portal_keeps_clearance(self):
        self.assertTrue(tunnel_profiles.constraints(self.rail_portal(crossing=True)))

    def test_explicit_upper_bridge_keeps_clearance_at_rail_portal(self):
        self.assertTrue(tunnel_profiles.constraints(self.rail_portal(bridge=True)))

    def test_unexposed_bore_keeps_adjacent_overhead_pavement(self):
        self.assertTrue(tunnel_profiles.constraints(self.rail_portal(exposed=False)))

    def covered_fork(self, shared=True, remote=False):
        main=road('main',[(0,-100),(0,-4),(0,0)],[1,2,3],'service',True)
        branch=road('branch',[(-30,-4),(0,-4)],[4,2],'service',True)
        surface=road('surface',[(0,0),(0,8),(-40,8),(-40,-4),(-20,-4)] if remote else [(0,0),(-15,-10)],
                     [3 if shared else 30,5,6,7,8] if remote else [3 if shared else 30,5],'service')
        for covered in (main,branch):
            covered['layer']=-1;covered['tags']['layer']='-1'
        return [main,branch,surface]

    def test_branch_inside_real_portal_inherits_its_numeric_junction_mouth(self):
        features=self.covered_fork()
        self.assertTrue(any(a['id']=='main' or b['id']=='main' for a,b,_,_ in profile_safety.junction_connections(features)))
        covers=tunnel_profiles.constraints(features)
        self.assertFalse(any(c['lower']['id']=='branch' and c['upper']['id']=='surface' for c in covers))
        self.assertGreater(profile_safety.road_grades(features,[],{},.75)['junctionMouthSamples'],0)

    def test_disconnected_surface_above_covered_fork_keeps_roof(self):
        self.assertTrue(any(c['lower']['id']=='branch' and c['upper']['id']=='surface'
                            for c in tunnel_profiles.constraints(self.covered_fork(False))))

    def test_covered_portal_fork_retains_remote_overhead_pavement(self):
        covers=tunnel_profiles.constraints(self.covered_fork(remote=True))
        self.assertTrue(any(c['lower']['id']=='branch' and c['upper']['id']=='surface' for c in covers))

    def converging_bores(self, bridge=False, coincident=False):
        lower=road('lower',[(0,0),(0,130)],[1,2],'tertiary',True)
        lower.update(width=6.8,layer=-1);lower['tags']['layer']='-1'
        upper=road('upper',[(0,0),(0,120)] if coincident else [(5.5,0),(-2,120)],[3,4],'service',not bridge)
        if bridge:upper.update(bridge=True,layer=1)
        return [lower,upper]

    def test_later_crossing_does_not_roof_remote_parallel_ribbons(self):
        covers=tunnel_profiles.constraints(self.converging_bores())
        self.assertTrue(covers)
        stations=np.concatenate([c['lowerStations'] for c in covers])
        self.assertGreater(stations.min(),40.)
        self.assertLess(stations.min(),85.)
        self.assertGreater(stations.max(),85.)

    def test_explicit_upper_bridge_retains_full_overlapping_widths(self):
        covers=tunnel_profiles.constraints(self.converging_bores(bridge=True))
        self.assertTrue(covers)
        self.assertLess(min(c['lowerStations'].min() for c in covers),10.)

    def test_coincident_stacked_bores_retain_complete_roof(self):
        covers=tunnel_profiles.constraints(self.converging_bores(coincident=True))
        self.assertTrue(covers)
        self.assertLess(min(c['lowerStations'].min() for c in covers),1.)
        self.assertGreater(max(c['lowerStations'].max() for c in covers),115.)

    def fixed_roof_fit(self, gap):
        features=self.converging_bores(coincident=True)
        fixed=[(f['id'],float(s),0. if f['id']=='lower' else gap) for f in features for s in (0.,f['stations'][-1])]
        fitted=profile_safety.road_grades(features,[],{},.75,fixed)
        self.assertTrue(all(tunnel_profiles.minimum_gap(c)>=5.45-1e-7 for c in tunnel_profiles.constraints(features)))
        return fitted

    def test_optional_fit_buffer_cannot_reject_full_physical_roof_envelope(self):
        fitted=self.fixed_roof_fit(5.46)
        self.assertEqual(fitted['appliedRoofFitGuardMetres'],0.)
        self.assertEqual(fitted['physicalRoofAllowanceMetres'],.35)

    def test_extra_buffer_retained_when_feasible(self):
        self.assertEqual(self.fixed_roof_fit(5.5)['appliedRoofFitGuardMetres'],.02)

    def test_physical_roof_shortfall_still_fails_even_above_publication_minimum(self):
        with self.assertRaises(profile_safety.ProfileFitInfeasible):self.fixed_roof_fit(5.44)

if __name__=='__main__':unittest.main()
