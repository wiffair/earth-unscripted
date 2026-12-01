using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    // One periodic offset field; no detected-corner windows, station patches or learned policy.
    public sealed partial class RacingTrajectoryV2
    {
        public sealed class Options
        {
            // Physical support is insufficient if the chassis can bottom on a
            // raised kerb. This car-specific flag changes planning, not track limits.
            public bool AllowCircuitKerbs = true;
            // Metres, m/s, kg, watts and m/s². HalfCarWidth includes the existing .45 m body allowance.
            public float HalfTrackMetres=.8f,HalfWheelbaseMetres=1.36f,HalfTyreWidthMetres=.11f;
            public float HalfCarWidth=1.25f, Grip=1, LateralAcceleration=9.81f, BrakeAcceleration=9,
                PowerWatts=220000, MassKg=1350, SpeedLimit=65, SampleSpacing=4,
                MaximumDriveForce=8600, DriveForceTaperSpeed=65, TyreFrictionScale=1.05f, DownforceCoefficient=1.1f, RearDriveFraction=.5f;
            // Optional future powertrain force at the wheels; Newtons for speed in m/s.
            public Func<float,float> DriveForce;
            // Legacy standalone fixtures retain their old default. Real cars
            // explicitly supply current Rigidbody damping (zero on DL physics).
            public float LinearDampingPerSecond=.025f;
            public float AeroForceCoefficient=.43f; // same K units as the actual car; legacy standalone default retained
        }
        public readonly Vector3[] Points;
        public readonly float[] SourceStations, Arc, Curvature, SpeedLimits, Offsets;
        public float Length { get { return Arc[Arc.Length-1]; } }
        public float EstimatedSeconds { get; private set; }
        public JObject Proof { get; private set; }
        RacingTrajectoryV2(Vector3[] points,float[] stations,float[] offsets)
        { Points=points; SourceStations=stations; Offsets=offsets; Arc=new float[points.Length+1]; Curvature=new float[points.Length]; SpeedLimits=new float[points.Length]; }
        static int W(int i,int n) { i%=n; return i<0?i+n:i; }
        static bool Finite(float x) { return !float.IsNaN(x)&&!float.IsInfinity(x); }
        static Vector3 Flat(Vector3 v) { v.y=0; return v; }
        static void CheckOptions(Options o)
        {
            float[] values={o.HalfTrackMetres,o.HalfWheelbaseMetres,o.HalfTyreWidthMetres,o.HalfCarWidth,o.Grip,o.LateralAcceleration,o.BrakeAcceleration,o.PowerWatts,o.MassKg,o.SpeedLimit,o.SampleSpacing,o.MaximumDriveForce,o.DriveForceTaperSpeed,o.TyreFrictionScale,o.RearDriveFraction};
            foreach(float v in values)if(!Finite(v)||v<=0)throw new ArgumentException("Invalid trajectory capability or units");
            if(!Finite(o.DownforceCoefficient)||o.DownforceCoefficient<0||o.RearDriveFraction>1||!Finite(o.LinearDampingPerSecond)||o.LinearDampingPerSecond<0||!Finite(o.AeroForceCoefficient)||o.AeroForceCoefficient<0)throw new ArgumentException("Invalid trajectory force capability");
        }
        public static RacingTrajectoryV2 Build(RoutePath route,Options options=null)
        {
            if(route==null||!route.IsClosed||!Finite(route.Length)||route.Length<40)throw new ArgumentException("Trajectory needs a finite closed source route");
            var o=options??new Options(); CheckOptions(o);
            int n=Mathf.Clamp(Mathf.CeilToInt(route.Length/Mathf.Clamp(o.SampleSpacing,2,6)),64,4096);
            float ds=route.Length/n;var centre=new Vector3[n];var right=new Vector3[n];var bounds=new float[n];var leftBounds=new float[n];var offset=new float[n];var station=new float[n];
            for(int i=0;i<n;i++)
            {
                station[i]=i*ds;centre[i]=route.At(station[i]);right[i]=Vector3.Cross(Vector3.up,route.PlanarForward(station[i])).normalized;
                bounds[i]=DrivingCorridorAllowance.CentreLimit(route,station[i],o,1);
                leftBounds[i]=DrivingCorridorAllowance.CentreLimit(route,station[i],o,-1);
                if(!Finite(bounds[i])||bounds[i]<0||!Finite(leftBounds[i])||leftBounds[i]<0||right[i].sqrMagnitude<.9f)throw new InvalidOperationException("Insufficient source pavement for vehicle body");
            }
            var p=(Vector3[])centre.Clone();double initial=GeometricEnergy(p,ds);
            // Each sweep touches O(n) points per scale. Large supports move complete linked sections,
            // small supports remove residual source polygon noise without inventing corner anchors.
            int[] radii={64,32,16,8,4,2,1};int updates=0;
            var basis=new float[133];
            for(int cycle=0;cycle<24;cycle++)
            {
                foreach(int nominal in radii)
                {
                    int r=Mathf.Min(n/8,nominal), stride=Mathf.Max(1,r/2), count=(n+stride-1)/stride;
                    for(int c=0;c<count;c++)
                    {
                        int at=(cycle%2==0?c:count-1-c)*stride%n;
                        int lo=-r,hi=r;float lower=float.NegativeInfinity,upper=float.PositiveInfinity;
                        for(int j=lo;j<=hi;j++)
                        {
                            float b=.5f+.5f*Mathf.Cos(Mathf.PI*j/r);basis[j+r]=b;
                            if(b<1e-6f)continue;int k=W(at+j,n);
                            lower=Mathf.Max(lower,(-leftBounds[k]-offset[k])/b);upper=Mathf.Min(upper,(bounds[k]-offset[k])/b);
                        }
                        const float probe=.2f;
                        double zero=LocalEnergy(p,right,basis,at,r,0,ds),plus=LocalEnergy(p,right,basis,at,r,probe,ds),minus=LocalEnergy(p,right,basis,at,r,-probe,ds);
                        double gradient=(plus-minus)/(2*probe),hessian=(plus+minus-2*zero)/(probe*probe);
                        float move=hessian>1e-12?(float)(-gradient/hessian):(gradient>0?-1:1);
                        float delta=Mathf.Clamp(move,Mathf.Max(lower,-2),Mathf.Min(upper,2));
                        if(Mathf.Abs(delta)<.00001f)continue;
                        bool improved=false;
                        for(int backtrack=0;backtrack<6;backtrack++)
                        {
                            if(LocalEnergy(p,right,basis,at,r,delta,ds)<zero-1e-12){improved=true;break;}
                            delta*=.5f;
                        }
                        if(!improved)continue;
                        for(int j=lo;j<=hi;j++){int k=W(at+j,n);offset[k]+=delta*basis[j+r];p[k]=centre[k]+right[k]*offset[k];}
                        updates++;
                    }
                }
            }
            int corridorRepairs=0;
            if(DrivingCorridorAllowance.UsesSupportedKerbs(route,o))
                corridorRepairs=RefineCircuitFootprints(route,centre,right,offset,station,o,ds);
            // Shrink the complete field coherently if any candidate is inadmissible; never clip
            // individual points into new kinks. Admission is also public for external fixtures.
            RacingTrajectoryV2 result=null;string rejection=null;float scale=1;var corridorRefusals=new JArray();
            for(int attempt=0;attempt<12;attempt++)
            {
                var points=new Vector3[n];var candidateOffsets=new float[n];
                for(int i=0;i<n;i++){candidateOffsets[i]=offset[i]*scale;points[i]=centre[i]+right[i]*candidateOffsets[i];}
                result=new RacingTrajectoryV2(points,(float[])station.Clone(),candidateOffsets);
                if(Admit(route,result,o,out rejection))break;
                corridorRefusals.Add(rejection);
                result=null;scale*=.75f;
            }
            if(result==null)throw new InvalidOperationException("No admissible complete racing trajectory: "+rejection);
            result.Measure(o);float maxOffset=0;foreach(float x in result.Offsets)maxOffset=Mathf.Max(maxOffset,Mathf.Abs(x));
            result.Proof=new JObject{["schema"]="whole-lap-trajectory-v2",["sourceLengthMetres"]=route.Length,["lengthMetres"]=result.Length,["lengthRatio"]=result.Length/route.Length,["maximumOffsetMetres"]=maxOffset,["estimatedSeconds"]=result.EstimatedSeconds,["sampleCount"]=n,["coordinateUpdates"]=updates,["initialGeometricEnergy"]=initial,["finalGeometricEnergy"]=GeometricEnergy(result.Points,ds),["candidateScale"]=scale,["localCorridorRepairs"]=corridorRepairs,["corridorFallbackReasons"]=corridorRefusals,["admitted"]=true,["method"]="periodic bounded multiscale geometric curvature and curvature-variation minimisation; no global optimum claim",["bodyHalfWidthMetres"]=o.HalfCarWidth,["corridorKind"]=DrivingCorridorAllowance.Kind(route).ToString(),["supportedKerbs"]=DrivingCorridorAllowance.UsesSupportedKerbs(route,o),["additionalReserveMetres"]=DrivingCorridorAllowance.UsesSupportedKerbs(route,o)?DrivingCorridorAllowance.CircuitTyreReserveMetres:DrivingCorridorAllowance.StreetBodyReserveMetres};
            return result;
        }
        // Repair only a locally unsupported footprint, with a smooth48m support.
        // A troublesome kerb segment must not pull every other corner back inward.
        static int RefineCircuitFootprints(RoutePath route,Vector3[] centre,Vector3[] right,float[] offsets,float[] stations,Options options,float spacing)
        {
            int count=offsets.Length,radius=Mathf.Max(2,Mathf.CeilToInt(24/spacing)),repairs=0;
            for(int pass=0;pass<8;pass++)
            {
                bool changed=false;
                for(int index=0;index<count;index++)
                {
                    int next=(index+1)%count;var first=centre[index]+right[index]*offsets[index];var second=centre[next]+right[next]*offsets[next];
                    var tangent=Flat(second-first).normalized;float end=next==0?route.Length:stations[next];
                    bool supported=tangent.sqrMagnitude>.9f&&Vector3.Dot(Flat(second-first),Flat(route.At(end)-route.At(stations[index])))>0;
                    int subdivisions=Mathf.Max(2,Mathf.CeilToInt(Vector3.Distance(first,second)/.75f));
                    for(int sample=0;supported&&sample<subdivisions;sample++)
                        supported=DrivingCorridorAllowance.AdmitFootprint(route,Vector3.Lerp(first,second,sample/(float)subdivisions),tangent,options,out _);
                    if(supported)continue;
                    for(int distance=-radius;distance<=radius;distance++)
                    {
                        int at=W(index+distance,count);float weight=.5f+.5f*Mathf.Cos(Mathf.PI*distance/radius);
                        offsets[at]*=1-.2f*weight;
                    }
                    changed=true;repairs++;
                }
                if(!changed)break;
            }
            return repairs;
        }
        static Vector3 CandidatePoint(Vector3[] p,Vector3[] right,float[] basis,int at,int r,int j,float delta)
        {int k=W(at+j,p.Length);return p[k]+(j>=-r&&j<=r?right[k]*(basis[j+r]*delta):Vector3.zero);}
        static double LocalEnergy(Vector3[] p,Vector3[] right,float[] basis,int at,int r,float delta,float ds)
        {
            double energy=0;float previous=0;bool havePrevious=false;
            for(int j=-r-2;j<=r+2;j++)
            {
                Vector3 before=Flat(CandidatePoint(p,right,basis,at,r,j-1,delta)),here=Flat(CandidatePoint(p,right,basis,at,r,j,delta)),after=Flat(CandidatePoint(p,right,basis,at,r,j+1,delta));
                Vector3 a=here-before,b=after-here;float denominator=a.magnitude*b.magnitude*(a+b).magnitude;
                float curvature=denominator>1e-6f?2*Vector3.Cross(a,b).y/denominator:0;
                float stretch=(a.magnitude+b.magnitude)*.5f/ds;
                energy+=curvature*curvature*stretch;
                if(havePrevious){float change=(curvature-previous)/ds;energy+=36*change*change*stretch;}
                previous=curvature;havePrevious=true;
            }
            return energy;
        }
        static double GeometricEnergy(Vector3[] points,float ds)
        {
            int n=points.Length;var k=new float[n];var stretch=new float[n];double e=0;
            for(int i=0;i<n;i++){Vector3 a=Flat(points[i]-points[W(i-1,n)]),b=Flat(points[(i+1)%n]-points[i]);float denominator=a.magnitude*b.magnitude*(a+b).magnitude;k[i]=denominator>1e-6f?2*Vector3.Cross(a,b).y/denominator:0;stretch[i]=(a.magnitude+b.magnitude)*.5f/ds;}
            for(int i=0;i<n;i++){float change=(k[i]-k[W(i-1,n)])/ds;e+=(k[i]*k[i]+36*change*change)*stretch[i];}return e;
        }
        public static bool Admit(RoutePath route,RacingTrajectoryV2 candidate,Options o,out string reason)
        {
            reason=null;int n=candidate.Points.Length;float length=0;
            for(int i=0;i<n;i++)
            {
                Vector3 p=candidate.Points[i],next=candidate.Points[(i+1)%n];float s=candidate.SourceStations[i],end=i+1<n?candidate.SourceStations[i+1]:route.Length;
                if(!Finite(p.x)||!Finite(p.y)||!Finite(p.z)||!Finite(s)||s<0||end<=s){reason="nonfinite or unordered samples";return false;}
                if(Vector3.Dot(Flat(next-p),Flat(route.At(end)-route.At(s)))<=0){reason="reversed source segment";return false;}
                // Sub-metre linear-segment admission checks both body edges and the centre.
                int subdivisions=Mathf.Max(2,Mathf.CeilToInt(Vector3.Distance(p,next)/.75f));
                for(int j=0;j<subdivisions;j++)
                {
                    float t=j/(float)subdivisions,source=Mathf.Lerp(s,end,t);var point=Vector3.Lerp(p,next,t);var centre=route.At(source);var tangent=Flat(next-p).normalized;var bodyRight=Vector3.Cross(Vector3.up,tangent);
                    float allowance=DrivingCorridorAllowance.CentreLimit(route,source,o);
                    if(allowance<0||!DrivingCorridorAllowance.UsesSupportedKerbs(route,o)&&Flat(point-centre).magnitude>allowance+.001f){reason="body width reserve";return false;}
                    float height;
                    if(!DrivingCorridorAllowance.AdmitFootprint(route,point,tangent,o,out height)){reason="Mode-specific supported footprint / circuit sporting boundary";return false;}
                    if(j==0){p.y=height;candidate.Points[i]=p;}
                }
                length+=Vector3.Distance(candidate.Points[i],next);
            }
            if(length<route.Length*.98f||length>route.Length*1.05f){reason="complete route length guard";return false;}
            return true;
        }
        void Measure(Options o)
        {
            int n=Points.Length;for(int i=0;i<n;i++)Arc[i+1]=Arc[i]+Vector3.Distance(Points[i],Points[(i+1)%n]);
            float mu=o.TyreFrictionScale*o.Grip;
            for(int i=0;i<n;i++)
            {
                Vector3 a=Flat(Points[i]-Points[W(i-1,n)]),b=Flat(Points[(i+1)%n]-Points[i]);float d=a.magnitude*b.magnitude*(a+b).magnitude;
                Curvature[i]=d>.00001f?2*Vector3.Cross(a,b).y/d:0;
                float denominator=Mathf.Abs(Curvature[i])-mu*o.DownforceCoefficient/o.MassKg;
                SpeedLimits[i]=denominator<=0?o.SpeedLimit:Mathf.Min(o.SpeedLimit,Mathf.Sqrt(mu*o.LateralAcceleration/denominator));
            }
            ApplyStrategyEntryTargets();
            for(int pass=0;pass<12;pass++)
            {
                for(int i=n-1;i>=0;i--)
                {
                    int next=(i+1)%n;float ds=Arc[i+1]-Arc[i],v=SpeedLimits[i],lat=v*v*Mathf.Abs(Curvature[i]);
                    float lateral=mu*(o.LateralAcceleration+o.DownforceCoefficient*v*v/o.MassKg);
                    float friction=Mathf.Sqrt(Mathf.Max(0,lateral*lateral-lat*lat)),grade=9.81f*(Points[next].y-Points[i].y)/Mathf.Max(.01f,ds);
                    float brake=Mathf.Max(0,Mathf.Min(o.BrakeAcceleration*o.Grip,friction)+grade);
                    SpeedLimits[i]=Mathf.Min(v,Mathf.Sqrt(SpeedLimits[next]*SpeedLimits[next]+2*brake*ds));
                }
                for(int i=0;i<n;i++)
                {
                    int next=(i+1)%n;float ds=Arc[i+1]-Arc[i],v=SpeedLimits[i],lat=v*v*Mathf.Abs(Curvature[i]);float lateral=mu*(o.LateralAcceleration+o.DownforceCoefficient*v*v/o.MassKg);float friction=Mathf.Sqrt(Mathf.Max(0,lateral*lateral-lat*lat));
                    float drive=o.DriveForce!=null?o.DriveForce(v):o.MaximumDriveForce*Mathf.Clamp01(1-v/o.DriveForceTaperSpeed);
                    if(!Finite(drive)||drive<0)throw new InvalidOperationException("Nonfinite or negative powertrain wheel force");
                    float power=drive/o.MassKg,drag=o.AeroForceCoefficient*v*v/o.MassKg+o.LinearDampingPerSecond*v,grade=9.81f*(Points[next].y-Points[i].y)/Mathf.Max(.01f,ds);
                    float accel=Mathf.Max(0,Mathf.Min(power,friction*o.RearDriveFraction)-drag-grade);
                    SpeedLimits[next]=Mathf.Min(SpeedLimits[next],Mathf.Sqrt(v*v+2*accel*ds));
                }
            }
            EstimatedSeconds=0;for(int i=0;i<n;i++)EstimatedSeconds+=2*(Arc[i+1]-Arc[i])/Mathf.Max(.1f,SpeedLimits[i]+SpeedLimits[(i+1)%n]);
        }
        // Capability-only adaptation. Geometry, source correspondence and admission remain frozen.
        public void RefreshSpeedEnvelope(Options options)
        {
            if(options==null)throw new ArgumentNullException(nameof(options));CheckOptions(options);
            Measure(options);
            if(Proof!=null)
            {
                Proof["estimatedSeconds"]=EstimatedSeconds;
                Proof["envelopeGrip"]=options.Grip;
                Proof["envelopeMassKg"]=options.MassKg;
                Proof["envelopeSpeedLimitMps"]=options.SpeedLimit;
                Proof["geometryFrozenDuringEnvelopeRefresh"]=true;
            }
        }
        public float SpeedAt(float station)
        {float d=Mathf.Repeat(station,Length);int i=Index(d);return Mathf.Lerp(SpeedLimits[i],SpeedLimits[(i+1)%Points.Length],(d-Arc[i])/Mathf.Max(.0001f,Arc[i+1]-Arc[i]));}
        public float CurvatureAt(float station)
        {float d=Mathf.Repeat(station,Length);int i=Index(d);return Mathf.Lerp(Curvature[i],Curvature[(i+1)%Points.Length],(d-Arc[i])/Mathf.Max(.0001f,Arc[i+1]-Arc[i]));}
        public int Index(float station)
        {float d=Mathf.Repeat(station,Length);int lo=0,hi=Points.Length;while(lo+1<hi){int mid=(lo+hi)/2;if(Arc[mid]<=d)lo=mid;else hi=mid;}return lo;}
        public Vector3 PointAt(float station)
        {float d=Mathf.Repeat(station,Length);int i=Index(d);return Vector3.Lerp(Points[i],Points[(i+1)%Points.Length],(d-Arc[i])/Mathf.Max(.0001f,Arc[i+1]-Arc[i]));}
        public Vector3 Forward(float station) {return Flat(PointAt(station+2)-PointAt(station-2)).normalized;}
        public float ProjectNear(Vector3 point,float previous,float ahead,float behind,out float lateral,out float separation)
        {
            float best=float.PositiveInfinity,station=previous;lateral=0;
            for(int index=0;index<Points.Length;index++)
            {
                float delta=Mathf.Repeat(Arc[index]-previous+Length*.5f,Length)-Length*.5f;
                if(delta< -behind||delta>ahead)continue;
                var difference=Flat(point-Points[index]);var segment=Flat(Points[(index+1)%Points.Length]-Points[index]);
                float fraction=Mathf.Clamp01(Vector3.Dot(difference,segment)/Mathf.Max(1e-8f,segment.sqrMagnitude));
                var error=difference-segment*fraction;if(error.sqrMagnitude>=best)continue;
                best=error.sqrMagnitude;station=Mathf.Lerp(Arc[index],Arc[index+1],fraction);lateral=Vector3.Dot(error,Vector3.Cross(Vector3.up,segment.normalized));
            }
            separation=Mathf.Sqrt(best);return Mathf.Repeat(station,Length);
        }
        public float Project(Vector3 point,out float lateral,out float separation)
        {
            float best=float.PositiveInfinity,station=0;lateral=0;
            for(int i=0;i<Points.Length;i++){Vector3 d=Flat(point-Points[i]),v=Flat(Points[(i+1)%Points.Length]-Points[i]);float t=Mathf.Clamp01(Vector3.Dot(d,v)/Mathf.Max(1e-8f,v.sqrMagnitude));var error=d-v*t;if(error.sqrMagnitude>=best)continue;best=error.sqrMagnitude;station=Mathf.Lerp(Arc[i],Arc[i+1],t);lateral=Vector3.Dot(error,Vector3.Cross(Vector3.up,v.normalized));}
            separation=Mathf.Sqrt(best);return Mathf.Repeat(station,Length);
        }
    }
}
