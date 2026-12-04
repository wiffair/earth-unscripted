using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    // Route experience lowers preview targets; live support/traffic/vehicle safety stays authoritative.
    // This opt-in practice owner is separate from frozen comparable timing runs.
    public sealed class StigRouteMemory
    {
        public const string Recipe="stig-open-road-caution-memory-v1";
        public const float CellMetres=25;
        readonly Dictionary<int,float> caps=new Dictionary<int,float>();
        public StigTurnKnowledge Turns {get;private set;}=new StigTurnKnowledge();
        public RoadObstacleKnowledge Obstacles {get;private set;}=new RoadObstacleKnowledge();
        readonly HashSet<int> visited=new HashSet<int>();
        readonly Dictionary<int,float> lineBiases=new Dictionary<int,float>();
        public const float LineCellMetres=5;
        public float KerbSeconds {get;private set;}
        public int KerbFeedbackEvents {get;private set;}
        public float FeedbackScore=>-10*Incidents-KerbSeconds; // Tuning weights: crash10, sustained kerb1/second.
        readonly Dictionary<int,float> approachWidths=new Dictionary<int,float>();
        public int Incidents{get;private set;}
        public int RunsFinished{get;private set;}
        public int ObservedCells=>visited.Count;
        public int CautionCells=>caps.Count;
        public readonly string Context;
        readonly float length;
        public StigRouteMemory(string context,float routeLength)
        {if(string.IsNullOrWhiteSpace(context)||!Finite(routeLength)||routeLength<=0||routeLength>200000)throw new ArgumentException("Invalid route memory context");Context=context;length=routeLength;}
        static bool Finite(float n)=>!float.IsNaN(n)&&!float.IsInfinity(n);
        int Cell(float station){if(!Finite(station)||station<0||station>length+1)throw new ArgumentOutOfRangeException(nameof(station));return Mathf.FloorToInt(station/CellMetres);}
        public void Observe(float station){visited.Add(Cell(station));}
        public void LearnRisk(float station,float observedSpeed)
        {
            if(!Finite(observedSpeed)||observedSpeed<0||observedSpeed>120)throw new ArgumentOutOfRangeException(nameof(observedSpeed));Cell(station);
            float target=Mathf.Clamp(observedSpeed*.7f,3,25);
            for(int cell=Mathf.Max(0,Cell(Mathf.Max(0,station-75)));cell<=Cell(Mathf.Min(length,station+50));cell++)
            {if(caps.TryGetValue(cell,out float old))target=Mathf.Min(target,Mathf.Max(3,old*.8f));caps[cell]=target;}
            Incidents++;
        }
        int LineCell(float station){Cell(station);return Mathf.FloorToInt(station/LineCellMetres);}
        public float LineBias(float station)
        {float at=Mathf.Clamp(station,0,length)/LineCellMetres;int c=Mathf.FloorToInt(at);return Mathf.Lerp(lineBiases.TryGetValue(c,out float a)?a:0,lineBiases.TryGetValue(c+1,out float b)?b:0,at-c);}
        public float CautionCap(float station)=>caps.TryGetValue(Cell(Mathf.Clamp(station,0,length)),out float value)?value:float.PositiveInfinity;
        public bool RewardCleanCell(int cell,float expectedCap)
        {
            if(cell<0||cell>Cell(length)||!Finite(expectedCap)||expectedCap<3||expectedCap>25)throw new ArgumentException("Invalid positive caution evidence");
            if(!caps.TryGetValue(cell,out float old)||Mathf.Abs(old-expectedCap)>.001f)return false;
            float next=Mathf.Min(25,Mathf.Max(old+.5f,old*1.15f));if(old>=24)caps.Remove(cell);else caps[cell]=next;return true;
        }
        public void LearnKerb(float station,float seconds,float awayDirection)
        {
            int cell=LineCell(station);if(!Finite(seconds)||seconds<=0||seconds>1||!Finite(awayDirection)||Mathf.Abs(awayDirection)>1)throw new ArgumentException("Invalid kerb feedback");
            KerbSeconds+=seconds;KerbFeedbackEvents++;
            lineBiases[cell]=Mathf.Clamp(LineBias(station)+awayDirection*.1f,-.75f,.75f);
        }
        public float ApproachWidth(float station)=>approachWidths.TryGetValue(Cell(Mathf.Clamp(station,0,length)),out float value)?value:0;
        public void LearnTightTurn(float station)
        {
            Cell(station);float next=Mathf.Min(.75f,ApproachWidth(station)+.25f);
            for(int c=Cell(Mathf.Max(0,station-75));c<=Cell(Mathf.Min(length,station+25));c++)approachWidths[c]=Mathf.Max(approachWidths.TryGetValue(c,out float old)?old:0,next);
        }
        public float Target(float station,float ordinaryTarget,float deceleration)
        {
            Cell(station);if(!Finite(ordinaryTarget)||ordinaryTarget<0||!Finite(deceleration)||deceleration<=0)throw new ArgumentException("Invalid memory preview");
            float target=ordinaryTarget;
            // Braking reach grows with speed, rather than making remembered hazards abrupt caps.
            float preview=Mathf.Clamp(ordinaryTarget*ordinaryTarget/(2*deceleration)+75,100,1500);
            int first=Cell(Mathf.Max(0,station-CellMetres)),last=Cell(Mathf.Min(length,station+preview));
            for(int cell=first;cell<=last;cell++)if(caps.TryGetValue(cell,out float cap))
                target=Mathf.Min(target,Mathf.Sqrt(cap*cap+2*deceleration*Mathf.Max(0,cell*CellMetres-station-12)));
            return target;
        }
        public void ImportShifted(JObject prior,string expectedContext,float offset)
        {
            if((string)prior["context"]!=expectedContext||!Finite(offset)||offset<0||Mathf.Abs((float)prior["lengthMetres"]+offset-length)>2)throw new InvalidDataException("Retained suffix does not match combined route length");
            var validated=new StigRouteMemory(expectedContext,(float)prior["lengthMetres"]);validated.Import(prior);
            foreach(var p in validated.caps)
            {
                int first=Cell(Mathf.Clamp(p.Key*CellMetres+offset,0,length));int last=Cell(Mathf.Clamp((p.Key+1)*CellMetres+offset,0,length));
                for(int c=first;c<=last;c++)caps[c]=caps.TryGetValue(c,out float old)?Mathf.Min(old,p.Value):p.Value;
            }
            foreach(var p in validated.approachWidths)
            {
                int first=Cell(Mathf.Clamp(p.Key*CellMetres+offset,0,length)),last=Cell(Mathf.Clamp((p.Key+1)*CellMetres+offset,0,length));
                for(int c=first;c<=last;c++)approachWidths[c]=Mathf.Max(approachWidths.TryGetValue(c,out float old)?old:0,p.Value);
            }
            foreach(var p in validated.lineBiases)
            {
                int first=LineCell(Mathf.Clamp(p.Key*LineCellMetres+offset,0,length)),last=LineCell(Mathf.Clamp((p.Key+1)*LineCellMetres+offset,0,length));
                for(int c=first;c<=last;c++)lineBiases[c]=p.Value;
            }
            Turns.ImportShifted(validated.Turns,offset);KerbSeconds=validated.KerbSeconds;KerbFeedbackEvents=validated.KerbFeedbackEvents;
            foreach(int c in validated.visited)visited.Add(Cell(Mathf.Clamp((c+.5f)*CellMetres+offset,0,length)));
            Incidents=validated.Incidents;
        }
        public void FinishRun(){RunsFinished++;}
        public JObject Export()
        {
            var biases=new JObject();foreach(var pair in lineBiases)biases[pair.Key.ToString(System.Globalization.CultureInfo.InvariantCulture)]=pair.Value;
            var widths=new JObject();foreach(var pair in approachWidths)widths[pair.Key.ToString(System.Globalization.CultureInfo.InvariantCulture)]=pair.Value;
            var savedCaps=new JObject();foreach(var pair in caps)savedCaps[pair.Key.ToString(System.Globalization.CultureInfo.InvariantCulture)]=pair.Value;
            var cells=new List<int>(visited);cells.Sort();
            return new JObject{["schema"]=1,["recipe"]=Recipe,["context"]=Context,["lengthMetres"]=length,["incidents"]=Incidents,["runsFinished"]=RunsFinished,["turnLearning"]=Turns.Export(),["roadObstacles"]=Obstacles.Export(),["capsMps"]=savedCaps,["approachWidths"]=widths,["lineBiasMetres"]=biases,["kerbSeconds"]=KerbSeconds,["kerbFeedbackEvents"]=KerbFeedbackEvents,["feedbackScore"]=FeedbackScore,["observedCells"]=JArray.FromObject(cells)};
        }
        public void Import(JObject data)
        {
            if((int?)data["schema"]!=1||(string)data["recipe"]!=Recipe||(string)data["context"]!=Context||(float?)data["lengthMetres"]!=length||
                !(data["capsMps"] is JObject savedCaps)||!(data["observedCells"] is JArray cells)||(int?)data["incidents"]<0||(int?)data["runsFinished"]<0||data["incidents"]==null||data["runsFinished"]==null||savedCaps.Count>10000||cells.Count>10000)throw new InvalidDataException("Incompatible route memory");
            var nextCaps=new Dictionary<int,float>();var nextVisited=new HashSet<int>();
            foreach(var p in savedCaps.Properties())
            {if(!int.TryParse(p.Name,out int c)||c<0||c>Cell(length)||!Finite((float)p.Value)||(float)p.Value<3||(float)p.Value>25)throw new InvalidDataException("Invalid caution cell");nextCaps.Add(c,(float)p.Value);}
            foreach(var p in cells){if(p.Type!=JTokenType.Integer||(int)p<0||(int)p>Cell(length))throw new InvalidDataException("Invalid observed cell");nextVisited.Add((int)p);}
            var nextWidths=new Dictionary<int,float>();
            if(data["approachWidths"]!=null&&(!(data["approachWidths"] is JObject)||((JObject)data["approachWidths"]).Count>10000))throw new InvalidDataException("Invalid retained approach widths");
            if(data["approachWidths"] is JObject widths)foreach(var p in widths.Properties())
            {if(!int.TryParse(p.Name,out int c)||c<0||c>Cell(length)||!Finite((float)p.Value)||(float)p.Value<0||(float)p.Value>.75f)throw new InvalidDataException("Invalid retained approach width");nextWidths.Add(c,(float)p.Value);}
            var nextBiases=new Dictionary<int,float>();float kerbSeconds=(float?)data["kerbSeconds"]??0;int kerbEvents=(int?)data["kerbFeedbackEvents"]??0;
            if(!Finite(kerbSeconds)||kerbSeconds<0||kerbSeconds>10000000||kerbEvents<0)throw new InvalidDataException("Invalid kerb feedback totals");
            if(data["lineBiasMetres"]!=null&&(!(data["lineBiasMetres"] is JObject)||((JObject)data["lineBiasMetres"]).Count>50000))throw new InvalidDataException("Invalid line bias memory");
            if(data["lineBiasMetres"] is JObject biases)foreach(var p in biases.Properties())
            {if(!int.TryParse(p.Name,out int c)||c<0||c>LineCell(length)||!Finite((float)p.Value)||Mathf.Abs((float)p.Value)>.75f)throw new InvalidDataException("Invalid line bias");nextBiases.Add(c,(float)p.Value);}
            var nextTurns=new StigTurnKnowledge();if(data["turnLearning"]!=null){if(!(data["turnLearning"] is JObject savedTurns))throw new InvalidDataException("Invalid turn learning");nextTurns.Import(savedTurns);}
            var nextObstacles=new RoadObstacleKnowledge();if(data["roadObstacles"]!=null&&!(data["roadObstacles"] is JArray))throw new InvalidDataException("Invalid obstacle memory");nextObstacles.Import(data["roadObstacles"] as JArray,length);Obstacles=nextObstacles;
            Turns=nextTurns;lineBiases.Clear();foreach(var p in nextBiases)lineBiases.Add(p.Key,p.Value);KerbSeconds=kerbSeconds;KerbFeedbackEvents=kerbEvents;
            approachWidths.Clear();foreach(var p in nextWidths)approachWidths.Add(p.Key,p.Value);
            caps.Clear();foreach(var p in nextCaps)caps.Add(p.Key,p.Value);visited.Clear();foreach(int c in nextVisited)visited.Add(c);Incidents=(int)data["incidents"];RunsFinished=(int)data["runsFinished"];
        }
    }

    /// <summary>
    /// Shared context keys for Fred's current road learning. Legacy format strings
    /// remain unchanged so Fred's existing route experience still loads. Retired
    /// Stig benchmark modes are unavailable. Fred's shared practice owner is
    /// explicitly admitted through FredRoadPractice.
    /// </summary>
    public static class RoadLearningContext
    {
        public static bool HighSpeedTest => FredRoadPractice.HighSpeedTest;
        public static bool NoSpeedLimit => FredRoadPractice.NoSpeedLimit;
        public static float UncappedTarget => float.MaxValue / 4;
        public static bool Requested => FredRoadPractice.Requested;
        public static string DriverStorage(string name)
        { NamedDriverExperience.Validate(name); return "FredRoad"; }
        public static string DriverContext(JObject context, string name)
        {
            NamedDriverExperience.Validate(name);
            var copy = (JObject)context.DeepClone();
            copy["driverIdentity"] = NamedDriverRegistry.ContextIdentity(name);
            return RoadStudy.StigRoadKnowledgeSeed.CanonicalHash(copy);
        }
        public static string ReadRouteOverride() => FredRoadPractice.ReadRouteOverride();
    }
}
