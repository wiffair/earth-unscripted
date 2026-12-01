namespace EarthUnscripted
{
    public sealed partial class GameSession
    {
        internal bool AutodrivePresentationPending=>PreparingDrivePresentation;
     internal bool? AutodriveNavigationHeightKnown(NavigationRoute route)=>route?.HeightKnown;
 internal bool AutodriveHasArrived(NavigationRoute route)=>DrivingNavigation.HasArrived(route,Car.Body.position,Car.RoadSupportHeight);
}
}
