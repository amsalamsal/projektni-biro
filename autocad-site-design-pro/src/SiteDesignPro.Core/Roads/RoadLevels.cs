using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Clipper2Lib;
using SiteDesignPro.Core.Geometry;

namespace SiteDesignPro.Core.Roads
{
    /// <summary>An elevation mark placed on a road: height relative to the base elevation of the roads (m).</summary>
    public sealed class RoadLevelMark
    {
        public RoadLevelMark(string id, Vec2 position, double value)
        {
            Id = id;
            Position = position;
            Value = value;
        }

        public string Id { get; }

        /// <summary>Position in metres (package or network frame).</summary>
        public Vec2 Position { get; }

        /// <summary>Height above (+) or below (−) the base elevation of the roads, in metres.</summary>
        public double Value { get; }

        /// <summary>Radius of the vertical curve at this mark (m); 0 takes that of the road.</summary>
        public double Radius { get; set; }
    }

    /// <summary>A vertical curve (parabola) at a break of a road profile.</summary>
    public sealed class VerticalCurve
    {
        public VerticalCurve(double station, double height, double gradeIn, double gradeOut, double asked, double tangent)
        {
            Station = station;
            Height = height;
            GradeIn = gradeIn;
            GradeOut = gradeOut;
            Asked = asked;
            Tangent = tangent;
        }

        /// <summary>Station and height of the break (intersection of the grades).</summary>
        public double Station { get; }

        public double Height { get; }

        public double GradeIn { get; }

        public double GradeOut { get; }

        /// <summary>The radius asked for (m).</summary>
        public double Asked { get; }

        /// <summary>Half the length of the curve (m), along the station.</summary>
        public double Tangent { get; }

        /// <summary>Radius the curve has: smaller than asked when the stretches beside the break are too short.</summary>
        public double Radius => Math.Abs(GradeOut - GradeIn) < 1e-12 ? 0 : 2 * Tangent / Math.Abs(GradeOut - GradeIn);

        public bool Shortened => Radius < Asked - 0.5;

        /// <summary>Crest (konveksno) or sag (konkavno) curve.</summary>
        public bool Crest => GradeOut < GradeIn;

        /// <summary>Height of the curve below (crest) or above (sag) the break, at the break.</summary>
        public double Offset => Math.Abs(GradeOut - GradeIn) * Tangent / 4;

        public bool Contains(double station) => Math.Abs(station - Station) < Tangent;

        public double At(double station)
        {
            double x = station - (Station - Tangent);
            return Height + (GradeIn * (station - Station)) + ((GradeOut - GradeIn) * x * x / (4 * Tangent));
        }
    }

    /// <summary>Heights along one road: marks projected on its axis, linear in between, level beyond the first and last.</summary>
    public sealed class RoadProfile
    {
        public RoadProfile(RoadSpec road, double length, List<(double Station, double Height)> points, IReadOnlyList<double>? radii = null,
            (double Station, double Height)? before = null, (double Station, double Height)? after = null)
        {
            Road = road;
            Length = length;
            Points = points;
            Before = before;
            After = after;
            Curves = BuildCurves(radii);
        }

        /// <summary>
        /// Where the road goes on as another one: the next mark of that road, at its station along this axis
        /// (below 0 before the start, beyond <see cref="Length"/> after the end). The profile then breaks at the
        /// joint like one road, with the same vertical curve on both roads.
        /// </summary>
        public (double Station, double Height)? Before { get; }

        public (double Station, double Height)? After { get; }

        /// <summary>Vertical curves at the breaks (radius of the mark, else of the road; none when it is 0).</summary>
        public List<VerticalCurve> Curves { get; }

        public RoadSpec Road { get; }

        public double Length { get; }

        /// <summary>Stations (m from the start of the axis) and heights, sorted by station.</summary>
        public List<(double Station, double Height)> Points { get; }

        public double At(double station)
        {
            foreach (VerticalCurve c in Curves)
            {
                if (c.Contains(station))
                {
                    return c.At(station);
                }
            }

            return Linear(station);
        }

        /// <summary>
        /// Curves at the breaks: the profile is level before the first and after the last mark, so the first and
        /// last marks are breaks too where the road goes on. A curve takes at most half of each stretch beside it,
        /// so curves never overlap (its radius is then smaller than asked).
        /// </summary>
        private List<VerticalCurve> BuildCurves(IReadOnlyList<double>? radii)
        {
            var list = new List<VerticalCurve>();
            if (Points.Count == 0)
            {
                return list;
            }

            var v = new List<(double S, double H, double R)>();
            if (Before.HasValue && Points[0].Station <= 0.01)
            {
                v.Add((Before.Value.Station, Before.Value.Height, 0));
            }
            else if (Points[0].Station > 0.01)
            {
                v.Add((0, Points[0].Height, 0));
            }

            for (int i = 0; i < Points.Count; i++)
            {
                double own = radii != null && i < radii.Count ? radii[i] : 0;
                v.Add((Points[i].Station, Points[i].Height, own > 0 ? own : Road.VerticalRadius));
            }

            if (After.HasValue && Length - Points[Points.Count - 1].Station <= 0.01)
            {
                v.Add((After.Value.Station, After.Value.Height, 0));
            }
            else if (Length - Points[Points.Count - 1].Station > 0.01)
            {
                v.Add((Length, Points[Points.Count - 1].Height, 0));
            }

            for (int i = 1; i < v.Count - 1; i++)
            {
                double l1 = v[i].S - v[i - 1].S, l2 = v[i + 1].S - v[i].S;
                if (v[i].R <= 0 || l1 < 0.01 || l2 < 0.01)
                {
                    continue;
                }

                double g1 = (v[i].H - v[i - 1].H) / l1, g2 = (v[i + 1].H - v[i].H) / l2;
                double dg = Math.Abs(g2 - g1);
                if (dg < 1e-6)
                {
                    continue;
                }

                double t = Math.Min(v[i].R * dg / 2, Math.Min(l1, l2) / 2);
                list.Add(new VerticalCurve(v[i].S, v[i].H, g1, g2, v[i].R, t));
            }

            return list;
        }

        /// <summary>Height on the straight grades between the marks (without the curves).</summary>
        public double Linear(double station)
        {
            if (Points.Count == 0)
            {
                return 0;
            }

            if (station <= Points[0].Station)
            {
                return Points[0].Height;
            }

            for (int i = 1; i < Points.Count; i++)
            {
                if (station <= Points[i].Station)
                {
                    (double s0, double h0) = Points[i - 1];
                    (double s1, double h1) = Points[i];
                    return s1 - s0 < 1e-9 ? h1 : h0 + ((h1 - h0) * (station - s0) / (s1 - s0));
                }
            }

            return Points[Points.Count - 1].Height;
        }
    }

    /// <summary>A stretch of a road between two marks with its longitudinal slope.</summary>
    public sealed class RoadSlope
    {
        public RoadSlope(string roadName, double from, double to, double length, double rise, double limit)
        {
            RoadName = roadName;
            From = from;
            To = to;
            Length = length;
            Rise = rise;
            Limit = limit;
        }

        public string RoadName { get; }

        public double From { get; }

        public double To { get; }

        public double Length { get; }

        public double Rise { get; }

        /// <summary>Longitudinal slope (rise / length).</summary>
        public double Slope => Length < 1e-9 ? 0 : Math.Abs(Rise) / Length;

        public double Limit { get; }

        public bool TooSteep => Slope > Limit + 1e-9;
    }

    /// <summary>
    /// Heights of the roads from elevation marks: every mark is projected onto the nearest road axis, heights are
    /// linear between the marks of a road and level before the first and after the last one. A road without marks
    /// lies at the base elevation (0). Surfaces get their heights from the road they belong to (nearest axis).
    /// </summary>
    public static class RoadLevels
    {
        /// <summary>Largest longitudinal slope of a road (10 %).</summary>
        public const double MaxRoadSlope = 0.10;

        /// <summary>Largest longitudinal slope of a garage ramp (17 %).</summary>
        public const double MaxRampSlope = 0.17;

        /// <summary>Spacing of the height grid on the road surfaces (50 × 50 cm).</summary>
        public const double GridSpacing = 0.5;

        /// <summary>
        /// Spacing of the grid of points inside a surface: the profile changes slowly along a road, so a coarser grid
        /// inside keeps the 3D model light (the outline keeps <see cref="GridSpacing"/>).
        /// </summary>
        public const double InnerGridSpacing = 1.0;

        /// <summary>Heights are relative to the base elevation and stay within ±100 m; larger values are absolute (m n.v.).</summary>
        public const double AbsoluteThreshold = 100;

        /// <summary>
        /// A height typed as an absolute elevation (e.g. 501,00 m n.v. with the base at 500,00) as the height relative
        /// to the base (+1,00); any other value unchanged.
        /// </summary>
        public static double ToRelative(double value, double baseLevel) =>
            Math.Abs(baseLevel) >= AbsoluteThreshold && Math.Abs(value) >= AbsoluteThreshold && Math.Abs(value - baseLevel) < AbsoluteThreshold
                ? value - baseLevel
                : value;

        /// <summary>How close a mark must be to the end of a road axis to give that end its height (m).</summary>
        public const double EndTolerance = 0.5;

        /// <summary>Marks of one road closer than this along it are the same place.</summary>
        public const double SameStation = 0.05;

        public static List<RoadProfile> Profiles(IReadOnlyList<RoadSpec> roads, IEnumerable<RoadLevelMark> marks)
        {
            var points = roads.Select(_ => new List<(double S, double H, double R)>()).ToList();
            foreach (RoadLevelMark m in marks)
            {
                int best = -1;
                double bestGap = double.MaxValue, bestStation = 0;
                for (int i = 0; i < roads.Count; i++)
                {
                    RoadSpec r = roads[i];
                    (double station, double distance) = Project(r.Axis, r.Closed, m.Position);
                    double half = Math.Max(r.Extent(RoadLevel.Edge, true), r.Extent(RoadLevel.Edge, false));
                    double gap = distance - half;
                    if (gap < 1.0 && gap < bestGap)
                    {
                        best = i;
                        bestGap = gap;
                        bestStation = station;
                    }
                }

                if (best >= 0)
                {
                    points[best].Add((bestStation, m.Value, m.Radius));
                }

                // a road that begins or ends at the mark takes it too: where a road goes on as another one (a street
                // with a bike lane continuing as one without) or a side road ends at a main road, both have that height
                // there, not only the one whose edge is nearest
                for (int i = 0; i < roads.Count; i++)
                {
                    RoadSpec r = roads[i];
                    if (i == best || r.Closed || r.Axis.Count < 2)
                    {
                        continue;
                    }

                    if (r.Axis[0].DistanceTo(m.Position) <= EndTolerance)
                    {
                        points[i].Add((0, m.Value, m.Radius));
                    }
                    else if (r.Axis[r.Axis.Count - 1].DistanceTo(m.Position) <= EndTolerance)
                    {
                        points[i].Add((Length(r.Axis, false), m.Value, m.Radius));
                    }
                }
            }

            var sortedAll = new List<List<(double S, double H, double R)>>();
            for (int i = 0; i < roads.Count; i++)
            {
                // two marks at the same place of a road (a mark typed while drawing the axis and one set there later):
                // the later one is the height meant, not a step between both
                var unique = new List<(double S, double H, double R)>();
                foreach ((double S, double H, double R) p in points[i])
                {
                    int same = unique.FindIndex(u => Math.Abs(u.S - p.S) < SameStation);
                    if (same >= 0)
                    {
                        unique[same] = p;
                    }
                    else
                    {
                        unique.Add(p);
                    }
                }

                sortedAll.Add(unique.OrderBy(p => p.S).ToList());
            }

            var list = new List<RoadProfile>();
            for (int i = 0; i < roads.Count; i++)
            {
                var sorted = sortedAll[i];
                double length = Length(roads[i].Axis, roads[i].Closed);
                (double, double)? before = null, after = null;
                if (!roads[i].Closed && roads[i].Axis.Count >= 2 && sorted.Count > 0)
                {
                    if (sorted[0].S <= SameStation)
                    {
                        before = Continuation(roads, sortedAll, i, false, length);
                    }

                    if (length - sorted[sorted.Count - 1].S <= SameStation)
                    {
                        after = Continuation(roads, sortedAll, i, true, length);
                    }
                }

                list.Add(new RoadProfile(roads[i], length, sorted.Select(p => (p.S, p.H)).ToList(), sorted.Select(p => p.R).ToList(), before, after));
            }

            return list;
        }

        /// <summary>
        /// The next mark of a road that goes on from the start (<paramref name="atEnd"/> false) or the end of road
        /// <paramref name="i"/> in about the same direction, at its station along road <paramref name="i"/>.
        /// </summary>
        private static (double, double)? Continuation(IReadOnlyList<RoadSpec> roads, List<List<(double S, double H, double R)>> marks, int i, bool atEnd, double length)
        {
            IReadOnlyList<Vec2> a = roads[i].Axis;
            Vec2 joint = atEnd ? a[a.Count - 1] : a[0];
            Vec2 outward = atEnd ? a[a.Count - 1] - a[a.Count - 2] : a[0] - a[1];
            if (outward.Length < 1e-9)
            {
                return null;
            }

            outward = outward * (1 / outward.Length);
            for (int j = 0; j < roads.Count; j++)
            {
                IReadOnlyList<Vec2> b = roads[j].Axis;
                if (j == i || roads[j].Closed || b.Count < 2 || marks[j].Count < 2)
                {
                    continue;
                }

                bool fromStart = b[0].DistanceTo(joint) <= EndTolerance;
                bool fromEnd = !fromStart && b[b.Count - 1].DistanceTo(joint) <= EndTolerance;
                if (!fromStart && !fromEnd)
                {
                    continue;
                }

                Vec2 on = fromStart ? b[1] - b[0] : b[b.Count - 2] - b[b.Count - 1];
                if (on.Length < 1e-9 || on.Dot(outward) / on.Length < Math.Cos(Math.PI / 4))
                {
                    continue; // a road turning off, not going on
                }

                double lb = Length(b, false);
                // the mark of road j nearest to the joint, apart from the one at the joint itself
                var candidates = fromStart ? marks[j].Where(m => m.S > SameStation).OrderBy(m => m.S).ToList()
                                           : marks[j].Where(m => lb - m.S > SameStation).OrderByDescending(m => m.S).ToList();
                if (candidates.Count == 0)
                {
                    continue;
                }

                var next = candidates[0];
                double away = fromStart ? next.S : lb - next.S;

                return (atEnd ? length + away : -away, next.H);
            }

            return null;
        }

        /// <summary>Slopes between consecutive marks of every road, with the limit for roads (10 %).</summary>
        public static List<RoadSlope> Slopes(IEnumerable<RoadProfile> profiles, double limit = MaxRoadSlope)
        {
            var list = new List<RoadSlope>();
            foreach (RoadProfile p in profiles)
            {
                string name = p.Road.DisplayName;
                for (int i = 1; i < p.Points.Count; i++)
                {
                    (double s0, double h0) = p.Points[i - 1];
                    (double s1, double h1) = p.Points[i];
                    if (s1 - s0 > 0.01)
                    {
                        list.Add(new RoadSlope(name, s0, s1, s1 - s0, h1 - h0, limit));
                    }
                }
            }

            return list;
        }

        /// <summary>Height of a point of the road surfaces: from the road whose axis is nearest.</summary>
        public static double Height(IReadOnlyList<RoadProfile> profiles, Vec2 p)
        {
            RoadProfile? best = null;
            double bestDistance = double.MaxValue, bestStation = 0;
            foreach (RoadProfile prof in profiles)
            {
                (double station, double distance) = Project(prof.Road.Axis, prof.Road.Closed, p);
                double half = Math.Max(prof.Road.Extent(RoadLevel.Edge, true), prof.Road.Extent(RoadLevel.Edge, false));
                // beyond the open end of a road the point is not on it: its width does not reach there (otherwise a
                // wider road would take the first metres of a narrower one that goes on from its end, and the
                // surface there would step to the other height a few metres later)
                double gap = BeyondEnd(prof.Road, p) ? distance : distance - half;
                if (gap < bestDistance)
                {
                    best = prof;
                    bestDistance = gap;
                    bestStation = station;
                }
            }

            return best?.At(bestStation) ?? 0;
        }

        /// <summary>
        /// Triangles of a surface region with heights (x, y, z per corner): the outline is divided at the grid
        /// spacing so the surface follows the road profile, then triangulated.
        /// </summary>
        public static List<Vec3[]> Drape(RoadRegion region, IReadOnlyList<RoadProfile> profiles) => Drape(region, p => Height(profiles, p));

        /// <summary>The surface of a road may differ from its profile by at most this much (3 mm).</summary>
        public const double DrapeTolerance = 0.003;

        /// <summary>Points closer to the plane of a face than this lie in it (the faces join into one).</summary>
        public const double PlaneTolerance = 1e-6;

        /// <summary>
        /// Faces of a region at the heights of a function, as few as the heights allow: the outline keeps only the
        /// points where the height or the shape bends, points of a 1 m grid inside are added only where the surface
        /// would otherwise be more than <see cref="DrapeTolerance"/> off, and triangles in one plane are joined into
        /// one face (a polygon). A flat or evenly sloped stretch is one clean face; only where the road really bends
        /// (an arc, a vertical curve) the surface is made of triangles.
        /// </summary>
        public static List<Vec3[]> Drape(RoadRegion region, Func<Vec2, double> height)
        {
            var rings = new List<PathD> { Densify(region.Outer) };
            rings.AddRange(region.Holes.Select(Densify));
            var area = new PathsD(rings);

            // the outline: only the points needed for its shape and heights
            var points = new List<Vec3>();
            var constraints = new List<IReadOnlyList<Vec3>>();
            foreach (PathD ring in rings)
            {
                List<Vec3> c = Simplify(ring.Select(q => new Vec3(q.x, q.y, height(new Vec2(q.x, q.y)))).ToList(), DrapeTolerance);
                if (c.Count < 3)
                {
                    continue;
                }

                points.AddRange(c);
                c.Add(c[0]);
                constraints.Add(c);
            }

            // candidate points inside: a 1 × 1 m grid, used only where needed
            RectD box = Clipper.GetBounds(area);
            double g = InnerGridSpacing;
            long ix0 = (long)Math.Ceiling(box.left / g), iy0 = (long)Math.Ceiling(box.top / g);
            var candidates = new Dictionary<(long, long), double>();
            for (long ix = ix0; ix * g < box.right; ix++)
            {
                for (long iy = iy0; iy * g < box.bottom; iy++)
                {
                    var q = new PointD(ix * g, iy * g);
                    if (Inside(q, area, g * 0.3))
                    {
                        candidates[(ix, iy)] = height(new Vec2(q.x, q.y));
                    }
                }
            }

            Terrain.Triangulation tin = Terrain.Triangulation.Build(points, constraints);
            List<(int A, int B, int C)> inside = InsideTriangles(tin, area);
            for (int round = 0; round < 200 && candidates.Count > 0; round++)
            {
                // the point of each triangle farthest from its plane, when it is too far
                var added = new List<(long, long)>();
                foreach ((int a, int b, int c) in inside)
                {
                    Vec3 pa = tin.Vertices[a], pb = tin.Vertices[b], pc = tin.Vertices[c];
                    double d = ((pb.X - pa.X) * (pc.Y - pa.Y)) - ((pc.X - pa.X) * (pb.Y - pa.Y));
                    if (Math.Abs(d) < 1e-12)
                    {
                        continue;
                    }

                    double worst = DrapeTolerance;
                    (long, long)? pick = null;
                    long x0 = (long)Math.Ceiling(Math.Min(pa.X, Math.Min(pb.X, pc.X)) / g), x1 = (long)Math.Floor(Math.Max(pa.X, Math.Max(pb.X, pc.X)) / g);
                    long y0 = (long)Math.Ceiling(Math.Min(pa.Y, Math.Min(pb.Y, pc.Y)) / g), y1 = (long)Math.Floor(Math.Max(pa.Y, Math.Max(pb.Y, pc.Y)) / g);
                    for (long ix = x0; ix <= x1; ix++)
                    {
                        for (long iy = y0; iy <= y1; iy++)
                        {
                            if (!candidates.TryGetValue((ix, iy), out double h))
                            {
                                continue;
                            }

                            double x = ix * g, y = iy * g;
                            double u = (((x - pa.X) * (pc.Y - pa.Y)) - ((pc.X - pa.X) * (y - pa.Y))) / d;
                            double v = (((pb.X - pa.X) * (y - pa.Y)) - ((x - pa.X) * (pb.Y - pa.Y))) / d;
                            if (u < -1e-9 || v < -1e-9 || u + v > 1 + 1e-9)
                            {
                                continue;
                            }

                            double off = Math.Abs(h - (pa.Z + (u * (pb.Z - pa.Z)) + (v * (pc.Z - pa.Z))));
                            if (off > worst)
                            {
                                worst = off;
                                pick = (ix, iy);
                            }
                        }
                    }

                    if (pick.HasValue)
                    {
                        added.Add(pick.Value);
                    }
                }

                if (added.Count == 0)
                {
                    break;
                }

                foreach ((long ix, long iy) in added.Distinct())
                {
                    points.Add(new Vec3(ix * g, iy * g, candidates[(ix, iy)]));
                    candidates.Remove((ix, iy));
                }

                tin = Terrain.Triangulation.Build(points, constraints);
                inside = InsideTriangles(tin, area);
            }

            // every corner exactly at the height of the function (also points the triangulation added itself)
            List<Vec3> verts = tin.Vertices.Select(v => new Vec3(v.X, v.Y, height(new Vec2(v.X, v.Y)))).ToList();
            return JoinPlanar(verts, inside);
        }

        private static List<(int A, int B, int C)> InsideTriangles(Terrain.Triangulation tin, PathsD area)
        {
            var list = new List<(int A, int B, int C)>();
            foreach ((int a, int b, int c) in tin.Triangles)
            {
                Vec3 pa = tin.Vertices[a], pb = tin.Vertices[b], pc = tin.Vertices[c];
                var centroid = new PointD((pa.X + pb.X + pc.X) / 3, (pa.Y + pb.Y + pc.Y) / 3);
                if (Inside(centroid, area, 0))
                {
                    list.Add((a, b, c));
                }
            }

            return list;
        }

        /// <summary>
        /// A closed ring of points with only those kept that are more than <paramref name="tolerance"/> (in plan or
        /// in height) off the straight line between the kept ones (Douglas–Peucker in 3D).
        /// </summary>
        public static List<Vec3> Simplify(List<Vec3> ring, double tolerance)
        {
            if (ring.Count <= 3)
            {
                return ring.ToList();
            }

            // two anchors: the first point and the one farthest from it
            int far = 0;
            double best = -1;
            for (int i = 1; i < ring.Count; i++)
            {
                double d = (ring[i] - ring[0]).Length;
                if (d > best)
                {
                    best = d;
                    far = i;
                }
            }

            var keep = new bool[ring.Count];
            keep[0] = keep[far] = true;
            void Run(int from, int to)
            {
                // points from+1 .. to-1 (indices modulo the count) against the segment from–to
                int n = ring.Count;
                Vec3 a = ring[from % n], b = ring[to % n];
                double worst = tolerance;
                int pick = -1;
                for (int k = from + 1; k < to; k++)
                {
                    double d = SegmentDistance(ring[k % n], a, b);
                    if (d > worst)
                    {
                        worst = d;
                        pick = k;
                    }
                }

                if (pick >= 0)
                {
                    keep[pick % n] = true;
                    Run(from, pick);
                    Run(pick, to);
                }
            }

            Run(0, far);
            Run(far, ring.Count);
            var list = new List<Vec3>();
            for (int i = 0; i < ring.Count; i++)
            {
                if (keep[i])
                {
                    list.Add(ring[i]);
                }
            }

            return list.Count >= 3 ? list : ring.ToList();
        }

        private static double SegmentDistance(Vec3 p, Vec3 a, Vec3 b)
        {
            Vec3 ab = b - a;
            double l2 = (ab.X * ab.X) + (ab.Y * ab.Y) + (ab.Z * ab.Z);
            double t = l2 < 1e-18 ? 0 : Math.Max(0, Math.Min(1, (((p.X - a.X) * ab.X) + ((p.Y - a.Y) * ab.Y) + ((p.Z - a.Z) * ab.Z)) / l2));
            return (p - (a + (ab * t))).Length;
        }

        /// <summary>
        /// Triangles (counter-clockwise in plan) joined into faces: neighbours in one plane (within
        /// <see cref="PlaneTolerance"/>) become one polygon. A group whose outline is not one simple loop (it would
        /// have a hole, or touches itself at a corner) stays as triangles.
        /// </summary>
        public static List<Vec3[]> JoinPlanar(List<Vec3> verts, List<(int A, int B, int C)> tris)
        {
            var result = new List<Vec3[]>();
            var byEdge = new Dictionary<(int, int), int>();
            for (int i = 0; i < tris.Count; i++)
            {
                (int a, int b, int c) = tris[i];
                byEdge[(a, b)] = i;
                byEdge[(b, c)] = i;
                byEdge[(c, a)] = i;
            }

            var group = new int[tris.Count];
            for (int i = 0; i < group.Length; i++)
            {
                group[i] = -1;
            }

            int groups = 0;
            for (int seed = 0; seed < tris.Count; seed++)
            {
                if (group[seed] >= 0)
                {
                    continue;
                }

                // the plane of the first triangle: z = z0 + gx (x - x0) + gy (y - y0)
                (int sa, int sb, int sc) = tris[seed];
                Vec3 p0 = verts[sa], p1 = verts[sb], p2 = verts[sc];
                double det = ((p1.X - p0.X) * (p2.Y - p0.Y)) - ((p2.X - p0.X) * (p1.Y - p0.Y));
                int id = groups++;
                group[seed] = id;
                if (Math.Abs(det) < 1e-12)
                {
                    continue;
                }

                double gx = (((p1.Z - p0.Z) * (p2.Y - p0.Y)) - ((p2.Z - p0.Z) * (p1.Y - p0.Y))) / det;
                double gy = (((p1.X - p0.X) * (p2.Z - p0.Z)) - ((p2.X - p0.X) * (p1.Z - p0.Z))) / det;
                bool InPlane(int v) => Math.Abs(verts[v].Z - (p0.Z + (gx * (verts[v].X - p0.X)) + (gy * (verts[v].Y - p0.Y)))) <= PlaneTolerance;

                var queue = new Queue<int>();
                queue.Enqueue(seed);
                while (queue.Count > 0)
                {
                    (int a, int b, int c) = tris[queue.Dequeue()];
                    foreach ((int u, int v) in new[] { (a, b), (b, c), (c, a) })
                    {
                        if (byEdge.TryGetValue((v, u), out int n) && group[n] < 0)
                        {
                            (int na, int nb, int nc) = tris[n];
                            if (InPlane(na) && InPlane(nb) && InPlane(nc))
                            {
                                group[n] = id;
                                queue.Enqueue(n);
                            }
                        }
                    }
                }
            }

            var members = new List<int>[groups];
            for (int i = 0; i < tris.Count; i++)
            {
                (members[group[i]] ??= new List<int>()).Add(i);
            }

            foreach (List<int> m in members)
            {
                if (m.Count == 1)
                {
                    (int a, int b, int c) = tris[m[0]];
                    result.Add(new[] { verts[a], verts[b], verts[c] });
                    continue;
                }

                // the outline: edges of the group whose reverse is not in the group
                var mine = new HashSet<(int, int)>();
                foreach (int t in m)
                {
                    (int a, int b, int c) = tris[t];
                    mine.Add((a, b));
                    mine.Add((b, c));
                    mine.Add((c, a));
                }

                var next = new Dictionary<int, int>();
                bool simple = true;
                foreach ((int u, int v) in mine)
                {
                    if (!mine.Contains((v, u)))
                    {
                        if (next.ContainsKey(u))
                        {
                            simple = false;
                            break;
                        }

                        next[u] = v;
                    }
                }

                var loop = new List<int>();
                if (simple && next.Count >= 3)
                {
                    int start = next.Keys.First(), cur = start;
                    do
                    {
                        loop.Add(cur);
                        if (!next.TryGetValue(cur, out cur) || loop.Count > next.Count)
                        {
                            simple = false;
                            break;
                        }
                    }
                    while (cur != start);
                    simple = simple && loop.Count == next.Count;
                }
                else
                {
                    simple = false;
                }

                if (simple)
                {
                    result.Add(loop.Select(v => verts[v]).ToArray());
                }
                else
                {
                    foreach (int t in m)
                    {
                        (int a, int b, int c) = tris[t];
                        result.Add(new[] { verts[a], verts[b], verts[c] });
                    }
                }
            }

            return result;
        }

        /// <summary>Inside the area (even-odd over its rings) and at least <paramref name="margin"/> from its edges.</summary>
        private static bool Inside(PointD q, PathsD area, double margin)
        {
            int count = 0;
            foreach (PathD ring in area)
            {
                if (Clipper.PointInPolygon(q, ring) != PointInPolygonResult.IsOutside)
                {
                    count++;
                }

                if (margin > 0)
                {
                    for (int i = 0; i < ring.Count; i++)
                    {
                        PointD a = ring[i], b = ring[(i + 1) % ring.Count];
                        double dx = b.x - a.x, dy = b.y - a.y;
                        double l2 = (dx * dx) + (dy * dy);
                        double t = l2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, (((q.x - a.x) * dx) + ((q.y - a.y) * dy)) / l2));
                        double ex = a.x + (t * dx) - q.x, ey = a.y + (t * dy) - q.y;
                        if ((ex * ex) + (ey * ey) < margin * margin)
                        {
                            return false;
                        }
                    }
                }
            }

            return count % 2 == 1;
        }

        /// <summary>Triangles as text for the package (x,y,z;x,y,z;x,y,z|...) in invariant culture.</summary>
        public static string Encode(IEnumerable<Vec3[]> triangles)
        {
            // micrometres: the corners of a joined face stay in its plane (SketchUp draws a face only from points in one plane)
            string N(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
            return string.Join("|", triangles.Select(t => string.Join(";", t.Select(p => N(p.X) + "," + N(p.Y) + "," + N(p.Z)))));
        }

        private static PathD Densify(RoadLoop loop)
        {
            var path = new PathD();
            List<Vec2> pts = loop.Points.ToList();
            for (int i = 0; i < pts.Count; i++)
            {
                Vec2 a = pts[i], b = pts[(i + 1) % pts.Count];
                double bulge = loop.Bulges[i];
                if (Math.Abs(bulge) > 1e-9)
                {
                    // arc: points at most a grid step apart along the chord
                    double chord = a.DistanceTo(b);
                    double sweep = 4 * Math.Atan(bulge);
                    double r = chord / (2 * Math.Sin(Math.Abs(sweep) / 2));
                    int steps = Math.Max(2, (int)Math.Ceiling(Math.Abs(sweep) * r / GridSpacing));
                    Vec2 mid = (a + b) * 0.5;
                    Vec2 u = (b - a).Normalized();
                    double h = r * Math.Cos(sweep / 2);
                    Vec2 c = mid + (u.Perp() * (h * Math.Sign(bulge)));
                    double a0 = (a - c).Angle;
                    for (int k = 0; k < steps; k++)
                    {
                        double ang = a0 + (sweep * k / steps);
                        Vec2 q = c + (new Vec2(Math.Cos(ang), Math.Sin(ang)) * r);
                        path.Add(new PointD(q.X, q.Y));
                    }
                }
                else
                {
                    double len = a.DistanceTo(b);
                    int steps = Math.Max(1, (int)Math.Ceiling(len / GridSpacing));
                    for (int k = 0; k < steps; k++)
                    {
                        Vec2 q = a + ((b - a) * ((double)k / steps));
                        path.Add(new PointD(q.X, q.Y));
                    }
                }
            }

            return path;
        }

        /// <summary>Point and direction of an axis at a station.</summary>
        public static (Vec2 Point, Vec2 Direction) PointAt(List<Vec2> axis, bool closed, double station) => RoadNetwork.PointAt(axis, closed, station);

        /// <summary>Station along the axis of the point nearest to p, and the distance to it.</summary>
        /// <summary>True when the point lies past the first or last point of an open axis (along its direction there).</summary>
        public static bool BeyondEnd(RoadSpec road, Vec2 p)
        {
            IReadOnlyList<Vec2> a = road.Axis;
            if (road.Closed || a.Count < 2)
            {
                return false;
            }

            Vec2 d0 = a[1] - a[0], d1 = a[a.Count - 1] - a[a.Count - 2];
            return (d0.Length > 1e-9 && (p - a[0]).Dot(d0) < -1e-6) || (d1.Length > 1e-9 && (p - a[a.Count - 1]).Dot(d1) > 1e-6);
        }

        public static (double Station, double Distance) Project(IReadOnlyList<Vec2> axis, bool closed, Vec2 p)
        {
            double best = double.MaxValue, bestStation = 0, run = 0;
            int n = axis.Count;
            int segments = closed ? n : n - 1;
            for (int i = 0; i < segments; i++)
            {
                Vec2 a = axis[i], b = axis[(i + 1) % n];
                Vec2 ab = b - a;
                double len = ab.Length;
                double t = len < 1e-12 ? 0 : Math.Max(0, Math.Min(1, (p - a).Dot(ab) / (len * len)));
                double d = p.DistanceTo(a + (ab * t));
                if (d < best)
                {
                    best = d;
                    bestStation = run + (t * len);
                }

                run += len;
            }

            return (bestStation, best);
        }

        private static double Length(IReadOnlyList<Vec2> axis, bool closed)
        {
            double sum = 0;
            int n = axis.Count;
            for (int i = 0; i < (closed ? n : n - 1); i++)
            {
                sum += axis[i].DistanceTo(axis[(i + 1) % n]);
            }

            return sum;
        }
    }
}
