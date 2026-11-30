using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.IO;
using Newtonsoft.Json.Linq;
using Clipper2Lib;
using EarthUnscripted.NewbridgePrototype;
using UnityEngine;

namespace EarthUnscripted.Editor
{
    // Run after JunctionStructuralConstraintsVerification.Run() to retain the
    // existing producer, clearance, and structural-support acceptance guards.
    public static class JunctionStructuralAttributionVerification
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Static | BindingFlags.Instance;
        const string MissingShape = "Structural contact has no generating paving shape";
        static readonly Type World = typeof(NewbridgeWorld);
        static int checks;

        static void Check(bool condition, string message)
        {
            checks++;
            if (!condition) throw new InvalidOperationException("Structural attribution regression: " + message);
        }

        static NewbridgeWorld.PavingOwnership Owner(int index)
        {
            var feature = new NewbridgeWorld.Feature
            {
                id = "attribution-fixture", sourceId = "attribution-fixture",
                points = new[] { Vector3.zero }
            };
            return (NewbridgeWorld.PavingOwnership)Activator.CreateInstance(
                typeof(NewbridgeWorld.PavingOwnership), All, null,
                new object[] { "osm:5827528981", new[] { (feature, 0) }, index }, null);
        }

        static PathD Rect(double x0, double y0, double x1, double y1) => new PathD
        {
            new PointD(x0,y0), new PointD(x1,y0), new PointD(x1,y1), new PointD(x0,y1)
        };

        static IList Claims(params (NewbridgeWorld.PavingOwnership owner, PathsD shape, string key)[] claims)
        {
            var claimType = World.GetNestedType("StructuralShapeClaim", All);
            Check(claimType != null, "private StructuralShapeClaim seam exists");
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(claimType));
            foreach (var claim in claims)
            {
                var value = Activator.CreateInstance(claimType, true);
                claimType.GetField("owner", All).SetValue(value, claim.owner);
                claimType.GetField("shape", All).SetValue(value, claim.shape);
                claimType.GetField("key", All).SetValue(value, claim.key);
                list.Add(value);
            }
            return list;
        }

        static void Attribute(NewbridgeWorld.PavingOwnership owner, PathsD contacts,
            PathD patch, IList claims, HashSet<string> rejected)
        {
            var method = World.GetMethod("AttributeStructuralContact", All);
            Check(method != null && method.IsStatic, "private static attribution seam exists");
            try { method.Invoke(null, new object[] { owner, contacts, patch, claims, rejected }); }
            catch (TargetInvocationException error)
            {
                if (error.InnerException != null) throw error.InnerException;
                throw;
            }
        }

        static void MustThrow(NewbridgeWorld.PavingOwnership owner, PathsD contacts,
            PathD patch, IList claims, string reason)
        {
            var rejected = new HashSet<string>(StringComparer.Ordinal) { "existing:guard" };
            bool threw = false;
            try { Attribute(owner, contacts, patch, claims, rejected); }
            catch (InvalidOperationException error)
            {
                threw = error.Message == MissingShape;
                Check(threw, reason + ": preserves hard failure message");
            }
            Check(threw, reason + ": must throw InvalidOperationException");
            Check(rejected.SetEquals(new[] { "existing:guard" }), reason + ": no unrelated rejection");
        }

        static double Area(PathsD a, PathsD b, int precision = 3) => Clipper.Intersect(a, b, FillRule.NonZero, precision)
            .Sum(path => Math.Abs(Clipper.Area(path)));

        static string Coordinates(PathsD paths) => string.Join("|", paths.Select(path =>
            string.Join(";", path.Select(p => p.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + "," + p.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture)))));

        public static void Run()
        {
            checks = 0;
            var owner = Owner(292);
            // Same node, feature, and cache index deliberately do not confer
            // membership: source ownership here is the exact owner instance.
            var foreignOwner = Owner(292);
            Check(!ReferenceEquals(owner, foreignOwner), "distinct ownership instances");

            // Attempt145: exact native-readiness detail lines1791/1807, including
            // both duplicate contact contours. Neither exact overlap has area.
            var patch145 = new PathD
            {
                new PointD(3574.256103515625,-320.47299194335938),
                new PointD(3574.2568359375,-320.47299194335938),
                new PointD(3573.2490234375,-318.7449951171875)
            };
            var contact145 = new PathD
            {
                new PointD(3573.706,-319.528), new PointD(3573.437,-319.067),
                new PointD(3573.437,-319.068), new PointD(3573.706,-319.529)
            };
            var contacts145 = new PathsD { contact145, new PathD(contact145) };
            var hull145 = new PathsD { new PathD
            {
                new PointD(3567.595458984375,-321.436279296875),
                new PointD(3570.06640625,-323.61038208007813),
                new PointD(3572.384521484375,-323.462158203125),
                new PointD(3574.55859375,-320.99130249023438),
                new PointD(3573.2490234375,-318.74517822265625),
                new PointD(3568.6083984375,-319.04159545898438)
            }};
            Check(Area(contacts145, hull145) == 0, "attempt145 exact contact overlap remains zero");
            Check(Area(new PathsD { patch145 }, hull145) == 0, "attempt145 exact patch overlap remains zero");
            Check(Area(contacts145, hull145, 8) > .000001,
                "attempt145 original contact has actual positive overlap at precision8");
            Check(Area(new PathsD { patch145 }, hull145, 8) > .000001,
                "attempt145 original patch has actual positive overlap at precision8");
            var far = new PathsD { Rect(3600,-320,3601,-319) };
            string beforeContacts = Coordinates(contacts145), beforePatch = Coordinates(new PathsD { patch145 }),
                beforeHull = Coordinates(hull145), beforeFar = Coordinates(far);
            var rejected = new HashSet<string>(StringComparer.Ordinal) { "existing:guard" };
            Attribute(owner, contacts145, patch145,
                Claims((owner,hull145,"292:hull"),(owner,far,"292:disjoint")), rejected);
            Check(rejected.SetEquals(new[] { "existing:guard", "292:hull" }),
                "attempt145 rejects generating hull while disjoint same-owner shape remains eligible");
            Check(beforeContacts == Coordinates(contacts145) && beforePatch == Coordinates(new PathsD { patch145 })
                && beforeHull == Coordinates(hull145) && beforeFar == Coordinates(far),
                "attribution preserves all original coordinates and duplicate contacts");
            MustThrow(owner, contacts145, patch145, Claims((foreignOwner,hull145,"292:hull")), "wrong owner");
            MustThrow(owner, contacts145, patch145, Claims(), "missing claims");
            MustThrow(owner, contacts145, patch145, Claims((owner,far,"292:disjoint")), "hard far gap");

            var square = new PathsD { Rect(0,0,1,1) };
            var near = Rect(1.001,.2,1.002,.8);
            Check(Area(new PathsD { near }, square) == 0, "locality fixture has no exact contact");
            Check(Area(new PathsD { near }, square, 8) == 0, "outside fixture is also disjoint at precision8");
            MustThrow(owner, new PathsD { near }, near, Claims((owner,square,"local")),
                "nearby original geometry must not gain an attribution envelope");

            // This original 0.3mm-wide triangle has substantial real area but
            // collapses to x=1 on the precision3 grid. It isolates fine overlap
            // from proximity: no shape expansion is needed or permitted.
            var fine = new PathD
            {
                new PointD(.9996,.2), new PointD(.9999,.2), new PointD(.9999,.8)
            };
            Check(Area(new PathsD { fine }, square) == 0,
                "fine locality fixture disappears at precision3");
            Check(Area(new PathsD { fine }, square, 8) > .000001,
                "fine locality fixture has actual positive original overlap");
            rejected = new HashSet<string>(StringComparer.Ordinal);
            Attribute(owner, new PathsD { fine }, fine, Claims((owner,square,"local")), rejected);
            Check(rejected.SetEquals(new[] { "local" }), "actual fine contact and patch overlap permit fallback");
            MustThrow(owner, new PathsD { fine }, Rect(10,10,11,11),
                Claims((owner,square,"local")), "local contact with remote patch");
            MustThrow(owner, new PathsD { Rect(10,10,11,11) }, fine,
                Claims((owner,square,"local")), "local patch with remote contact");

            // Both claims have exact contact, so both must be rejected. The
            // thin third claim would match the precision8 fallback, but must
            // remain eligible once any exact attribution succeeds.
            var directContacts = new PathsD { Rect(.999,.2,1.001,.8) };
            var alternate = new PathsD { new PathD(fine) };
            Check(Area(directContacts, square) > .000001 && Area(directContacts, alternate) == 0,
                "direct fixture distinguishes positive exact overlap from nearby alternate");
            Check(Area(directContacts, alternate, 8) > .000001 &&
                Area(new PathsD { fine }, alternate, 8) > .000001,
                "alternate would satisfy both fine-overlap fallback gates");
            rejected = new HashSet<string>(StringComparer.Ordinal) { "existing:guard" };
            Attribute(owner, directContacts, fine,
                Claims((owner,square,"direct:a"),(owner,square,"direct:b"),
                    (owner,alternate,"nearby:alternate"),(foreignOwner,square,"foreign:direct")), rejected);
            Check(rejected.SetEquals(new[] { "existing:guard", "direct:a", "direct:b" }),
                "exact attribution rejects all exact same-owner matches and skips nearby/foreign alternatives");

            // An acute 0.1-degree tip would have a long miter extension if
            // inflated. A contact 10mm beyond it is outside the original shape.
            var acute = new PathsD { new PathD
                { new PointD(0,0), new PointD(100,-.1), new PointD(100,.1) } };
            var beyondTip = Rect(-.020,-.002,-.010,.002);
            Check(Area(new PathsD { beyondTip }, acute) == 0, "acute fixture has no exact overlap");
            MustThrow(owner, new PathsD { beyondTip }, beyondTip,
                Claims((owner,acute,"acute:tip")), "fine attribution cannot grow an acute tip");

            FloatCanonicalization();
            Debug.Log("JUNCTION STRUCTURAL ATTRIBUTION PASS " + checks + " checks");
        }

        static PathsD ReadPaths(JToken value)=>new PathsD(value.Select(path=>new PathD(path.Select(p=>new PointD((double)p[0],(double)p[1])))));
        static void FloatCanonicalization()
        {
            var fixture=JObject.Parse(File.ReadAllText(Path.Combine(Application.dataPath,"EarthUnscripted/Editor/Fixtures/StructuralFloatCanonicalization.json")));
            var owner=Owner(96);var contacts=ReadPaths(fixture["contacts"]);var patch=ReadPaths(fixture["patch"])[0];
            var original=ReadPaths(fixture["sourceOutline"])[0];var hull=ReadPaths(fixture["claims"][0]["shape"]);
            Check(Area(contacts,hull,8)==0,"Risca float contact has no original generator overlap even at precision8");
            Check(Area(new PathsD{original},hull,8)>.000001,"Risca double triangle retains true generating overlap");
            Check(original.Select((p,i)=>patch[i].x==(double)(float)p.x&&patch[i].y==(double)(float)p.y).All(v=>v),"Risca mesh outline is the exact float cast");
            void Produced(PathD emitted,PathD source,PathsD contact,IList claims,bool succeeds,string reason)
            {
                var value=new NewbridgeWorld.PavingPatch{outline=emitted};
                typeof(NewbridgeWorld.PavingPatch).GetProperty("Ownership",All).SetValue(value,owner);
                typeof(NewbridgeWorld.PavingPatch).GetField("sourceOutline",All).SetValue(value,source);
                var rejected=new HashSet<string>(StringComparer.Ordinal){"existing:guard"};
                bool passed=true;
                try{World.GetMethod("AttributeProducedStructuralContact",All).Invoke(null,new object[]{value,contact,claims,rejected});}
                catch(TargetInvocationException error){passed=false;Check(error.InnerException is InvalidOperationException&&error.InnerException.Message==MissingShape,reason+": hard failure retained");}
                Check(passed==succeeds,reason);
                Check(rejected.SetEquals(succeeds?new[]{"existing:guard","96:32-hull"}:new[]{"existing:guard"}),reason+": only generating claim is rejected");
            }
            var far=new PathsD{Rect(33600,-6090,33601,-6089)};
            Produced(patch,original,contacts,Claims((owner,hull,"96:32-hull"),(owner,far,"remote")),true,"exact retained float provenance repairs attribution");
            Produced(patch,null,contacts,Claims((owner,hull,"96:32-hull")),false,"no provenance cannot invent attribution");
            var altered=new PathD(patch);altered[0]=new PointD(altered[0].x+.01,altered[0].y);
            Produced(altered,original,contacts,Claims((owner,hull,"96:32-hull")),false,"modified outline is not the recorded cast");
            Produced(patch,original,far,Claims((owner,hull,"96:32-hull")),false,"remote contacts cannot use local provenance");
            Produced(patch,original,contacts,Claims((Owner(96),hull,"96:32-hull")),false,"foreign owner cannot use local provenance");
            Produced(patch,original,contacts,Claims((owner,far,"remote")),false,"remote generator cannot use local provenance");
        }

        public static void Batch()
        {
            try { Run(); UnityEditor.EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); UnityEditor.EditorApplication.Exit(1); }
        }
    }
}
