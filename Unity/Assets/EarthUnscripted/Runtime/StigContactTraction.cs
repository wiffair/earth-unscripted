using System;
namespace EarthUnscripted
{
    // An unloaded tyre's speed is not evidence of lost grip at the tyres still
    // supporting the car. Actual drivetrain/differential/tyre physics are untouched.
    public sealed class StigContactTraction
    {
        float leftGrace,rightGrace;
        public float Step(float speed,int contacts,bool leftGrounded,float leftSlip,bool rightGrounded,float rightSlip,float dt)
        {
            foreach(float v in new[]{speed,leftSlip,rightSlip,dt})if(float.IsNaN(v)||float.IsInfinity(v))throw new ArgumentException("Finite contact observation required");
            if(speed<0||leftSlip<0||rightSlip<0||dt<=0||dt>.25f||contacts<0||contacts>4)throw new ArgumentException("Invalid contact observation");
            float raw=(leftSlip+rightSlip)*.5f;
            if(contacts<3){leftGrace=rightGrace=0;return raw;}
            leftGrace=leftGrounded?Math.Max(0,leftGrace-dt):(speed<2?.5f:.08f);
            rightGrace=rightGrounded?Math.Max(0,rightGrace-dt):(speed<2?.5f:.08f);
            if(leftGrace>0&&rightGrace==0)return rightSlip;
            if(rightGrace>0&&leftGrace==0)return leftSlip;
            return raw;
        }
    }
}
