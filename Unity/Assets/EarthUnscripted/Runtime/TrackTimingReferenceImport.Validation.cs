using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using EarthUnscripted.Core;
namespace EarthUnscripted
{
    internal static partial class TrackTimingReferenceImport
    {
        internal const string Recipe="verified-comparable-track-display-references-v1";
        static bool Hash(string x)=>x!=null&&x.Length==64&&x.All(c=>c>='0'&&c<='9'||c>='a'&&c<='f');
        static void Need(bool value,string reason){if(!value)throw new InvalidDataException("Track display references: "+reason);}
        // Pure validation entry point: coordinator exercises actual source in isolation.
        internal static List<TrackTimingReference> Parse(JObject input,string source,string assembly,string context,string layout)
        {
            Need(input!=null&&(string)input["recipe"]==Recipe,"unsupported recipe");
            Need(Hash(source)&&Hash(assembly)&&(string)input["source"]==source&&(string)input["assembly"]==assembly,"source/build mismatch");
            Need(input["records"] is JArray all&&all.Count>0&&all.Count<=256,"bounded nonempty records required");
            var records=(JArray)input["records"];var result=new List<TrackTimingReference>();
            foreach(var item in records)
            {
                Need(item is JObject,"record must be an object");var row=(JObject)item;
                Need((bool?)row["nativeValid"]==true&&(bool?)row["fullCourseCoverage"]==true&&(bool?)row["completeSplitCoverage"]==true&&(int?)row["runtimeErrorCount"]==0,"unverified or invalid reference");
                Need(Hash((string)row["nativeResultSha256"])&&Hash((string)row["fullTraceSha256"]),"missing retained producer/trace pins");
                string driver=(string)row["driver"],recordContext=(string)row["comparisonContext"],recordLayout=(string)row["layoutIdentity"];
                Need(driver=="INSTRUCTOR"||driver=="STIG"||driver=="YOU","unknown measured driver");
                Need(row["mainSeconds"] is JArray main&&main.Count==3&&row["subSeconds"] is JArray sub&&(sub.Count==10||sub.Count==TrackTimingLayout.SubSectorCount),"complete split vectors required");
                var reference=new TrackTimingReference(driver,recordContext,recordLayout,(double)row["lapSeconds"],row["mainSeconds"].ToObject<double[]>(),row["subSeconds"].ToObject<double[]>());
                if(reference.Context==context&&reference.Layout==layout)result.Add(reference);
            }
            return result;
        }
    }
}
