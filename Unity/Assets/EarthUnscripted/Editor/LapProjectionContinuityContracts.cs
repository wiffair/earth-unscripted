using System;
using EarthUnscripted.Core;
// PREPARED, NEVER RUN by DP. Coordinator may compile this in the same verification
// assembly as candidate LapRules.cs. This checks the native token boundary only;
// actual shared geometry/ordinary vehicle integration requires Unity verification.
internal static class LapProjectionContinuityContracts
{
    public static int Run()
    {
        int checks=0;void Check(bool value,string reason){checks++;if(!value)throw new Exception(reason);}
        LapTracker Armed(){var t=new LapTracker(1200);t.Reset(1199);Check(t.Tick(.01f,1,true,20,true)==LapEvent.Started,"normal native start");return t;}
        var ordinary=Armed();Check(ordinary.Tick(.01f,7,true,20,true)==LapEvent.Aborted,"default preserves course-discontinuity rejection");
        var qualified=Armed();Check(qualified.Tick(.01f,7,true,20,true,new LapProjectionContinuity(1,7,.01f))!=LapEvent.Aborted,"matching qualified transition accepted");Check(qualified.Armed&&qualified.Valid&&qualified.NextGate==1,"matching proof retains tracker/gates");
        var wrongFrom=Armed();Check(wrongFrom.Tick(.01f,7,true,20,true,new LapProjectionContinuity(2,7,.01f))==LapEvent.Aborted,"stale previous endpoint rejected");
        var wrongTo=Armed();Check(wrongTo.Tick(.01f,7,true,20,true,new LapProjectionContinuity(1,8,.01f))==LapEvent.Aborted,"different current endpoint rejected");
        var wrongClock=Armed();Check(wrongClock.Tick(.01f,7,true,20,true,new LapProjectionContinuity(1,7,.02f))==LapEvent.Aborted,"different clock step rejected");
        var reverse=Armed();Check(reverse.Tick(.01f,1190,true,20,true,new LapProjectionContinuity(1,1190,.01f))==LapEvent.Aborted,"wrap endpoint does not turn reverse displacement into positive proof");
        // Tokens for raw wrapped endpoints never match the normalized native endpoint.
        var wrapped=Armed();Check(wrapped.Tick(.01f,1207,true,20,true,new LapProjectionContinuity(1,1207,.01f))==LapEvent.Aborted,"unwrapped endpoint token rejected");
        var collision=Armed();collision.Invalidate("Collision");collision.Tick(.01f,7,true,20,true,new LapProjectionContinuity(1,7,.01f));Check(!collision.Valid&&collision.Reason=="Collision","proof cannot restore collision-invalid lap");
        var gate=Armed();Check(gate.Tick(.01f,51,false,20,true,new LapProjectionContinuity(1,51,.01f))==LapEvent.Aborted&&gate.Reason.Contains("Missed checkpoint"),"proof never waives on-track gate requirement");
        var off=Armed();float station=1;for(int n=0;n<26;n++){station+=.1f;off.Tick(.01f,station,false,20,true);}Check(!off.Valid&&off.Reason=="Track limits","original off-track grace remains");
        var recover=Armed();recover.Recover(1);recover.Tick(.01f,7,true,20,true,new LapProjectionContinuity(1,7,.01f));Check(!recover.Valid,"proof cannot erase recovery invalidity");
        var airborne=Armed();airborne.Tick(.01f,1.2f,true,20,false);Check(airborne.Armed&&airborne.Valid,"ordinary airborne observation remains legal");
        return checks;
    }
}
