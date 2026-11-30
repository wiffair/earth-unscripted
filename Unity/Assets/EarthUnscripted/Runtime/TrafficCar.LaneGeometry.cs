using System;
using System.Runtime.CompilerServices;
using UnityEngine;
namespace EarthUnscripted
{
    // Source arc and NewbridgeWorld.Join frame, cached per immutable publication.
    // No source resampling, smoothing, lane re-selection or renderer changes.
    public static class TrafficLaneGeometry
    {
        sealed class Geometry
        {
            internal readonly Vector3[] points,right;
            internal readonly float[] station;
            internal readonly float[] segmentLengths;
            // Lazy immutable source-row cache, shared by both driving sides and
            // scalar cooperation offsets. No per-frame source-height searches.
            readonly float[][] rowOffsets,rowHeights;
            readonly bool[] heightReady;
            GeoRegion heightRegion;
            internal void RowHeight(GeoRegion region,GeoRoad road,int row,float offset,out float height,out float crossSlope)
            {
                using var heightTiming=WorkTelemetry.Measure("traffic.lane-height-row",null,8);
                if(!ReferenceEquals(heightRegion,region))
                {Array.Clear(heightReady,0,heightReady.Length);heightRegion=region;}
                if(!heightReady[row])
                {
                    bool profile=LaneProfile.Has(road);
                    var section=profile?LaneProfile.At(road,station[row]):default;
                    int count=profile?section.Lanes+1:2;
                    var offsets=new float[count];var heights=new float[count];
                    float half=(road.NativeTravelWidth>0?road.NativeTravelWidth:road.width)*.5f;
                    for(int column=0;column<count;column++)
                    {
                        offsets[column]=profile?section.Edge(column):(column==0?-half:half);
                        // Profile row vertices follow lane edges, including
                        // unequal lanes; scalar rows follow RUNNING edges only.
                        // Cosmetic shoulders cannot tilt the running lane.
                        if(column>0&&offsets[column]==offsets[column-1])heights[column]=heights[column-1];
                        else {var point=points[row]+right[row]*offsets[column];heights[column]=region.RoadSurfaceHeightForRoad(road,point.x,point.z);}
                    }
                    rowOffsets[row]=offsets;rowHeights[row]=heights;heightReady[row]=true;
                }
                var edge=rowOffsets[row];var y=rowHeights[row];
                int index=Array.BinarySearch(edge,offset);index=Mathf.Clamp(index>=0?index:~index-1,0,edge.Length-2);
                int next=index+1;while(next<edge.Length-1&&edge[next]-edge[index]<.000001f)next++;
                float width=edge[next]-edge[index];
                crossSlope=width>.000001f?(y[next]-y[index])/width:0;
                height=y[index]+(offset-edge[index])*crossSlope;
            }
            internal Geometry(GeoRoad road)
            {
                points=road.points;right=new Vector3[points.Length];station=new float[points.Length];
                segmentLengths=new float[points.Length-1];
                for(int segment=0;segment<segmentLengths.Length;segment++)segmentLengths[segment]=(points[segment+1]-points[segment]).magnitude;
                rowOffsets=new float[points.Length][];rowHeights=new float[points.Length][];heightReady=new bool[points.Length];
                for(int i=0;i<points.Length;i++)
                {
                    if(i>0)station[i]=station[i-1]+Vector3.Distance(points[i-1],points[i]);
                    var previous=i>0?Side(points[i-1],points[i]):Side(points[0],points[1]);
                    var next=i+1<points.Length?Side(points[i],points[i+1]):previous;
                    if(previous==Vector3.zero)right[i]=next;
                    else if(next==Vector3.zero)right[i]=previous;
                    else {var sum=previous+next;var normal=sum.normalized;right[i]=sum.sqrMagnitude<.01f?next:normal/Mathf.Max(.7f,Vector3.Dot(normal,next));}
                }
            }
        }
        static readonly ConditionalWeakTable<GeoRoad,Geometry> cache=new ConditionalWeakTable<GeoRoad,Geometry>();
        static Vector3 Side(Vector3 a,Vector3 b){var d=b-a;return d.sqrMagnitude<1e-12f?Vector3.zero:new Vector3(d.z,0,-d.x).normalized;}
        static Geometry Map(GeoRoad road)
        {
            var value=cache.GetValue(road,r=>new Geometry(r));
            if(!ReferenceEquals(value.points,road.points)){cache.Remove(road);value=cache.GetValue(road,r=>new Geometry(r));}return value;
        }
        static int Segment(Geometry g,float station)
        {
            int index=Array.BinarySearch(g.station,station);
            return Mathf.Clamp(index>=0?index:~index-1,0,g.points.Length-2);
        }
        /// <summary>Same source arc arithmetic as GeoRegion.RoadPoint, using
        /// immutable segment lengths shared by every car on this publication.
        /// Sequential float subtraction is retained to avoid station drift.</summary>
        public static Vector3 SourcePoint(GeoRegion region, GeoRoad road, float station, out Vector3 forward)
        {
            if (road?.points == null || road.points.Length < 2) return region.RoadPoint(road,station,out forward);
            return region.TrafficRoadPoint(road,station,Map(road).segmentLengths,out forward);
        }
        public static Vector3 Frame(GeoRoad road,float station)
        {
            var g=Map(road);int i=Segment(g,station);
            return Vector3.Lerp(g.right[i],g.right[i+1],Mathf.InverseLerp(g.station[i],g.station[i+1],station));
        }
        // Upper bound for the piecewise lane arc (a scalar lane is linear;
        // a linearly varying profile times a linear miter is quadratic).
        // At most 32 source/profile intervals are consumed per physics tick.
        public static float ArcBound(GeoRoad road,float from,float to,int direction,int side,float lane)
        {
            float a=direction>0?from:road.length-to,b=direction>0?to:road.length-from;
            var g=Map(road);float arc=0;
            for(int count=0;count<32&&a<b-.000001f;count++)
            {
                int i=Segment(g,a);if(g.station[i+1]<=a+.000001f&&i+2<g.station.Length)i++;
                float end=Mathf.Min(b,g.station[i+1]);
                if(LaneProfile.Has(road))
                {
                    float sourceA=LaneProfile.GeoSourceStation(road,a),sourceB=LaneProfile.GeoSourceStation(road,end);
                    float boundary=LaneProfile.NextBoundary(road.NativeLaneSections,sourceA);
                    if(boundary<sourceB&&sourceB>sourceA)end=Mathf.Lerp(a,end,(boundary-sourceA)/(sourceB-sourceA));
                }
                float span=end-a;if(span<=.000001f)return float.PositiveInfinity;
                float oa=LaneProfile.Has(road)?LaneProfile.LaneCentre(road,a,direction,side):lane*direction*side;
                float ob=LaneProfile.Has(road)?LaneProfile.LaneCentre(road,end,direction,side):oa;
                if(float.IsNaN(oa)||float.IsNaN(ob))return float.PositiveInfinity;
                var fa=Frame(road,a);var fb=Frame(road,end);
                var centre=(g.points[i+1]-g.points[i]).normalized;var df=(fb-fa)/span;float slope=(ob-oa)/span;
                var va=centre+df*oa+fa*slope;var vb=centre+df*ob+fb*slope;
                arc+=span*Mathf.Max(va.magnitude,vb.magnitude);a=end;
            }
            return a<b-.000001f?float.PositiveInfinity:arc;
        }
        public static bool Sample(GeoRegion region,GeoRoad road,float progress,int direction,float lane,out Vector3 point,out Vector3 forward)
        {
            float station=Mathf.Clamp(direction>0?progress:road.length-progress,0,road.length);
            point=SourcePoint(region,road,station,out forward);
            float offset=LaneProfile.Has(road)?LaneProfile.LaneCentre(road,station,direction,region.drivingSide):lane*direction*region.drivingSide;
            if(float.IsNaN(offset))return false;
            var g=Map(road);int i=Segment(g,station);var frame=Frame(road,station);
            point+=frame*offset;
            // Derivative of the same interpolated frame. Guidance is continuous
            // in position; the body's separate RotateTowards bounds its rotation.
            float span=g.station[i+1]-g.station[i];
            var tangent=forward+(g.right[i+1]-g.right[i])*(offset/Mathf.Max(.000001f,span));
            float offsetSlope=0;
            if(LaneProfile.Has(road))
            {
                float a=Mathf.Max(g.station[i],station-.01f),b=Mathf.Min(g.station[i+1],station+.01f);
                if(b>a){float oa=LaneProfile.LaneCentre(road,a,direction,region.drivingSide),ob=LaneProfile.LaneCentre(road,b,direction,region.drivingSide);if(!float.IsNaN(oa)&&!float.IsNaN(ob)){offsetSlope=(ob-oa)/(b-a);tangent+=frame*offsetSlope;}}
            }
            if(!road.tunnel)
            {
                // The same shared source row supplies both adjacent segments.
                // Re-projecting each interpolated lane point to nearest source
                // segment switches height at the knot's XY Voronoi boundary.
                // Interpolate row heights instead, preserving continuous Y.
                // This bilinear ribbon approximation is not an assertion of
                // exact interior height on the renderer's subdivided triangles.
                g.RowHeight(region,road,i,offset,out float ya,out float slopeA);
                g.RowHeight(region,road,i+1,offset,out float yb,out float slopeB);
                float t=Mathf.InverseLerp(g.station[i],g.station[i+1],station);
                point.y=Mathf.Lerp(ya,yb,t);
                tangent.y=(yb-ya)/Mathf.Max(.000001f,span)+Mathf.Lerp(slopeA,slopeB,t)*offsetSlope;
            }
            forward=tangent.normalized*direction;
            return true;
        }
    }
    public sealed partial class TrafficCar
    {
        bool NormalLanePose(float progress,float lane,out Vector3 position,out Vector3 forward)
        {
            using var poseTiming=WorkTelemetry.Measure("traffic.normal-lane-pose",null,8);
            bool valid=TrafficLaneGeometry.Sample(Route.Region,networkRoad,progress,Direction,lane,out position,out forward);
            position=Rest(position);return valid;
        }
        bool ReacquireNormalLane(float old,float target,float lane,float advance,float dt)
        {
            using var reacquireTiming=WorkTelemetry.Measure("traffic.normal-lane-reacquire",null,8);
            if(advance<=0||dt<=0){if(signalStopDiagnostics)signalStopGate="reacquire-no-budget-or-dt";return false;}
            if(!NormalLanePose(target,lane,out var goal,out var forward)){if(signalStopDiagnostics)signalStopGate="reacquire-goal-invalid";return false;}
            if(signalStopDiagnostics){signalPlannedPose=goal;signalPlannedPoseValid=true;}
            var origin=body.position;var initial=body.rotation;
            float distance=Vector3.Distance(origin,goal);
            if(signalStopDiagnostics)signalReacquireDistance=distance;
            if(distance<=.000001f){if(signalStopDiagnostics)signalStopGate="reacquire-zero-distance";return false;}
            // Consume a fraction of the proposed source interval together with
            // the same fraction of the physical approach. The source cursor is
            // never reset to a nearest projection (miter lane station and centre
            // projection differ), and a blocked sweep consumes no cursor.
            float fraction=Mathf.Min(1,Mathf.Min(advance,3.2f)/distance);
            var destination=Vector3.Lerp(origin,goal,fraction);
            var rotation=Quaternion.RotateTowards(initial,Quaternion.LookRotation(forward,Vector3.up),100*dt);
            int count=Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(origin,destination)/.1f),1,32);
            if(!JunctionPoseSupportedOwned(origin,initial,true)){if(signalStopDiagnostics){signalStopGate="reacquire-origin-support-failed";signalRefusedPose=origin;signalRefusedRotation=initial;signalRefusedPoseValid=true;}return false;}
            for(int i=1;i<=count;i++)
            {
                float t=i/(float)count;
                if(!JunctionPoseSupportedOwned(Vector3.Lerp(origin,destination,t),Quaternion.Slerp(initial,rotation,t),true)){if(signalStopDiagnostics){signalStopGate="reacquire-sweep-support-failed";signalSweepIndex=i;signalSweepCount=count;signalRefusedPose=Vector3.Lerp(origin,destination,t);signalRefusedRotation=Quaternion.Slerp(initial,rotation,t);signalRefusedPoseValid=true;}return false;}
            }
            if(signalStopDiagnostics){signalStopGate="reacquire-moved";signalMoved=Vector3.Distance(origin,destination);signalReacquireFraction=fraction;}
            networkDistance=Mathf.Lerp(old,target,fraction);
            body.MovePosition(destination);body.MoveRotation(rotation);
            spin+=Vector3.Distance(origin,destination)/Metrics.Radius*Mathf.Rad2Deg;
            if(Visual)foreach(var wheel in Visual.Wheels)wheel.localRotation=Quaternion.Euler(spin,0,0);
            return true;
        }
        void MoveNormalLane(float advance,float dt)
        {
            using var diagnosticDetail=WorkTelemetry.Measure("traffic.lane-move",null,4);
            float old=networkDistance;
            if(signalStopDiagnostics){signalStopGate="normal-lane-entered";signalSourceBefore=old;signalAdvance=advance;}
            var centre=TrafficLaneGeometry.SourcePoint(Route.Region,networkRoad,Direction>0?old:networkRoad.length-old,out var heading);heading*=Direction;
            float previousLane=laneRoad==networkRoad?laneOffset:LaneFor(networkRoad);
            float lane=TrafficLaneOffset(centre,heading,dt);
            float lateralBudget=0;
            if(!LaneProfile.Has(networkRoad)&&laneRoad==networkRoad)
            {
                // Cooperation retains its 0.45 m/s physical lateral budget even
                // where the renderer's miter frame has length greater than one.
                float scale=TrafficLaneGeometry.Frame(networkRoad,Direction>0?old:networkRoad.length-old).magnitude;
                lane=Mathf.MoveTowards(previousLane,lane,.45f*Mathf.Max(0,dt)/Mathf.Max(1,scale));
                if(NormalLanePose(old,lane,out var lateralPose,out var lateralForward)&&Mathf.Abs(lane-previousLane)>.000001f)
                {
                    if(!ManeuverClear(lateralPose,Quaternion.LookRotation(lateralForward)))lane=previousLane;
                    else lateralBudget=Mathf.Min(.45f*Mathf.Max(0,dt),Vector3.Distance(body.position,lateralPose));
                }
                laneOffset=lane;
            }
            float target=Mathf.Min(networkRoad.length,old+Mathf.Max(0,advance));
            if(signalStopDiagnostics)signalSourceTarget=target;
            if(!NormalLanePose(target,lane,out var point,out var forward)){if(signalStopDiagnostics)signalStopGate="normal-target-pose-invalid";Speed=0;return;}
            if(signalStopDiagnostics){signalPlannedPose=point;signalPlannedPoseValid=true;}
            if(!NormalLanePose(old,LaneProfile.Has(networkRoad)?lane:previousLane,out var oldPose,out _)){if(signalStopDiagnostics)signalStopGate="normal-old-pose-invalid";return;}
            if(signalStopDiagnostics)signalOldPoseGap=Vector3.Distance(body.position,oldPose);
            if(Vector3.Distance(body.position,oldPose)>.0001f)
            {if(!ReacquireNormalLane(old,target,lane,Mathf.Max(0,advance),dt))Speed=0;return;}
            float budget=Mathf.Max(0,advance)+lateralBudget;
            if(signalStopDiagnostics){signalBudget=budget;signalLateralBudget=lateralBudget;}
            // Lane arc can be longer than source arc, especially on an outer
            // miter. Bound actual body movement as well as the control cursor.
            // A stationary/off-lane body is never snapped onto the sampled lane.
            if(Vector3.Distance(body.position,point)>budget+.000001f||TrafficLaneGeometry.ArcBound(networkRoad,old,target,Direction,Route.Region.drivingSide,lane)>advance+.000001f)
            {
                if(signalStopDiagnostics)signalBudgetClipped=true;
                float low=old,high=target;
                if(!NormalLanePose(old,lane,out var start,out _)){if(signalStopDiagnostics)signalStopGate="normal-budget-start-pose-invalid";return;}
                if(Vector3.Distance(body.position,start)>budget+.000001f)
                {if(!ReacquireNormalLane(old,target,lane,Mathf.Max(0,advance),dt))Speed=0;return;}
                for(int i=0;i<20;i++)
                {
                    float mid=(low+high)*.5f;
                    bool endpoint=mid==low||mid==high;
                    if(NormalLanePose(mid,lane,out var candidate,out _)&&Vector3.Distance(body.position,candidate)<=budget&&TrafficLaneGeometry.ArcBound(networkRoad,old,mid,Direction,Route.Region.drivingSide,lane)<=advance)low=mid;else high=mid;
                    // Evaluate the endpoint once, then stop: no later midpoint
                    // can differ at float precision. Same final accepted cursor,
                    // without repeating the identical road/arc query up to20x.
                    if(endpoint)break;
                }
                target=low;NormalLanePose(target,lane,out point,out forward);
            }
            networkDistance=target;
            float moved=Vector3.Distance(body.position,point);
            if(signalStopDiagnostics){signalStopGate="normal-move-published";signalMoved=moved;signalSourceTarget=target;signalPlannedPose=point;signalPlannedPoseValid=true;}
            body.MovePosition(point);body.MoveRotation(Quaternion.RotateTowards(body.rotation,Quaternion.LookRotation(forward,Vector3.up),100*Mathf.Max(0,dt)));
            // Speed remains the longitudinal command; report neither source
            // station advance nor a lateral allowance as a fabricated speed.
            spin+=moved/Metrics.Radius*Mathf.Rad2Deg;
            if(Visual)foreach(var w in Visual.Wheels)w.localRotation=Quaternion.Euler(spin,0,0);
        }
    }
}
