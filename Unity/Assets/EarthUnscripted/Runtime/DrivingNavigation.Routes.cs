using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace EarthUnscripted
{
    sealed partial class DrivingNavigation
    {
        GUIStyle waypointButton, routeLibraryButton;
        /// <summary>Restore an accepted route without moving the car.</summary>
        internal void RestoreRoute(NavigationRoute route, Vector3[] vias = null)
        {
            aiRoadPlan = null;
            directDestination = null;
            Current = route;
            destination = route.points[route.points.Length - 1];
            activeWaypoints = vias ?? Array.Empty<Vector3>();
            reachedWaypoint = 0;
            preview = route;
            retryAt = Time.realtimeSinceStartupAsDouble + 5;
        }

        internal Vector3[] RemainingWaypoints => activeWaypoints.Skip(reachedWaypoint).ToArray();

        void ReplanWaypoints(GameSession session)
        {
            if (chosen.HasValue) Request(session, chosen.Value, false);
            else
            {
                preview = null;
                status = "Choose the final destination.";
            }
        }

        /// <summary>
        /// Fixed reference-pixel editor beside the map. Stable control identities
        /// and a bounded list keep all 32 supported waypoints reachable without
        /// displacing the route actions. Coordinates are local to this panel.
        /// </summary>
        void DrawRouteEditor(GameSession session, Rect bounds)
        {
            if (waypointButton == null)
            {
                waypointButton = new GUIStyle(button) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 2, 2) };
                routeLibraryButton = new GUIStyle(button) { fontSize = 15, wordWrap = true, padding = new RectOffset(8, 8, 3, 3) };
            }
            InterfaceTheme.Card(bounds);
            GUI.BeginGroup(bounds);
            try
            {
                float width = bounds.width - 20;
                GUI.Label(new Rect(10, 8, width, 28), "ROUTE & WAYPOINTS", small);
                if (directSelection)
                {
                    GUI.Label(new Rect(10, 50, width, 150),
                        "Direct bearing points to your chosen location without inventing a road route. It does not enable off-road auto-drive.", small);
                    return;
                }
                if (ControllerMenuGUI.Button(new Rect(10, 44, width, 36),
                    routesPanel ? "BACK TO WAYPOINTS" : "CHOOSE EXISTING ROUTE", button, "route-library"))
                {
                    routesPanel = !routesPanel;
                    waypointScroll = Vector2.zero;
                    if (routesPanel) savedRoutes = SavedDriveRoutes.List();
                }
                if (routesPanel)
                {
                    DrawRouteLibrary(session, new Rect(10, 92, width, bounds.height - 104));
                    return;
                }
                GUI.Label(new Rect(10, 88, width, 48),
                    "Select a point on the map. Add stops in order, then choose your final destination.", small);
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && chosen.HasValue && waypoints.Count < 32;
                if (ControllerMenuGUI.Button(new Rect(10, 142, width, 36), "ADD SELECTED WAYPOINT", button))
                {
                    waypoints.Add(chosen.Value);
                    chosen = null;
                    preview = null;
                    revision++;
                    requestPending = false;
                    status = "Waypoint added. Choose the next waypoint or destination.";
                }
                GUI.enabled = enabled;
                waypointScroll = ControllerMenuGUI.BeginScrollView(new Rect(10, 190, width, 200), waypointScroll,
                    new Rect(0, 0, width - 20, Mathf.Max(200, waypoints.Count * 42)));
                for (int index = 0; index < waypoints.Count; index++)
                {
                    float y = index * 42;
                    GUI.Label(new Rect(0, y + 4, 112, 32), (index + 1) + " · Waypoint", small);
                    GUI.enabled = enabled && index > 0;
                    if (ControllerMenuGUI.Button(new Rect(116, y, 36, 34), "↑", waypointButton, "waypoint-up-" + index))
                    {
                        (waypoints[index - 1], waypoints[index]) = (waypoints[index], waypoints[index - 1]);
                        ReplanWaypoints(session);
                    }
                    GUI.enabled = enabled && index + 1 < waypoints.Count;
                    if (ControllerMenuGUI.Button(new Rect(157, y, 36, 34), "↓", waypointButton, "waypoint-down-" + index))
                    {
                        (waypoints[index + 1], waypoints[index]) = (waypoints[index], waypoints[index + 1]);
                        ReplanWaypoints(session);
                    }
                    GUI.enabled = enabled;
                    if (ControllerMenuGUI.Button(new Rect(198, y, 36, 34), "×", waypointButton, "waypoint-remove-" + index))
                    {
                        waypoints.RemoveAt(index);
                        ReplanWaypoints(session);
                        index--;
                    }
                }
                ControllerMenuGUI.EndScrollView();
                if (ControllerMenuGUI.Button(new Rect(10, 402, width, 34), "NEW ROUTE", button))
                {
                    waypoints.Clear();
                    chosen = null;
                    preview = null;
                    revision++;
                    requestPending = false;
                    status = "Choose your first waypoint or destination.";
                }
                GUI.Label(new Rect(10, 446, width, 25), "Route name", small);
                routeName = ControllerMenuGUI.TextField(new Rect(10, 474, width, 34), routeName, 100);
                bool saveSupported = AutomaticWorldHost.Eligible(session.World.Route.Region);
                GUI.enabled = enabled && preview != null && !requestPending && planning == null &&
                    !string.IsNullOrWhiteSpace(routeName) && saveSupported;
                if (ControllerMenuGUI.Button(new Rect(10, 520, width, 38), "SAVE ROUTE", button)) SavePlannedRoute(session);
                GUI.enabled = enabled;
                if (!saveSupported)
                    GUI.Label(new Rect(10, 564, width, 36), "Save routes in a downloaded road area.", small);
            }
            finally { GUI.EndGroup(); }
        }

        void SavePlannedRoute(GameSession session)
        {
            try
            {
                var stops = new List<Vector3> { preview.points[0] };
                stops.AddRange(waypoints);
                stops.Add(preview.points[preview.points.Length - 1]);
                SavedDriveRoutes.Save(routeName, session.World.Route.Region, preview, stops.ToArray());
                status = "Saved " + routeName + ". Available in existing routes and long AI drives.";
            }
            catch (Exception error) { status = error.Message; }
        }

        void DrawRouteLibrary(GameSession session, Rect viewport)
        {
            string[] recorded = { "Magor → Bristol", "M32 J2 → Monmouth", "Magor → Bristol → Monmouth" };
            var saved = savedRoutes ?? Array.Empty<SavedDriveRoute>();
            float width = viewport.width - 20;
            waypointScroll = ControllerMenuGUI.BeginScrollView(viewport, waypointScroll,
                new Rect(0, 0, width, 88 + (recorded.Length + saved.Length) * 46));
            GUI.Label(new Rect(0, 0, width, 26), "Recorded routes", small);
            float y = 32;
            for (int index = 0; index < recorded.Length; index++, y += 46)
                if (ControllerMenuGUI.Button(new Rect(0, y, width, 40), recorded[index], routeLibraryButton, "recorded-route-" + index))
                    SelectRecordedRoute(session, index, recorded[index]);
            GUI.Label(new Rect(0, y + 4, width, 26), "Saved routes", small);
            y += 36;
            for (int index = 0; index < saved.Length; index++, y += 46)
            {
                var route = saved[index];
                if (!ControllerMenuGUI.Button(new Rect(0, y, width, 40), route.name, routeLibraryButton, "saved-route-" + route.id)) continue;
                var stops = route.InRegion(route.waypoints, session.World.Route.Region);
                var path = route.InRegion(route.points, session.World.Route.Region);
                waypoints.Clear();
                waypoints.Add(path[0]);
                if (stops.Length > 2) waypoints.AddRange(stops.Skip(1).Take(stops.Length - 2));
                chosen = path[path.Length - 1];
                Request(session, chosen.Value, false);
                routeName = route.name;
                routesPanel = false;
            }
            ControllerMenuGUI.EndScrollView();
        }

        void SelectRecordedRoute(GameSession session, int index, string name)
        {
            var request = new DeveloperRoadRequest { route = index };
            var specification = DeveloperRoadSession.ReadSpec(request);
            var seed = GeoRegion.FromCachedSource(DeveloperRoadSession.ReadSource(request, false));
            var origin = new SavedDriveRoute { latitude = seed.latitude, longitude = seed.longitude };
            var points = origin.InRegion(specification.points, session.World.Route.Region);
            waypoints.Clear();
            waypoints.Add(points[0]);
            if (index == 2 && points.Length > 268) waypoints.Add(points[268]);
            chosen = points[points.Length - 1];
            if ((session.Car.Body.position - points[0]).sqrMagnitude < 100 * 100)
            {
                preview = new NavigationRoute(points, false);
                revision++;
                requestPending = false;
                FitRoute(preview);
                status = "Recorded route selected.";
            }
            else Request(session, chosen.Value, false);
            routeName = name;
            routesPanel = false;
        }
    }
}
