using Newtonsoft.Json.Linq;
namespace EarthUnscripted
{
    public struct SilverstoneComparisonCommand
    {
        public float Steer,Throttle,Brake,Handbrake,TargetMps;
        public JObject Diagnostic;
    }
    public interface ISilverstoneComparisonControl
    {
        void BeginLap(GameSession session,RoutePath route,bool learning,int index);
        SilverstoneComparisonCommand Step(GameSession session,RoutePath route,float station,float dt);
        void EndLap(JObject report);
    }

}
