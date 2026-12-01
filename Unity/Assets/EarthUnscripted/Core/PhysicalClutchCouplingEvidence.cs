using System;
namespace EarthUnscripted.Core
{
    // Verification-only observation. Nothing here feeds an actuator, force or state.
    // Fixed storage for maximum100substeps at permitted dt<=.1. Disabled normally.
    public sealed class PhysicalClutchCouplingEvidence
    {
        public const string Recipe="actual-coulomb-coupling-substeps-v1";
        public bool Enabled;public int Count;
        public readonly double[] h=new double[100];
        public readonly double[] ratio=new double[100];
        public readonly double[] engagement=new double[100];
        public readonly double[] shifting=new double[100];
        public readonly double[] limiter=new double[100];
        public readonly double[] engineBefore=new double[100];
        public readonly double[] shaftBefore=new double[100];
        public readonly double[] inverseInertia=new double[100];
        public readonly double[] availableCapacityNm=new double[100];
        public readonly double[] appliedImpulseNs=new double[100];
        public readonly double[] engineAfter=new double[100];
        public readonly double[] shaftAfter=new double[100];
        public readonly double[] heatJ=new double[100];
        public void Clear(){Count=0;}
        public void Record(double h0,double r,double e,bool s,bool l,double eb,double sb,double inv,double cap,double j,double ea,double sa,double heat)
        {
            int i=Count++;
            h[i]=h0;
            ratio[i]=r;
            engagement[i]=e;
            shifting[i]=s?1:0;
            limiter[i]=l?1:0;
            engineBefore[i]=eb;
            shaftBefore[i]=sb;
            inverseInertia[i]=inv;
            availableCapacityNm[i]=cap;
            appliedImpulseNs[i]=j;
            engineAfter[i]=ea;
            shaftAfter[i]=sa;
            heatJ[i]=heat;
        }
    }
}
