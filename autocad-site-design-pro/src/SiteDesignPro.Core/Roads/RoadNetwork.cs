using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using SiteDesignPro.Core.Geometry;

namespace SiteDesignPro.Core.Roads
{
    /// <summary>Closed loop of a region boundary; segment i runs from point i to point i+1 with bulge i (0 = straight).</summary>
    /// <summary>
    /// A kerb ramp on its kerb line: the middle of the lowered kerb, the direction along the kerb, the direction into the
    /// sidewalk and the depth over which the surface rises to the sidewalk.
    /// </summary>
    public sealed class RoadRampFrame
    {
        public RoadRampFrame(Vec2 foot, Vec2 along, Vec2 inward, double depth)
            : this(foot, along, inward, depth, RoadNetwork.RampWidth)
        {
        }

        public RoadRampFrame(Vec2 foot, Vec2 along, Vec2 inward, double depth, double width)
        {
            Foot = foot;
            Along = along;
            Inward = inward;
            Depth = depth;
            Width = width;
        }

        /// <summary>Width of the lowered kerb (1,20 m; 2,00 m at a crossing with a bike strip).</summary>
        public double Width { get; }

        public Vec2 Foot { get; }

        public Vec2 Along { get; }

        public Vec2 Inward { get; }

        public double Depth { get; }
    }

    /// <summary>
    /// A driveway through the kerb and sidewalk (the end of a garage ramp at a road): the point where it starts, its
    /// direction away from the road, its width and the outline it leads to (left out of the driveway surface).
    /// </summary>
    public sealed class RoadDriveway
    {
        public Vec2 Point { get; set; }

        public Vec2 Direction { get; set; }

        public double Width { get; set; }

        /// <summary>Radius of the two corners where the driveway leaves the carriageway (at least 1,00 m).</summary>
        public double Radius { get; set; } = RoadNetwork.DrivewayRadius;

        public List<Vec2> Exclude { get; set; } = new List<Vec2>();
    }

    public sealed class RoadLoop
    {
        public RoadLoop(List<Vec2> points, List<double> bulges)
        {
            Points = points;
            Bulges = bulges;
        }

        public List<Vec2> Points { get; }

        public List<double> Bulges { get; }

        /// <summary>Radius of segment i, or 0 for a straight one.</summary>
        public double Radius(int i)
        {
            double b = Bulges[i];
            if (Math.Abs(b) < 1e-9)
            {
                return 0;
            }

            double chord = Points[i].DistanceTo(Points[(i + 1) % Points.Count]);
            double theta = 4 * Math.Atan(Math.Abs(b));
            return chord / (2 * Math.Sin(theta / 2));
        }

        /// <summary>Radii of the arc segments of this loop.</summary>
        public IEnumerable<double> ArcRadii() => Enumerable.Range(0, Points.Count).Select(Radius).Where(r => r > 0);
    }

    /// <summary>Area to hatch: an outer loop with holes.</summary>
    public sealed class RoadRegion
    {
        public RoadRegion(RoadLoop outer, List<RoadLoop> holes, double area)
        {
            Outer = outer;
            Holes = holes;
            Area = area;
        }

        public RoadLoop Outer { get; }

        public List<RoadLoop> Holes { get; }

        public double Area { get; }
    }

    /// <summary>One dash (or a solid run) of a lane marking.</summary>
    public sealed class RoadMarking
    {
        public RoadMarking(string roadId, List<Vec2> points, bool centre)
        {
            RoadId = roadId;
            Points = points;
            Centre = centre;
        }

        public string RoadId { get; }

        public List<Vec2> Points { get; }

        /// <summary>Line between the two directions (otherwise between lanes of one direction).</summary>
        public bool Centre { get; }

        /// <summary>A line of the parking bays (the edge of the parking or a line between two bays).</summary>
        public bool Parking { get; set; }
    }

    /// <summary>A tree or a street light the network places along a sidewalk.</summary>
    public sealed class RoadFurniture
    {
        public RoadFurniture(string roadId, string typeId, Vec2 position, double angle)
        {
            RoadId = roadId;
            TypeId = typeId;
            Position = position;
            Angle = angle;
        }

        public string RoadId { get; }

        /// <summary>Element type: <see cref="RoadNetwork.TreeType"/> or <see cref="RoadNetwork.LightType"/>.</summary>
        public string TypeId { get; }

        public Vec2 Position { get; }

        /// <summary>Rotation (radians): a light's arm points along it, towards the carriageway.</summary>
        public double Angle { get; }
    }

    /// <summary>Direction arrow painted in a lane.</summary>
    public sealed class RoadArrow
    {
        public RoadArrow(string roadId, Vec2 position, double angle)
        {
            RoadId = roadId;
            Position = position;
            Angle = angle;
        }

        public string RoadId { get; }

        public Vec2 Position { get; }

        /// <summary>Driving direction (radians).</summary>
        public double Angle { get; }

        /// <summary>Outline of a 5 m straight arrow pointing along +X, centred on the origin (metres).</summary>
        public static IReadOnlyList<Vec2> Shape { get; } = new[]
        {
            new Vec2(-2.5, -0.09), new Vec2(0.6, -0.09), new Vec2(0.6, -0.32), new Vec2(2.5, 0), new Vec2(0.6, 0.32), new Vec2(0.6, 0.09), new Vec2(-2.5, 0.09),
        };

        public List<Vec2> Outline() => Shape.Select(p => Position + p.Rotate(Angle)).ToList();
    }

    public sealed class RoadNetworkResult
    {
        /// <summary>Areas to hatch per level: the carriageway, and the band each further level adds around the previous one.</summary>
        public Dictionary<RoadLevel, List<RoadRegion>> Bands { get; } = new Dictionary<RoadLevel, List<RoadRegion>>();

        /// <summary>Boundary lines of each level (the carriageway edge, kerb lines, sidewalk edges).</summary>
        public Dictionary<RoadLevel, List<RoadLoop>> Outlines { get; } = new Dictionary<RoadLevel, List<RoadLoop>>();

        public List<RoadMarking> Markings { get; } = new List<RoadMarking>();

        public List<RoadArrow> Arrows { get; } = new List<RoadArrow>();

        /// <summary>Axes after joining (ends pulled to the axis of the road they meet), by road id.</summary>
        public Dictionary<string, List<Vec2>> Axes { get; } = new Dictionary<string, List<Vec2>>();

        public List<string> Notes { get; } = new List<string>();

        /// <summary>Accessible kerb ramps 120 cm at the start of the straight part after each junction corner.</summary>
        /// <summary>Number of driveways opened through the kerb and sidewalk.</summary>
        public int Driveways { get; set; }

        /// <summary>Number of places where the bike lane goes around an accessible ramp.</summary>
        public int BikeDetours { get; set; }

        public List<RoadLoop> Ramps { get; } = new List<RoadLoop>();

        /// <summary>Position of each ramp of <see cref="Ramps"/> on its kerb line (same order).</summary>
        public List<RoadRampFrame> RampFrames { get; } = new List<RoadRampFrame>();

        /// <summary>
        /// The bike lane where a driveway crosses it: at the level of the carriageway across the driveway and sloping up
        /// to the bike lane over <see cref="RoadNetwork.BikeRampLength"/> on both sides (dark bordo).
        /// </summary>
        public List<RoadRegion> BikeRamps { get; } = new List<RoadRegion>();

        /// <summary>The kerb beside the sloping part of <see cref="BikeRamps"/>, lowered with it.</summary>
        public List<RoadRegion> KerbRamps { get; } = new List<RoadRegion>();

        /// <summary>The parts of <see cref="BikeRamps"/> at the level of the carriageway (the slopes rise away from them).</summary>
        public List<List<Vec2>> BikeRampBase { get; } = new List<List<Vec2>>();

        /// <summary>
        /// Direction of the bike lane at each part of <see cref="BikeRampBase"/> (same order): the slopes rise along it,
        /// so each slope is one plane.
        /// </summary>
        public List<Vec2> BikeRampDirections { get; } = new List<Vec2>();

        /// <summary>
        /// The sidewalk beside a driveway: it slopes down from its height to the carriageway in the opening over
        /// <see cref="RoadNetwork.BikeRampLength"/> on both sides (an accessible ramp), instead of ending with a step.
        /// </summary>
        public List<RoadRegion> WalkRamps { get; } = new List<RoadRegion>();

        /// <summary>The kerb beside <see cref="WalkRamps"/>, lowered with them.</summary>
        public List<RoadRegion> WalkKerbRamps { get; } = new List<RoadRegion>();

        /// <summary>The parts of the sidewalk taken by the driveways (the slopes of <see cref="WalkRamps"/> rise away from them).</summary>
        public List<List<Vec2>> WalkRampBase { get; } = new List<List<Vec2>>();

        /// <summary>Direction of the road at each part of <see cref="WalkRampBase"/> (same order).</summary>
        public List<Vec2> WalkRampDirections { get; } = new List<Vec2>();

        /// <summary>The kerb behind the parking bays, lowered to <see cref="RoadNetwork.ParkingKerbHeight"/>.</summary>
        public List<RoadRegion> ParkingKerbs { get; } = new List<RoadRegion>();

        /// <summary>Number of parking bays along the streets.</summary>
        public int ParkingBays { get; set; }

        /// <summary>Trees and street lights along the sidewalks.</summary>
        public List<RoadFurniture> Furniture { get; } = new List<RoadFurniture>();

        /// <summary>The rounded junction corners added to the road surface (metres), for checks.</summary>
        public List<List<Vec2>> Fillets { get; } = new List<List<Vec2>>();

        /// <summary>Kerb radius used at junctions (kerb line between road level and sidewalk).</summary>
        public double ActualRadius { get; set; }

        /// <summary>Radius of the carriageway edge at junctions (kerb radius plus the bike lane).</summary>
        public double EffectiveRadius { get; set; }

        public double Area(RoadLevel level) => Bands.TryGetValue(level, out List<RoadRegion>? r) ? r.Sum(x => x.Area) : 0;
    }

    /// <summary>
    /// Builds a road network from road axes and cross-sections: every level (carriageway, bike lanes, kerbs,
    /// sidewalks, edge strips) is the union of all roads, so roads never overlap, and every inner corner of a
    /// junction is rounded with the kerb radius (morphological closing around each junction). The carriageway edge, kerb line and
    /// sidewalk edges are concentric, so the effective radius follows the actual one. Lane markings stop before
    /// the junction; arrows are painted every 40 m (default) along each lane.
    /// </summary>
    public static class RoadNetwork
    {
        private const int Precision = 3; // millimetres
        private const double ArcTolerance = 0.003;
        private const double DashLength = 3.0;
        private const double DashGap = 3.0;

        public static RoadNetworkResult Build(IReadOnlyList<RoadSpec> input) => Build(input, null);

        /// <summary>
        /// Builds the network; <paramref name="noMarking"/> are areas (pedestrian crossings, metres) where lane lines
        /// and arrows are left out.
        /// </summary>
        public static RoadNetworkResult Build(IReadOnlyList<RoadSpec> input, IEnumerable<IReadOnlyList<Vec2>>? noMarking) => Build(input, noMarking, null);

        /// <summary>
        /// Builds the network; <paramref name="crossings"/> are the pedestrian crossings (metres), which get an accessible
        /// ramp on both ends where there is a sidewalk.
        /// </summary>
        public static RoadNetworkResult Build(IReadOnlyList<RoadSpec> input, IEnumerable<IReadOnlyList<Vec2>>? noMarking, IEnumerable<IReadOnlyList<Vec2>>? crossings) =>
            Build(input, noMarking, crossings, null);

        /// <summary>
        /// Builds the network; <paramref name="rampMarks"/> are the points (metres) where the user placed an accessible ramp:
        /// on a sidewalk, a ramp on that side; on the carriageway, a ramp on both sides.
        /// </summary>
        public static RoadNetworkResult Build(IReadOnlyList<RoadSpec> input, IEnumerable<IReadOnlyList<Vec2>>? noMarking, IEnumerable<IReadOnlyList<Vec2>>? crossings, IEnumerable<Vec2>? rampMarks) =>
            Build(input, noMarking, crossings, rampMarks, null);

        /// <summary>
        /// Builds the network; at each of the <paramref name="driveways"/> (metres) the kerb, bike lane and sidewalk of
        /// the road beside it are opened over its width and the carriageway runs through to it.
        /// </summary>
        public static RoadNetworkResult Build(IReadOnlyList<RoadSpec> input, IEnumerable<IReadOnlyList<Vec2>>? noMarking, IEnumerable<IReadOnlyList<Vec2>>? crossings, IEnumerable<Vec2>? rampMarks, IEnumerable<RoadDriveway>? driveways) =>
            Build(input, noMarking, crossings, rampMarks, driveways, null);

        /// <summary>
        /// Builds the network; <paramref name="crossingRampWidths"/> gives the width of the ramps of each crossing (same
        /// order as <paramref name="crossings"/>; 1,20 m when missing).
        /// </summary>
        public static RoadNetworkResult Build(IReadOnlyList<RoadSpec> input, IEnumerable<IReadOnlyList<Vec2>>? noMarking, IEnumerable<IReadOnlyList<Vec2>>? crossings, IEnumerable<Vec2>? rampMarks, IEnumerable<RoadDriveway>? driveways, IReadOnlyList<double>? crossingRampWidths, IEnumerable<IReadOnlyList<Vec2>>? hatched = null)
        {
            var result = new RoadNetworkResult();
            List<RoadSpec> roads = input.Where(r => r.Axis.Count >= 2).Select(Copy).ToList();
            foreach (RoadSpec r in input.Where(r => r.Axis.Count < 2))
            {
                result.Notes.Add("Osovina " + r.DisplayName + " ima manje od dvije tačke i preskočena je.");
            }

            if (roads.Count == 0)
            {
                return result;
            }

            // work in a local frame (state coordinates are large numbers)
            Vec2 origin = roads[0].Axis[0];
            foreach (RoadSpec r in roads)
            {
                r.Axis = Clean(r.Axis.Select(p => p - origin).ToList());
                r.Corners = r.Corners?.Select(p => p - origin).ToList();
                if (r.Closed && r.Axis.Count > 2 && r.Axis[0].DistanceTo(r.Axis[r.Axis.Count - 1]) < 1e-6)
                {
                    r.Axis.RemoveAt(r.Axis.Count - 1);
                }
            }

            roads = roads.Where(r => r.Axis.Count >= 2).ToList();

            // a median that ends along the road is measured from the start of the axis as drawn (joining moves it)
            var anchors = roads.Where(r => r.MedianEnds).ToDictionary(r => r, r => r.Axis[0]);
            JoinEnds(roads, result.Notes);
            JoinCorners(roads);
            foreach (RoadSpec r in roads)
            {
                r.Axis = Fillet(r);
                if (anchors.TryGetValue(r, out Vec2 anchor))
                {
                    double s0 = RoadLevels.Project(r.Axis, false, anchor).Station;
                    double from = s0 + r.MedianTo, to = from + Math.Max(0, r.MedianTaper);
                    double total = Length(r.Axis, false);
                    if (from < total - 0.01)
                    {
                        r.Axis = InsertStation(InsertStation(r.Axis, from), Math.Min(to, total));
                        r.TaperFrom = from;
                        r.TaperTo = Math.Max(from + 1e-3, Math.Min(to, total));
                    }
                }

                result.Axes[r.Id] = r.Axis.Select(p => p + origin).ToList();
            }

            double radius = roads.Max(r => r.CornerRadius);
            result.ActualRadius = radius;
            result.EffectiveRadius = radius; // the kerb stands at the carriageway edge

            // per-road carriageway and road surface up to the outer edge (lane lines and arrows use them)
            var bands = new Dictionary<RoadLevel, List<PathsD>>
            {
                [RoadLevel.Carriageway] = roads.Select(r => RoadBand(r, r.Extent(RoadLevel.Carriageway, true), r.Extent(RoadLevel.Carriageway, false))).ToList(),
                [RoadLevel.Bike] = roads.Select(r => RoadBand(r, r.Extent(RoadLevel.Bike, true), r.Extent(RoadLevel.Bike, false))).ToList(),
            };

            // the kerb line is the carriageway edge: all carriageways, inner junction corners rounded with the kerb radius
            var allSurface = new PathsD();
            foreach (PathsD p in bands[RoadLevel.Carriageway])
            {
                allSurface.AddRange(p);
            }

            PathsD raw = Union(allSurface);
            PathsD surface = raw;
            PathsD junctionCorners = JunctionCorners(bands[RoadLevel.Carriageway], radius, roads);
            if (junctionCorners.Count > 0)
            {
                surface = Clipper.Union(raw, junctionCorners, FillRule.NonZero, Precision);
            }

            // the corner fillets the rounding added; every level is concentric with them. A real fillet lies between
            // two roads; pieces touching one road only are not used to guide the levels. An opening removes the
            // millimetre slivers the rounding leaves along straight edges (attached to a fillet they would carry the
            // kerb and sidewalk to the far end of the road).
            var carriageways = bands[RoadLevel.Carriageway].Select(Union).ToList();
            PathsD added = Clipper.Difference(surface, raw, FillRule.NonZero, Precision);
            added = Clipper.InflatePaths(Clipper.InflatePaths(added, -0.01, JoinType.Miter, EndType.Polygon, 10, Precision), 0.01, JoinType.Miter, EndType.Polygon, 10, Precision);
            List<PathsD> fillets = Union(added)
                .Where(f => Clipper.Area(f) > 0.02 && Clipper.Area(f) / Perimeter(f) > 0.02)
                .Select(f => new PathsD { f })
                .Where(f => carriageways.Count(c => Touches(f, c, 0.05)) >= 2)
                .ToList();
            foreach (PathsD f in fillets)
            {
                result.Fillets.AddRange(f.Select(path => path.Select(q => new Vec2(q.x, q.y) + origin).ToList()));
            }

            // outside the kerb line: rings of the kerb, bike lane, sidewalk and edging widths around the carriageway,
            // along the road sides that have them and around their corners (concentric with the kerb line)
            var grown = new Dictionary<long, PathsD>();
            PathsD Grow(double d)
            {
                long key = (long)Math.Round(d * 1000);
                if (key <= 0)
                {
                    return surface;
                }

                if (!grown.TryGetValue(key, out PathsD? g))
                {
                    g = Union(Clipper.InflatePaths(surface, d, JoinType.Round, EndType.Polygon, 2, Precision, ArcTolerance));
                    grown[key] = g;
                }

                return g;
            }

            PathsD Ring(double from, double to) => Clipper.Difference(Grow(to), Grow(from), FillRule.NonZero, Precision);
            PathsD innerSurface = Clipper.InflatePaths(surface, -0.03, JoinType.Round, EndType.Polygon, 2, Precision, ArcTolerance);

            // one ring per level and distinct distance from the kerb line: (level, from, to) for each road side
            var pieces = new Dictionary<RoadLevel, PathsD>
            {
                [RoadLevel.Kerb] = new PathsD(),
                [RoadLevel.Bike] = new PathsD(),
                [RoadLevel.Sidewalk] = new PathsD(),
                [RoadLevel.Edge] = new PathsD(),
            };
            RoadLevel[] outer = { RoadLevel.Kerb, RoadLevel.Bike, RoadLevel.Sidewalk, RoadLevel.Edge };
            RoadLevel Inner(RoadLevel level) => level == RoadLevel.Kerb ? RoadLevel.Carriageway : outer[Array.IndexOf(outer, level) - 1];
            foreach (RoadLevel level in outer)
            {
                var spans = new List<(double From, double To)>();
                foreach (RoadSpec r in roads)
                {
                    foreach (bool left in new[] { true, false })
                    {
                        double c = r.Extent(RoadLevel.Carriageway, left);
                        (double f, double t) = (r.Extent(Inner(level), left) - c, r.Extent(level, left) - c);
                        if (t - f > 1e-6 && !spans.Any(x => Math.Abs(x.From - f) < 1e-6 && Math.Abs(x.To - t) < 1e-6))
                        {
                            spans.Add((f, t));
                        }
                    }
                }

                foreach ((double from, double to) in spans)
                {
                    bool Has(RoadSpec r, bool left)
                    {
                        double c = r.Extent(RoadLevel.Carriageway, left);
                        return Math.Abs(r.Extent(Inner(level), left) - c - from) < 1e-6 && Math.Abs(r.Extent(level, left) - c - to) < 1e-6;
                    }

                    PathsD strips = Strips(roads, Has, (r, left) => r.Extent(Inner(level), left), (r, left) => r.Extent(level, left));
                    List<PathsD> next = fillets.Where(f => Touches(f, strips, from + 0.05)).ToList();
                    var zone = new PathsD(strips);
                    foreach (PathsD f in next)
                    {
                        zone.AddRange(FilletZone(f, to + 0.05, strips, surface, innerSurface, (from + to) / 2));
                    }

                    pieces[level].AddRange(Clipper.Intersect(Ring(from, to), Union(zone), FillRule.NonZero, Precision));
                }
            }

            PathsD carriageway = surface;
            PathsD kerb = Clipper.Difference(Union(pieces[RoadLevel.Kerb]), surface, FillRule.NonZero, Precision);
            PathsD toKerb = Clipper.Union(surface, kerb, FillRule.NonZero, Precision);
            PathsD bike = Clipper.Difference(Union(pieces[RoadLevel.Bike]), toKerb, FillRule.NonZero, Precision);
            PathsD toBike = Clipper.Union(toKerb, bike, FillRule.NonZero, Precision);
            PathsD walk = Clipper.Difference(Union(pieces[RoadLevel.Sidewalk]), toBike, FillRule.NonZero, Precision);
            PathsD toWalk = Clipper.Union(toBike, walk, FillRule.NonZero, Precision);
            PathsD edge = Clipper.Difference(Union(pieces[RoadLevel.Edge]), toWalk, FillRule.NonZero, Precision);

            // a bike lane that ends at a junction corner, where the road beyond has none, narrows to nothing over a few
            // metres and the sidewalk and edging follow it in, instead of ending square with a step
            if (TaperBikeEnds(roads, surface, ref bike, ref walk, ref edge))
            {
                toBike = Clipper.Union(toKerb, bike, FillRule.NonZero, Precision);
                toWalk = Clipper.Union(toBike, walk, FillRule.NonZero, Precision);
            }

            // driveways (garage ramps that start at a road): the kerb, bike lane, sidewalk and edging are opened over the
            // width of the driveway and the carriageway runs through the opening up to the ramp
            PathsD bikeBefore = bike;
            PathsD walkBefore = walk;
            var cuts = new PathsD();
            var onRamps = new PathsD();
            foreach (RoadDriveway dw in driveways ?? Enumerable.Empty<RoadDriveway>())
            {
                PathD? strip = DrivewayStrip(dw, roads, origin, out Vec2 roadDir);
                if (strip == null)
                {
                    continue;
                }

                var opening = new PathsD { strip };
                PathsD tab = opening;
                PathsD clear = opening;
                if (dw.Exclude.Count >= 3)
                {
                    var onRamp = new PathsD { Positive(dw.Exclude.Select(q => q - origin)) };
                    tab = Clipper.Difference(opening, onRamp, FillRule.NonZero, Precision);

                    // nothing of the road (kerb, bike lane, sidewalk, edging) lies on the ramp itself: a ramp at an
                    // angle to the road reaches into the sidewalk with its corner
                    clear = Clipper.Union(opening, onRamp, FillRule.NonZero, Precision);
                    onRamps.AddRange(onRamp);
                }

                kerb = Clipper.Difference(kerb, clear, FillRule.NonZero, Precision);
                bike = Clipper.Difference(bike, clear, FillRule.NonZero, Precision);
                walk = Clipper.Difference(walk, clear, FillRule.NonZero, Precision);
                edge = Clipper.Difference(edge, clear, FillRule.NonZero, Precision);
                carriageway = Clipper.Union(carriageway, tab, FillRule.NonZero, Precision);

                // the two corners where the driveway leaves the carriageway are rounded, within the kerb and sidewalk.
                // A driveway at an angle to the road gets a larger radius on its sharp side (the vehicle turns more
                // there), so the turn in and out runs smoothly at any angle
                PathsD beside = Clipper.Union(Clipper.Union(kerb, bike, FillRule.NonZero, Precision), Clipper.Union(walk, edge, FillRule.NonZero, Precision), FillRule.NonZero, Precision);
                double dr = Math.Max(DrivewayRadius, Math.Min(MaxDrivewayRadius, dw.Radius));
                PathsD CornerFill(double radius, double reach)
                {
                    PathsD near = Clipper.InflatePaths(opening, reach, JoinType.Round, EndType.Polygon, 2, Precision, 0.05);
                    PathsD c = Clipper.Difference(Close(carriageway, radius), carriageway, FillRule.NonZero, Precision);
                    c = Clipper.Intersect(Clipper.Intersect(c, near, FillRule.NonZero, Precision), beside, FillRule.NonZero, Precision);
                    return new PathsD(c.Where(x => Math.Abs(Clipper.Area(x)) > 0.02));
                }

                PathsD corners = CornerFill(dr, dr * 2.5);
                Vec2 ddir = dw.Direction.Normalized();
                double cosA = ddir.Dot(roadDir);
                double angle = Math.Acos(Math.Min(1, Math.Abs(cosA)));
                if (angle < 80 * Math.PI / 180)
                {
                    double sin = Math.Sin(Math.Max(angle, 20 * Math.PI / 180));
                    double ra = Math.Min(MaxDrivewayRadius, dr / (sin * sin));
                    double tangent = ra / Math.Tan(Math.Max(angle, 20 * Math.PI / 180) / 2);
                    PathsD sharp = CornerFill(ra, tangent + ra + 1.0);

                    // the sharp corner lies on the side the driveway leans towards
                    Vec2 lean = roadDir * Math.Sign(cosA);
                    Vec2 at = dw.Point - origin;
                    const double Far = 500;
                    PathD half = Positive(new[] { at - (ddir * Far), at - (ddir * Far) + (lean * Far), at + (ddir * Far) + (lean * Far), at + (ddir * Far) });
                    PathsD sharpSide = new PathsD { half };
                    corners = Clipper.Union(
                        Clipper.Difference(corners, sharpSide, FillRule.NonZero, Precision),
                        Clipper.Intersect(sharp, sharpSide, FillRule.NonZero, Precision),
                        FillRule.NonZero,
                        Precision);
                    corners = new PathsD(corners.Where(x => Math.Abs(Clipper.Area(x)) > 0.02));
                }

                cuts.AddRange(opening);
                cuts.AddRange(corners);
                if (corners.Count > 0)
                {
                    kerb = Clipper.Difference(kerb, corners, FillRule.NonZero, Precision);
                    bike = Clipper.Difference(bike, corners, FillRule.NonZero, Precision);
                    walk = Clipper.Difference(walk, corners, FillRule.NonZero, Precision);
                    edge = Clipper.Difference(edge, corners, FillRule.NonZero, Precision);
                    carriageway = Clipper.Union(carriageway, corners, FillRule.NonZero, Precision);
                }

                result.Driveways++;
            }

            // the rounded corners of a driveway never reach onto the ramp itself
            if (onRamps.Count > 0)
            {
                carriageway = Clipper.Difference(carriageway, Union(onRamps), FillRule.NonZero, Precision);
            }

            // where a driveway crosses a bike lane, the bike lane goes on across it at the level of the carriageway
            // (marked dark bordo, like an accessible ramp) and slopes down to it over 2 m on both sides, the kerb
            // beside it with it
            if (cuts.Count > 0 && bikeBefore.Count > 0)
            {
                PathsD cutArea = Union(cuts);
                PathsD across = Clipper.Intersect(bikeBefore, cutArea, FillRule.NonZero, Precision);
                if (onRamps.Count > 0)
                {
                    across = Clipper.Difference(across, Union(onRamps), FillRule.NonZero, Precision); // not on the ramp itself
                }

                across = new PathsD(across.Where(x => Math.Abs(Clipper.Area(x)) > 0.05));
                if (across.Count > 0)
                {
                    // the flat part ends square to the bike lane and the slopes run along it, 2 m on both sides: each
                    // is one even plane, at any angle of the driveway. The kerb beside the slopes is lowered with them.
                    var flat = new PathsD();
                    var reach = new PathsD();
                    foreach (PathD piece in across)
                    {
                        Vec2 c = new Vec2(piece.Average(v => v.x), piece.Average(v => v.y)); // local, like the road axes
                        Vec2 dir = LaneDirection(roads, c);
                        var side = new Vec2(-dir.Y, dir.X);
                        double t0 = piece.Min(v => (v.x * dir.X) + (v.y * dir.Y)), t1 = piece.Max(v => (v.x * dir.X) + (v.y * dir.Y));
                        double w0 = piece.Min(v => (v.x * side.X) + (v.y * side.Y)), w1 = piece.Max(v => (v.x * side.X) + (v.y * side.Y));
                        PathD Box(double ta, double tb, double wa, double wb) => Positive(new[]
                        {
                            (dir * ta) + (side * wa), (dir * tb) + (side * wa), (dir * tb) + (side * wb), (dir * ta) + (side * wb),
                        });
                        PathsD square = Clipper.Intersect(bikeBefore, new PathsD { Box(t0, t1, w0 - 0.05, w1 + 0.05) }, FillRule.NonZero, Precision);
                        if (onRamps.Count > 0)
                        {
                            square = Clipper.Difference(square, Union(onRamps), FillRule.NonZero, Precision);
                        }

                        foreach (PathD part in square.Where(x => Math.Abs(Clipper.Area(x)) > 0.05))
                        {
                            flat.Add(part);
                        }

                        reach.Add(Box(t0 - BikeRampLength, t1 + BikeRampLength, w0 - BikeRampLength, w1 + BikeRampLength));
                    }

                    flat = Union(flat);
                    reach = Union(reach);
                    PathsD slopeBike = Clipper.Difference(Clipper.Intersect(bike, reach, FillRule.NonZero, Precision), flat, FillRule.NonZero, Precision);
                    PathsD slopeKerb = Clipper.Intersect(kerb, reach, FillRule.NonZero, Precision);
                    bike = Clipper.Difference(Clipper.Difference(bike, reach, FillRule.NonZero, Precision), flat, FillRule.NonZero, Precision);
                    kerb = Clipper.Difference(kerb, reach, FillRule.NonZero, Precision);
                    carriageway = Clipper.Difference(carriageway, flat, FillRule.NonZero, Precision);

                    // the flat part and each slope are regions of their own, so each is one plane in 3D
                    result.BikeRamps.AddRange(Regions(flat, origin));
                    result.BikeRamps.AddRange(Regions(Union(slopeBike), origin));
                    result.KerbRamps.AddRange(Regions(Union(slopeKerb), origin));
                    var bases = new List<List<Vec2>>();
                    var baseDirs = new List<Vec2>();
                    foreach (PathD f in flat)
                    {
                        Vec2 c = new Vec2(f.Average(v => v.x), f.Average(v => v.y));
                        bases.Add(f.Select(v => new Vec2(v.x, v.y) + origin).ToList());
                        baseDirs.Add(LaneDirection(roads, c));
                    }

                    result.BikeRampBase.AddRange(bases);
                    result.BikeRampDirections.AddRange(baseDirs);
                }
            }

            // where a driveway opens the sidewalk, the sidewalk does not end with a step: on both sides it slopes down
            // to the carriageway in the opening over 2 m (7,5 %, an accessible ramp), the kerb beside it with it
            if (cuts.Count > 0 && walkBefore.Count > 0)
            {
                PathsD cutArea = Union(cuts);
                PathsD across = Clipper.Intersect(walkBefore, cutArea, FillRule.NonZero, Precision);
                if (onRamps.Count > 0)
                {
                    across = Clipper.Difference(across, Union(onRamps), FillRule.NonZero, Precision);
                }

                across = new PathsD(across.Where(x => Math.Abs(Clipper.Area(x)) > 0.05));
                var reachWalk = new PathsD();
                var reachKerb = new PathsD();
                foreach (PathD piece in across)
                {
                    Vec2 c = new Vec2(piece.Average(v => v.x), piece.Average(v => v.y));
                    Vec2 dir = LaneDirection(roads, c);
                    var side = new Vec2(-dir.Y, dir.X);
                    double t0 = piece.Min(v => (v.x * dir.X) + (v.y * dir.Y)), t1 = piece.Max(v => (v.x * dir.X) + (v.y * dir.Y));
                    double w0 = piece.Min(v => (v.x * side.X) + (v.y * side.Y)), w1 = piece.Max(v => (v.x * side.X) + (v.y * side.Y));
                    PathD Box(double ta, double tb, double wa, double wb) => Positive(new[]
                    {
                        (dir * ta) + (side * wa), (dir * tb) + (side * wa), (dir * tb) + (side * wb), (dir * ta) + (side * wb),
                    });
                    reachWalk.Add(Box(t0 - BikeRampLength, t1 + BikeRampLength, w0 - 0.05, w1 + 0.05));
                    // only the kerb right beside the sidewalk (a bike lane between them has its own slopes)
                    reachKerb.Add(Box(t0 - BikeRampLength, t1 + BikeRampLength, w0 - KerbReach, w1 + KerbReach));
                    result.WalkRampBase.Add(piece.Select(v => new Vec2(v.x, v.y) + origin).ToList());
                    result.WalkRampDirections.Add(dir);
                }

                if (across.Count > 0)
                {
                    reachWalk = Union(reachWalk);
                    reachKerb = Union(reachKerb);
                    PathsD slopeWalk = Clipper.Intersect(walk, reachWalk, FillRule.NonZero, Precision);
                    PathsD slopeKerb = Clipper.Intersect(kerb, reachKerb, FillRule.NonZero, Precision);
                    walk = Clipper.Difference(walk, reachWalk, FillRule.NonZero, Precision);
                    kerb = Clipper.Difference(kerb, reachKerb, FillRule.NonZero, Precision);

                    // each slope a region of its own, so it is one plane in 3D
                    result.WalkRamps.AddRange(Regions(Union(slopeWalk), origin));
                    result.WalkKerbRamps.AddRange(Regions(Union(slopeKerb), origin));
                }
            }

            // accessible kerb ramps (120 cm) only where the user wants them: at the ends of each pedestrian crossing and at
            // the ramp marks; the ramp lowers the kerb and slopes up to the sidewalk. A bike lane goes around the ramp
            // where the sidewalk has room for it.
            PathsD behindKerb = Clipper.Union(Clipper.Union(kerb, bike, FillRule.NonZero, Precision), walk, FillRule.NonZero, Precision);
            var bikeIslands = new PathsD();
            PathsD bikeOuter = new PathsD();
            if (walk.Count > 0)
            {
                PathsD done = new PathsD();
                PathsD bike0 = bike, walk0 = walk;
                void AddRamps(IEnumerable<RampPlace> found)
                {
                    foreach (RampPlace place in found)
                    {
                        if (Clipper.Intersect(new PathsD { place.Ramp }, done, FillRule.NonZero, Precision).Sum(q => Math.Abs(Clipper.Area(q))) > 0.1)
                        {
                            continue;
                        }

                        done.Add(place.Ramp);
                        RoadRampFrame f = place.Frame;
                        result.Ramps.Add(new RoadLoop(place.Ramp.Select(q => new Vec2(q.x, q.y) + origin).ToList(), place.Ramp.Select(_ => 0.0).ToList()));
                        result.RampFrames.Add(new RoadRampFrame(f.Foot + origin, f.Along, f.Inward, f.Depth, f.Width));
                        if (place.FromBike == null || place.ToBike == null)
                        {
                            continue;
                        }

                        // the bike lane moves outwards around the ramp: what it leaves becomes sidewalk, what it takes
                        // from the sidewalk becomes bike lane
                        PathsD toWalkPart = Clipper.Intersect(new PathsD { place.FromBike }, bike0, FillRule.NonZero, Precision);
                        PathsD toBikePart = Clipper.Intersect(new PathsD { place.ToBike }, walk0, FillRule.NonZero, Precision);
                        if (toWalkPart.Sum(q => Math.Abs(Clipper.Area(q))) < 0.05 || toBikePart.Sum(q => Math.Abs(Clipper.Area(q))) < 0.05)
                        {
                            continue;
                        }

                        bike = Clipper.Union(Clipper.Difference(bike, toWalkPart, FillRule.NonZero, Precision), toBikePart, FillRule.NonZero, Precision);
                        walk = Clipper.Union(Clipper.Difference(walk, toBikePart, FillRule.NonZero, Precision), toWalkPart, FillRule.NonZero, Precision);
                        bikeIslands.AddRange(toWalkPart);
                        bikeOuter.AddRange(toBikePart);
                        result.BikeDetours++;
                    }
                }

                int ci = 0;
                foreach (IReadOnlyList<Vec2> area in crossings ?? Enumerable.Empty<IReadOnlyList<Vec2>>())
                {
                    double rw = crossingRampWidths != null && ci < crossingRampWidths.Count && crossingRampWidths[ci] > RampWidth ? crossingRampWidths[ci] : RampWidth;
                    ci++;
                    if (area.Count >= 3)
                    {
                        AddRamps(RampsAt(area.Select(q => q - origin).ToList(), false, roads, behindKerb, walk0, rw));
                    }
                }

                foreach (Vec2 mark in rampMarks ?? Enumerable.Empty<Vec2>())
                {
                    AddRamps(RampsAt(new List<Vec2> { mark - origin }, true, roads, behindKerb, walk0, RampWidth));
                }

                if (bikeOuter.Count > 0)
                {
                    toBike = Clipper.Union(toBike, bikeOuter, FillRule.NonZero, Precision);
                }
            }

            // the ramps lower the kerb, bike lane and sidewalk: those surfaces leave them out
            PathsD rampArea = new PathsD(result.Ramps.Select(l => Positive(l.Points.Select(q => q - origin))));
            PathsD Lowered(PathsD band) => rampArea.Count == 0 ? band : Clipper.Difference(band, rampArea, FillRule.NonZero, Precision);

            // parking bays along the carriageway; the kerb behind them is lowered
            var noPark = new PathsD();
            foreach (IReadOnlyList<Vec2> area in noMarking ?? Enumerable.Empty<IReadOnlyList<Vec2>>())
            {
                if (area.Count >= 3)
                {
                    noPark.Add(Positive(area.Select(p => p - origin)));
                }
            }

            PathsD parkingKerb = Parking(roads, bands, result, origin, carriageway, Lowered(kerb), noPark, rampArea);
            if (parkingKerb.Count > 0)
            {
                kerb = Clipper.Difference(kerb, parkingKerb, FillRule.NonZero, Precision);
                result.ParkingKerbs.AddRange(Regions(parkingKerb, origin));
            }

            var region = new Dictionary<RoadLevel, PathsD>
            {
                [RoadLevel.Carriageway] = carriageway,
                [RoadLevel.Kerb] = Lowered(kerb),
                [RoadLevel.Bike] = Lowered(bike),
                [RoadLevel.Sidewalk] = Lowered(walk),
                [RoadLevel.Edge] = edge,
            };
            var outline = new Dictionary<RoadLevel, PathsD>
            {
                [RoadLevel.Carriageway] = carriageway,
                [RoadLevel.Kerb] = toKerb,
                [RoadLevel.Bike] = toBike,
                [RoadLevel.Sidewalk] = toWalk,
                [RoadLevel.Edge] = Clipper.Union(toWalk, edge, FillRule.NonZero, Precision),
            };

            foreach (RoadLevel level in (RoadLevel[])Enum.GetValues(typeof(RoadLevel)))
            {
                RawBand?.Invoke(level, region[level].Select(path => path.Select(q => new Vec2(q.x, q.y) + origin).ToList()).ToList());
                result.Bands[level] = Regions(region[level], origin);
                bool draw = level == RoadLevel.Carriageway || region[level].Count > 0;
                result.Outlines[level] = draw ? Open(outline[level]).Select(p => FitArcs(p, origin)).ToList() : new List<RoadLoop>();
            }

            // the inner edge of a bike lane that goes around a ramp
            foreach (PathD island in bikeIslands)
            {
                result.Outlines[RoadLevel.Bike].Add(new RoadLoop(island.Select(q => new Vec2(q.x, q.y) + origin).ToList(), island.Select(_ => 0.0).ToList()));
            }

            var gaps = new PathsD();
            foreach (IReadOnlyList<Vec2> area in noMarking ?? Enumerable.Empty<IReadOnlyList<Vec2>>())
            {
                if (area.Count >= 3)
                {
                    gaps.Add(Positive(area.Select(p => p - origin)));
                }
            }

            // hatched areas stop the lane lines, but not the lines along a median (they border the hatching)
            var hatchGaps = new PathsD();
            foreach (IReadOnlyList<Vec2> area in hatched ?? Enumerable.Empty<IReadOnlyList<Vec2>>())
            {
                if (area.Count >= 3)
                {
                    hatchGaps.Add(Positive(area.Select(p => p - origin)));
                }
            }

            for (int i = 0; i < roads.Count; i++)
            {
                Paint(roads, i, bands, result, origin, gaps, hatchGaps);
            }

            Furnish(roads, bands, result, origin, region[RoadLevel.Sidewalk], noPark, rampArea);
            return result;
        }

        // ------------------------------------------------------------------ parking, trees and lights

        /// <summary>
        /// A piece of the band beside a road between two stations and two offsets from its axis (metres, left
        /// positive), following the axis (every metre on bends).
        /// </summary>
        private static PathD Strip(RoadSpec r, bool left, double s0, double s1, double o0, double o1)
        {
            double sign = left ? 1 : -1;
            int n = Math.Max(1, (int)Math.Ceiling((s1 - s0) / 1.0));
            var near = new List<Vec2>();
            var far = new List<Vec2>();
            for (int k = 0; k <= n; k++)
            {
                double s = s0 + ((s1 - s0) * k / n);
                (Vec2 at, Vec2 dir) = PointAt(r.Axis, r.Closed, s);
                Vec2 nrm = dir.Perp() * sign;
                double pull = r.Shrink(s);
                near.Add(at + (nrm * (o0 - pull)));
                far.Add(at + (nrm * (o1 - pull)));
            }

            far.Reverse();
            return Positive(near.Concat(far));
        }

        private static double AreaOf(PathsD paths) => paths.Sum(x => Clipper.Area(x));

        /// <summary>
        /// Parking bays along the streets that have them (parallel 2,0 × 6,0 m, perpendicular 2,5 × 5,0 m): a bay is
        /// kept where it lies on the carriageway with the kerb running beside it, at least 5 m from other roads and
        /// pedestrian crossings and away from ramps and driveways (there the kerb is open). The bays are marked
        /// (the edge of the parking and a line between every two bays); returns the kerb behind them, to be lowered.
        /// </summary>
        private static PathsD Parking(List<RoadSpec> roads, Dictionary<RoadLevel, List<PathsD>> bands, RoadNetworkResult result, Vec2 origin,
            PathsD carriageway, PathsD kerb, PathsD crossings, PathsD rampArea)
        {
            var lowered = new PathsD();
            PathsD crossingZone = crossings.Count > 0 ? Clipper.InflatePaths(Union(crossings), ParkingClearance, JoinType.Miter, EndType.Polygon, 4, Precision) : new PathsD();
            PathsD rampZone = rampArea.Count > 0 ? Clipper.InflatePaths(Union(rampArea), 1.0, JoinType.Miter, EndType.Polygon, 4, Precision) : new PathsD();
            for (int i = 0; i < roads.Count; i++)
            {
                RoadSpec r = roads[i];
                if (r.ParkingLeft == RoadParking.None && r.ParkingRight == RoadParking.None)
                {
                    continue;
                }

                var others = new PathsD();
                for (int j = 0; j < roads.Count; j++)
                {
                    if (j != i)
                    {
                        others.AddRange(bands[RoadLevel.Carriageway][j]);
                    }
                }

                PathsD junction = others.Count > 0 ? Clipper.InflatePaths(Union(others), ParkingClearance, JoinType.Round, EndType.Polygon, 2, Precision, 0.05) : new PathsD();
                double length = Length(r.Axis, r.Closed);
                foreach (bool left in new[] { true, false })
                {
                    RoadParking kind = left ? r.ParkingLeft : r.ParkingRight;
                    if (kind == RoadParking.None)
                    {
                        continue;
                    }

                    double inner = left ? r.CarriagewayLeft : r.CarriagewayRight;
                    double outer = inner + r.ParkingDepth(left);
                    double bay = kind == RoadParking.Parallel ? RoadSpec.ParallelLength : RoadSpec.PerpendicularLength;
                    bool Free(PathD quad)
                    {
                        double a = Math.Abs(Clipper.Area(quad));
                        var q = new PathsD { quad };
                        if (a < 1e-6 || AreaOf(Clipper.Intersect(q, carriageway, FillRule.NonZero, Precision)) < 0.98 * a)
                        {
                            return false;
                        }

                        foreach (PathsD zone in new[] { junction, crossingZone, rampZone })
                        {
                            if (zone.Count > 0 && AreaOf(Clipper.Intersect(q, zone, FillRule.NonZero, Precision)) > 0.01)
                            {
                                return false;
                            }
                        }

                        return true;
                    }

                    // the kerb runs straight beside the bay (not a driveway, a ramp or a junction corner)
                    bool KerbBehind(double s0, double s1)
                    {
                        if (!r.Kerbs)
                        {
                            return true;
                        }

                        var strip = new PathsD { Strip(r, left, s0, s1, outer + 0.03, outer + RoadSpec.KerbWidth - 0.03) };
                        double a = AreaOf(strip);
                        return a > 1e-6 && AreaOf(Clipper.Intersect(strip, kerb, FillRule.NonZero, Precision)) >= 0.9 * a;
                    }

                    var runs = new List<(double From, double To, int Bays)>();
                    for (double s0 = 0; s0 + bay <= length + 1e-9; s0 += bay)
                    {
                        double s1 = s0 + bay;
                        if (!Free(Strip(r, left, s0 + 0.05, s1 - 0.05, inner + 0.05, outer - 0.05)) || !KerbBehind(s0, s1))
                        {
                            continue;
                        }

                        if (runs.Count > 0 && Math.Abs(runs[runs.Count - 1].To - s0) < 1e-6)
                        {
                            runs[runs.Count - 1] = (runs[runs.Count - 1].From, s1, runs[runs.Count - 1].Bays + 1);
                        }
                        else
                        {
                            runs.Add((s0, s1, 1));
                        }
                    }

                    double sign = left ? 1 : -1;
                    Vec2 At(double s, double o)
                    {
                        (Vec2 at, Vec2 dir) = PointAt(r.Axis, r.Closed, s);
                        return at + (dir.Perp() * (sign * (o - r.Shrink(s)))) + origin;
                    }

                    foreach ((double from, double to, int count) in runs)
                    {
                        result.ParkingBays += count;

                        // the edge of the parking along the lanes, and a line between every two bays (and at both ends)
                        int n = Math.Max(1, (int)Math.Ceiling((to - from) / 1.0));
                        var edge = new List<Vec2>();
                        for (int k = 0; k <= n; k++)
                        {
                            edge.Add(At(from + ((to - from) * k / n), inner));
                        }

                        result.Markings.Add(new RoadMarking(r.Id, edge, false) { Parking = true });
                        for (int b = 0; b <= count; b++)
                        {
                            double s = from + (b * bay);
                            result.Markings.Add(new RoadMarking(r.Id, new List<Vec2> { At(s, inner), At(s, outer) }, false) { Parking = true });
                        }

                        if (r.Kerbs)
                        {
                            lowered.Add(Strip(r, left, from, to, outer - 0.02, outer + RoadSpec.KerbWidth + 0.02));
                        }
                    }
                }
            }

            if (result.ParkingBays > 0)
            {
                result.Notes.Add("Parking uz ulice: " + result.ParkingBays + " mjesta (bez raskrsnica, prelaza, rampi i kolnih prilaza).");
            }

            return lowered.Count == 0 ? lowered : Clipper.Intersect(kerb, Union(lowered), FillRule.NonZero, Precision);
        }

        /// <summary>
        /// Trees and street lights along the sidewalks of the streets that have them, every so many metres: a light
        /// 0,5 m from the kerb with its arm towards the carriageway, a tree in the middle of the sidewalk (at least
        /// 2,0 m wide). None at the junctions (5 m), the pedestrian crossings, ramps and driveways; a tree not within
        /// 3 m of a light.
        /// </summary>
        private static void Furnish(List<RoadSpec> roads, Dictionary<RoadLevel, List<PathsD>> bands, RoadNetworkResult result, Vec2 origin,
            PathsD walk, PathsD crossings, PathsD rampArea)
        {
            if (!roads.Any(r => r.TreesLeft || r.TreesRight || r.LightsLeft || r.LightsRight) || walk.Count == 0)
            {
                return;
            }

            var blocked = new PathsD();
            if (crossings.Count > 0)
            {
                blocked.AddRange(Clipper.InflatePaths(Union(crossings), 2.0, JoinType.Miter, EndType.Polygon, 4, Precision));
            }

            var low = new PathsD(rampArea);
            low.AddRange(result.WalkRamps.Concat(result.BikeRamps).Select(x => Positive(x.Outer.Points.Select(q => q - origin))));
            if (low.Count > 0)
            {
                blocked.AddRange(Clipper.InflatePaths(Union(low), 1.0, JoinType.Miter, EndType.Polygon, 4, Precision));
            }

            blocked = Union(blocked);
            PathsD walkLight = Clipper.InflatePaths(walk, -0.3, JoinType.Miter, EndType.Polygon, 4, Precision);
            PathsD walkTree = Clipper.InflatePaths(walk, -0.6, JoinType.Miter, EndType.Polygon, 4, Precision);
            var lights = new List<Vec2>();
            for (int pass = 0; pass < 2; pass++)
            {
                bool light = pass == 0;
                for (int i = 0; i < roads.Count; i++)
                {
                    RoadSpec r = roads[i];
                    var others = new PathsD();
                    for (int j = 0; j < roads.Count; j++)
                    {
                        if (j != i)
                        {
                            others.AddRange(bands[RoadLevel.Carriageway][j]);
                        }
                    }

                    PathsD junction = others.Count > 0 ? Clipper.InflatePaths(Union(others), ParkingClearance, JoinType.Round, EndType.Polygon, 2, Precision, 0.05) : new PathsD();
                    double length = Length(r.Axis, r.Closed);
                    foreach (bool left in new[] { true, false })
                    {
                        bool wanted = light ? (left ? r.LightsLeft : r.LightsRight) : (left ? r.TreesLeft : r.TreesRight);
                        if (!wanted)
                        {
                            continue;
                        }

                        double sw = left ? r.SidewalkLeft : r.SidewalkRight;
                        string side = left ? "lijevo" : "desno";
                        if (sw < (light ? LightSidewalk : TreeSidewalk) - 1e-9)
                        {
                            result.Notes.Add(r.DisplayName + ": trotoar " + side + " je uži od " + Fmt(light ? LightSidewalk : TreeSidewalk) + " m – " + (light ? "rasvjeta" : "drvored") + " nije postavljen" + (light ? "a" : "") + ".");
                            continue;
                        }

                        double from = r.Extent(RoadLevel.Bike, left);
                        double offset = light ? from + 0.5 : from + (sw / 2);
                        double spacing = light ? r.LightSpacing : r.TreeSpacing;
                        double sign = left ? 1 : -1;
                        for (double s = spacing / 2; s <= length - 1e-9; s += spacing)
                        {
                            (Vec2 at, Vec2 dir) = PointAt(r.Axis, r.Closed, s);
                            Vec2 nrm = dir.Perp() * sign;
                            Vec2 p = at + (nrm * (offset - r.Shrink(s)));
                            if (!Inside(p, light ? walkLight : walkTree) || Inside(p, junction) || Inside(p, blocked))
                            {
                                continue;
                            }

                            if (light)
                            {
                                lights.Add(p);
                                result.Furniture.Add(new RoadFurniture(r.Id, LightType, p + origin, (-nrm).Angle));
                            }
                            else if (lights.All(q => q.DistanceTo(p) >= 3.0))
                            {
                                result.Furniture.Add(new RoadFurniture(r.Id, TreeType, p + origin, dir.Angle));
                            }
                        }
                    }
                }
            }

            int nt = result.Furniture.Count(f => f.TypeId == TreeType), nl = result.Furniture.Count(f => f.TypeId == LightType);
            if (nt + nl > 0)
            {
                result.Notes.Add("Uz trotoare: " + nt + " stabala i " + nl + " rasvjetnih stubova.");
            }
        }

        // ------------------------------------------------------------------ joining

        /// <summary>
        /// An axis that ends near another road (pointing at it, within its width plus 3 m) is extended to that road's
        /// axis, so a side street drawn up to the kerb or a little short still joins the main road.
        /// </summary>
        private static void JoinEnds(List<RoadSpec> roads, List<string> notes)
        {
            for (int i = 0; i < roads.Count; i++)
            {
                RoadSpec r = roads[i];
                if (r.Closed)
                {
                    continue;
                }

                foreach (bool atStart in new[] { true, false })
                {
                    List<Vec2> a = r.Axis;
                    Vec2 end = atStart ? a[0] : a[a.Count - 1];
                    Vec2 prev = atStart ? a[1] : a[a.Count - 2];
                    Vec2 dir = (end - prev).Normalized();
                    double best = double.MaxValue;
                    Vec2 hit = end;
                    RoadSpec? target = null;
                    for (int j = 0; j < roads.Count; j++)
                    {
                        if (j == i)
                        {
                            continue;
                        }

                        RoadSpec o = roads[j];
                        double reach = Math.Max(o.Extent(RoadLevel.Bike, true), o.Extent(RoadLevel.Bike, false)) + 3.0;
                        int segs = o.Closed ? o.Axis.Count : o.Axis.Count - 1;
                        for (int s = 0; s < segs; s++)
                        {
                            Vec2 p = o.Axis[s], q = o.Axis[(s + 1) % o.Axis.Count];
                            double? t = RaySegment(end, dir, p, q);
                            if (t.HasValue && t.Value > 1e-6 && t.Value <= reach && t.Value < best)
                            {
                                best = t.Value;
                                hit = end + (dir * t.Value);
                                target = o;
                            }
                        }
                    }

                    if (target != null)
                    {
                        if (atStart)
                        {
                            a[0] = hit;
                        }
                        else
                        {
                            a[a.Count - 1] = hit;
                        }

                        notes.Add("Cesta " + r.DisplayName + " je produžena " + Fmt(best) + " m do osovine ceste " + target.DisplayName + ".");
                    }
                }
            }
        }

        /// <summary>
        /// Two roads that meet end to end at an angle (a street continued by another one) get a bend like the bend of
        /// one street: each axis ends on half of the arc, so the kerbs and every edge of the cross-section run smoothly
        /// through the joint and both roads end square on the same line.
        /// </summary>
        private static void JoinCorners(List<RoadSpec> roads)
        {
            const double Snap = 0.25;
            var ends = new List<(RoadSpec Road, bool AtStart)>();
            foreach (RoadSpec r in roads.Where(r => !r.Closed && r.Axis.Count >= 2))
            {
                ends.Add((r, true));
                ends.Add((r, false));
            }

            Vec2 End(RoadSpec r, bool atStart) => atStart ? r.Axis[0] : r.Axis[r.Axis.Count - 1];
            Vec2 Prev(RoadSpec r, bool atStart) => atStart ? r.Axis[1] : r.Axis[r.Axis.Count - 2];
            var used = new HashSet<(RoadSpec, bool)>();
            for (int i = 0; i < ends.Count; i++)
            {
                (RoadSpec a, bool aStart) = ends[i];
                if (used.Contains(ends[i]))
                {
                    continue;
                }

                Vec2 joint = End(a, aStart);
                var here = ends.Where(e => End(e.Road, e.AtStart).DistanceTo(joint) <= Snap).ToList();
                if (here.Count != 2 || here[0].Road == here[1].Road)
                {
                    continue;
                }

                (RoadSpec b, bool bStart) = here.First(e => e.Road != a);

                // no third road through the joint
                bool third = false;
                foreach (RoadSpec o in roads)
                {
                    if (o == a || o == b)
                    {
                        continue;
                    }

                    double reach = Math.Max(o.Extent(RoadLevel.Edge, true), o.Extent(RoadLevel.Edge, false)) + Math.Max(a.Extent(RoadLevel.Edge, true), a.Extent(RoadLevel.Edge, false));
                    int segs = o.Closed ? o.Axis.Count : o.Axis.Count - 1;
                    for (int k = 0; k < segs && !third; k++)
                    {
                        Vec2 p = o.Axis[k], q = o.Axis[(k + 1) % o.Axis.Count];
                        Vec2 pq = q - p;
                        double l2 = pq.Dot(pq);
                        double t = l2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, (joint - p).Dot(pq) / l2));
                        third = (p + (pq * t)).DistanceTo(joint) < reach;
                    }
                }

                if (third)
                {
                    continue;
                }

                joint = (End(a, aStart) + End(b, bStart)) * 0.5;
                Vec2 pa = Prev(a, aStart), pb = Prev(b, bStart);
                double la = pa.DistanceTo(joint), lb = pb.DistanceTo(joint);
                if (la < 0.5 || lb < 0.5)
                {
                    continue;
                }

                Vec2 din = (joint - pa).Normalized(), dout = (pb - joint).Normalized();
                double turn = Math.Atan2(din.Cross(dout), din.Dot(dout));
                if (Math.Abs(turn) < 0.5 * Math.PI / 180 || Math.Abs(turn) > 150 * Math.PI / 180)
                {
                    continue;
                }

                // the inner side of the bend, in each road's own direction (a arrives at the joint, b leaves it)
                bool leftTurn = turn > 0;
                bool aInnerLeft = leftTurn != aStart, bInnerLeft = leftTurn == bStart;
                double radius = Math.Max(AxisRadius(a, aInnerLeft), AxisRadius(b, bInnerLeft));
                double tangent = radius * Math.Tan(Math.Abs(turn) / 2);
                double room = Math.Min(a.Axis.Count == 2 ? la * 0.9 : la * 0.5, b.Axis.Count == 2 ? lb * 0.9 : lb * 0.5);
                if (tangent > room)
                {
                    tangent = room;
                    radius = tangent / Math.Tan(Math.Abs(turn) / 2);
                }

                if (radius < 0.5)
                {
                    continue;
                }

                double sign = leftTurn ? 1 : -1;
                Vec2 t1 = joint - (din * tangent);
                Vec2 centre = t1 + (din.Perp() * (sign * radius));
                double a0 = Math.Atan2(t1.Y - centre.Y, t1.X - centre.X);
                Vec2 At(double f) => centre + (new Vec2(Math.Cos(a0 + (turn * f)), Math.Sin(a0 + (turn * f))) * radius);
                Vec2 mid = At(0.5);
                Vec2 tan = new Vec2(Math.Cos(a0 + (turn * 0.5)), Math.Sin(a0 + (turn * 0.5))).Perp() * sign;
                int steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(turn) / 2 / (Math.PI / 90)));
                const double Stub = 0.05;

                // first half for a (towards the joint), second half for b (away from it); both end square at the middle
                var first = new List<Vec2>();
                var second = new List<Vec2>();
                for (int k = 0; k < steps; k++)
                {
                    Vec2 p = At(0.5 * k / steps), q = At(1 - (0.5 * k / steps));
                    if (p.DistanceTo(mid) > 2 * Stub)
                    {
                        first.Add(p);
                        second.Add(q);
                    }
                }

                first.Add(mid - (tan * Stub));
                first.Add(mid);
                second.Add(mid + (tan * Stub));
                second.Add(mid);
                second.Reverse(); // mid ... t2

                void Apply(RoadSpec r, bool atStart, List<Vec2> towardsJoint)
                {
                    // the vertices drawn so far stay the corners that get rounded; the arc is final
                    r.Corners ??= r.Axis.Skip(1).Take(r.Axis.Count - 2).ToList();
                    if (atStart)
                    {
                        r.Axis.RemoveAt(0);
                        r.Axis.InsertRange(0, Enumerable.Reverse(towardsJoint));
                    }
                    else
                    {
                        r.Axis.RemoveAt(r.Axis.Count - 1);
                        r.Axis.AddRange(towardsJoint);
                    }
                }

                Apply(a, aStart, first);
                Apply(b, bStart, Enumerable.Reverse(second).ToList());
                used.Add((a, aStart));
                used.Add((b, bStart));
            }
        }

        private static double? RaySegment(Vec2 o, Vec2 d, Vec2 p, Vec2 q)
        {
            Vec2 e = q - p;
            double den = d.Cross(e);
            if (Math.Abs(den) < 1e-12)
            {
                return null;
            }

            Vec2 w = p - o;
            double t = w.Cross(e) / den;
            double u = w.Cross(d) / den;
            return u >= -1e-9 && u <= 1 + 1e-9 ? t : (double?)null;
        }

        // ------------------------------------------------------------------ bands and closing

        /// <summary>
        /// Area within <paramref name="left"/> metres left and <paramref name="right"/> metres right of the axis, square
        /// ends: the polygon between the two offset lines (mitred joints), so curved edges are clean offsets of the
        /// axis without the small dents that pieces per segment leave.
        /// </summary>
        internal static PathsD Band(List<Vec2> axis, bool closed, double left, double right)
        {
            if (axis.Count < 2 || left + right < 1e-9)
            {
                return new PathsD();
            }

            if (!closed)
            {
                List<Vec2> l = OffsetLine(axis, false, left);
                List<Vec2> r = OffsetLine(axis, false, -right);
                r.Reverse();
                var poly = new PathD(l.Concat(r).Select(p => new PointD(p.X, p.Y)));
                if (Clipper.Area(poly) < 0)
                {
                    poly.Reverse();
                }

                // inverted lobes (an offset larger than the radius on the inside of a tight bend) are left out
                return Clipper.BooleanOp(ClipType.Union, new PathsD { poly }, null, FillRule.Positive, Precision);
            }

            List<Vec2> outer = OffsetLine(axis, true, left);
            List<Vec2> inner = OffsetLine(axis, true, -right);
            outer.RemoveAt(outer.Count - 1);
            inner.RemoveAt(inner.Count - 1);
            PathsD a = Clipper.BooleanOp(ClipType.Union, new PathsD { Positive(outer) }, null, FillRule.Positive, Precision);
            PathsD b = Clipper.BooleanOp(ClipType.Union, new PathsD { Positive(inner) }, null, FillRule.Positive, Precision);
            return Clipper.BooleanOp(ClipType.Xor, a, b, FillRule.NonZero, Precision);
        }

        /// <summary>
        /// The band of a road between offsets from its axis; where the median of the road ends, every offset is pulled
        /// towards the axis by <see cref="RoadSpec.Shrink"/> (the lanes of both directions come together).
        /// </summary>
        internal static PathsD RoadBand(RoadSpec r, double left, double right)
        {
            if (double.IsInfinity(r.TaperFrom) || r.Closed)
            {
                return Band(r.Axis, r.Closed, left, right);
            }

            double[] st = Stations(r.Axis);
            List<Vec2> l = OffsetLine(r.Axis, false, i => left > 1e-9 ? Math.Max(0, left - r.Shrink(st[i])) : 0);
            List<Vec2> rr = OffsetLine(r.Axis, false, i => right > 1e-9 ? -Math.Max(0, right - r.Shrink(st[i])) : 0);
            rr.Reverse();
            var poly = new PathD(l.Concat(rr).Select(p => new PointD(p.X, p.Y)));
            if (Clipper.Area(poly) < 0)
            {
                poly.Reverse();
            }

            return Clipper.BooleanOp(ClipType.Union, new PathsD { poly }, null, FillRule.Positive, Precision);
        }

        /// <summary>Distance along the axis of each of its vertices.</summary>
        internal static double[] Stations(IReadOnlyList<Vec2> axis)
        {
            var st = new double[axis.Count];
            for (int i = 1; i < axis.Count; i++)
            {
                st[i] = st[i - 1] + axis[i].DistanceTo(axis[i - 1]);
            }

            return st;
        }

        /// <summary>The open axis with a vertex at the station (unchanged when one is already within 1 mm).</summary>
        internal static List<Vec2> InsertStation(List<Vec2> axis, double station)
        {
            double s = 0;
            for (int i = 1; i < axis.Count; i++)
            {
                double l = axis[i].DistanceTo(axis[i - 1]);
                if (station <= s + l + 1e-9)
                {
                    double t = station - s;
                    if (t < 1e-3 || l - t < 1e-3)
                    {
                        return axis;
                    }

                    var copy = new List<Vec2>(axis);
                    copy.Insert(i, axis[i - 1] + ((axis[i] - axis[i - 1]) * (t / l)));
                    return copy;
                }

                s += l;
            }

            return axis;
        }

        private static PathsD Union(PathsD paths) => Clipper.BooleanOp(ClipType.Union, paths, null, FillRule.NonZero, Precision);

        private static PathD Positive(IEnumerable<Vec2> pts)
        {
            var path = new PathD(pts.Select(p => new PointD(p.X, p.Y)));
            if (Clipper.Area(path) < 0)
            {
                path.Reverse();
            }

            return path;
        }

        /// <summary>Rounds every inner (concave) corner with <paramref name="r"/>; outer corners and straight edges stay as they are.</summary>
        internal static PathsD Close(PathsD shape, double r)
        {
            if (r < 0.05 || shape.Count == 0)
            {
                return shape;
            }

            PathsD grown = Clipper.InflatePaths(shape, r, JoinType.Miter, EndType.Polygon, 10, Precision);
            return Clipper.InflatePaths(grown, -r, JoinType.Round, EndType.Polygon, 2, Precision, ArcTolerance);
        }

        /// <summary>
        /// Smallest radius of the corners where a driveway leaves the carriageway: the arc that cuts 1,00 m off both
        /// edges of a right corner (the arc in a 1,00 × 1,00 m chamfer at 45°).
        /// </summary>
        public const double DrivewayRadius = 1.0;

        /// <summary>Length over which a bike lane slopes down to a driveway that crosses it.</summary>
        public const double BikeRampLength = 2.0;

        /// <summary>No parking bay, tree or light this close to another road, a pedestrian crossing (m).</summary>
        public const double ParkingClearance = 5.0;

        /// <summary>Height of the kerb behind parking bays above the carriageway (a lowered kerb, m).</summary>
        public const double ParkingKerbHeight = 0.06;

        public const string TreeType = "landscape.tree_deciduous";

        public const string LightType = "lighting.street_light";

        /// <summary>Least sidewalk width for a row of trees (m), and for street lights.</summary>
        public const double TreeSidewalk = 2.0;

        public const double LightSidewalk = 1.0;

        /// <summary>How far beside a lowered sidewalk its kerb is looked for (the kerb is narrower).</summary>
        private const double KerbReach = 0.5;

        /// <summary>
        /// How far behind the outer edge of a road a garage ramp may start and still be joined to it (a front yard):
        /// the driveway is paved from the carriageway up to the ramp.
        /// </summary>
        public const double MaxDrivewayGap = 8.0;

        /// <summary>Length over which a bike lane that ends at a junction corner narrows to nothing.</summary>
        public const double BikeTaperLength = 6.0;

        [ThreadStatic]
        private static Action<RoadLevel, List<List<Vec2>>>? rawBand;

        /// <summary>For checks: receives each band before its arcs are fitted (world coordinates), on this thread.</summary>
        public static Action<RoadLevel, List<List<Vec2>>>? RawBand
        {
            get => rawBand;
            set => rawBand = value;
        }

        public const double MaxDrivewayRadius = 10.0;

        /// <summary>Width of an accessible kerb ramp along the kerb.</summary>
        public const double RampWidth = 1.2;

        /// <summary>Flare on each side of the lowered kerb, where the kerb rises back to its height (at the kerb line).</summary>
        public const double RampFlare = 0.8;

        /// <summary>The same at the back of the ramp.</summary>
        public const double RampBackFlare = 0.65;

        /// <summary>Largest depth a ramp may cut into the sidewalk.</summary>
        public const double RampMaxCut = 1.0;

        /// <summary>Sidewalk width that must stay beside a bike lane that goes around a ramp.</summary>
        public const double MinWalkBesideDetour = 0.9;

        /// <summary>
        /// How deep an accessible ramp cuts into a sidewalk of a given width: 0,40 m for a sidewalk up to 1,20 m, 5 cm more
        /// for every 10 cm of width over 1,20 m, never more than 1,00 m (nor more than the sidewalk itself).
        /// </summary>
        public static double RampCut(double sidewalk)
        {
            if (sidewalk <= 1.2 + 1e-9)
            {
                return Math.Max(0, Math.Min(0.40, sidewalk));
            }

            int steps = (int)Math.Floor(((sidewalk - 1.2) / 0.10) + 1e-6);
            return Math.Min(RampMaxCut, 0.40 + (0.05 * steps));
        }

        /// <summary>A ramp with its place on the kerb line and, where the bike lane goes around it, the two areas that change hands.</summary>
        private sealed class RampPlace
        {
            public RampPlace(PathD ramp, RoadRampFrame frame, PathD? fromBike, PathD? toBike)
            {
                Ramp = ramp;
                Frame = frame;
                FromBike = fromBike;
                ToBike = toBike;
            }

            public PathD Ramp { get; }

            public RoadRampFrame Frame { get; }

            /// <summary>Between the old and the new inner edge of the bike lane (becomes sidewalk).</summary>
            public PathD? FromBike { get; }

            /// <summary>Between the old and the new outer edge of the bike lane (becomes bike lane).</summary>
            public PathD? ToBike { get; }
        }

        /// <summary>
        /// Ramps at the two ends of a pedestrian crossing (or at a ramp mark): across the kerb of the road the crossing
        /// lies on and into the sidewalk by <see cref="RampCut"/>, on the sides with a sidewalk. A bike lane between the
        /// kerb and the sidewalk goes gently around the ramp where the road is straight there and the sidewalk keeps
        /// <see cref="MinWalkBesideDetour"/>; else the ramp crosses the bike lane.
        /// </summary>
        private static IEnumerable<RampPlace> RampsAt(List<Vec2> area, bool mark, List<RoadSpec> roads, PathsD behindKerb, PathsD walk, double width)
        {
            Vec2 c = new Vec2(area.Average(q => q.X), area.Average(q => q.Y));
            RoadSpec? road = null;
            Vec2 foot = c, along = new Vec2(1, 0), segA = c, segB = c;
            double best = double.MaxValue;
            foreach (RoadSpec r in roads)
            {
                int m = r.Axis.Count;
                for (int i = 0; i < (r.Closed ? m : m - 1); i++)
                {
                    Vec2 a = r.Axis[i], b = r.Axis[(i + 1) % m];
                    Vec2 ab = b - a;
                    double l2 = ab.Dot(ab);
                    if (l2 < 1e-12)
                    {
                        continue;
                    }

                    double t = Math.Max(0, Math.Min(1, (c - a).Dot(ab) / l2));
                    Vec2 f = a + (ab * t);
                    double d = f.DistanceTo(c);
                    if (d < best)
                    {
                        best = d;
                        foot = f;
                        along = ab.Normalized();
                        road = r;
                        segA = a;
                        segB = b;
                    }
                }
            }

            if (road == null)
            {
                yield break;
            }

            Vec2 across = along.Perp();
            int at = (c - foot).Dot(across) >= 0 ? 1 : -1;
            double reachOut = mark ? Math.Max(road.Extent(RoadLevel.Edge, at > 0), road.Extent(RoadLevel.Carriageway, at > 0)) + 0.5 : road.Extent(RoadLevel.Carriageway, at > 0);
            if (best > Math.Max(reachOut, Math.Max(road.Extent(RoadLevel.Carriageway, true), road.Extent(RoadLevel.Carriageway, false))))
            {
                yield break;
            }

            // a mark behind the kerb line: only that side
            bool oneSide = mark && best > road.Extent(RoadLevel.Carriageway, at > 0) - 0.05;
            foreach (int side in oneSide ? new[] { at } : new[] { 1, -1 })
            {
                bool left = side > 0;
                double kerbLine = road.Extent(RoadLevel.Carriageway, left);
                double outer = Math.Max(road.Extent(RoadLevel.Edge, left), kerbLine) + 0.5;
                Vec2 s0 = foot + (across * (side * (kerbLine - 0.01)));
                Vec2 s1 = foot + (across * (side * outer));
                Vec2 h = along * (width / 2);
                var rect = new[] { s0 - h, s0 + h, s1 + h, s1 - h };
                PathsD reach = Clipper.Intersect(new PathsD { Positive(rect) }, behindKerb, FillRule.NonZero, Precision);
                if (Clipper.Intersect(reach, walk, FillRule.NonZero, Precision).Sum(q => Math.Abs(Clipper.Area(q))) < 0.1)
                {
                    continue;
                }

                double kw = road.Extent(RoadLevel.Kerb, left) - kerbLine;
                double bw = road.Extent(RoadLevel.Bike, left) - road.Extent(RoadLevel.Kerb, left);
                double ww = road.Extent(RoadLevel.Sidewalk, left) - road.Extent(RoadLevel.Bike, left);
                if (ww < 0.5)
                {
                    continue;
                }

                // footprint like a dropped kerb with flares: the lowered kerb, 0,80 m of flare on both sides at the
                // kerb, narrowing a little towards the back
                double cut = RampCut(ww);
                double front = (width / 2) + RampFlare, back = (width / 2) + RampBackFlare;

                // the bike lane goes around: full shift beside the ramp, eased in and out over a gentle length
                double u0 = front + 0.3, ease = Math.Max(2.5, 6 * cut), u1 = u0 + ease;
                bool around = bw > 0.01 && ww - cut >= MinWalkBesideDetour - 1e-9
                    && (foot - segA).Dot(along) >= u1 && (segB - foot).Dot(along) >= u1;
                double depth = kw + (around ? 0 : bw) + cut;

                Vec2 inward = across * side;
                Vec2 k0 = foot + (inward * kerbLine);
                var shape = new[]
                {
                    k0 - (along * front) - (inward * 0.01), k0 + (along * front) - (inward * 0.01),
                    k0 + (along * back) + (inward * depth), k0 - (along * back) + (inward * depth),
                };
                PathsD ramp = Clipper.Intersect(new PathsD { Positive(shape) }, behindKerb, FillRule.NonZero, Precision);

                PathD? fromBike = null, toBike = null;
                if (around)
                {
                    double Shift(double u)
                    {
                        double t = (Math.Abs(u) - u0) / ease;
                        return t <= 0 ? cut : t >= 1 ? 0 : cut * (1 + Math.Cos(Math.PI * t)) / 2;
                    }

                    var us = new List<double>();
                    for (double u = -u1; u < u1 - 1e-9; u += 0.1)
                    {
                        us.Add(u);
                    }

                    us.Add(u1);
                    PathD Lens(double v0)
                    {
                        // from 3 cm below the old edge (so the old boundary itself is the lower side) up to the shifted edge
                        var pts = new List<Vec2> { k0 + (along * -u1) + (inward * (v0 - 0.03)), k0 + (along * u1) + (inward * (v0 - 0.03)) };
                        for (int i = us.Count - 1; i >= 0; i--)
                        {
                            pts.Add(k0 + (along * us[i]) + (inward * (v0 + Shift(us[i]))));
                        }

                        return Positive(pts);
                    }

                    fromBike = Lens(kw);
                    toBike = Lens(kw + bw);
                }

                Vec2 probe = foot + (across * (side * (kerbLine + 0.07)));
                foreach (PathD piece in ramp.Where(q => Clipper.Area(q) > 0.05))
                {
                    if (Clipper.PointInPolygon(new PointD(probe.X, probe.Y), piece) != PointInPolygonResult.IsOutside)
                    {
                        yield return new RampPlace(piece, new RoadRampFrame(k0, along, inward, depth, width), fromBike, toBike);
                    }
                }
            }
        }

        /// <summary>
        /// The strip of a driveway across the side of the nearest road: from the kerb line out past the outer edge (and
        /// up to the point the driveway starts at), as wide as the driveway. Null when no road is beside it.
        /// </summary>
        private static PathD? DrivewayStrip(RoadDriveway dw, List<RoadSpec> roads, Vec2 origin, out Vec2 roadDirection)
        {
            roadDirection = new Vec2(1, 0);
            Vec2 p = dw.Point - origin;
            RoadSpec? road = null;
            Vec2 foot = p, along = new Vec2(1, 0);
            double best = double.MaxValue;
            foreach (RoadSpec r in roads)
            {
                int m = r.Axis.Count;
                for (int i = 0; i < (r.Closed ? m : m - 1); i++)
                {
                    Vec2 a = r.Axis[i], b = r.Axis[(i + 1) % m];
                    Vec2 ab = b - a;
                    double l2 = ab.Dot(ab);
                    if (l2 < 1e-12)
                    {
                        continue;
                    }

                    double t = (p - a).Dot(ab) / l2;
                    if (t < 0 || t > 1)
                    {
                        continue; // beside the road, not beyond its end
                    }

                    Vec2 f = a + (ab * t);
                    double d = f.DistanceTo(p);
                    if (d < best)
                    {
                        (best, foot, along, road) = (d, f, ab.Normalized(), r);
                    }
                }
            }

            if (road == null)
            {
                return null;
            }

            Vec2 normal = along.Perp();
            bool left = (p - foot).Dot(normal) >= 0;
            if (!left)
            {
                normal = -normal;
            }

            double kerbLine = road.Extent(RoadLevel.Carriageway, left), outer = road.Extent(RoadLevel.Edge, left);
            Vec2 dir = dw.Direction.Normalized();
            double cos = dir.Dot(normal);
            if (best > outer + MaxDrivewayGap || cos < 0.3)
            {
                return null; // too far, or not leading away from the road
            }

            // along the driveway: from just inside the kerb line to past the outer edge or the start of the driveway
            double from = (kerbLine - 0.02 - best) / cos, to = Math.Max((outer + 0.1 - best) / cos, 0.01);
            Vec2 side = dir.Perp() * (dw.Width / 2);
            roadDirection = along;
            Vec2 s0 = p + (dir * from), s1 = p + (dir * to);
            return Positive(new[] { s0 - side, s1 - side, s1 + side, s0 + side });
        }

        /// <summary>Strips between two offsets from the axis on the road sides selected by <paramref name="has"/> (square ends).</summary>
        private static PathsD Strips(List<RoadSpec> roads, Func<RoadSpec, bool, bool> has, Func<RoadSpec, bool, double> from, Func<RoadSpec, bool, double> to)
        {
            var all = new PathsD();
            foreach (RoadSpec r in roads)
            {
                foreach (bool left in new[] { true, false })
                {
                    double a = from(r, left), b = to(r, left);
                    if (!has(r, left) || b - a < 1e-6)
                    {
                        continue;
                    }

                    // a little wider than the ring it selects, so its edges never run along the ring's edges
                    a = Math.Max(0, a - 0.05);
                    b += 0.05;

                    PathsD outer = Union(RoadBand(r, left ? b : 0, left ? 0 : b));
                    PathsD inner = Union(RoadBand(r, left ? a : 0, left ? 0 : a));
                    all.AddRange(Clipper.Difference(outer, inner, FillRule.NonZero, Precision));
                }
            }

            // closed by 2 cm, so two strips that end on the same line (roads joined end to end) leave no seam
            PathsD joined = Clipper.InflatePaths(Union(all), 0.02, JoinType.Miter, EndType.Polygon, 10, Precision);
            return Clipper.InflatePaths(joined, -0.02, JoinType.Miter, EndType.Polygon, 10, Precision);
        }

        private static bool Touches(PathsD piece, PathsD strips, double reach) =>
            strips.Count > 0 && Clipper.Intersect(Clipper.InflatePaths(piece, reach, JoinType.Round, EndType.Polygon, 2, Precision, 0.02), strips, FillRule.NonZero, Precision).Sum(p => Math.Abs(Clipper.Area(p))) > 1e-4;

        private static bool InsideAny(PathsD paths, Vec2 p)
        {
            int n = 0;
            var pt = new PointD(p.X, p.Y);
            foreach (PathD path in paths)
            {
                if (Clipper.PointInPolygon(pt, path) != PointInPolygonResult.IsOutside)
                {
                    n++;
                }
            }

            return (n & 1) == 1;
        }

        /// <summary>
        /// Where a ring of the cross-section may follow a corner fillet: around the fillet, grown by <paramref name="grow"/>,
        /// but cut square (radially) at an end of the corner arc where the road beyond does not have that ring, so the
        /// ring ends on the line where the arc ends instead of spilling along the other road.
        /// </summary>
        private static PathsD FilletZone(PathsD fillet, double grow, PathsD strips, PathsD surface, PathsD innerSurface, double mid)
        {
            PathsD zone = Clipper.InflatePaths(fillet, grow, JoinType.Round, EndType.Polygon, 2, Precision, 0.02);
            if (fillet.Count != 1 || fillet[0].Count < 6)
            {
                return zone;
            }

            // the corner arc: the vertices of the fillet on the edge of the surface (the others lie inside it)
            List<Vec2> ring = fillet[0].Select(q => new Vec2(q.x, q.y)).ToList();
            int n = ring.Count;
            bool[] onArc = ring.Select(q => !InsideAny(innerSurface, q)).ToArray();
            int start = -1, length = 0;
            for (int i = 0; i < n; i++)
            {
                if (!onArc[i] || onArc[(i + n - 1) % n])
                {
                    continue;
                }

                int l = 0;
                while (l < n && onArc[(i + l) % n])
                {
                    l++;
                }

                if (l > length)
                {
                    (start, length) = (i, l);
                }
            }

            if (start < 0 || length < 5)
            {
                return zone;
            }

            List<Vec2> arc = Enumerable.Range(0, length).Select(k => ring[(start + k) % n]).ToList();
            Vec2 a = arc[length / 4], b = arc[length / 2], c = arc[(3 * length) / 4];
            double d = 2 * ((a.X * (b.Y - c.Y)) + (b.X * (c.Y - a.Y)) + (c.X * (a.Y - b.Y)));
            if (Math.Abs(d) < 1e-9)
            {
                return zone;
            }

            double a2 = a.Dot(a), b2 = b.Dot(b), c2 = c.Dot(c);
            var centre = new Vec2(((a2 * (b.Y - c.Y)) + (b2 * (c.Y - a.Y)) + (c2 * (a.Y - b.Y))) / d, ((a2 * (c.X - b.X)) + (b2 * (a.X - c.X)) + (c2 * (b.X - a.X))) / d);
            double radius = centre.DistanceTo(b);
            if (radius > 200)
            {
                return zone;
            }

            List<Vec2> on = arc.Where(q => Math.Abs(q.DistanceTo(centre) - radius) < 0.01).ToList();
            if (on.Count < 3)
            {
                return zone;
            }

            // the exact ends of the arc are on the edge of the surface itself (the fillet piece is cut a little short)
            Vec2 e0 = on[0], e1 = on[on.Count - 1];
            foreach (PathD path in surface)
            {
                int m = path.Count, at = -1;
                double best = 0.05;
                for (int i = 0; i < m; i++)
                {
                    double dist = new Vec2(path[i].x, path[i].y).DistanceTo(b);
                    if (dist < best)
                    {
                        (best, at) = (dist, i);
                    }
                }

                if (at < 0)
                {
                    continue;
                }

                bool OnCircle(int i) => Math.Abs(new Vec2(path[((i % m) + m) % m].x, path[((i % m) + m) % m].y).DistanceTo(centre) - radius) < 0.005;
                int lo = at, hi = at;
                while (at - lo < m && OnCircle(lo - 1))
                {
                    lo--;
                }

                while (hi - at < m && OnCircle(hi + 1))
                {
                    hi++;
                }

                e0 = new Vec2(path[((lo % m) + m) % m].x, path[((lo % m) + m) % m].y);
                e1 = new Vec2(path[((hi % m) + m) % m].x, path[((hi % m) + m) % m].y);
                break;
            }

            foreach (Vec2 end in new[] { e0, e1 })
            {
                Vec2 dir = (end - centre).Normalized();
                double side = dir.Cross(b - centre) >= 0 ? 1 : -1;
                Vec2 perp = dir.Perp() * side;

                // just past the end of the arc, at the middle of the ring: inside a strip, the ring goes on along that road
                Vec2 past = end - (perp * 0.3);
                if (InsideAny(strips, past - (dir * Math.Min(mid, radius * 0.9))) || InsideAny(strips, past + (dir * mid)))
                {
                    continue;
                }

                const double Far = 1000;
                var half = new[] { centre - (dir * Far), centre + (dir * Far), centre + (dir * Far) + (perp * Far), centre - (dir * Far) + (perp * Far) };
                zone = Clipper.Intersect(zone, new PathsD { Positive(half) }, FillRule.NonZero, Precision);
            }

            return zone;
        }

        /// <summary>One rounded bend of an axis: vertices First..Last replaced by an arc from T1 to T2.</summary>
        internal sealed class BendArc
        {
            public int First { get; set; }

            public int Last { get; set; }

            public Vec2 T1 { get; set; }

            public Vec2 T2 { get; set; }

            public Vec2 Centre { get; set; }

            public double Radius { get; set; }

            /// <summary>Signed turn (positive: left, counter-clockwise).</summary>
            public double Turn { get; set; }

            public bool Fits { get; set; }
        }

        /// <summary>
        /// Plans the rounding of the bends of an axis. A bend gets the axis radius <paramref name="axisRadius"/>
        /// (by the inner side); where the points are too close for that (a curve drawn with several points), the
        /// neighbouring bends turning the same way are taken together and rounded with one arc.
        /// </summary>
        internal static (List<int> Keep, List<BendArc> Bends) PlanBends(IReadOnlyList<Vec2> all, bool closed, Func<int, bool> isCornerAll, Func<bool, double> axisRadius)
        {
            List<int> keep = Simplify(all, closed, i => (closed || (i > 0 && i < all.Count - 1)) && isCornerAll(i), BendTolerance);

            // a bend right before an open end whose last piece is too short for its radius (a stray last click) is
            // left out: the road ends straight instead of with a tight curl
            bool trimmed = true;
            while (!closed && trimmed && keep.Count > 2)
            {
                trimmed = false;
                foreach (bool atStart in new[] { true, false })
                {
                    if (keep.Count <= 2)
                    {
                        break;
                    }

                    int m = keep.Count;
                    int end = atStart ? keep[0] : keep[m - 1], v = atStart ? keep[1] : keep[m - 2], other = atStart ? keep[2] : keep[m - 3];
                    if (!isCornerAll(v))
                    {
                        continue;
                    }

                    Vec2 u1 = all[v] - all[other], u2 = all[end] - all[v];
                    if (u1.Length < 1e-9 || u2.Length < 1e-9)
                    {
                        continue;
                    }

                    double turn = Math.Atan2(u1.Cross(u2), u1.Dot(u2));
                    if (Math.Abs(turn) < 0.01)
                    {
                        continue;
                    }

                    bool turnLeft = atStart ? turn < 0 : turn > 0;
                    double need = axisRadius(turnLeft) * Math.Tan(Math.Abs(turn) / 2);
                    if (u2.Length * 0.98 < need * 0.5)
                    {
                        keep.RemoveAt(atStart ? 1 : m - 2);
                        trimmed = true;
                    }
                }
            }
            var a = keep.Select(i => all[i]).ToList();
            bool isCorner(int j) => isCornerAll(keep[j]);
            var list = new List<BendArc>();
            int n = a.Count;
            if (n < 3)
            {
                return (keep, list);
            }

            int W(int i) => ((i % n) + n) % n;
            bool Interior(int i) => closed || (i > 0 && i < n - 1);
            bool Bendable(int i) => Interior(i) && isCorner(i);
            double Turn(int i)
            {
                Vec2 u1 = a[i] - a[W(i - 1)], u2 = a[W(i + 1)] - a[i];
                if (u1.Length < 1e-9 || u2.Length < 1e-9)
                {
                    return 0;
                }

                return Math.Atan2(u1.Cross(u2), u1.Dot(u2));
            }

            bool IsBend(int i) => Bendable(i) && Math.Abs(Turn(i)) >= 0.01;

            BendArc? Make(int s, int e)
            {
                Vec2 pIn = a[W(s - 1)], pOut = a[W(e + 1)];
                Vec2 dIn = a[s] - pIn, dOut = pOut - a[e];
                if (dIn.Length < 1e-9 || dOut.Length < 1e-9)
                {
                    return null;
                }

                Vec2 uIn = dIn.Normalized(), uOut = dOut.Normalized();
                double turn = Math.Atan2(uIn.Cross(uOut), uIn.Dot(uOut));
                double th = Math.Abs(turn);
                if (th < 0.01 || th > Math.PI - 0.05)
                {
                    return null;
                }

                Vec2 v = a[s];
                if (e != s)
                {
                    double den = uIn.Cross(uOut);
                    v = a[s] + (uIn * ((a[e] - a[s]).Cross(uOut) / den));
                }

                double lenIn = (v - pIn).Dot(uIn), lenOut = (pOut - v).Dot(uOut);
                if (lenIn <= 1e-6 || lenOut <= 1e-6)
                {
                    return null;
                }

                bool left = turn > 0;
                double ra = axisRadius(left);
                double tan = Math.Tan(th / 2);
                double need = ra * tan;
                bool bendIn = IsBend(W(s - 1)) && W(s - 1) != e, bendOut = IsBend(W(e + 1)) && W(e + 1) != s;
                double availIn = lenIn * (bendIn ? 0.5 : 0.98);
                double availOut = lenOut * (bendOut ? 0.5 : 0.98);

                // in a chain of bends (a curve drawn with several points) every arc takes its whole share of the
                // segments, so the arcs meet and the road is one smooth curve instead of a rounded polygon
                // (only where the points are close compared with the radius; long sides keep the road radius)
                bool closeIn = bendIn && lenIn < 3 * ra, closeOut = bendOut && lenOut < 3 * ra;
                double smooth = closeIn && closeOut ? Math.Min(availIn, availOut) : closeIn ? availIn : closeOut ? availOut : 0;
                double t = Math.Min(Math.Max(need, smooth), Math.Min(availIn, availOut));
                double r = t / tan;
                Vec2 t1 = v - (uIn * t);
                return new BendArc
                {
                    First = s,
                    Last = e,
                    T1 = t1,
                    T2 = v + (uOut * t),
                    Centre = t1 + ((left ? uIn.Perp() : -uIn.Perp()) * r),
                    Radius = r,
                    Turn = turn,
                    Fits = need <= Math.Min(availIn, availOut) + 1e-9,
                };
            }

            int i = 0;
            while (i < n)
            {
                double ti = Bendable(i) ? Turn(i) : 0;
                if (Math.Abs(ti) < 0.01)
                {
                    i++;
                    continue;
                }

                BendArc? best = Make(i, i);
                int e = i;
                double total = ti;
                while ((best == null || !best.Fits) && e + 1 < n && Bendable(e + 1))
                {
                    double tn = Turn(e + 1);
                    if ((Math.Abs(tn) >= 0.1 && Math.Sign(tn) != Math.Sign(ti)) || Math.Abs(total + tn) > Math.PI - 0.05)
                    {
                        break;
                    }

                    e++;
                    total += tn;
                    BendArc? c = Make(i, e);
                    if (c != null && (best == null || c.Fits || c.Radius > best.Radius))
                    {
                        best = c;
                    }
                }

                if (best == null)
                {
                    i++;
                    continue;
                }

                list.Add(best);
                i = best.Last + 1;
            }

            return (keep, list);
        }

        /// <summary>Points of a hand-drawn curve closer than this to the line through their neighbours are left out.</summary>
        internal const double BendTolerance = 0.3;

        /// <summary>
        /// Douglas-Peucker over the vertices that may be dropped (<paramref name="droppable"/>); the others are always
        /// kept. Returns the kept vertex indices in order.
        /// </summary>
        internal static List<int> Simplify(IReadOnlyList<Vec2> a, bool closed, Func<int, bool> droppable, double tol)
        {
            int n = a.Count;
            var keep = new bool[n];
            for (int i = 0; i < n; i++)
            {
                keep[i] = !droppable(i);
            }

            if (n < 3)
            {
                return Enumerable.Range(0, n).ToList();
            }

            if (!keep.Any(k => k))
            {
                // closed loop of bends only: keep the first vertex and the one farthest from it
                keep[0] = true;
                int far = 0;
                for (int i = 1; i < n; i++)
                {
                    if (a[i].DistanceTo(a[0]) > a[far].DistanceTo(a[0]))
                    {
                        far = i;
                    }
                }

                keep[far] = true;
            }

            void Dp(int p, int q)
            {
                // vertices strictly between p and q (indices modulo n, q may be p + n for a closed loop)
                double best = -1;
                int bi = -1;
                for (int k = p + 1; k < q; k++)
                {
                    double d = SegmentDistance(a[k % n], a[p % n], a[q % n]);
                    if (d > best)
                    {
                        best = d;
                        bi = k;
                    }
                }

                if (bi >= 0 && best > tol)
                {
                    keep[bi % n] = true;
                    Dp(p, bi);
                    Dp(bi, q);
                }
            }

            var anchors = Enumerable.Range(0, n).Where(i => keep[i]).ToList();
            for (int j = 0; j + 1 < anchors.Count; j++)
            {
                Dp(anchors[j], anchors[j + 1]);
            }

            if (closed)
            {
                Dp(anchors[anchors.Count - 1], anchors[0] + n);
            }

            return Enumerable.Range(0, n).Where(i => keep[i]).ToList();
        }

        private static double SegmentDistance(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 ab = b - a;
            double l2 = ab.Dot(ab);
            if (l2 < 1e-18)
            {
                return p.DistanceTo(a);
            }

            double t = Math.Max(0, Math.Min(1, (p - a).Dot(ab) / l2));
            return p.DistanceTo(a + (ab * t));
        }

        /// <summary>Axis radius of a bend of road <paramref name="r"/>: the inner kerb gets the kerb radius.</summary>
        internal static double AxisRadius(RoadSpec r, bool left) => r.CornerRadius + r.Extent(RoadLevel.Carriageway, left);

        /// <summary>
        /// Rounds the bends of an axis drawn with straight segments, so the inner kerb of the bend gets the kerb radius
        /// and every edge of the cross-section is concentric (inner and outer side). Arcs drawn in the axis stay.
        /// </summary>
        internal static List<Vec2> Fillet(RoadSpec r)
        {
            List<Vec2> all = r.Axis;
            (List<int> keep, List<BendArc> bends) = PlanBends(all, r.Closed, i => r.Corners == null || r.Corners.Any(c => c.DistanceTo(all[i]) < 1e-3), left => AxisRadius(r, left));
            if (bends.Count == 0 && keep.Count == all.Count)
            {
                return all;
            }

            var a = keep.Select(i => all[i]).ToList();
            var byFirst = bends.ToDictionary(b => b.First);
            var result = new List<Vec2>(a.Count * 4);
            for (int v = 0; v < a.Count; v++)
            {
                if (!byFirst.TryGetValue(v, out BendArc? b))
                {
                    result.Add(a[v]);
                    continue;
                }

                double a0 = (b.T1 - b.Centre).Angle;
                int steps = Math.Max(2, (int)Math.Ceiling(Math.Abs(b.Turn) / (Math.PI / 90)));
                for (int k = 0; k <= steps; k++)
                {
                    double ang = a0 + (b.Turn * k / steps);
                    result.Add(b.Centre + (new Vec2(Math.Cos(ang), Math.Sin(ang)) * b.Radius));
                }

                v = b.Last;
            }

            return Clean(result);
        }

        /// <summary>
        /// The rounded inner corners of every junction: for each pair of roads that overlap, the closing of the two
        /// roads with radius <paramref name="r"/>, kept only around their overlap. Roads that merely run close to each
        /// other (parallel streets, a service road) are not merged.
        /// </summary>
        /// <summary>
        /// Rounded inner corners of every pair of roads that meet. Where two roads meet at an angle, the corner on the
        /// obtuse side is rounded with a radius as much larger as the corner is open (the same tangent length as a
        /// right corner of the kerb radius), so the kerb runs through it smoothly instead of with a kink.
        /// </summary>
        private static PathsD JunctionCorners(List<PathsD> perRoad, double r, List<RoadSpec>? roads)
        {
            var fill = new PathsD();
            if (r < 0.05)
            {
                return fill;
            }

            var boxes = perRoad.Select(Bounds).ToList();
            for (int i = 0; i < perRoad.Count; i++)
            {
                for (int j = i + 1; j < perRoad.Count; j++)
                {
                    if (!boxes[i].Intersects(boxes[j]))
                    {
                        continue;
                    }

                    PathsD overlap = Clipper.Intersect(perRoad[i], perRoad[j], FillRule.NonZero, Precision);
                    double overlapArea = overlap.Sum(p => Math.Abs(Clipper.Area(p)));
                    if (overlapArea < 0.01)
                    {
                        continue;
                    }

                    // two roads that overlap only inside a third one (two arms of a roundabout, both reaching the
                    // ring axis) do not meet each other: their corners are the third road's
                    var others = new PathsD();
                    for (int o = 0; o < perRoad.Count; o++)
                    {
                        if (o != i && o != j && boxes[o].Intersects(boxes[i]) && boxes[o].Intersects(boxes[j]))
                        {
                            others.AddRange(perRoad[o]);
                        }
                    }

                    if (others.Count > 0 && Clipper.Difference(overlap, others, FillRule.NonZero, Precision).Sum(p => Math.Abs(Clipper.Area(p))) < 0.02 * overlapArea)
                    {
                        continue;
                    }

                    PathsD zone = Clipper.InflatePaths(overlap, Math.Max(8 * r, 3), JoinType.Round, EndType.Polygon, 2, Precision, 0.05);
                    var pair = new PathsD(perRoad[i]);
                    pair.AddRange(perRoad[j]);
                    PathsD paired = Union(pair);
                    fill.AddRange(Clipper.Intersect(Close(paired, r), zone, FillRule.NonZero, Precision));
                    if (roads != null && i < roads.Count && j < roads.Count)
                    {
                        fill.AddRange(ObtuseCorners(paired, overlap, zone, roads[i], roads[j], r));
                    }
                }
            }

            return fill;
        }

        /// <summary>
        /// The corners on the obtuse sides of two roads that meet at an angle, rounded with r × tan(angle / 2) (an
        /// angle of 150° gets about 3,7 r): only the pieces in the wedges between the two axes wider than 100°.
        /// </summary>
        private static PathsD ObtuseCorners(PathsD paired, PathsD overlap, PathsD zone, RoadSpec a, RoadSpec b, double r)
        {
            var list = new PathsD();
            RectD box = Clipper.GetBounds(overlap);
            var o = new Vec2((box.left + box.right) / 2, (box.top + box.bottom) / 2);
            Vec2? da = DirectionNear(a, o), db = DirectionNear(b, o);
            if (da == null || db == null)
            {
                return list;
            }

            double cross = Math.Acos(Math.Min(1, Math.Abs(da.Value.Dot(db.Value)))); // 0..90°
            double open = Math.PI - cross;
            if (open < 100 * Math.PI / 180 || open > 170 * Math.PI / 180)
            {
                return list;
            }

            double big = Math.Min(r * Math.Tan(open / 2), 6 * r);
            if (big < r * 1.1)
            {
                return list;
            }

            var rays = new[] { da.Value, -da.Value, db.Value, -db.Value }.Select(v => Math.Atan2(v.Y, v.X)).OrderBy(x => x).ToList();
            double Wedge(Vec2 v)
            {
                double ang = Math.Atan2(v.Y, v.X);
                for (int k = 0; k < rays.Count; k++)
                {
                    double from = rays[k], to = k + 1 < rays.Count ? rays[k + 1] : rays[0] + (2 * Math.PI);
                    double x = ang < from ? ang + (2 * Math.PI) : ang;
                    if (x >= from && x < to)
                    {
                        return to - from;
                    }
                }

                return 0;
            }

            PathsD pieces = Clipper.Intersect(Clipper.Difference(Close(paired, big), paired, FillRule.NonZero, Precision), zone, FillRule.NonZero, Precision);
            foreach (PathD piece in pieces)
            {
                double area = Clipper.Area(piece);
                if (area < 0.02)
                {
                    continue;
                }

                RectD pb = Clipper.GetBounds(new PathsD { piece });
                var c = new Vec2((pb.left + pb.right) / 2, (pb.top + pb.bottom) / 2);
                if ((c - o).Length > 1e-6 && Wedge(c - o) > 100 * Math.PI / 180)
                {
                    list.Add(piece);
                }
            }

            return list;
        }

        /// <summary>Direction of the axis of the road nearest to <paramref name="p"/> (local coordinates, like the axes), at that point.</summary>
        private static Vec2 LaneDirection(List<RoadSpec> roads, Vec2 p)
        {
            double best = double.MaxValue;
            Vec2 dir = new Vec2(1, 0);
            foreach (RoadSpec r in roads)
            {
                int m = r.Axis.Count;
                for (int i = 0; i < (r.Closed ? m : m - 1); i++)
                {
                    Vec2 a = r.Axis[i], b = r.Axis[(i + 1) % m];
                    Vec2 ab = b - a;
                    double l2 = ab.Dot(ab);
                    if (l2 < 1e-12)
                    {
                        continue;
                    }

                    double t = Math.Max(0, Math.Min(1, (p - a).Dot(ab) / l2));
                    double d = (a + (ab * t)).DistanceTo(p);
                    if (d < best)
                    {
                        best = d;
                        dir = ab.Normalized();
                    }
                }
            }

            return dir;
        }

        /// <summary>Direction of the axis of a road at the point of it nearest to <paramref name="p"/>.</summary>
        private static Vec2? DirectionNear(RoadSpec r, Vec2 p)
        {
            double best = double.MaxValue;
            Vec2? dir = null;
            int m = r.Axis.Count;
            for (int i = 0; i < (r.Closed ? m : m - 1); i++)
            {
                Vec2 a = r.Axis[i], b = r.Axis[(i + 1) % m];
                Vec2 ab = b - a;
                double l2 = ab.Dot(ab);
                if (l2 < 1e-12)
                {
                    continue;
                }

                double t = Math.Max(0, Math.Min(1, (p - a).Dot(ab) / l2));
                double d = (a + (ab * t)).DistanceTo(p);
                if (d < best)
                {
                    best = d;
                    dir = ab.Normalized();
                }
            }

            return dir;
        }

        private static Box2 Bounds(PathsD paths)
        {
            Box2 b = Box2.Empty;
            foreach (PathD p in paths)
            {
                foreach (PointD q in p)
                {
                    b = b.Include(new Vec2(q.x, q.y));
                }
            }

            return b;
        }

        /// <summary>
        /// Finds the square ends of bike lanes at junction corners (the sidewalk goes on beyond them, on a road side
        /// without a bike lane) and replaces the step with a transition over <see cref="BikeTaperLength"/>: the bike
        /// lane narrows to nothing, the sidewalk and edging move in with it. True when something changed.
        /// </summary>
        private static bool TaperBikeEnds(List<RoadSpec> roads, PathsD surface, ref PathsD bike, ref PathsD walk, ref PathsD edge)
        {
            if (bike.Count == 0 || walk.Count == 0)
            {
                return false;
            }

            var tapers = new List<(PathD Clear, PathD Bike, PathD Walk, PathD Edge)>();
            foreach (PathD path in Union(bike))
            {
                int n = path.Count;
                for (int i = 0; i < n; i++)
                {
                    var p = new Vec2(path[i].x, path[i].y);
                    var q = new Vec2(path[(i + 1) % n].x, path[(i + 1) % n].y);
                    double bw = p.DistanceTo(q);
                    if (bw < 0.5 || bw > 3.5)
                    {
                        continue;
                    }

                    // the inner end of the edge lies at the kerb, next to the carriageway
                    double dp = DistanceTo(surface, p), dq = DistanceTo(surface, q);
                    if (Math.Min(dp, dq) > 0.4 || Math.Max(dp, dq) < bw * 0.8)
                    {
                        continue;
                    }

                    (Vec2 p0, Vec2 p1) = dp < dq ? (p, q) : (q, p);
                    Vec2 w = (p1 - p0).Normalized();
                    Vec2 t = w.Perp();
                    Vec2 mid = (p0 + p1) * 0.5;
                    if (InsideAny(bike, mid + (t * 0.05)))
                    {
                        t = -t;
                    }

                    if (InsideAny(bike, mid + (t * 0.05)) || !InsideAny(walk, p0 + (t * 0.3) + (w * 0.3)))
                    {
                        continue; // not an end, or nothing but the sidewalk goes on beyond it
                    }

                    // the road side beyond the end: it has no bike lane
                    Vec2 probe = p0 + (t * 3);
                    RoadSpec? road = null;
                    bool left = false;
                    double best = double.MaxValue;
                    foreach (RoadSpec r in roads)
                    {
                        for (int k = 0; k + 1 < r.Axis.Count; k++)
                        {
                            Vec2 a = r.Axis[k], ab = r.Axis[k + 1] - a;
                            double l2 = ab.Dot(ab);
                            if (l2 < 1e-12)
                            {
                                continue;
                            }

                            double u = Math.Max(0, Math.Min(1, (probe - a).Dot(ab) / l2));
                            Vec2 f = a + (ab * u);
                            if (f.DistanceTo(probe) < best)
                            {
                                (best, road, left) = (f.DistanceTo(probe), r, ab.Cross(probe - a) > 0);
                            }
                        }
                    }

                    if (road == null || (left ? road.BikeLeft : road.BikeRight) > 0.01)
                    {
                        continue;
                    }

                    double sw1 = left ? road.SidewalkLeft : road.SidewalkRight;
                    double ew1 = sw1 > 0 ? RoadSpec.EdgeWidth : 0;

                    // the corner's own sidewalk and edging at the end: measured across, outwards from the bike lane
                    // (just inside the corner, off the end line itself)
                    // the cross-section of the corner: that of the road side whose bike lane it carries (the corner
                    // rings are concentric with it)
                    RoadSpec? src = null;
                    bool fromLeft = false;
                    double fromBest = double.MaxValue;
                    Vec2 inside = p0 - (t * 1.0) + (w * (bw / 2));
                    foreach (RoadSpec r in roads)
                    {
                        for (int k = 0; k + 1 < r.Axis.Count; k++)
                        {
                            Vec2 a = r.Axis[k], ab = r.Axis[k + 1] - a;
                            double l2 = ab.Dot(ab);
                            if (l2 < 1e-12)
                            {
                                continue;
                            }

                            double u = Math.Max(0, Math.Min(1, (inside - a).Dot(ab) / l2));
                            Vec2 f = a + (ab * u);
                            bool l = ab.Cross(inside - a) > 0;
                            if ((l ? r.BikeLeft : r.BikeRight) > 0.01 && f.DistanceTo(inside) < fromBest)
                            {
                                (fromBest, src, fromLeft) = (f.DistanceTo(inside), r, l);
                            }
                        }
                    }

                    if (src == null)
                    {
                        continue;
                    }

                    bw = fromLeft ? src.BikeLeft : src.BikeRight;
                    double sw0 = fromLeft ? src.SidewalkLeft : src.SidewalkRight;
                    double ew0 = RoadSpec.EdgeWidth;
                    double len = BikeTaperLength;

                    // the sidewalk beyond must go on for the whole transition
                    bool room = true;
                    for (double s = 0.5; s < len; s += 0.5)
                    {
                        room &= InsideAny(walk, p0 + (t * s) + (w * Math.Min(0.3, sw1 / 2)));
                    }

                    // a straight transition only where the road beyond runs straight (not along a roundabout ring)
                    var single = new List<RoadSpec> { road };
                    Vec2 d0 = LaneDirection(single, p0 + (t * 0.5)), d1 = LaneDirection(single, p0 + (t * len));
                    if (!room || sw1 < 0.3 || road.Closed || Math.Abs(d0.Dot(d1)) < Math.Cos(5 * Math.PI / 180))
                    {
                        continue;
                    }

                    // in the frame of the road beyond: T along it (away from the bike lane), N out from the kerb. The
                    // transition starts on the end line itself (it may lie askew at an oblique corner) and ends square
                    // to the road, where the cross-section beyond takes over exactly.
                    Vec2 tT = d0.Dot(t) < 0 ? -d0 : d0;
                    Vec2 nN = tT.Perp();
                    if (nN.Dot(w) < 0)
                    {
                        nN = -nN;
                    }

                    double en = w.Dot(nN);
                    if (en < 0.5)
                    {
                        continue;
                    }

                    double bwN = bw * en, sw0N = sw0 * en, ew0N = ew0 * en;
                    double far = bwN + sw0N + ew0N + 0.05;
                    Vec2 E(double off) => p0 + (w * (off / en));
                    double sEnd = len + Math.Max(0, (E(far) - p0).Dot(tT));
                    Vec2 F(double off) => p0 + (tT * sEnd) + (nN * off);
                    PathD Poly(params Vec2[] pts) => Positive(pts);
                    PathD box = Poly(E(-0.01), E(far), F(far), F(-0.01));
                    PathD tb = Poly(E(0), E(bwN), F(0));
                    PathD tw = Poly(E(bwN), E(bwN + sw0N), F(sw1), F(0));
                    PathD te = ew0 > 0.01 || ew1 > 0.01 ? Poly(E(bwN + sw0N), E(bwN + sw0N + ew0N), F(sw1 + ew1), F(sw1)) : new PathD();

                    // it may not reach onto anything else (another bike lane, the carriageway)
                    PathsD others = Clipper.Union(Clipper.Difference(bike, new PathsD { box }, FillRule.NonZero, Precision), surface, FillRule.NonZero, Precision);
                    PathsD mine = new PathsD { tb, tw };
                    if (te.Count > 0)
                    {
                        mine.Add(te);
                    }

                    if (Clipper.Intersect(others, mine, FillRule.NonZero, Precision).Sum(x => Math.Abs(Clipper.Area(x))) > 0.005)
                    {
                        continue;
                    }

                    // added to the bands 2 cm longer at both ends (with the same cross-section there), so they join
                    // the pieces beside them into one region instead of meeting them along a hairline
                    Vec2 G(double off) => E(off) - (tT * 0.02);
                    Vec2 H(double off) => F(off) + (tT * 0.02);
                    tapers.Add((
                        box,
                        Poly(G(0), G(bwN), E(bwN), F(0), E(0)),
                        Poly(G(bwN), G(bwN + sw0N), E(bwN + sw0N), F(sw1), H(sw1), H(0), F(0), E(bwN)),
                        te.Count > 0 ? Poly(G(bwN + sw0N), G(bwN + sw0N + ew0N), E(bwN + sw0N + ew0N), F(sw1 + ew1), H(sw1 + ew1), H(sw1), F(sw1), E(bwN + sw0N)) : te));
                }
            }

            if (tapers.Count == 0)
            {
                return false;
            }

            var clear = new PathsD(tapers.Select(x => x.Clear));
            bike = Clipper.Union(Clipper.Difference(bike, clear, FillRule.NonZero, Precision), new PathsD(tapers.Select(x => x.Bike)), FillRule.NonZero, Precision);
            walk = Clipper.Union(Clipper.Difference(walk, clear, FillRule.NonZero, Precision), new PathsD(tapers.Select(x => x.Walk)), FillRule.NonZero, Precision);
            edge = Clipper.Union(Clipper.Difference(edge, clear, FillRule.NonZero, Precision), new PathsD(tapers.Where(x => x.Edge.Count > 0).Select(x => x.Edge)), FillRule.NonZero, Precision);
            return true;
        }

        private static double DistanceTo(PathsD paths, Vec2 p)
        {
            double best = double.MaxValue;
            foreach (PathD path in paths)
            {
                for (int i = 0, j = path.Count - 1; i < path.Count; j = i++)
                {
                    var a = new Vec2(path[j].x, path[j].y);
                    Vec2 ab = new Vec2(path[i].x, path[i].y) - a;
                    double l2 = ab.Dot(ab);
                    double u = l2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, (p - a).Dot(ab) / l2));
                    best = Math.Min(best, p.DistanceTo(a + (ab * u)));
                }
            }

            return best;
        }

        /// <summary>Removes zero-width spikes and slits (an opening of 1 mm).</summary>
        private static PathsD Open(PathsD paths) =>
            Clipper.InflatePaths(Clipper.InflatePaths(paths, -0.001, JoinType.Miter, EndType.Polygon, 2, Precision), 0.001, JoinType.Miter, EndType.Polygon, 2, Precision);

        private static List<RoadRegion> Regions(PathsD paths, Vec2 origin)
        {
            // an opening of a millimetre removes the zero-width spikes a union can leave where two edges run
            // over each other (they would otherwise take real arc points with them when the arcs are fitted)
            paths = Open(paths);
            var tree = new PolyTreeD();
            var c = new ClipperD(Precision);
            c.AddSubject(paths);
            c.Execute(ClipType.Union, FillRule.NonZero, tree);
            var list = new List<RoadRegion>();
            void Walk(PolyPathD node)
            {
                for (int i = 0; i < node.Count; i++)
                {
                    PolyPathD outer = node[i];
                    if (outer.Polygon == null)
                    {
                        continue;
                    }

                    double area = Math.Abs(Clipper.Area(outer.Polygon));
                    double perimeter = Perimeter(outer.Polygon);
                    var holes = new List<RoadLoop>();
                    for (int h = 0; h < outer.Count; h++)
                    {
                        PolyPathD hole = outer[h];
                        if (hole.Polygon != null)
                        {
                            area -= Math.Abs(Clipper.Area(hole.Polygon));
                            holes.Add(FitArcs(hole.Polygon, origin));
                        }

                        Walk(hole); // islands inside holes
                    }

                    // slivers from nearly coincident boundaries are dropped
                    if (area > 0.05 && area / Math.Max(perimeter, 1e-9) > 0.02)
                    {
                        list.Add(new RoadRegion(FitArcs(outer.Polygon, origin), holes, area));
                    }
                }
            }

            Walk(tree);
            return list;
        }

        private static double Perimeter(PathD p)
        {
            double s = 0;
            for (int i = 0; i < p.Count; i++)
            {
                PointD a = p[i], b = p[(i + 1) % p.Count];
                s += Math.Sqrt(((b.x - a.x) * (b.x - a.x)) + ((b.y - a.y) * (b.y - a.y)));
            }

            return s;
        }

        // ------------------------------------------------------------------ arcs

        /// <summary>
        /// Replaces runs of points lying on one circle (round joins from the closing, bends of the axis) with arc
        /// segments, so corners are real arcs whose radius can be read in the drawing.
        /// </summary>
        internal static RoadLoop FitArcs(PathD path, Vec2 origin)
        {
            List<Vec2> pts = Clean(path.Select(p => new Vec2(p.x, p.y)).ToList());
            if (pts.Count > 2 && pts[0].DistanceTo(pts[pts.Count - 1]) < 1e-6)
            {
                pts.RemoveAt(pts.Count - 1);
            }

            pts = Despike(pts);

            int n = pts.Count;
            var outPts = new List<Vec2>();
            var outBulges = new List<double>();
            if (n < 4)
            {
                outPts.AddRange(pts.Select(p => p + origin));
                outBulges.AddRange(pts.Select(_ => 0.0));
                return new RoadLoop(outPts, outBulges);
            }

            // start at a vertex that is not inside an arc: a sharp turn or a long edge
            int startAt = 0;
            for (int i = 0; i < n; i++)
            {
                Vec2 a = pts[(i - 1 + n) % n], b = pts[i], c = pts[(i + 1) % n];
                double ang = Math.Abs(Math.Atan2((b - a).Cross(c - b), (b - a).Dot(c - b)));
                if (ang > 0.35 || (b - a).Length > 2.0 || (c - b).Length > 2.0)
                {
                    startAt = i;
                    break;
                }
            }

            var ring = new List<Vec2>(n + 1);
            for (int i = 0; i <= n; i++)
            {
                ring.Add(pts[(startAt + i) % n]);
            }

            int idx = 0;
            while (idx < n)
            {
                int bestEnd = -1;
                double bestBulge = 0;
                for (int end = idx + 3; end <= n; end++)
                {
                    if (!OnArc(ring, idx, end, out double bulge))
                    {
                        break;
                    }

                    // a run that bulges less than a centimetre from its chord is a straight edge, not an arc
                    double chord = ring[idx].DistanceTo(ring[end]);
                    double sweep = 4 * Math.Atan(Math.Abs(bulge));
                    if (chord / 2 * Math.Tan(sweep / 4) < 0.01)
                    {
                        continue;
                    }

                    bestEnd = end;
                    bestBulge = bulge;
                }

                outPts.Add(ring[idx] + origin);
                if (bestEnd > 0)
                {
                    outBulges.Add(bestBulge);
                    idx = bestEnd;
                }
                else
                {
                    outBulges.Add(0);
                    idx++;
                }
            }

            return new RoadLoop(outPts, outBulges);
        }

        private static bool OnArc(List<Vec2> ring, int from, int to, out double bulge)
        {
            bulge = 0;
            Vec2 a = ring[from], m = ring[(from + to) / 2], b = ring[to];
            if (!Circle(a, m, b, out Vec2 c, out double r) || r > 300 || r < 0.05)
            {
                return false;
            }

            // least squares over all points of the run: millimetre rounding of single points does not tilt the circle
            if (FitCircle(ring, from, to, out Vec2 fc, out double fr) && fr < 300 && fr > 0.05)
            {
                c = fc;
                r = fr;
            }

            // the points come from round joins polygonised to a few millimetres: every point lies on the circle within
            // that, and no chord bulges away from the circle by more than that (a long straight edge next to an arc
            // would otherwise be swallowed into a flat, wrong arc)
            const double tol = 0.005;
            const double maxSagitta = 0.012;
            double sign = 0;
            double sweep = 0;
            for (int i = from; i < to; i++)
            {
                Vec2 p = ring[i], q = ring[i + 1];
                if (Math.Abs(p.DistanceTo(c) - r) > tol || Math.Abs(q.DistanceTo(c) - r) > tol)
                {
                    return false;
                }

                double half = (q - p).Length / 2;
                if (half >= r || r - Math.Sqrt((r * r) - (half * half)) > maxSagitta)
                {
                    return false;
                }

                double step = Math.Atan2((p - c).Cross(q - c), (p - c).Dot(q - c));
                if (sign == 0)
                {
                    sign = Math.Sign(step);
                }
                else if (Math.Sign(step) != sign)
                {
                    return false;
                }

                sweep += step;
            }

            if (Math.Abs(sweep) > Math.PI * 1.01 || Math.Abs(sweep) < 1e-3)
            {
                return false;
            }


            bulge = Math.Tan(sweep / 4);
            return true;
        }

        /// <summary>Algebraic least-squares circle (Kåsa) through the points from..to.</summary>
        private static bool FitCircle(List<Vec2> ring, int from, int to, out Vec2 centre, out double r)
        {
            centre = default;
            r = 0;
            Vec2 o = ring[from];
            double sxx = 0, sxy = 0, syy = 0, sx = 0, sy = 0, sz = 0, sxz = 0, syz = 0;
            int n = 0;
            for (int i = from; i <= to; i++)
            {
                Vec2 p = ring[i] - o;
                double z = (p.X * p.X) + (p.Y * p.Y);
                sxx += p.X * p.X;
                sxy += p.X * p.Y;
                syy += p.Y * p.Y;
                sx += p.X;
                sy += p.Y;
                sz += z;
                sxz += p.X * z;
                syz += p.Y * z;
                n++;
            }

            // solve [sxx sxy sx; sxy syy sy; sx sy n] [D E F] = -[sxz syz sz]
            double[,] m = { { sxx, sxy, sx, -sxz }, { sxy, syy, sy, -syz }, { sx, sy, n, -sz } };
            for (int col = 0; col < 3; col++)
            {
                int piv = col;
                for (int row = col + 1; row < 3; row++)
                {
                    if (Math.Abs(m[row, col]) > Math.Abs(m[piv, col]))
                    {
                        piv = row;
                    }
                }

                if (Math.Abs(m[piv, col]) < 1e-12)
                {
                    return false;
                }

                for (int k = 0; k < 4; k++)
                {
                    (m[col, k], m[piv, k]) = (m[piv, k], m[col, k]);
                }

                for (int row = 0; row < 3; row++)
                {
                    if (row == col)
                    {
                        continue;
                    }

                    double f = m[row, col] / m[col, col];
                    for (int k = col; k < 4; k++)
                    {
                        m[row, k] -= f * m[col, k];
                    }
                }
            }

            double d = m[0, 3] / m[0, 0], e = m[1, 3] / m[1, 1], ff = m[2, 3] / m[2, 2];
            double rr = ((d * d) + (e * e)) / 4 - ff;
            if (rr <= 0)
            {
                return false;
            }

            centre = o + new Vec2(-d / 2, -e / 2);
            r = Math.Sqrt(rr);
            return true;
        }

        private static bool Circle(Vec2 a, Vec2 b, Vec2 c, out Vec2 centre, out double r)
        {
            double d = 2 * ((a.X * (b.Y - c.Y)) + (b.X * (c.Y - a.Y)) + (c.X * (a.Y - b.Y)));
            centre = default;
            r = 0;
            if (Math.Abs(d) < 1e-12)
            {
                return false;
            }

            double a2 = a.Dot(a), b2 = b.Dot(b), c2 = c.Dot(c);
            centre = new Vec2(((a2 * (b.Y - c.Y)) + (b2 * (c.Y - a.Y)) + (c2 * (a.Y - b.Y))) / d, ((a2 * (c.X - b.X)) + (b2 * (a.X - c.X)) + (c2 * (b.X - a.X))) / d);
            r = centre.DistanceTo(a);
            return true;
        }

        // ------------------------------------------------------------------ markings and arrows

        private static void Paint(List<RoadSpec> roads, int i, Dictionary<RoadLevel, List<PathsD>> bands, RoadNetworkResult result, Vec2 origin, PathsD gaps, PathsD hatchGaps)
        {
            RoadSpec r = roads[i];

            // where markings may go: inside this carriageway, away from the other roads
            PathsD inside = Clipper.InflatePaths(Union(bands[RoadLevel.Carriageway][i]), -0.2, JoinType.Miter, EndType.Polygon, 4, Precision);
            var others = new PathsD();
            var othersWide = new PathsD();
            for (int j = 0; j < roads.Count; j++)
            {
                if (j != i)
                {
                    others.AddRange(Clipper.InflatePaths(bands[RoadLevel.Bike][j], 1.0, JoinType.Round, EndType.Polygon, 2, Precision, 0.05));
                    othersWide.AddRange(Clipper.InflatePaths(bands[RoadLevel.Bike][j], 6.0, JoinType.Round, EndType.Polygon, 2, Precision, 0.05));
                }
            }

            if (gaps.Count > 0)
            {
                others.AddRange(Clipper.InflatePaths(gaps, 0.5, JoinType.Miter, EndType.Polygon, 4, Precision));
                othersWide.AddRange(Clipper.InflatePaths(gaps, 3.0, JoinType.Miter, EndType.Polygon, 4, Precision));
            }

            PathsD othersMedian = Union(others);
            if (hatchGaps.Count > 0)
            {
                others.AddRange(Clipper.InflatePaths(hatchGaps, 0.5, JoinType.Miter, EndType.Polygon, 4, Precision));
                othersWide.AddRange(Clipper.InflatePaths(hatchGaps, 3.0, JoinType.Miter, EndType.Polygon, 4, Precision));
            }

            others = Union(others);
            othersWide = Union(othersWide);

            // lines between lanes (offset from the axis, left positive)
            var lines = new List<(double Offset, bool Centre)>();
            double lw = r.LaneWidth;
            if (r.Markings && r.OneWay)
            {
                for (int k = 1; k < r.TotalLanes; k++)
                {
                    lines.Add((r.CarriagewayLeft - (k * lw), false));
                }
            }
            else if (r.Markings)
            {
                double m = r.HalfMedian;
                if (m > 0)
                {
                    // the median is bordered by continuous lines on both sides
                    lines.Add((m, true));
                    lines.Add((-m, true));
                }
                else
                {
                    lines.Add((0, true));
                }

                for (int k = 1; k < r.LanesLeft; k++)
                {
                    lines.Add((m + (k * lw), false));
                }

                for (int k = 1; k < r.LanesRight; k++)
                {
                    lines.Add((-m - (k * lw), false));
                }
            }

            // a two-way road with two or more lanes in each direction, or with a median, gets continuous centre lines
            bool solidCentre = !r.OneWay && ((r.LanesLeft >= 2 && r.LanesRight >= 2) || r.Median > 0);

            // where the median ends, the lines of both directions come together: the lines along the median end where
            // it is gone and one continuous centre line goes on from there
            bool taper = !double.IsInfinity(r.TaperFrom) && !r.Closed;
            double[] stations = Stations(r.Axis);
            int taperEnd = taper ? Array.FindIndex(stations, x => x >= r.TaperTo - 1e-6) : -1;
            if (taper && taperEnd < 0)
            {
                taperEnd = stations.Length - 1;
            }

            var runs = new List<(double Offset, bool Centre, int From, int To, bool Median)>();
            foreach ((double offset, bool centre) in lines)
            {
                bool alongMedian = taper && centre && Math.Abs(Math.Abs(offset) - r.HalfMedian) < 1e-9;
                runs.Add((offset, centre, 0, alongMedian ? taperEnd : stations.Length - 1, alongMedian));
            }

            if (taper && r.Markings && taperEnd < stations.Length - 1)
            {
                runs.Add((0, true, taperEnd, stations.Length - 1, false));
            }

            foreach ((double offset, bool centre, int fromIndex, int toIndex, bool median) in runs)
            {
                List<Vec2> line = taper
                    ? OffsetLine(r.Axis, false, j => offset > 0 ? Math.Max(0, offset - r.Shrink(stations[j])) : offset < 0 ? Math.Min(0, offset + r.Shrink(stations[j])) : 0)
                    : OffsetLine(r.Axis, r.Closed, offset);
                if (taper)
                {
                    line = line.GetRange(fromIndex, toIndex - fromIndex + 1);
                    if (line.Count < 2)
                    {
                        continue;
                    }
                }
                var c = new ClipperD(Precision);
                c.AddOpenSubject(new PathsD { new PathD(line.Select(p => new PointD(p.X, p.Y))) });
                c.AddClip(inside);
                var closedOut = new PathsD();
                var kept = new PathsD();
                c.Execute(ClipType.Intersection, FillRule.NonZero, closedOut, kept);
                var c2 = new ClipperD(Precision);
                c2.AddOpenSubject(kept);
                c2.AddClip(median ? othersMedian : others);
                var openOut = new PathsD();
                c2.Execute(ClipType.Difference, FillRule.NonZero, closedOut, openOut);
                foreach (PathD run in openOut)
                {
                    List<Vec2> pts = run.Select(p => new Vec2(p.x, p.y)).ToList();
                    if (centre && solidCentre)
                    {
                        result.Markings.Add(new RoadMarking(r.Id, pts.Select(p => p + origin).ToList(), true));
                    }
                    else
                    {
                        foreach (List<Vec2> dash in Dashes(pts, DashLength, DashGap))
                        {
                            result.Markings.Add(new RoadMarking(r.Id, dash.Select(p => p + origin).ToList(), centre));
                        }
                    }
                }
            }

            if (!r.Arrows)
            {
                return;
            }

            // arrows: lane centres, every ArrowSpacing metres, not near junctions
            var lanes = new List<(double Offset, bool Forward)>();
            if (r.OneWay)
            {
                for (int k = 0; k < r.TotalLanes; k++)
                {
                    lanes.Add((r.CarriagewayLeft - ((k + 0.5) * lw), true));
                }
            }
            else
            {
                for (int k = 0; k < r.LanesRight; k++)
                {
                    lanes.Add((-r.HalfMedian - ((k + 0.5) * lw), true));
                }

                for (int k = 0; k < r.LanesLeft; k++)
                {
                    lanes.Add((r.HalfMedian + ((k + 0.5) * lw), false));
                }
            }

            double length = Length(r.Axis, r.Closed);
            double spacing = r.ArrowSpacing;
            for (double st = spacing / 2; st <= length - 10; st += spacing)
            {
                if (st < 10)
                {
                    continue;
                }

                (Vec2 at, Vec2 dir) = PointAt(r.Axis, r.Closed, st);
                Vec2 nrm = dir.Perp();
                double pull = r.Shrink(st);
                foreach ((double offset, bool forward) in lanes)
                {
                    Vec2 p = at + (nrm * (offset > 0 ? offset - pull : offset + pull));
                    if (!Inside(p, inside) || Inside(p, othersWide))
                    {
                        continue;
                    }

                    result.Arrows.Add(new RoadArrow(r.Id, p + origin, forward ? dir.Angle : (-dir).Angle));
                }
            }
        }

        internal static List<Vec2> OffsetLine(List<Vec2> axis, bool closed, double offset) => OffsetLine(axis, closed, _ => offset);

        /// <summary>Line beside the axis at an offset given per vertex (left positive), mitred at the vertices.</summary>
        internal static List<Vec2> OffsetLine(List<Vec2> axis, bool closed, Func<int, double> offsetAt)
        {
            int n = axis.Count;
            var pts = new List<Vec2>(n + 1);
            for (int i = 0; i < n; i++)
            {
                bool hasPrev = closed || i > 0, hasNext = closed || i < n - 1;
                Vec2 n1 = hasPrev ? (axis[i] - axis[(i - 1 + n) % n]).Normalized().Perp() : (axis[(i + 1) % n] - axis[i]).Normalized().Perp();
                Vec2 n2 = hasNext ? (axis[(i + 1) % n] - axis[i]).Normalized().Perp() : n1;
                Vec2 m = (n1 + n2).Normalized();
                double cos = Math.Max(0.25, m.Dot(n1));
                pts.Add(axis[i] + (m * (offsetAt(i) / cos)));
            }

            if (closed)
            {
                pts.Add(pts[0]);
            }

            return pts;
        }

        internal static IEnumerable<List<Vec2>> Dashes(List<Vec2> line, double dash, double gap)
        {
            double period = dash + gap;
            double total = 0;
            for (int i = 1; i < line.Count; i++)
            {
                total += line[i].DistanceTo(line[i - 1]);
            }

            for (double s = 0; s < total - 0.5; s += period)
            {
                double e = Math.Min(s + dash, total);
                if (e - s < 0.5)
                {
                    continue;
                }

                yield return Slice(line, s, e);
            }
        }

        private static List<Vec2> Slice(List<Vec2> line, double from, double to)
        {
            var pts = new List<Vec2>();
            double acc = 0;
            for (int i = 1; i < line.Count; i++)
            {
                Vec2 a = line[i - 1], b = line[i];
                double len = a.DistanceTo(b);
                if (len < 1e-12)
                {
                    continue;
                }

                double s0 = acc, s1 = acc + len;
                if (s1 >= from && s0 <= to)
                {
                    double t0 = Math.Max(0, (from - s0) / len), t1 = Math.Min(1, (to - s0) / len);
                    Vec2 p0 = a + ((b - a) * t0), p1 = a + ((b - a) * t1);
                    if (pts.Count == 0 || pts[pts.Count - 1].DistanceTo(p0) > 1e-9)
                    {
                        pts.Add(p0);
                    }

                    pts.Add(p1);
                }

                acc = s1;
            }

            return pts;
        }

        internal static double Length(List<Vec2> axis, bool closed)
        {
            double s = 0;
            int segs = closed ? axis.Count : axis.Count - 1;
            for (int i = 0; i < segs; i++)
            {
                s += axis[i].DistanceTo(axis[(i + 1) % axis.Count]);
            }

            return s;
        }

        internal static (Vec2 Point, Vec2 Direction) PointAt(List<Vec2> axis, bool closed, double station)
        {
            double acc = 0;
            int segs = closed ? axis.Count : axis.Count - 1;
            for (int i = 0; i < segs; i++)
            {
                Vec2 a = axis[i], b = axis[(i + 1) % axis.Count];
                double len = a.DistanceTo(b);
                if (acc + len >= station || i == segs - 1)
                {
                    double t = len > 1e-12 ? Math.Max(0, Math.Min(1, (station - acc) / len)) : 0;
                    return (a + ((b - a) * t), (b - a).Normalized());
                }

                acc += len;
            }

            return (axis[0], new Vec2(1, 0));
        }

        /// <summary>Non-zero winding test against a set of paths.</summary>
        internal static bool Inside(Vec2 p, PathsD paths)
        {
            int winding = 0;
            foreach (PathD path in paths)
            {
                for (int i = 0; i < path.Count; i++)
                {
                    PointD a = path[i], b = path[(i + 1) % path.Count];
                    if (a.y <= p.Y)
                    {
                        if (b.y > p.Y && ((b.x - a.x) * (p.Y - a.y)) - ((p.X - a.x) * (b.y - a.y)) > 0)
                        {
                            winding++;
                        }
                    }
                    else if (b.y <= p.Y && ((b.x - a.x) * (p.Y - a.y)) - ((p.X - a.x) * (b.y - a.y)) < 0)
                    {
                        winding--;
                    }
                }
            }

            return winding != 0;
        }

        /// <summary>
        /// Removes back-steps under 1 cm (rounding where two offset boundaries meet) and zero-width spikes from a
        /// closed loop, so its arcs are recognised whole.
        /// </summary>
        internal static List<Vec2> Despike(List<Vec2> pts)
        {
            var list = new List<Vec2>(pts);
            bool changed = true;
            while (changed && list.Count > 3)
            {
                changed = false;
                for (int i = 0; i < list.Count && list.Count > 3; i++)
                {
                    Vec2 a = list[(i - 1 + list.Count) % list.Count], b = list[i], c = list[(i + 1) % list.Count];
                    Vec2 ab = b - a, bc = c - b;
                    double la = ab.Length, lc = bc.Length;
                    bool tiny = la < 0.01;
                    bool spike = la > 1e-9 && lc > 1e-9 && ab.Dot(bc) < 0 && Math.Abs(ab.Cross(bc)) / (la * lc) < 0.02;
                    if (tiny || spike)
                    {
                        list.RemoveAt(i);
                        i--;
                        changed = true;
                    }
                }
            }

            return list;
        }

        private static List<Vec2> Clean(List<Vec2> pts)
        {
            var list = new List<Vec2>(pts.Count);
            foreach (Vec2 p in pts)
            {
                if (list.Count == 0 || list[list.Count - 1].DistanceTo(p) > 1e-6)
                {
                    list.Add(p);
                }
            }

            return list;
        }

        private static RoadSpec Copy(RoadSpec r)
        {
            RoadSpec c = r.CloneParameters();
            c.Id = r.Id;
            c.Name = r.Name;
            c.Corners = r.Corners == null ? null : new List<Vec2>(r.Corners);
            c.Axis = new List<Vec2>(r.Axis);
            c.Closed = r.Closed;
            return c;
        }

        private static string Fmt(double v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');
    }
}
