import copy,json,unittest
from pathlib import Path
import numpy as np
from scipy.sparse import csr_matrix
from shapely import wkt
from shapely.geometry import LineString
import optional_areas as policy
import profile_safety
import road_layout


def road(identity,xy,service='driveway',nodes=None):
    xy=np.asarray(xy,dtype=float);stations=np.r_[0.,np.cumsum(np.linalg.norm(np.diff(xy,axis=0),axis=1))]
    return dict(id=identity,sourceId=identity,category='road',kind='service',width=4.,bridge=False,tunnel=False,
        tags=dict(highway='service',service=service),originalNodeIds=nodes or list(range(100,100+len(xy))),
        xy=xy,originalXY=xy,stations=stations,raw=np.zeros(len(xy)),heights=np.zeros(len(xy)),line=LineString(xy),
        layer=0,roundabout=False,tunnelClearance=5.1,oneway=False)


class OptionalAreas(unittest.TestCase):
    def test_actual_private_underground_access_has_exact_certificate_and_complete_source_component(self):
        data=json.loads((Path(__file__).parent/'Fixtures/singapore-private-access-conflict.json').read_text())
        rows=data['features'];matrix=csr_matrix(data['matrix']);before=matrix.copy();audit={}
        selected,count=policy.implicated_parking_sources(rows,matrix,data['limits'],data['targets'],data['weights'],
            {k:np.asarray(v,dtype=int) for k,v in data['featureNodes'].items()},audit)
        self.assertEqual(4,count);self.assertEqual(19,len(selected))
        self.assertEqual({f['sourceId'] for f in rows},set(selected))
        self.assertEqual({'private-underground-access'},set(audit['selectedComponentKinds'].values()))
        self.assertEqual(0,(before!=matrix).nnz)
        # Losing the explicit private evidence cannot silently turn the site
        # into a guessed car park or authorise its disappearance.
        public=copy.deepcopy(rows)
        for f in public:f['tags'].pop('access',None)
        self.assertEqual([],policy.parking_components(public))

    def test_private_surface_driveway_public_access_and_bridges_do_not_qualify(self):
        f=road('private',[(0,0),(0,20)],nodes=[1,2]);f['tags']['access']='private'
        self.assertEqual([],policy.parking_components([f]))
        f['tunnel']=True
        self.assertEqual('private-underground-access',policy.component_kind([f]))
        peer=road('public-entry',[(0,20),(0,40)],nodes=[2,3]);peer['tags']['access']='yes'
        self.assertEqual([],policy.parking_components([f,peer]))
        f['bridge']=True
        self.assertEqual([],policy.parking_components([f]))

    def test_private_access_requires_its_private_anchor_in_the_actual_witness(self):
        private=road('private',[(0,0),(0,20)],nodes=[1,2]);private['tags']['access']='private';private['tunnel']=True
        entry=road('entry',[(0,20),(0,40)],nodes=[2,3])
        # The unlabelled entry alone fails. The private branch is not involved.
        matrix=csr_matrix([[0.,1.],[0.,-1.]])
        selected,count=policy.implicated_parking_sources([private,entry],matrix,[-1.,0.],np.zeros(2),np.ones(2),
            {'private':np.array([0]),'entry':np.array([1])})
        self.assertGreater(count,0);self.assertEqual([],selected)

    def test_actual_zurich_garage_is_strictly_infeasible_and_identified_without_weakening_rows(self):
        fixture=json.loads((Path(__file__).parent/'Fixtures/zurich-garage-physical-conflict.json').read_text())
        def decode(v):
            if isinstance(v,dict) and '__wkt__' in v:return wkt.loads(v['__wkt__'])
            if isinstance(v,dict):return {k:decode(x) for k,x in v.items()}
            if isinstance(v,list):return [decode(x) for x in v]
            return v
        rows=decode(fixture['features'])
        for f in rows:
            for key in ('xy','originalXY','stations','heights','raw','sourceStations'):
                if key in f:f[key]=np.asarray(f[key])
        footprints={(r['upper'],r['lower']):r['stations'] for r in fixture['footprints']}
        with self.assertRaises(profile_safety.ProfileFitInfeasible) as caught:
            profile_safety.road_grades(rows,fixture['crossings'],footprints,fixture['depth'])
        self.assertGreater(caught.exception.witness_rows,0)
        self.assertEqual({str(f['sourceId']) for f in rows},set(caught.exception.optional_source_ids))

    def test_valid_mapped_car_park_is_not_closed(self):
        aisle=road('1',[(0,0),(0,20)],'parking_aisle')
        before=copy.deepcopy(aisle['heights'])
        result=profile_safety.road_grades([aisle],[],{},.75)
        self.assertGreater(result['nodes'],0);np.testing.assert_array_equal(before,aisle['heights'])

    def test_public_road_conflict_cannot_be_hidden_by_unrelated_parking(self):
        public=road('public',[(50,0),(60,0)],nodes=[800,801]);public['tags']=dict(highway='residential')
        aisle=road('garage',[(0,0),(0,10)],'parking_aisle',nodes=[900,901])
        matrix=csr_matrix([[1.,0.,0.,0.],[-1.,0.,0.,0.]])
        selected,count=policy.implicated_parking_sources([public,aisle],matrix,[-1.,0.],np.zeros(4),np.ones(4),{'public':np.array([0,1]),'garage':np.array([2,3])})
        self.assertGreater(count,0);self.assertEqual([],selected)

    def test_only_bounded_explicit_parking_components_qualify(self):
        drive=road('drive',[(0,0),(0,10)],nodes=[1,2])
        self.assertEqual([],policy.parking_components([drive]))
        aisle=road('aisle',[(0,10),(0,30)],'parking_aisle',nodes=[2,3])
        through=road('through',[(-20,0),(20,0)],nodes=[4,1]);through['tags']=dict(highway='residential')
        original=copy.deepcopy(aisle['tags']);aisle['tags']['level']='0;1'
        self.assertEqual({'drive','aisle'},{f['id'] for f in policy.parking_components([drive,aisle,through])[0]})
        # Multiple labels alone do not invoke any failure/closure path.
        self.assertEqual('0;1',aisle['tags']['level'])
        aisle['tags']=original;aisle['bridge']=True
        self.assertEqual([],policy.parking_components([drive,aisle,through]))

    def test_physical_closure_uses_actual_entrance_and_stays_off_public_pavement(self):
        public=road('public',[(-20,0),(0,0),(20,0)],nodes=[1,2,3]);public['width']=8.;public['heights'][:]=7.
        closed=dict(sourceId='garage',nodes=[2,4],tags=dict(highway='service',service='driveway',lanes='1'),points=[dict(x=0.,z=0.),dict(x=0.,z=30.)])
        barriers=policy.entrance_barriers([closed],[public]);self.assertEqual(1,len(barriers))
        barrier=barriers[0];self.assertFalse(barrier['mapped']);self.assertTrue(barrier['closure'])
        line=LineString([(p['x'],p['z']) for p in barrier['points']])
        self.assertFalse(line.buffer(barrier['width']*.5).intersects(road_layout.paved_footprint(public)))
        self.assertTrue(all(p['y']==6.8 for p in barrier['points']))
        self.assertGreater(barrier['height'],1.2)
        self.assertEqual([],policy.entrance_barriers([dict(closed,nodes=[99,4])],[public]))
        private=policy.entrance_barriers([dict(closed,reason='private-underground-access-physical-fit')],[public])
        self.assertEqual('Private access temporarily unavailable',private[0]['label'])
        self.assertEqual([],policy.entrance_barriers([dict(closed,reason='pedestrian-crossing-physical-fit')],[public]))


if __name__=='__main__':unittest.main()
