using System;
using System.Linq;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using W=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted.Editor
{
 // Frozen release32 source oracle, never compiled into the player.
 public static class Original32PavingOracle
 {
        static Vector3 Side(Vector3 a,Vector3 b)
        {
            var delta=b-a;delta.y=0;
            // Original vertices can sit millimetres from a 2 m resample station.
            // Such short valid segments still define direction; a centimetre
            // cutoff rotated the final Bridge Street barrier into the lane.
            return delta.sqrMagnitude<1e-12f?Vector3.zero:new Vector3(delta.z,0,-delta.x).normalized;
        }
        static Vector3 Join(Vector3[] points,int i)
        {
            if (i==0) return Side(points[0],points[1]);
            if (i==points.Length-1) return Side(points[i-1],points[i]);
            var previous=Side(points[i-1],points[i]);var next=Side(points[i],points[i+1]);
            if(previous==Vector3.zero)return next;
            if(next==Vector3.zero)return previous;
            var sum=previous+next;
            if (sum.sqrMagnitude<.01f) return next;
            var normal=sum.normalized;
            return normal/Mathf.Max(.7f,Vector3.Dot(normal,next));
        }
        static PathD Positive(IEnumerable<Vector3> points)
        {var p=new PathD(points.Select(v=>new PointD(v.x,v.z)));if(Clipper.Area(p)<0)p.Reverse();return p;}
        static PathD Hull(List<Vector3> input)
        {
            var p=input.Select(v=>new PointD(v.x,v.z)).OrderBy(v=>v.x).ThenBy(v=>v.y).ToList();var h=new PathD();
            double Cross(PointD a,PointD b,PointD c)=>(b.x-a.x)*(c.y-a.y)-(b.y-a.y)*(c.x-a.x);
            foreach(var v in p){while(h.Count>=2&&Cross(h[h.Count-2],h[h.Count-1],v)<=0)h.RemoveAt(h.Count-1);h.Add(v);}int n=h.Count;
            for(int i=p.Count-2;i>=0;i--){var v=p[i];while(h.Count>n&&Cross(h[h.Count-2],h[h.Count-1],v)<=0)h.RemoveAt(h.Count-1);h.Add(v);}if(h.Count>1)h.RemoveAt(h.Count-1);return h;
        }
        static float LineDistance(W.Feature f,PointD p)
        {float best=float.MaxValue;for(int i=1;i<f.points.Length;i++){var a=f.points[i-1];var b=f.points[i];var d=new Vector2(b.x-a.x,b.z-a.z);float t=Mathf.Clamp01(Vector2.Dot(new Vector2((float)p.x-a.x,(float)p.y-a.z),d)/Mathf.Max(.00001f,d.sqrMagnitude));best=Mathf.Min(best,Vector2.Distance(new Vector2((float)p.x,(float)p.y),new Vector2(a.x,a.z)+d*t));}return best;}
        // Slice at every contour vertex height. Between adjacent slices the
        // sorted boundary edges form exact trapezoids, including holes and
        // contours touching at a point; no diagonal can cut across an island.
        static PathsD PavingTriangles(PathsD contours)
        {
            var levels=contours.SelectMany(p=>p).Select(p=>p.y).Distinct().OrderBy(v=>v).ToArray();var triangles=new PathsD();
            var edges=new List<(PointD a,PointD b)>();foreach(var p in contours)for(int i=0;i<p.Count;i++){var a=p[i];var b=p[(i+1)%p.Count];if(Math.Abs(a.y-b.y)>1e-9)edges.Add((a,b));}
            double X((PointD a,PointD b) e,double y)=>e.a.x+(e.b.x-e.a.x)*(y-e.a.y)/(e.b.y-e.a.y);
            void Triangle(PointD a,PointD b,PointD c){var t=new PathD{a,b,c};double area=Clipper.Area(t);if(Math.Abs(area)<1e-10)return;if(area<0)t.Reverse();triangles.Add(t);}
            for(int i=1;i<levels.Length;i++)
            {
                double low=levels[i-1],high=levels[i],middle=(low+high)*.5;
                var crossing=edges.Where(e=>middle>Math.Min(e.a.y,e.b.y)&&middle<Math.Max(e.a.y,e.b.y)).OrderBy(e=>X(e,middle)).ToArray();
                if(crossing.Length%2!=0)throw new InvalidOperationException("Unclosed junction paving contour");
                for(int j=0;j<crossing.Length;j+=2){var l=crossing[j];var r=crossing[j+1];var a=new PointD(X(l,low),low);var b=new PointD(X(r,low),low);var c=new PointD(X(r,high),high);var d=new PointD(X(l,high),high);Triangle(a,b,c);Triangle(a,c,d);}
            }
            if(Math.Abs(Clipper.Area(triangles)-Clipper.Area(contours))>.005)throw new InvalidOperationException("Junction paving triangle area mismatch");return triangles;
        }
        // A clip polygon whose full bounds miss the subject cannot affect a
        // difference. Use every footprint vertex, not its centre or core owner:
        // a large building can extend into this core from a distant centre.
        static IEnumerable<W.Building> PavingBuildings(W.Map source,PathsD subject,double expansion)
        {
            if(subject.Count==0)yield break;
            var bounds=Clipper.GetBounds(subject);
            foreach(var house in source.buildings??Array.Empty<W.Building>())
            {
                if(house.points.Length<3)continue;
                double minX=double.PositiveInfinity,minZ=double.PositiveInfinity,maxX=double.NegativeInfinity,maxZ=double.NegativeInfinity;bool unknown=false;
                foreach(var point in house.points)
                {
                    if(float.IsNaN(point.x)||float.IsInfinity(point.x)||float.IsNaN(point.z)||float.IsInfinity(point.z)){unknown=true;break;}
                    minX=Math.Min(minX,point.x);maxX=Math.Max(maxX,point.x);minZ=Math.Min(minZ,point.z);maxZ=Math.Max(maxZ,point.z);
                }
                if(unknown||minX<=bounds.right+expansion&&maxX>=bounds.left-expansion&&minZ<=bounds.bottom+expansion&&maxZ>=bounds.top-expansion)
                    yield return house;
            }
        }
        // Work on mapped same-level connections, never an arbitrary X/Z crossing.
        // Existing closed pockets are protected before adding junction pavement.
        public static List<W.PavingPatch> Plan(W.Map source)
        {
            var roads=source.features.Where(f=>f.category=="road"&&!f.bridge&&!f.tunnel&&f.layer==0&&(string.IsNullOrEmpty(f.level)||f.level=="0")).ToArray();
            bool bounded=source.coreMaxX>source.coreMinX&&source.coreMaxZ>source.coreMinZ;
            float west=source.coreMinX-128,east=source.coreMaxX+128,south=source.coreMinZ-128,north=source.coreMaxZ+128;
            bool Near(Vector3 a,Vector3 b)=>!bounded||Mathf.Max(a.x,b.x)>=west&&Mathf.Min(a.x,b.x)<=east&&Mathf.Max(a.z,b.z)>=south&&Mathf.Min(a.z,b.z)<=north;
            var roadBounds=roads.Select(f=>(f,minX:f.points.Min(p=>p.x)-f.width*.5f-1,maxX:f.points.Max(p=>p.x)+f.width*.5f+1,minZ:f.points.Min(p=>p.z)-f.width*.5f-1,maxZ:f.points.Max(p=>p.z)+f.width*.5f+1)).ToArray();
            var ribbons=new PathsD();var nodes=new Dictionary<string,List<(W.Feature f,int i)>>();
            foreach(var f in roads)
            {
                for(int i=1;i<f.points.Length;i++)
                {
                    if(!Near(f.points[i-1],f.points[i]))continue;
                    var a=f.points[i-1]+Join(f.points,i-1)*f.roadCentreOffset;var b=f.points[i]+Join(f.points,i)*f.roadCentreOffset;float half=f.width*.5f;
                    ribbons.Add(Positive(new[]{a-Join(f.points,i-1)*half,b-Join(f.points,i)*half,b+Join(f.points,i)*half,a+Join(f.points,i-1)*half}));
                }
                for(int i=0;i<(f.sourceNodeIds?.Length??0);i++)if(Near(f.points[i],f.points[i])&&f.sourceNodeIds[i].StartsWith("osm:",StringComparison.Ordinal))
                {if(!nodes.TryGetValue(f.sourceNodeIds[i],out var list))nodes[f.sourceNodeIds[i]]=list=new List<(W.Feature,int)>();list.Add((f,i));}
            }
            var union=Clipper.Union(ribbons,new PathsD(),FillRule.NonZero,3);var protectedSpace=new PathsD();var islands=new PathsD();
            foreach(var hole in union.Where(p=>Clipper.Area(p)<-.15))
            {
                var positive=new PathD(hole);positive.Reverse();double area=Clipper.Area(positive);protectedSpace.Add(positive);
                // Roundabout centres, large landscaped islands and enclosed blocks
                // stay intact. Small pockets between split one-way arms become
                // raised paved refuges with their exact original footprint.
                var boundary=positive[0];var adjacent=roadBounds.Where(b=>boundary.x>=b.minX&&boundary.x<=b.maxX&&boundary.y>=b.minZ&&boundary.y<=b.maxZ).Select(b=>b.f).Where(f=>LineDistance(f,boundary)<=f.width*.5f+1).ToArray();
                if(area<=150&&!adjacent.Any(f=>f.roundabout)&&adjacent.Where(f=>f.oneway).Select(f=>f.sourceId).Distinct().Count()>=2)islands.Add(positive);
            }
            var mouths=new PathsD();
            foreach(var entries in nodes.Values)
            {
                if(entries.Select(e=>e.f.sourceId).Distinct().Count()<2)continue;
                var points=new List<Vector3>();
                foreach(var e in entries)
                {
                    var f=e.f;int i=e.i;float reach=Mathf.Clamp(f.width*.5f,2,7);
                    var anchor=f.points[i]+Join(f.points,i)*f.roadCentreOffset;points.Add(anchor-Join(f.points,i)*f.width*.5f);points.Add(anchor+Join(f.points,i)*f.width*.5f);
                    foreach(int sign in new[]{-1,1})
                    {
                        int j=i+sign;if(j<0||j>=f.points.Length)continue;float remaining=reach;var a=f.points[i];var target=a;
                        for(;j>=0&&j<f.points.Length;j+=sign){var b=f.points[j];float length=Vector3.ProjectOnPlane(b-a,Vector3.up).magnitude;if(length>=remaining){target=Vector3.Lerp(a,b,remaining/Mathf.Max(.001f,length));break;}remaining-=length;target=b;a=b;}
                        var direction=Vector3.ProjectOnPlane(target-f.points[i],Vector3.up).normalized;var side=new Vector3(direction.z,0,-direction.x)*sign;target+=side*f.roadCentreOffset;
                        points.Add(target-side*f.width*.5f);points.Add(target+side*f.width*.5f);
                    }
                }
                if(points.Count>=3)mouths.Add(Hull(points));
                var arms=new List<(Vector3 direction,float half,float length)>();
                foreach(var e in entries)foreach(int sign in new[]{-1,1})
                {
                    int j=e.i+sign;if(j<0||j>=e.f.points.Length)continue;
                    var direction=Vector3.ProjectOnPlane(e.f.points[j]-e.f.points[e.i],Vector3.up).normalized;
                    if(direction.sqrMagnitude<.5f||arms.Any(a=>Vector3.Dot(a.direction,direction)>.995f))continue;
                    float length=0;var a=e.f.points[e.i];
                    for(;j>=0&&j<e.f.points.Length;j+=sign){var delta=Vector3.ProjectOnPlane(e.f.points[j]-a,Vector3.up);if(Vector3.Dot(delta.normalized,direction)<.9f)break;length+=delta.magnitude;a=e.f.points[j];if(length>=35)break;}
                    arms.Add((direction,e.f.width*.5f,length));
                }
                arms=arms.OrderBy(a=>Mathf.Atan2(a.direction.z,a.direction.x)).ToList();
                for(int n=0;n<arms.Count;n++)
                {
                    var first=arms[n];var second=arms[(n+1)%arms.Count];
                    float angle=Mathf.Repeat(Mathf.Atan2(second.direction.z,second.direction.x)-Mathf.Atan2(first.direction.z,first.direction.x),2*Mathf.PI);
                    if(angle<.26f||angle>Mathf.PI-.15f)continue;
                    var u=new Vector2(first.direction.x,first.direction.z);var v=new Vector2(second.direction.x,second.direction.z);var nu=new Vector2(-u.y,u.x);var nv=new Vector2(v.y,-v.x);
                    float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
                    var p1=nu*first.half;var p2=nv*second.half;float cross=Cross(u,v);if(Mathf.Abs(cross)<.001f)continue;
                    var corner=p1+u*(Cross(p2-p1,v)/cross);
                    float radius=Mathf.Clamp(Mathf.Min(first.half,second.half)*1.5f,3,8);
                    float available=Mathf.Min(first.length-Vector2.Dot(corner,u),second.length-Vector2.Dot(corner,v))-.5f;
                    radius=Mathf.Min(radius,Mathf.Max(0,available)*Mathf.Tan(angle*.5f));if(radius<.75f)continue;
                    var c1=p1+nu*radius;var c2=p2+nv*radius;var centre=c1+u*(Cross(c2-c1,v)/cross);var tangent=centre-nu*radius;
                    float start=Mathf.Atan2(tangent.y-centre.y,tangent.x-centre.x);int count=Mathf.CeilToInt((Mathf.PI-angle)*radius/.35f);
                    var origin=entries[0].f.points[entries[0].i];var fillet=new List<Vector3>{origin+new Vector3(corner.x,0,corner.y)};
                    for(int k=0;k<=count;k++){float a=start-(Mathf.PI-angle)*k/count;var point=centre+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*radius;fillet.Add(origin+new Vector3(point.x,0,point.y));}
                    mouths.Add(Positive(fillet));
                }
            }
            var mouthUnion=Clipper.Union(mouths,new PathsD(),FillRule.NonZero,3);
            var uncovered=Clipper.Difference(mouthUnion,union,FillRule.NonZero,3);
            var blocked=new PathsD(protectedSpace);
            // Preserve the .35m round offset, including the default hundredth-
            // metre input/output rounding, before deciding a footprint is far.
            foreach(var house in PavingBuildings(source,uncovered,.37))blocked.AddRange(Clipper.InflatePaths(new PathsD{Positive(house.points)},.35,JoinType.Round,EndType.Polygon));
            var infill=Clipper.Difference(uncovered,blocked,FillRule.NonZero,3);
            var result=new List<W.PavingPatch>();
            void Add(PathsD contours,bool island)
            {
                var clean=contours.Select(p=>Clipper.TrimCollinear(p,3)).Where(p=>p.Count>=3&&Math.Abs(Clipper.Area(p))>.0001).ToArray();
                // Assign each hole once. Repeating this search for every outer
                // contour becomes cubic in dense town-centre road networks.
                var outers=clean.Where(p=>Clipper.Area(p)>0).Select(p=>(path:p,area:Clipper.Area(p),minX:p.Min(v=>v.x),maxX:p.Max(v=>v.x),minZ:p.Min(v=>v.y),maxZ:p.Max(v=>v.y),group:new PathsD{p})).OrderBy(p=>p.area).ToArray();
                foreach(var hole in clean.Where(p=>Clipper.Area(p)<0))
                {
                    var point=hole[0];
                    foreach(var outer in outers)if(point.x>=outer.minX&&point.x<=outer.maxX&&point.y>=outer.minZ&&point.y<=outer.maxZ&&Clipper.PointInPolygon(point,outer.path,3)!=PointInPolygonResult.IsOutside){outer.group.Add(hole);break;}
                }
                foreach(var outer in outers)
                {
                    var triangles=PavingTriangles(outer.group);
                    foreach(var triangle in triangles)if(Math.Abs(Clipper.Area(triangle))>.0001){var canonical=new PathD(triangle.Select(v=>new PointD((float)v.x,(float)v.y)));if(Math.Abs(Clipper.Area(canonical))>.0001)result.Add(new W.PavingPatch{outline=canonical,triangles=new PathsD{canonical},island=island});}
                }
            }
            Add(infill,false);Add(Clipper.Difference(islands,new PathsD(PavingBuildings(source,islands,.001).Select(h=>Positive(h.points))),FillRule.NonZero,3),true);return result;
        }

 }
}
