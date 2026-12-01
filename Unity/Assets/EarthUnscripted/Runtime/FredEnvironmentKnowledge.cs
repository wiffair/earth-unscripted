using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    // Known fit/specification information, coarse instrument/inspection readings and
    // visible weather. No contact friction, future weather or hidden grit schedule.
    internal struct FredEnvironmentCues
    {
        public string Specification, WeatherKind, CarSetup;
        public int ServiceRevision;
        public bool RacingTyres, PavedContacts;
        public float TemperatureC, Wear, DeclaredDryGrip, VisibleWeatherGrip;
    }

    /// <summary>
    /// Portable empirical tyre response, separate from route-specific corner knowledge.
    /// Ratios are relative to declared hardware and a visible-weather prior, not tyre Mu.
    /// Warm-up/wear defaults below are explicitly uncertain game assumptions. Supported
    /// motion near a limit can replace them; low-demand cruising cannot identify a limit.
    /// Main-thread owner: the driver's sampled perception loop. No vehicle mutation.
    /// </summary>
    internal sealed class FredEnvironmentKnowledge
    {
        const string Recipe="fred-tyre-weather-awareness-v1";
        internal const int MaximumProfiles=256;
        const float WeatherNoticeThreshold=.03f;
        readonly List<Profile> profiles=new List<Profile>();
        bool bound;
        int previousServiceRevision;
        float previousNominal, meaningfulWeather;
        string previousSpecification, previousWeatherKind;
        FredEnvironmentCues current;
        Profile currentProfile;
        JObject summary=new JObject();
        public string CurrentContextKey {get;private set;}
        public string CurrentPaceContextKey {get;private set;}
        public int Samples {get;private set;}
        public int FitChanges {get;private set;}
        public int WeatherChanges {get;private set;}
        public int SpecificationChanges {get;private set;}
        public bool CapacityReached {get;private set;}
        public JObject Summary=>summary;

        internal sealed class Profile
        {
            public string Key, Specification, WeatherKind, TemperatureBand;
            public int WearBand, TemperatureBucket;
            public float Ratio, LowerBoundRatio, LimitSeconds, SupportingSeconds;
        }
        internal struct Prediction
        {
            public float ExpectedGrip, NominalRatio;
            public bool FirstInspection, FitChanged, SpecificationChanged, WeatherChanged, ContextChanged, HasEvidence;
            public bool MacroChange=>FitChanged||SpecificationChanged||WeatherChanged;
        }
        static bool Finite(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value);
        static string Hash(string text)
        {
            using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","").ToLowerInvariant();
        }
        static string TemperatureBand(FredEnvironmentCues cue)=>cue.TemperatureC<(cue.RacingTyres?55:25)?"cold":cue.TemperatureC>(cue.RacingTyres?110:90)?"hot":"working";
        static float UnlearnedRatio(FredEnvironmentCues cue)
        {
            string band=TemperatureBand(cue);
            float thermal=cue.RacingTyres?Mathf.Lerp(.88f,1,Mathf.InverseLerp(20,85,cue.TemperatureC)):Mathf.Lerp(.97f,1,Mathf.InverseLerp(0,50,cue.TemperatureC));
            if(band=="hot")thermal=Mathf.Lerp(thermal,.94f,Mathf.InverseLerp(cue.RacingTyres?110:90,160,cue.TemperatureC));
            return thermal*(1-.10f*cue.Wear);
        }
        static void Validate(FredEnvironmentCues cue)
        {
            if(string.IsNullOrEmpty(cue.CarSetup)||cue.CarSetup.Length>4096||string.IsNullOrEmpty(cue.Specification)||cue.Specification.Length>512||string.IsNullOrEmpty(cue.WeatherKind)||cue.WeatherKind.Length>32||cue.ServiceRevision<0||
                !Finite(cue.TemperatureC)||cue.TemperatureC< -50||cue.TemperatureC>200||!Finite(cue.Wear)||cue.Wear<0||cue.Wear>1||
                !Finite(cue.DeclaredDryGrip)||cue.DeclaredDryGrip<=0||cue.DeclaredDryGrip>3||!Finite(cue.VisibleWeatherGrip)||cue.VisibleWeatherGrip<.15f||cue.VisibleWeatherGrip>1)
                throw new ArgumentException("Invalid known tyre/weather observation");
        }
        public Prediction Observe(FredEnvironmentCues cue)
        {
            Validate(cue);Samples++;
            int weatherBand=cue.VisibleWeatherGrip>=.97f?0:cue.VisibleWeatherGrip>=.85f?1:cue.VisibleWeatherGrip>=.6f?2:3;
            int wearBand=Mathf.Min(19,Mathf.FloorToInt(cue.Wear*20));
            int temperatureBucket=Mathf.FloorToInt(cue.TemperatureC/10);
            string key=Hash(cue.Specification)+"|"+cue.WeatherKind+"|"+weatherBand+"|"+temperatureBucket+"|"+wearBand;
            float nominal=cue.DeclaredDryGrip*cue.VisibleWeatherGrip*UnlearnedRatio(cue);
            var result=new Prediction{FirstInspection=!bound,ContextChanged=bound&&key!=CurrentContextKey,NominalRatio=bound?nominal/Mathf.Max(.01f,previousNominal):1};
            result.SpecificationChanged=bound&&cue.Specification!=previousSpecification;
            result.FitChanged=bound&&cue.ServiceRevision!=previousServiceRevision;
            // Compare against the last noticed condition, not the preceding sample:
            // slow rain build-up must accumulate into a meaningful visible change.
            result.WeatherChanged=bound&&(cue.WeatherKind!=previousWeatherKind||Math.Abs(cue.VisibleWeatherGrip-meaningfulWeather)>=WeatherNoticeThreshold);
            if(result.FitChanged)FitChanges++;
            if(result.SpecificationChanged)SpecificationChanges++;
            if(result.WeatherChanged)WeatherChanges++;
            if(!bound||result.WeatherChanged)meaningfulWeather=cue.VisibleWeatherGrip;
            currentProfile=profiles.Find(profile=>profile.Key==key);
            float ratio=currentProfile==null?UnlearnedRatio(cue):Mathf.Max(currentProfile.Ratio,currentProfile.LowerBoundRatio);
            result.ExpectedGrip=Mathf.Clamp(cue.DeclaredDryGrip*cue.VisibleWeatherGrip*ratio,.15f,1.8f);
            result.HasEvidence=currentProfile!=null&&(currentProfile.LimitSeconds>0||currentProfile.SupportingSeconds>0);
            CurrentPaceContextKey=Hash(cue.Specification)+"|"+cue.WeatherKind+"|"+weatherBand+"|"+TemperatureBand(cue)+"|"+(cue.Wear>=.5f?"worn":"fresh")+"|car:"+Hash(cue.CarSetup);
            CurrentContextKey=key;current=cue;previousNominal=nominal;previousSpecification=cue.Specification;previousServiceRevision=cue.ServiceRevision;previousWeatherKind=cue.WeatherKind;bound=true;
            summary=new JObject{["recipe"]=Recipe,["samples"]=Samples,["context"]=key,["tyreSpecification"]=cue.Specification,["serviceRevision"]=cue.ServiceRevision,["temperatureGaugeC"]=cue.TemperatureC,["wearInspection"]=cue.Wear,["temperatureBand"]=TemperatureBand(cue),["weatherKind"]=cue.WeatherKind,["visibleWeatherPrior"]=cue.VisibleWeatherGrip,["expectedGrip"]=result.ExpectedGrip,["learnedProfiles"]=profiles.Count,["fitChanges"]=FitChanges,["specificationChanges"]=SpecificationChanges,["weatherChanges"]=WeatherChanges,["lastChange"]=result.FitChanged?"tyre_service":result.SpecificationChanged?"tyre_specification":result.WeatherChanged?"visible_weather":result.FirstInspection?"session_inspection":result.ContextChanged?"thermal_or_wear_context":"continuous_observation",["pavedContactEvidence"]=cue.PavedContacts,["exactContactGripObserved"]=false};
            return result;
        }
        public void RecordDemand(float demand,bool limit,float deltaTime,bool learn)
        {
            if(!bound||!learn||!current.PavedContacts||!Finite(demand)||demand<.3f||demand>1.8f||deltaTime<=0||deltaTime>.05f)return;
            float prior=current.DeclaredDryGrip*current.VisibleWeatherGrip;
            float ratio=Mathf.Clamp(demand/Mathf.Max(.1f,prior),.2f,2.5f);
            if(!limit&&demand<prior*UnlearnedRatio(current))return;
            if(currentProfile==null)
            {
                if(profiles.Count>=MaximumProfiles){CapacityReached=true;return;} // Existing knowledge is never evicted.
                currentProfile=new Profile{Key=CurrentContextKey,Specification=current.Specification,WeatherKind=current.WeatherKind,TemperatureBand=TemperatureBand(current),WearBand=Mathf.Min(19,Mathf.FloorToInt(current.Wear*20)),TemperatureBucket=Mathf.FloorToInt(current.TemperatureC/10),Ratio=UnlearnedRatio(current)};
                profiles.Add(currentProfile);
            }
            if(limit)
            {
                currentProfile.Ratio=Mathf.Lerp(currentProfile.Ratio,ratio,deltaTime/(.5f+Mathf.Min(30,currentProfile.LimitSeconds)));
                currentProfile.LimitSeconds+=deltaTime;
            }
            else
            {
                // This is a demonstrated lower bound, never a claim that cruising
                // at low acceleration reveals the tyre's maximum available grip.
                currentProfile.LowerBoundRatio=Mathf.Max(currentProfile.LowerBoundRatio,ratio);
                currentProfile.SupportingSeconds+=deltaTime;
            }
        }
        public JObject Export()=>new JObject{["recipe"]=Recipe,["profiles"]=JArray.FromObject(profiles),["samples"]=Samples,["fitChanges"]=FitChanges,["weatherChanges"]=WeatherChanges,["specificationChanges"]=SpecificationChanges,["capacityReached"]=CapacityReached,["currentContextKey"]=CurrentContextKey,["paceContextKey"]=CurrentPaceContextKey,["lastObservation"]=summary.DeepClone()};
        public static FredEnvironmentKnowledge Restore(JObject value)
        {
            if(value==null)return new FredEnvironmentKnowledge();
            if((string)value["recipe"]!=Recipe||!(value["profiles"] is JArray array)||array.Count>MaximumProfiles)throw new ArgumentException("Unknown tyre/weather knowledge");
            var restored=new FredEnvironmentKnowledge();var keys=new HashSet<string>();
            foreach(JObject item in array)
            {
                var profile=item.ToObject<Profile>();
                if(profile==null||string.IsNullOrEmpty(profile.Key)||profile.Key.Length>160||!keys.Add(profile.Key)||string.IsNullOrEmpty(profile.Specification)||profile.Specification.Length>512||string.IsNullOrEmpty(profile.WeatherKind)||profile.WeatherKind.Length>32||
                    !new[]{"cold","working","hot"}.Contains(profile.TemperatureBand)||profile.WearBand<0||profile.WearBand>19||profile.TemperatureBucket< -5||profile.TemperatureBucket>20||!Finite(profile.Ratio)||profile.Ratio<.2f||profile.Ratio>2.5f||!Finite(profile.LowerBoundRatio)||profile.LowerBoundRatio<0||profile.LowerBoundRatio>2.5f||
                    !Finite(profile.LimitSeconds)||profile.LimitSeconds<0||!Finite(profile.SupportingSeconds)||profile.SupportingSeconds<0)throw new ArgumentException("Invalid learned tyre/weather profile");
                restored.profiles.Add(profile);
            }
            foreach(string counter in new[]{"samples","fitChanges","weatherChanges","specificationChanges"})if((int?)value[counter]==null||(int)value[counter]<0)throw new ArgumentException("Invalid awareness counter");
            restored.Samples=(int)value["samples"];restored.FitChanges=(int)value["fitChanges"];restored.WeatherChanges=(int)value["weatherChanges"];restored.SpecificationChanges=(int)value["specificationChanges"];restored.CapacityReached=(bool?)value["capacityReached"]??false;restored.CurrentContextKey=(string)value["currentContextKey"];restored.CurrentPaceContextKey=(string)value["paceContextKey"];restored.summary=(JObject)value["lastObservation"]?.DeepClone()??new JObject();
            // Rebind live service revision and current gauges on the new vehicle/session.
            return restored;
        }
    }
}
