"""Full-source shoulder edge geometry, independent of lane-count transitions."""
import copy
import unittest
import numpy as np
from shapely.geometry import Point
import lane_transitions
import road_layout
from test_lane_source_integration import source, piece


def road(identity, start, end, nodes, shoulder='no', side='left', reverse=False, lanes=2, **extra):
    s=source(identity,start,end,lanes,nodes)
    tags=dict(s['tags'],shoulder=shoulder,**extra)
    if shoulder=='unknown':tags.pop('shoulder')
    if reverse:tags['oneway']='-1'
    s['tags']=tags
    s['layout']=road_layout.layout(tags,lanes*3.4,side,reverse)
    return s


class ShoulderTransitionTests(unittest.TestCase):
    def test_start_end_both_sides_traffic_sides_and_reversed_source(self):
        for traffic in ('left','right'):
            for reverse in (False,True):
                for shoulder in ('left','right','both','yes'):
                    for at_start in (False,True):
                        a=road('a',(0,0),(0,200),[1,2],shoulder if not at_start else 'no',traffic,reverse)
                        b=road('b',(0,200),(0,400),[2,3],shoulder if at_start else 'no',traffic,reverse)
                        wide=b if at_start else a; end=0 if at_start else 200
                        features=[piece(a),piece(b)]; before=[(f['xy'].copy(),f['heights'].copy()) for f in features]
                        report=lane_transitions.apply_source_profiles(features,[a,b],traffic)
                        self.assertGreater(report['shoulderTransitions'],0)
                        f=features[1 if at_start else 0]
                        tip=road_layout.profile_at(f,end)
                        self.assertAlmostEqual(tip['pavedLeft'],-3.4)
                        self.assertAlmostEqual(tip['pavedRight'],3.4)
                        full=road_layout.profile_at(f,100)
                        self.assertAlmostEqual(full['pavedLeft'],-3.4-wide['layout']['shoulderLeft'])
                        self.assertAlmostEqual(full['pavedRight'],3.4+wide['layout']['shoulderRight'])
                        for feature,(xy,heights) in zip(features,before):
                            np.testing.assert_array_equal(feature['xy'],xy);np.testing.assert_array_equal(feature['heights'],heights)
                            for section in feature['laneSections']:
                                np.testing.assert_allclose(section['laneEdges'],[-3.4,0,3.4],atol=1.e-12)
                            self.assertEqual(feature['laneThroughMap'],[0,1])

    def test_narrow_bridge_or_tunnel_does_not_acquire_asphalt_or_lose_headroom(self):
        for structure in ('bridge','tunnel'):
            a=road('a',(0,0),(0,200),[1,2],'both')
            b=road('b',(0,200),(0,400),[2,3]);b[structure]=True
            features=[piece(a),piece(b)];features[1]['tunnelClearance']=4.2
            lane_transitions.apply_source_profiles(features,[a,b])
            self.assertFalse(road_layout.paved_footprint(features[0]).covers(Point(-6,199)))
            self.assertFalse(road_layout.paved_footprint(features[1]).covers(Point(-4,201)))
            self.assertTrue(road_layout.paved_footprint(features[0]).covers(Point(-6,100)))
            self.assertEqual(features[1]['tunnelClearance'],4.2)
            self.assertEqual(features[1]['shoulderLeft'],0)

    def test_differing_measured_widths_taper_only_on_wider_side(self):
        a=road('a',(0,0),(0,200),[1,2],'left',**{'shoulder:left:width':'4'})
        b=road('b',(0,200),(0,400),[2,3],'left',**{'shoulder:left:width':'1'})
        features=[piece(a),piece(b)];lane_transitions.apply_source_profiles(features,[a,b])
        self.assertAlmostEqual(road_layout.profile_at(features[0],200)['pavedLeft'],-4.4)
        self.assertAlmostEqual(road_layout.profile_at(features[0],100)['pavedLeft'],-7.4)
        self.assertTrue(all(s['pavedLeft']==-4.4 for s in features[1]['laneSections']))
        self.assertIn('estimated shoulder taper length',features[0]['laneSections'][0]['source'])
        self.assertIn('mapped width',features[0]['laneSections'][0]['source'])

    def test_halo_phase_and_gradients_preserved(self):
        a=road('a',(0,0),(0,200),[1,2],'left');b=road('b',(0,200),(0,400),[2,3])
        full=piece(a);clip=piece(a,150,190)
        for feature in (full,clip):
            lane_transitions.apply_source_profiles([feature],copy.deepcopy([a,b]))
        self.assertEqual(full['laneSections'],clip['laneSections'])
        np.testing.assert_allclose(clip['sourceStations'],np.arange(150,191,2))
        self.assertEqual(road_layout.profile_at(full,175),road_layout.profile_at(clip,175))
        self.assertGreater(clip['heights'][-1],clip['heights'][0])

    def test_unknown_partial_short_branch_and_link_context_refused(self):
        a=road('a',(0,0),(0,200),[1,2],'left');b=road('b',(0,200),(0,400),[2,3])
        cases=[]
        unknown=copy.deepcopy(b);unknown['tags'].pop('shoulder');unknown['layout']=road_layout.layout(unknown['tags'],6.8)
        cases.append(([a,unknown],None,'unknown shoulder'))
        cases.append(([a,b],(-100,100,100,500),'fetched coverage'))
        short=road('short',(0,180),(0,200),[0,2],'left');cases.append(([short,b],None,'insufficient'))
        branch=road('c',(0,200),(100,200),[2,4]);cases.append(([a,b,branch],None,'ambiguous'))
        link=copy.deepcopy(b);link['tags']['highway']='motorway_link';cases.append(([a,link],None,'junction/link'))
        for sources,bounds,reason in cases:
            sources=copy.deepcopy(sources);features=[piece(s) for s in sources]
            report=lane_transitions.apply_source_profiles(features,sources,context_bounds=bounds)
            self.assertEqual(report['shoulderTransitions'],0)
            self.assertTrue(any(reason in text for f in features for text in f.get('laneTransitionUnresolved',[])),reason)

    def test_reversed_two_way_source_reflects_shoulder_sides(self):
        a=road('a',(0,0),(0,200),[1,2],'left');b=road('b',(0,400),(0,200),[3,2])
        for s in (a,b):s['oneway']=False;s['tags']['oneway']='no'
        features=[piece(a),piece(b)];lane_transitions.apply_source_profiles(features,[a,b])
        self.assertAlmostEqual(road_layout.profile_at(features[0],200)['pavedLeft'],-3.4)

    def test_lane_transition_keeps_existing_running_alignment(self):
        a=road('a',(0,0),(0,200),[1,2],'left',lanes=2)
        b=road('b',(0,200),(0,500),[2,3],lanes=3)
        features=[piece(a),piece(b)];lane_transitions.apply_source_profiles(features,[a,b])
        for station in range(0,301,10):
            edges=road_layout.profile_at(features[1],station)['laneEdges']
            self.assertAlmostEqual((edges[1]+edges[2])/2,-1.7)
            self.assertAlmostEqual((edges[2]+edges[3])/2,1.7)
        self.assertAlmostEqual(road_layout.profile_at(features[0],200)['pavedLeft'],-3.4)

    def test_single_source_incomplete_topology_reports_refusal(self):
        a=road('a',(0,0),(0,200),[1,2],'left')
        a['originalNodeIds']=[]
        feature=piece(a);lane_transitions.apply_source_profiles([feature],[a])
        self.assertNotIn('laneSections',feature)
        self.assertTrue(any('incomplete source node topology' in t for t in feature['laneTransitionUnresolved']))

    def test_regional_presence_and_taper_length_remain_labelled_estimates(self):
        a=road('a',(0,0),(0,200),[1,2],'unknown')
        a['layout']=road_layout.layout(a['tags'],6.8,country_code='GB')
        b=road('b',(0,200),(0,400),[2,3])
        features=[piece(a),piece(b)];lane_transitions.apply_source_profiles(features,[a,b])
        provenance=features[0]['laneSections'][0]['source']
        self.assertIn('estimated shoulder taper length',provenance)
        self.assertIn('inferred UK motorway convention',provenance)
        self.assertAlmostEqual(road_layout.profile_at(features[0],200)['pavedLeft'],-3.4)

    def test_parsed_derive_emits_shoulder_only_profiles_before_clearance(self):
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
        for identity,nodes,points,shoulder in [(1,[1,2],[(0,-200),(0,0)],'left'),(2,[2,3],[(0,0),(0,200)],'no')]:
            elements.append(dict(type='way',id=identity,nodes=nodes,geometry=[dict(lon=x,lat=z) for x,z in points],tags=dict(highway='motorway',oneway='yes',lanes='2',shoulder=shoulder)))
        with tempfile.TemporaryDirectory() as temporary:
            folder=Path(temporary);(folder/'Sources').mkdir();(folder/'Sources/osm-area-complete.json').write_text(json.dumps(dict(elements=elements)))
            with patch.multiple(build_map,ROOT=folder,ORIGIN=np.zeros(2),BOUNDS=(-300.,-300.,300.,300.),GRID_STEP=16.,ROUTE_PLAN=dict(name='Shoulder parsed fixture',edges=[])),patch.object(build_map,'Elevation',Elevation),patch.object(build_map.Transformer,'from_crs',return_value=Identity()),patch.object(build_map.canopy,'derive',return_value=([],{})):
                model,report,features=build_map.derive()
        json.dumps(model,allow_nan=False)
        self.assertEqual(report['laneTransitions']['transitions'],0)
        self.assertEqual(report['laneTransitions']['shoulderTransitions'],1)
        wide=next(f for f in model['features'] if f['sourceId']=='1')
        self.assertEqual(wide['laneThroughMap'],[0,1])
        self.assertAlmostEqual(wide['laneSections'][-1]['pavedLeft'],-3.4)
        self.assertAlmostEqual(wide['laneSections'][0]['pavedLeft'],-6.4)
        self.assertEqual(wide['laneSections'][-1]['station'],200.)
        self.assertEqual(len(wide['sourceStations']),len(wide['points']))

    def test_shared_endpoint_ground_to_structure_stacking_layer_is_continuous(self):
        for structure,layer in (('bridge',1),('tunnel',-1)):
            for outbound in (False,True):
                a=road('a',(0,0),(0,200),[1,2],'both' if not outbound else 'no')
                b=road('b',(0,200),(0,400),[2,3],'no' if not outbound else 'both')
                narrow=a if outbound else b
                narrow[structure]=True;narrow['layer']=layer
                narrow['tags'][structure]='yes';narrow['tags']['layer']=str(layer)
                features=[piece(a),piece(b)]
                report=lane_transitions.apply_source_profiles(features,[a,b])
                self.assertEqual(report['shoulderTransitions'],2)
                wide=features[1 if outbound else 0]
                tip=road_layout.profile_at(wide,0 if outbound else 200)
                self.assertAlmostEqual(tip['pavedLeft'],-3.4)
                self.assertAlmostEqual(tip['pavedRight'],3.4)
                self.assertFalse(road_layout.paved_footprint(wide).covers(Point(-6,201 if outbound else 199)))
                self.assertTrue(all(section['laneEdges']==[-3.4,0,3.4] for f in features for section in f['laneSections']))

    def test_different_levels_and_unconnected_structures_are_refused(self):
        a=road('a',(0,0),(0,200),[1,2],'left')
        b=road('b',(0,200),(0,400),[2,3]);b['bridge']=True;b['layer']=1
        cases=[]
        different_level=copy.deepcopy(b);different_level['tags']['level']='1';cases.append((a,different_level))
        plain_upper=copy.deepcopy(b);plain_upper['bridge']=False;cases.append((a,plain_upper))
        wrong_stack=copy.deepcopy(b);wrong_stack['layer']=-1;cases.append((a,wrong_stack))
        two_structures=copy.deepcopy(a);two_structures['bridge']=True;cases.append((two_structures,b))
        inconsistent_node=copy.deepcopy(b);inconsistent_node['originalXY'][0]=[0,201];cases.append((a,inconsistent_node))
        for first,second in cases:
            sources=copy.deepcopy([first,second]);features=[piece(s) for s in sources]
            report=lane_transitions.apply_source_profiles(features,sources)
            self.assertEqual(report['shoulderTransitions'],0)
            self.assertTrue(any('shoulder taper:' in text for f in features for text in f.get('laneTransitionUnresolved',[])))
        # Identical XZ at the endpoint alone is no source connection.
        unconnected=copy.deepcopy(b);unconnected['originalNodeIds']=[20,3]
        features=[piece(a),piece(unconnected)]
        report=lane_transitions.apply_source_profiles(features,[a,unconnected])
        self.assertEqual(report['shoulderTransitions'],0)
        self.assertFalse(any('laneSections' in f for f in features))
