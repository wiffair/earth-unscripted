"""Focused synthetic checks; intentionally not executed by the staging agent.

Run with staged road_layout plus the canonical lane_transitions on PYTHONPATH.
No solver, maps, native runtime or height fitting is required.
"""
import copy
import unittest
import road_layout


def source(identity, nodes, tags=None, xy=None, country='US', traffic='right'):
    tags=dict(dict(highway='motorway',lanes='3',ref='I 278'),**(tags or {}))
    return dict(sourceId=identity,originalNodeIds=nodes,
        originalXY=xy or [(0.,0.),(100.,0.)],tags=tags,
        layout=road_layout.layout(tags,10.,traffic,tags.get('oneway')=='-1',country),
        oneway=True,layer=int(tags.get('layer','0')),bridge=tags.get('bridge')=='yes',
        tunnel=tags.get('tunnel')=='yes',roundabout=False,speedMps=25.)


def resolved(candidate, neighbour, country='US', traffic='right'):
    refusals=road_layout.structural_shoulder_refusals([candidate,neighbour])
    return road_layout.layout(candidate['tags'],10.,traffic,
        candidate['tags'].get('oneway')=='-1',country,refusals.get(candidate['sourceId']))


class StructuralShoulderGuard(unittest.TestCase):
    def test_exact_endpoint_drawing_layer_and_orientation(self):
        for traffic,country,extra in [('right','US',{}),('right','US',{'oneway':'-1'}),('left','GB',{})]:
            for nodes in ([2,3],[3,2]):
                for structural in ({'tunnel':'yes','layer':'-1'},{'bridge':'yes','layer':'1'}):
                    a=source('a',[1,2],extra,country=country,traffic=traffic)
                    b=source('b',nodes,structural,country=country,traffic=traffic)
                    result=resolved(a,b,country,traffic)
                    self.assertEqual((result['shoulderLeft'],result['shoulderRight']),(0.,0.))
                    self.assertFalse(result['shoulderLeftKnown'])
                    self.assertFalse(result['shoulderRightKnown'])
                    self.assertIn('presence remains unknown',result['shoulderSource'])
                    self.assertEqual(result['travelWidth'],a['layout']['travelWidth'])

    def test_coincident_nodes_interior_nodes_levels_and_missing_context(self):
        a=source('a',[1,2])
        for b in [source('b',[20,30],{'tunnel':'yes'}),
                  source('b',[3,2,4],{'tunnel':'yes'},[(0,0),(50,0),(100,0)]),
                  source('b',[2,3],{'tunnel':'yes','level':'1'}),
                  source('b',[],{'tunnel':'yes'}),source('b',[2,3])]:
            self.assertEqual(resolved(a,b),a['layout'])

    def test_mapped_shoulders_never_overridden(self):
        b=source('b',[2,3],{'tunnel':'yes'})
        for tags in [{'shoulder':'no'},{'shoulder':'both'},
                     {'shoulder:left:width':'1.4'},
                     {'shoulder':'yes','shoulder:surface':'gravel'},
                     {'shoulder:right':'yes','shoulder:right:width':'2.2'}]:
            a=source('a',[1,2],tags)
            self.assertEqual(resolved(a,b),a['layout'])
        a=source('a',[1,2])
        for tags in [{'tunnel':'yes','shoulder':'no'},
                     {'tunnel':'yes','shoulder':'both'},
                     {'tunnel':'yes','shoulder:both:width':'1.2'}]:
            self.assertEqual(resolved(a,source('b',[2,3],tags)),a['layout'])

    def test_no_graph_propagation_or_distance_buffer(self):
        a=source('a',[1,2]);b=source('b',[2,3]);c=source('c',[3,4],{'tunnel':'yes'})
        refusals=road_layout.structural_shoulder_refusals([a,b,c])
        self.assertNotIn('a',refusals)
        self.assertIn('b',refusals)

    def test_reused_layout_cache_cannot_reintroduce_shoulders(self):
        import numpy as np
        import lane_transitions
        a=source('a',[1,2],{'placement':'right_of:1'})
        b=source('b',[2,3],{'tunnel':'yes'},[(100.,0.),(200.,0.)])
        a['_layout']=copy.deepcopy(a['layout'])  # stale inferred cache
        a['layout']=resolved(a,b)
        features=[dict(sourceId='a',category='road',xy=np.array(a['originalXY']),
            **a['layout'])]
        lane_transitions.apply_source_profiles(features,[a,b],'right')
        self.assertEqual(a['_layout']['shoulderLeft'],0.)
        self.assertEqual(a['_layout']['shoulderRight'],0.)
        self.assertFalse(a['_layout']['shoulderLeftKnown'])
        for section in features[0]['laneSections']:
            self.assertEqual(section['pavedLeft'],section['laneEdges'][0])
            self.assertEqual(section['pavedRight'],section['laneEdges'][-1])
        for actual,expected in zip(features[0]['laneSections'][0]['laneEdges'],[-10./3.,0.,10./3.,20./3.]):
            self.assertAlmostEqual(actual,expected)


if __name__=='__main__':unittest.main()
