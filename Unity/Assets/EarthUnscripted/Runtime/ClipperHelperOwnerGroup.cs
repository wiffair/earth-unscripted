using System;
using System.Threading;
using Clipper2Lib;

namespace EarthUnscripted.ClipperHelper
{
    public static partial class RuntimeFactory
    {
        static RuntimeOwnerGroup activeOwnerGroup;
        // One area owns the existing factory permit. Its bounded private contexts
        // cannot overlap an ordinary context or another parallel owner group.
        internal static RuntimeOwnerGroup TryBeginOwnerGroup(int maximumContexts=2)
        {
            if(maximumContexts<1||maximumContexts>8)throw new ArgumentOutOfRangeException("maximumContexts");
            if(IsShuttingDown)throw new OperationCanceledException("Helper shutdown requested");
            if(Interlocked.CompareExchange(ref permit,1,0)!=0)return null;
            var group=new RuntimeOwnerGroup(maximumContexts);
            Interlocked.Exchange(ref activeOwnerGroup,group);
            if(IsShuttingDown)
            {
                group.RequestStopOwned(2000);group.Dispose();
                throw new OperationCanceledException("Helper shutdown requested");
            }
            return group;
        }
        internal static void ReleaseOwnerGroup(RuntimeOwnerGroup group)
        {
            if(Interlocked.CompareExchange(ref activeOwnerGroup,null,group)!=group)
                throw new InvalidOperationException("Wrong parallel helper group owner");
            Interlocked.Exchange(ref permit,0);
        }
    }

    internal sealed class RuntimeOwnerGroup : IDisposable
    {
        readonly object gate=new object();
        readonly RuntimeScope[] owners;
        internal RuntimeOwnerGroup(int count){owners=new RuntimeScope[count];}
        int created,peak;bool stopping,disposed;
        internal int PeakContexts {get{lock(gate)return peak;}}
        internal RuntimeScope Create(RuntimeConfig config,PathsD graph,PathsD prefix,out string decline)
        {
            if(RuntimeFactory.IsShuttingDown)throw new OperationCanceledException("Helper shutdown requested");
            if(!RuntimeScope.TryInteger(graph,out var integer,out decline))return null;
            RuntimeScope scope;
            lock(gate)
            {
                if(stopping||disposed||RuntimeFactory.IsShuttingDown)throw new OperationCanceledException("Parallel helper group stopped");
                if(created>=owners.Length)throw new InvalidOperationException("Parallel helper context budget exceeded");
                int slot=Array.FindIndex(owners,value=>value==null);
                scope=new RuntimeScope(config,graph,prefix,this);owners[slot]=scope;created++;
                int active=0;foreach(var owner in owners)if(owner!=null)active++;peak=Math.Max(peak,active);
            }
            scope.Initialize(integer);decline=scope.Failed?scope.Reason:null;return scope;
        }
        internal void Release(RuntimeScope scope)
        {
            lock(gate)
            {
                for(int i=0;i<owners.Length;i++)if(ReferenceEquals(owners[i],scope)){owners[i]=null;return;}
                throw new InvalidOperationException("Unknown parallel helper context");
            }
        }
        internal bool RequestStopOwned(int timeout)
        {
            RuntimeScope[] snapshot;
            lock(gate){stopping=true;snapshot=(RuntimeScope[])owners.Clone();}
            bool stopped=true;
            foreach(var scope in snapshot)if(scope!=null)stopped=scope.RequestStopOwned(timeout)&&stopped;
            return stopped;
        }
        public void Dispose()
        {
            RuntimeScope[] snapshot;
            lock(gate){if(disposed)return;stopping=true;snapshot=(RuntimeScope[])owners.Clone();}
            Exception failure=null;
            foreach(var scope in snapshot)if(scope!=null)try{scope.Dispose();}catch(Exception e){failure=failure??e;}
            // Failed cleanup retains the group/permit for explicit shutdown or
            // Dispose retry. Never admit replacement children behind a failure.
            lock(gate)
            {
                if(Array.Exists(owners,owner=>owner!=null))throw new InvalidOperationException("Parallel helper cleanup unconfirmed",failure);
                disposed=true;RuntimeFactory.ReleaseOwnerGroup(this);
            }
            if(failure!=null)throw failure;
        }
    }
}
