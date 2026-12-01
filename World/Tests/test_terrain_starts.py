"""A roadless spawn reference samples real ground and invents no transport."""
import copy,unittest
import numpy as np
import live_routing,terrain_starts


class TerrainStarts(unittest.TestCase):
    def model(self):
        return dict(nx=3,nz=3,minX=0.,minZ=0.,maxX=128.,maxZ=128.,features=[],
                    heights=[70+x*.1+z*.2 for z in (0,64,128) for x in (0,64,128)],
                    mapDataCoverage=dict(boundedQueryComplete=True,mappedRoadFeatures=0))

    def test_complete_empty_map_initial_guide_samples_nonflat_acquired_ground(self):
        model=self.model();before=copy.deepcopy(model)
        route,_=live_routing.guide(model,dict(x=32.,z=32.,y=9999),[0,1],dict(initialHumanGuide=True))
        self.assertTrue(route['terrainOnly']);self.assertTrue(route['startReferenceOnly'])
        self.assertEqual([],route['sourceWays']);self.assertEqual([],route['speedLimits'])
        for point in route['points']:self.assertAlmostEqual(70+point['x']*.1+point['z']*.2,point['y'])
        self.assertEqual(model,before);self.assertEqual([],model['features'])

    def test_boundary_heading_turns_inward_without_sampling_outside_acquired_ground(self):
        model=self.model();model.update(minZ=-128.,maxZ=0.)
        route,_=terrain_starts.orientation(model,dict(x=0.,z=-.0000038),[0,1])
        self.assertLess(route['points'][-1]['z'],route['points'][0]['z'])
        self.assertTrue(all(-128<=p['z']<=0 and 0<=p['x']<=128 for p in route['points']))

    def sparse_model(self,near=False):
        model=self.model();x=32. if near else 1000.
        model.update(tileX=0,tileZ=0,coreMinX=0,coreMinZ=0,coreMaxX=128,coreMaxZ=128)
        model['features']=[dict(category='road',kind='residential',ref='',roundabout=False,oneway=False,sourceId='actual-road',points=[dict(x=x,y=74.,z=32.),dict(x=x,y=86.,z=96.)])]
        model['mapDataCoverage']['mappedRoadFeatures']=1
        return model

    def test_complete_sparse_area_keeps_remote_roads_and_allows_initial_human_terrain_start(self):
        model=self.sparse_model();before=copy.deepcopy(model)
        route,_=live_routing.guide(model,dict(x=32,z=32),[0,1],dict(initialHumanGuide=True))
        self.assertTrue(route['terrainOnly']);self.assertTrue(route['startReferenceOnly']);self.assertEqual([],route['sourceWays'])
        self.assertEqual(model,before)
        for p in route['points']:self.assertAlmostEqual(70+p['x']*.1+p['z']*.2,p['y'])
        with self.assertRaises(live_routing.NoRoadBinding):live_routing.guide(model,dict(x=32,z=32),[0,1],{})
        model['mapDataCoverage']['boundedQueryComplete']=False
        with self.assertRaises(ValueError):live_routing.guide(model,dict(x=32,z=32),[0,1],dict(initialHumanGuide=True))

    def test_nearby_road_still_uses_source_road_and_malformed_graph_is_not_swallowed(self):
        model=self.sparse_model(near=True)
        destination=dict(initialHumanGuide=True,x=32,z=100,name='fixture',radiusMetres=10)
        route,_=live_routing.guide(model,dict(x=32,z=32),[0,1],destination)
        self.assertNotIn('terrainOnly',route);self.assertIn('actual-road',route['sourceWays'])
        model['features'][0]['sourceNodeIds']=[1]
        with self.assertRaisesRegex(ValueError,'identity mismatch'):live_routing.guide(model,dict(x=32,z=32),[0,1],destination)

    def test_missing_map_proof_mapped_roads_nodata_and_uncovered_starts_stay_refused(self):
        model=self.model()
        variants=[]
        for update in [dict(mapDataCoverage={}),dict(features=[dict(category='road')]),
                       dict(heights=[float('nan')]*9),dict(heights=[70]*8)]:
            item=copy.deepcopy(model);item.update(update);variants.append(item)
        for variant in variants:
            with self.subTest(variant=variant),self.assertRaises(ValueError):terrain_starts.orientation(variant,dict(x=32,z=32),[0,1])
        with self.assertRaisesRegex(ValueError,'outside acquired'):terrain_starts.orientation(model,dict(x=-1,z=32),[0,1])
        with self.assertRaisesRegex(ValueError,'heading'):terrain_starts.orientation(model,dict(x=32,z=32),[np.inf,1])


if __name__=='__main__':unittest.main()
