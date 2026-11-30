using System;

namespace EarthUnscripted
{
    // Accounted retained-memo capacity only. This is not an OS/RSS allocator.
    // One admitted memo lease preserves the current serial-heavy-work design.
    // No helper permit, worker executor or scene-publication count is changed.
    public static class PavingMemoBudgetBroker
    {
        static readonly object Gate=new object();
        static PavingResourceDecision decision=new PavingResourceDecision(128L*1024*1024,128L*1024*1024,false,false,1,"compatibility-fixed128","monitor-not-installed",0);
        static MemoBudgetLease active;
        static long reserved;
        public static void Publish(PavingResourceDecision value)
        {
            if(value==null||value.MemoBytes<32L*1024*1024||value.MemoBytes>1024L*1024*1024||value.TotalMemoBytes<value.MemoBytes||value.TotalMemoBytes>2048L*1024*1024)
                throw new ArgumentException("Bounded immutable memo decision required");
            lock(Gate)decision=value;
        }
        public static MemoBudgetLease TryAcquire()
        {
            lock(Gate)
            {
                if(active!=null||decision.BlockNewMemoAdmissions)return null;
                long capacity=Math.Min(decision.MemoBytes,decision.TotalMemoBytes-reserved);
                if(capacity<32L*1024*1024)return null;
                active=new MemoBudgetLease(capacity,decision.SettingsIdentity,decision.Generation);reserved+=capacity;return active;
            }
        }
        internal static long AdmissionLimit(MemoBudgetLease lease)
        {
            lock(Gate)
            {
                if(lease==null||lease.Released||!ReferenceEquals(active,lease)||decision.BlockNewMemoAdmissions)return 0;
                // Growth can help a long-running operation once valid healthy
                // observations justify it. It reserves capacity, not actual RAM.
                if(decision.MemoBytes>lease.GrantedBytes)
                {
                    long extra=Math.Min(decision.MemoBytes-lease.GrantedBytes,Math.Max(0,decision.TotalMemoBytes-reserved));
                    lease.GrantedBytes+=extra;reserved+=extra;
                }
                // Pressure never frees active contexts behind a producer. If
                // retained bytes already exceed a lower target, new retention
                // simply stops until the operation ends and owns its disposal.
                return Math.Min(lease.GrantedBytes,decision.MemoBytes);
            }
        }
        internal static void Release(MemoBudgetLease lease)
        {
            lock(Gate)
            {
                if(lease.Released)return;
                if(!ReferenceEquals(active,lease))throw new InvalidOperationException("Wrong memo lease owner");
                reserved-=lease.GrantedBytes;lease.Released=true;active=null;
                if(reserved!=0)throw new InvalidOperationException("Memo capacity ownership accounting mismatch");
            }
        }
        internal static long Granted(MemoBudgetLease lease){lock(Gate)return lease.GrantedBytes;}
        public static long ReservedAccountedCapacityBytes{get{lock(Gate)return reserved;}}
        public static bool HasActiveLease{get{lock(Gate)return active!=null;}}
        public static PavingResourceDecision Current{get{lock(Gate)return decision;}}
        public static void ResetCompatibility()
        {
            lock(Gate)decision=new PavingResourceDecision(128L*1024*1024,128L*1024*1024,false,false,1,"compatibility-fixed128","monitor-removed",0);
            // An existing lease still owns its original capacity until Dispose.
        }
    }
    public sealed class MemoBudgetLease:IDisposable
    {
        internal long GrantedBytes;internal bool Released;
        public readonly string InitialSettingsIdentity;public readonly long InitialDecisionGeneration;
        internal MemoBudgetLease(long bytes,string settings,long generation){GrantedBytes=bytes;InitialSettingsIdentity=settings;InitialDecisionGeneration=generation;}
        public long AdmissionLimitBytes=>PavingMemoBudgetBroker.AdmissionLimit(this);
        public long GrantedCapacityBytes=>PavingMemoBudgetBroker.Granted(this);
        public void Dispose()=>PavingMemoBudgetBroker.Release(this);
    }
}
