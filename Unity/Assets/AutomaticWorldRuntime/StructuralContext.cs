using System;using System.Collections.Generic;using System.Linq;using UnityEngine;namespace EarthUnscripted.NewbridgePrototype {public sealed partial class NewbridgeWorld {
        readonly struct StructuralSegments
        {
            readonly SegmentView owned;readonly SegmentCandidates nearby;readonly List<Segment> source;readonly byte kind;
            internal StructuralSegments(SegmentView value){owned=value;nearby=null;source=null;kind=1;}
            internal StructuralSegments(SegmentCandidates value){owned=default;nearby=value;source=null;kind=2;}
            internal StructuralSegments(List<Segment> value){owned=default;nearby=null;source=value;kind=3;}
            internal int Count=>kind==1?owned.Count:kind==2?nearby?.Count??0:source?.Count??0;
            public Enumerator GetEnumerator()=>new Enumerator(this);
            public bool Any(Func<Segment,bool> predicate){foreach(var item in this)if(predicate(item))return true;return false;}
            public struct Enumerator
            {
                readonly StructuralSegments all;SegmentView.Enumerator owned;int index;
                internal Enumerator(StructuralSegments all){this.all=all;owned=all.owned.GetEnumerator();index=-1;}
                public bool MoveNext()=>all.kind==1?owned.MoveNext():++index<all.Count;
                public Segment Current=>all.kind==1?owned.Current:all.kind==2?all.nearby[index]:all.source[index];
            }
        }
        delegate bool PavedGroundQuery(float x,float z,out float height);
        sealed class StructuralContext
        {
            internal Func<float,float,StructuralSegments> Nearby;
            internal Func<Feature,float,float,StructuralSegments> OwnSegments;
            internal Func<Feature,Vector3,Vector3> Surface;
            internal Func<Feature,Feature> SharedBridgeRoad;
            internal Func<float,float,float> RawHeight,Ground;
            internal Func<float,float,float,float> LowerSeaBed;
            internal PavedGroundQuery PavedGround;
        }
        sealed class StructuralSink
        {
            internal Action<Vector3,Vector3,Vector3> Top;
            internal Action<Feature,Vector3,Vector3,Vector3,float> TunnelTop;
            internal Action<Vector3,Vector3,Vector3,Vector3> Quad;
            internal Action<Vector3,Vector3,Vector3,Vector3,float,float,float> Box;
            internal Action<Vector3,Vector3,Vector3,Vector3,float,float> Solid;
            internal Action<Vector3,Vector3,Vector3,Vector3,float,float> UnknownSupport;
            internal static StructuralSink ForBatch(Batch batch)=>batch.structuralSink??(batch.structuralSink=new StructuralSink{
                Top=(a,b,c)=>RoadTopTriangle(batch,a,b,c),
                TunnelTop=(owner,a,b,c,envelope)=>RoadTopTriangle(batch,a,b,c,false,false,TerrainFeaturePassageProvenance(owner).WithPassageHeight(envelope,TerrainPassageHeightPolicy.RuntimeTunnelEnvelope)),
                Quad=batch.Quad,Box=batch.Box,
                Solid=(a,b,c,d,lo,hi)=>{},UnknownSupport=(a,b,c,d,half,top)=>{}
            });
        }
        StructuralContext runtimeStructuralContext;
        StructuralContext RuntimeStructuralContext()=>runtimeStructuralContext??(runtimeStructuralContext=new StructuralContext{
            Nearby=StructuralNearby,OwnSegments=SurfaceSegments,Surface=(f,p)=>RoadSurfacePoint(f,p),
            SharedBridgeRoad=SharedBridgeRoad,RawHeight=RawHeight,Ground=Ground,LowerSeaBed=LowerSeaBed,PavedGround=PavedGround
        });
        static bool ProducedPathSharesRoadLevel(StructuralContext context,Feature owner,Feature road)
        {
            if(owner==null||owner.tunnel||road.tunnel||owner.layer!=road.layer||GroundLevel(owner.level)!=GroundLevel(road.level))return false;
            if(owner.bridge||road.bridge)return owner.bridge&&road.bridge&&context.SharedBridgeRoad(owner)?.sourceId==road.sourceId;
            return true;
        }
        static bool ProducedInsideRoad(StructuralContext context,Vector3 point,Feature pathOwner=null)
        {
            var nearby=context.Nearby(point.x,point.z);
            if(nearby.Count==0)return false;
            foreach(var road in nearby)
                if(road.feature.category=="road" && Project(road,point.x,point.z,out float height)<LaneProfile.WidthAt(road.feature,point)*.5f+.04f && (ProducedPathSharesRoadLevel(context,pathOwner,road.feature)||Mathf.Abs(height-point.y)<.45f))return true;
            return false;
        }
        static Vector3 ProducedOutsideRoad(StructuralContext context,Vector3 point,Feature pathOwner=null)
        {
            var nearby=context.Nearby(point.x,point.z);
            if(nearby.Count==0)return point;
            foreach(var road in nearby)
            {
                if(road.feature.category!="road")continue;
                float distance=Project(road,point.x,point.z,out float height);
                if(distance>=LaneProfile.WidthAt(road.feature,point)*.5f+.05f || (!ProducedPathSharesRoadLevel(context,pathOwner,road.feature)&&Mathf.Abs(height-point.y)>=.45f))continue;
                var direction=road.b-road.a;direction.y=0;
                float station=Mathf.Clamp01(Vector3.Dot(point-road.a,direction)/Mathf.Max(1e-8f,direction.sqrMagnitude));
                var centre=Vector3.Lerp(road.a,road.b,station);var normal=point-centre;normal.y=0;
                if(normal.sqrMagnitude>1e-8f)point+=normal.normalized*(LaneProfile.WidthAt(road.feature,point)*.5f+.05f-distance);
            }
            return point;
        }
        static void ProducedBridgeStructures(StructuralContext context,StructuralSink batch,Feature f,Vector3 a,Vector3 b,Vector3 sideA,Vector3 sideB,float station,float lo,float hi,float length)
        {
                        float deckTop=f.category=="rail"?-.55f:f.category=="path"?-.12f:-.025f;
                        ProducedBridgeDeckBox(context,batch,f,a,b,sideA,sideB,f.width*.5f+.12f,-DeckDepth,deckTop);
                        for(int sign=-1;sign<=1;sign+=2)
                        {
                            float offsetA=(f.width*.5f+.16f)*sign,offsetB=offsetA;if(f.category=="road"&&LaneProfile.Has(f)){var first=LaneProfile.At(f,a);var last=LaneProfile.At(f,b);offsetA=sign<0?first.PavedLeft-.16f:first.PavedRight+.16f;offsetB=sign<0?last.PavedLeft-.16f:last.PavedRight+.16f;}var ba=ProducedBridgeSurfacePoint(context,f,a+sideA*offsetA);var bb=ProducedBridgeSurfacePoint(context,f,b+sideB*offsetB);
                            if(ProducedBridgeBarrierClear(context,ba,bb,f))batch.Box(ba,bb,sideA,sideB,.10f,.05f,.75f);
                        }
                        // Supports use whole mapped corridors as exclusion zones.
                        if(Mathf.FloorToInt((station+lo*length)/30)!=Mathf.FloorToInt((station+hi*length)/30))
                        {
                            var centre=(a+b)*.5f;bool allowed=true;var nearby=context.Nearby(centre.x,centre.z);
                            if(nearby.Count>0) foreach(var s in nearby)
                                if(s.feature!=f && Project(s,centre.x,centre.z,out _)<LaneProfile.WidthAt(s.feature,centre)*.5f+3) { allowed=false;break; }
                            float ground=context.Ground(centre.x,centre.z);
                            if(allowed && float.IsNaN(ground)){var forward=(b-a).normalized;batch.UnknownSupport(centre-forward*.7f,centre+forward*.7f,sideA.normalized,sideB.normalized,1,-DeckDepth);}
                            if(allowed && centre.y-ground>2)
                            {
                                var forward=(b-a).normalized;
                                batch.Box(centre-forward*.7f,centre+forward*.7f,sideA.normalized,sideB.normalized,1.0f,ground-centre.y-.3f,-DeckDepth);
                            }
                        }
                    
        }
}}
