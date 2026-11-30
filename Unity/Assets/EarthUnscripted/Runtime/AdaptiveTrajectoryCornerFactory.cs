using System;
namespace EarthUnscripted.Exploration {
public static class TrajectoryCornerFactory {
 // Actual trajectory arrays, not briefing equal-distance sectors. Caller supplies source route fingerprint.
 public static CornerFeature[] Extract(RacingTrajectoryV2 trajectory,string routeFingerprint,double sourceLength) {
  if(trajectory==null)throw new ArgumentNullException(nameof(trajectory));
  return CornerGeometry.Extract(routeFingerprint,Array.ConvertAll(trajectory.Arc,x=>(double)x),Array.ConvertAll(trajectory.Curvature,x=>(double)x),Array.ConvertAll(trajectory.SourceStations,x=>(double)x),sourceLength);
 }
}
}
