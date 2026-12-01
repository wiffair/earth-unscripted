using System;

namespace EarthUnscripted
{
    /// <summary>
    /// Session-local main-thread camera handoff state. A boot generation is an
    /// opaque lifetime, not a frame delay. Only a render callback for the currently
    /// observed actual drive camera may retire the clearing camera.
    /// </summary>
    internal sealed class BootCameraHandoffState
    {
        internal int Generation { get; private set; }
        internal bool Waiting { get; private set; }
        internal bool DriveObserved { get; private set; }
        internal bool RenderConfirmed { get; private set; }
        internal bool Disposed { get; private set; }

        internal void Begin(int generation)
        {
            if (Disposed) throw new ObjectDisposedException(nameof(BootCameraHandoffState));
            if (generation < Generation)
                throw new ArgumentOutOfRangeException(nameof(generation), "Stale boot generation");
            Generation = generation;
            Waiting = true;
            DriveObserved = false;
            RenderConfirmed = false;
        }

        internal bool ObserveCurrentDrive(int generation)
        {
            if (Disposed || !Waiting || generation != Generation) return false;
            DriveObserved = true;
            return true;
        }

        internal bool ConfirmCurrentRender(int generation)
        {
            if (Disposed || !Waiting || !DriveObserved || generation != Generation) return false;
            Waiting = false;
            RenderConfirmed = true;
            return true;
        }

        internal void Dispose()
        {
            Disposed = true;
            Waiting = false;
            DriveObserved = false;
        }
    }
    // Pure CPU submission observation; neither GPU completion nor presentation proof.
    internal sealed class DrivePresentationState
    {
        internal int Generation { get; private set; }
        internal object Camera { get; private set; }
        internal int Submissions { get; private set; }
        internal int LastFrame { get; private set; } = -1;
        internal double Began { get; private set; }
        internal double FirstSubmission { get; private set; }
        internal double SecondSubmission { get; private set; }
        internal double Completed { get; private set; }
        internal bool Waiting { get; private set; }
        internal bool Ready { get; private set; }
        internal bool Disposed { get; private set; }
        internal string Issue { get; private set; } = "";
        internal void Begin(int generation, double now)
        {
            if (Disposed || generation < Generation) return;
            Generation=generation;Camera=null;Submissions=0;LastFrame=-1;
            Began=now;FirstSubmission=SecondSubmission=Completed=0;
            Waiting=true;Ready=false;Issue="";
        }
        internal void Observe(int generation,object camera)
        {
            if(Disposed||!Waiting||generation!=Generation||ReferenceEquals(camera,Camera))return;
            Camera=camera;Submissions=0;LastFrame=-1;FirstSubmission=SecondSubmission=0;
        }
        internal void Render(int generation,object camera,int frame,double now)
        {
            if(Disposed||!Waiting||generation!=Generation||camera==null||!ReferenceEquals(camera,Camera)||frame<=LastFrame)return;
            LastFrame=frame;Submissions++;
            if(Submissions==1)FirstSubmission=now;
            if(Submissions==2)SecondSubmission=now;
        }
        internal void Advance(int generation,int frame,double now)
        {
            if(Disposed||!Waiting||generation!=Generation)return;
            if(now-Began>=5){Waiting=false;Issue="Actual current View did not submit two distinct render frames plus later Update within five seconds.";return;}
            if(Submissions>=2&&frame>LastFrame){Waiting=false;Ready=true;Completed=now;return;}
        }
        internal void Bypass(int generation,double now,string reason)
        {
            if(Disposed||generation!=Generation)return;
            Waiting=false;Ready=true;Completed=now;Issue=reason;
        }
        internal void Suspend(){Waiting=false;Ready=false;Camera=null;Submissions=0;LastFrame=-1;Issue="Driving view observation paused.";}
        internal void Dispose(){Suspend();Disposed=true;}
    }

}
