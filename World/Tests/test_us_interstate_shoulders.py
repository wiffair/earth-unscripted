"""Bounded FHWA typical-profile estimates, with way-only identity provenance."""
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
import numpy as np
import road_layout
import lane_transitions
from test_lane_source_integration import source, piece


class USInterstateShoulderTests(unittest.TestCase):
    def interstate(self,extra=None,reverse=False,width=6.8):
        tags=dict(highway='motorway',oneway='-1' if reverse else 'yes',lanes='2',network='US:I')
        tags.update(extra or {})
        return road_layout.layout(tags,width,'right',reverse,country_code='US')

    def assert_unknown(self,result):
        self.assertEqual((result['shoulderLeft'],result['shoulderRight']),(0.,0.))
        self.assertFalse(result['shoulderLeftKnown'])
        self.assertFalse(result['shoulderRightKnown'])
        self.assertEqual(result['shoulderSource'],'unmapped')

    def test_two_lane_profile_and_original_way_provenance_reverse_once(self):
        for reverse in (False,True):
            result=self.interstate(reverse=reverse)
            self.assertAlmostEqual(result['shoulderLeft'],1.2192)
            self.assertAlmostEqual(result['shoulderRight'],3.048)
            self.assertAlmostEqual(result['roadCentreOffset'],.9144)
            self.assertEqual((result['travelWidth'],result['laneCount']),(6.8,2))
            self.assertAlmostEqual(result['width'],11.0672)
            provenance=result['shoulderSource']
            self.assertIn('regional_design_estimate',provenance)
            self.assertIn('not surveyed',provenance)
            self.assertIn('classification_basis=way_network_US:I',provenance)
            self.assertIn(road_layout._US_INTERSTATE_AUTHORITY,provenance)
            outer='left' if reverse else 'right'
            inner='right' if reverse else 'left'
            self.assertIn(outer+':regional_design_estimate; estimated=true; not surveyed; paved outside width=3.048 m',provenance)
            self.assertIn(inner+':regional_design_estimate; estimated=true; not surveyed; paved median width=1.2192 m',provenance)
            self.assertIn('original_way_side='+outer,provenance)
            json.dumps(result,allow_nan=False)

    def test_three_or_more_directional_lanes_have_independent_equal_shoulders(self):
        for lanes in (3,4,6):
            result=self.interstate({'lanes':str(lanes)},width=lanes*3.4)
            self.assertEqual((result['shoulderLeft'],result['shoulderRight']),(3.048,3.048))
            self.assertEqual(result['travelWidth'],lanes*3.4)
            self.assertEqual(result['roadCentreOffset'],0.)
            self.assertIn('paved median width=3.048',result['shoulderSource'])

    def test_strict_ref_only_is_explicitly_weaker_than_exact_way_network(self):
        for ref in ('I 87','I-87','I 87; I-287'):
            tags=dict(highway='motorway',oneway='yes',lanes='2',ref=ref)
            result=road_layout.layout(tags,6.8,'right',country_code='US')
            self.assertAlmostEqual(result['shoulderRight'],3.048)
            self.assertIn('classification_basis=way_ref_estimate',result['shoulderSource'])
            self.assertIn('classification_source=OSM way ref',result['shoulderSource'])
            self.assertNotIn('relation',result['shoulderSource'])
        result=self.interstate({'ref':'I 87'})
        self.assertIn('classification_source=OSM way network',result['shoulderSource'])

    def test_absent_filtered_route_relations_are_never_manufactured(self):
        for tags in ({},{'name':'Interstate 87'},{'ref':'87'},{'int_ref':'I 87'}):
            value=dict(highway='motorway',oneway='yes',lanes='2',**tags)
            self.assert_unknown(road_layout.layout(value,6.8,'right',country_code='US'))

    def test_non_interstate_or_ambiguous_identity_remains_unknown(self):
        cases=[{'network':n,'ref':'I 87'} for n in ('US:US','US:NY','US:I:Business','US:I:Spur','','US:I;US:US')]
        cases += [{'ref':ref} for ref in ('87','US 87','NY 87','I87','I 087','I 87 Business','I 87; US 9','I 87;','I-87 Future','I 87/287')]
        cases += [{'status':'future'},{'lifecycle':'proposed'},{'spur':'yes'},{'business':'yes'},{'modifier':'spur'},{'name':'Interstate 87 Business Loop'},{'proposed:highway':'motorway'},{'construction':'widening'}]
        for tags in cases:
            with self.subTest(tags=tags):self.assert_unknown(self.interstate(tags))

    def test_ordinary_fixed_direction_and_directional_counts_are_required(self):
        cases=[{'oneway':'no'},{'oneway':'reversible'},{'oneway':'alternating'},
               {'highway':'motorway_link'},{'junction':'roundabout'},{'junction':'circular'},
               {'lanes':'1'},{'lanes':'2;3'},{'lanes':'2.0'},{'lanes':'13'},
               {'lanes:forward':'1'},{'lanes:backward':'1'},{'lanes:both_ways':'1'},
               {'access':'no'},{'access':'emergency'},{'motor_vehicle':'private'},{'oneway:motor_vehicle':'no'}]
        for tags in cases:
            with self.subTest(tags=tags):self.assert_unknown(self.interstate(tags))
        self.assertGreater(self.interstate({'lanes:forward':'2','lanes:backward':'0'})['shoulderRight'],0)
        self.assertGreater(self.interstate({'lanes:backward':'2','lanes:forward':'0'},reverse=True)['shoulderRight'],0)
        self.assert_unknown(self.interstate({'oneway':'-1'}))
        tags=dict(highway='motorway',lanes='2',network='US:I')
        self.assert_unknown(road_layout.layout(tags,6.8,'left',country_code='US'))
        self.assert_unknown(road_layout.layout(tags,6.8,'right',country_code='CA'))

    def test_controls_and_structures_refuse_only_new_inference(self):
        cases=[{'access:lanes':'yes|variable'},{'motor_vehicle:lanes:forward':'yes|variable'},
               {'access:lanes:conditional':'yes @ (night)'},{'oneway:conditional':'no @ (night)'},
               {'active_traffic_management':'yes'},{'active_traffic_management':'unknown'},
               {'shoulder_running':'yes'},{'hard_shoulder_running':'yes'},{'lane_control':'unknown'},
               {'bridge':'yes'},{'bridge':'viaduct'},{'bridge:structure':'beam'},
               {'tunnel':'yes'},{'covered':'yes'},{'elevated':'yes'},{'location':'elevated'},{'layer':'1'},
               {'man_made':'bridge'},{'constrained':'yes'},{'narrow':'yes'}]
        for tags in cases:
            with self.subTest(tags=tags):
                self.assert_unknown(self.interstate(tags))
                mapped=self.interstate(dict(tags,shoulder='both',**{'shoulder:both:width':'2'}))
                self.assertEqual((mapped['shoulderLeft'],mapped['shoulderRight']),(2.,2.))
                self.assertNotIn('regional_design_estimate',mapped['shoulderSource'])

    def test_explicit_metadata_blocks_all_side_fill_and_preserves_unknown(self):
        for tags in ({'shoulder':'unknown'},{'shoulder:left:surface':'asphalt'},
                     {'shoulder:conditional':'yes @ (night)'},{'shoulder:left:width':'unknown'}):
            with self.subTest(tags=tags):self.assert_unknown(self.interstate(tags))
        result=self.interstate({'shoulder:left':'no'})
        self.assertTrue(result['shoulderLeftKnown']);self.assertFalse(result['shoulderRightKnown'])
        self.assertEqual((result['shoulderLeft'],result['shoulderRight']),(0.,0.))
        result=self.interstate({'shoulder:left:width':'2'})
        self.assertEqual((result['shoulderLeft'],result['shoulderRight']),(2.,0.))
        self.assertFalse(result['shoulderRightKnown'])
        result=self.interstate({'shoulder':'both','shoulder:surface':'grass'})
        self.assertEqual((result['shoulderLeft'],result['shoulderRight']),(0.,0.))
        self.assertIn('unpaved',result['shoulderSource'])
        result=self.interstate({'shoulder':'no','shoulder:right:width':'4'})
        self.assertEqual(result['shoulderSource'],'mapped absence')

    def test_total_width_conflicts_refuse_estimate_without_double_subtraction(self):
        for total_key in ('width','width:carriageway'):
            for running in ({'width:effective':'6.8'},{'width:lanes':'3.4|3.4'}):
                tags=dict(running,**{total_key:'10'})
                result=self.interstate(tags,width=10.)
                self.assert_unknown(result)
                self.assertAlmostEqual(result['travelWidth'],6.8)
            self.assert_unknown(self.interstate({total_key:'8'},width=8.))
            for running in ({'width:effective':'6.8'},{'width:lanes':'3.4|3.4'},{}):
                result=self.interstate(dict(running,**{total_key:'11.0672'}),width=11.0672)
                self.assertAlmostEqual(result['travelWidth'],6.8)
                self.assertAlmostEqual(result['width'],11.0672)

    def test_conflicting_mapped_running_or_total_dimensions_cannot_hide_conflict(self):
        self.assert_unknown(self.interstate({'width':'11.0672','width:effective':'6.8','width:lanes':'4|4'}))
        self.assert_unknown(self.interstate({'width':'11.0672','width:carriageway':'8'}))

    def test_source_profile_preserves_running_centres_and_asymmetric_edges(self):
        a=source('a',(0,0),(0,200),2,[1,2])
        b=source('b',(0,200),(0,500),2,[2,3])
        for s in (a,b):
            s['tags'].pop('shoulder');s['tags']['network']='US:I'
            s['layout']=road_layout.layout(s['tags'],6.8,'right',country_code='US')
        features=[piece(a),piece(b)]
        lane_transitions.apply_source_profiles(features,[a,b],'right')
        for f in features:
            section=road_layout.profile_at(f,100.)
            self.assertAlmostEqual(section['laneEdges'][0],-3.4)
            self.assertAlmostEqual(section['laneEdges'][-1],3.4)
            self.assertAlmostEqual(section['pavedLeft'],-4.6192)
            self.assertAlmostEqual(section['pavedRight'],6.448)
            self.assertIn('classification_basis=way_network_US:I',f['shoulderSource'])

    def test_parsed_derive_preserves_way_ref_provenance_in_existing_serializer(self):
        import build_map
        class Elevation:
            def sample(self,xy,kind='dtm'):return np.zeros(len(xy))
            def measured_at(self,xy,kind='dtm'):return np.zeros(len(xy),dtype=bool)
        class Identity:
            def transform(self,x,z):return x,z
        elements=[]
        for identity,nodes,points in [(1,[1,2],[(0,-200),(0,0)]),(2,[2,3],[(0,0),(0,200)])]:
            elements.append(dict(type='way',id=identity,nodes=nodes,geometry=[dict(lon=x,lat=z) for x,z in points],tags=dict(highway='motorway',oneway='yes',lanes='2',ref='I 87')))
        with tempfile.TemporaryDirectory() as temporary:
            folder=Path(temporary);(folder/'Sources').mkdir()
            (folder/'Sources/osm-area-complete.json').write_text(json.dumps(dict(elements=elements)))
            with patch.multiple(build_map,ROOT=folder,ORIGIN=np.zeros(2),BOUNDS=(-300.,-300.,300.,300.),GRID_STEP=16.,COUNTRY_CODE='US',TRAFFIC_SIDE='right',ROUTE_PLAN=dict(name='US profile fixture',edges=[])),patch.object(build_map,'Elevation',Elevation),patch.object(build_map.Transformer,'from_crs',return_value=Identity()),patch.object(build_map.canopy,'derive',return_value=([],{})):
                model,report,features=build_map.derive()
        json.dumps(model,allow_nan=False)
        self.assertEqual(len(model['features']),2)
        for f in model['features']:
            self.assertAlmostEqual(f['shoulderLeft'],1.2192)
            self.assertAlmostEqual(f['shoulderRight'],3.048)
            self.assertIn('regional_design_estimate',f['shoulderSource'])
            self.assertIn('classification_basis=way_ref_estimate',f['shoulderSource'])
            self.assertIn(road_layout._US_INTERSTATE_AUTHORITY,f['shoulderSource'])
            self.assertEqual(f['laneCount'],2)


if __name__=='__main__':unittest.main()
