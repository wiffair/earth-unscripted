using System;using System.Collections.Generic;using System.Linq;using UnityEngine;namespace EarthUnscripted.NewbridgePrototype {public sealed partial class NewbridgeWorld {
        static float ProducedGround(StructuralContext context,float x,float z)
        {
            if(context.PavedGround(x,z,out float paved))return paved;
            float original=context.RawHeight(x,z), result=original, best=float.MaxValue;
            var nearby=context.Nearby(x,z);
            if (nearby.Count==0) return context.LowerSeaBed(x,z,result);
            Feature roadbedOwner=null;
            float roadbedEdge=float.MaxValue,roadbedHeight=0;
            foreach(var segment in nearby)
            {
                var road=segment.feature;
                if(road.category!="road" || road.bridge || road.tunnel)continue;
                float distance=Project(segment,x,z,out float height),edge=distance-LaneProfile.WidthAt(road,new Vector3(x,height,z))*.5f;
                if(edge>2.9f)continue;
                bool overlaps=roadbedOwner!=null && roadbedOwner!=road && edge<=0 && roadbedEdge<=0;
                if(roadbedOwner!=null && (overlaps?road.surfacePriority>=roadbedOwner.surfacePriority:edge>=roadbedEdge))continue;
                roadbedOwner=road;roadbedEdge=edge;
                roadbedHeight=context.Surface(road,new Vector3(x,height,z)).y;
            }
            // A ground road owns its embankment across asphalt and the coarse
            // terrain triangle apron. Lower paths, incoming roads and culverted
            // streams must not dig an open trench through that support. Bridges
            // and tunnel floors are excluded so genuine underpasses remain open.
            if(roadbedOwner!=null)return roadbedHeight-.20f;
            foreach (var segment in nearby)
            {
                var f=segment.feature;
                if (f.bridge || f.tunnel || f.category=="water") continue;
                float distance=Project(segment,x,z,out float height),edge=distance-LaneProfile.WidthAt(f,new Vector3(x,height,z))*.5f;
                if (edge>10 || edge>=best) continue;
                best=edge;
                float recess=f.category=="rail"?.52f:f.category=="path"?.13f:.10f;
                float blend=1-Mathf.SmoothStep(0,1,Mathf.Clamp01((edge-2)/8));
                result=Mathf.Lerp(original,height-recess,blend);
            }
            foreach (var segment in nearby)
            {
                var f=segment.feature;
                if(f.tunnel)continue;
                float distance=Project(segment,x,z,out float height);
                // Even a bridge endpoint may meet a retained DTM bank. Keep its
                // complete deck footprint clear without raising lower corridors.
                if(f.bridge)
                {
                    // Excavation stops at the actual span ends. Extending the
                    // endpoint projection into the approach made decks float.
                    var first=f.points[0];var last=f.points.Last();
                    var startDirection=Vector3.ProjectOnPlane(f.points[1]-first,Vector3.up);
                    var endDirection=Vector3.ProjectOnPlane(last-f.points[f.points.Length-2],Vector3.up);
                    var location=new Vector3(x,0,z);
                    bool withinEnds=Vector2.Distance(new Vector2(first.x,first.z),new Vector2(last.x,last.z))<.01f || Vector3.Dot(location-new Vector3(first.x,0,first.z),startDirection)>=0 && Vector3.Dot(location-new Vector3(last.x,0,last.z),endDirection)<=0;
                    if(withinEnds&&distance<LaneProfile.WidthAt(f,new Vector3(x,height,z))*.5f+2.9f)result=Mathf.Min(result,height-DeckDepth-.1f);
                    continue;
                }
                if(f.category=="road"&&distance<LaneProfile.WidthAt(f,new Vector3(x,height,z))*.5f+2.9f)
                    result=Mathf.Min(result,height-.20f);
                if (f.category=="rail" && distance<LaneProfile.WidthAt(f,new Vector3(x,height,z))*.5f+2.9f)
                    result=Mathf.Min(result,height-.52f);
                if (f.category=="path" && distance<LaneProfile.WidthAt(f,new Vector3(x,height,z))*.5f+2.9f)
                    result=Mathf.Min(result,height-.16f);
                if (f.category=="water" && distance<f.width*.5f+2.5f)
                    {
                    float radius=Mathf.Max(.5f,f.width*.55f);
                    float depth=Mathf.Clamp(f.width*.13f,.8f,5)*Mathf.Sqrt(Mathf.Clamp01(1-distance/radius));
                    result=Mathf.Min(result,height-Mathf.Max(.15f,depth));
                    }
            }
            return context.LowerSeaBed(x,z,result);
        }
        static bool ProducedBridgeBarrierClear(StructuralContext context,Vector3 a,Vector3 b,Feature owner)
        {
            foreach(var point in Enumerable.Range(0,Mathf.Max(2,Mathf.CeilToInt(Vector3.Distance(a,b))+1)).Select(i=>Vector3.Lerp(a,b,(float)i/Mathf.Max(1,Mathf.CeilToInt(Vector3.Distance(a,b))))))
            {
                var nearby=context.Nearby(point.x,point.z);if(nearby.Count==0)continue;
                foreach(var segment in nearby)
                {
                    var other=segment.feature;
                    if(other.sourceId==owner.sourceId)continue;
                    if(other.category=="rail"&&!other.tunnel)
                    {
                        float d=Project(segment,point.x,point.z,out float railHeight);
                        float width=Mathf.Max(4.2f,other.railClearanceWidth);
                        if(d<width*.5f+.15f&&point.y+.75f>=railHeight-.45f&&point.y-.45f<railHeight+Mathf.Max(4.5f,other.railClearanceHeight))return false;
                        continue;
                    }
                    if(other.category!="road")continue;
                    float distance=Project(segment,point.x,point.z,out float height);
                    if((ProducedPathSharesRoadLevel(context,owner,other)||Mathf.Abs(height-point.y)<.75f) && distance<LaneProfile.WidthAt(other,point)*.5f+.6f)return false;
                }
            }
            return true;
        }
        static void ProducedBridgeAbutments(StructuralContext context,StructuralSink batch,Feature feature,float x,float z)
        {
            if(Vector3.Distance(feature.points[0],feature.points.Last())<.01f)return;
            foreach(int end in new[]{0,feature.points.Length-1})
            {
                var canonical=feature.points[end];
                var point=canonical+Join(feature.points,end)*LaneProfile.CentreAt(feature,canonical);
                if(point.x<x||point.x>=x+ChunkSize||point.z<z||point.z>=z+ChunkSize)continue;
                var nearby=context.Nearby(point.x,point.z);if(nearby.Count==0)continue;
                bool approach=nearby.Any(segment=>segment.feature.category==feature.category&&!segment.feature.bridge&&!segment.feature.tunnel&&segment.feature.points.Any(other=>Vector3.Distance(canonical,other)<.1f));
                if(!approach)continue;
                var side=Join(feature.points,end).normalized;
                bool clear=true;
                foreach(float offset in new[]{-LaneProfile.WidthAt(feature,canonical)*.5f,0,LaneProfile.WidthAt(feature,canonical)*.5f})
                {
                    var sample=point+side*offset;
                    foreach(var segment in nearby)
                    {
                        if(segment.feature.category=="water")continue;
                        float distance=Project(segment,sample.x,sample.z,out float height);
                        if(Mathf.Abs(height-point.y)>1 && distance<LaneProfile.WidthAt(segment.feature,sample)*.5f+1.5f)clear=false;
                    }
                }
                if(!clear)continue;
                var direction=Vector3.ProjectOnPlane(feature.points[end==0?1:end-1]-point,Vector3.up).normalized;
                float bottom=Mathf.Min(context.Ground(point.x,point.z)-point.y-.2f,-1.5f);
                batch.Box(point-direction*.6f,point+direction*.6f,side,side,LaneProfile.WidthAt(feature,canonical)*.5f+.35f,bottom,-DeckDepth);
            }
        }
        static bool ProducedTunnelWallClear(StructuralContext context,Feature owner,Vector3 a,Vector3 b)
        {
            foreach(var point in new[]{a,(a+b)*.5f,b})
            {
                // The numeric source-node portal owns this finite surface
                // mouth. A side wall must not cut across its exposed paving.
                // Unrelated, remote, other-floor and deep tunnel walls remain.
                if(ExposedPortalPavement(owner,point))return false;
                var nearby=context.Nearby(point.x,point.z);
                if(nearby.Count==0)continue;
                foreach(var segment in nearby)
                {
                    if(!SharedTunnel(owner,segment.feature))continue;
                    float distance=Project(segment,point.x,point.z,out float height);
                    if(distance<LaneProfile.WidthAt(segment.feature,point)*.5f+.2f && Mathf.Abs(height-point.y)<1.5f)return false;
                }
            }
            return true;
        }
        static void ProducedTunnelLining(StructuralContext context,StructuralSink batch,Feature owner,Vector3 a,Vector3 b,Vector3 sideA,Vector3 sideB,float halfWidth,float clearance,bool bored)
        {
            // The whole bore, including the verge between asphalt and lining,
            // needs a physical floor even under deep cover.
            float floorOffset=owner.category=="rail"?-.56f:owner.category=="path"?-.14f:-.08f;
            Vector3 Floor(Vector3 point)=> (owner.category=="road"?context.Surface(owner,point):point)+Vector3.up*floorOffset;
            float leftA=-halfWidth,rightA=halfWidth,leftB=-halfWidth,rightB=halfWidth;
            bool profiled=owner.category=="road"&&LaneProfile.Has(owner);
            if(profiled){var first=LaneProfile.At(owner,a);var last=LaneProfile.At(owner,b);float pad=halfWidth-owner.width*.5f;leftA=first.PavedLeft-pad;rightA=first.PavedRight+pad;leftB=last.PavedLeft-pad;rightB=last.PavedRight+pad;}
            float Offset(float x,bool end)=>profiled?Mathf.Lerp(end?leftB:leftA,end?rightB:rightA,(x+halfWidth)/(2*halfWidth)):x;
            var fa=Floor(a+sideA*Offset(-halfWidth,false));var fb=Floor(b+sideB*Offset(-halfWidth,true));
            var fc=Floor(b+sideB*Offset(halfWidth,true));var fd=Floor(a+sideA*Offset(halfWidth,false));
            // Floor publication waits for the resolved shared-bore/arch envelope.

            // A walking gallery or joining bore inside the same road tunnel
            // shares its vehicle-height ceiling. Its independent 2.7 m path
            // roof must not hang across the carriageway at their source join.
            foreach(float along in new[]{0f,.5f,1f})
                foreach(float across in new[]{-1f,0f,1f})
                {
                    var floor=Vector3.Lerp(a,b,along)+Vector3.Lerp(sideA,sideB,along)*Mathf.Lerp(Offset(halfWidth*across,false),Offset(halfWidth*across,true),along);
                    var nearby=context.Nearby(floor.x,floor.z);
                    if(nearby.Count==0)continue;
                    foreach(var segment in nearby)
                    {
                        if(!SharedTunnel(owner,segment.feature))continue;
                        float distance=Project(segment,floor.x,floor.z,out float height);
                        if(distance<LaneProfile.WidthAt(segment.feature,floor)*.5f+.8f && Mathf.Abs(height-floor.y)<1.5f)
                            clearance=Mathf.Max(clearance,height+segment.feature.tunnelClearance+.02f-floor.y);
                    }
                }
            // The arch is optional visual depth. A shallow underpass must fit
            // beneath overlapping surface roads and higher tunnel layers,
            // including their edges. Underground crossings are still crossings.
            float archRise=bored&&owner.tunnelKind!="avalanche_protector"?1.2f:0;
            foreach(float along in new[]{0f,.5f,1f})
                foreach(float across in new[]{-1f,0f,1f})
                {
                    var floor=Vector3.Lerp(a,b,along)+Vector3.Lerp(sideA,sideB,along)*Mathf.Lerp(Offset(halfWidth*across,false),Offset(halfWidth*across,true),along);
                    var nearby=context.Nearby(floor.x,floor.z);if(nearby.Count==0)continue;
                    foreach(var segment in nearby)
                    {
                        var upper=segment.feature;if(upper==owner||upper.category!="road"||(upper.tunnel&&upper.layer<=owner.layer))continue;
                        float distance=Project(segment,floor.x,floor.z,out float height);
                        if(distance<LaneProfile.WidthAt(upper,floor)*.5f+.8f && height>floor.y+.75f)
                            archRise=Mathf.Min(archRise,Mathf.Max(0,height-.35f-floor.y-clearance));
                    }
                }
            float boreEnvelope=Mathf.Max(clearance+archRise+a.y-Mathf.Min(fa.y,fd.y),clearance+archRise+b.y-Mathf.Min(fb.y,fc.y));
            if(batch.TunnelTop!=null){batch.TunnelTop(owner,fa,fb,fc,boreEnvelope);batch.TunnelTop(owner,fa,fc,fd,boreEnvelope);}
            else {batch.Top(fa,fb,fc);batch.Top(fa,fc,fd);}
            Vector2 previous=new Vector2(-halfWidth,-.15f);
            for(int section=0;section<=13;section++)
            {
                Vector2 next;
                if(section==0)next=new Vector2(-halfWidth,clearance);
                else if(section==13)next=new Vector2(halfWidth,-.15f);
                else
                {
                    float angle=Mathf.PI*(1-(section-1)/11f);
                    next=new Vector2(halfWidth*Mathf.Cos(angle),clearance+archRise*Mathf.Sin(angle));
                }
                var p=a+sideA*Offset(previous.x,false)+Vector3.up*previous.y;
                var q=b+sideB*Offset(previous.x,true)+Vector3.up*previous.y;
                var r=b+sideB*Offset(next.x,true)+Vector3.up*next.y;
                var t=a+sideA*Offset(next.x,false)+Vector3.up*next.y;
                bool wallClear=section!=0&&section!=13 || ProducedTunnelWallClear(context,owner,
                    a+sideA*Offset(section==0?-halfWidth:halfWidth,false),b+sideB*Offset(section==0?-halfWidth:halfWidth,true));
                if(wallClear && !(section==0&&owner.galleryOpenLeft)&&!(section==13&&owner.galleryOpenRight))batch.Quad(t,r,q,p);
                previous=next;
            }
        }
        static Feature ProducedSharedBridgeRoad(Map source,Feature pathOwner)
        {
            if(pathOwner==null||pathOwner.category!="path"||!pathOwner.bridge||pathOwner.tunnel||pathOwner.points.Length<3)return null;
            if(source==null)return null;
            Feature best=null;float score=float.PositiveInfinity;
            foreach(var road in source.features)
            {
                if(road.category!="road"||!road.bridge||road.tunnel||road.layer!=pathOwner.layer||(road.level??"0")!=(pathOwner.level??"0")||road.points.Length<3)continue;
                float maximum=road.width*.5f+pathOwner.width*.5f+3;
                var start=pathOwner.points[0];var end=pathOwner.points[pathOwner.points.Length-1];
                if(Vector3.ProjectOnPlane(end-start,Vector3.up).sqrMagnitude<20*20)continue;
                if(!NearestBridgePoint(road,start,out var first,out var firstTangent,out float firstGap)||firstGap>maximum||Mathf.Abs(first.y-start.y)>2)continue;
                if(!NearestBridgePoint(road,end,out var last,out var lastTangent,out float lastGap)||lastGap>maximum||Mathf.Abs(last.y-end.y)>2)continue;
                var startDirection=Vector3.ProjectOnPlane(pathOwner.points[1]-start,Vector3.up).normalized;
                var endDirection=Vector3.ProjectOnPlane(end-pathOwner.points[pathOwner.points.Length-2],Vector3.up).normalized;
                if(Mathf.Abs(Vector3.Dot(startDirection,firstTangent))<.94f||Mathf.Abs(Vector3.Dot(endDirection,lastTangent))<.94f)continue;
                int middle=pathOwner.points.Length/2;var centre=pathOwner.points[middle];
                if(!NearestBridgePoint(road,centre,out _,out var middleTangent,out float middleGap)||middleGap>maximum)continue;
                var pathTangent=Vector3.ProjectOnPlane(pathOwner.points[middle+1]-pathOwner.points[middle-1],Vector3.up).normalized;
                if(Mathf.Abs(Vector3.Dot(pathTangent,middleTangent))<.94f)continue;
                float candidate=firstGap+lastGap+middleGap;if(candidate<score){best=road;score=candidate;}
            }
            // Nearby parallel paths which share both bridge ends use one deck
            // profile. Independent crossing/higher footbridges retain their own.
            return best;
        }
        static Vector3 ProducedBridgeSurfacePoint(StructuralContext context,Feature owner,Vector3 point)
        {
            if(owner.category=="road")return context.Surface(owner,point);
            var road=context.SharedBridgeRoad(owner);
            if(road!=null)
            {
                float nearest=float.PositiveInfinity,height=point.y;
                foreach(var segment in context.OwnSegments(road,point.x,point.z))
                {float gap=Project(segment,point.x,point.z,out float sample);if(gap<nearest){nearest=gap;height=sample;}}
                if(float.IsInfinity(nearest)&&NearestBridgePoint(road,point,out var centre,out _,out _))height=centre.y;
                point.y=height;point.y=context.Surface(road,point).y+KerbLiftMetres;
            }
            return point;
        }
        static void ProducedBridgeDeckBox(StructuralContext context,StructuralSink batch,Feature owner,Vector3 a,Vector3 b,Vector3 sideA,Vector3 sideB,float half,float bottom,float top)
        {
            float leftA=-half,rightA=half,leftB=-half,rightB=half;
            if(owner.category=="road"&&LaneProfile.Has(owner))
            {var first=LaneProfile.At(owner,a);var last=LaneProfile.At(owner,b);float pad=half-owner.width*.5f;leftA=first.PavedLeft-pad;rightA=first.PavedRight+pad;leftB=last.PavedLeft-pad;rightB=last.PavedRight+pad;}
            var al=ProducedBridgeSurfacePoint(context,owner,LaneProfile.Has(owner)?a+sideA*leftA:a-sideA*half);var ar=ProducedBridgeSurfacePoint(context,owner,LaneProfile.Has(owner)?a+sideA*rightA:a+sideA*half);
            var bl=ProducedBridgeSurfacePoint(context,owner,LaneProfile.Has(owner)?b+sideB*leftB:b-sideB*half);var br=ProducedBridgeSurfacePoint(context,owner,LaneProfile.Has(owner)?b+sideB*rightB:b+sideB*half);
            batch.Solid(al,bl,br,ar,bottom,top);
            var up=Vector3.up*top;var down=Vector3.up*bottom;
            batch.Quad(al+up,bl+up,br+up,ar+up);batch.Quad(al+down,ar+down,br+down,bl+down);
            batch.Quad(al+down,bl+down,bl+up,al+up);batch.Quad(ar+down,ar+up,br+up,br+down);
            batch.Quad(al+down,al+up,ar+up,ar+down);batch.Quad(bl+down,br+down,br+up,bl+up);
        }
}}
