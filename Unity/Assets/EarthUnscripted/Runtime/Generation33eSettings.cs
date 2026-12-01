using System;
namespace EarthUnscripted
{
 public static class Generation33eSettings
 {
  public const string HybridFlag="-earthUnscriptedHybridJunctions",RefinementFlag="-earthUnscriptedHybridRefinement";
  public static bool Resolve(bool saved,string[] args,string flag)
  {
   int at=Array.IndexOf(args,flag);if(at<0)return saved;
   if(Array.LastIndexOf(args,flag)!=at||at+1>=args.Length)throw new ArgumentException("One on/off value required for "+flag);
   if(args[at+1]=="on")return true;if(args[at+1]=="off")return false;throw new ArgumentException("Invalid "+flag);
  }
 }
}
