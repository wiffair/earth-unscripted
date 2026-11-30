using System;
using System.IO;
using Newtonsoft.Json.Linq;
using EarthUnscripted;
using EarthUnscripted.Core;
static class ReferenceContracts
{
    static int n;
    static void Need(bool x,string reason){n++;if(!x)throw new Exception(reason);}
    static JObject Bundle()
    {
        return new JObject{["recipe"]=TrackTimingReferenceImport.Recipe,["source"]=new string('a',64),["assembly"]=new string('b',64),["records"]=new JArray(new JObject{["driver"]="INSTRUCTOR",["comparisonContext"]="CAR/WEATHER",["layoutIdentity"]="CIRCUIT/LAYOUT",["nativeValid"]=true,["fullCourseCoverage"]=true,["completeSplitCoverage"]=true,["runtimeErrorCount"]=0,["nativeResultSha256"]=new string('c',64),["fullTraceSha256"]=new string('d',64),["lapSeconds"]=30d,["mainSeconds"]=new JArray(10d,10d,10d),["subSeconds"]=new JArray(3d,3d,3d,3d,3d,3d,3d,3d,3d,3d)})};
    }
    static System.Collections.Generic.List<TrackTimingReference> Parse(JObject b,string source=null,string assembly=null,string context="CAR/WEATHER",string layout="CIRCUIT/LAYOUT")=>TrackTimingReferenceImport.Parse(b,source??new string('a',64),assembly??new string('b',64),context,layout);
    static void Refused(Action mutate,string reason){bool no=false;try{mutate();}catch(Exception e)when(e is InvalidDataException||e is ArgumentException){no=true;}Need(no,reason);}
    public static int Main()
    {
        var input=Bundle();var parsed=Parse(input);Need(parsed.Count==1&&parsed[0].Lap==30,"matching complete valid reference");
        Need(Parse(input,context:"DIFFERENT/WEATHER").Count==0,"setup/weather context mismatch excluded");Need(Parse(input,layout:"OTHER/LAYOUT").Count==0,"layout mismatch excluded");
        Refused(()=>Parse(input,source:new string('e',64)),"different source refused");Refused(()=>Parse(input,assembly:new string('e',64)),"different assembly refused");
        foreach(string key in new[]{"nativeValid","fullCourseCoverage","completeSplitCoverage"}){var b=Bundle();b["records"][0][key]=false;Refused(()=>Parse(b),key);}
        foreach(string key in new[]{"nativeResultSha256","fullTraceSha256"}){var b=Bundle();b["records"][0][key]="missing";Refused(()=>Parse(b),key);}
        {var b=Bundle();b["records"][0]["runtimeErrorCount"]=1;Refused(()=>Parse(b),"runtime failure excluded");}
        {var b=Bundle();b["records"][0]["lapSeconds"]=29;Refused(()=>Parse(b),"inconsistent total excluded");}
        {var b=Bundle();b["records"][0]["subSeconds"]=new JArray(3,3);Refused(()=>Parse(b),"incomplete subdivisions excluded");}
        {var b=Bundle();b["records"][0]["driver"]="LEGACY";Refused(()=>Parse(b),"unmeasured driver excluded");}
        {var b=Bundle();b["recipe"]="legacy";Refused(()=>Parse(b),"legacy recipe excluded");}
        {var b=Bundle();b["records"]=new JArray();Refused(()=>Parse(b),"empty bundle excluded");}
        {var b=Bundle();b["records"][0]["mainSeconds"][0]=-1;Refused(()=>Parse(b),"negative split excluded");}
        var book=new TrackTimingBook();book.ImportValidReference(parsed[0]);Need(book.OverallLap("CAR/WEATHER","CIRCUIT/LAYOUT")==30,"applies verified display reference");Need(book.OverallLap("OTHER","CIRCUIT/LAYOUT")==0,"book still isolated");
        Console.WriteLine("PASS "+n+" actual display reference validation contracts; no native or file/CLI admission acceptance");return 0;
    }
}
