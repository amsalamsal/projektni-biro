using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using SiteDesignPro.Core.Catalog;
using SiteDesignPro.Core.Exchange;
using SiteDesignPro.Core.Geometry;
using SiteDesignPro.Core.Model;
using SiteDesignPro.Core.Quantities;
using SiteDesignPro.Core.Roads;
using Xunit;

namespace SiteDesignPro.Core.Tests
{
    public class RoadElementsTests
    {
        private static ElementCatalog Cat => TestSupport.Catalog;

        private static SiteElement Path(string type, double x0, double y0, double x1, double y1, params (string Key, ParamValue Value)[] p)
        {
            ElementType t = Cat.RequireType(type);
            var e = new SiteElement(Guid.NewGuid().ToString(), type, new PathGeometry(new Ring(new List<Vec3> { new Vec3(x0, y0, 0), new Vec3(x1, y1, 0) }), false))
            {
                Parameters = t.CreateDefaultParameters(),
                Label = type == RoadElements.StreetType ? "U-001" : "R-001",
            };
            foreach ((string key, ParamValue value) in p)
            {
                e.Parameters[key] = value;
            }

            return e;
        }

        [Fact]
        public void Catalog_HasTheStreetAndHidesTheGeneratedTypes()
        {
            ElementType street = Cat.RequireType(RoadElements.StreetType);
            Assert.Equal("street", street.Builder.Id);
            Assert.True(RoadElements.IsNetworkRoad(street));
            Assert.True(RoadElements.IsNetworkRoad(Cat.RequireType("road.access_road")));
            Assert.False(RoadElements.IsNetworkRoad(Cat.RequireType("road.fire_access")));
            Assert.False(RoadElements.IsNetworkRoad(Cat.RequireType("cycling.bike_path")));
            foreach ((string type, string _) in RoadElements.LevelTypes.Values)
            {
                Assert.True(Cat.RequireType(type).Generated, type);
                Assert.DoesNotContain(Cat.PlaceableTypes, t => t.Id == type);
            }

            Assert.Contains(Cat.PlaceableTypes, t => t.Id == RoadElements.StreetType);
        }

        [Fact]
        public void Spec_ReadsTheCrossSectionOfAStreet_AndTheWidthOfASimpleRoad()
        {
            SiteElement street = Path(RoadElements.StreetType, 0, 0, 100, 0,
                ("direction", ParamValue.Of("one_way")), ("lanesRight", ParamValue.Of(2.0)), ("laneWidth", ParamValue.Of(3.25)),
                ("bikeLeft", ParamValue.Of(1.5)), ("sidewalkRight", ParamValue.Of(0.0)), ("arrows", ParamValue.Of(false)));
            RoadSpec s = RoadElements.Spec(street, Cat.RequireType(RoadElements.StreetType))!;
            Assert.True(s.OneWay);
            Assert.Equal(2, s.TotalLanes);
            Assert.Equal(3.25, s.CarriagewayLeft, 6);
            Assert.Equal(1.5, s.BikeLeft, 6);
            Assert.Equal(0, s.SidewalkRight, 6);
            Assert.Equal(1.6, s.SidewalkLeft, 6); // default
            Assert.False(s.Arrows);
            Assert.True(s.Kerbs);

            SiteElement road = Path("road.access_road", 0, 0, 100, 0); // 5,50 m: two-way, centre line, no kerbs or sidewalks
            RoadSpec r = RoadElements.Spec(road, Cat.RequireType("road.access_road"))!;
            Assert.False(r.OneWay);
            Assert.Equal(5.5, r.CarriagewayWidth, 6);
            Assert.False(r.Kerbs);
            Assert.True(r.Markings);
            Assert.Equal(0, r.SidewalkLeft, 6);
            Assert.Equal(r.CarriagewayLeft, r.Extent(RoadLevel.Edge, true), 6);

            RoadSpec d = RoadElements.Spec(Path("road.driveway", 0, 0, 50, 0), Cat.RequireType("road.driveway"))!; // 3,50 m: one lane
            Assert.True(d.OneWay);
            Assert.Equal(3.5, d.CarriagewayWidth, 6);
            Assert.False(d.Markings);
        }

        [Fact]
        public void Spec_ConvertsDrawingUnitsToMetres()
        {
            SiteElement cm = Path(RoadElements.StreetType, 0, 0, 10000, 0);
            RoadSpec s = RoadElements.Spec(cm, Cat.RequireType(RoadElements.StreetType), 100)!;
            Assert.Equal(100, s.Axis[s.Axis.Count - 1].X, 6);
        }

        [Fact]
        public void Derived_GivesSurfacesMarkingsAndArrows_WithStableValidIds()
        {
            var elements = new List<SiteElement>
            {
                Path(RoadElements.StreetType, -60, 0, 60, 0, ("bikeLeft", ParamValue.Of(1.5)), ("bikeRight", ParamValue.Of(1.5))),
                Path(RoadElements.StreetType, 0, -60, 0, 60),
                Path("road.driveway", 30, -40, 30, -5),
            };
            List<SiteElement> d1 = RoadElements.Derived(elements, Cat);
            List<SiteElement> d2 = RoadElements.Derived(elements, Cat);
            Assert.Equal(d1.Select(e => e.Id), d2.Select(e => e.Id));
            Assert.All(d1, e => Assert.True(SiteElement.IsValidId(e.Id), e.Id));
            Assert.Equal(d1.Count, d1.Select(e => e.Id).Distinct().Count());

            Assert.Single(d1, e => e.TypeId == "road.carriageway");
            Assert.Contains(d1, e => e.TypeId == "road.street_bike_lane");
            Assert.Contains(d1, e => e.TypeId == "road.street_kerb");
            Assert.Contains(d1, e => e.TypeId == "road.sidewalk");
            Assert.Contains(d1, e => e.TypeId == "road.sidewalk_edge");
            Assert.Contains(d1, e => e.TypeId == RoadElements.MarkingType);
            Assert.Contains(d1, e => e.TypeId == RoadElements.ArrowType);

            // one joined carriageway: both streets (6 m) and the driveway, with rounded corners
            var carriageway = (PolygonGeometry)d1.Single(e => e.TypeId == "road.carriageway").Geometry;
            Assert.True(GeometryMath.Area(carriageway) > (120 * 6) + (120 * 6) - 36);
            Assert.True(carriageway.Outer.HasArcs);

            // an arrow element starts at its tail, 2,5 m behind the arrow centre, and points along its lane
            SiteElement arrow = d1.First(e => e.TypeId == RoadElements.ArrowType);
            Assert.Equal(5.0, arrow.Parameters.Number("length"), 6);
        }

        [Fact]
        public void Schedules_ListTheGeneratedCarriagewayAndSidewalks_AndRoadsCountOnlyTheirLength()
        {
            var elements = new List<SiteElement>
            {
                Path(RoadElements.StreetType, 0, 0, 100, 0),
                Path("road.access_road", 50, 0, 50, -40),
            };
            var builder = new ScheduleBuilder(Cat);
            ScheduleDefinition roads = builder.Applicable(elements).Single(d => d.Id == "roads");
            ScheduleTable table = builder.Build(roads, elements);
            string text = string.Join("\n", table.Rows.Select(r => string.Join(" | ", r.Cells)));
            Assert.Contains("Kolovoz", text);
            Assert.Contains("Trotoar", text);
            Assert.Contains("Ivičnjak 15 cm", text);

            ElementQuantity q = QuantityCalculator.For(elements[1], Cat.RequireType("road.access_road"));
            Assert.Equal(40, q.Value, 6);
            Assert.Null(q.Secondary); // its surface is the generated carriageway, not counted twice
        }

        [Fact]
        public void Package_ContainsTheGeneratedElements_AndFlagsTheRoads()
        {
            var elements = new List<SiteElement>
            {
                Path(RoadElements.StreetType, 0, 0, 100, 0),
                Path("road.access_road", 50, 0, 50, -40),
            };
            (JsonObject manifest, JsonObject _, List<string> skipped) = PackageWriter.BuildDocuments(new ProjectSettings(), elements, Cat, new PackageWriteOptions());
            Assert.Empty(skipped);
            var list = manifest["elements"]!.AsArray().Select(n => n!.AsObject()).ToList();
            Assert.Contains(list, e => (string?)e["type"] == "road.carriageway");
            Assert.Contains(list, e => (string?)e["type"] == "road.sidewalk");
            foreach (JsonObject road in list.Where(e => (string?)e["type"] == RoadElements.StreetType || (string?)e["type"] == "road.access_road"))
            {
                Assert.True((bool?)road["custom"]?[RoadElements.NetworkFlag] == true);
            }

            Assert.Contains(manifest["typeDefinitions"]!.AsArray(), t => (string?)t!["id"] == "road.carriageway");
        }

        [Fact]
        public void RoundedAxis_GivesTheBendTheRoadRadius_AndOneArcForACurveOfManyPoints()
        {
            var spec = new RoadSpec { LanesLeft = 1, LanesRight = 1, LaneWidth = 3, CornerRadius = 6 };

            // L-shaped axis in centimetres: one arc with axis radius 6 + 3 = 9 m, left turn of 90 degrees
            var l = RoadElements.RoundedAxis(new[] { new Vec2(0, 0), new Vec2(5000, 0), new Vec2(5000, 5000) }, new[] { 0.0, 0, 0 }, false, spec, 100)!.Value;
            Assert.Equal(4, l.Points.Count);
            Assert.Equal(4100, l.Points[1].X, 3);
            Assert.Equal(Math.Tan(Math.PI / 8), l.Bulges[1], 6);
            Assert.Equal(900, l.Points[2].Y, 3);

            // a curve drawn with points 2 m apart turning 90 degrees in steps: rounded with one arc, not a wave
            var pts = new List<Vec2> { new Vec2(-30, 0) };
            for (int i = 0; i <= 6; i++)
            {
                double a = Math.PI / 2 * i / 6;
                pts.Add(new Vec2(Math.Sin(a) * 4, 4 - (Math.Cos(a) * 4)));
            }

            pts.Add(new Vec2(4, 40));
            var c = RoadElements.RoundedAxis(pts, pts.Select(_ => 0.0).ToList(), false, spec, 1)!.Value;
            Assert.Single(c.Bulges, b => Math.Abs(b) > 1e-9);
            Assert.Equal(4, c.Points.Count);

            // the same curve drawn unevenly by hand (points 15 cm off the curve, alternating): still one smooth arc
            var wobbly = new List<Vec2> { new Vec2(-30, 0) };
            for (int i = 0; i <= 12; i++)
            {
                double a = Math.PI / 2 * i / 12;
                double rr = 12 + (i % 2 == 0 ? 0.15 : -0.15);
                wobbly.Add(new Vec2(Math.Sin(a) * rr, 12 - (Math.Cos(a) * rr)));
            }

            wobbly.Add(new Vec2(12, 50));
            var w = RoadElements.RoundedAxis(wobbly, wobbly.Select(_ => 0.0).ToList(), false, spec, 1)!.Value;
            Assert.All(w.Bulges.Where(b => Math.Abs(b) > 1e-9), b => Assert.True(b > 0, "the curve waves: bulge " + b));

            // and the arcs meet: no straight piece longer than 10 cm inside the curve
            for (int i = 1; i + 2 < w.Points.Count; i++)
            {
                if (Math.Abs(w.Bulges[i]) < 1e-9)
                {
                    Assert.True(w.Points[i].DistanceTo(w.Points[i + 1]) < 0.1, "straight piece in the curve at " + w.Points[i]);
                }
            }

            // already rounded: nothing to do
            Assert.Null(RoadElements.RoundedAxis(l.Points, l.Bulges, false, spec, 100));
        }

        [Fact]
        public void StreetWithAnArcInItsAxis_HasConcentricSmoothEdges()
        {
            // the axis of a street from a test drawing (cm): straight, arc of 10,5 m, straight
            ElementType t = Cat.RequireType(RoadElements.StreetType);
            var ring = new Ring(new List<Vec3> { new Vec3(56.6675, 3512.41, 0), new Vec3(1794.08, 3512.41, 0), new Vec3(2819.52, 2236.63, 0), new Vec3(2307.41, -89.3119, 0) }, new List<double> { 0, -0.479211, 0, 0 });
            var e = new SiteElement(Guid.NewGuid().ToString(), RoadElements.StreetType, new PathGeometry(ring, false)) { Parameters = t.CreateDefaultParameters(), Label = "U-005" };
            e.Parameters["bikeLeft"] = ParamValue.Of(1.5);
            e.Parameters["bikeRight"] = ParamValue.Of(1.5);
            RoadNetworkResult res = RoadElements.Network(new[] { e }, Cat, 100)!;
            RoadSpec spec = RoadElements.Spec(e, t, 100)!;
            var expected = new List<double>();
            foreach (RoadLevel level in (RoadLevel[])Enum.GetValues(typeof(RoadLevel)))
            {
                foreach (bool left in new[] { true, false })
                {
                    double d = spec.Extent(level, left);
                    expected.Add(10.5 - d);
                    expected.Add(10.5 + d);
                }
            }

            expected.Add(10.5 - spec.Extent(RoadLevel.Bike, true) + RoadSpec.KerbWidth); // kerb back, inner side
            expected.Add(10.5 + spec.Extent(RoadLevel.Bike, false) + RoadSpec.KerbWidth);
            foreach (KeyValuePair<RoadLevel, List<RoadLoop>> level in res.Outlines)
            {
                foreach (RoadLoop loop in level.Value)
                {
                    foreach (double r in loop.ArcRadii())
                    {
                        Assert.True(expected.Any(x => Math.Abs(Math.Abs(x) - r) < 0.08), level.Key + ": arc radius " + r + " expected one of " + string.Join(", ", expected.Select(x => x.ToString("0.##"))) + "\n" +
                            string.Join("\n", loop.Points.Select((p, i) => p.X.ToString("0.###") + " " + p.Y.ToString("0.###") + " b=" + loop.Bulges[i].ToString("0.####"))));
                    }
                }
            }
        }

        [Fact]
        public void StrayLastClick_IsDropped_TheStreetEndsStraight()
        {
            var spec = new RoadSpec { LanesLeft = 1, LanesRight = 1, LaneWidth = 3, CornerRadius = 6, SidewalkLeft = 1.6, SidewalkRight = 1.6 };
            var pts = new List<Vec2> { new Vec2(0, 0), new Vec2(50, 0), new Vec2(50.5, 0.3) };
            var r = RoadElements.RoundedAxis(pts, new[] { 0.0, 0, 0 }, false, spec, 1)!.Value;
            Assert.Equal(2, r.Points.Count);
            Assert.All(r.Bulges, b => Assert.Equal(0, b, 9));
            Assert.Equal(50.5, r.Points[1].X, 6);
        }

        [Fact]
        public void RoundaboutRing_IsAOneWayStreet_AndAStreetJoinsItWithoutOverlap()
        {
            ElementType t = Cat.RequireType(RoadElements.StreetType);
            var circle = new Ring(new List<Vec3> { new Vec3(11, 0, 0), new Vec3(-11, 0, 0) }, new List<double> { 1, 1 });
            var ring = new SiteElement(Guid.NewGuid().ToString(), RoadElements.StreetType, new PathGeometry(circle, true)) { Parameters = t.CreateDefaultParameters(), Label = "U-001" };
            ring.Parameters["direction"] = ParamValue.Of("one_way");
            ring.Parameters["lanesRight"] = ParamValue.Of(1.0);
            ring.Parameters["laneWidth"] = ParamValue.Of(6.0);
            ring.Parameters["sidewalkLeft"] = ParamValue.Of(0.0);
            ring.Parameters["arrows"] = ParamValue.Of(false);
            SiteElement arm = Path(RoadElements.StreetType, 14, 0, 50, 0); // drawn up to the outer edge of the ring

            RoadNetworkResult res = RoadElements.Network(new[] { ring, arm }, Cat)!;
            Assert.Single(res.Bands[RoadLevel.Carriageway]);
            Assert.Equal(11, res.Axes[arm.Id][0].Length, 2); // extended to the ring axis
            Assert.DoesNotContain(res.Markings, m => m.RoadId == ring.Id); // one lane, no lines on the ring
            Assert.All(res.Markings.Where(m => m.RoadId == arm.Id).SelectMany(m => m.Points), p => Assert.True(p.Length > 14, "lane line enters the ring at " + p));

            // the carriageway is the ring and the arm without overlap: the island stays free, the corners are rounded
            double island = Math.PI * 8 * 8;
            Assert.True(res.Area(RoadLevel.Carriageway) < (Math.PI * 14 * 14) - island + (36 * 6) + 30);
            Assert.Contains(res.Outlines[RoadLevel.Carriageway].SelectMany(l => l.ArcRadii()), x => Math.Abs(x - 6) < 0.1);
            Assert.True(res.Area(RoadLevel.Sidewalk) > 0);

            // no accessible ramps unless a crossing or a ramp mark asks for them
            Assert.Empty(res.Ramps);
        }

        [Fact]
        public void StreetToARoundabout_InMillimetres_EndsSquare_AlsoItsArcs()
        {
            ElementType t = Cat.RequireType(RoadElements.StreetType);
            SiteElement Street(Ring ring, bool closed, params (string Key, ParamValue Value)[] p)
            {
                var e = new SiteElement(Guid.NewGuid().ToString(), RoadElements.StreetType, new PathGeometry(ring, closed)) { Parameters = t.CreateDefaultParameters(), Label = "U" };
                foreach ((string key, ParamValue value) in p)
                {
                    e.Parameters[key] = value;
                }

                return e;
            }

            var elements = new List<SiteElement>
            {
                Street(new Ring(new List<Vec3> { new Vec3(11000, 0, 0), new Vec3(-11000, 0, 0) }, new List<double> { 1, 1 }), true,
                    ("direction", ParamValue.Of("one_way")), ("lanesRight", ParamValue.Of(1.0)), ("laneWidth", ParamValue.Of(6.0)), ("sidewalkLeft", ParamValue.Of(0.0)), ("sidewalkRight", ParamValue.Of(1.6)),
                    ("bikeLeft", ParamValue.Of(0.0)), ("bikeRight", ParamValue.Of(0.0)), ("arrows", ParamValue.Of(false))),
            };
            for (int i = 0; i < 3; i++)
            {
                double a = i * 2 * Math.PI / 3;
                elements.Add(Street(new Ring(new List<Vec3> { new Vec3(Math.Cos(a) * 14000, Math.Sin(a) * 14000, 0), new Vec3(Math.Cos(a) * 39000, Math.Sin(a) * 39000, 0) }), false,
                    ("bikeLeft", ParamValue.Of(0.0)), ("bikeRight", ParamValue.Of(0.0))));
            }

            elements.Add(Street(new Ring(new List<Vec3> { new Vec3(14732.4, -24791.2, 0), new Vec3(7350.75, -12162.3, 0) }), false, ("bikeLeft", ParamValue.Of(1.5)), ("bikeRight", ParamValue.Of(1.5))));
            RoadNetworkResult res = RoadElements.Network(elements, Cat, 1000)!;
            string Boxes(RoadNetworkResult r) => string.Join("; ", r.Fillets.Select(f => f.Min(z => z.X).ToString("0.#") + ".." + f.Max(z => z.X).ToString("0.#") + "/" + f.Min(z => z.Y).ToString("0.#") + ".." + f.Max(z => z.Y).ToString("0.#")));
            string subsets = "ring+street: " + Boxes(RoadElements.Network(new[] { elements[0], elements[4] }, Cat, 1000)!) +
                "\nring+arm0+street: " + Boxes(RoadElements.Network(new[] { elements[0], elements[1], elements[4] }, Cat, 1000)!) +
                "\narm0+street: " + Boxes(RoadElements.Network(new[] { elements[1], elements[4] }, Cat, 1000)!);

            var end = new Vec2(14.7324, -24.7912);
            Vec2 dir = (end - new Vec2(7.35075, -12.1623)).Normalized();
            void Check(string what, RoadLoop loop)
            {
                int n = loop.Points.Count;
                for (int i = 0; i < n; i++)
                {
                    Vec2 p = loop.Points[i], q = loop.Points[(i + 1) % n];
                    var probe = new List<Vec2> { p };
                    double b = loop.Bulges[i];
                    if (Math.Abs(b) > 1e-9)
                    {
                        Vec2 chord = q - p;
                        Vec2 mid = p + (chord * 0.5);
                        probe.Add(mid - (chord.Normalized().Perp() * (b * chord.Length / 2)));
                    }

                    foreach (Vec2 x in probe.Where(x => x.DistanceTo(end) < 10))
                    {
                        double along = (x - end).Dot(dir);
                        Assert.True(along < 0.01, what + " reaches " + along.ToString("0.###") + " m past the dead end at " + x + " (bulge " + b.ToString("0.####") + ")\n" +
                            subsets + "\nfillets:\n" + string.Join("\n", res.Fillets.Select(f => f.Count + " pts, nearest " + f.Min(z => z.DistanceTo(x)).ToString("0.###") + ", first " + f[0] + ", bbox " + f.Min(z => z.X).ToString("0.#") + ".." + f.Max(z => z.X).ToString("0.#") + " / " + f.Min(z => z.Y).ToString("0.#") + ".." + f.Max(z => z.Y).ToString("0.#"))));
                    }
                }
            }

            foreach (KeyValuePair<RoadLevel, List<RoadRegion>> band in res.Bands)
            {
                foreach (RoadRegion region in band.Value)
                {
                    Check(band.Key + " band", region.Outer);
                }
            }

            foreach (KeyValuePair<RoadLevel, List<RoadLoop>> level in res.Outlines)
            {
                foreach (RoadLoop loop in level.Value)
                {
                    Check(level.Key + " outline", loop);
                }
            }
        }

        [Fact]
        public void LevelMarks_GiveTheRoadAProfile_TheSlopeIsChecked_AndTheSurfacesAreDraped()
        {
            var elements = new List<SiteElement> { Path(RoadElements.StreetType, 0, 0, 100, 0) };
            ElementType mt = Cat.RequireType(RoadElements.LevelMarkType);
            SiteElement Mark(double x, double y, double v)
            {
                var e = new SiteElement(Guid.NewGuid().ToString(), RoadElements.LevelMarkType, new PointGeometry(new Vec3(x, y, 0), 0)) { Parameters = mt.CreateDefaultParameters() };
                e.Parameters["level"] = ParamValue.Of(v);
                return e;
            }

            elements.Add(Mark(10, 1, 0));
            elements.Add(Mark(60, -2, -1));
            elements.Add(Mark(70, 0, 0.5)); // 1,5 m over 10 m: 15 %

            List<RoadProfile> profiles = RoadElements.Profiles(elements, Cat);
            RoadProfile p = Assert.Single(profiles);
            Assert.Equal(0, p.At(0), 6);
            Assert.Equal(-0.5, p.At(35), 6);
            Assert.Equal(0.5, p.At(95), 6);
            List<RoadSlope> slopes = RoadLevels.Slopes(profiles);
            Assert.Equal(2, slopes.Count);
            Assert.False(slopes[0].TooSteep);
            Assert.True(slopes[1].TooSteep);
            Assert.Equal(0.15, slopes[1].Slope, 6);

            // the generated surfaces carry triangles following the profile
            SiteElement carriageway = RoadElements.Derived(elements, Cat).First(e => e.TypeId == "road.carriageway");
            string tri = carriageway.Custom["triangles"].AsText();
            Assert.False(string.IsNullOrEmpty(tri));
            var zs = tri.Split('|').SelectMany(t => t.Split(';')).Select(v => double.Parse(v.Split(',')[2], System.Globalization.CultureInfo.InvariantCulture)).ToList();
            Assert.True(zs.Min() < -0.9, "min " + zs.Min() + " max " + zs.Max() + " n " + zs.Count + ": " + tri.Substring(0, Math.Min(400, tri.Length)));
            Assert.InRange(zs.Max(), 0.4, 0.5001);
        }

        [Fact]
        public void LevelMarks_AMarkWhereOneRoadGoesOnAsAnother_GivesBothRoadsThatHeight()
        {
            ElementType mt = Cat.RequireType(RoadElements.LevelMarkType);
            SiteElement Mark(double x, double y, double v)
            {
                var e = new SiteElement(Guid.NewGuid().ToString(), RoadElements.LevelMarkType, new PointGeometry(new Vec3(x, y, 0), 0)) { Parameters = mt.CreateDefaultParameters() };
                e.Parameters["level"] = ParamValue.Of(v);
                return e;
            }

            // a street with a bike lane (wider) going on as one without, the mark at the common point
            SiteElement wide = Path(RoadElements.StreetType, 0, 0, 50, 0, ("bikeRight", ParamValue.Of(2.0)));
            SiteElement narrow = Path(RoadElements.StreetType, 50, 0, 100, 0);
            List<RoadProfile> profiles = RoadElements.Profiles(new List<SiteElement> { wide, narrow, Mark(0, 0, 0), Mark(50, 0, 0.44), Mark(100, 0, 1.0) }, Cat);
            Assert.Equal(2, profiles.Count);
            RoadProfile a = profiles.Single(p => p.Road.Id == wide.Id), b = profiles.Single(p => p.Road.Id == narrow.Id);
            Assert.Equal(0.44, a.At(50), 6);
            Assert.Equal(0.44, b.At(0), 6);   // was 1,0: the mark went only to the wider street
            Assert.Equal(0.72, b.At(25), 6);

            // the built surfaces follow that profile across the joint: no step where the bike lane ends
            double Expected(double x) => x <= 50 ? 0.44 * x / 50 : 0.44 + (0.56 * (x - 50) / 50);
            List<SiteElement> built = RoadElements.Derived(new List<SiteElement> { wide, narrow, Mark(0, 0, 0), Mark(50, 0, 0.44), Mark(100, 0, 1.0) }, Cat);
            foreach (string kind in new[] { "road.carriageway", "road.sidewalk", "road.street_kerb", "road.street_bike_lane" })
            {
                var offsets = new List<double>();
                foreach (SiteElement e in built.Where(x => x.TypeId == kind && x.Custom.Contains("triangles")))
                {
                    foreach (string v in e.Custom["triangles"].AsText()!.Split('|').SelectMany(t => t.Split(';')))
                    {
                        string[] c = v.Split(',');
                        double x = double.Parse(c[0], System.Globalization.CultureInfo.InvariantCulture), z = double.Parse(c[2], System.Globalization.CultureInfo.InvariantCulture);
                        if (x > 35 && x < 65)
                        {
                            offsets.Add(z - Expected(x));
                        }
                    }
                }

                Assert.True(offsets.Count > 0, kind);
                // a kerb or sidewalk sits above the carriageway, but by the same amount along the road
                Assert.True(offsets.Max() - offsets.Min() < 0.35, kind + ": od " + offsets.Min() + " do " + offsets.Max());
                if (kind == "road.carriageway")
                {
                    Assert.True(offsets.Max() - offsets.Min() < 0.05, kind + ": od " + offsets.Min() + " do " + offsets.Max());
                }
            }

            // a side road ending on a main road takes the mark at its end as well
            SiteElement main = Path(RoadElements.StreetType, 0, 0, 100, 0, ("bikeRight", ParamValue.Of(2.0)));
            SiteElement side = Path(RoadElements.StreetType, 40, 0, 40, 60);
            List<RoadProfile> t = RoadElements.Profiles(new List<SiteElement> { main, side, Mark(40, 0, 0.5), Mark(40, 60, 3.5) }, Cat);
            Assert.Equal(0.5, t.Single(p => p.Road.Id == side.Id).At(0), 6);
            Assert.Equal(0.5, t.Single(p => p.Road.Id == main.Id).At(40), 6);
        }

        [Fact]
        public void LevelMarks_TwoMarksAtOnePoint_TheLaterIsTheHeight_AndNoStepBeyondTheWiderRoad()
        {
            ElementType mt = Cat.RequireType(RoadElements.LevelMarkType);
            SiteElement Mark(double x, double y, double v)
            {
                var e = new SiteElement(Guid.NewGuid().ToString(), RoadElements.LevelMarkType, new PointGeometry(new Vec3(x, y, 0), 0)) { Parameters = mt.CreateDefaultParameters() };
                e.Parameters["level"] = ParamValue.Of(v);
                return e;
            }

            // as drawn in AutoCAD: the street command put marks 0 at the axis points, a mark 0,44 was then set at the joint
            SiteElement wide = Path(RoadElements.StreetType, 0, 0, 50, 0, ("bikeLeft", ParamValue.Of(2.0)));
            SiteElement narrow = Path(RoadElements.StreetType, 50, 0, 100, 0);
            var all = new List<SiteElement> { wide, narrow, Mark(0, 0, 0), Mark(50, 0, 0), Mark(50, 0, 0), Mark(100, 0, 0), Mark(0, 0, 0), Mark(50, 0, 0.44), Mark(100, 0, 1.0) };
            List<RoadProfile> profiles = RoadElements.Profiles(all, Cat);
            RoadProfile a = profiles.Single(p => p.Road.Id == wide.Id), b = profiles.Single(p => p.Road.Id == narrow.Id);
            Assert.Equal(0.44, a.At(50), 6);
            Assert.Equal(0.44, b.At(0), 6);
            Assert.Equal(1.0, b.At(50), 6);

            // a point beside the narrow street just past the joint follows the narrow street, not the end of the wide one
            Assert.Equal(b.At(3), RoadLevels.Height(profiles, new Vec2(53, 4.5)), 6);
            Assert.Equal(a.At(47), RoadLevels.Height(profiles, new Vec2(47, 4.5)), 6);

            double Expected(double x) => x <= 50 ? 0.44 * x / 50 : 0.44 + (0.56 * (x - 50) / 50);
            List<SiteElement> built = RoadElements.Derived(all, Cat);
            var offsets = new List<double>();
            foreach (SiteElement e in built.Where(x => x.TypeId == "road.carriageway" && x.Custom.Contains("triangles")))
            {
                foreach (string v in e.Custom["triangles"].AsText()!.Split('|').SelectMany(t => t.Split(';')))
                {
                    string[] c = v.Split(',');
                    double x = double.Parse(c[0], System.Globalization.CultureInfo.InvariantCulture), z = double.Parse(c[2], System.Globalization.CultureInfo.InvariantCulture);
                    if (x > 35 && x < 65)
                    {
                        offsets.Add(z - Expected(x));
                    }
                }
            }

            Assert.True(offsets.Count > 0);
            Assert.True(offsets.Max() - offsets.Min() < 0.05, "od " + offsets.Min() + " do " + offsets.Max());
        }

        [Fact]
        public void Surfaces_AnEvenSlopeIsOneCleanFace_ABendOnlyAsManyTrianglesAsNeeded()
        {
            ElementType mt = Cat.RequireType(RoadElements.LevelMarkType);
            SiteElement Mark(double x, double v)
            {
                var e = new SiteElement(Guid.NewGuid().ToString(), RoadElements.LevelMarkType, new PointGeometry(new Vec3(x, 0, 0), 0)) { Parameters = mt.CreateDefaultParameters() };
                e.Parameters["level"] = ParamValue.Of(v);
                return e;
            }

            static List<Vec3[]> Faces(SiteElement e) => e.Custom["triangles"].AsText()!.Split('|')
                .Select(f => f.Split(';').Select(v => v.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).Select(a => new Vec3(a[0], a[1], a[2])).ToArray()).ToList();

            // a straight street rising evenly by 2 m over 100 m: every surface one face in its plane
            SiteElement street = Path(RoadElements.StreetType, 0, 0, 100, 0);
            List<SiteElement> built = RoadElements.Derived(new List<SiteElement> { street, Mark(0, 0), Mark(100, 2.0) }, Cat);
            foreach (SiteElement e in built.Where(x => (x.TypeId == "road.carriageway" || x.TypeId == "road.sidewalk") && x.Custom.Contains("triangles")))
            {
                List<Vec3[]> faces = Faces(e);
                Assert.True(faces.Count <= 2, e.TypeId + ": " + faces.Count + " faces");
                Assert.All(faces.SelectMany(f => f), p => Assert.InRange(p.Z - (p.X * 0.02), -1e-5, 1e-5));
            }

            // with a vertical curve (R 500 m at the break) the curve is made of triangles, the even parts stay single faces
            SiteElement curved = Path(RoadElements.StreetType, 0, 0, 100, 0, ("verticalRadius", ParamValue.Of(500.0)));
            List<SiteElement> b2 = RoadElements.Derived(new List<SiteElement> { curved, Mark(0, 0), Mark(50, 2.0), Mark(100, 2.0) }, Cat);
            SiteElement carriageway = b2.First(x => x.TypeId == "road.carriageway" && x.Custom.Contains("triangles"));
            List<Vec3[]> cf = Faces(carriageway);
            Assert.Contains(cf, f => f.Length > 3);
            Assert.True(cf.Count < 200, cf.Count + " faces");
            RoadProfile prof = RoadElements.Profiles(new List<SiteElement> { curved, Mark(0, 0), Mark(50, 2.0), Mark(100, 2.0) }, Cat).Single();
            Assert.All(cf.SelectMany(f => f), p => Assert.InRange(p.Z - prof.At(p.X), -1e-5, 1e-5));

            // inside every triangle the surface is within 3 mm of the profile
            foreach (Vec3[] f in cf.Where(f => f.Length == 3))
            {
                for (double u = 0.1; u < 0.9; u += 0.2)
                {
                    for (double v = 0.1; u + v < 0.95; v += 0.2)
                    {
                        Vec3 q = f[0] + ((f[1] - f[0]) * u) + ((f[2] - f[0]) * v);
                        Assert.InRange(q.Z - prof.At(q.X), -0.006, 0.006);
                    }
                }
            }
        }

        [Fact]
        public void VerticalCurves_WhereOneRoadGoesOnAsAnother_AreTheSameAsOnOneRoad()
        {
            ElementType mt = Cat.RequireType(RoadElements.LevelMarkType);
            SiteElement Mark(double x, double v)
            {
                var e = new SiteElement(Guid.NewGuid().ToString(), RoadElements.LevelMarkType, new PointGeometry(new Vec3(x, 0, 0), 0)) { Parameters = mt.CreateDefaultParameters() };
                e.Parameters["level"] = ParamValue.Of(v);
                return e;
            }

            SiteElement wide = Path(RoadElements.StreetType, 0, 0, 50, 0, ("bikeLeft", ParamValue.Of(2.0)), ("verticalRadius", ParamValue.Of(1000.0)));
            SiteElement narrow = Path(RoadElements.StreetType, 50, 0, 100, 0, ("verticalRadius", ParamValue.Of(1000.0)));
            SiteElement one = Path(RoadElements.StreetType, 0, 0, 100, 0, ("verticalRadius", ParamValue.Of(1000.0)));
            List<RoadProfile> two = RoadElements.Profiles(new List<SiteElement> { wide, narrow, Mark(0, 0), Mark(50, 1.0), Mark(100, 1.5) }, Cat);
            RoadProfile single = RoadElements.Profiles(new List<SiteElement> { one, Mark(0, 0), Mark(50, 1.0), Mark(100, 1.5) }, Cat).Single();
            RoadProfile a = two.Single(p => p.Road.Id == wide.Id), b = two.Single(p => p.Road.Id == narrow.Id);
            Assert.True(single.Curves.Count == 1);
            for (double x = 40; x <= 60; x += 0.5)
            {
                double expected = single.At(x);
                double got = x <= 50 ? a.At(x) : b.At(x - 50);
                Assert.Equal(expected, got, 6);
            }

            // the slopes stay those of the own marks
            Assert.Single(RoadLevels.Slopes(new[] { a }));
        }

        [Fact]
        public void VerticalCurves_RoundTheProfileAtTheBreaks_WithTheRadiusOfTheRoadOrOfTheMark()
        {
            ElementType mt = Cat.RequireType(RoadElements.LevelMarkType);
            SiteElement Mark(double x, double v, double radius = 0)
            {
                var e = new SiteElement(Guid.NewGuid().ToString(), RoadElements.LevelMarkType, new PointGeometry(new Vec3(x, 0, 0), 0)) { Parameters = mt.CreateDefaultParameters() };
                e.Parameters["level"] = ParamValue.Of(v);
                e.Parameters[RoadElements.MarkRadiusParameter] = ParamValue.Of(radius);
                return e;
            }

            RoadProfile Profile(double roadRadius, double markRadius = 0)
            {
                var elements = new List<SiteElement>
                {
                    Path(RoadElements.StreetType, 0, 0, 200, 0, (RoadElements.VerticalRadiusParameter, ParamValue.Of(roadRadius))),
                    Mark(0, 0), Mark(100, 5, markRadius), Mark(200, 0),
                };
                return Assert.Single(RoadElements.Profiles(elements, Cat));
            }

            // without a radius: straight grades, the break as it was
            RoadProfile straight = Profile(0);
            Assert.Empty(straight.Curves);
            Assert.Equal(5, straight.At(100), 6);

            // +5 % / −5 % with R = 1000 m: a crest curve 2 × 50 m long, 1,25 m below the break
            RoadProfile p = Profile(1000);
            VerticalCurve c = Assert.Single(p.Curves);
            Assert.True(c.Crest);
            Assert.Equal(1000, c.Radius, 6);
            Assert.Equal(50, c.Tangent, 6);
            Assert.False(c.Shortened);
            Assert.Equal(3.75, p.At(100), 6);
            Assert.Equal(3.4375, p.At(75), 6);
            Assert.Equal(2.5, p.At(50), 6);   // the tangent points are on the grades
            Assert.Equal(2.5, p.At(150), 6);
            Assert.Equal(1.0, p.At(20), 6);   // outside the curve: the grade
            for (double st = 1; st < 200; st += 1)
            {
                Assert.True(Math.Abs(p.At(st) - p.At(st - 1)) < 0.051, "smooth at " + st); // no step, slope at most 5 %
            }

            // too long for the stretches beside the break: half of each at most, the radius becomes smaller
            VerticalCurve shortened = Assert.Single(Profile(5000).Curves);
            Assert.True(shortened.Shortened);
            Assert.Equal(1000, shortened.Radius, 6);

            // the mark's own radius wins over the road's
            RoadProfile own = Profile(1000, 400);
            Assert.Equal(400, Assert.Single(own.Curves).Radius, 6);
            Assert.Equal(4.5, own.At(100), 6);

            // the road goes on level beyond the first and last mark: those are breaks too (a sag here)
            var longer = new List<SiteElement>
            {
                Path(RoadElements.StreetType, 0, 0, 200, 0, (RoadElements.VerticalRadiusParameter, ParamValue.Of(1000.0))),
                Mark(50, 0), Mark(150, 5),
            };
            RoadProfile ends = Assert.Single(RoadElements.Profiles(longer, Cat));
            Assert.Equal(2, ends.Curves.Count);
            Assert.False(ends.Curves[0].Crest);
            Assert.Equal(0.3125, ends.At(50), 6);
            Assert.Equal(0, ends.At(10), 6);

            // the slopes reported are those of the grades
            Assert.Equal(0.05, RoadLevels.Slopes(new[] { p })[0].Slope, 6);
        }

        [Fact]
        public void LevelMarks_TheMarkingsLieOnTheSlopedSurface()
        {
            var elements = new List<SiteElement> { Path(RoadElements.StreetType, 0, 0, 100, 0) };
            ElementType mt = Cat.RequireType(RoadElements.LevelMarkType);
            foreach ((double x, double v) in new[] { (0.0, 0.0), (100.0, 2.0) })
            {
                var m = new SiteElement(Guid.NewGuid().ToString(), RoadElements.LevelMarkType, new PointGeometry(new Vec3(x, 0, 0), 0)) { Parameters = mt.CreateDefaultParameters() };
                m.Parameters["level"] = ParamValue.Of(v);
                elements.Add(m);
            }

            ElementType ct = Cat.RequireType(RoadElements.CrossingType);
            var crossing = new SiteElement(Guid.NewGuid().ToString(), RoadElements.CrossingType,
                new PolygonGeometry(new Ring(new List<Vec3> { new Vec3(50, -3, 0), new Vec3(50, 3, 0), new Vec3(53, 3, 0), new Vec3(53, -3, 0) })))
            { Parameters = ct.CreateDefaultParameters() };
            elements.Add(crossing);

            List<SiteElement> derived = RoadElements.Derived(elements, Cat);
            static List<Vec3> Points(SiteElement e) => e.Custom["triangles"].AsText()!.Split('|').SelectMany(t => t.Split(';'))
                .Select(v => v.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray())
                .Select(a => new Vec3(a[0], a[1], a[2])).ToList();

            // every corner of a lane line, an arrow and a crossing stripe lies 5 mm above the profile (2 % up the road)
            List<SiteElement> marks = derived.Where(e => e.TypeId == RoadElements.MarkingType || e.TypeId == RoadElements.ArrowType).ToList();
            Assert.Contains(marks, e => e.TypeId == RoadElements.ArrowType);
            Assert.All(marks.Append(crossing), e => Assert.All(Points(e), p => Assert.InRange(p.Z - ((p.X * 0.02) + RoadElements.MarkingLift), -0.002, 0.002)));
        }

        [Fact]
        public void Roundabout_TheKerbAtTheApronIsFlush()
        {
            ElementType st = Cat.RequireType(RoadElements.StreetType);
            var ring = new SiteElement(Guid.NewGuid().ToString(), RoadElements.StreetType,
                new PathGeometry(new Ring(new List<Vec3> { new Vec3(13.85, 0, 0), new Vec3(-13.85, 0, 0) }, new List<double> { 1, 1 }), true))
            { Parameters = st.CreateDefaultParameters() };
            ring.Parameters["direction"] = ParamValue.Of("one_way");
            ring.Parameters["lanesRight"] = ParamValue.Of(1.0);
            ring.Parameters["sidewalkLeft"] = ParamValue.Of(0.0);
            ElementType at = Cat.RequireType(RoadElements.ApronType);
            Ring Circle(double r) => new Ring(new List<Vec3> { new Vec3(r, 0, 0), new Vec3(-r, 0, 0) }, new List<double> { 1, 1 });
            var apron = new SiteElement(Guid.NewGuid().ToString(), RoadElements.ApronType, new PolygonGeometry(Circle(12.2), new List<Ring> { Circle(11) }))
            { Parameters = at.CreateDefaultParameters() };

            List<SiteElement> kerbs = RoadElements.Derived(new List<SiteElement> { ring, apron }, Cat).Where(e => e.TypeId == "road.street_kerb").ToList();
            Assert.Contains(kerbs, e => e.Parameters.Number("topOffset", 0.15) == 0.0);
            Assert.Contains(kerbs, e => e.Parameters.Number("topOffset", 0.15) > 0.1);
            Assert.Equal(0.0, at.CreateDefaultParameters().Number("topOffset", 1), 6);
            Assert.Equal("granite_setts", at.CreateDefaultParameters().Text("material", string.Empty));
        }

        [Fact]
        public void GarageRampAcrossABikeLane_TheBikeLaneSlopesDownToTheCarriageway()
        {
            SiteElement street = Path(RoadElements.StreetType, -40, 0, 40, 0, ("bikeLeft", ParamValue.Of(1.5)), ("bikeRight", ParamValue.Of(1.5)));
            ElementType rt = Cat.RequireType(GarageRamp.Type);
            var ramp = new SiteElement(Guid.NewGuid().ToString(), GarageRamp.Type, new PathGeometry(new Ring(new List<Vec3> { new Vec3(0, 5.0, 0), new Vec3(0, 25, 0) }), false))
            { Parameters = rt.CreateDefaultParameters(), Label = "GR-001" };
            ramp.Parameters["kind"] = ParamValue.Of("straight");
            ramp.Parameters["direction"] = ParamValue.Of("one_way");
            ramp.Parameters["startLevel"] = ParamValue.Of(0.0);
            ramp.Parameters["endLevel"] = ParamValue.Of(-3.0);

            List<SiteElement> derived = RoadElements.Derived(new List<SiteElement> { street, ramp }, Cat);
            List<SiteElement> lowered = derived.Where(e => e.TypeId == RoadElements.BikeRampType).ToList();
            Assert.NotEmpty(lowered);
            Assert.All(lowered, e => Assert.Equal("asphalt_bordo_dark", e.Parameters.Text("material", string.Empty)));
            List<double> zs = lowered.SelectMany(e => e.Custom["triangles"].AsText().Split('|')).SelectMany(t => t.Split(';')).Select(q => double.Parse(q.Split(',')[2], System.Globalization.CultureInfo.InvariantCulture)).ToList();
            Assert.Equal(0.0, zs.Min(), 3);
            Assert.Equal(0.15, zs.Max(), 3);
            Assert.Contains(derived, e => e.TypeId == "road.street_kerb" && e.Name.Contains("Spušteni"));
        }

        [Fact]
        public void Parking_BaysAlongTheStreet_NotAtTheJunction_WithTheKerbLowered()
        {
            // a street 100 m long with parallel parking on the right, a side street joining it at x = 50
            SiteElement main = Path(RoadElements.StreetType, 0, 0, 100, 0, ("parkingRight", ParamValue.Of("parallel")), ("parkingLeft", ParamValue.Of("perpendicular")));
            SiteElement side = Path(RoadElements.StreetType, 50, -40, 50, 0);
            RoadNetworkResult res = RoadElements.Network(new List<SiteElement> { main, side }, Cat)!;
            Assert.True(res.ParkingBays >= 20, "bays: " + res.ParkingBays);
            List<RoadMarking> lines = res.Markings.Where(m => m.Parking).ToList();
            Assert.NotEmpty(lines);
            Assert.NotEmpty(res.ParkingKerbs);

            // the carriageway is wider by the parking: 3 + 2 on the right, 3 + 5 on the left
            RoadSpec spec = RoadElements.Spec(main, Cat.RequireType(RoadElements.StreetType))!;
            Assert.Equal(5.0, spec.Extent(RoadLevel.Carriageway, false), 6);
            Assert.Equal(8.0, spec.Extent(RoadLevel.Carriageway, true), 6);

            // no bay line within 5 m of the side street's carriageway (|x - 50| < 3 + 5)
            Assert.DoesNotContain(lines, m => m.Points.Any(q => q.Y < 0 && Math.Abs(q.X - 50) < 8.0 - 1e-6));

            // parallel bays 6 m long on the right (lines across the parking 6 m apart), perpendicular 2,5 m on the left
            List<double> rightCross = lines.Where(m => m.Points.Count == 2 && m.Points.All(q => q.Y < -2.9)).Select(m => m.Points[0].X).OrderBy(x => x).ToList();
            Assert.Contains(rightCross.Zip(rightCross.Skip(1), (a, b) => b - a), d => Math.Abs(d - 6.0) < 1e-6);
            List<double> leftCross = lines.Where(m => m.Points.Count == 2 && m.Points.All(q => q.Y > 2.9)).Select(m => m.Points[0].X).OrderBy(x => x).ToList();
            Assert.Contains(leftCross.Zip(leftCross.Skip(1), (a, b) => b - a), d => Math.Abs(d - 2.5) < 1e-6);

            // the lowered kerb is in the package at 6 cm
            List<SiteElement> derived = RoadElements.Derived(new List<SiteElement> { main, side }, Cat);
            Assert.Contains(derived, e => e.TypeId == "road.street_kerb" && e.Name.Contains("parking") && Math.Abs(e.Parameters.Number("topOffset", 0) - 0.06) < 1e-9);
            Assert.Contains(derived, e => e.TypeId == RoadElements.MarkingType && e.Name == "Oznaka parking mjesta");
        }

        [Fact]
        public void TreesAndLights_AlongTheSidewalk_AtTheirSpacing_NotAtTheJunction()
        {
            SiteElement main = Path(RoadElements.StreetType, 0, 0, 120, 0, ("sidewalkRight", ParamValue.Of(3.0)), ("treesRight", ParamValue.Of(true)),
                ("lightsRight", ParamValue.Of(true)), ("lightsLeft", ParamValue.Of(true)), ("treesLeft", ParamValue.Of(true)));
            SiteElement side = Path(RoadElements.StreetType, 60, -40, 60, 0);
            RoadNetworkResult res = RoadElements.Network(new List<SiteElement> { main, side }, Cat)!;
            List<RoadFurniture> trees = res.Furniture.Where(f => f.TypeId == RoadNetwork.TreeType).ToList();
            List<RoadFurniture> lights = res.Furniture.Where(f => f.TypeId == RoadNetwork.LightType).ToList();
            Assert.True(trees.Count >= 6, "trees: " + trees.Count);
            Assert.True(lights.Count >= 4, "lights: " + lights.Count);

            // the right sidewalk runs from 3,15 to 6,15 m: trees in its middle, lights 0,5 m from the kerb
            Assert.All(trees, t => Assert.Equal(-4.65, t.Position.Y, 6));
            Assert.All(lights.Where(l => l.Position.Y < 0), l => Assert.Equal(-3.65, l.Position.Y, 6));

            // the left sidewalk is 1,6 m: too narrow for trees (noted), lights only
            Assert.DoesNotContain(trees, t => t.Position.Y > 0);
            Assert.Contains(lights, l => l.Position.Y > 0);
            Assert.Contains(res.Notes, n => n.Contains("drvored"));

            // none at the junction, no tree within 3 m of a light
            Assert.DoesNotContain(res.Furniture, f => f.Position.Y < 0 && Math.Abs(f.Position.X - 60) < 3.0 + 5.0);
            Assert.All(trees, t => Assert.True(lights.All(l => l.Position.DistanceTo(t.Position) >= 3.0)));

            // the lights' arms point at the carriageway
            Assert.All(lights.Where(l => l.Position.Y < 0), l => Assert.Equal(Math.PI / 2, l.Angle, 6));

            // in the package they stand on the sidewalk (15 cm above the carriageway)
            List<SiteElement> derived = RoadElements.Derived(new List<SiteElement> { main, side }, Cat);
            List<SiteElement> placed = derived.Where(e => e.TypeId == RoadNetwork.TreeType || e.TypeId == RoadNetwork.LightType).ToList();
            Assert.Equal(res.Furniture.Count, placed.Count);
            Assert.All(placed, e => Assert.Equal(0.15, ((PointGeometry)e.Geometry).Position.Z, 6));
        }

        [Fact]
        public void GarageRampAtASidewalk_TheSidewalkSlopesDownToTheCarriagewayOnBothSides()
        {
            SiteElement street = Path(RoadElements.StreetType, -40, 0, 40, 0);
            ElementType rt = Cat.RequireType(GarageRamp.Type);
            var ramp = new SiteElement(Guid.NewGuid().ToString(), GarageRamp.Type, new PathGeometry(new Ring(new List<Vec3> { new Vec3(0, 5.5, 0), new Vec3(0, 25, 0) }), false))
            { Parameters = rt.CreateDefaultParameters(), Label = "GR-001" };
            ramp.Parameters["kind"] = ParamValue.Of("straight");
            ramp.Parameters["direction"] = ParamValue.Of("one_way");
            ramp.Parameters["startLevel"] = ParamValue.Of(0.0);
            ramp.Parameters["endLevel"] = ParamValue.Of(-3.0);

            List<SiteElement> derived = RoadElements.Derived(new List<SiteElement> { street, ramp }, Cat);
            List<SiteElement> lowered = derived.Where(e => e.TypeId == "road.sidewalk" && e.Name.Contains("Spušteni")).ToList();
            Assert.True(lowered.Count >= 2, "lowered sidewalk on both sides: " + lowered.Count);
            Assert.All(lowered, e => Assert.Equal(0.0, e.Parameters.Number("topOffset", 1), 6));
            List<Vec3> pts = lowered.SelectMany(e => e.Custom["triangles"].AsText().Split('|')).SelectMany(t => t.Split(';'))
                .Select(q => q.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).Select(a => new Vec3(a[0], a[1], a[2])).ToList();
            Assert.Equal(0.0, pts.Min(q => q.Z), 3);  // at the carriageway in the opening
            Assert.Equal(0.15, pts.Max(q => q.Z), 3); // up to the sidewalk
            Assert.True(pts.Where(q => q.X < 0).Any() && pts.Where(q => q.X > 0).Any());

            Assert.Contains(derived, e => e.TypeId == "road.street_kerb" && e.Name.Contains("Spušteni"));
        }

        [Theory]
        [InlineData(501.0, 500.0, 1.0)]
        [InlineData(497.25, 500.0, -2.75)]
        [InlineData(1.5, 500.0, 1.5)]
        [InlineData(-3.0, 500.0, -3.0)]
        [InlineData(150.0, 20.0, 150.0)]
        public void AbsoluteHeights_BecomeRelativeToTheBase(double value, double baseLevel, double expected)
        {
            Assert.Equal(expected, RoadLevels.ToRelative(value, baseLevel), 9);
        }

        [Fact]
        public void StripeBars_FollowTheFirstEdge_LikeSketchUp()
        {
            // crossing 4 m along the road (first edge) and 5,5 m across it: 6 bars of 0,50 m with 0,50 m gaps
            var outer = new List<Vec2> { new Vec2(0, 0), new Vec2(4, 0), new Vec2(4, 5.5), new Vec2(0, 5.5) };
            List<Vec2[]> bars = RoadElements.StripeBars(outer, 0.5, 0.5);
            Assert.Equal(6, bars.Count);
            Assert.All(bars, b => Assert.Equal(4, b[0].DistanceTo(b[1]), 6));
            Assert.All(bars, b => Assert.Equal(0.5, b[1].DistanceTo(b[2]), 6));
            Assert.Equal(5.0, bars[5][0].Y, 6);
        }

        [Fact]
        public void CrossingWithACycleStrip_GetsTheStripAndWiderRamps()
        {
            SiteElement street = Path(RoadElements.StreetType, 0, 0, 100, 0);
            ElementType ct = Cat.RequireType(RoadElements.CrossingType);
            var crossing = new SiteElement(Guid.NewGuid().ToString(), RoadElements.CrossingType, new PolygonGeometry(new Ring(new List<Vec3>
            {
                new Vec3(48, -3, 0), new Vec3(52, -3, 0), new Vec3(52, 3, 0), new Vec3(48, 3, 0),
            })))
            {
                Parameters = ct.CreateDefaultParameters(),
            };
            var elements = new List<SiteElement> { street, crossing };
            Assert.False(RoadElements.HasBikeStrip(crossing));
            Assert.Empty(RoadElements.BikeStrips(elements));
            Assert.All(RoadElements.Network(elements, Cat)!.RampFrames, f => Assert.Equal(1.2, f.Width, 6));
            Assert.DoesNotContain(RoadElements.Derived(elements, Cat), e => e.TypeId == RoadElements.BikeCrossingType);

            crossing.Parameters["bikeLane"] = ParamValue.Of(true);
            List<Vec2> strip = Assert.Single(RoadElements.BikeStrips(elements));
            Assert.InRange(strip.Min(q => q.X), 47.2 - 1e-6, 47.2 + 1e-6); // 0,80 m before the crossing
            Assert.InRange(strip.Max(q => q.X), 48 - 1e-6, 48 + 1e-6);
            Assert.InRange(strip.Max(q => q.Y) - strip.Min(q => q.Y), 6 - 1e-6, 6 + 1e-6);

            // the ramps: 2,00 m wide, from where the strip ends towards the stripes
            RoadNetworkResult res = RoadElements.Network(elements, Cat)!;
            Assert.Equal(2, res.Ramps.Count);
            Assert.All(res.RampFrames, f => Assert.Equal(2.0, f.Width, 6));
            Assert.All(res.RampFrames, f => Assert.Equal(49.0, f.Foot.X, 3));
            Assert.Single(RoadElements.Derived(elements, Cat), e => e.TypeId == RoadElements.BikeCrossingType);
        }

        [Fact]
        public void GarageRampModel_IsAClosedBody()
        {
            ElementType t = Cat.RequireType(GarageRamp.Type);
            var e = new SiteElement(Guid.NewGuid().ToString(), GarageRamp.Type, new PathGeometry(new Ring(new List<Vec3> { new Vec3(0, 0, 0), new Vec3(20, 0, 0) }), false))
            {
                Parameters = t.CreateDefaultParameters(),
                Label = "GR-001",
            };
            e.Parameters["startLevel"] = ParamValue.Of(0.0);
            e.Parameters["endLevel"] = ParamValue.Of(-3.0);
            GarageRamp r = GarageRamp.From(e)!;
            foreach (List<Vec3[]> body in new[] { r.Slab3(), r.Walls3().Walls })
            {
                Assert.NotEmpty(body);

                // closed and turned outwards: every edge is used once in each direction, the volume is positive
                var edges = new Dictionary<string, int>();
                string K(Vec3 p) => Math.Round(p.X, 4) + "," + Math.Round(p.Y, 4) + "," + Math.Round(p.Z, 4);
                double volume = 0;
                foreach (Vec3[] tri in body)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        string key = K(tri[i]) + ">" + K(tri[(i + 1) % 3]);
                        edges[key] = edges.TryGetValue(key, out int n) ? n + 1 : 1;
                    }

                    Vec3 a = tri[0], b = tri[1], c = tri[2];
                    volume += ((a.X * ((b.Y * c.Z) - (b.Z * c.Y))) - (a.Y * ((b.X * c.Z) - (b.Z * c.X))) + (a.Z * ((b.X * c.Y) - (b.Y * c.X)))) / 6;
                }

                Assert.True(volume > 0.5, "volume " + volume);
                Assert.All(edges, kv =>
                {
                    string[] ends = kv.Key.Split('>');
                    Assert.Equal(1, kv.Value);
                    Assert.True(edges.ContainsKey(ends[1] + ">" + ends[0]), "open edge " + kv.Key);
                });
            }
        }
    }
}
