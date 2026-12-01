using System;
using System.Linq;
using Clipper2Lib;
namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        static PathsD[] GroupJunctionPavingContours(PathsD contours)
        {
        // Canonicalize the global NonZero filled set before assigning holes.
        // Preserve existing rounded vertices with finer arithmetic here: the
        // millimetre Boolean union can erase thin exterior components.
        // Rounded boolean output can contain exterior negative slivers;
        // their orientation alone does not make them holes.
        // Keep trimming on the same precision grid as the canonical union.
        // Independent millimetre rounding can push a valid hole outside its parent.
        var clean=Clipper.Union(contours,new PathsD(),FillRule.NonZero,8).Select(p=>Clipper.TrimCollinear(p,8)).Where(p=>p.Count>=3&&Math.Abs(Clipper.Area(p))>.0001).ToArray();
        // Assign each hole once. Repeating this search for every outer
        // contour becomes cubic in dense town-centre road networks.
        var outers=clean.Where(p=>Clipper.Area(p)>0).Select(p=>(path:p,area:Clipper.Area(p),minX:p.Min(v=>v.x),maxX:p.Max(v=>v.x),minZ:p.Min(v=>v.y),maxZ:p.Max(v=>v.y),group:new PathsD{p})).OrderBy(p=>p.area).ToArray();
        foreach(var hole in clean.Where(p=>Clipper.Area(p)<0))
        {
            double minX=hole.Min(v=>v.x),maxX=hole.Max(v=>v.x),minZ=hole.Min(v=>v.y),maxZ=hole.Max(v=>v.y);
            bool assigned=false;
            foreach(var outer in outers)
            {
                if(minX<outer.minX||maxX>outer.maxX||minZ<outer.minZ||maxZ>outer.maxZ)continue;
                // Vertex containment alone misses edges crossing a concave
                // parent's exterior. Boolean difference tests the entire
                // hole without requantizing its already rounded boundary.
                if(Clipper.Difference(new PathsD{hole},new PathsD{outer.path},FillRule.NonZero,8).Count!=0)continue;
                outer.group.Add(hole);assigned=true;break;
            }
            if(!assigned)throw new InvalidOperationException("Junction paving hole has no containing outer contour");
        }
            return outers.Select(outer=>outer.group).ToArray();
        }
    }
}
