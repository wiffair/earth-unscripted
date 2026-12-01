"""Focused regression for the Allt-yr-yn infeasible junction and cache reuse."""
from pathlib import Path
import dataclasses
import hashlib
import json
import os
import sys
import tempfile
import time
import unittest
from unittest.mock import patch
import numpy as np
from shapely.geometry import LineString

SOURCE = Path(__file__).resolve().parents[1]/'Source'
sys.path.insert(0,str(SOURCE))
import area_pipeline
import profile_safety
import tunnel_profiles
from legacy_success_cache import parent_versions
from region_frame import RegionFrame


def road(identity, points, nodes, kind='primary', layer=0):
    xy=np.asarray(points,dtype=float)
    return dict(id=identity,sourceId=identity,category='road',kind=kind,roundabout=False,width=6.,layer=layer,tags={},xy=xy,originalXY=xy,tunnel=False,bridge=False,sourceNodeIds=['osm:'+n for n in nodes],line=LineString(xy))


class JunctionOwnerTests(unittest.TestCase):
    def setUp(self):
        self.a=road('100',[(0,0),(0,20)],['join','north'])
        self.b=road('200',[(0,-20),(0,0)],['south','join'])
        self.c=road('300',[(15,3),(0,0)],['side','join'],'residential')

    def test_one_owner_for_minor_approach(self):
        connections=profile_safety.junction_connections([self.a,self.b,self.c])
        self.assertEqual([(a['id'],b['id']) for a,b,_,_ in connections],[('300','100')])
        self.assertEqual(len(self.c['junctions']),1)

    def test_input_order_does_not_choose_a_different_surface(self):
        one=profile_safety.junction_connections([self.a,self.b,self.c])
        two=profile_safety.junction_connections([self.c,self.b,self.a])
        self.assertEqual([(a['id'],b['id']) for a,b,_,_ in one],[(a['id'],b['id']) for a,b,_,_ in two])

    def test_straight_continuation_is_not_a_junction_mouth(self):
        self.assertEqual(profile_safety.junction_connections([self.a,self.b]),[])

    def test_different_physical_floor_keeps_its_own_owner(self):
        upper=road('050',[(0,0),(0,20)],['join','upper'],layer=1)
        side=road('350',[(15,3),(0,0)],['upper-side','join'],'residential',layer=1)
        connections=profile_safety.junction_connections([upper,side,self.a,self.c])
        self.assertEqual({(a['id'],b['id']) for a,b,_,_ in connections},{('350','050'),('300','100')})

    def test_coincident_coordinates_without_shared_source_node_do_not_connect(self):
        self.c['sourceNodeIds']=['osm:other-side','osm:other-join']
        self.assertEqual(profile_safety.junction_connections([self.a,self.c]),[])


class SurfacePortalTests(unittest.TestCase):
    def setUp(self):
        self.lower=road('tunnel',[(0,-30),(0,0)],['buried','portal'],layer=-1)
        self.connector=road('approach',[(0,0),(0,2)],['portal','junction'],'service')
        self.driveway=road('driveway',[(0,2),(10,2)],['junction','driveway'],'service')
        for f in [self.lower,self.connector,self.driveway]:
            f.update(originalXY=f['xy'],originalNodeIds=[n[4:] for n in f['sourceNodeIds']],tunnel=f is self.lower,bridge=False)

    def test_split_surface_approach_is_an_open_portal_mouth(self):
        graph=tunnel_profiles.SurfacePortalConnections([self.lower,self.connector,self.driveway])
        self.assertEqual(len(graph.mouths(self.lower,self.driveway,4.3)),1)

    def test_coincident_unconnected_driveway_retains_roof_constraint(self):
        self.driveway['originalNodeIds']=['other','driveway']
        graph=tunnel_profiles.SurfacePortalConnections([self.lower,self.connector,self.driveway])
        self.assertEqual(graph.mouths(self.lower,self.driveway,4.3),[])

    def test_distant_connection_does_not_remove_overhead_cover(self):
        graph=tunnel_profiles.SurfacePortalConnections([self.lower,self.connector,self.driveway])
        self.assertEqual(graph.mouths(self.lower,self.driveway,1.5),[])

    def test_real_bridge_and_different_floor_retain_clearance(self):
        self.driveway['bridge']=True
        graph=tunnel_profiles.SurfacePortalConnections([self.lower,self.connector,self.driveway])
        self.assertEqual(graph.mouths(self.lower,self.driveway,4.3),[])
        self.driveway['bridge']=False;self.driveway['layer']=1
        graph=tunnel_profiles.SurfacePortalConnections([self.lower,self.connector,self.driveway])
        self.assertEqual(graph.mouths(self.lower,self.driveway,4.3),[])


class SuccessfulParentCacheTests(unittest.TestCase):
    def setUp(self):
        frame=json.loads((Path(__file__).parent/'Fixtures/manual-grade-frame.json').read_text())
        self.frame=RegionFrame(**frame)

    def test_new_station_bounded_numeric_recipe_does_not_admit_old_parent(self):
        self.assertEqual(parent_versions(SOURCE,self.frame,True),[])
        self.assertEqual(parent_versions(SOURCE,self.frame,False),[])
        self.assertEqual(parent_versions(SOURCE,dataclasses.replace(self.frame,height_origin=35.),True),[])

    def test_unreviewed_future_recipe_does_not_inherit_compatibility(self):
        policy=json.loads((SOURCE/'Compatibility/JunctionOwnerParent/policy.json').read_text())
        with tempfile.TemporaryDirectory() as tmp:
            root=Path(tmp)
            names=set(policy['files']+policy['optional'])|set(policy['overrides'].values())|{'Compatibility/JunctionOwnerParent/policy.json'}
            for name in names:
                target=root/name;target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes((SOURCE/name).read_bytes())
            # The new station-bound rule already differs from the reviewed
            # parent policy. Further edits must keep that boundary closed.
            self.assertEqual(parent_versions(root,self.frame,True),[])
            (root/'profile_safety.py').write_text('unreviewed different numerical rule')
            self.assertEqual(parent_versions(root,self.frame,True),[])

    def test_verified_cache_keeps_original_generator_label_and_bytes(self):
        with tempfile.TemporaryDirectory() as tmp:
            cache=Path(tmp)
            # Isolate cache-byte/provenance handling from eligibility, checked
            # above. This fixture does not admit an old real-world generator.
            with patch('legacy_success_cache.parent_versions',return_value=['reviewed-cache-fixture']):
                p=area_pipeline.Pipeline(cache,lambda *a,**k:None,self.frame,os_buildings=True)
            version,folder=p.parent_prepared[0];folder.mkdir(parents=True,exist_ok=True)
            model=dict(tileX=3,tileZ=0,coreMinX=4608,coreMinZ=0,coreMaxX=6144,coreMaxZ=1536,features=[])
            payload=json.dumps(model).encode();source=folder/'3_0.json';source.write_bytes(payload)
            manifest=dict(generator=version,file='3_0.json',sha256=hashlib.sha256(payload).hexdigest(),createdUTC=time.time(),tile=[3,0])
            (folder/'3_0.manifest.json').write_text(json.dumps(manifest))
            found,receipt,hit=p._prepare_locked((3,0))
            self.assertTrue(hit);self.assertEqual(found,model);self.assertEqual(receipt['generator'],version)
            self.assertEqual((p.prepared/'3_0.json').read_bytes(),payload)
            self.assertNotEqual(version,p.version)
            source.write_bytes(b'corrupted immutable fixture')
            class NoFetch(BaseException):pass
            with patch.object(area_pipeline,'fetch',side_effect=NoFetch):
                with self.assertRaises(NoFetch):p._prepare_locked((3,0))


if __name__=='__main__':unittest.main()
