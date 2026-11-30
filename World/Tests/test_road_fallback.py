import copy,json,unittest
from pathlib import Path
import numpy as np
from scipy.sparse import csr_matrix
from shapely import wkt
from shapely.geometry import LineString
import road_fallback,profile_safety,optional_areas,road_layout
from test_optional_areas import road


def decode(value):
    if isinstance(value,dict)and '__wkt__'in value:return wkt.loads(value['__wkt__'])
    if isinstance(value,dict):return {k:decode(v)for k,v in value.items()}
    if isinstance(value,list):return [decode(v)for v in value]
    return value


class RoadFallback(unittest.TestCase):
    def test_impossible_shared_node_clearance_closes_only_implicated_source_ways(self):
        # A shared same-floor node cannot also have full vehicle clearance
        # above itself. No finite grade approximation can repair this source
        # contradiction; the reported-closure fallback must remain available.
        fs=[road('upper',[(0,0),(20,0)],nodes=[1,2]),
            road('lower',[(0,0),(0,20)],nodes=[1,3])]
        crossing=dict(upper='upper',lower='lower',upperStation=0.,lowerStation=0.,required=4.3)
        bystander=road('unrelated',[(1000,1000),(1000,1040)],nodes=[9001,9002])
        fs.append(bystander);before={f['id']:copy.deepcopy(f['tags'])for f in fs}
        with self.assertRaises(profile_safety.ProfileFitInfeasible)as caught:
            profile_safety.road_grades(fs,[crossing],{},.75)
        error=caught.exception
        self.assertEqual({f['sourceId']for f in fs if f is not bystander},set(error.optional_source_ids))
        self.assertGreater(error.witness_rows,0)
        self.assertEqual({'unresolved-road'},set(error.map_issue_certificate['selectedComponentKinds'].values()))
        self.assertEqual(before,{f['id']:f['tags']for f in fs})
        self.assertGreater(profile_safety.road_grades([bystander],[],{},.75)['nodes'],0)

    def test_short_service_connector_is_closed_before_the_main_road_and_survivors_refit(self):
        main=road('main',[(0,0),(6,0),(40,0)],nodes=[1,2,3])
        main['kind']='tertiary';main['tags']={'highway':'tertiary'}
        connector=road('connector',[(0,0),(6,0)],nodes=[1,2])
        bystander=road('unrelated',[(1000,0),(1040,0)],nodes=[101,102])
        fs=[main,connector,bystander];before=copy.deepcopy(fs)
        crossing=dict(upper='main',lower='connector',upperStation=0.,lowerStation=0.,required=4.3)
        with self.assertRaises(profile_safety.ProfileFitInfeasible)as caught:
            profile_safety.road_grades(fs,[crossing],{},.75)
        error=caught.exception
        self.assertEqual(['connector'],error.optional_source_ids)
        audit=error.map_issue_certificate
        self.assertEqual({'connector','main'},set(audit['conflictingSourceIds']))
        self.assertEqual(1,audit['selectedSourceCount']);self.assertAlmostEqual(6.,audit['selectedLengthMetres'])
        self.assertEqual([0.,0.,6.,0.],audit['selectedBoundsMetres'])
        self.assertEqual('short-service-connector-first',audit['selectionPolicy'])
        survivors=[f for f in before if f['sourceId'] not in error.optional_source_ids]
        result=profile_safety.road_grades(survivors,[],{},.75)
        self.assertGreater(result['nodes'],0)
        self.assertEqual({'main','unrelated'},{f['sourceId']for f in survivors})

    def test_connector_preference_does_not_bypass_complete_witness_bounds(self):
        main=road('main',[(0,0),(6,0),(2000,0)],nodes=[1,2,3])
        main['tags']={'highway':'primary'}
        short=road('short',[(0,0),(6,0)],nodes=[1,2])
        audit=dict(certificateMethod='full-physical-model',witnessRows=2,conflictingSourceIds=['main','short'])
        selected,count=road_fallback.implicated_sources([main,short],None,None,None,None,None,audit)
        self.assertEqual([],selected);self.assertEqual(2,count)
        self.assertIn('roadClosureRefused',audit)

    def test_unconnected_service_dead_end_does_not_receive_connector_preference(self):
        main=road('main',[(0,0),(40,0)],nodes=[1,3]);main['tags']={'highway':'tertiary'}
        dead=road('dead',[(0,0),(6,0)],nodes=[1,2])
        audit=dict(certificateMethod='full-physical-model',witnessRows=2,conflictingSourceIds=['main','dead'])
        selected,count=road_fallback.implicated_sources([main,dead],None,None,None,None,None,audit)
        self.assertEqual(['dead','main'],selected)

    def test_feasible_public_road_is_retained(self):
        f=road('valid',[(0,0),(0,20)],nodes=[101,102]);f['tags']={'highway':'residential'}
        result=profile_safety.road_grades([f],[],{},.75)
        self.assertGreater(result['nodes'],0)
        self.assertEqual('valid',f['sourceId'])

    def test_feasible_rows_never_authorise_a_closure(self):
        f=road('valid',[(0,0),(0,20)],nodes=[101,102])
        selected,count=road_fallback.implicated_sources([f],csr_matrix([[1.,0.],[-1.,0.]]),[1.,0.],np.zeros(2),np.ones(2),{'valid':np.array([0,1])},{})
        self.assertEqual([],selected);self.assertEqual(0,count)

    def test_complete_way_extent_bound_is_not_a_clipped_fragment_bound(self):
        f=road('too-long',[(0,0),(0,2000)],nodes=[101,102])
        selected,count=road_fallback.implicated_sources([f],csr_matrix([[1.,0.],[-1.,0.]]),[-1.,0.],np.zeros(2),np.ones(2),{'too-long':np.array([0,1])},{})
        self.assertGreater(count,0);self.assertEqual([],selected)

    def test_rail_only_conflict_does_not_discard_a_nearby_road(self):
        rail=road('rail',[(0,0),(0,20)],nodes=[101,102]);rail['category']='rail'
        public=road('public',[(100,0),(100,20)],nodes=[201,202])
        selected,count=road_fallback.implicated_sources([rail,public],csr_matrix([[1.,0.,0.,0.],[-1.,0.,0.,0.]]),[-1.,0.],np.zeros(4),np.ones(4),{'rail':np.array([0,1]),'public':np.array([2,3])},{})
        self.assertGreater(count,0);self.assertEqual([],selected)

    def test_short_closed_connector_inside_retained_paving_never_fences_live_lanes(self):
        # A short source edge can connect incompatible inferred floors while
        # having no separate horizontal paving outside its surviving roads.
        # Its graph edge remains unavailable; a wall would block those roads.
        live=road('live',[(-20,0),(0,0),(6,0),(20,0)],nodes=[1,2,3,4])
        live['width']=8.;live['heights'][:]=7.
        closed={'sourceId':'closed','nodes':[2,3],'tags':{'highway':'service','oneway':'yes'},
                'reason':'road-physical-fit','status':'unavailable',
                'points':[{'x':0.,'z':0.},{'x':6.,'z':0.}]}
        self.assertEqual([],optional_areas.entrance_barriers([closed],[live]))
        self.assertEqual('unavailable',closed['status'])
        self.assertEqual('no-exclusive-pavement',closed['closurePlacement'])
        self.assertFalse(closed['closureBarrierGenerated'])

    def test_unrelated_overlapping_deck_cannot_authorise_no_barrier(self):
        live=road('live',[(-20,0),(0,0),(20,0)],nodes=[1,2,3]);live['width']=8.
        unrelated=road('other',[(0,0),(0,20)],nodes=[101,102]);unrelated['width']=20.
        closed={'sourceId':'closed','nodes':[2,4],'tags':{'highway':'service','oneway':'yes'},
                'reason':'road-physical-fit','status':'unavailable',
                'points':[{'x':0.,'z':0.},{'x':0.,'z':10.}]}
        with self.assertRaisesRegex(ValueError,'Cannot safely close'):
            optional_areas.entrance_barriers([closed],[live,unrelated])
        self.assertNotIn('closurePlacement',closed)

    def test_public_barrier_closes_real_entrance_without_ground_spanning_wall(self):
        f=road('live',[(-20,0),(0,0),(20,0)],nodes=[1,2,3]);f['width']=8.;f['heights'][:]=7.
        closed={'sourceId':'closed','nodes':[2,4],'tags':{'highway':'primary','lanes':'2'},'reason':'road-physical-fit',
                'points':[{'x':0.,'z':0.},{'x':0.,'z':30.}]}
        model={'minX':-50,'minZ':-50,'nx':2,'nz':2,'gridStep':100,'heights':[100.]*4}
        barriers=optional_areas.entrance_barriers([closed],[f],model)
        self.assertEqual(1,len(barriers));b=barriers[0]
        self.assertEqual('Road temporarily unavailable',b['label'])
        self.assertAlmostEqual(1.4,b['height']);self.assertEqual(road_fallback.RECIPE,b['provenance'])
        cross=LineString([(p['x'],p['z'])for p in b['points']])
        self.assertGreater(cross.length,6.8)
        self.assertFalse(cross.buffer(.2).intersects(road_layout.paved_footprint(f)))


if __name__=='__main__':unittest.main()
