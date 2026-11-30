import copy
import unittest
import numpy as np
from shapely.geometry import LineString, Point
import lane_transitions
import road_layout


def source(identity, start, end, lanes, nodes, tags=None, oneway=True, width=None):
    tags=dict(highway='motorway' if oneway else 'primary',lanes=str(lanes),oneway='yes' if oneway else 'no',shoulder='no',**(tags or {}))
    width=width or lanes*3.4
    return dict(sourceId=identity,originalXY=np.asarray([start,end],dtype=float),originalNodeIds=nodes,
                tags=tags,layout=road_layout.layout(tags,width),oneway=oneway,layer=0,
                bridge=False,tunnel=False,roundabout=False,speedMps=30.)


def piece(s, start=0., end=None):
    line=LineString(s['originalXY']);end=line.length if end is None else end
    stations=np.unique(np.r_[np.arange(start,end,2.),end]);xy=np.asarray([line.interpolate(float(at)).coords[0] for at in stations])
    return dict(id=s['sourceId']+':'+str(start),sourceId=s['sourceId'],category='road',xy=xy,line=LineString(xy),stations=stations-start,
                sourceNodeIds=[],heights=np.linspace(10,11,len(stations)),**s['layout'])


class LaneSourceIntegrationTests(unittest.TestCase):
    def test_source_chain_addition_drop_preserves_through_centres_and_width(self):
        for side in ('left','right'):
            a=source('a',(0,0),(0,200),2,[1,2]);b=source('b',(0,200),(0,600),3,[2,3]);c=source('c',(0,600),(0,800),2,[3,4])
            features=[piece(s) for s in (a,b,c)];original=[(f['xy'].copy(),f['heights'].copy()) for f in features]
            result=lane_transitions.apply_source_profiles(features,[a,b,c],side)
            self.assertEqual(result['transitions'],2)
            self.assertTrue(all('laneSections' in f for f in features))
            for f,(xy,heights) in zip(features,original):
                np.testing.assert_array_equal(f['xy'],xy);np.testing.assert_array_equal(f['heights'],heights)
            f=features[1];through=f['laneThroughMap']
            for station in (0,10,50,90,200,310,350,390,400):
                section=road_layout.profile_at(f,station);edges=section['laneEdges']
                centres=[(edges[i]+edges[i+1])*.5 for i in range(3) if through[i]>=0]
                np.testing.assert_allclose(centres,[-1.7,1.7],atol=1.e-10)
            self.assertAlmostEqual(road_layout.profile_at(f,0)['pavedRight']-road_layout.profile_at(f,0)['pavedLeft'],6.8)
            self.assertAlmostEqual(road_layout.profile_at(f,200)['pavedRight']-road_layout.profile_at(f,200)['pavedLeft'],10.2)

    def test_clipped_halos_get_identical_absolute_phase(self):
        a=source('a',(0,0),(0,200),2,[1,2]);b=source('b',(0,200),(0,800),3,[2,3])
        full=piece(b);left=piece(b,20,180);right=piece(b,80,240)
        lane_transitions.apply_source_profiles([full],[copy.deepcopy(a),copy.deepcopy(b)])
        lane_transitions.apply_source_profiles([left],[copy.deepcopy(a),copy.deepcopy(b)])
        lane_transitions.apply_source_profiles([right],[copy.deepcopy(a),copy.deepcopy(b)])
        self.assertEqual(full['laneSections'],left['laneSections']);self.assertEqual(left['laneSections'],right['laneSections'])
        self.assertEqual(list(left['sourceStations'][:2]),[20.,22.])
        for station in (80.,100.,160.):
            self.assertEqual(road_layout.profile_at(left,station),road_layout.profile_at(right,station))

    def test_offset_propagates_across_equal_width_way_split(self):
        a=source('a',(0,0),(0,200),2,[1,2]);b=source('b',(0,200),(0,400),3,[2,3]);c=source('c',(0,400),(0,600),3,[3,4])
        features=[piece(s) for s in (a,b,c)]
        lane_transitions.apply_source_profiles(features,[a,b,c])
        np.testing.assert_allclose(road_layout.profile_at(features[1],200)['laneEdges'],road_layout.profile_at(features[2],0)['laneEdges'],atol=1.e-12)

    def test_branch_and_distinct_level_do_not_taper(self):
        a=source('a',(0,0),(0,200),2,[1,2]);b=source('b',(0,200),(0,400),3,[2,3]);c=source('c',(0,200),(200,200),1,[2,4])
        features=[piece(s) for s in (a,b,c)]
        lane_transitions.apply_source_profiles(features,[a,b,c]);self.assertFalse(any('laneSections' in f for f in features))
        b['layer']=1;features=[piece(a),piece(b)]
        lane_transitions.apply_source_profiles(features,[a,b]);self.assertFalse(any('laneSections' in f for f in features))

    def test_exact_taper_footprint_does_not_fill_absent_lane_tip_or_island(self):
        a=source('a',(0,0),(0,200),2,[1,2]);b=source('b',(0,200),(0,600),3,[2,3]);features=[piece(a),piece(b)]
        lane_transitions.apply_source_profiles(features,[a,b]);f=features[1]
        footprint=road_layout.paved_footprint(f)
        self.assertTrue(footprint.covers(Point(-2,202)))
        self.assertFalse(footprint.covers(Point(-6,202)))
        self.assertTrue(footprint.covers(Point(-6,400)))
        self.assertFalse(footprint.covers(Point(4,400)))
        self.assertGreater(f['width'],f['travelWidth'])
        self.assertAlmostEqual(footprint.bounds[0],-6.8)
        self.assertAlmostEqual(footprint.bounds[2],3.4)

    def test_reversed_two_way_source_and_centre_turn_keep_directions(self):
        a=source('a',(0,0),(0,200),2,[1,2],oneway=False,tags={'lanes:forward':'1','lanes:backward':'1'})
        b=source('b',(0,600),(0,200),3,[3,2],oneway=False,tags={'lanes:forward':'1','lanes:backward':'1','lanes:both_ways':'1'})
        features=[piece(a),piece(b)];lane_transitions.apply_source_profiles(features,[a,b])
        f=features[1];self.assertEqual(f['laneDirections'],[1,0,-1]);self.assertEqual(f['laneThroughMap'],[0,-1,1])
        tip=road_layout.profile_at(f,400)['laneEdges'];self.assertAlmostEqual(tip[1],tip[2])
        self.assertAlmostEqual(road_layout.profile_at(f,0)['laneEdges'][2]-road_layout.profile_at(f,0)['laneEdges'][1],3.4)

    def test_short_wide_way_does_not_get_truncated_taper(self):
        a=source('a',(0,0),(0,200),2,[1,2]);b=source('b',(0,200),(0,230),3,[2,3]);features=[piece(a),piece(b)]
        result=lane_transitions.apply_source_profiles(features,[a,b]);self.assertEqual(result['transitions'],0)
        self.assertNotIn('laneSections',features[1]);self.assertIn('Insufficient',features[1]['laneTransitionUnresolved'][0])

    def test_mapped_oneway_placement_is_absolute_without_transition(self):
        a=source('a',(0,0),(0,200),2,[1,2],tags={'placement':'left_of:1'});f=piece(a)
        lane_transitions.apply_source_profiles([f],[a]);self.assertEqual(road_layout.profile_at(f,50)['laneEdges'],[0.,3.4,6.8])

    def test_all_sections_have_matching_lane_schema_and_unique_stations(self):
        a=source('a',(0,0),(0,200),2,[1,2]);b=source('b',(0,200),(0,600),3,[2,3]);features=[piece(a),piece(b)]
        lane_transitions.apply_source_profiles(features,[a,b])
        for f in features:
            sections=f['laneSections'];at=[s['station'] for s in sections]
            self.assertEqual(at,sorted(set(at)))
            self.assertEqual(len(f['laneDirections']),f['laneCount'])
            self.assertEqual(len(f['laneThroughMap']),f['laneCount'])
            for section in sections:self.assertEqual(len(section['laneEdges']),f['laneCount']+1)


class LaneParsedModelTests(unittest.TestCase):
    def test_actual_derive_exports_json_profiles_before_final_clearance_fit(self):
        import json
        import tempfile
        from pathlib import Path
        from unittest.mock import patch
        import build_map
        class Elevation:
            def sample(self,xy,kind='dtm'):return np.zeros(len(xy))
            def measured_at(self,xy,kind='dtm'):return np.zeros(len(xy),dtype=bool)
        class Identity:
            def transform(self,x,z):return x,z
        elements=[]
        for identifier,nodes,points,lanes in [(1,[1,2],[(0,-240),(0,0)],2),(2,[2,3],[(0,0),(0,240)],3)]:
            elements.append(dict(type='way',id=identifier,nodes=nodes,geometry=[dict(lon=x,lat=z) for x,z in points],tags=dict(highway='motorway',oneway='yes',lanes=str(lanes),shoulder='no')))
        with tempfile.TemporaryDirectory() as temporary:
            folder=Path(temporary);(folder/'Sources').mkdir();(folder/'Sources/osm-area-complete.json').write_text(json.dumps(dict(elements=elements)))
            with patch.multiple(build_map,ROOT=folder,ORIGIN=np.zeros(2),BOUNDS=(-300.,-300.,300.,300.),GRID_STEP=16.,ROUTE_PLAN=dict(name='Lane parsed fixture',edges=[])),patch.object(build_map,'Elevation',Elevation),patch.object(build_map.Transformer,'from_crs',return_value=Identity()),patch.object(build_map.canopy,'derive',return_value=([],{})):
                model,report,features=build_map.derive()
        json.dumps(model,allow_nan=False)
        self.assertEqual(report['laneTransitions']['transitions'],1)
        self.assertEqual(report['laneTransitions']['rejectedSources'],0)
        for feature in model['features']:
            self.assertEqual(len(feature['sourceStations']),len(feature['points']))
            self.assertEqual(feature['laneSections'][0]['station'],0.)
            self.assertEqual(feature['laneSections'][-1]['station'],240.)
        wide=next(f for f in model['features'] if f['sourceId']=='2')
        self.assertEqual(wide['laneThroughMap'],[-1,0,1])
        self.assertAlmostEqual(wide['laneSections'][-1]['laneEdges'][0],-6.6)
        self.assertAlmostEqual(wide['laneSections'][-1]['laneEdges'][-1],3.4)

    def test_incomplete_chain_is_refused_in_overlapping_fetch_context(self):
        a=source('a',(0,0),(0,200),2,[1,2]);b=source('b',(0,200),(0,600),3,[2,3])
        complete=[piece(a),piece(b)];partial=[piece(b,200,400)]
        lane_transitions.apply_source_profiles(complete,[copy.deepcopy(a),copy.deepcopy(b)],context_bounds=(-100,-100,100,700))
        result=lane_transitions.apply_source_profiles(partial,[copy.deepcopy(b)],context_bounds=(-100,300,100,700))
        self.assertNotIn('laneSections',partial[0])
        self.assertTrue(all('laneSections' in f for f in complete))
        # Supplying a known transition while its remote source endpoint is out
        # of fetched coverage also refuses the entire inferred component.
        partial=[piece(b,200,400)]
        result=lane_transitions.apply_source_profiles(partial,[copy.deepcopy(a),copy.deepcopy(b)],context_bounds=(-100,300,100,700))
        self.assertEqual(result['rejectedSources'],2)
        self.assertNotIn('laneSections',partial[0])
        self.assertTrue(any('fetched coverage' in text for text in partial[0]['laneTransitionUnresolved']))
        self.assertFalse(any('inconsistent source-chain' in text for text in partial[0]['laneTransitionUnresolved']))

    def test_unequal_default_lane_widths_continue_through_next_way(self):
        a=source('a',(0,0),(0,200),2,[1,2],width=6.8);b=source('b',(0,200),(0,400),3,[2,3],width=10.);c=source('c',(0,400),(0,600),3,[3,4],width=10.)
        features=[piece(a),piece(b),piece(c)];lane_transitions.apply_source_profiles(features,[a,b,c])
        expected=[-6.6,-3.4,0.,3.4]
        np.testing.assert_allclose(road_layout.profile_at(features[1],200)['laneEdges'],expected,atol=1.e-12)
        np.testing.assert_allclose(road_layout.profile_at(features[2],0)['laneEdges'],expected,atol=1.e-12)
