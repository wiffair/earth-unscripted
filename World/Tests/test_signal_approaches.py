import unittest
import numpy as np
from shapely.geometry import LineString
from transport_metadata import controls

class Identity:
    def transform(self,x,y):return x,y

def road(name,points,nodes,oneway=False,height=0):
    line=LineString(points)
    stations=np.r_[0,np.cumsum(np.linalg.norm(np.diff(np.asarray(points),axis=0),axis=1))]
    return dict(id=name,sourceId=name,category="road",kind="primary",sourceNodeIds=["osm:"+str(n) for n in nodes],tags={},xy=np.asarray(points,dtype=float),line=line,stations=stations,heights=np.full(len(points),height,dtype=float),oneway=oneway,roundabout=False,width=7,layer=0,bridge=False,tunnel=False)

def signal(n,x,z,direction="forward",**tags):
    return dict(type="node",id=n,lon=x,lat=z,tags={"highway":"traffic_signals","traffic_signals:direction":direction,**tags})

def run(roads,nodes):
    controls({"elements":nodes},roads,Identity(),np.zeros(2))
    return [c for f in roads for c in f["controls"] if c["kind"]=="traffic_signals"]

def main():return road("main",[(0,-80),(0,-10),(0,0),(0,12),(0,80)],[1,2,3,4,5])
def cross():return road("cross",[(-40,0),(0,0),(40,0)],[6,3,7])

class SignalApproaches(unittest.TestCase):
    def test_near_far_heads_one_approach_stop(self):
        cs=run([main(),cross()],[signal(2,0,-10),signal(4,0,12)])
        primary=[c for c in cs if not c.get("signalSecondary",False)]
        self.assertEqual(len(primary),1,"Mapped secondary heads must not add another stop")
        self.assertEqual(primary[0]["z"],-10)
        self.assertEqual(len({c["signalApproach"] for c in cs}),1)
        self.assertEqual(len(cs),2,"Far-side lamp must remain present")

    def test_far_side_only_infers_upstream_line_on_its_owned_way(self):
        incoming=road("incoming",[(0,-80),(0,0)],[1,3])
        outgoing=road("outgoing",[(0,0),(0,12),(0,80)],[3,4,5])
        cs=run([incoming,outgoing,cross()],[signal(4,0,12)])
        stop=[c for c in incoming["controls"] if c["kind"]=="traffic_signals" and not c.get("signalSecondary",False)]
        self.assertEqual(len(stop),1)
        self.assertTrue(stop[0]["signalStopOnly"])
        self.assertLess(stop[0]["z"],0)
        self.assertTrue(next(c for c in cs if c["id"].startswith("outgoing:"))["signalSecondary"])

    def test_inferred_line_stays_before_the_crossing_carriageway(self):
        incoming=road("incoming",[(0,-80),(0,0)],[1,3])
        outgoing=road("outgoing",[(0,0),(0,12),(0,80)],[3,4,5])
        wide=cross();wide["width"]=24
        run([incoming,outgoing,wide],[signal(4,0,12)])
        stop=next(c for c in incoming["controls"] if c.get("signalStopOnly"))
        self.assertLess(stop["z"],-12)

    def test_split_ways_do_not_add_a_second_stop(self):
        incoming=road("incoming",[(0,-80),(0,-10),(0,0)],[1,2,3])
        outgoing=road("outgoing",[(0,0),(0,12),(0,80)],[3,4,5])
        cs=run([incoming,outgoing,cross()],[signal(2,0,-10),signal(4,0,12)])
        self.assertEqual(sum(not c.get("signalSecondary",False) for c in cs),1)
        self.assertFalse(any(c.get("signalStopOnly",False) for c in cs))

    def test_distinct_close_topological_junctions_remain_independent(self):
        a=road("main",[(0,-40),(0,-8),(0,0),(0,12),(0,20),(0,40)],[1,2,3,4,8,5])
        b=road("nextcross",[(-40,20),(0,20),(40,20)],[9,8,10])
        cs=run([a,cross(),b],[signal(2,0,-8),signal(4,0,12)])
        self.assertEqual(sum(not c.get("signalSecondary",False) for c in cs),2)
        self.assertEqual(len({c["group"] for c in cs}),2)

    def test_pedestrian_crossing_not_folded_into_road_junction(self):
        cs=run([main(),cross()],[signal(2,0,-10),signal(4,0,12,crossing="traffic_signals")])
        self.assertEqual(sum(not c.get("signalSecondary",False) for c in cs),2)
        self.assertEqual(len({c["group"] for c in cs}),2)

    def test_opposite_approaches_and_phase_direction_stay_separate(self):
        cs=run([main(),cross()],[signal(2,0,-10),signal(4,0,12,"backward")])
        self.assertEqual(sum(not c.get("signalSecondary",False) for c in cs),2)
        self.assertEqual(len({c["signalApproach"] for c in cs}),2)
        self.assertTrue(all(abs(c["phaseDz"])>.9 for c in cs))

    def test_grade_separated_geometric_crossing_cannot_make_a_junction(self):
        elevated=cross();elevated["heights"][:]=8;elevated["layer"]=1;elevated["bridge"]=True
        cs=run([main(),elevated],[signal(2,0,-10),signal(4,0,12)])
        self.assertEqual(sum(not c.get("signalSecondary",False) for c in cs),2)

    def test_no_topological_junction_preserves_independent_heads(self):
        cs=run([main()],[signal(2,0,-10),signal(4,0,12)])
        self.assertEqual(sum(not c.get("signalSecondary",False) for c in cs),2)

if __name__=="__main__":unittest.main()
