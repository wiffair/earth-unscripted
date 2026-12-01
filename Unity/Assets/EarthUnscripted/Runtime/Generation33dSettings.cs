using System;
namespace EarthUnscripted
{
 public static class Generation33dSettings
 {
  public const string Flag="-earthUnscriptedRouteJunctions";
  public static bool Resolve(bool saved,string[] args)
  {
   int at=Array.IndexOf(args,Flag);if(at<0)return saved;
   if(at!=Array.LastIndexOf(args,Flag)||at+1>=args.Length)throw new ArgumentException("One on/off route-junction argument required");
   if(args[at+1]=="on")return true;if(args[at+1]=="off")return false;
   throw new ArgumentException("Invalid route-junction mode");
  }
 }
}
