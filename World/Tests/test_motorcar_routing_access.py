"""Bus-only streets remain visible but cannot be ordinary car shortcuts."""
import unittest
import live_routing,transport_metadata


class MotorcarRoutingAccess(unittest.TestCase):
    def test_actual_zurich_bahnhofstrasse_bus_permission_is_not_car_permission(self):
        tags=dict(access='no',bus='yes',embedded_rails='tram',highway='service',vehicle='no')
        result=transport_metadata.motorcar_routing(tags)
        self.assertTrue(result['motorcarRoutingForbidden'])
        self.assertEqual('vehicle=no',result['motorcarAccessSource'])
        self.assertEqual('yes',tags['bus']);self.assertEqual('no',tags['access'])

    def test_specific_car_permissions_override_broader_access(self):
        for tags,blocked in [({'access':'no','motorcar':'yes'},False),({'vehicle':'no','motor_vehicle':'permissive'},False),
                ({'access':'yes','motorcar':'no'},True),({'access':'private'},True),({'access':'destination'},False),({},False)]:
            with self.subTest(tags=tags):self.assertEqual(blocked,transport_metadata.motorcar_routing(tags)['motorcarRoutingForbidden'])

    def test_route_filter_retains_full_source_and_forecast_geometry(self):
        def road(identity,start,end,blocked):
            return dict(id=identity,sourceId=identity,category='road',kind='service',ref='',roundabout=False,oneway=False,
                motorcarRoutingForbidden=blocked,sourceNodeIds=['osm:'+start,'osm:'+end],points=[dict(x=0.,y=0.,z=0.),dict(x=10.,y=0.,z=0.)])
        features=[road('public','a','b',False),road('bus-only','c','d',True)]
        model=dict(tileX=0,tileZ=0,features=features)
        graph=live_routing.road_graph([model]);self.assertEqual({'public'},{f['id']for f in graph[-1].values()})
        self.assertEqual(2,len(features));self.assertEqual(4,len(live_routing.road_graph([model],forecast_only=True)[0]))


if __name__=='__main__':unittest.main()
