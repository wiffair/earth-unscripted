using UnityEngine;
using EarthUnscripted.Core;

namespace EarthUnscripted
{
    public sealed partial class DrivingUI
    {
        GUIStyle homeTile, homeLink, homePrimary, metric, metricCaption, hudRoad, speedDigits, speedGear;
        void PresentationStyles()
        {
            if (homeLink != null) return;
            homeLink = new GUIStyle(button) { fontSize = 17, padding = new RectOffset(22, 15, 7, 7) };
            homeTile = new GUIStyle(homeLink) { fontSize = 23, alignment = TextAnchor.UpperLeft, padding = new RectOffset(22,22,24,0) };
            homePrimary = new GUIStyle(homeLink) { fontSize = 19, fontStyle = FontStyle.Bold };
            homePrimary.normal.background = InterfaceTheme.PrimaryTexture;
            homePrimary.normal.textColor = InterfaceTheme.Navy;
            metric = new GUIStyle(heading) { fontSize = 25, wordWrap = true };
            metricCaption = new GUIStyle(small) { fontSize = 12 };
            metricCaption.normal.textColor = InterfaceTheme.Gold;
            hudRoad = new GUIStyle(body) { fontSize = 16, fontStyle = FontStyle.Bold, wordWrap = false, clipping = TextClipping.Clip };
            speedGear=new GUIStyle(small){alignment=TextAnchor.UpperRight,wordWrap=false,clipping=TextClipping.Clip};
            speedDigits = new GUIStyle(big) { fontSize = 68, alignment = TextAnchor.MiddleRight, wordWrap=false, clipping=TextClipping.Clip, padding=new RectOffset(), margin=new RectOffset() };
        }
        void DrawHome()
        {
            PresentationStyles();
            BrandScreen.Background(BrandScreen.Canvas, .06f);
            InterfaceTheme.Card(new Rect(35, 35, 1370, 825), .96f);
            Text(65, 58, 800, 25, "EARTH UNSCRIPTED  /  YOUR JOURNEY", metricCaption);
            Text(65, 104, 900, 62, "Where will you go next?", title);
            Text(65, 180, 950, 38, Session.World.Route.Region?.PlaceNameAt(Session.Car.Body.position) ?? "Free driving", body);
            if (ControllerMenuGUI.Button(new Rect(1000, 104, 330, 58), Session.Started ? "RESUME DRIVE" : "START FREE DRIVE", homePrimary)) Session.ResumeDrive();
            string[] titles = { "Drive", "Explore", "Garage", "Racing", "Settings", "Help" };
            string[] descriptions = {
                "Car controls, repair, recovery and career saves",
                "Find places, plan routes, maps and weather",
                "Your cars, upgrades, paint and car library",
                "Circuits, time trials and challenges",
                "Display, audio, controllers and world options",
                "Controls guide, reports and credits"
            };
            int[] pages = { 49, 18, 17, 20, 21, 24 };
            for (int index = 0; index < pages.Length; index++)
            {
                float x = 65 + index % 3 * 430, y = 275 + index / 3 * 190;
                var bounds = new Rect(x, y, 405, 165);
                if (ControllerMenuGUI.Button(bounds, titles[index], homeTile, "home-section-" + pages[index])) OpenPage(pages[index]);
                Text(x + 22, y + 82, 355, 62, descriptions[index], body);
            }
            Text(65, 700, 1250, 50, ImportedVehicleCatalogue.DisplayName(Session.Profile.garage.Active) + "  ·  " + Session.Economy.Credits.ToString("N0") + " credits  ·  " + Session.Profile.garage.cars.Count + " owned vehicles", body);
            Text(65, 785, 650, 35, GameGraphics.Name + " graphics  ·  " + Application.version + "  ·  Local career", small);
            if (Session.Profile.developerMenuEnabled && ControllerMenuGUI.Button(new Rect(735, 780, 290, 44), "DEVELOPER TOOLS", homeLink)) DeveloperToolsLauncher.Open(Session);
            if (ControllerMenuGUI.Button(new Rect(1050, 780, 280, 44), "SAVE & QUIT", homeLink)) { if(Session.TrySave())Application.Quit();else Session.Notify("Could not save your career. The game remains open."); }
        }
        void HomeCard(Rect bounds, string label, string value, string detail)
        {
            InterfaceTheme.Card(bounds, .95f);
            Text(bounds.x + 22, bounds.y + 20, bounds.width - 44, 24, label, metricCaption);
            Text(bounds.x + 22, bounds.y + 53, bounds.width - 44, 65, value, metric);
            Text(bounds.x + 22, bounds.y + 124, bounds.width - 44, 32, detail, small);
        }
        void DrawMenuHeader()
        {
            PresentationStyles();
            // Live preview cameras stay visible beneath a restrained dim layer.
            Panel(BrandScreen.Canvas, new Color(.015f, .028f, .042f, .58f));
            InterfaceTheme.Card(new Rect(35, 30, 1370, 185), .98f);
            Text(65, 45, 900, 28, "EARTH UNSCRIPTED  /  PAUSED", metricCaption);
            Text(1080, 45, 250, 28, Application.version, small);
            bool navigationEnabled = GUI.enabled;
            if (tab == 44 && (candidateAction != null || resetBindingsPending)) GUI.enabled = false;
            DrawSectionNavigation();
            GUI.enabled = navigationEnabled;
            Text(65, 155, 1250, 35, MenuPageCatalogue.Breadcrumb(tab), body);
            if(!string.IsNullOrEmpty(menuSaveNotice))Text(65,193,1250,22,menuSaveNotice,small);
        }
        void DrawSpeedInstrument()
        {
            PresentationStyles(); var car = Session.Car;
            DrivingSpeedInstrument.Draw(new Rect(1202,636,208,157),car.AbsoluteSpeed,car.Reverse,car.Damage,car.PhysicalModelActive,car.PhysicalGear,car.PhysicalEngineRpm,car.PhysicalRevLimitRpm,speedDigits,metricCaption,small,speedGear);
            if (!Session.World.IsCircuit)
            {
                // A familiar roadside-limit disc, kept separate from car speed.
                InterfaceTheme.Disc(new Rect(1133, 695, 56, 56), new Color(.83f, .24f, .20f));
                InterfaceTheme.Disc(new Rect(1138, 700, 46, 46), InterfaceTheme.Paper);
                var old = heading.normal.textColor; var alignment = heading.alignment;
                heading.normal.textColor = InterfaceTheme.Navy; heading.alignment = TextAnchor.MiddleCenter;
                Text(1138, 701, 46, 44, Session.Limit.ToString(), heading);
                heading.normal.textColor = old; heading.alignment = alignment;
            }
        }
        public static void FitSpeedDigits(GUIStyle style,string value,float width)
        {
            // One line and a fixed centre baseline at every speed. Measure the
            // real font instead of assuming all three digits fit a two-digit box.
            style.wordWrap=false;style.fontSize=68;
            float measured=style.CalcSize(new GUIContent(value)).x;
            if(measured>width)style.fontSize=Mathf.Max(18,Mathf.FloorToInt(68*width/measured));
        }
        void DrawJourneyStrip()
        {
            PresentationStyles(); var s = Session;
            InterfaceTheme.Card(new Rect(28, 28, 380, 96), .87f);
            string road = s.CurrentRoad?.name;
            if (string.IsNullOrWhiteSpace(road) || road == "road") road = s.World.Route.District(s.Progress);
            Text(46, 40, 344, 28, road, hudRoad);
            string area = s.World.Route.Region?.PlaceNameAt(s.Car.Body.position) ?? "";
            Text(46, 71, 344, 24, area, small);
            Text(46, 97, 344, 20, Mathf.FloorToInt(s.Conditions.Hour).ToString("00") + ":" + Mathf.FloorToInt(s.Conditions.Hour % 1 * 60).ToString("00") + (s.Conditions.Rain > .2f ? "  ·  Rain" : ""), metricCaption);
        }
    }
}
