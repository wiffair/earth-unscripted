namespace EarthUnscripted
{
    public sealed partial class DriverInput
    {
        // Runtime control ownership only. Saved human transmission/wheel settings stay unchanged.
        internal bool AutodriveControlOwned {get;set;}
    }
}
