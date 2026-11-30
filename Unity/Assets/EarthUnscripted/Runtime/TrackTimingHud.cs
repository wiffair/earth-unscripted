using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EarthUnscripted.Core;

namespace EarthUnscripted
{
    // Shared presentation for human, ordinary Stig, instructor and comparison laps.
    // Producers supply their native measured clocks and final validity. This class
    // cannot write car inputs, physics, rewards, profiles, LapTracker or game time.
    public static class TrackTimingHud
    {
        static readonly TrackTimingBook book=new TrackTimingBook();
        static readonly Dictionary<GameSession,Track> visible=new Dictionary<GameSession,Track>();
        static GUIStyle title,label,small,led,subTime,historyTime;
        static string F(float value)=>value.ToString("R",CultureInfo.InvariantCulture);
        public static string ComparisonContext(GameSession session,RoutePath route)
        {
            var car=session.Car;
            return "track-display-context-v1|"+RacingDriverV2.Fingerprint(route)+"|"+car.PhysicalSetupIdentity+"|"+session.Weather+"|"+F(car.SurfaceWetness)+"|"+F(car.SurfaceIce)+"|"+F(car.SurfaceFrost)+"|"+F(car.SurfaceSnow)+"|"+F(car.PhysicalAmbientTemperatureC);
        }
        public static Track CreateForCircuit(GameSession session,RoutePath route,string driver)
        {
            return Create(session,route,driver,ComparisonContext(session,route));
        }
        public static JObject Export(GameSession session)=>session&&visible.TryGetValue(session,out var current)?current.Export():null;
        public sealed class Track
        {
            public readonly TrackTimingRun Run;
            readonly GameSession session;
            public Track(GameSession owner,TrackTimingRun run){session=owner;Run=run;}
            public void Start(double progress,double elapsedSeconds=0){visible[session]=this;Run.Start(progress,elapsedSeconds);}
            public void Observe(double progress,double elapsedSeconds,bool validSoFar){Run.Observe(progress,elapsedSeconds,validSoFar);}
            public TrackTimingReference Complete(double nativeSeconds,bool nativeValid){return Run.Complete(nativeSeconds,nativeValid);}
            public void Abort(string reason){Run.Abort(reason);}
            public JObject Export()=>new JObject{
                ["recipe"]="track-display-timing-v1",["driver"]=Run.Driver,["comparisonContext"]=Run.Context,["layoutIdentity"]=Run.Layout.Identity,
                ["mainBoundaryMetres"]=new JArray(Run.Layout.MainEnds),["mainBoundaryProvenance"]=Run.Layout.MainProvenance,["mainBoundaryEvidence"]=Run.Layout.Evidence,
                ["subBoundaryMetres"]=new JArray(Run.Layout.SubEnds),["subMainSectorZeroBased"]=new JArray(Run.Layout.SubMain),["subBoundaryProvenance"]=Run.Layout.SubProvenance,
                ["mainSeconds"]=new JArray(Run.MainSeconds),["subSeconds"]=new JArray(Run.SubSeconds),
                ["completedMainSectors"]=Run.CompletedMain,["completedSubSectors"]=Run.CompletedSub,
                ["previousMainSeconds"]=new JArray(Run.LastMainSeconds),["previousSubSeconds"]=new JArray(Run.LastSubSeconds),
                ["mainLeds"]=JArray.FromObject(Run.MainLeds),["subLeds"]=JArray.FromObject(Run.SubLeds),
                ["elapsedSeconds"]=Run.Elapsed,["lastLapSeconds"]=Run.LastLap,["lastValid"]=Run.LastValid,["validSoFar"]=Run.Valid,
                ["theoreticalBestLapSeconds"]=Run.TheoreticalBestLap,["recentLaps"]=History(Run),
                ["completeSplitCoverage"]=Run.CompleteCoverage,["personalBestSeconds"]=Run.BestLap,["sessionBestSeconds"]=Run.SessionBestLap,
                ["scope"]="Additive display splits; native production or comparison final validity required before any record promotion. Purple means this comparable local timing session, not a worldwide record."};
        }
        static JArray History(TrackTimingRun run)
        {var rows=new JArray();foreach(var lap in run.RecentLaps)rows.Add(new JObject{["lap"]=lap.Number,["seconds"]=lap.Seconds,["valid"]=lap.Valid,["fastest"]=run.IsFastestLap(lap)});return rows;}
        public static Track Create(GameSession session,RoutePath route,string driver,string context,TrackTimingLayout layout=null)
        {
            if(!session||route==null||!route.IsClosed)throw new ArgumentException("Circuit timing requires current closed route");
            var definition=layout??TrackTimingLayouts.ForCircuit(route);
            TrackTimingReferenceImport.Apply(context,definition.Identity,book.ImportValidReference);
            if(visible.TryGetValue(session,out var existing)&&existing.Run.Driver==driver&&existing.Run.Context==context&&existing.Run.Layout.Identity==definition.Identity)return existing;
            var track=new Track(session,new TrackTimingRun(definition,book,driver,context));visible[session]=track;return track;
        }
        // Import only root-verified, source-pinned comparable VALID references. No
        // automatic import of legacy equal-third records or invalid/private laps.
        public static void ImportValidReference(TrackTimingReference reference)=>book.ImportValidReference(reference);
        public static void Forget(GameSession session){if(!ReferenceEquals(session,null))visible.Remove(session);}
        public static bool Has(GameSession session)=>session&&visible.ContainsKey(session);
        static string TimeText(double value)=>value>0?((int)value/60).ToString(CultureInfo.InvariantCulture)+":"+(value%60).ToString("00.000",CultureInfo.InvariantCulture):"--:--.---";
        static Color LedColour(TimingLed state)
        {
            switch(state){case TimingLed.Slower:return new Color(.98f,.76f,.12f);case TimingLed.PersonalBest:return new Color(.2f,.91f,.42f);case TimingLed.SessionBest:return new Color(.76f,.38f,1);case TimingLed.Invalid:return new Color(.5f,.5f,.52f);default:return new Color(.27f,.33f,.39f);}
        }
        static string Symbol(TimingLed state)
        {switch(state){case TimingLed.Slower:return "+";case TimingLed.PersonalBest:return "PB";case TimingLed.SessionBest:return "SB";case TimingLed.Invalid:return "X";case TimingLed.Pending:return "=";default:return "·";}}
        static void Styles()
        {
            if(title!=null)return;
            title=new GUIStyle(GUI.skin.label){fontSize=14,fontStyle=FontStyle.Bold};title.normal.textColor=Color.white;
            label=new GUIStyle(GUI.skin.label){fontSize=11};label.normal.textColor=Color.white;
            small=new GUIStyle(label){fontSize=10};small.normal.textColor=new Color(.82f,.87f,.91f);
            led=new GUIStyle(label){fontSize=10,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter};led.normal.textColor=new Color(.035f,.045f,.055f);
            subTime=new GUIStyle(small){alignment=TextAnchor.MiddleCenter,fontSize=8};
            historyTime=new GUIStyle(label){alignment=TextAnchor.MiddleRight};
        }
        static void DrawHistory(TrackTimingRun run,Rect bounds,Color old)
        {
            GUI.color=new Color(.035f,.055f,.07f,.88f);GUI.DrawTexture(bounds,Texture2D.whiteTexture);GUI.color=old;
            float x=bounds.x+8,y=bounds.y+7,w=bounds.width-16;
            GUI.Label(new Rect(x,y,w,17),"LAST 12 LAPS",label);y+=20;
            for(int i=0;i<run.RecentLaps.Count;i++)
            {
                var lap=run.RecentLaps[i];GUI.color=run.IsFastestLap(lap)?LedColour(TimingLed.SessionBest):lap.Valid?old:new Color(.65f,.67f,.69f,old.a);
                GUI.Label(new Rect(x,y+i*16,28,16),"L"+lap.Number,small);
                GUI.Label(new Rect(x+26,y+i*16,w-26,16),TimeText(lap.Seconds)+(lap.Valid?"":" X"),historyTime);
            }
            if(run.RecentLaps.Count==0)GUI.Label(new Rect(x,y,w,18),"No completed laps",small);
            GUI.color=old;y=bounds.yMax-39;
            GUI.Label(new Rect(x,y,w,16),"THEORETICAL BEST",small);
            GUI.Label(new Rect(x,y+15,w,20),TimeText(run.TheoreticalBestLap),title);
        }
        public static Rect HistoryBounds(int screenWidth,int screenHeight,Matrix4x4 currentGui,bool detailedHud)
        {
            // Match the actual DrivingUI circuit-name card (1440x900 canvas),
            // even when the AI overlay calls us in its different1280x800 canvas.
            float scale=Mathf.Min(screenWidth/1440f,screenHeight/900f);
            var screenPoint=new Vector3((screenWidth-1440*scale)*.5f+28*scale,(screenHeight-900*scale)*.5f+(detailedHud?241:136)*scale,0);
            var anchor=currentGui.inverse.MultiplyPoint3x4(screenPoint);return new Rect(anchor.x,anchor.y,144,264);
        }
        public static bool Draw(GameSession session,Rect bounds)
        {
            if(!session||!visible.TryGetValue(session,out var track))return false;Styles();var run=track.Run;
            // Anchor the shared human/AI panel in the caller's current GUI space.
            // The inverse matrix accounts for both scaling and letterbox offsets;
            // the original bounds argument remains compatible with existing callers.
            Vector3 topRight=GUI.matrix.inverse.MultiplyPoint3x4(new Vector3(Screen.width,0,0));
            bounds=new Rect(topRight.x-432,topRight.y+40,420,116);
            var old=GUI.color;GUI.color=new Color(.035f,.055f,.07f,.88f);GUI.DrawTexture(bounds,Texture2D.whiteTexture);GUI.color=old;
            float x=bounds.x+10,y=bounds.y+7,w=bounds.width-20;
            GUI.Label(new Rect(x,y,w,22),run.Driver+"  LAP "+TimeText(run.Elapsed)+"   BEST "+TimeText(run.BestLap),title);y+=22;
            GUI.Label(new Rect(x,y,w,15),(run.Valid?run.Status:"INVALID · "+run.Status)+"  ·  SB "+TimeText(run.SessionBestLap),small);y+=17;
            float mainWidth=(w-12)/3;
            for(int i=0;i<3;i++)
            {
                bool current=i<run.CompletedMain;var state=run.DisplayMainLed(i);double seconds=current?run.MainSeconds[i]:run.LastMainSeconds[i];
                if(run.Running&&i==run.CompletedMain){seconds=run.Elapsed;for(int k=0;k<run.CompletedMain;k++)seconds-=run.MainSeconds[k];state=run.Valid?TimingLed.Pending:TimingLed.Invalid;}
                float sx=x+i*(mainWidth+6);GUI.color=LedColour(state);GUI.DrawTexture(new Rect(sx,y,mainWidth,5),Texture2D.whiteTexture);GUI.color=old;
                GUI.Label(new Rect(sx,y+6,mainWidth,18),"S"+(i+1)+" "+TimeText(seconds)+" "+Symbol(state),label);
            }
            y+=29;
            float subWidth=(mainWidth-5*2)/TrackTimingLayout.SubSectorsPerMain;
            for(int i=0;i<TrackTimingLayout.SubSectorCount;i++)
            {
                bool current=i<run.CompletedSub;var state=run.DisplaySubLed(i);double seconds=current?run.SubSeconds[i]:run.LastSubSeconds[i];
                int sector=i/TrackTimingLayout.SubSectorsPerMain,split=i%TrackTimingLayout.SubSectorsPerMain;
                float sx=x+sector*(mainWidth+6)+split*(subWidth+2);
                GUI.color=LedColour(state);GUI.DrawTexture(new Rect(sx,y,subWidth,14),Texture2D.whiteTexture);GUI.color=old;
                GUI.Label(new Rect(sx,y,subWidth,14),(split+1).ToString(CultureInfo.InvariantCulture),led);
                GUI.Label(new Rect(sx,y+15,subWidth,16),seconds>0?seconds.ToString("0.00",CultureInfo.InvariantCulture):"--",subTime);
            }
            DrawHistory(run,HistoryBounds(Screen.width,Screen.height,GUI.matrix,session.Profile.detailedHud),old);
            GUI.color=old;return true;
        }
    }
}
