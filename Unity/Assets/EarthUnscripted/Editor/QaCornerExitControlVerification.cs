using System;
namespace EarthUnscripted.Editor
{
    // Pure source test; may run in an ordinary .NET process, without Unity/native.
    public static class QaCornerExitControlVerification
    {
        static void Require(bool condition,string reason){if(!condition)throw new Exception(reason);}
        static QaCornerExitControl.Sample Straight(float speed=0)=>new QaCornerExitControl.Sample{
            PreviewTarget=53.6448f,Speed=speed,LateralAcceleration=3.5f,DeltaSeconds=.02f,MaximumThrottle=1};
        static void Replay(string phase,float[][] rows)
        {
            var control=new QaCornerExitControl();int inhibited=0,held=0;
            foreach(var r in rows)
            {
                var sample=Straight(r[1]);sample.PreviewTarget=r[0];sample.HeadingError=r[2];sample.YawRate=r[3];
                sample.RouteCurvature=r[4];sample.SteeringCurvature=r[5];sample.RearSlip=r[6];sample.Sideslip=r[7];
                // Neutral lane error deliberately isolates measured yaw/traction;
                // native projected-lane error was not exported by the old driver.
                QaCornerExitControl.Command command=default;
                for(int tick=0;tick<25;tick++)command=control.Step(sample);
                if(Math.Abs(r[2])>.44f||r[6]>=.35f){Require(command.Throttle==0,phase+" powered unresolved exit");inhibited++;}
                if(r[0]>15&&r[1]>5&&command.Target<10)held++;
            }
            Require(inhibited>=4&&held>=4,phase+" did not retain corner cap through recorded release");
        }
        public static void Run()
        {
            var control=new QaCornerExitControl();var s=Straight();var c=control.Step(s);
            Require(Math.Abs(c.Target-53.6448f)<.0001f,"120 mph straight target changed");
            for(int i=0;i<100;i++)c=control.Step(s);
            Require(c.Throttle==1&&c.Brake==0,"Straight cannot reach full throttle");
            foreach(float direction in new[]{-1f,1f})
            {
                control=new QaCornerExitControl();s=Straight(5.2f);s.PreviewTarget=5.2f;s.RouteCurvature=direction*.12f;
                s.SteeringCurvature=direction*.12f;s.YawRate=direction*.55f;c=control.Step(s);
                s.PreviewTarget=27.29f;s.RouteCurvature=0;s.HeadingError=direction*.786f;
                c=control.Step(s);Require(c.Target<5.5f&&c.Throttle==0,"Mirrored exit prematurely released");
                s.HeadingError=0;s.RearSlip=.99f;s.YawRate=direction*.77f;s.SteeringCurvature=-direction*.06f;
                c=control.Step(s);Require(c.Throttle==0&&c.Target<5.5f,"Opposite countersteer under power");
                // Cross-track excursion alone must continue to inhibit release.
                s.YawRate=0;s.SteeringCurvature=0;s.RearSlip=0;s.LateralError=3;
                c=control.Step(s);Require(c.Throttle==0&&c.Target<5.5f,"Lane departure released power");
                s=Straight(5.2f);
                for(int i=0;i<2000;i++)c=control.Step(s);
                Require(c.Target==s.PreviewTarget&&c.Throttle==1,"Corner cap remained after stable alignment");
                // Constant-radius high-speed curve, both directions: expected
                // yaw is not an exit fault; available lateral grip sets target.
                control=new QaCornerExitControl();s=Straight(40);s.RouteCurvature=direction*.002f;
                s.SteeringCurvature=s.RouteCurvature;s.YawRate=40*s.RouteCurvature;
                c=control.Step(s);Require(c.StabilityBudget>.99f&&c.Target>41&&c.Target<42,"Stable fast curve rejected");
                // An S bend changes expected yaw immediately, without a stale
                // turn-direction latch; an actually stable opposite arc releases.
                s.RouteCurvature=-s.RouteCurvature;s.SteeringCurvature=s.RouteCurvature;s.YawRate=40*s.RouteCurvature;
                c=control.Step(s);Require(c.StabilityBudget>.99f,"Stable opposite curve rejected");
            }
            control=new QaCornerExitControl();s=Straight(5);s.RouteCurvature=.02f;s.SteeringCurvature=.02f;
            s.YawRate=.1f;s.LateralAcceleration=.35f;c=control.Step(s);
            Require(c.Target<4.19f,"Low grip capability was raised to a dry-road floor");
            control=new QaCornerExitControl();s=Straight(5);s.PreviewTarget=0;c=control.Step(s);
            Require(c.Target==0&&c.Throttle==0&&c.Brake==.4f,"Readiness/traffic stop bypassed");
            s=Straight();for(int i=0;i<100;i++)c=control.Step(s);
            Require(c.Target==s.PreviewTarget&&c.Throttle==1,"Stop latched corner cap");
            control=new QaCornerExitControl();s=Straight();s.HeadingError=1;
            for(int i=0;i<100;i++)c=control.Step(s);
            Require(c.Throttle>0&&c.Throttle<=.12f,"Low speed alignment cannot crawl");
            // No fixed-timestep assumption: raising throttle is bounded even
            // after an unusually long render interval; lifting is immediate.
            control=new QaCornerExitControl();s=Straight();s.DeltaSeconds=2;c=control.Step(s);
            Require(c.Throttle<=.0651f,"Long frame bypassed pedal squeeze");
            s.Speed=8;s.RearSlip=1;c=control.Step(s);Require(c.Throttle==0,"Traction lift delayed");
            Replay("cold",new float[][]{
                new float[]{7.1816564f,7.3832085f,-0.049947527f,0.10460767f,0.00026349751f,0.016958362f,0.0f,0.0080505848f}, // station 7773.77637
                new float[]{5.407284f,5.8970041f,-0.065130022f,0.1151012f,0.037229712f,0.024412299f,0.0f,0.0095870325f}, // station 7777.27
                new float[]{4.9936614f,5.3615975f,0.019387773f,0.12974192f,0.049269613f,0.026819326f,0.0f,0.018634827f}, // station 7779.87354
                new float[]{5.1155577f,5.267572f,0.058828778f,0.14341453f,0.035283953f,0.02992269f,0.0f,0.020961519f}, // station 7782.474
                new float[]{5.20058f,5.262118f,0.054495986f,0.19426742f,0.026698569f,0.051057509f,0.0f,0.028387035f}, // station 7785.0835
                new float[]{4.990162f,5.0849693f,-0.016950002f,0.34394172f,0.030299958f,0.080136043f,0.0f,0.057394836f}, // station 7787.70361
                new float[]{5.1089215f,5.1587491f,-0.13593097f,0.48068482f,0.028408659f,0.11001068f,0.0f,0.075011896f}, // station 7790.24
                new float[]{5.1906815f,5.2001081f,-0.34392485f,0.5488827f,0.077697917f,0.12133588f,0.0f,0.083165213f}, // station 7792.64941
                new float[]{16.232925f,5.4746947f,0.78612931f,0.57386637f,0.23837741f,0.11924163f,0.1399999f,0.077472034f}, // station 7797.80566
                new float[]{27.287136f,7.7385492f,0.61305129f,0.6627775f,0.032725249f,0.089172272f,0.37497026f,0.027604239f}, // station 7800.41748
                new float[]{27.076118f,9.5643358f,0.27465734f,0.70209354f,0.0025021909f,0.057691041f,0.9922525f,-0.031908934f}, // station 7804.39258
                new float[]{26.448145f,10.9657f,0.025826932f,0.5527815f,0.0012411048f,0.024605354f,1.2922523f,-0.068269256f}, // station 7809.53271
                new float[]{25.34472f,11.879695f,-0.32959923f,0.7755891f,1.1306315e-13f,-0.025042072f,0.7294284f,-0.26385027f}, // station 7815.35059
                new float[]{24.815258f,12.745514f,-0.73388936f,0.7794574f,-0.0019323582f,-0.077991469f,0.31105363f,-0.42835132f}, // station 7821.403
                new float[]{24.520224f,13.23541f,-0.98341952f,0.19098139f,-0.00053068924f,-0.1155308f,0.46271807f,-0.35678101f}, // station 7827.16455
                new float[]{23.23635f,14.136183f,-0.73495872f,-1.1189205f,0.00043888224f,-0.099939466f,0.5599996f,-0.016821569f}, // station 7832.35742
            });
            Replay("warm",new float[][]{
                new float[]{7.0948954f,7.383806f,-0.018937184f,0.05163722f,-0.00045823877f,0.01031844f,0.0f,0.0042959074f}, // station 7770.86963
                new float[]{7.2009315f,7.2704621f,-0.065471221f,0.11765975f,0.01042333f,0.019683727f,0.0f,0.0096231635f}, // station 7774.757
                new float[]{4.9828043f,5.3956239f,-0.035404045f,0.11296958f,0.046634456f,0.025175184f,0.0f,0.014498446f}, // station 7778.114
                new float[]{5.0127974f,5.3032828f,0.055483172f,0.1385786f,0.046778744f,0.029419884f,0.0f,0.020309259f}, // station 7780.71826
                new float[]{5.144173f,5.2076815f,0.068102854f,0.14106174f,0.027432009f,0.029371054f,0.0f,0.020704815f}, // station 7783.34033
                new float[]{5.04382f,5.1830021f,0.034297569f,0.243093f,0.024426501f,0.058412827f,0.0f,0.037098189f}, // station 7785.946
                new float[]{5.0069795f,5.0899202f,-0.058592619f,0.39323682f,0.031173617f,0.092606765f,0.079999946f,0.064234946f}, // station 7788.50146
                new float[]{5.133522f,5.1490074f,-0.19938921f,0.508594f,0.021498071f,0.11630928f,0.0f,0.07966968f}, // station 7791.03955
                new float[]{5.1755404f,5.176984f,-0.44704913f,0.5512746f,0.14185841f,0.1224185f,0.0f,0.084163973f}, // station 7793.451
                new float[]{27.290901f,6.3711353f,0.80498918f,0.5705405f,0.18052752f,0.099571821f,0.14791691f,0.053287017f}, // station 7798.55664
                new float[]{27.442564f,8.4372767f,0.4974034f,0.69625247f,0.0042301608f,0.076451406f,0.44217923f,0.008858779f}, // station 7801.62939
                new float[]{26.403486f,10.17801f,0.14878463f,0.6120619f,0.0027284732f,0.042502214f,0.92595553f,-0.067816142f}, // station 7806.19727
                new float[]{26.362413f,11.273249f,-0.099384558f,0.68898874f,-3.4612835e-14f,0.0086992328f,1.3000002f,-0.13775647f}, // station 7811.62549
                new float[]{25.499626f,12.148789f,-0.49117135f,0.868565f,-3.4612835e-14f,-0.0451636f,0.82000065f,-0.36123991f}, // station 7817.603
                new float[]{24.310793f,12.778632f,-0.86172658f,0.4482768f,-0.0026783543f,-0.10066777f,0.23427205f,-0.41126291f}, // station 7823.81641
                new float[]{23.817184f,13.605941f,-0.90517431f,-0.55320853f,0.00016156063f,-0.10650329f,0.08233841f,-0.19948084f}, // station 7829.226
            });
#if UNITY_EDITOR
            UnityEngine.Debug.Log("QA_CORNER_EXIT_CONTROL_PASS pure policy, cold/warm replay, straight, mirrored exit, lane error, slip, opposite turns and steady curves; no native acceptance implied");
#else
            Console.WriteLine("QA_CORNER_EXIT_CONTROL_PASS pure policy, cold/warm replay, straight, mirrored exit, lane error, slip, opposite turns and steady curves; no native acceptance implied");
#endif
        }
    }
}
