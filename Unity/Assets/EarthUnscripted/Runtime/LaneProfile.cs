using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using EarthUnscripted.Generation;
using UnityEngine;
using Native=EarthUnscripted.NewbridgePrototype.NewbridgeWorld;
namespace EarthUnscripted
{
    [Serializable] public sealed class RoadLaneSection
    {
        public float station,pavedLeft,pavedRight;
        public float[] laneEdges;
        public string source;
    }
    // One interpolation contract for emitted pavement and gameplay queries.
    // Stations and offsets belong to the immutable normalized source way.
    public static class LaneProfile
    {
        public readonly struct Sample
        {
            readonly RoadLaneSection a,b;readonly float t;
            public Sample(RoadLaneSection first,RoadLaneSection second,float fraction){a=first;b=second;t=fraction;}
            public int Lanes=>a.laneEdges.Length-1;
            public float Edge(int i)=>Mathf.Lerp(a.laneEdges[i],b.laneEdges[i],t);
            public float Left=>Edge(0);public float Right=>Edge(Lanes);
            public float PavedLeft=>Mathf.Lerp(a.pavedLeft,b.pavedLeft,t);
            public float PavedRight=>Mathf.Lerp(a.pavedRight,b.pavedRight,t);
            public float PavedWidth=>PavedRight-PavedLeft;
            public float PavedCentre=>(PavedLeft+PavedRight)*.5f;
        }
        public static bool Has(Native.Feature f)=>f?.laneSections!=null&&f.laneSections.Length>0;
        public static bool Has(GeoRoad r)=>r?.NativeLaneSections!=null&&r.NativeLaneSections.Length>0;
        public static Sample At(RoadLaneSection[] sections,float station)
        {
            if(sections==null||sections.Length==0)throw new ArgumentException("A source lane profile is required");
            int lo=0,hi=sections.Length-1;
            if(station<=sections[0].station)return new Sample(sections[0],sections[0],0);
            if(station>=sections[hi].station)return new Sample(sections[hi],sections[hi],0);
            while(hi-lo>1){int m=(lo+hi)/2;if(sections[m].station<=station)lo=m;else hi=m;}
            return new Sample(sections[lo],sections[hi],Mathf.InverseLerp(sections[lo].station,sections[hi].station,station));
        }
        public static bool RefineFeature(Native.Feature feature)
        {
            if(!Has(feature)||feature.points==null||feature.points.Length<2||feature.sourceStations==null||feature.sourceStations.Length!=feature.points.Length)return false;
            var points=new List<Vector3>();var stations=new List<float>();var ids=feature.sourceNodeIds==null?null:new List<string>();
            points.Add(feature.points[0]);stations.Add(feature.sourceStations[0]);if(ids!=null)ids.Add(feature.sourceNodeIds.Length>0?feature.sourceNodeIds[0]:"lane-profile:missing");
            bool inserted=false;
            for(int i=1;i<feature.points.Length;i++)
            {
                float a=feature.sourceStations[i-1],b=feature.sourceStations[i];
                for(float boundary=NextBoundary(feature.laneSections,a);boundary<b-.00001f;boundary=NextBoundary(feature.laneSections,boundary))
                {
                    if(boundary<=a+.00001f||b<=a)break;
                    points.Add(Vector3.Lerp(feature.points[i-1],feature.points[i],(boundary-a)/(b-a)));stations.Add(boundary);
                    if(ids!=null)ids.Add("lane-profile:"+(feature.sourceId??feature.id)+":"+boundary.ToString("R",System.Globalization.CultureInfo.InvariantCulture));inserted=true;
                }
                points.Add(feature.points[i]);stations.Add(b);if(ids!=null)ids.Add(i<feature.sourceNodeIds.Length?feature.sourceNodeIds[i]:"lane-profile:missing");
            }
            if(!inserted)return false;
            feature.points=points.ToArray();feature.sourceStations=stations.ToArray();if(ids!=null)feature.sourceNodeIds=ids.ToArray();return true;
        }
        public static float NextBoundary(RoadLaneSection[] sections,float station)
        {
            int lo=0,hi=sections.Length;
            while(lo<hi){int middle=(lo+hi)/2;if(sections[middle].station<=station+.00001f)lo=middle+1;else hi=middle;}
            return lo<sections.Length?sections[lo].station:float.PositiveInfinity;
        }
        sealed class StationMap
        {
            public readonly Vector3[] points;public readonly float[] source;public readonly float[] xz,arc;
            readonly Dictionary<Vector3,float> exact=new Dictionary<Vector3,float>();
            readonly Dictionary<Vector2Int,List<int>> cells=new Dictionary<Vector2Int,List<int>>();readonly float reach;
            static Vector2Int Cell(Vector3 p)=>new Vector2Int(Mathf.FloorToInt(p.x/64),Mathf.FloorToInt(p.z/64));
            public StationMap(Vector3[] vertices,float[] stations,float searchReach=0)
            {
                points=vertices;source=stations;xz=new float[points.Length];arc=new float[points.Length];reach=searchReach;
                for(int i=0;i<points.Length;i++)
                {
                    if(i>0){var d=points[i]-points[i-1];xz[i]=xz[i-1]+new Vector2(d.x,d.z).magnitude;arc[i]=arc[i-1]+d.magnitude;}
                    float value=source!=null&&source.Length==points.Length?source[i]:xz[i];if(!exact.ContainsKey(points[i]))exact.Add(points[i],value);
                    if(i==0||reach<=0)continue;
                    var low=Vector3.Min(points[i-1],points[i])-new Vector3(reach,0,reach);var high=Vector3.Max(points[i-1],points[i])+new Vector3(reach,0,reach);var first=Cell(low);var last=Cell(high);
                    for(int z=first.y;z<=last.y;z++)for(int x=first.x;x<=last.x;x++){var key=new Vector2Int(x,z);if(!cells.TryGetValue(key,out var list))cells[key]=list=new List<int>();list.Add(i);}
                }
            }
            float Source(int i)=>source!=null&&source.Length==points.Length?source[i]:xz[i];
            public float Along(float distance,bool threeD)
            {
                var local=threeD?arc:xz;if(local.Length==0)return 0;
                if(distance<=0)return Source(0);if(distance>=local[local.Length-1])return Source(local.Length-1);
                int index=Array.BinarySearch(local,distance);if(index>=0)return Source(index);index=Mathf.Clamp(~index-1,0,local.Length-2);
                return Mathf.Lerp(Source(index),Source(index+1),Mathf.InverseLerp(local[index],local[index+1],distance));
            }
            public float At(Vector3 point)
            {
                if(exact.TryGetValue(point,out float exactStation))return exactStation;
                float best=float.PositiveInfinity,result=0;
                void Consider(int i)
                {var a=points[i-1];var d=points[i]-a;float square=d.x*d.x+d.z*d.z;float t=Mathf.Clamp01(((point.x-a.x)*d.x+(point.z-a.z)*d.z)/Mathf.Max(.000001f,square));var q=a+d*t;float gap=(point.x-q.x)*(point.x-q.x)+(point.z-q.z)*(point.z-q.z);if(gap<best){best=gap;result=Mathf.Lerp(Source(i-1),Source(i),t);}}
                if(cells.TryGetValue(Cell(point),out var candidates))foreach(int i in candidates)Consider(i);
                // Outside this feature's bounded footprint retain a complete
                // fallback; ordinary surface queries use only the local cells.
                if(best>reach*reach)for(int i=1;i<points.Length;i++)Consider(i);
                return result;
            }
        }
        static readonly ConditionalWeakTable<Native.Feature,StationMap> featureStations=new ConditionalWeakTable<Native.Feature,StationMap>();
        static readonly ConditionalWeakTable<GeoRoad,StationMap> roadStations=new ConditionalWeakTable<GeoRoad,StationMap>();
        static StationMap Map(Native.Feature feature)
        {
            var value=featureStations.GetValue(feature,f=>new StationMap(f.points,f.sourceStations,MaximumReach(f)/.7f+16));
            if(!ReferenceEquals(value.points,feature.points)||!ReferenceEquals(value.source,feature.sourceStations))
            {featureStations.Remove(feature);value=featureStations.GetValue(feature,f=>new StationMap(f.points,f.sourceStations,MaximumReach(f)/.7f+16));}
            return value;
        }
        static StationMap Map(GeoRoad road)
        {
            var value=roadStations.GetValue(road,r=>new StationMap(r.points,r.NativeLaneStations));
            if(!ReferenceEquals(value.points,road.points)||!ReferenceEquals(value.source,road.NativeLaneStations))
            {roadStations.Remove(road);value=roadStations.GetValue(road,r=>new StationMap(r.points,r.NativeLaneStations));}
            return value;
        }
        public static float SourceStation(Native.Feature f,float localXZ)=>Map(f).Along(localXZ,false);
        public static float StationAt(Native.Feature f,Vector3 point)=>Map(f).At(point);
        public static float StationAt(Vector3[] points,float[] sourceStations,Vector3 point)
        {
            float nearest=float.PositiveInfinity,result=0,along=0;
            for(int i=1;i<points.Length;i++)
            {
                var a=points[i-1];var d=points[i]-a;float square=d.x*d.x+d.z*d.z;
                float t=Mathf.Clamp01(((point.x-a.x)*d.x+(point.z-a.z)*d.z)/Mathf.Max(.000001f,square));
                var q=a+d*t;float gap=(point.x-q.x)*(point.x-q.x)+(point.z-q.z)*(point.z-q.z);
                float length=Mathf.Sqrt(square);
                if(gap<nearest){nearest=gap;result=sourceStations!=null&&sourceStations.Length==points.Length?Mathf.Lerp(sourceStations[i-1],sourceStations[i],t):along+length*t;}
                along+=length;
            }
            return result;
        }
        // One bounded exact memo per active worker, rather than one unbounded
        // dictionary per source road. Owner-map and immutable profile identity
        // participate in the key. Arrays must be replaced when source data changes.
        const int PreparedSampleBudget = 4096;
        static readonly ThreadLocal<BoundedExactMemo<(object, RoadLaneSection[], Vector3), Sample>> preparedSamples =
            new ThreadLocal<BoundedExactMemo<(object, RoadLaneSection[], Vector3), Sample>>(
                () => new BoundedExactMemo<(object, RoadLaneSection[], Vector3), Sample>(PreparedSampleBudget));

        public static Sample At(Native.Feature f,Vector3 point)
        {
            var map=Map(f);
            if(!f.preparedProfileQueries)return At(f.laneSections,map.At(point));
            var memo=preparedSamples.Value;
            var key=((object)map,f.laneSections,point);
            if(memo.TryGet(key,out var sample))return sample;
            sample=At(f.laneSections,map.At(point));
            memo.Store(key,sample);
            return sample;
        }
        public static Sample AtLocal(Native.Feature f,float station)=>At(f.laneSections,SourceStation(f,station));
        public static float GeoSourceStation(GeoRoad road,float distance)=>Map(road).Along(distance,true);
        public static Sample At(GeoRoad road,float distance)=>At(road.NativeLaneSections,GeoSourceStation(road,distance));
        public static float MaximumReach(Native.Feature f)
        {if(!Has(f))return Mathf.Abs(f.width)*.5f+Mathf.Abs(f.roadCentreOffset);float reach=0;foreach(var s in f.laneSections)reach=Mathf.Max(reach,Mathf.Max(Mathf.Abs(s.pavedLeft),Mathf.Abs(s.pavedRight)));return reach;}
        sealed class UniformPavedProfile
        {
            public readonly bool uniform;public readonly float width,centre;
            public UniformPavedProfile(RoadLaneSection[] sections)
            {
                if(sections.Length==0||sections[0]==null)return;
                float left=sections[0].pavedLeft,right=sections[0].pavedRight;
                if(float.IsNaN(left)||float.IsNaN(right)||float.IsInfinity(left)||float.IsInfinity(right))return;
                foreach(var section in sections)if(section==null||section.pavedLeft!=left||section.pavedRight!=right)return;
                var value=new Sample(sections[0],sections[0],0);width=value.PavedWidth;centre=value.PavedCentre;uniform=true;
            }
        }
        static readonly ConditionalWeakTable<RoadLaneSection[],UniformPavedProfile> uniformPaved=new ConditionalWeakTable<RoadLaneSection[],UniformPavedProfile>();
        internal static bool UniformPaved(Native.Feature f,out float width,out float centre)
        {
            width=centre=0;if(!f.uniformPavedQueries||!Has(f))return false;
            var value=uniformPaved.GetValue(f.laneSections,sections=>new UniformPavedProfile(sections));width=value.width;centre=value.centre;return value.uniform;
        }
        public static float WidthAt(Native.Feature f,Vector3 point)=>UniformPaved(f,out float width,out _)?width:Has(f)?At(f,point).PavedWidth:f.width;
        public static float CentreAt(Native.Feature f,Vector3 point)=>UniformPaved(f,out _,out float centre)?centre:Has(f)?At(f,point).PavedCentre:f.roadCentreOffset;
        public static float LaneCentre(GeoRoad road,float distance,int direction,int trafficSide)
        {
            var section=At(road,distance);int selected=-1,ordinal=trafficSide*direction<0?int.MaxValue:int.MinValue;
            // Continuing lane ordinals survive source splits and one-sided
            // additions. Zero-width and shared centre lanes are never guidance.
            for(int i=0;i<section.Lanes;i++)
            {
                if(section.Edge(i+1)-section.Edge(i)<.5f)continue;
                if(road.NativeLaneDirections!=null&&i<road.NativeLaneDirections.Length&&road.NativeLaneDirections[i]!=direction)continue;
                int identity=road.NativeLaneThroughMap!=null&&i<road.NativeLaneThroughMap.Length?road.NativeLaneThroughMap[i]:i;
                if(identity<0)continue;
                if(selected<0||(trafficSide*direction<0?identity<ordinal:identity>ordinal)){selected=i;ordinal=identity;}
            }
            if(selected<0)
            {
                // An edge-only source way can still be legally driven. Keep
                // its guidance inside a nonzero lane of the allowed direction.
                for(int i=0;i<section.Lanes;i++)if(section.Edge(i+1)-section.Edge(i)>=.5f&&(road.NativeLaneDirections==null||i>=road.NativeLaneDirections.Length||road.NativeLaneDirections[i]==direction)){selected=i;break;}
            }
            return selected<0?float.NaN:(section.Edge(selected)+section.Edge(selected+1))*.5f;
        }
    }
}
