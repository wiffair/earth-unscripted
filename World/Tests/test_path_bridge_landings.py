"""Short source-connected landings must not remove genuine underpasses."""
import copy,json,unittest
from pathlib import Path
import numpy as np
from shapely import wkt
from shapely.geometry import Point
import road_layout
from structure_mouths import BridgeApproachMouths


def retained():
    def decode(value):
        if isinstance(value,dict) and '__wkt__' in value:return wkt.loads(value['__wkt__'])
        if isinstance(value,dict):return {k:decode(v) for k,v in value.items()}
        if isinstance(value,list):return [decode(v) for v in value]
        return value
    data=decode(json.loads((Path(__file__).parent/'Fixtures/zurich-short-path-bridge-landing.json').read_text()))
    for feature in data['features']:
        for key in ('xy','originalXY','stations','sourceStations','heights','raw'):
            if key in feature:feature[key]=np.asarray(feature[key])
    return data


class PathBridgeLandings(unittest.TestCase):
    def test_actual_short_connector_opens_landing_but_keeps_real_crossing(self):
        data=retained();features=data['features'];by_id={f['id']:f for f in features}
        bridge=by_id['147650717'];lower=by_id['1138709687']
        mouths=BridgeApproachMouths(features,[]).windows(bridge,lower)
        self.assertEqual(1,len(mouths))
        coordinate,radius=mouths[0]
        self.assertGreater(radius,3.2);self.assertLess(radius,3.4)
        np.testing.assert_allclose(coordinate,bridge['originalXY'][-1])
        crossing=data['crossings'][0];point=Point(crossing['x'],crossing['z'])
        self.assertGreater(point.distance(Point(coordinate)),radius+10.)
        overlap=road_layout.paved_footprint(bridge).intersection(road_layout.paved_footprint(lower))
        trimmed=overlap.difference(Point(coordinate).buffer(radius))
        self.assertFalse(trimmed.is_empty)
        self.assertTrue(trimmed.covers(point))
        self.assertLess(trimmed.area,overlap.area)

    def test_coincident_independent_source_nodes_do_not_open_a_landing(self):
        features=retained()['features']
        connector=next(f for f in features if f['id']=='1138709688')
        connector['originalNodeIds']=[str(x)+'-independent' for x in connector['originalNodeIds']]
        bridge=next(f for f in features if f['id']=='147650717')
        lower=next(f for f in features if f['id']=='1138709687')
        self.assertEqual([],BridgeApproachMouths(features,[]).windows(bridge,lower))

    def test_other_floor_tunnel_or_public_road_cannot_supply_path_connector(self):
        for change in ({'tags':{'level':'-1'}},{'tunnel':True},{'category':'road'}):
            with self.subTest(change=change):
                features=retained()['features']
                connector=next(f for f in features if f['id']=='1138709688');connector.update(change)
                by_id={f['id']:f for f in features}
                self.assertEqual([],BridgeApproachMouths(features,[]).windows(by_id['147650717'],by_id['1138709687']))

    def test_long_connector_and_missing_source_identity_remain_strict(self):
        for long in (False,True):
            with self.subTest(long=long):
                features=retained()['features'];connector=next(f for f in features if f['id']=='1138709688')
                if long:
                    connector['originalXY']=copy.deepcopy(connector['originalXY'])
                    connector['originalXY'][-2]=connector['originalXY'][-1]+np.array([5.,0.])
                else:connector.pop('originalNodeIds')
                by_id={f['id']:f for f in features}
                self.assertEqual([],BridgeApproachMouths(features,[]).windows(by_id['147650717'],by_id['1138709687']))


if __name__=='__main__':unittest.main()
