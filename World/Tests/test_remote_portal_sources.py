"""A remote tunnel mouth must have the same actual source incidence per area."""
import copy,json,re
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch
import unittest
import numpy as np
from pyproj import Transformer
from shapely.geometry import LineString
import bridge_sources as sources
import build_map,sampling_requirements,source_topology,tunnel_profiles
from region_frame import RegionFrame


class RemotePortalSources(unittest.TestCase):
    def fixture(self):
        return json.loads((Path(__file__).parent/'Fixtures/new-york-remote-subway-portal.json').read_text())

    def acquire(self,fixture,replies,context=None):
        self.calls=[]
        def fetch(path,frame,query,callback,event,bounds):
            node=int(re.search(r'-node-(\d+)-v1',path.name)[1]);self.calls.append((node,path.name))
            path.write_text(json.dumps(dict(elements=replies.get(node,[]))))
            return dict(file=path.name,sha256='test-receipt',cached=False)
        with TemporaryDirectory() as tmp,patch.object(sources.osm_sources,'acquire',side_effect=fetch):
            return sources.acquire(dict(elements=[fixture['tunnel']]),context or fixture['context'],
                RegionFrame(**fixture['frame']),Path(tmp),'area',None,lambda *a,**k:None)

    def feature(self,way,frame):
        transform=Transformer.from_crs(4326,frame.world_projection,always_xy=True)
        original=np.asarray([transform.transform(p['lon'],p['lat']) for p in way['geometry']])-frame.world_origin
        stations,xy=build_map.line_samples(LineString(original));raw=np.full(len(xy),40.)
        return dict(id=str(way['id']),category='rail',tags=way['tags'],originalXY=original,
            originalNodeIds=way['nodes'],xy=xy,stations=stations,raw=raw,heights=raw.copy(),
            tunnel=sampling_requirements.is_tunnel(way['tags'],'rail'),bridge=sources.bridge(way),
            sourceNodeIds=source_topology.point_identities(str(way['id']),original,way['nodes'],xy),
            portalHeights=[40.,40.])

    def test_actual_bridge_portal_is_retained_and_classified_consistently(self):
        fixture=self.fixture();original=copy.deepcopy(fixture);frame=RegionFrame(**fixture['frame'])
        before=self.feature(fixture['tunnel'],frame);tunnel_profiles.plan([before]);self.assertEqual(before['surfacePortals'],[False,False])
        result,receipts,_=self.acquire(fixture,{fixture['portalNode']:[fixture['tunnel'],fixture['exposed']]})
        ways={w['id']:w for w in result['elements']}
        self.assertTrue(ways[fixture['exposed']['id']]['_bridgePlanningContext'])
        self.assertIn((fixture['portalNode'],frame.identifier+'-portal-node-'+str(fixture['portalNode'])+'-v1.json'),self.calls)
        features=[self.feature(w,frame) for w in ways.values()]
        tunnel_profiles.plan(features)
        after=next(f for f in features if f['id']==str(fixture['tunnel']['id']))
        self.assertEqual(after['surfacePortals'],[True,False])
        self.assertTrue(receipts);self.assertEqual(fixture,original)

    def test_nearby_unconnected_bridge_cannot_open_a_portal(self):
        fixture=self.fixture();other=copy.deepcopy(fixture['exposed']);other['nodes']=[100000001,100000002]
        result,_,_=self.acquire(fixture,{fixture['portalNode']:[other]})
        self.assertEqual([fixture['tunnel']['id']],[w['id'] for w in result['elements']])

    def test_different_transport_category_cannot_open_a_rail_portal(self):
        fixture=self.fixture();other=copy.deepcopy(fixture['exposed']);other['tags']=dict(highway='primary',bridge='yes')
        result,_,_=self.acquire(fixture,{fixture['portalNode']:[other]})
        self.assertEqual([fixture['tunnel']['id']],[w['id'] for w in result['elements']])

    def test_changed_shared_node_coordinate_is_refused(self):
        fixture=self.fixture();other=copy.deepcopy(fixture['exposed']);i=other['nodes'].index(fixture['portalNode']);other['geometry'][i]['lon']+=.001
        with self.assertRaisesRegex(ValueError,'coordinate mismatch'):
            self.acquire(fixture,{fixture['portalNode']:[other]})

    def test_unselected_remote_tunnel_does_not_expand_source_context(self):
        fixture=self.fixture();self.acquire(fixture,{},[1e6,1e6,1e6+100,1e6+100])
        self.assertEqual(self.calls,[])

    def test_remote_endpoint_distance_budget_is_not_silently_truncated(self):
        fixture=self.fixture();fixture['tunnel']['geometry'][-1]['lon']+=1.
        with self.assertRaisesRegex(ValueError,'distance budget'):self.acquire(fixture,{})

    def test_endpoint_query_budget_is_a_hard_failure(self):
        with patch.object(sources,'MAXIMUM_WAYS',0),self.assertRaisesRegex(ValueError,'query budget'):
            self.acquire(self.fixture(),{})


if __name__=='__main__':unittest.main()
