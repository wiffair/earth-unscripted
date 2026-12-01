using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
namespace EarthUnscripted.Exploration {
public sealed class CornerFeature {
 public string Id {get;internal set;} public double TurnInArc {get;internal set;} public double ApexArc {get;internal set;} public double ExitArc {get;internal set;}
 public double SourceTurnIn {get;internal set;} public double SourceApex {get;internal set;} public double SourceExit {get;internal set;}
 public double PeakCurvature {get;internal set;} public double SignedHeadingChange {get;internal set;}
 public double ApproachStart(double length,double distance)=>CornerGeometry.Wrap(TurnInArc-distance,length);
}
// Geometry only. Speed-envelope refreshes do not change identity. Thresholds are algorithm versioned,
// not named track stations. Same-sign lobes split at sustained low curvature; opposite bends stay distinct.
public static class CornerGeometry {
 public const string Version="curvature-lobes-v1";
 public static double Wrap(double d,double length){d%=length;return d<0?d+length:d;}
 public static double Forward(double a,double b,double length)=>Wrap(b-a,length);
 internal static string Hash(string s){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-","").ToLowerInvariant();}
 internal static string R(double v)=>v.ToString("R",CultureInfo.InvariantCulture);
 public static CornerFeature[] Extract(string sourceFingerprint,double[] arc,double[] curvature,double[] sourceStations,double sourceLength) {
  int n=curvature==null?0:curvature.Length;
  if(string.IsNullOrWhiteSpace(sourceFingerprint)||n<16||n>4096||arc==null||arc.Length!=n+1||sourceStations==null||sourceStations.Length!=n||sourceLength<=0||!PolicyBounds.Finite(sourceLength))throw new ArgumentException("Geometry identity/arrays");
  double length=arc[n];if(arc[0]!=0||!PolicyBounds.Finite(length)||length<40)throw new ArgumentException("Geometry length");
  var signature=new StringBuilder(Version+"|"+sourceFingerprint+"|"+R(sourceLength));
  for(int i=0;i<n;i++){if(!PolicyBounds.Finite(arc[i])||!PolicyBounds.Finite(arc[i+1])||arc[i+1]<=arc[i]||!PolicyBounds.Finite(curvature[i])||!PolicyBounds.Finite(sourceStations[i])||sourceStations[i]<0||sourceStations[i]>=sourceLength||i>0&&sourceStations[i]<=sourceStations[i-1])throw new ArgumentException("Nonfinite/unordered geometry");signature.Append('|').Append(R(arc[i])).Append(',').Append(R(curvature[i])).Append(',').Append(R(sourceStations[i]));}
  string geometry=Hash(signature.ToString());var smooth=new double[n];
  // Distance-weighted +/- 8m triangular smoothing suppresses sample polygon chatter.
  for(int i=0;i<n;i++){double sum=0,w=0;for(int offset=-8;offset<=8;offset++){int j=(i+offset+n)%n;double d=Math.Min(Forward(arc[i],arc[j],length),Forward(arc[j],arc[i],length));if(d>8)continue;double weight=(9-d)*(arc[j+1]-arc[j]);sum+=curvature[j]*weight;w+=weight;}smooth[i]=sum/w;}
  const double low=.0015,peak=.0035,minHeading=.12,minLength=12;
  var active=new int[n];for(int i=0;i<n;i++)active[i]=Math.Abs(smooth[i])>=low?Math.Sign(smooth[i]):0;
  // Start at a deterministic boundary, handling a feature which crosses the start/finish seam.
  int start=-1;for(int i=0;i<n;i++)if(active[i]!=active[(i+n-1)%n]){start=i;break;}
  if(start<0)throw new ArgumentException("No identifiable approach boundaries (constant curvature loop)");
  var result=new List<CornerFeature>();int cursor=0;
  while(cursor<n){int first=(start+cursor)%n,sign=active[first];if(sign==0){cursor++;continue;}int count=1;while(cursor+count<n&&active[(first+count)%n]==sign)count++;
   double heading=0,max=0;int apex=first;for(int k=0;k<count;k++){int j=(first+k)%n;heading+=smooth[j]*(arc[j+1]-arc[j]);if(Math.Abs(smooth[j])>max){max=Math.Abs(smooth[j]);apex=j;}}
   int end=(first+count)%n;double span=Forward(arc[first],arc[end],length);
   if(span>=minLength&&max>=peak&&Math.Abs(heading)>=minHeading){if(result.Count>=128)throw new InvalidOperationException("Corner capacity");result.Add(new CornerFeature{Id=Version+":"+geometry.Substring(0,16)+":"+first+":"+apex+":"+end,TurnInArc=arc[first],ApexArc=arc[apex],ExitArc=arc[end],SourceTurnIn=sourceStations[first],SourceApex=sourceStations[apex],SourceExit=sourceStations[end],PeakCurvature=sign*max,SignedHeadingChange=heading});}cursor+=count;
  }
  result.Sort((a,b)=>a.TurnInArc.CompareTo(b.TurnInArc));return result.ToArray();
 }
}
}
