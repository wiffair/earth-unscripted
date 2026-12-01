using System;
using System.IO;
using System.Linq;
namespace EarthUnscripted
{
    // Explicit interactive mode within the unchanged admitted private-product recipe.
    public static class DeveloperCandidateAdmission
    {
        public const string Flag="-earthUnscriptedDeveloperCandidate",ProofFlag="-earthUnscriptedDeveloperCandidateProof";
        static readonly string[] launchArguments=Environment.GetCommandLineArgs();
        public static bool Requested=>Array.IndexOf(launchArguments,Flag)>=0;
        public static bool ProofRequested=>Array.IndexOf(launchArguments,ProofFlag)>=0;
        public static bool CanSendMotors(bool requested,bool proof,bool beta,bool owns,bool privateRoot)=>requested&&!proof&&beta&&owns&&privateRoot;
        public static bool HardwareOutputAllowed=>CanSendMotors(Requested,ProofRequested,SinglePlayerBeta.Enabled,SinglePlayerBeta.OwnsSession,PrivateBetaProductRoot.Active);
        public static void Validate(string[] args,bool beta,bool privateRequested,bool privateActive)
        {
            args=args??Array.Empty<string>();int count=args.Count(x=>x==Flag),proof=args.Count(x=>x==ProofFlag);
            if(count==0){if(proof!=0)throw new InvalidDataException("Candidate proof requires explicit interactive candidate admission");return;}
            if(count!=1||proof>1||!beta||!privateRequested||!privateActive)throw new InvalidDataException("A single explicitly admitted private beta candidate is required");
            if(args.Count(x=>x=="-earthUnscriptedBetaSmoke")!=1||args.Count(x=>x=="-earthUnscriptedSharedProfile")!=1)throw new InvalidDataException("Candidate retains the existing fresh smoke and private shared-profile admission tokens");
            string[] allowed={Flag,ProofFlag,"-earthUnscriptedPrivateProductRoot","-earthUnscriptedBetaSmoke","-earthUnscriptedSharedProfile","-earthUnscriptedInternationalCache","-earthUnscriptedLightweightTiming","-earthUnscriptedAggregateTiming"};
            foreach(string arg in args)if(arg!=null&&arg.StartsWith("-earthUnscripted",StringComparison.Ordinal)&&!allowed.Contains(arg))throw new InvalidDataException("Interactive candidate cannot combine another QA/benchmark driver: "+arg);
        }
    }
}
