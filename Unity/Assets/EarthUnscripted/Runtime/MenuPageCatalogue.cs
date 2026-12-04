using System;
using System.Collections.Generic;

namespace EarthUnscripted
{
    /// <summary>
    /// The authoritative information architecture for the paused game. IDs retain
    /// existing screen identities; they are runtime navigation keys, not save data.
    /// Every page has one owning parent, including pages reached by shortcuts.
    /// </summary>
    public static class MenuPageCatalogue
    {
        public sealed class Page
        {
            public readonly int Id, Parent;
            public readonly string Title;
            public Page(int id, int parent, string title) { Id = id; Parent = parent; Title = title; }
        }

        static readonly Page[] pages =
        {
            new Page(0, 0, "Home"), new Page(49, 0, "Drive"),
            new Page(18, 0, "Explore"), new Page(17, 0, "Garage"),
            new Page(20, 0, "Racing"), new Page(21, 0, "Settings"), new Page(24, 0, "Help"),
            new Page(47,49,"Cockpit setup & engineer"), new Page(7, 49, "Save & load career"), new Page(45, 49, "Car controls"),
            new Page(46,18,"Bundled locations"), new Page(8, 18, "Find a place"), new Page(15, 18, "Saved places"),
            new Page(3, 18, "Weather & time"), new Page(19, 18, "Maps & scenery"),
            new Page(9, 19, "Scenery library"), new Page(10, 19, "Map & circuit library"), new Page(11, 10, "Circuit pack"),
            new Page(5, 17, "My cars & upgrades"), new Page(16, 17, "Car library"), new Page(25, 17, "Paint & finish"),
            new Page(6, 20, "Circuit sessions"), new Page(12, 6, "Circuit car hire"),
            new Page(22, 21, "Display"), new Page(32, 22, "Resolution"),
            new Page(38, 21, "Audio"), new Page(28, 38, "Radio & music"),
            new Page(29, 28, "Radio library"), new Page(30, 28, "Audio clip review"),
            new Page(37, 21, "Controllers"), new Page(44, 37, "Button assignments"),
            new Page(23, 37, "Wheel & pedals"), new Page(34, 37, "Transmission & shifter"), new Page(39, 37, "Vibration & force feedback"),
            new Page(36, 21, "Driving assists"), new Page(35, 21, "World & scenery"),
            new Page(26, 35, "Trains"), new Page(27, 35, "Data providers"),
            new Page(14, 21, "Cache & storage"), new Page(31, 21, "Updates"),
            new Page(43, 21, "Developer tools"), new Page(40, 21, "Interface"),
            new Page(2, 24, "Controls guide"), new Page(4, 24, "About this beta"),
            new Page(13, 24, "Credits & licences"), new Page(42, 24, "Diagnostics"), new Page(33, 42, "Benchmark drives")
        };

        public static IReadOnlyList<Page> Pages => pages;
        public static Page Get(int id)
        {
            foreach (var page in pages) if (page.Id == id) return page;
            throw new ArgumentOutOfRangeException(nameof(id), "Unknown menu page");
        }

        public static string Breadcrumb(int id)
        {
            var labels = new List<string>();
            for (int depth = 0; depth <= pages.Length; depth++)
            {
                var page = Get(id); labels.Insert(0, page.Title);
                if (id == 0) return string.Join("  /  ", labels);
                id = page.Parent;
            }
            throw new InvalidOperationException("Menu parent cycle");
        }

        public static int Section(int id)
        {
            for (int depth = 0; depth <= pages.Length; depth++)
            {
                var page = Get(id);
                if (page.Parent == 0) return id;
                id = page.Parent;
            }
            throw new InvalidOperationException("Menu parent cycle");
        }
    }
}
