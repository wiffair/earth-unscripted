namespace EarthUnscripted.Core
{
    public static class RaceSetupRules
    {
        public static GarageTransaction Fit(GarageState current,int credits,RaceSetup requested)
        {
            if(current?.Active==null||!ImportedVehicleCatalogue.IsRacing(current.Active.model,current.Active.packVehicleId)||requested==null)return null;
            var next=current.Clone();next.Active.raceSetup=requested.Clone();next.Active.raceSetup.Validate();
            next.Active.raceTyres=new RaceTyreState{compound=next.Active.raceSetup.compound};
            next.Active.physicalState=Formula3Reference.IsModel(next.Active.model)?Formula3Reference.FactoryTyres(next.Active.raceTyres):PhysicalVehicleState.Create(true,next.Active.tyres,next.Active.raceTyres);
            return new GarageTransaction(next,credits,"Race setup saved · fresh tyres fitted · no charge");
        }
    }
}
